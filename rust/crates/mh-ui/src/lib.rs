//! The Hub's window. One view tree, the same on Windows and on the Mac, drawn by GPUI (Apache-2.0)
//! instead of a browser engine.
//!
//! What is here is the frame and the home page: the rail, the toolbar, the billboard, the cards,
//! the skeleton that stands in while the catalog is read, and the motion the owner approved. What
//! is not here yet is every other page, and the install path behind the buttons; both are named
//! in the report that came with this milestone.

pub mod assets;
pub mod color;
pub mod fonts;
pub mod hub;

pub use hub::{
    frame_report, frame_summary, frames_drawn,
    BuilderSource, CatalogSource, Hub, HubEvent, InstallSource, InstallView, InstalledSource,
    NoticeSource, ReportSource, ScreenshotSource,
};
