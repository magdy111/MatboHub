//! When a report goes by itself, and when it does not.
//!
//! The rules are local, so a broken release cannot turn into a flood: one report per distinct
//! failure, three a day at most, forty failures remembered for the life of the machine, and a
//! failure that could not go today waits for a later start instead of being dropped. Nothing here
//! touches the disk or the network; the app writes this down and asks it what to do.

use std::collections::BTreeMap;

use serde::{Deserialize, Serialize};

/// Reports in one day, across every kind. The log worker keeps its own daily cap as well.
pub const MAX_PER_DAY: u32 = 3;

/// Different failures remembered for the life of the machine.
pub const MAX_DISTINCT: usize = 40;

/// Failures kept waiting. A queue longer than this is a flood, not a fault.
pub const MAX_PENDING: usize = 3;

/// How long a failure is remembered before the same one could be sent again.
pub const MEMORY_DAYS: i64 = 180;

/// What the Hub remembers about the reports it sent by itself.
#[derive(Debug, Clone, Default, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Ledger {
    /// The day the count belongs to, `yyyy-mm-dd`.
    pub day: String,
    /// How many went on that day.
    pub sent_today: u32,
    /// Every failure already reported, with the day it went.
    pub sent: BTreeMap<String, String>,
    /// Failures that could not go, waiting for a later start.
    pub pending: Vec<Pending>,
}

/// One failure that is waiting for its turn.
#[derive(Debug, Clone, PartialEq, Eq, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Pending {
    pub key: String,
    pub kind: String,
    pub summary: String,
}

/// What to do with a failure that just happened.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Verdict {
    /// Send it now.
    SendNow,
    /// Keep it for a later start: today's allowance is used up.
    Keep,
    /// This exact failure was reported already, or is already waiting.
    AlreadySent,
}

impl Ledger {
    /// What should happen to this failure. `key` names the failure itself, so the same one twice
    /// is one report; `summary` is the line a person would read.
    pub fn consider(&mut self, today: &str, key: &str, kind: &str, summary: &str) -> Verdict {
        self.forget_old(today);
        if self.sent.contains_key(key) {
            return Verdict::AlreadySent;
        }
        if self.pending.iter().any(|waiting| waiting.key == key) {
            return Verdict::AlreadySent;
        }
        self.roll_day(today);
        if self.sent_today >= MAX_PER_DAY {
            if self.pending.len() < MAX_PENDING {
                self.pending.push(Pending {
                    key: key.to_string(),
                    kind: kind.to_string(),
                    summary: summary.to_string(),
                });
            }
            return Verdict::Keep;
        }
        Verdict::SendNow
    }

    /// Writes down that it went.
    pub fn sent(&mut self, today: &str, key: &str) {
        self.roll_day(today);
        self.sent_today += 1;
        self.sent.insert(key.to_string(), today.to_string());
        self.pending.retain(|waiting| waiting.key != key);
        while self.sent.len() > MAX_DISTINCT {
            let oldest = self
                .sent
                .iter()
                .min_by(|a, b| a.1.cmp(b.1))
                .map(|(key, _)| key.clone());
            match oldest {
                Some(key) => {
                    self.sent.remove(&key);
                }
                None => break,
            }
        }
    }

    /// The failures waiting for a later start. Taking them is what stops one being sent twice.
    pub fn take_pending(&mut self) -> Vec<Pending> {
        std::mem::take(&mut self.pending)
    }

    /// True when the same failure is already waiting, so a caller does not queue it twice.
    pub fn is_waiting(&self, key: &str) -> bool {
        self.pending.iter().any(|waiting| waiting.key == key)
    }

    fn roll_day(&mut self, today: &str) {
        if self.day != today {
            self.day = today.to_string();
            self.sent_today = 0;
        }
    }

    /// Drops what is older than the memory, so the file cannot grow for the life of the machine.
    fn forget_old(&mut self, today: &str) {
        let Some(today_days) = days_of(today) else {
            return;
        };
        let cutoff = today_days - MEMORY_DAYS;
        self.sent
            .retain(|_, day| days_of(day).map(|days| days >= cutoff).unwrap_or(true));
    }
}

/// Days since 1970 for a `yyyy-mm-dd` day, or nothing when the text is not one.
pub fn days_of(day: &str) -> Option<i64> {
    let mut parts = day.split('-');
    let year: i64 = parts.next()?.parse().ok()?;
    let month: i64 = parts.next()?.parse().ok()?;
    let date: i64 = parts.next()?.parse().ok()?;
    if !(1..=12).contains(&month) || !(1..=31).contains(&date) {
        return None;
    }
    Some(days_from_civil(year, month, date))
}

/// Howard Hinnant's civil date to days, which is the standard arithmetic and needs no library.
fn days_from_civil(year: i64, month: i64, day: i64) -> i64 {
    let year = if month <= 2 { year - 1 } else { year };
    let era = if year >= 0 { year } else { year - 399 } / 400;
    let year_of_era = year - era * 400;
    let day_of_year = (153 * (if month > 2 { month - 3 } else { month + 9 }) + 2) / 5 + day - 1;
    let day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    era * 146_097 + day_of_era - 719_468
}

#[cfg(test)]
mod tests {
    use super::*;

    fn key(n: u32) -> String {
        format!("install:app-{n}:the download did not finish")
    }

    #[test]
    fn a_day_counts_the_way_a_calendar_does() {
        assert_eq!(days_of("1970-01-01"), Some(0));
        assert_eq!(days_of("1970-01-02"), Some(1));
        assert_eq!(days_of("2026-12-23").map(|days| days - days_of("2026-12-22").unwrap()), Some(1));
        assert_eq!(days_of("not a day"), None);
    }

    #[test]
    fn the_first_failure_of_the_day_goes() {
        let mut ledger = Ledger::default();
        assert_eq!(
            ledger.consider("2026-12-23", &key(1), "install", "app-1 failed"),
            Verdict::SendNow
        );
        ledger.sent("2026-12-23", &key(1));
        assert_eq!(ledger.sent_today, 1);
    }

    #[test]
    fn the_same_failure_twice_is_one_report() {
        let mut ledger = Ledger::default();
        ledger.consider("2026-12-23", &key(1), "install", "app-1 failed");
        ledger.sent("2026-12-23", &key(1));
        assert_eq!(
            ledger.consider("2026-12-23", &key(1), "install", "app-1 failed"),
            Verdict::AlreadySent
        );
    }

    #[test]
    fn the_fourth_failure_of_the_day_waits_instead_of_going() {
        let mut ledger = Ledger::default();
        for n in 0..MAX_PER_DAY {
            let key = key(n);
            assert_eq!(ledger.consider("2026-12-23", &key, "install", "x"), Verdict::SendNow);
            ledger.sent("2026-12-23", &key);
        }
        let fourth = key(99);
        assert_eq!(ledger.consider("2026-12-23", &fourth, "install", "y"), Verdict::Keep);
        assert!(ledger.is_waiting(&fourth));
        assert_eq!(ledger.take_pending().len(), 1);
    }

    #[test]
    fn a_new_day_starts_the_allowance_again() {
        let mut ledger = Ledger::default();
        for n in 0..MAX_PER_DAY {
            let key = key(n);
            ledger.consider("2026-12-23", &key, "install", "x");
            ledger.sent("2026-12-23", &key);
        }
        assert_eq!(
            ledger.consider("2026-12-24", &key(50), "install", "z"),
            Verdict::SendNow
        );
        assert_eq!(ledger.sent_today, 0, "the count belongs to the new day");
    }

    #[test]
    fn the_queue_stays_short() {
        let mut ledger = Ledger::default();
        for n in 0..MAX_PER_DAY {
            let key = key(n);
            ledger.consider("2026-12-23", &key, "install", "x");
            ledger.sent("2026-12-23", &key);
        }
        for n in 100..110 {
            ledger.consider("2026-12-23", &key(n), "install", "y");
        }
        assert_eq!(ledger.pending.len(), MAX_PENDING);
    }

    #[test]
    fn what_was_reported_long_ago_could_be_reported_again() {
        let mut ledger = Ledger::default();
        ledger.consider("2026-01-01", &key(1), "install", "old");
        ledger.sent("2026-01-01", &key(1));
        assert_eq!(
            ledger.consider("2026-12-23", &key(1), "install", "old"),
            Verdict::SendNow,
            "a failure from eleven months ago is not the same failure"
        );
    }

    #[test]
    fn the_memory_does_not_grow_without_end() {
        let mut ledger = Ledger::default();
        for n in 0..(MAX_DISTINCT as u32 + 20) {
            let key = key(n);
            ledger.consider("2026-12-23", &key, "install", "x");
            ledger.sent("2026-12-23", &key);
        }
        assert!(ledger.sent.len() <= MAX_DISTINCT);
    }
}
