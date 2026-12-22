//! A progress bar where the person is already looking: the taskbar button on Windows, the dock
//! icon on macOS.
//!
//! The window framework does not expose either, and both need a handle to the platform window
//! that it keeps private. The trait is here so the rest of the Hub can call it, and the honest
//! implementation is `NoProgress`, which says so in the log once. Filling this in is a named
//! item for the next milestone, not a surprise.

/// How a task is going, as the OS wants to hear it.
#[derive(Debug, Clone, Copy, PartialEq)]
pub enum TaskProgress {
    /// Nothing is running; take the bar away.
    Idle,
    /// Running, between 0 and 1.
    Fraction(f32),
    /// Running, but with no idea how long it will take.
    Indeterminate,
    /// Finished, and the bar should show complete for a moment.
    Done,
    /// Stopped by the person.
    Paused,
    /// Failed.
    Failed,
}

/// The OS's progress indicator.
pub trait TaskbarProgress: Send + Sync {
    fn set(&self, progress: TaskProgress);
    /// Whether this platform can actually draw it.
    fn is_supported(&self) -> bool;
}

/// The implementation used until the platform window handle is available to us.
pub struct NoProgress;

impl TaskbarProgress for NoProgress {
    fn set(&self, _progress: TaskProgress) {}
    fn is_supported(&self) -> bool {
        false
    }
}

impl TaskProgress {
    /// The 0..1 value a bar draws, if there is one.
    pub fn fraction(&self) -> Option<f32> {
        match self {
            TaskProgress::Fraction(value) => Some(value.clamp(0.0, 1.0)),
            TaskProgress::Done => Some(1.0),
            _ => None,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_fraction_is_clamped_to_a_bar() {
        assert_eq!(TaskProgress::Fraction(1.7).fraction(), Some(1.0));
        assert_eq!(TaskProgress::Fraction(-2.0).fraction(), Some(0.0));
        assert_eq!(TaskProgress::Idle.fraction(), None);
    }

    #[test]
    fn the_placeholder_admits_it_draws_nothing() {
        assert!(!NoProgress.is_supported());
        NoProgress.set(TaskProgress::Done);
    }
}
