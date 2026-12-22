//! The check that the catalog came from the Hub's own release pipeline and not from anyone who
//! can write to that address. It is the same scheme the WebView build uses: RSA PKCS#1 v1.5 over
//! SHA-256, with the public half built into the app and the private half only ever in the release
//! secret.
//!
//! An empty public key is a real state, not a broken one. Until the owner puts the public half in
//! `assets/catalog-public-key.pem` nothing is signed, and the Hub says so in the log and on the
//! page rather than pretending the file was verified.

use base64::Engine as _;
use rsa::pkcs1v15::{Signature, VerifyingKey};
use rsa::pkcs8::DecodePublicKey;
use rsa::signature::Verifier;
use sha2::Sha256;

/// The public half of the signing key, built in at compile time. Empty until the owner adds it.
pub const PUBLIC_KEY_PEM: &str = include_str!("../assets/catalog-public-key.pem");

/// What happened when the catalog was checked.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum VerifyOutcome {
    /// The signature is over exactly these bytes.
    Verified,
    /// This build carries no public key, so there is nothing to check against. Not an error:
    /// the same state the WebView build is in today.
    Unsigned,
    /// There is a key and the signature did not pass. The catalog is not to be trusted.
    Failed(String),
}

impl VerifyOutcome {
    pub fn is_failure(&self) -> bool {
        matches!(self, VerifyOutcome::Failed(_))
    }

    pub fn describe(&self) -> String {
        match self {
            VerifyOutcome::Verified => "signature verified".to_string(),
            VerifyOutcome::Unsigned => "no public key in this build: the catalog is unsigned".to_string(),
            VerifyOutcome::Failed(why) => format!("signature rejected: {why}"),
        }
    }
}

/// The built-in key, trimmed. Empty when this build carries none.
pub fn key_pem() -> &'static str {
    PUBLIC_KEY_PEM.trim()
}

pub fn is_configured() -> bool {
    !key_pem().is_empty()
}

/// Checks `signature_b64` against `bytes`.
pub fn verify(bytes: &[u8], signature_b64: &str) -> VerifyOutcome {
    let pem = key_pem();
    if pem.is_empty() {
        return VerifyOutcome::Unsigned;
    }
    if bytes.is_empty() || signature_b64.trim().is_empty() {
        return VerifyOutcome::Failed("no signature to check".to_string());
    }

    let signature_bytes = match base64::engine::general_purpose::STANDARD.decode(signature_b64.trim()) {
        Ok(bytes) => bytes,
        Err(error) => return VerifyOutcome::Failed(format!("the signature is not base64: {error}")),
    };

    let key = match rsa::RsaPublicKey::from_public_key_pem(pem) {
        Ok(key) => key,
        Err(error) => {
            return VerifyOutcome::Failed(format!("the built-in key could not be read: {error}"))
        }
    };

    let verifying = VerifyingKey::<Sha256>::new(key);
    let signature = match Signature::try_from(signature_bytes.as_slice()) {
        Ok(signature) => signature,
        Err(error) => {
            return VerifyOutcome::Failed(format!("the signature has the wrong shape: {error}"))
        }
    };

    match verifying.verify(bytes, &signature) {
        Ok(()) => VerifyOutcome::Verified,
        Err(_) => VerifyOutcome::Failed("the signature does not match these bytes".to_string()),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn this_build_says_plainly_whether_it_can_check_anything() {
        let outcome = verify(b"{}", "AAAA");
        if is_configured() {
            assert!(outcome.is_failure(), "a junk signature must never pass");
        } else {
            assert_eq!(outcome, VerifyOutcome::Unsigned);
        }
    }

    #[test]
    fn a_failure_describes_itself() {
        let text = VerifyOutcome::Failed("nope".into()).describe();
        assert!(text.contains("nope"));
        assert!(VerifyOutcome::Unsigned.describe().contains("unsigned"));
    }
}
