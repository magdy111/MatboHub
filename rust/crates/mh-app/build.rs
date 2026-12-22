//! The Windows build stamps the Hub's own icon into the exe.
//!
//! Without this the exe wears the default program icon in Explorer, in the taskbar and in the
//! Start menu, which reads as an unfinished app. The icon is the one the owner approved and the
//! WebView build already ships, taken from the repo rather than copied, so the two builds cannot
//! drift apart.

fn main() {
    #[cfg(windows)]
    {
        let icon = std::path::Path::new("../../../src/MatboHub.Windows/Assets/hub.ico");
        println!("cargo:rerun-if-changed={}", icon.display());
        if icon.is_file() {
            let mut resource = winresource::WindowsResource::new();
            resource.set_icon(icon.to_str().unwrap_or("hub.ico"));
            resource.set("ProductName", "MatboHub");
            if let Err(error) = resource.compile() {
                // A missing resource compiler must not fail the build: the app still works, it
                // only wears the wrong icon, and the log says so.
                println!("cargo:warning=the icon was not stamped in: {error}");
            }
        } else {
            println!("cargo:warning=the Hub's icon is not where it was expected: {}", icon.display());
        }
    }
}
