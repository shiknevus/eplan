//! One request per page. Coordinates are projected paper millimetres, Y up.
mod leaders;
use std::collections::{BTreeMap, BTreeSet};
use std::io::{self, Read};

#[derive(Clone, Copy, Debug, PartialEq)]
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
    fn encloses(self, a: Self) -> bool {
        self.l < a.l && self.r > a.r && self.b < a.b && self.t > a.t
    }
    fn outline(self) -> [Self; 4] {
        let thickness = 0.13_f64.min(self.width() / 2.).min((self.t - self.b) / 2.);
        [
            Self {
                r: self.l + thickness,
                ..self
            },
            Self {
                l: self.r - thickness,
                ..self
            },
            Self {
                t: self.b + thickness,
                ..self
            },
            Self {
                b: self.t - thickness,
                ..self
            },
        ]
    }
    // Layered model views can show the same part at the same paper
    // position. Projected edges may differ by a fraction of a pen width.
    fn covers(self, a: Self) -> bool {
        self.l <= a.l + 0.05 && self.r >= a.r - 0.05 && self.b <= a.b + 0.05 && self.t >= a.t - 0.05
    }
    fn overlaps(self, a: Self) -> bool {
        self.l < a.r && self.r > a.l && self.b < a.t && self.t > a.b
    }
    // Clip the sloping segment to the rectangle's vertical extent. A bounding
    // box would incorrectly block long, parallel leaders on a crowded row.
    fn crosses(self, x0: f64, y0: f64, x1: f64, y1: f64) -> bool {
        let bottom = (self.b - 0.08).max(y0.min(y1));
        let top = (self.t + 0.08).min(y0.max(y1));
        if bottom > top {
            return false;
        }
        let (a, b) = if y0 == y1 {
            (x0, x1)
        } else {
            let at = |y| x0 + (x1 - x0) * (y - y0) / (y1 - y0);
            (at(bottom), at(top))
        };
        a.min(b) <= self.r + 0.08 && a.max(b) >= self.l - 0.08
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
    let key = name.split_once(':').map_or(name, |(key, _)| key);
    let (_, tag) = key.rsplit_once('-')?;
    if !tag.starts_with(char::is_alphanumeric)
        || !tag
            .chars()
            .all(|c| c.is_alphanumeric() || c == '_' || c == '.')
    {
        return None;
    }
    (explicit || (tag.chars().any(char::is_alphabetic) && tag.chars().any(char::is_numeric)))
        .then_some((key, tag))
}

#[derive(Clone, Debug)]
struct Device<'a> {
    view: usize,
    key: &'a str,
    tag: &'a str,
    printed: &'a str,
    adjust: bool,
    housing: bool,
    bounds: Rect,
    count: usize,
    has_pin: bool,
    existing: bool,
    caption: Option<Rect>,
    managed: bool,
    context: bool,
    blocked: Option<&'static str>,
}
#[derive(Clone, Debug)]
struct Label<'a> {
    view: usize,
    key: &'a str,
    tag: &'a str,
    printed: &'a str,
    x: f64,
    y: f64,
    anchor: f64,
    edge: f64,
    elbow: f64,
    height: f64,
}

const LABEL_HEIGHT: f64 = 2.2;

impl Label<'_> {
    fn area(&self) -> Rect {
        sized_caption(self.printed, self.x, self.y, self.height)
    }
}
#[derive(Default)]
struct Plan<'a> {
    labels: Vec<Label<'a>>,
    kept: usize,
    // Keep view and full key: a short printed tag is not an object identity.
    skipped: Vec<(&'a str, &'static str, usize, &'a str)>,
}

fn text_width(tag: &str) -> f64 {
    tag.chars()
        .map(|c| if c.is_ascii() { 1.65 } else { 2.35 })
        .sum()
}

// Fit centred labels as close as possible to their actual devices. Subtracting
// the packed offsets turns minimum spacing into a monotonicity constraint.
// Merge adjacent out-of-order means, then clamp the result to the frame.
fn label_centres(side: &[&Device<'_>], widths: &[f64], view: Rect) -> Vec<f64> {
    let mut offsets = Vec::with_capacity(side.len());
    let mut runs: Vec<(f64, usize)> = Vec::new();
    let mut span = 0.;
    for (d, &w) in side.iter().zip(widths) {
        let offset = span + w / 2.;
        span += w;
        offsets.push(offset);
        let mut sum = d.bounds.x() - offset;
        let mut count = 1;
        while let Some(&(prev, n)) = runs.last() {
            if prev / n as f64 <= sum / count as f64 {
                break;
            }
            sum += prev;
            count += n;
            runs.pop();
        }
        runs.push((sum, count));
    }
    let mut positions = offsets.iter_mut();
    for (sum, n) in runs {
        let left = (sum / n as f64).min(view.r - span - 0.5).max(view.l + 0.5);
        for x in positions.by_ref().take(n) {
            *x += left;
        }
    }
    offsets
}

// EPLAN's 2.2 mm text extends about 1.88 mm above and below its centre.
fn caption(tag: &str, x: f64, y: f64) -> Rect {
    sized_caption(tag, x, y, LABEL_HEIGHT)
}
fn sized_caption(tag: &str, x: f64, y: f64, height: f64) -> Rect {
    let ratio = height / LABEL_HEIGHT;
    let half = (text_width(tag) / 2. + 0.55) * ratio;
    Rect {
        l: x - half,
        r: x + half,
        b: y - 2. * ratio,
        t: y + 2. * ratio,
    }
}

fn pitch(d: &Device<'_>) -> f64 {
    (text_width(d.printed) + 1.3).max(4.7)
}

struct Lane<'r, 'a> {
    members: Vec<&'r Device<'a>>,
    centres: Vec<f64>,
    upper: bool,
    fits: bool,
    guides: &'r [Rect],
    y: f64,
    elbow: f64,
}
impl<'r, 'a> Lane<'r, 'a> {
    fn fit(
        row: &'r [Device<'a>],
        row_box: Rect,
        view: Rect,
        solids: &[Rect],
        split: bool,
        upper: bool,
    ) -> Self {
        // Compute a fallback baseline even for a single native label near
        // the upper edge. Only schedule these members on the primary side.
        let long_lead = row.iter().any(|d| d.adjust);
        let alternate = !split && !upper && long_lead;
        // Include preserved tags in spacing so deleting a single group keeps its slot.
        let members: Vec<_> = row
            .iter()
            .enumerate()
            .filter(|(i, _)| alternate || (!split || i % 2 == 0) == upper)
            .map(|(_, d)| d)
            .collect();
        let mut widths: Vec<_> = members.iter().map(|d| pitch(d)).collect();
        let spare = view.width() - 1. - widths.iter().sum::<f64>();
        let extra =
            (spare / members.len().max(1) as f64).clamp(0., if upper { 1.15 } else { 0.65 });
        for w in &mut widths {
            *w += extra;
        }
        let centres = label_centres(&members, &widths, view);
        let edge = if upper { row_box.t } else { row_box.b };
        let elbow = edge + if upper { 1.35 } else { -0.95 };
        // Native leaders leave from the device itself. Leave equal space
        // on both sides when moving a row of small native captions.
        let mut y = edge
            + if upper {
                6.8
            } else if long_lead {
                -6.8
            } else {
                -3.85
            };
        // Choose a common baseline from the available gap to the next row.
        // Use physical bodies only, so selecting a subset or deleting a tag
        // cannot cause neighbouring tags to change levels.
        if (split && upper) || long_lead {
            let mut best = 0;
            for gap in [6.8, 5.8, 5.0, 4.35, 3.95] {
                let trial = edge + if upper { gap } else { -gap };
                let free = members
                    .iter()
                    .zip(&centres)
                    .filter(|(d, x)| {
                        let mut a = caption(d.printed, **x, trial);
                        // Leave clearance above the glyphs at a neighbouring device.
                        if upper {
                            a.t += 0.45;
                        } else {
                            a.b -= 0.45;
                        }
                        a.b >= view.b && a.t <= view.t && !solids.iter().any(|b| a.overlaps(*b))
                    })
                    .count();
                if free > best {
                    y = trial;
                    best = free;
                }
                if free == members.len() {
                    break;
                }
            }
        }
        // Line up with a nearby, unambiguous existing label in the same row.
        // A distant manual caption must not pull a lane into another row.
        if let Some(level) = row
            .iter()
            .filter_map(|d| d.caption.map(Rect::y))
            .filter(|v| {
                (*v - y).abs() <= 0.6
                    && (*v - edge).abs() >= 3.8
                    && *v + 2. <= view.t
                    && *v - 2. >= view.b
            })
            .min_by(|a, b| (a - y).abs().total_cmp(&(b - y).abs()))
        {
            if members.iter().zip(&centres).all(|(d, x)| {
                let a = caption(d.printed, *x, level);
                let previous = caption(d.printed, *x, y);
                !solids
                    .iter()
                    .any(|b| a.overlaps(*b) && !previous.overlaps(*b))
            }) {
                y = level;
            }
        }
        Self {
            members: if alternate { Vec::new() } else { members },
            centres,
            upper,
            fits: spare >= -1e-6,
            guides: &[],
            y,
            elbow,
        }
    }

    fn try_label(
        &self,
        d: &Device<'a>,
        x: f64,
        view: Rect,
        obstacles: &[Rect],
        placed: &[Label<'_>],
    ) -> Result<Label<'a>, &'static str> {
        self.try_sized(d, (x, LABEL_HEIGHT), view, obstacles, placed)
    }

    fn try_sized(
        &self,
        d: &Device<'a>,
        (x, height): (f64, f64),
        view: Rect,
        obstacles: &[Rect],
        placed: &[Label<'_>],
    ) -> Result<Label<'a>, &'static str> {
        let anchor = d.bounds.x();
        let edge = if self.upper { d.bounds.t } else { d.bounds.b };
        let y = self.y;
        let area = sized_caption(d.printed, x, y, height);
        if leaders::on_duct_edge(self.guides, area, height) {
            return Err("文字或引线受阻");
        }
        if !view.contains(area.l, area.b)
            || !view.contains(area.r, area.t)
            || !view.contains(anchor, edge)
        {
            return Err("视图边界");
        }
        // Keeping a verified caption's original X does not require opening
        // up a new horizontal slot. Its original ink spacing still suffices.
        let area = if d.managed && d.caption.is_some_and(|c| (c.x() - x).abs() < 0.01) {
            Rect {
                l: area.l + 0.45,
                r: area.r - 0.45,
                ..area
            }
        } else {
            area
        };
        let stem = Rect {
            l: anchor - 0.08,
            r: anchor + 0.08,
            b: edge.min(self.elbow),
            t: edge.max(self.elbow),
        };
        let gap = 1.55 * height / LABEL_HEIGHT;
        let end = y - if self.upper { gap } else { -gap };
        let blocked = |a: &Rect| {
            a.overlaps(area) || a.overlaps(stem) || a.crosses(anchor, self.elbow, x, end)
        };
        if obstacles.iter().any(blocked)
            || placed.iter().any(|a| {
                blocked(&a.area())
                    || area.crosses(
                        a.anchor,
                        a.elbow,
                        a.x,
                        a.y - (a.y - a.elbow).signum() * 1.55 * a.height / LABEL_HEIGHT,
                    )
            })
        {
            return Err("文字或引线受阻");
        }
        // Ordered anchors and ends keep fan-out leaders on one side from crossing.
        if placed
            .iter()
            .any(|a| a.y == y && (a.anchor - anchor) * (a.x - x) <= 0.)
        {
            return Err("引线交叉");
        }
        Ok(Label {
            view: d.view,
            key: d.key,
            tag: d.tag,
            printed: d.printed,
            x,
            y,
            anchor,
            edge,
            elbow: self.elbow,
            height,
        })
    }
}

fn row_layout<'a>(
    row: &[Device<'a>],
    view: Rect,
    solids: &[Rect],
    obstacles: &[Rect],
    plan: &mut Plan<'a>,
    bands: Option<&[Rect]>,
) {
    let row_box = row.iter().map(|d| d.bounds).reduce(Rect::union).unwrap();
    if let Some(guides) = bands.filter(|b| !b.is_empty()) {
        if let Some(labels) = leaders::outer_row(row, row_box, view, solids, obstacles, guides) {
            plan.labels.extend(labels);
            return;
        }
    }
    let crowded = row
        .windows(4)
        .any(|w| w[3].bounds.x() - w[0].bounds.x() < w.iter().map(pitch).sum::<f64>() / 2.);
    let split = row.len() > 1
        && (row.iter().any(|d| d.has_pin)
            || crowded
            || (row.iter().any(|d| d.adjust)
                && row.windows(2).any(|pair| {
                    pair[1].bounds.x() - pair[0].bounds.x()
                        < (pitch(&pair[0]) + pitch(&pair[1])) / 2.
                }))
            || row.iter().map(pitch).sum::<f64>() + 1. > view.width());
    let mut lanes = [true, false].map(|upper| Lane::fit(row, row_box, view, solids, split, upper));
    if let Some(guides) = bands {
        for lane in &mut lanes {
            lane.align_duct(guides, row_box, solids, view);
        }
    }
    let start = plan.labels.len();
    let mut deferred = Vec::new();
    for (index, lane) in lanes.iter().enumerate() {
        for (&d, &x) in lane.members.iter().zip(&lane.centres) {
            if d.context {
                continue;
            }
            if d.existing {
                plan.kept += 1;
                continue;
            }
            if let Some(reason) = d.blocked {
                plan.skipped.push((d.tag, reason, d.view, d.key));
                continue;
            }
            if !lane.fits {
                plan.skipped.push((d.tag, "行宽不足", d.view, d.key));
                continue;
            }
            match lane.try_label(d, x, view, obstacles, &plan.labels[start..]) {
                Ok(label) => plan.labels.push(label),
                Err(reason) => deferred.push((index, d, x, reason)),
            }
        }
    }
    // Keep successful slots fixed. A nearby free slot can rescue a blocked
    // label on a dense row, including a clamp at the end of a terminal strip.
    for (index, d, x, reason) in deferred {
        if split || d.adjust || bands.is_some_and(|b| !b.is_empty()) {
            let candidate = [index, 1 - index].into_iter().find_map(|side| {
                let base = if side == index { x } else { d.bounds.x() };
                (0..=16).find_map(|i| {
                    let shift = ((i + 1) / 2) as f64 * if i % 2 == 0 { 0.5 } else { -0.5 };
                    lanes[side]
                        .try_label(d, base + shift, view, obstacles, &plan.labels[start..])
                        .ok()
                })
            });
            if let Some(label) = candidate {
                plan.labels.push(label);
                continue;
            }
        }
        if let Some(guides) = bands {
            if let Some(t) = leaders::wide_slot(d, view, obstacles, &plan.labels[start..], guides) {
                plan.labels.push(t);
                continue;
            }
        }
        if let Some(guides) = bands.filter(|_| split) {
            let neighbour =
                leaders::adjacent(row, d, view, obstacles, &plan.labels[start..], guides);
            if let Some(t) = neighbour.as_ref().filter(|t| t.height == LABEL_HEIGHT) {
                plan.labels.push(t.clone());
                continue;
            }
            if let Some(t) = leaders::gap_slot(
                d,
                lanes[index].upper,
                view,
                obstacles,
                &plan.labels[start..],
                guides,
            ) {
                plan.labels.push(t);
                continue;
            }
            if [index, 1 - index].into_iter().any(|i| {
                leaders::repack(&lanes[i], row, d, view, obstacles, &mut plan.labels, start)
            }) {
                continue;
            }
            if let Some(t) = neighbour {
                plan.labels.push(t);
                continue;
            }
        }
        plan.skipped.push((d.tag, reason, d.view, d.key));
    }
    if let Some(guides) = bands.filter(|b| !b.is_empty()) {
        leaders::align_existing(row, view, obstacles, &mut plan.labels, start, guides);
    }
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
    let mut housings = BTreeSet::new();
    let mut texts = Vec::new();
    let mut obstacles = Vec::new();
    let mut result = Plan::default();
    let mut lines = input.lines();
    let version = lines.next();
    let native_leads = matches!(version, Some("ZB5" | "ZB6"));
    let native_width = native_leads || version == Some("ZB4");
    let mut bands = BTreeMap::<usize, Vec<Rect>>::new();
    let mut managed = BTreeSet::new();
    if !matches!(version, Some("ZB2" | "ZB3" | "ZB4" | "ZB5" | "ZB6")) {
        return Err("version mismatch");
    }
    for line in lines {
        let f: Vec<_> = line.split('\t').collect();
        match f.as_slice() {
            ["V", id, coords @ ..] if coords.len() == 4 => {
                let id = id.parse::<usize>().map_err(|_| "bad view")?;
                if views.insert(id, parse_rect(coords)?).is_some() {
                    return Err("duplicate view");
                }
            }
            ["B", id, coords @ ..] if native_leads && coords.len() == 4 => {
                let view = id.parse::<usize>().map_err(|_| "bad view")?;
                if !views.contains_key(&view) {
                    return Err("unknown view");
                }
                bands.entry(view).or_default().push(parse_rect(coords)?);
            }
            ["R", id, key] if native_leads => {
                let view = id.parse::<usize>().map_err(|_| "bad view")?;
                if !views.contains_key(&view) || !managed.insert((view, *key)) {
                    return Err("bad leader");
                }
            }
            ["H", id, key] if native_width => {
                let view = id.parse::<usize>().map_err(|_| "bad view")?;
                if !views.contains_key(&view) {
                    return Err("unknown view");
                }
                housings.insert((view, *key));
            }
            ["O", coords @ ..] if coords.len() == 4 => obstacles.push(parse_rect(coords)?),
            ["T", text, coords @ ..] if coords.len() == 4 => {
                let a = parse_rect(coords)?;
                obstacles.push(a);
                texts.push((text.trim().trim_start_matches('-'), a));
            }
            ["P", id, mode, name, rest @ ..]
                if rest.len() == 4 || (native_width && rest.len() == 5) =>
            {
                let adjust = native_width && matches!(*mode, "adjust" | "adjust_context");
                let context = matches!(*mode, "context" | "adjust_context");
                if !adjust && !matches!(*mode, "auto" | "context" | "native" | "selected") {
                    return Err("unknown selection mode");
                }
                if adjust && (rest.len() != 5 || rest[0].trim().is_empty()) {
                    return Err("missing native caption");
                }
                let coords = &rest[rest.len() - 4..];
                let view = id.parse::<usize>().map_err(|_| "bad view")?;
                let frame = *views.get(&view).ok_or("unknown view")?;
                let a = parse_rect(coords)?;
                let Some((key, tag)) =
                    identify(name, adjust || matches!(*mode, "selected" | "native"))
                else {
                    continue;
                };
                if *mode == "native" {
                    visible.insert(key);
                    // ZB3 supplies the projected body without text, or a zero box
                    // when the direction is unknown. The older protocol cannot.
                    if input.starts_with("ZB2") {
                        continue;
                    }
                }
                if !frame.contains(a.x(), a.y()) || a.area() < 0.001 {
                    continue;
                }
                // The native property can include the sign and parent devices.
                // Layout reserves its printed width while the return key stays stable.
                let printed = if rest.len() == 5 { rest[0].trim() } else { tag };
                let d = parts.entry((view, key)).or_insert(Device {
                    view,
                    key,
                    tag,
                    printed,
                    adjust,
                    housing: false,
                    bounds: a,
                    count: 0,
                    has_pin: false,
                    existing: false,
                    caption: None,
                    managed: false,
                    context,
                    blocked: None,
                });
                d.bounds = d.bounds.union(a);
                d.count += 1;
                d.has_pin |= name.split_once(':').is_some_and(|(_, pin)| !pin.is_empty());
                d.context &= context;
                if text_width(printed) > text_width(d.printed) {
                    d.printed = printed;
                }
            }
            _ => return Err("malformed record"),
        }
    }
    // Keep every projected body as an obstacle, even if its label belongs to
    // a different detail. A cabinet enclosing visible parts is an outline,
    // not a solid rectangle covering all of the installed equipment.
    for key in housings {
        if let Some(frame) = parts.get(&key) {
            if parts
                .values()
                .any(|d| d.view == frame.view && frame.bounds.encloses(d.bounds))
            {
                parts.get_mut(&key).unwrap().housing = true;
            }
        }
    }
    // When a detail and a cabinet both show the same device, prefer the most
    // complete projection, breaking ties in favour of the smaller view.
    let mut best: BTreeMap<&str, Device> = BTreeMap::new();
    for mut d in parts.values().cloned() {
        let frame = views[&d.view];
        let mut found = texts.iter().filter(|(s, a)| {
            (*s == d.tag || *s == d.key || *s == d.printed.trim_start_matches('-'))
                && frame.overlaps(*a)
        });
        if let Some((_, a)) = found.next() {
            d.existing = true;
            visible.insert(d.key);
            if found.next().is_none() && (a.x() - d.bounds.x()).abs() <= 12. {
                d.caption = Some(*a);
                d.managed = managed.contains(&(d.view, d.key));
            }
        }
        if let Some(old) = best.get(d.key) {
            // Row context is never allowed to steal a selected part in a different view.
            if (!old.context && d.context)
                || (old.context == d.context
                    && ((old.adjust && !d.adjust)
                        || (old.adjust == d.adjust
                            && (old.count > d.count
                                || (old.count == d.count
                                    && views[&old.view].area() <= frame.area())))))
            {
                continue;
            }
        }
        best.insert(d.key, d);
    }
    let mut solids = Vec::new();
    if native_width {
        for d in parts.values() {
            let target = &best[d.key];
            if d.view != target.view && target.bounds.covers(d.bounds) {
                continue;
            }
            if d.housing {
                solids.extend(d.bounds.outline());
            } else {
                solids.push(d.bounds);
            }
        }
    }
    let mut groups: BTreeMap<usize, Vec<Device>> = BTreeMap::new();
    for mut d in best.into_values() {
        // An existing caption in a different view should stop a new drawing
        // but must not make an unreadable local property count as repaired.
        d.existing |= !d.adjust && visible.contains(d.key);
        groups.entry(d.view).or_default().push(d);
    }
    // Account for obstacles in all views before starting the page.
    if !native_width {
        solids.extend(groups.values().flatten().map(|d| d.bounds));
    }
    obstacles.extend_from_slice(&solids);
    for (id, mut devices) in groups {
        let mut seen = BTreeSet::new();
        let mut dup = BTreeSet::new();
        for d in &devices {
            if !seen.insert(d.tag) {
                dup.insert(d.tag);
            }
        }
        for d in &mut devices {
            d.blocked = dup.contains(d.tag).then_some("同名位号");
        }
        devices.sort_by(|a, b| {
            a.housing
                .cmp(&b.housing)
                .then_with(|| a.bounds.y().total_cmp(&b.bounds.y()))
        });
        let mut rest = devices.as_mut_slice();
        while !rest.is_empty() {
            let base = rest[0].bounds.y();
            let count =
                rest.partition_point(|d| d.housing == rest[0].housing && d.bounds.y() - base < 1.);
            let (mut band, next_band) = rest.split_at_mut(count);
            band.sort_by(|a, b| a.bounds.x().total_cmp(&b.bounds.x()));
            // Separate distant rails on the same horizontal axis.
            while !band.is_empty() {
                let n = band
                    .windows(2)
                    .position(|w| {
                        let a = w[0].bounds;
                        let b = w[1].bounds;
                        b.l - a.r > 12.
                            || (bands.contains_key(&id)
                                && b.l + 0.05 >= a.r
                                && (a.t - b.t).abs() > LABEL_HEIGHT
                                && (a.b - b.b).abs() > LABEL_HEIGHT)
                    })
                    .map_or(band.len(), |i| i + 1);
                let (row, next) = band.split_at_mut(n);
                for i in 1..row.len() {
                    if row[i].bounds.l + 0.05 < row[i - 1].bounds.r {
                        row[i].blocked.get_or_insert("投影重叠");
                        row[i - 1].blocked.get_or_insert("投影重叠");
                    }
                }
                let start = result.labels.len();
                row_layout(
                    row,
                    views[&id],
                    &solids,
                    &obstacles,
                    &mut result,
                    native_leads.then(|| bands.get(&id).map_or(&[][..], Vec::as_slice)),
                );
                for t in &result.labels[start..] {
                    obstacles.push(t.area());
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
    // Keep the old response for an already-running host with the previous DLL.
    let version = input.lines().next().unwrap();
    let skipped = p
        .skipped
        .iter()
        .map(|(tag, reason, _, _)| {
            if version != "ZB2" {
                format!("{tag}（{reason}）")
            } else {
                tag.to_string()
            }
        })
        .collect::<Vec<_>>();
    println!("{}\t{}\t{}", version, p.kept, skipped.join(","));
    if version == "ZB6" {
        for (tag, reason, view, key) in &p.skipped {
            println!("S\t{view}\t{key}\t{tag}\t{reason}");
        }
    }
    for a in p.labels {
        if version != "ZB2" {
            print!("{}\t{}\t", a.view, a.key);
        }
        print!(
            "{}\t{}\t{}\t{}\t{}\t{}",
            a.tag, a.x, a.y, a.anchor, a.edge, a.elbow
        );
        if version == "ZB5" || version == "ZB6" {
            print!("\t{}", a.height);
        }
        println!();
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
    const DENSE_NATIVE: &str = concat!(
        "ZB4\nV\t1\t0\t0\t50\t35\n",
        "P\t1\tadjust\t+L-B1\t-B1\t17\t12\t20\t21\n",
        "P\t1\tadjust\t+L-B2\t-B2\t20\t12\t23\t21\n",
        "P\t1\tadjust\t+L-B3\t-B3\t23\t12\t26\t21\n",
        "P\t1\tadjust\t+L-B4\t-B4\t26\t12\t29\t21\n",
        "P\t1\tadjust\t+L-B5\t-B5\t29\t12\t32\t21\n",
    );
    #[test]
    fn reflow_native_captions_without_shortening() {
        let p = plan(DENSE_NATIVE).unwrap();
        assert_eq!((p.labels.len(), p.kept, p.skipped.len()), (5, 0, 0));
        assert_eq!(p.labels.iter().filter(|d| d.y > 21.).count(), 3);
        assert_eq!(p.labels.iter().filter(|d| d.y < 12.).count(), 2);
        for (i, d) in p.labels.iter().enumerate() {
            assert_eq!(d.printed, format!("-{}", d.tag));
            let area = caption(d.printed, d.x, d.y);
            assert!(area.l >= 0. && area.b >= 0. && area.r <= 50. && area.t <= 35.);
            for t in p.labels.iter().skip(i + 1) {
                assert!(!area.overlaps(caption(t.printed, t.x, t.y)));
            }
        }
    }
    #[test]
    fn selected_native_keeps_slot_and_neighbours() {
        let full = plan(DENSE_NATIVE).unwrap();
        for target in &full.labels {
            let partial = DENSE_NATIVE
                .replace("\tadjust\t", "\tadjust_context\t")
                .replace(
                    &format!("\tadjust_context\t{}\t", target.key),
                    &format!("\tadjust\t{}\t", target.key),
                );
            let selected = plan(&partial).unwrap();
            assert_eq!(selected.labels.len(), 1);
            let d = &selected.labels[0];
            assert_eq!((d.key, d.x, d.y), (target.key, target.x, target.y));
            let fixed = DENSE_NATIVE.replace(
                &format!("\tadjust\t{}\t", target.key),
                &format!("\tnative\t{}\t", target.key),
            );
            let remaining = plan(&fixed).unwrap();
            assert_eq!((remaining.kept, remaining.labels.len()), (1, 4));
            for t in &remaining.labels {
                let expected = full.labels.iter().find(|d| d.key == t.key).unwrap();
                assert_eq!((t.x, t.y), (expected.x, expected.y));
            }
        }
    }
    #[test]
    fn manual_device_chain_and_real_printed_width() {
        let p = "ZB4\nV\t7\t0\t0\t48\t38\nP\t7\tadjust\t=E+L-A2-XT01\t-A2-XT01\t20\t14\t24\t20\n";
        for text in ["XT01", "-A2-XT01", "A2-XT01", "=E+L-A2-XT01"] {
            let input = format!("{p}T\t{text}\t4\t30\t16\t33\n");
            let manual = plan(&input).unwrap();
            assert_eq!((manual.kept, manual.labels.len()), (1, 0));
        }
        let narrow = p
            .replace("48\t38", "14\t38")
            .replace("20\t14\t24", "4\t14\t8");
        let blocked = plan(&narrow).unwrap();
        assert_eq!(blocked.skipped, vec![("XT01", "行宽不足", 7, "=E+L-A2-XT01")]);
        let short = narrow.replace("\t-A2-XT01\t", "\tXT01\t");
        assert_eq!(plan(&short).unwrap().labels.len(), 1);
    }
    #[test]
    fn native_repair_precedes_new_label_in_another_view() {
        let data = concat!(
            "ZB4\nV\t1\t0\t0\t100\t50\nP\t1\tadjust\t+L-Z3\t-Z3\t35\t20\t40\t30\n",
            "V\t2\t120\t0\t170\t40\nP\t2\tauto\t+L-Z3\t142\t20\t145\t25\n",
            "V\t3\t200\t0\t260\t45\nP\t3\tnative\t+L-Z3\t-Z3\t225\t20\t229\t25\n"
        );
        let p = plan(data).unwrap();
        assert_eq!(p.labels.len(), 1);
        assert_eq!(p.labels[0].view, 1);
        let reversed = data.replace("1\t", "4\t");
        assert_eq!(plan(&reversed).unwrap().labels[0].view, 4);
    }
    #[test]
    fn native_requests_require_new_protocol_and_caption() {
        assert!(plan(&DENSE_NATIVE.replace("ZB4", "ZB3")).is_err());
        assert!(plan(&DENSE_NATIVE.replace("\t-B1\t", "\t")).is_err());
        assert!(plan(&DENSE_NATIVE.replace("\t-B1\t", "\t \t")).is_err());
    }
    #[test]
    fn native_caption_can_switch_sides_near_top() {
        let data = "ZB4\nV\t1\t0\t0\t48\t32\nP\t1\tadjust\t+L-R8\t-R8\t22\t18\t26\t31\n";
        let p = plan(data).unwrap();
        assert_eq!(p.labels.len(), 1);
        assert!(p.labels[0].y < 18.);
        let tight = data.replace("22\t18", "22\t7");
        let recovered = plan(&tight).unwrap();
        assert_eq!(recovered.labels.len(), 1);
        assert!(recovered.labels[0].y >= 2. && recovered.labels[0].y < 7.);
    }
    #[test]
    fn cabinet_outline_keeps_room_for_components() {
        let input = concat!(
            "ZB4\nV\t9\t0\t0\t120\t90\n",
            "P\t9\tauto\t+L-P7\t10\t10\t110\t80\n",
            "P\t9\tauto\t+L-M01\t30\t41\t40\t49\n",
            "P\t9\tauto\t+L-M02\t52\t41\t62\t49\n"
        );
        let closed = plan(input).unwrap();
        assert!(!closed.labels.iter().any(|d| d.tag.starts_with('M')));
        let framed = format!("{input}H\t9\t+L-P7\n");
        let open = plan(&framed).unwrap();
        assert_eq!(open.labels.len(), 3);
        assert!(open.skipped.is_empty());
        // An internal device still cannot put its label across the frame.
        let high = framed.replace("30\t41\t40\t49", "30\t68\t40\t73");
        let boundary = plan(&high).unwrap();
        assert!(!boundary.labels.iter().any(|d| d.tag == "M01" && d.y > 73.));
        assert!(plan(&framed.replace("ZB4", "ZB3")).is_err());
    }
    #[test]
    fn cabinet_in_another_view_cannot_make_an_ordinary_device_transparent() {
        let data = concat!(
            "ZB4\nV\t1\t0\t0\t80\t80\nV\t2\t100\t0\t180\t80\n",
            "H\t1\t+L-H1\nP\t2\tauto\t+L-H1\t110\t10\t170\t70\n",
            "P\t2\tauto\t+L-内件2\t122\t30\t132\t35\n"
        );
        assert!(plan(data).unwrap().labels.iter().all(|d| d.tag != "内件2"));
        assert!(plan(&data.replace("H\t1\t", "H\t3\t")).is_err());
    }
    #[test]
    fn a_second_projection_still_occupies_its_space() {
        let data = concat!(
            "ZB4\nV\t1\t0\t0\t40\t40\nV\t2\t100\t0\t180\t80\n",
            "P\t1\tnative\t+L-F9\t-F9\t15\t10\t20\t20\n",
            "P\t2\tauto\t+L-F9\t123\t35\t137\t50\n",
            "P\t2\tauto\t+L-F2\t126\t21\t134\t30\n"
        );
        let p = plan(data).unwrap();
        assert!(!p.labels.iter().any(|d| d.tag == "F2" && d.y > 30.));
    }
    #[test]
    fn aligned_detail_and_general_view_share_one_physical_body() {
        let overlap = concat!(
            "ZB4\nV\t7\t0\t0\t110\t90\n",
            "P\t7\tauto\t+柜-M23\t29.975\t27.98\t39.99\t39.04\n",
            "V\t8\t10\t12\t65\t60\n",
            "P\t8\tadjust\t+柜-M23\t-M23\t30\t28\t40\t39\n"
        );
        let combined = plan(overlap).unwrap();
        assert_eq!((combined.labels.len(), combined.skipped.len()), (1, 0));
        assert_eq!(combined.labels[0].view, 8);
        let detail =
            plan("ZB4\nV\t8\t10\t12\t65\t60\nP\t8\tadjust\t+柜-M23\t-M23\t30\t28\t40\t39\n")
                .unwrap();
        assert_eq!(
            (combined.labels[0].x, combined.labels[0].y),
            (detail.labels[0].x, detail.labels[0].y)
        );
        let different = overlap.replacen("M23", "M47", 1);
        assert!(plan(&different).unwrap().labels.iter().all(|q| q.view != 8));
    }
    #[test]
    fn pin_designations_are_not_device_names() {
        assert_eq!(
            identify("=P+A-A1-X5:-24V", false),
            Some(("=P+A-A1-X5", "X5"))
        );
        assert_eq!(identify("=P+A-XT01:L", false).unwrap().1, "XT01");
        assert!(identify("=P+A-XT01", false).is_some());
        assert!(identify("=P+A-KA1", true).is_some());
        assert!(identify("=P+A-KA1", false).is_some());
        assert!(identify("&F02+R-1k_2.A", false).is_some());
        assert!(identify("+Cabinet-供电01", false).is_some());
        assert!(identify("+Cabinet-PE", true).is_some());
        assert!(identify("+Cabinet-PE", false).is_none());
        assert!(identify("+Cabinet-12", false).is_none());
        assert!(identify("+Cabinet-12", true).is_some());
        assert!(identify("+Cabinet-Bad/1", true).is_none());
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
    fn explicit_request_beats_a_more_complete_context_view() {
        let data = format!("{VIEW}P\t8\tselected\t=L-B3:1\t11\t20\t12\t25\nV\t9\t0\t0\t100\t50\nP\t9\tcontext\t=L-B3:1\t50\t20\t51\t25\nP\t9\tcontext\t=L-B3:2\t51\t20\t52\t25\n");
        let p = plan(&data).unwrap();
        assert_eq!(p.labels.len(), 1);
        assert_eq!(p.labels[0].anchor, 11.5);
    }
    #[test]
    fn arbitrary_prefixes_and_pinned_groups() {
        let data = format!("{VIEW}P\t8\tauto\t=Test-XD12:a\t10\t20\t11\t25\nP\t8\tauto\t=Test-XD12:b\t11\t20\t12\t25\nP\t8\tauto\t=Test-断路器2\t17\t20\t18\t25\n");
        let p = plan(&data).unwrap();
        assert_eq!(p.labels.len(), 2);
        assert_eq!(p.labels[0].anchor, 11.);
        assert!(p.labels[1].y < 20.);
        assert!(plan(&data.replace("\tauto\t", "\tunknown\t")).is_err());
    }
    #[test]
    fn return_full_keys_when_a_short_tag_appears_in_separate_views() {
        let input = "ZB3\nV\t1\t0\t0\t50\t50\nP\t1\tauto\t+L-K1\t10\t10\t15\t15\nV\t2\t60\t0\t110\t50\nP\t2\tauto\t+R-K1\t70\t10\t75\t15\n";
        let p = plan(input).unwrap();
        assert_eq!(p.labels.len(), 2);
        assert_eq!((p.labels[0].view, p.labels[0].key), (1, "+L-K1"));
        assert_eq!((p.labels[1].view, p.labels[1].key), (2, "+R-K1"));
    }
    #[test]
    fn native_properties_reserve_spacing_and_manual_caption_area() {
        let row = "ZB3\nV\t1\t0\t0\t100\t60\nP\t1\tauto\t+L-FB1\t18\t20\t22\t30\nP\t1\tauto\t+L-FB2\t25\t20\t29\t30\nP\t1\tauto\t+L-FB3\t32\t20\t36\t30\n";
        let full = plan(row).unwrap();
        let partial = row.replace("auto\t+L-FB2", "native\t+L-FB2") + "O\t24\t35\t30\t38\n";
        let rest = plan(&partial).unwrap();
        assert_eq!((rest.kept, rest.labels.len()), (1, 2));
        assert_eq!(rest.labels[0].x, full.labels[0].x);
        assert_eq!(rest.labels[1].x, full.labels[2].x);
        let moved = partial + "O\t18\t35\t22\t38\n";
        assert_eq!(plan(&moved).unwrap().labels.len(), 1);
    }
    #[test]
    fn align_when_roomy_and_spread_only_where_needed() {
        let roomy = format!("{VIEW}P\t8\tauto\t+L-Q1\t10\t10\t28\t22\nP\t8\tauto\t+L-Q2\t40\t10\t58\t22\nP\t8\tauto\t+L-Q3\t70\t10\t88\t22\n");
        let p = plan(&roomy).unwrap();
        assert_eq!(p.labels.len(), 3);
        assert!(p.labels.iter().all(|l| l.x == l.anchor));
        let packed = format!("{VIEW}P\t8\tauto\t+A-QF1\t0\t10\t1\t14\nP\t8\tauto\t+A-QF2\t2\t10\t3\t14\nP\t8\tauto\t+A-QF3\t4\t10\t5\t14\n");
        let p = plan(&packed).unwrap();
        assert_eq!(p.labels.len(), 3);
        assert!(p.labels[0].x > 3.);
        assert!(p.labels.windows(2).all(|w| w[1].x - w[0].x > 7.0));
    }
    #[test]
    fn dense_articles_use_the_available_gap_and_restore_each_slot() {
        // Four sub-millimetre projections beside a wider device. The usual
        // upper baseline is occupied by another row, and two tags already exist.
        let input = concat!(
            "ZB3\nV\t1\t0\t0\t62\t65\n",
            "P\t1\tauto\t+R-S4\t20\t22\t20.63\t32\n",
            "P\t1\tauto\t+R-S3\t20.62\t22\t21.25\t32\n",
            "P\t1\tauto\t+R-S2\t21.24\t22\t21.87\t32\n",
            "P\t1\tauto\t+R-S1\t21.86\t22\t22.49\t32\n",
            "P\t1\tauto\t+R-B1\t24\t21.8\t26.5\t31.6\n",
            "P\t1\tauto\t+R-P1:a\t29\t24\t32\t29\n",
            "P\t1\tauto\t+R-P2:a\t33\t24\t36\t29\n",
            "P\t1\tauto\t+R-STOP3\t36\t24\t37\t29\n",
            "P\t1\tcontext\t+R-D9\t22\t39\t50\t45\n",
            "T\tP1\t30.8\t34\t34.1\t37.8\n",
            "T\tP2\t30.8\t17.8\t34.1\t21.6\n",
            "T\tNote\t41.2\t16\t45\t19.9\n"
        );
        let full = plan(input).unwrap();
        assert_eq!(
            (full.labels.len(), full.kept, full.skipped.len()),
            (6, 2, 0)
        );
        let mut labelled = input.to_owned();
        for a in &full.labels {
            let hw = text_width(a.tag) / 2.;
            assert!(a.y + 2. < 39.);
            assert!(full
                .labels
                .iter()
                .filter(|b| b.key != a.key)
                .all(|b| !caption(a.tag, a.x, a.y).overlaps(caption(b.tag, b.x, b.y))));
            labelled += &format!(
                "T\t{}\t{}\t{}\t{}\t{}\n",
                a.tag,
                a.x - hw,
                a.y - 1.883,
                a.x + hw,
                a.y + 1.883
            );
        }
        assert_eq!(
            full.labels
                .iter()
                .filter(|a| a.tag.starts_with('S') && a.tag.len() == 2 && a.y < 22.)
                .count(),
            2
        );
        assert!(plan(&labelled).unwrap().labels.is_empty());
        for tag in &full.labels {
            let without = labelled
                .lines()
                .filter(|s| !s.starts_with(&format!("T\t{}\t", tag.tag)))
                .collect::<Vec<_>>()
                .join("\n");
            let restored = plan(&without).unwrap();
            assert_eq!((restored.kept, restored.labels.len()), (7, 1));
            let a = &restored.labels[0];
            assert_eq!((a.key, a.x, a.y), (tag.key, tag.x, tag.y));
        }
    }

    #[test]
    fn match_a_nearby_baseline_without_following_unrelated_labels() {
        let input = concat!(
            "ZB3\nV\t1\t0\t0\t70\t50\n",
            "P\t1\tauto\t+L-B1\t5\t12\t10\t22\n",
            "P\t1\tauto\t+L-B2\t13\t12\t17\t22\n",
            "T\tB2\t13\t26.5\t17\t30.5\n"
        );
        let p = plan(input).unwrap();
        assert_eq!(p.labels[0].y, 28.5);
        let far = input.replace("26.5", "29.5").replace("30.5", "33.5");
        assert_eq!(plan(&far).unwrap().labels[0].y, 28.8);
    }

    #[test]
    fn protected_text_and_overlapping_bodies_report_separate_reasons() {
        let input = concat!(
            "ZB3\nV\t1\t0\t0\t60\t70\n",
            "P\t1\tauto\t+R-S1\t10\t10\t13\t14\n",
            "P\t1\tauto\t+R-S2\t11\t10\t15\t14\n",
            "P\t1\tauto\t+R-S3\t26\t40\t30\t46\n",
            "O\t22\t50\t35\t55\n",
            "P\t1\tauto\t+R-B3\t10\t61\t15\t66\n"
        );
        let p = plan(input).unwrap();
        assert!(p.labels.is_empty());
        assert_eq!(p.skipped.len(), 4);
        assert!(p.skipped.contains(&("S2", "投影重叠", 1, "+R-S2")));
        assert!(p.skipped.contains(&("S3", "文字或引线受阻", 1, "+R-S3")));
        assert!(p.skipped.contains(&("B3", "视图边界", 1, "+R-B3")));
    }

    #[test]
    fn review_keeps_overlapping_tags_with_their_own_view_and_device() {
        let input = concat!(
            "ZB6\nV\t11\t0\t0\t60\t70\nV\t27\t70\t0\t130\t70\n",
            "P\t11\tauto\t+R-S1\t10\t10\t13\t14\n",
            "P\t11\tauto\t+R-S2\t11\t10\t15\t14\n",
            "P\t27\tauto\t+T-S1\t80\t10\t83\t14\n",
            "P\t27\tauto\t+T-S2\t81\t10\t85\t14\n"
        );
        let result = plan(input).unwrap();
        assert!(result.skipped.contains(&("S2", "投影重叠", 11, "+R-S2")));
        assert!(result.skipped.contains(&("S2", "投影重叠", 27, "+T-S2")));
        assert_eq!(result.skipped, plan(&input.replace("ZB6", "ZB5")).unwrap().skipped);
    }

    #[test]
    fn sloping_leaders_are_checked_against_their_actual_path() {
        let r = Rect {
            l: 4.,
            b: 4.,
            r: 6.,
            t: 6.,
        };
        assert!(r.crosses(1., 1., 10., 10.));
        assert!(r.crosses(5., 9., 5., 1.));
        assert!(!r.crosses(1., 1., 14., 7.));
        assert!(!r.crosses(5., 6.5, 9., 6.5));
    }

    #[test]
    fn invalid_projection_stops_the_request() {
        assert!(plan("ZB2\nV\t1\t0\t0\tNaN\t50\n").is_err());
        assert!(plan("ZB1\n").is_err());
    }
}
