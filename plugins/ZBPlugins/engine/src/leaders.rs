//! Keep labels clear of duct edges. Only generated groups recognised by
//! the host can be re-aligned. Hand-placed annotations stay fixed.
use super::*;

fn horizontal(a: Rect) -> bool {
    a.width() > 3. * (a.t - a.b)
}

// Ink has a narrower footprint than the spacing reserved between two labels.
// An arrow may cross a duct edge, but a glyph must not sit on that edge.
pub(super) fn on_duct_edge(guides: &[Rect], area: Rect, height: f64) -> bool {
    let pad = 0.55 * height / LABEL_HEIGHT - 0.18;
    let ink = Rect {
        l: area.l + pad,
        r: area.r - pad,
        b: area.y() - 0.62 * height,
        t: area.y() + 0.62 * height,
    };
    guides
        .iter()
        .any(|a| ink.overlaps(*a) && (ink.l < a.l || ink.r > a.r || ink.b < a.b || ink.t > a.t))
}

impl<'r, 'a> Lane<'r, 'a> {
    fn single(upper: bool, edge: f64, y: f64, guides: &'r [Rect]) -> Self {
        Self {
            members: vec![],
            centres: vec![],
            upper,
            fits: true,
            y,
            elbow: edge + if upper { 1.0 } else { -0.95 },
            guides,
        }
    }
    pub(super) fn align_duct(&mut self, bands: &'r [Rect], row: Rect, solids: &[Rect], view: Rect) {
        self.guides = bands;
        let edge = if self.upper { row.t } else { row.b };
        let fits = |a: &Rect| {
            let y = a.y();
            horizontal(*a)
                && (a.r.min(row.r) - a.l.max(row.l)) > row.width() * 0.5
                && a.t - a.b >= 4.25
                && (y - self.y).abs() <= 2.7
                && if self.upper {
                    y >= edge + 2.95
                } else {
                    y <= edge - 2.95
                }
                && y - 2. >= view.b
                && y + 2. <= view.t
                && self.members.iter().zip(&self.centres).all(|(d, &x)| {
                    let new = caption(d.printed, x, y);
                    let old = caption(d.printed, x, self.y);
                    !solids.iter().any(|b| new.overlaps(*b) && !old.overlaps(*b))
                })
        };
        if let Some(band) = bands
            .iter()
            .filter(|a| fits(a))
            .min_by(|a, b| (a.y() - self.y).abs().total_cmp(&(b.y() - self.y).abs()))
        {
            let gap = if self.upper {
                band.b - edge
            } else {
                edge - band.t
            };
            self.y = if gap >= 5.2 {
                edge + (gap / 2.).max(2.95) * if self.upper { 1. } else { -1. }
            } else {
                band.y()
            };
            if (self.y - edge).abs() < 3.7 {
                self.elbow = edge + if self.upper { 1.0 } else { -0.95 };
            }
        }
    }
}

// A free duct on the outside of a compact row is preferable to taking
// every other position in the gap shared with the next rail. Place the
// whole row in a single pass, or keep the usual alternating layout.
pub(super) fn outer_row<'a>(
    row: &[Device<'a>],
    body: Rect,
    view: Rect,
    solids: &[Rect],
    obstacles: &[Rect],
    guides: &[Rect],
) -> Option<Vec<Label<'a>>> {
    if row.len() < 3
        || row
            .iter()
            .any(|d| d.adjust || d.existing || d.context || d.has_pin || d.blocked.is_some())
    {
        return None;
    }
    let devices: Vec<_> = row.iter().collect();
    for &band in guides
        .iter()
        .filter(|b| horizontal(**b) && b.t - b.b >= 4.25 && b.l < body.l && b.r > body.r)
    {
        let upper = band.y() > body.t;
        let edge = if upper { body.t } else { body.b };
        let delta = if upper {
            band.y() - edge
        } else {
            edge - band.y()
        };
        if !(2.95..=6.8).contains(&delta) {
            continue;
        }
        let other = if upper {
            Rect {
                b: band.t,
                t: band.t + 4.,
                ..band
            }
        } else {
            Rect {
                b: band.b - 4.,
                t: band.b,
                ..band
            }
        };
        if solids
            .iter()
            .any(|s| s.overlaps(other) && s.width() < band.width() * 0.8)
        {
            continue;
        }
        let slot = Rect {
            l: band.l.max(view.l),
            r: band.r.min(view.r),
            ..view
        };
        let lane = Lane::single(upper, edge, band.y(), guides);
        for height in [LABEL_HEIGHT, 2., 1.9, 1.8, 1.7] {
            let widths: Vec<_> = devices
                .iter()
                .map(|d| pitch(d) * height / LABEL_HEIGHT)
                .collect();
            if widths.iter().sum::<f64>() + 1. > slot.width() {
                continue;
            }
            let mut trial = vec![];
            for (d, x) in devices.iter().zip(label_centres(&devices, &widths, slot)) {
                if (d.bounds.x() - x).abs() > 4. {
                    break;
                }
                let Ok(t) = lane.try_sized(d, (x, height), view, obstacles, &trial) else {
                    break;
                };
                trial.push(t);
            }
            if trial.len() == row.len() {
                return Some(trial);
            }
        }
    }
    None
}

// A wide component can have a clear area at either end even when its
// centre faces a nearby row. Keep the text within the component's span.
pub(super) fn wide_slot<'a>(
    d: &Device<'a>,
    view: Rect,
    obstacles: &[Rect],
    placed: &[Label<'a>],
    guides: &[Rect],
) -> Option<Label<'a>> {
    let width = d.bounds.width();
    if d.adjust || width < 3. * pitch(d) || width < 3. * (d.bounds.t - d.bounds.b) {
        return None;
    }
    let limit = (width / 2. - pitch(d) / 2.).min(18.);
    for step in 0..=(limit * 2.).floor() as i32 {
        let more_above = view.t - d.bounds.t >= d.bounds.b - view.b;
        for top in [more_above, !more_above] {
            let edge = if top { d.bounds.t } else { d.bounds.b };
            for (gap, height) in [
                (4.35, LABEL_HEIGHT),
                (3.85, LABEL_HEIGHT),
                (5.1, LABEL_HEIGHT),
                (2.2, 1.7),
            ] {
                let lane = Lane::single(top, edge, edge + if top { gap } else { -gap }, guides);
                for dx in [step as f64 / 2., step as f64 / -2.] {
                    if let Ok(t) =
                        lane.try_sized(d, (d.bounds.x() + dx, height), view, obstacles, placed)
                    {
                        return Some(t);
                    }
                }
            }
        }
    }
    None
}

// A stepped outline can leave free space between the shorter item and
// a neighbouring duct. Try its actual edge before moving any annotations.
pub(super) fn gap_slot<'a>(
    d: &Device<'a>,
    upper: bool,
    view: Rect,
    obstacles: &[Rect],
    placed: &[Label<'a>],
    guides: &[Rect],
) -> Option<Label<'a>> {
    for top in [upper, !upper] {
        let edge = if top { d.bounds.t } else { d.bounds.b };
        let near = guides
            .iter()
            .filter(|b| horizontal(**b) && d.bounds.x() > b.l && d.bounds.x() < b.r)
            .map(|b| if top { b.b - edge } else { edge - b.t })
            .filter(|h| *h > 0.)
            .min_by(f64::total_cmp);
        let Some(space) = near.filter(|h| (5.2..=13.6).contains(h)) else {
            continue;
        };
        let y = edge + (space / 2.).max(2.95) * if top { 1. } else { -1. };
        let lane = Lane::single(top, edge, y, guides);
        for shift in [0., -0.75, 0.75, -1.5, 1.5, -2.25, 2.25, -3., 3.] {
            if let Ok(t) = lane.try_label(d, d.bounds.x() + shift, view, obstacles, placed) {
                return Some(t);
            }
        }
    }
    None
}

// Inherit a nearby hand-placed baseline if a free slot exists next to it.
// Use the exact frame and text edges: half-millimetre steps can miss the slot.
pub(super) fn adjacent<'a>(
    row: &[Device<'a>],
    d: &Device<'a>,
    view: Rect,
    obstacles: &[Rect],
    placed: &[Label<'a>],
    guides: &[Rect],
) -> Option<Label<'a>> {
    let half = text_width(d.printed) / 2. + 0.55;
    let mut captions: Vec<_> = row
        .iter()
        .filter_map(|other| other.caption)
        .chain(placed.iter().map(Label::area))
        .filter(|a| (a.x() - d.bounds.x()).abs() < 15.)
        .collect();
    captions.sort_by(|a, b| {
        (a.x() - d.bounds.x())
            .abs()
            .total_cmp(&(b.x() - d.bounds.x()).abs())
    });
    for a in captions {
        let upper = a.y() > d.bounds.t;
        let edge = if upper { d.bounds.t } else { d.bounds.b };
        let gap = (a.y() - edge).abs();
        if !(2.95..=8.5).contains(&gap) || (!upper && a.y() >= d.bounds.b) {
            continue;
        }
        let lane = Lane::single(upper, edge, a.y(), guides);
        let candidates = [
            d.bounds.x(),
            a.l - half - 0.12,
            a.r + half + 0.12,
            view.l + half + 0.12,
            view.r - half - 0.12,
        ];
        for x in candidates {
            if (x - d.bounds.x()).abs() > 6.0 || (a.x() - d.bounds.x()) * (a.x() - x) <= 0. {
                continue;
            }
            if let Ok(t) = lane.try_label(d, x, view, obstacles, placed) {
                return Some(t);
            }
        }
        // Use a vertical duct at the end of a strip only when it can
        // contain the whole tag with clearance and at a legible size.
        if !d.adjust {
            for band in guides
                .iter()
                .filter(|b| !horizontal(**b) && a.y() > b.b && a.y() < b.t)
            {
                let x = band.x();
                if (x - d.bounds.x()).abs() > 6. || (a.x() - d.bounds.x()) * (a.x() - x) <= 0. {
                    continue;
                }
                let height = (((band.width() - 0.44) * LABEL_HEIGHT / text_width(d.printed) * 10.)
                    .floor()
                    / 10.)
                    .min(LABEL_HEIGHT);
                if height >= 1.5 {
                    if let Ok(t) = lane.try_sized(d, (x, height), view, obstacles, placed) {
                        return Some(t);
                    }
                }
            }
        }
    }
    None
}

// Match neighbouring generated labels to a clear duct centre. Never move
// a handwritten caption, a different selection or a previously fitted tag.
pub(super) fn align_existing<'a>(
    row: &[Device<'a>],
    view: Rect,
    obstacles: &[Rect],
    placed: &mut Vec<Label<'a>>,
    start: usize,
    guides: &[Rect],
) {
    for d in row
        .iter()
        .filter(|d| d.managed && !d.context && d.blocked.is_none())
    {
        let Some(old) = d.caption else { continue };
        if placed[start..].iter().any(|a| a.key == d.key) {
            continue;
        }
        let upper = old.y() > d.bounds.t;
        let edge = if upper { d.bounds.t } else { d.bounds.b };
        let Some(guide) = guides
            .iter()
            .filter(|b| {
                horizontal(**b)
                    && b.l < old.l
                    && b.r > old.r
                    && b.t - b.b >= 4.25
                    && (b.y() - old.y()).abs() <= 2.65
                    && if upper {
                        b.y() >= edge + 2.95
                    } else {
                        b.y() <= edge - 2.95
                    }
            })
            .min_by(|a, b| (a.y() - old.y()).abs().total_cmp(&(b.y() - old.y()).abs()))
        else {
            continue;
        };
        if (guide.y() - old.y()).abs() < 0.05 {
            continue;
        }
        let lane = Lane::single(upper, edge, guide.y(), guides);
        let mut fixed = obstacles.to_vec();
        let Some(index) = fixed.iter().position(|a| *a == old) else {
            continue;
        };
        fixed.swap_remove(index);
        if let Ok(t) = lane.try_label(d, old.x(), view, &fixed, &placed[start..]) {
            placed.push(t);
        }
    }
}

// Refit only one side of this row as a unit. Preserve the other side, all
// hand-positioned labels, and any previous successful rows. The new packing
// must restore every movable member before it can replace the old placement.
pub(super) fn repack<'a>(
    lane: &Lane<'_, 'a>,
    row: &[Device<'a>],
    missing: &Device<'a>,
    view: Rect,
    obstacles: &[Rect],
    placed: &mut Vec<Label<'a>>,
    start: usize,
) -> bool {
    let on_side = |y: f64| {
        if lane.upper {
            y > missing.bounds.t
        } else {
            y < missing.bounds.b
        }
    };
    let mut members = vec![];
    let mut moving = vec![];
    for d in row {
        if d.context || d.blocked.is_some() {
            continue;
        }
        if d.key == missing.key {
            members.push(d);
            continue;
        }
        if let Some(label) = placed[start..].iter().find(|z| z.key == d.key) {
            if on_side(label.y) && (label.y - lane.y).abs() <= 2.25 {
                members.push(d);
                if let Some(old) = d.caption.filter(|_| d.managed) {
                    moving.push(old);
                }
            }
        } else if d.managed {
            if let Some(a) = d
                .caption
                .filter(|a| on_side(a.y()) && (a.y() - lane.y).abs() <= 2.25)
            {
                members.push(d);
                moving.push(a);
            }
        }
    }
    if members.len() < 2 || members.len() > 64 {
        return false;
    }
    let mut fixed = obstacles.to_vec();
    for area in moving {
        let Some(index) = fixed.iter().position(|a| *a == area) else {
            return false;
        };
        fixed.swap_remove(index);
    }
    let moved = |t: &Label<'a>| members.iter().any(|d| d.key == t.key);
    let keep: Vec<_> = placed[start..]
        .iter()
        .filter(|z| !moved(z))
        .cloned()
        .collect();
    let band = lane
        .guides
        .iter()
        .filter(|b| {
            horizontal(**b)
                && (b.y() - lane.y).abs() < 0.01
                && members
                    .iter()
                    .all(|d| b.l <= d.bounds.x() && d.bounds.x() <= b.r)
        })
        .max_by(|a, b| a.width().total_cmp(&b.width()));
    let mut slot = view;
    if let Some(b) = band {
        slot.l = slot.l.max(b.l);
        slot.r = slot.r.min(b.r);
    }
    for (height, space) in [
        (LABEL_HEIGHT, 0.65),
        (LABEL_HEIGHT, 0.25),
        (LABEL_HEIGHT, 0.),
        (2., 0.),
    ] {
        if height < LABEL_HEIGHT && (band.is_none() || members.iter().any(|d| d.adjust)) {
            continue;
        }
        let widths: Vec<_> = members
            .iter()
            .map(|d| {
                if height == LABEL_HEIGHT {
                    pitch(d) + space
                } else {
                    (text_width(d.printed) + 1.12) * height / LABEL_HEIGHT
                }
            })
            .collect();
        if widths.iter().sum::<f64>() + 1. > slot.width() {
            continue;
        }
        let centres = label_centres(&members, &widths, slot);
        let mut trial = keep.clone();
        for (&d, x) in members.iter().zip(centres) {
            if (d.bounds.x() - x).abs() > 8. || d.caption.is_some_and(|a| (a.x() - x).abs() > 5.) {
                break;
            }
            let Ok(t) = lane.try_sized(d, (x, height), view, &fixed, &trial) else {
                break;
            };
            trial.push(t);
        }
        if trial.len() == keep.len() + members.len() {
            placed.truncate(start);
            placed.extend(trial);
            return true;
        }
    }
    false
}

#[cfg(test)]
mod tests {
    use super::*;

    const STRIP: &str = concat!(
        "ZB5\nV\t7\t0\t0\t24\t28\n",
        "B\t7\t0\t17.5\t24\t22.5\n",
        "P\t7\tauto\t+L-T01:1\t7\t10\t9\t15\n",
        "P\t7\tauto\t+L-T02:1\t11\t10\t13\t15\n",
        "P\t7\tauto\t+L-T03:1\t15\t10\t17\t15\n",
        "T\tT01\t5.5\t19.1\t10.5\t22.9\n",
        "T\tT03\t13.5\t19.1\t18.5\t22.9\n",
        "O\t0\t0\t24\t9.95\n",
    );
    const GROUPS: &str = "R\t7\t+L-T01\nR\t7\t+L-T03\n";

    #[test]
    fn a_clear_channel_can_fit_a_missing_tag_between_two_generated_groups() {
        let request = format!("{STRIP}{GROUPS}");
        let p = plan(&request).unwrap();
        assert_eq!(p.kept, 2);
        assert_eq!(
            p.labels.iter().map(|t| t.tag).collect::<Vec<_>>(),
            ["T01", "T02", "T03"]
        );
        assert!(p.skipped.is_empty());
        assert!(p
            .labels
            .iter()
            .all(|t| t.y == 20. && t.edge == 15. && t.elbow > t.edge));
        assert!(p
            .labels
            .windows(2)
            .all(|w| !w[0].area().overlaps(w[1].area())));
    }

    #[test]
    fn a_handwritten_or_unselected_neighbour_is_never_repacked() {
        for input in [
            STRIP.to_owned(),
            format!("{STRIP}{GROUPS}").replace("auto\t+L-T03", "context\t+L-T03"),
        ] {
            let p = plan(&input).unwrap();
            assert!(!p.labels.iter().any(|t| t.tag == "T03"));
            assert!(p.labels.iter().all(|t| !t.area().overlaps(Rect {
                l: 13.5,
                r: 18.5,
                b: 19.1,
                t: 22.9
            })));
        }
    }

    #[test]
    fn repacking_cannot_discard_an_obstacle_or_emit_a_partial_row() {
        let input = format!("{STRIP}{GROUPS}O\t0\t17.5\t24\t22.5\n");
        let p = plan(&input).unwrap();
        assert_eq!(p.kept, 2);
        assert!(p.labels.is_empty());
        assert_eq!(p.skipped.len(), 1);
        assert_eq!(p.skipped[0].0, "T02");
    }

    #[test]
    fn dense_outer_row_stays_on_one_side_without_clipping() {
        let mut input = String::from("ZB5\nV\t9\t0\t0\t54\t30\nB\t9\t2\t5.5\t52\t10.5\n");
        for i in 0..8 {
            let x = 6 + 6 * i;
            input += &format!("P\t9\tauto\t+FRAME-CN0{i}\t{}\t13\t{}\t15\n", x - 1, x + 1);
        }
        let p = plan(&input).unwrap();
        assert_eq!(p.labels.len(), 8);
        for a in &p.labels {
            assert_eq!(a.y, 8.);
            assert!((1.5..=LABEL_HEIGHT).contains(&a.height));
            assert!(a.area().l > 2. && a.area().r < 52.);
        }
        assert!(p
            .labels
            .windows(2)
            .all(|w| !w[0].area().overlaps(w[1].area())));
    }

    #[test]
    fn thin_space_under_a_wide_part_keeps_the_arrow_near_its_centre() {
        let input =
            "ZB5\nV\t1\t0\t0\t80\t38\nP\t1\tauto\t+L-B01\t8\t28\t72\t32\nO\t0\t20\t80\t24\n";
        let p = plan(input).unwrap();
        let t = &p.labels[0];
        assert_eq!(t.x, 40.);
        assert!(t.area().b > 24. && t.area().t < 28. && t.y < t.elbow && t.elbow < t.edge);
        assert!(t.height >= 1.5);
    }

    #[test]
    fn vertical_channel_preserves_ink_clearance() {
        let guides = [Rect {
            l: 3.,
            r: 8.,
            b: 0.,
            t: 70.,
        }];
        assert!(on_duct_edge(
            &guides,
            caption("END1", 5.5, 45.),
            LABEL_HEIGHT
        ));
        assert!(!on_duct_edge(
            &guides,
            sized_caption("END1", 5.5, 45., 1.5),
            1.5
        ));
        assert!(on_duct_edge(
            &guides,
            sized_caption("END1", 5.8, 45., 1.5),
            1.5
        ));
    }

    #[test]
    fn ownership_and_guides_require_the_current_version_and_view() {
        assert!(plan(&format!("{STRIP}{GROUPS}{GROUPS}")).is_err());
        assert!(plan(&format!("{STRIP}R\t8\t+L-T01\n")).is_err());
        assert!(plan("ZB4\nV\t7\t0\t0\t80\t60\nR\t7\t+L-T01\n").is_err());
        assert!(plan("ZB4\nV\t7\t0\t0\t80\t60\nB\t7\t0\t0\t50\t4\n").is_err());
        assert!(plan("ZB5\nB\t8\t2\t2\t50\t6\n").is_err());
        assert!(plan("ZB5\nV\t7\t0\t0\t80\t60\nB\t7\t2\t2\t50\tinf\n").is_err());
    }
}
