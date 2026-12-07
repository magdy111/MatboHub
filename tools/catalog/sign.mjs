// Signs catalog.json so the Hub can tell its own catalog from anything else served at that
// address. The private key never lives in the repo: it arrives as a secret in the environment.
//   CATALOG_SIGNING_KEY="-----BEGIN PRIVATE KEY-----..." node tools/catalog/sign.mjs catalog.json
// Writes catalog.json.sig beside it, base64, one line. Exits 0 and writes nothing when no key
// is set, so the unsigned path keeps working until the secret exists.
import fs from "node:fs";
import crypto from "node:crypto";

const file = process.argv[2] || "catalog.json";
const key = process.env.CATALOG_SIGNING_KEY || "";

if (!key.trim()) {
  console.log("sign: no key in the environment, leaving the catalog unsigned");
  process.exit(0);
}

const bytes = fs.readFileSync(file);
const signature = crypto.sign("sha256", bytes, { key, padding: crypto.constants.RSA_PKCS1_PADDING });
fs.writeFileSync(file + ".sig", signature.toString("base64") + "\n", "utf8");
console.log(`sign: ${file}.sig written (${signature.length} bytes)`);
