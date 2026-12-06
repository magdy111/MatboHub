// Rebuilds catalog.json from the releases that exist, so the catalog can only move forward.
//   node tools/catalog/rebuild.mjs --repo owner/name --existing catalog.json --out catalog.json
//   (tests: --releases file.json instead of asking GitHub, --nofetch to skip checksum downloads)
//
// Rules
//   - Nothing already in the catalog is dropped.
//   - A release adds an app that is missing, or replaces an entry only when its version is newer.
//   - Same version: the existing entry is kept and only its empty fields are filled.
//   - An app id is the tag without its "-v<version>" tail; a plain "v<version>" tag is the Hub.
import fs from "node:fs";
import { execFileSync } from "node:child_process";

const args = Object.fromEntries(process.argv.slice(2).reduce((a, x, i, all) => {
  if (x.startsWith("--")) a.push([x.slice(2), all[i + 1] && !all[i + 1].startsWith("--") ? all[i + 1] : true]);
  return a;
}, []));

export function cmp(a, b) {
  const pa = String(a).split(/[-+]/)[0].split(".").map((n) => parseInt(n, 10) || 0);
  const pb = String(b).split(/[-+]/)[0].split(".").map((n) => parseInt(n, 10) || 0);
  for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
    const d = (pa[i] || 0) - (pb[i] || 0);
    if (d) return d < 0 ? -1 : 1;
  }
  const ra = String(a).includes("-"), rb = String(b).includes("-");
  return ra === rb ? 0 : ra ? -1 : 1;
}

export function parseTag(tag) {
  let m = tag.match(/^v(\d[^\s]*)$/);
  if (m) return { id: "appshub", version: m[1] };
  m = tag.match(/^(.+)-v(\d[^\s]*)$/);
  if (m) return { id: m[1], version: m[2] };
  return null;
}

export function splitNotes(body) {
  let text = String(body || "").replace(/\r\n/g, "\n");
  const cut = text.indexOf("\n---\n");
  if (cut >= 0) text = text.slice(0, cut);
  const parts = text.split(/^##\s*العربية\s*$/m);
  const en = parts[0].replace(/^##\s*English\s*$/m, "").replace(/^#\s.*$/m, "").trim();
  const ar = parts.length > 1 ? parts.slice(1).join("\n").trim() : "";
  return { notes: en, notesAr: ar };
}

function shaOf(asset, sums) {
  let sha = String((asset && asset.digest) || "").replace(/^sha256:/, "").toLowerCase();
  if (!sha && sums && asset) {
    const line = sums.split("\n").find((l) => l.includes(asset.name));
    if (line) sha = line.trim().split(/\s+/)[0].toLowerCase();
  }
  return /^[0-9a-f]{64}$/.test(sha) ? sha : "";
}

// The platform keys are the vocabulary the Hub app reads, so they are fixed here rather
// than guessed from asset names. Windows stays the platform a release must carry: without
// it there is nothing to offer the Hub that is running today.
const PLATFORMS = [
  { key: "windows-x64", file: (n) => /win-x64/i.test(n) && /\.zip$/i.test(n) && !/public/i.test(n) },
  { key: "macos-arm64", file: (n) => /mac/i.test(n) && /\.(dmg|zip|pkg)$/i.test(n) && !/public/i.test(n) },
];

// Icon and screenshots for an app, as raw.githubusercontent.com URLs of files committed in the repo.
// Looks in the checkout the tool runs from; nothing is fetched.
function mediaFromRepo(id, repo) {
  const stem = String(id).replace(/-/g, "").toLowerCase();
  const raw = (rel) => `https://raw.githubusercontent.com/${repo}/main/${rel}`;
  const list = (dir) => { try { return fs.readdirSync(dir).sort(); } catch (_) { return []; } };
  const icon = list("assets/icons").find((f) => f.replace(/-/g, "").toLowerCase() === `${stem}256.png`);
  const shots = list("assets/screenshots")
    .filter((f) => f.replace(/-/g, "").toLowerCase().startsWith(stem) && /\.(png|jpg)$/i.test(f))
    .map((f) => raw(`assets/screenshots/${f}`));
  // The card art is a picture in the repository like the icon, never a release asset: a release
  // can be cleaned up later, and the picture on a card has to outlive it.
  const cards = list("assets/cards");
  const cardFile = cards.find((f) => f.replace(/-/g, "").toLowerCase() === `${stem}card.png`);
  const heroFile = cards.find((f) => f.replace(/-/g, "").toLowerCase() === `${stem}hero.png`);
  return {
    icon: icon ? raw(`assets/icons/${icon}`) : "",
    shots,
    card: cardFile ? raw(`assets/cards/${cardFile}`) : "",
    heroCard: heroFile ? raw(`assets/cards/${heroFile}`) : "",
  };
}

export function entryFromRelease(rel, repo, sums) {
  const info = parseTag(rel.tag_name || "");
  if (!info || rel.draft) return null;
  const A = rel.assets || [];
  const url = (n) => `https://github.com/${repo}/releases/download/${rel.tag_name}/${n}`;
  const downloads = {};
  for (const p of PLATFORMS) {
    const main = A.find((a) => p.file(a.name));
    if (!main) continue;
    const d = { asset: main.name, size: main.size || 0, sha256: shaOf(main, sums) };
    if (p.key === "windows-x64") {
      const setup = A.find((a) => /\.exe$/i.test(a.name) && /setup/i.test(a.name) && !/public/i.test(a.name));
      const pub = A.find((a) => /win-x64/i.test(a.name) && /\.zip$/i.test(a.name) && /public/i.test(a.name));
      const pubSetup = A.find((a) => /\.exe$/i.test(a.name) && /setup/i.test(a.name) && /public/i.test(a.name));
      if (setup) { d.setup = setup.name; d.setupSize = setup.size || 0; d.setupSha256 = shaOf(setup, sums); }
      if (pub) { d.publicAsset = pub.name; d.publicSize = pub.size || 0; d.publicSha256 = shaOf(pub, sums); }
      if (pubSetup) { d.publicSetup = pubSetup.name; d.publicSetupSize = pubSetup.size || 0; d.publicSetupSha256 = shaOf(pubSetup, sums); }
    }
    downloads[p.key] = d;
  }
  const win = downloads["windows-x64"];
  if (!win) return null;
  // Pictures live in the repo (assets/icons and assets/screenshots), not in release assets, so a
  // release carries only what a download needs. Release assets are the fallback for old releases.
  // Hyphen-insensitive: the catalog id is matbo-hub while the files are matbohub-*.
  const stem = (n) => String(n).replace(/-/g, "").toLowerCase();
  const media = mediaFromRepo(info.id, repo);
  const relIcon = A.find((a) => /-icon-256\.png$/i.test(a.name));
  const relShots = A.filter((a) => stem(a.name).startsWith(stem(info.id)) && /\.(png|jpg)$/i.test(a.name) && !/icon/i.test(a.name)).map((a) => url(a.name));
  const icon = media.icon || (relIcon ? url(relIcon.name) : "");
  const shots = media.shots.length ? media.shots : relShots;
  const { notes, notesAr } = splitNotes(rel.body);
  return {
    id: info.id, version: info.version, tag: rel.tag_name,
    platforms: Object.keys(downloads), downloads,
    // Kept for clients written before the platform split: they read these and nothing else.
    asset: win.asset, size: win.size, sha256: win.sha256,
    publicAsset: win.publicAsset || "", publicSize: win.publicSize || 0, publicSha256: win.publicSha256 || "",
    prerelease: !!rel.prerelease || info.version.includes("-"), published: rel.published_at || "",
    notes: notes || `${info.id} ${info.version}`, notesAr, screenshots: shots, icon,
    card: media.card, heroCard: media.heroCard,
  };
}

export function applyWords(apps, path = "tools/catalog/app-words.json") {
  let words = {};
  try { words = JSON.parse(fs.readFileSync(path, "utf8")).apps || {}; } catch (_) { words = {}; }
  for (const app of apps) {
    const w = words[app.id];
    if (!w) continue;
    for (const key of ["name", "description", "category", "categoryAr", "glyph", "dataFolder"]) {
      if (w[key]) app[key] = w[key];
    }
    if (Array.isArray(w.features) && w.features.length) app.features = w.features;
    if (Array.isArray(w.featuresAr) && w.featuresAr.length) app.featuresAr = w.featuresAr;
  }
  return apps;
}

export function merge(existing, rebuilt) {
  const byId = new Map();
  for (const e of existing) byId.set(e.id, e);
  for (const r of rebuilt) {
    const have = byId.get(r.id);
    if (!have) { byId.set(r.id, r); continue; }
    const c = cmp(r.version, have.version);
    if (c > 0) { byId.set(r.id, Object.assign({}, r)); continue; }
    if (c === 0) for (const k of Object.keys(r)) {
      if (k === "downloads" && have.downloads && typeof have.downloads === "object") {
        for (const p of Object.keys(r.downloads || {})) {
          const cur = have.downloads[p];
          if (!cur) { have.downloads[p] = r.downloads[p]; continue; }
          for (const f of Object.keys(r.downloads[p])) {
            const cv = cur[f];
            if (cv === undefined || cv === "" || cv === 0) cur[f] = r.downloads[p][f];
          }
        }
        have.platforms = Object.keys(have.downloads);
        continue;
      }
      const v = have[k];
      if (v === undefined || v === "" || v === 0 || (Array.isArray(v) && v.length === 0)) have[k] = r[k];
    }
  }
  return [...byId.values()].sort((a, b) => a.id.localeCompare(b.id));
}

async function main() {
  const repo = args.repo || process.env.GITHUB_REPOSITORY;
  const existingPath = args.existing || "catalog.json";
  const out = args.out || existingPath;
  let existing = [];
  if (fs.existsSync(existingPath)) {
    try { existing = JSON.parse(fs.readFileSync(existingPath, "utf8").replace(/^\uFEFF/, "")).apps || []; } catch (_) { existing = []; }
  }

  let releases;
  if (args.releases) releases = JSON.parse(fs.readFileSync(args.releases, "utf8"));
  else releases = JSON.parse(execFileSync("gh", ["api", `repos/${repo}/releases?per_page=100`, "--paginate", "--slurp"], { encoding: "utf8", maxBuffer: 1 << 26 })).flat();

  // Newest release of each app is enough: older ones are never offered.
  const newest = new Map();
  for (const rel of releases) {
    const info = parseTag(rel.tag_name || "");
    if (!info || rel.draft) continue;
    const cur = newest.get(info.id);
    if (!cur || cmp(info.version, cur.version) > 0) newest.set(info.id, { version: info.version, rel });
  }

  const rebuilt = [];
  for (const { rel } of newest.values()) {
    let sums = "";
    const zip = (rel.assets || []).find((a) => /\.zip$/i.test(a.name) && /win-x64/i.test(a.name) && !/public/i.test(a.name));
    if (zip && !zip.digest && !args.nofetch) {
      const s = (rel.assets || []).find((a) => a.name === "SHA256SUMS.txt");
      if (s) { try { sums = await (await fetch(s.browser_download_url)).text(); } catch (_) { /* leave empty */ } }
    }
    const e = entryFromRelease(rel, repo, sums);
    if (e && e.sha256) rebuilt.push(e);
    else if (e) console.log(`catalog: ${e.id} ${e.version} skipped, no checksum found`);
  }

  // The app's own words come from one small file in the repo, not from the release. That is
  // what lets an app be added without a Hub build: its name, its line, its category and its
  // features arrive in the catalog the Hub already reads.
  const apps = applyWords(merge(existing, rebuilt));
  if (apps.length < existing.length) { console.error("catalog: would lose entries, refusing"); process.exit(1); }
  fs.writeFileSync(out, JSON.stringify({ generated: new Date().toISOString(), apps }, null, 2) + "\n", "utf8");
  console.log(`catalog: ${existing.length} existing, ${rebuilt.length} from releases, ${apps.length} written: ` + apps.map((a) => `${a.id} ${a.version}`).join(", "));
}

// Compared by file name: on Windows argv[1] is a drive path, never equal to a file:// URL.
if (/rebuild\.mjs$/.test(process.argv[1] || "")) await main();
