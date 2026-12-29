//! One request per page. Coordinates are projected paper millimetres, Y up.
use std::collections::{BTreeMap, BTreeSet};
use std::io::{self, Read};

#[derive(Clone, Copy, Debug)]
struct Rect {
    l: f64,
    b: f64,
    r: f64,
    t: f64,
}
impl Rect {
    fn x(self) -> f64 {
        (self.l + self.r) / 2.
    }
    fn y(self) -> f64 {
        (self.b + self.t) / 2.
    }
    fn width(self) -> f64 {
        self.r - self.l
    }
    fn area(self) -> f64 {
        self.width() * (self.t - self.b)
    }
    fn contains(self, x: f64, y: f64) -> bool {
        x >= self.l && x <= self.r && y >= self.b && y <= self.t
    }
    fn overlaps(self, a: Self) -> bool {
        self.l < a.r && self.r > a.l && self.b < a.t && self.t > a.b
    }
    fn union(self, a: Self) -> Self {
        Self {
            l: self.l.min(a.l),
            b: self.b.min(a.b),
            r: self.r.max(a.r),
            t: self.t.max(a.t),
        }
    }
}

// Keep the structure identifiers in the key. A terminal designation may itself contain '+' or '-'.
fn identify(name: &str, explicit: bool) -> Option<(&str, &str)> {
    let (key, pin) = name.split_once(':').unwrap_or((name, ""));
    let (_, tag) = key.rsplit_once('-')?;
    let n = tag.find(|c: char| c.is_ascii_digit())?;
    let (prefix, num) = tag.split_at(n);
    if n == 0
        || !prefix.bytes().all(|c| c.is_ascii_uppercase())
        || !num.bytes().all(|c| c.is_ascii_digit())
    {
        return None;
    }
    (explicit || prefix == "QF" || (matches!(prefix, "X" | "XT") && !pin.is_empty()))
        .then_some((key, tag))
}

#[derive(Clone, Debug)]
struct Device<'a> {
    view: usize,
    key: &'a str,
    tag: &'a str,
    bounds: Rect,
    count: usize,
    existing: bool,
    context: bool,
    ambiguous: bool,
}
#[derive(Debug)]
struct Label<'a> {
    tag: &'a str,
    x: f64,
    y: f64,
    anchor: f64,
    edge: f64,
    elbow: f64,
}
#[derive(Default)]
struct Plan<'a> {
    labels: Vec<Label<'a>>,
    kept: usize,
    skipped: Vec<&'a str>,
}

fn row_layout<'a>(row: &[Device<'a>], view: Rect, obstacles: &[Rect], plan: &mut Plan<'a>) {
    // Include preserved tags in spacing, so erasing any one group leaves a stable slot.
    let row_box = row.iter().map(|d| d.bounds).reduce(Rect::union).unwrap();
    let two_sides = row.len() > 1 && !row[0].tag.starts_with("QF");
    let mut failed = Vec::new();
    for upper in [true, false] {
        let side: Vec<_> = row
            .iter()
            .enumerate()
            .filter(|(i, _)| (!two_sides || i % 2 == 0) == upper)
            .map(|(_, d)| d)
            .collect();
        if side.is_empty() {
            continue;
        }
        let mut widths: Vec<_> = side
            .iter()
            .map(|d| (d.tag.len() as f64 * 1.53 + 1.3).max(4.7))
            .collect();
        let spare = view.width() - 1.0 - widths.iter().sum::<f64>();
        let extra = (spare / side.len() as f64).clamp(0., if upper { 1.15 } else { 0.65 });
        for w in &mut widths {
            *w += extra;
        }
        let span: f64 = widths.iter().sum();
        let fits = span + 1.0 <= view.width();
        let mut left = (row_box.x() - span / 2.)
            .min(view.r - span - 0.5)
            .max(view.l + 0.5);
        let sign = if upper { 1. } else { -1. };
        let edge = if upper { row_box.t } else { row_box.b };
        let elbow = edge + sign * if upper { 1.35 } else { 0.95 };
        for (d, width) in side.iter().zip(widths) {
            let x = left + width / 2.;
            left += width;
            if d.context {
                continue;
            }
            if d.existing {
                plan.kept += 1;
                continue;
            }
            let y = edge + sign * if upper { 6.8 } else { 3.85 };
            let area = Rect {
                l: x - width / 2. + 0.25,
                r: x + width / 2. - 0.25,
                b: y - 1.65,
                t: y + 1.65,
            };
            let line = Rect {
                l: x.min(d.bounds.x()) - 0.08,
                r: x.max(d.bounds.x()) + 0.08,
                b: elbow.min(y),
                t: elbow.max(y),
            };
            if !fits
                || d.ambiguous
                || area.b < view.b
                || area.t > view.t
                || obstacles
                    .iter()
                    .any(|a| a.overlaps(area) || a.overlaps(line))
            {
                failed.push(d.tag);
                continue;
            }
            plan.labels.push(Label {
                tag: d.tag,
                x,
                y,
                anchor: d.bounds.x(),
                edge: if upper { d.bounds.t } else { d.bounds.b },
                elbow,
            });
        }
    }
    plan.skipped.extend(failed);
}

fn parse_rect(fields: &[&str]) -> Result<Rect, &'static str> {
    let mut v = [0.; 4];
    for (out, s) in v.iter_mut().zip(fields) {
        *out = s.parse::<f64>().map_err(|_| "invalid coordinate")?;
        if !out.is_finite() || out.abs() > 1e6 {
            return Err("invalid coordinate");
        }
    }
    let [l, b, r, t] = v;
    if r < l || t < b {
        return Err("invalid bounds");
    }
    Ok(Rect { l, b, r, t })
}
fn plan(input: &str) -> Result<Plan<'_>, &'static str> {
    let mut views = BTreeMap::new();
    let mut parts = BTreeMap::new();
    let mut visible = BTreeSet::new();
    let mut texts = Vec::new();
    let mut obstacles = Vec::new();
    let mut result = Plan::default();
    let mut lines = input.lines();
    if lines.next() != Some("ZB2") {
        return Err("version mismatch");
    }
    for line in lines {
        let f: Vec<_> = line.split('\t').collect();
        match f.as_slice() {
            ["V", id, coords @ ..] if coords.len() == 4 => {
                let id = id.parse::<usize>().map_err(|_| "bad view")?;
                views.insert(id, parse_rect(coords)?);
            }
            ["T", text, coords @ ..] if coords.len() == 4 => {
                let a = parse_rect(coords)?;
                obstacles.push(a);
                texts.push((text.trim().trim_start_matches('-'), a));
            }
            ["P", id, mode, name, coords @ ..] if coords.len() == 4 => {
                let view = id.parse::<usize>().map_err(|_| "bad view")?;
                let frame = *views.get(&view).ok_or("unknown view")?;
                let a = parse_rect(coords)?;
                let Some((key, tag)) = identify(name, matches!(*mode, "selected" | "native"))
                else {
                    continue;
                };
                if *mode == "native" {
                    visible.insert(key);
                    // Native text can inflate EPLAN's projected bounding box.
                    // Never use that box for positioning a new leader.
                    continue;
                }
                if !frame.contains(a.x(), a.y()) || a.area() < 0.001 {
                    continue;
                }
                let d = parts.entry((view, key)).or_insert(Device {
                    view,
                    key,
                    tag,
                    bounds: a,
                    count: 0,
                    existing: false,
                    context: *mode == "context",
                    ambiguous: false,
                });
                d.bounds = d.bounds.union(a);
                d.count += 1;
            }
            _ => return Err("malformed record"),
        }
    }
    // When a detail and a cabinet both show the same device, prefer the most
    // complete projection, breaking ties in favour of the smaller view.
    let mut best: BTreeMap<&str, Device> = BTreeMap::new();
    for d in parts.into_values() {
        let frame = views[&d.view];
        if texts
            .iter()
            .any(|(s, a)| (*s == d.tag || *s == d.key) && frame.overlaps(*a))
        {
            visible.insert(d.key);
        }
        if let Some(old) = best.get(d.key) {
            if old.count > d.count
                || (old.count == d.count && views[&old.view].area() <= frame.area())
            {
                continue;
            }
        }
        best.insert(d.key, d);
    }
    let mut groups: BTreeMap<usize, Vec<Device>> = BTreeMap::new();
    for mut d in best.into_values() {
        d.existing = visible.contains(d.key);
        groups.entry(d.view).or_default().push(d);
    }
    for (id, mut devices) in groups {
        let mut seen = BTreeSet::new();
        let mut dup = BTreeSet::new();
        for d in &devices {
            if !seen.insert(d.tag) {
                dup.insert(d.tag);
            }
        }
        for d in &mut devices {
            d.ambiguous = dup.contains(d.tag);
            obstacles.push(d.bounds);
        }
        devices.sort_by(|a, b| a.bounds.y().total_cmp(&b.bounds.y()));
        let mut rest = devices.as_mut_slice();
        while !rest.is_empty() {
            let base = rest[0].bounds.y();
            let count = rest.partition_point(|d| d.bounds.y() - base < 1.);
            let (mut band, next_band) = rest.split_at_mut(count);
            band.sort_by(|a, b| a.bounds.x().total_cmp(&b.bounds.x()));
            // Separate distant rails on the same horizontal axis.
            while !band.is_empty() {
                let n = band
                    .windows(2)
                    .position(|w| w[1].bounds.l - w[0].bounds.r > 12.)
                    .map_or(band.len(), |i| i + 1);
                let (row, next) = band.split_at_mut(n);
                for i in 1..row.len() {
                    if row[i].bounds.l + 0.05 < row[i - 1].bounds.r {
                        row[i].ambiguous = true;
                        row[i - 1].ambiguous = true;
                    }
                }
                let start = result.labels.len();
                row_layout(row, views[&id], &obstacles, &mut result);
                for t in &result.labels[start..] {
                    let half = t.tag.len() as f64 * 0.765 + 0.4;
                    obstacles.push(Rect {
                        l: t.x - half,
                        r: t.x + half,
                        b: t.y - 1.65,
                        t: t.y + 1.65,
                    });
                }
                band = next;
            }
            rest = next_band;
        }
    }
    Ok(result)
}
fn main() {
    let mut input = String::new();
    io::stdin()
        .read_to_string(&mut input)
        .expect("UTF-8 request");
    let p = plan(&input).expect("invalid ZBPlugins request");
    println!("ZB2\t{}\t{}", p.kept, p.skipped.join(","));
    for a in p.labels {
        println!(
            "{}\t{}\t{}\t{}\t{}\t{}",
            a.tag, a.x, a.y, a.anchor, a.edge, a.elbow
        );
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    const VIEW: &str = "ZB2\nV\t8\t0\t0\t100\t50\n";
    const RAIL: &str = concat!(
        "P\t8\tauto\t=P+A-XT01:N\t51\t20\t52\t25\n",
        "P\t8\tauto\t=P+A-XT01:L\t52\t20\t53\t25\n",
        "P\t8\tauto\t=P+A-A1-X5:+24V\t44\t20\t45\t25\n",
        "P\t8\tauto\t=P+A-X2:供电开\t48\t20\t49\t25\n"
    );
    #[test]
    fn pin_designations_are_not_device_names() {
        assert_eq!(
            identify("=P+A-A1-X5:-24V", false),
            Some(("=P+A-A1-X5", "X5"))
        );
        assert_eq!(identify("=P+A-XT01:L", false).unwrap().1, "XT01");
        assert!(identify("=P+A-XT01", false).is_none());
        assert!(identify("=P+A-KA1", true).is_some());
        assert!(identify("=P+A-KA1", false).is_none());
    }
    #[test]
    fn merges_and_sorts_by_projection() {
        let data = format!("{VIEW}{RAIL}");
        let p = plan(&data).unwrap();
        assert_eq!(
            p.labels.iter().map(|a| a.tag).collect::<Vec<_>>(),
            ["X5", "XT01", "X2"]
        );
        assert_eq!(p.labels[1].anchor, 52.);
        assert!(p.labels[0].y > 25. && p.labels[2].y < 20.);
    }
    #[test]
    fn more_complete_view_wins() {
        let data =
            format!("{VIEW}{RAIL}V\t9\t0\t0\t60\t40\nP\t9\tauto\t=P+A-XT01:L\t22\t11\t23\t16\n");
        let p = plan(&data).unwrap();
        assert_eq!(p.labels.len(), 3);
        assert_eq!(p.labels[1].anchor, 52.);
    }
    #[test]
    fn partial_deletion_keeps_slots() {
        let data = format!("{VIEW}{RAIL}");
        let orig = plan(&data).unwrap();
        let mut same = data.clone();
        for a in &orig.labels {
            same += &format!(
                "T\t{}\t{}\t{}\t{}\t{}\n",
                a.tag,
                a.x - 1.,
                a.y - 1.,
                a.x + 1.,
                a.y + 1.
            );
        }
        assert!(plan(&same).unwrap().labels.is_empty());
        let partial = same
            .lines()
            .filter(|s| !s.starts_with("T\tX2\t"))
            .collect::<Vec<_>>()
            .join("\n");
        let p = plan(&partial).unwrap();
        assert_eq!((p.kept, p.labels.len()), (2, 1));
        assert_eq!(p.labels[0].y, orig.labels[2].y);
    }
    #[test]
    fn ambiguous_short_names_are_not_merged() {
        let data = format!(
            "{VIEW}P\t8\tauto\t+A-X1:1\t10\t20\t12\t25\nP\t8\tauto\t+B-X1:1\t25\t20\t27\t25\n"
        );
        let p = plan(&data).unwrap();
        assert!(p.labels.is_empty());
        assert_eq!(p.skipped.len(), 2);
    }
    #[test]
    fn no_overlap_with_text_or_frame() {
        let data=format!("{VIEW}P\t8\tauto\t+A-QF1\t40\t40\t45\t48\nP\t8\tauto\t+A-QF2\t35\t15\t39\t20\nT\tnote\t33\t26\t40\t30\n");
        let p = plan(&data).unwrap();
        assert_eq!(p.skipped.len(), 2);
    }
    #[test]
    fn explicit_selection_preserves_row_context() {
        let data = format!("{VIEW}{RAIL}")
            .replace("\tauto\t", "\tcontext\t")
            .replace("context\t=P+A-X2", "selected\t=P+A-X2");
        let p = plan(&data).unwrap();
        assert_eq!(p.labels.len(), 1);
        assert!(p.labels[0].y < 20.);
    }
    #[test]
    fn native_and_manual_labels_survive() {
        let data = format!(
            "{VIEW}{RAIL}P\t8\tnative\t=P+A-XT01:L\t51\t20\t53\t25\nT\t-X5\t-2\t30\t3\t33\n"
        );
        assert_eq!(plan(&data).unwrap().kept, 2);
    }
    #[test]
    fn invalid_projection_stops_the_request() {
        assert!(plan("ZB2\nV\t1\t0\t0\tNaN\t50\n").is_err());
        assert!(plan("ZB1\n").is_err());
    }
}
