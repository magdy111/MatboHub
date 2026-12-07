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
  // A Windows package names its platform: "-win-x64-" as the Hub has always named it, or
  // "-win" as the Mac workflow's sibling names it. A name carrying "mac" is never Windows.
  { key: "windows-x64", file: (n) => /win/i.test(n) && !/mac|darwin|osx/i.test(n)
      && /\.zip$/i.test(n) && !/public/i.test(n) },
  // A Mac package is a .dmg or a .pkg, or a .zip that names the platform in its own name.
  // A name carrying "win" is never a Mac package, and a package with no platform in its name
  // is left unassigned rather than guessed at.
  { key: "macos-arm64", file: (n) => !/win|windows/i.test(n) && !/public/i.test(n)
      && (/\.(dmg|pkg)$/i.test(n) || (/\.zip$/i.test(n) && /macos|mac-|darwin|osx|arm64/i.test(n))) },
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
  const { notes, notesAr } = splitNotes(rel.body);
  const downloads = {};
  for (const p of PLATFORMS) {
    const main = A.find((a) => p.file(a.name));
    if (!main) continue;
    // A package belongs to the platform its name says it is. A Mac build is never recorded
    // under the Windows key, however the release is named.
    if (p.key === "windows-x64" && /mac|osx|darwin/i.test(main.name)) continue;
    if (p.key === "macos-arm64" && /win|windows/i.test(main.name)) continue;
    // Each platform carries its own version, because the two are built on different machines
    // and do not have to be on the same version at the same time.
    const d = {
      asset: main.name, size: main.size || 0, sha256: shaOf(main, sums),
      version: info.version, tag: rel.tag_name, published: rel.published_at || "",
      notes: notes || "", notesAr: notesAr || "",
    };
    if (p.key === "windows-x64") {
      const setup = A.find((a) => /\.exe$/i.test(a.name) && /setup/i.test(a.name) && !/public/i.test(a.name));
      const pub = A.find((a) => /win-x64/i.test(a.name) && /\.zip$/i.test(a.name) && /public/i.test(a.name));
      const pubSetup = A.find((a) => /\.exe$/i.test(a.name) && /setup/i.test(a.name) && /public/i.test(a.name));
      // The patch update, when this release published one. It is named for the version it starts
      // from, so a machine on exactly that version can use it and every other machine downloads
      // the full package as before.
      const idStem = String(info.id).replace(/-/g, "").toLowerCase();
      const deltaAsset = A.find((a) => /\.delta$/i.test(a.name) && /-from-/i.test(a.name) &&
        String(a.name).replace(/-/g, "").toLowerCase().startsWith(idStem));
      if (deltaAsset) {
        const parts = /-from-([0-9A-Za-z.\-]+)\.delta$/i.exec(deltaAsset.name);
        if (parts) {
          d.delta = { from: parts[1], asset: deltaAsset.name, size: deltaAsset.size || 0, sha256: shaOf(deltaAsset, sums) };
        }
      }
      if (setup) { d.setup = setup.name; d.setupSize = setup.size || 0; d.setupSha256 = shaOf(setup, sums); }
      if (pub) { d.publicAsset = pub.name; d.publicSize = pub.size || 0; d.publicSha256 = shaOf(pub, sums); }
      if (pubSetup) { d.publicSetup = pubSetup.name; d.publicSetupSize = pubSetup.size || 0; d.publicSetupSha256 = shaOf(pubSetup, sums); }
    }
    downloads[p.key] = d;
  }
  if (Object.keys(downloads).length === 0) return null;
  const win = downloads["windows-x64"];
  // Pictures live in the repo (assets/icons and assets/screenshots), not in release assets, so a
  // release carries only what a download needs. Release assets are the fallback for old releases.
  // Hyphen-insensitive: the catalog id is matbo-hub while the files are matbohub-*.
  const stem = (n) => String(n).replace(/-/g, "").toLowerCase();
  const media = mediaFromRepo(info.id, repo);
  const relIcon = A.find((a) => /-icon-256\.png$/i.test(a.name));
  const relShots = A.filter((a) => stem(a.name).startsWith(stem(info.id)) && /\.(png|jpg)$/i.test(a.name) && !/icon/i.test(a.name)).map((a) => url(a.name));
  const icon = media.icon || (relIcon ? url(relIcon.name) : "");
  const shots = media.shots.length ? media.shots : relShots;
  return {
    id: info.id, version: info.version, tag: rel.tag_name,
    platforms: Object.keys(downloads), downloads,
    // Kept for clients written before the platform split: they read these and nothing else.
    // They are the Windows build, so they are written only when this release has one.
    asset: win ? win.asset : "", size: win ? win.size : 0, sha256: win ? win.sha256 : "",
    delta: (win && win.delta) || undefined,
    publicAsset: (win && win.publicAsset) || "", publicSize: (win && win.publicSize) || 0,
    publicSha256: (win && win.publicSha256) || "",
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
    for (const key of ["name", "description", "descriptionAr", "descriptionLongAr", "category", "categoryAr", "glyph", "dataFolder", "beta"]) {
      if (w[key]) app[key] = w[key];
    }
    if (Array.isArray(w.features) && w.features.length) app.features = w.features;
    if (Array.isArray(w.featuresAr) && w.featuresAr.length) app.featuresAr = w.featuresAr;
  }
  return apps;
}

// A platform block carries the version it was built from. An entry written before that
// field existed falls back to the entry's own version.
function versionOf(block, fallback) {
  return (block && block.version) || fallback || "";
}

// A catalog entry is one app, and each platform inside it carries the newest build that
// platform has. The two platforms are built on different machines, so one can be ahead of the
// other; a newer Windows build never removes the Mac build, and the other way round.
export function merge(existing, rebuilt) {
  const byId = new Map();
  for (const e of existing) byId.set(e.id, e);

  for (const r of rebuilt) {
    const have = byId.get(r.id);

    if (!have) { byId.set(r.id, Object.assign({}, r)); continue; }

    // An entry written before the platform split has no downloads: the newer version wins whole.
    if (!have.downloads || !r.downloads) {
      if (cmp(r.version, have.version) > 0) byId.set(r.id, Object.assign({}, r));
      else for (const k of Object.keys(r)) {
        const v = have[k];
        if (v === undefined || v === "" || v === 0 || (Array.isArray(v) && v.length === 0)) have[k] = r[k];
      }
      continue;
    }

    const merged = Object.assign({}, have);
    merged.downloads = Object.assign({}, have.downloads);
    for (const p of Object.keys(r.downloads)) {
      const mine = merged.downloads[p];
      if (!mine) { merged.downloads[p] = r.downloads[p]; continue; }
      if (cmp(versionOf(r.downloads[p], r.version), versionOf(mine, have.version)) > 0) {
        merged.downloads[p] = r.downloads[p];
      }
    }

    // The entry's own fields describe the newest release of any platform.
    if (cmp(r.version, have.version) > 0) {
      for (const k of Object.keys(r)) {
        if (k === "downloads") continue;
        merged[k] = r[k];
      }
      merged.downloads = Object.assign({}, merged.downloads);
    } else {
      for (const k of Object.keys(r)) {
        if (k === "downloads") continue;
        const v = merged[k];
        if (v === undefined || v === "" || v === 0 || (Array.isArray(v) && v.length === 0)) merged[k] = r[k];
      }
    }

    merged.platforms = Object.keys(merged.downloads);
    byId.set(r.id, merged);
  }

  for (const e of byId.values()) {
    if (!e.downloads) continue;
    let top = "";
    let topTag = "";
    for (const p of Object.keys(e.downloads)) {
      const v = versionOf(e.downloads[p], e.version);
      if (!top || cmp(v, top) > 0) { top = v; topTag = e.downloads[p].tag || e.tag || ""; }
    }
    if (top && cmp(top, e.version) > 0) { e.version = top; if (topTag) e.tag = topTag; }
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

  // The newest release of each app, plus any older release that carries a platform the newest
  // one does not: a Mac build can sit a version behind the Windows build and still has to be
  // offered to the Mac.
  const newest = new Map();
  const extra = [];
  for (const rel of releases) {
    const info = parseTag(rel.tag_name || "");
    if (!info || rel.draft) continue;
    const cur = newest.get(info.id);
    if (!cur || cmp(info.version, cur.version) > 0) {
      if (cur) extra.push(cur);
      newest.set(info.id, { version: info.version, rel });
    } else {
      extra.push({ version: info.version, rel });
    }
  }

  const rebuilt = [];
  const seen = new Set();
  for (const { rel } of [...newest.values(), ...extra]) {
    if (seen.has(rel.tag_name)) continue;
    seen.add(rel.tag_name);
    let sums = "";
    const zip = (rel.assets || []).find((a) => /\.zip$/i.test(a.name) && /win-x64/i.test(a.name) && !/public/i.test(a.name));
    if (zip && !zip.digest && !args.nofetch) {
      const s = (rel.assets || []).find((a) => a.name === "SHA256SUMS.txt");
      if (s) { try { sums = await (await fetch(s.browser_download_url)).text(); } catch (_) { /* leave empty */ } }
    }
    const e = entryFromRelease(rel, repo, sums);
    // A checksum is what makes a download safe to take, on any platform. An entry with no
    // platform that carries one is not offered at all.
    const checked = e && Object.values(e.downloads || {}).some((d) => d.sha256);
    if (checked) rebuilt.push(e);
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
