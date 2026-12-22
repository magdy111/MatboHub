//! Talking to the release server, behind a trait so the rest of the engine can be tested without
//! a network and so a different transport can be dropped in without touching the downloader.

/// What came back for a request that may have been a resume.
#[derive(Debug, Clone)]
pub struct Reply {
    pub bytes: Vec<u8>,
    /// The whole file's length, when the server said so.
    pub total: Option<u64>,
    /// True when the server answered a range request with the rest of the file rather than the
    /// whole file, which is what makes a resume safe to append.
    pub resumed: bool,
}

/// Somewhere to fetch bytes from.
pub trait Fetcher: Send + Sync {
    /// The whole file.
    fn get(&self, url: &str) -> Result<Reply, String>;
    /// Everything from `from` onwards, or the whole file when the server will not do ranges.
    fn get_from(&self, url: &str, from: u64) -> Result<Reply, String>;
    /// The bytes between `from` and `to`, both ends included, which is what lets one file be
    /// fetched over several connections at once. A transport that cannot ask for a piece says so
    /// by answering with `resumed: false`.
    fn get_range(&self, url: &str, from: u64, to: u64) -> Result<Reply, String> {
        let reply = self.get_from(url, from)?;
        if !reply.resumed {
            return Ok(reply);
        }
        let wanted = (to.saturating_sub(from) + 1) as usize;
        let keep = reply.bytes.len().min(wanted);
        Ok(Reply { bytes: reply.bytes[..keep].to_vec(), ..reply })
    }
}

/// The real transport: one HTTP client, kept for the process's life so connections are reused.
#[cfg(feature = "http")]
pub struct HttpFetcher {
    agent: ureq::Agent,
}

#[cfg(feature = "http")]
impl HttpFetcher {
    pub fn new() -> HttpFetcher {
        let agent = ureq::AgentBuilder::new()
            .timeout_connect(std::time::Duration::from_secs(20))
            .timeout_read(std::time::Duration::from_secs(60))
            .user_agent(concat!("MatboHub/", env!("CARGO_PKG_VERSION")))
            .build();
        HttpFetcher { agent }
    }
}

#[cfg(feature = "http")]
impl Default for HttpFetcher {
    fn default() -> Self {
        Self::new()
    }
}

/// Posts a JSON body and returns the status the server answered with.
///
/// Used for the one thing the Hub sends rather than fetches: a report the person asked for. The
/// caller decides what to do with a refusal; this only reports what happened.
#[cfg(feature = "http")]
pub fn post_json(url: &str, headers: &[(&str, &str)], body: &str) -> Result<u16, String> {
    let agent = ureq::AgentBuilder::new()
        .timeout_connect(std::time::Duration::from_secs(20))
        .timeout_read(std::time::Duration::from_secs(30))
        .user_agent(concat!("MatboHub/", env!("CARGO_PKG_VERSION")))
        .build();
    let mut request = agent
        .post(url)
        .set("content-type", "application/json; charset=utf-8");
    for (name, value) in headers {
        request = request.set(name, value);
    }
    match request.send_string(body) {
        Ok(response) => Ok(response.status()),
        // A refusal is an answer, not a transport failure: 401 and 429 have to be told apart.
        Err(ureq::Error::Status(code, _)) => Ok(code),
        Err(error) => Err(error.to_string()),
    }
}

#[cfg(feature = "http")]
fn total_of(response: &ureq::Response) -> Option<u64> {
    response
        .header("content-range")
        .and_then(|value| value.rsplit('/').next().map(|tail| tail.trim().to_string()))
        .and_then(|tail| tail.parse::<u64>().ok())
        .or_else(|| {
            response
                .header("content-length")
                .and_then(|value| value.parse::<u64>().ok())
        })
}

#[cfg(feature = "http")]
impl Fetcher for HttpFetcher {
    fn get(&self, url: &str) -> Result<Reply, String> {
        let response = self.agent.get(url).call().map_err(|e| e.to_string())?;
        let total = total_of(&response);
        let mut bytes = Vec::new();
        use std::io::Read as _;
        response
            .into_reader()
            .read_to_end(&mut bytes)
            .map_err(|e| e.to_string())?;
        let length = bytes.len() as u64;
        Ok(Reply { bytes, total: total.or(Some(length)), resumed: false })
    }

    fn get_range(&self, url: &str, from: u64, to: u64) -> Result<Reply, String> {
        let response = self
            .agent
            .get(url)
            .set("Range", &format!("bytes={from}-{to}"))
            .call()
            .map_err(|e| e.to_string())?;
        let partial = response.status() == 206;
        let total = total_of(&response);
        let mut bytes = Vec::new();
        use std::io::Read as _;
        response
            .into_reader()
            .read_to_end(&mut bytes)
            .map_err(|e| e.to_string())?;
        Ok(Reply { bytes, total, resumed: partial })
    }

    fn get_from(&self, url: &str, from: u64) -> Result<Reply, String> {
        if from == 0 {
            return self.get(url);
        }
        let response = self
            .agent
            .get(url)
            .set("Range", &format!("bytes={from}-"))
            .call()
            .map_err(|e| e.to_string())?;
        let partial = response.status() == 206;
        let total = total_of(&response);
        let mut bytes = Vec::new();
        use std::io::Read as _;
        response
            .into_reader()
            .read_to_end(&mut bytes)
            .map_err(|e| e.to_string())?;
        Ok(Reply { bytes, total, resumed: partial })
    }
}

#[cfg(test)]
pub mod testing {
    use super::*;
    use std::collections::HashMap;
    use std::sync::Mutex;

    /// A fetcher that answers from memory, so a download can be tested in a millisecond.
    pub struct MemoryFetcher {
        pub files: HashMap<String, Vec<u8>>,
        /// Set to refuse range requests, the way a server without range support does.
        pub ignore_ranges: bool,
        /// How many of the next range requests should fail, so a retry can be tested.
        pub fail_next: Mutex<usize>,
        pub calls: Mutex<Vec<String>>,
    }

    impl MemoryFetcher {
        pub fn new() -> MemoryFetcher {
            MemoryFetcher {
                files: HashMap::new(),
                ignore_ranges: false,
                fail_next: Mutex::new(0),
                calls: Mutex::new(Vec::new()),
            }
        }

        pub fn with(mut self, url: &str, bytes: Vec<u8>) -> MemoryFetcher {
            self.files.insert(url.to_string(), bytes);
            self
        }
    }

    impl Fetcher for MemoryFetcher {
        fn get(&self, url: &str) -> Result<Reply, String> {
            self.calls.lock().unwrap().push(format!("get {url}"));
            let bytes = self.files.get(url).ok_or_else(|| format!("404 {url}"))?.clone();
            let total = bytes.len() as u64;
            Ok(Reply { bytes, total: Some(total), resumed: false })
        }

        fn get_range(&self, url: &str, from: u64, to: u64) -> Result<Reply, String> {
            // A one-byte request is the probe that asks how big the file is, not a piece of it.
            let probe = from == 0 && to == 0;
            self.calls.lock().unwrap().push(if probe {
                format!("probe {url}")
            } else {
                format!("get_range {url} {from}-{to}")
            });
            if !probe {
                let mut failing = self.fail_next.lock().unwrap();
                if *failing > 0 {
                    *failing -= 1;
                    return Err("the connection dropped".to_string());
                }
            }
            let bytes = self.files.get(url).ok_or_else(|| format!("404 {url}"))?.clone();
            let total = bytes.len() as u64;
            if self.ignore_ranges {
                return Ok(Reply { bytes, total: Some(total), resumed: false });
            }
            let start = (from as usize).min(bytes.len());
            let end = ((to as usize) + 1).min(bytes.len()).max(start);
            Ok(Reply { bytes: bytes[start..end].to_vec(), total: Some(total), resumed: true })
        }

        fn get_from(&self, url: &str, from: u64) -> Result<Reply, String> {
            self.calls.lock().unwrap().push(format!("get_from {url} @{from}"));
            let bytes = self.files.get(url).ok_or_else(|| format!("404 {url}"))?.clone();
            let total = bytes.len() as u64;
            if self.ignore_ranges {
                return Ok(Reply { bytes, total: Some(total), resumed: false });
            }
            let start = (from as usize).min(bytes.len());
            Ok(Reply { bytes: bytes[start..].to_vec(), total: Some(total), resumed: true })
        }
    }
}
