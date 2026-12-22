//! The pictures and the catalog the Hub carries inside itself, so a fresh install has a real home
//! page on the first frame, before anything has been downloaded.
//!
//! They are the same files the WebView build ships today, taken from the repo rather than fetched,
//! because the owner's rule is that the app must work with nothing installed beside it.

/// The catalog as published in the repo at the time this build was made. A newer one replaces it
/// at runtime once it has been fetched and checked.
pub const CATALOG_JSON: &[u8] = include_bytes!("../assets/catalog.json");

/// Which art files belong to a catalog id. The Hub ships under two ids because it was renamed.
fn art_key(app_id: &str) -> &str {
    match app_id {
        "matbo-hub" | "appshub" => "matbohub",
        "transfer" | "teleport" => "transfer",
        "project-archiver" => "project-archiver",
        "video-assets" => "video-assets",
        "fcp-archiver" => "fcp-archiver",
        other => other,
    }
}

/// The picture on a card.
pub fn card_art(app_id: &str) -> Option<&'static [u8]> {
    match art_key(app_id) {
        "matbohub" => Some(include_bytes!("../assets/img/matbohub-card.png")),
        "transfer" => Some(include_bytes!("../assets/img/transfer-card.png")),
        "project-archiver" => Some(include_bytes!("../assets/img/project-archiver-card.png")),
        "video-assets" => Some(include_bytes!("../assets/img/video-assets-card.png")),
        "fcp-archiver" => Some(include_bytes!("../assets/img/fcp-archiver-card.png")),
        _ => None,
    }
}

/// The picture behind the billboard.
pub fn hero_art(app_id: &str) -> Option<&'static [u8]> {
    match art_key(app_id) {
        "matbohub" => Some(include_bytes!("../assets/img/matbohub-hero.png")),
        "transfer" => Some(include_bytes!("../assets/img/transfer-hero.png")),
        "project-archiver" => Some(include_bytes!("../assets/img/project-archiver-hero.png")),
        "video-assets" => Some(include_bytes!("../assets/img/video-assets-hero.png")),
        "fcp-archiver" => Some(include_bytes!("../assets/img/fcp-archiver-hero.png")),
        _ => None,
    }
}

/// The small icon in a card's strip.
pub fn icon(app_id: &str) -> Option<&'static [u8]> {
    match art_key(app_id) {
        "matbohub" => Some(include_bytes!("../assets/img/matbohub-256.png")),
        "transfer" => Some(include_bytes!("../assets/img/transfer-256.png")),
        "project-archiver" => Some(include_bytes!("../assets/img/project-archiver-256.png")),
        "video-assets" => Some(include_bytes!("../assets/img/video-assets-256.png")),
        "fcp-archiver" => Some(include_bytes!("../assets/img/fcp-archiver-256.png")),
        _ => None,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_app_in_the_catalog_has_a_card_and_an_icon() {
        let catalog = mh_core::catalog::Catalog::parse(CATALOG_JSON).unwrap();
        for app in &catalog.apps {
            assert!(card_art(&app.id).is_some(), "{} has no card art", app.id);
            assert!(icon(&app.id).is_some(), "{} has no icon", app.id);
        }
    }

    #[test]
    fn a_renamed_app_still_finds_its_pictures() {
        assert!(card_art("appshub").is_some());
        assert!(hero_art("teleport").is_some());
        assert!(card_art("something-new").is_none());
    }

    #[test]
    fn the_pictures_are_real_pngs() {
        for bytes in [card_art("matbo-hub").unwrap(), icon("matbo-hub").unwrap()] {
            assert_eq!(&bytes[1..4], b"PNG", "the embedded art must be a PNG");
        }
    }
}
