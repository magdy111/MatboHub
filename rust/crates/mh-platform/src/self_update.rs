//! Updating the Hub itself.
//!
//! A program cannot replace the files it is running from, so the last step is done by a small
//! script that outlives the Hub: it waits for this process to end, puts the new build where the
//! old one was, and starts it again. This module writes that script and says where it goes; the
//! download and the check are the engine's, the same ones used for any other app.
//!
//! The script is written to a file and run from there rather than passed as one long command,
//! because a command line that long is a command line a shell can mangle.

use std::path::{Path, PathBuf};

/// What the swap has to do, in the order it does it.
#[derive(Debug, Clone)]
pub struct Swap {
    /// The Hub's own file: the exe on Windows, the bundle on macOS.
    pub target: PathBuf,
    /// Where the new build has been unpacked and is waiting.
    pub staged: PathBuf,
    /// What to start when the swap is done.
    pub relaunch: PathBuf,
}

impl Swap {
    /// The file the script lives in, next to the staged build.
    pub fn script_path(&self) -> PathBuf {
        self.staged
            .parent()
            .unwrap_or(Path::new("."))
            .join(if cfg!(windows) { "swap.cmd" } else { "swap.sh" })
    }

    /// The script itself, written for this platform.
    pub fn script(&self) -> String {
        let target = quote(&self.target);
        let staged = quote(&self.staged);
        let relaunch = quote(&self.relaunch);
        if cfg!(windows) {
            // `timeout` waits without a console window; the retry loop covers the moment between
            // this process leaving and the file handle being free.
            format!(
                "@echo off\r\n\
                 rem The Hub replaced itself. This file is deleted once it has done its work.\r\n\
                 timeout /t 2 /nobreak >nul\r\n\
                 set tries=0\r\n\
                 :again\r\n\
                 move /y {staged} {target} >nul 2>&1\r\n\
                 if errorlevel 1 (\r\n\
                   set /a tries+=1\r\n\
                   if %tries% lss 30 (\r\n\
                     timeout /t 1 /nobreak >nul\r\n\
                     goto again\r\n\
                   )\r\n\
                   exit /b 1\r\n\
                 )\r\n\
                 start \"\" {relaunch}\r\n\
                 del \"%~f0\"\r\n"
            )
        } else {
            format!(
                "#!/bin/sh\n\
                 # The Hub replaced itself. This file is deleted once it has done its work.\n\
                 set -e\n\
                 sleep 2\n\
                 tries=0\n\
                 while [ \"$tries\" -lt 30 ]; do\n\
                   if rm -rf {target} && cp -R {staged} {target}; then\n\
                     open {relaunch}\n\
                     rm -f \"$0\"\n\
                     exit 0\n\
                   fi\n\
                   tries=$((tries + 1))\n\
                   sleep 1\n\
                 done\n\
                 exit 1\n"
            )
        }
    }

    /// Writes the script and makes it runnable.
    pub fn write(&self) -> std::io::Result<PathBuf> {
        let path = self.script_path();
        if let Some(parent) = path.parent() {
            std::fs::create_dir_all(parent)?;
        }
        std::fs::write(&path, self.script())?;
        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            let mut mode = std::fs::metadata(&path)?.permissions();
            mode.set_mode(0o755);
            std::fs::set_permissions(&path, mode)?;
        }
        Ok(path)
    }

    /// The command that runs the script, detached from the Hub so it survives it.
    pub fn command(&self) -> (String, Vec<String>) {
        let path = self.script_path();
        if cfg!(windows) {
            (
                "cmd".to_string(),
                vec!["/C".to_string(), path.display().to_string()],
            )
        } else {
            ("/bin/sh".to_string(), vec![path.display().to_string()])
        }
    }
}

/// A path a shell will read as one word, whichever platform this is.
fn quote(path: &Path) -> String {
    let text = path.display().to_string();
    if cfg!(windows) {
        format!("\"{text}\"")
    } else {
        format!("\"{}\"", text.replace('"', "\\\""))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sample() -> Swap {
        Swap {
            target: PathBuf::from("/apps/MatboHub"),
            staged: PathBuf::from("/apps/staging/MatboHub"),
            relaunch: PathBuf::from("/apps/MatboHub/MatboHub"),
        }
    }

    #[test]
    fn the_script_waits_puts_the_new_build_in_place_and_starts_it() {
        let script = sample().script();
        assert!(script.contains("/apps/staging/MatboHub"), "the staged build is not named");
        assert!(script.contains("/apps/MatboHub"), "the target is not named");
        // A swap that starts before the old copy is gone would race with itself.
        assert!(script.contains("sleep 2") || script.contains("timeout /t 2"), "no wait before the swap");
        assert!(script.contains("30"), "no retry limit");
        assert!(script.contains("del \"%~f0\"") || script.contains("rm -f \"$0\""), "the script never removes itself");
    }

    #[test]
    fn a_path_with_a_space_stays_one_word() {
        let mut swap = sample();
        swap.target = PathBuf::from("/Program Files/MatboHub");
        assert!(swap.script().contains("\"/Program Files/MatboHub\""));
    }

    #[test]
    fn the_script_is_written_beside_the_staged_build() {
        let dir = std::env::temp_dir().join(format!("mh-swap-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        let swap = Swap {
            target: dir.join("app"),
            staged: dir.join("staging/MatboHub"),
            relaunch: dir.join("app/MatboHub"),
        };
        let path = swap.write().expect("the script is written");
        assert!(path.is_file());
        let text = std::fs::read_to_string(&path).unwrap();
        assert!(text.contains("MatboHub"));
        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            let mode = std::fs::metadata(&path).unwrap().permissions().mode();
            assert_eq!(mode & 0o111, 0o111, "the script is not runnable");
        }
    }
}
