use plaindesk_core::Partition;

use super::Area;

pub struct ImageViewport {
    pub width: f32,
    pub height: f32,
}

pub struct ImagePartitionFit<'a> {
    pub split_id: &'a str,
    pub ratio: f64,
    pub limited: bool,
}

pub fn fit_image_partition<'a>(
    root: &'a Partition,
    pane_id: &str,
    viewport: &ImageViewport,
    aspect: f32,
) -> Option<ImagePartitionFit<'a>> {
    let (parent, area, is_first) = parent_of(root, Area::FULL, pane_id)?;
    let split = parent.split.as_ref()?;
    let width = area.width * viewport.width;
    let height = area.height * viewport.height;
    let (available, desired) = if split.side_by_side {
        (width, height * aspect)
    } else {
        (height, width / aspect)
    };
    if !available.is_finite() || available <= 0.0 || !desired.is_finite() || desired <= 0.0 {
        return None;
    }
    // Preserve usable space for both sides of the split, including at extreme aspect ratios.
    let min_share = (96.0 / available).clamp(0.05, 0.5);
    let requested = desired / available;
    let share = requested.clamp(min_share, 1.0 - min_share);
    let ratio = f64::from(if is_first { share } else { 1.0 - share });
    Some(ImagePartitionFit {
        split_id: &parent.id,
        ratio,
        limited: (requested - share).abs() * available > 1.0,
    })
}

fn parent_of<'a>(node: &'a Partition, area: Area, id: &str) -> Option<(&'a Partition, Area, bool)> {
    let split = node.split.as_ref()?;
    if split.first.id == id {
        return Some((node, area, true));
    }
    if split.second.id == id {
        return Some((node, area, false));
    }
    let (first, second) = area.split(split.side_by_side, split.ratio);
    parent_of(&split.first, first, id).or_else(|| parent_of(&split.second, second, id))
}

#[cfg(test)]
mod tests {
    use super::*;
    use plaindesk_core::{PartitionKind, PartitionSplit};

    fn split(side_by_side: bool, image_first: bool) -> (Partition, String) {
        let mut root = Partition::new(PartitionKind::Notes);
        let image = Partition::new(PartitionKind::Image);
        let id = image.id.clone();
        let notes = Partition::new(PartitionKind::Notes);
        let (first, second) = if image_first {
            (image, notes)
        } else {
            (notes, image)
        };
        root.split = Some(PartitionSplit {
            side_by_side,
            ratio: 0.5,
            first: Box::new(first),
            second: Box::new(second),
        });
        (root, id)
    }

    const VIEWPORT: ImageViewport = ImageViewport {
        width: 1000.0,
        height: 800.0,
    };

    #[test]
    fn fits_a_right_image_to_the_full_height_of_its_partition() {
        let (root, image) = split(true, false);
        let result = fit_image_partition(&root, &image, &VIEWPORT, 0.75).unwrap();
        assert_eq!(result.split_id, root.id);
        assert!(!result.limited);
        assert!((result.ratio - 0.4).abs() < 0.001);
    }

    #[test]
    fn fits_an_upper_image_with_a_horizontal_divider() {
        let (root, image) = split(false, true);
        let result = fit_image_partition(&root, &image, &VIEWPORT, 3.0).unwrap();
        assert!(!result.limited);
        assert!((result.ratio - 0.416_667).abs() < 0.001);
    }

    #[test]
    fn extreme_aspect_keeps_space_for_the_neighbor() {
        let (root, image) = split(true, true);
        let result = fit_image_partition(&root, &image, &VIEWPORT, 15.0).unwrap();
        assert!(result.limited);
        assert!((1.0 - result.ratio) * f64::from(VIEWPORT.width) >= 95.99);
        assert!(fit_image_partition(&root, &root.id, &VIEWPORT, 1.0).is_none());
    }
}
