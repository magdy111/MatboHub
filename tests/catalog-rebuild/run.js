// The catalog may only move forward. node tests/catalog-rebuild/run.js
const fs = require("fs"), os = require("os"), path = require("path");
const { execFileSync } = require("child_process");
let failed = 0;
const check = (n, ok) => { console.log((ok ? "ok   " : "FAIL ") + n); if (!ok) failed++; };
const d = fs.mkdtempSync(path.join(os.tmpdir(), "cat-"));
const rel = (tag, name, extra = {}) => Object.assign({ tag_name: tag, draft: false, prerelease: false, published_at: "2026-12-05T00:00:00Z", body: "# x\n\n## English\n\n- Hello\n\n## العربية\n\n- مرحبا\n\n---\n\n# instructions",
  assets: [{ name, size: 100, digest: "sha256:" + "ab".repeat(32) }] }, extra);
const releases = [
  rel("v0.1.31", "appshub-win-x64-0.1.31.zip"),
  rel("v0.1.30", "appshub-win-x64-0.1.30.zip"),
  rel("video-assets-v0.1.0", "videoassets-win-x64-0.1.0.zip"),
  rel("project-archiver-v0.2.2", "projectarchiver-win-x64-0.2.2.zip"),
  rel("v0.1.99", "appshub-win-x64-0.1.99.zip", { draft: true }),
];
fs.writeFileSync(path.join(d, "r.json"), JSON.stringify(releases));
// a stale catalog: old hub, only video assets, with a field the rebuild must keep
fs.writeFileSync(path.join(d, "c.json"), JSON.stringify({ apps: [
  { id: "appshub", version: "0.1.22", tag: "v0.1.22", asset: "a.zip", size: 1, sha256: "cd".repeat(32), publicAsset: "p.zip" },
  { id: "video-assets", version: "0.1.0", tag: "video-assets-v0.1.0", asset: "videoassets-win-x64-0.1.0.zip", size: 5, sha256: "ef".repeat(32), notes: "kept", icon: "u" },
  { id: "keepme", version: "9.9.9", tag: "keepme-v9.9.9", asset: "k.zip", size: 1, sha256: "11".repeat(32) } ] }));
execFileSync("node", [path.join(__dirname, "../../tools/catalog/rebuild.mjs"), "--repo", "o/r", "--existing", path.join(d, "c.json"), "--releases", path.join(d, "r.json"), "--out", path.join(d, "o.json"), "--nofetch"]);
const out = JSON.parse(fs.readFileSync(path.join(d, "o.json"), "utf8")).apps;
const by = Object.fromEntries(out.map((a) => [a.id, a]));
check("the archiver, missing from the stale file, is added", by["project-archiver"] && by["project-archiver"].version === "0.2.2");
check("the hub moves forward to the newest non-draft release", by.appshub.version === "0.1.31");
check("a draft is never used", by.appshub.version !== "0.1.99");
check("an app with no release is kept", by.keepme && by.keepme.version === "9.9.9");
check("same version keeps the existing entry's data", by["video-assets"].notes === "kept" && by["video-assets"].size === 5);
check("same version fills an empty field", by["video-assets"].notesAr === "- مرحبا");
check("notes are cut before the instructions", !by.appshub.notes.includes("instructions"));
check("no entry is ever lost", out.length === 4);
// run it again on its own output: stable
execFileSync("node", [path.join(__dirname, "../../tools/catalog/rebuild.mjs"), "--repo", "o/r", "--existing", path.join(d, "o.json"), "--releases", path.join(d, "r.json"), "--out", path.join(d, "o2.json"), "--nofetch"]);
const again = JSON.parse(fs.readFileSync(path.join(d, "o2.json"), "utf8")).apps;
check("running it twice changes nothing", JSON.stringify(again) === JSON.stringify(out));
const { pathToFileURL } = require("node:url");
(async () => {
  const mod = await import(pathToFileURL(path.join(__dirname, "../../tools/catalog/rebuild.mjs")).href);
  const t = mod.parseTag("matbo-hub-v0.1.32");
  check("matbo-hub-v tag is the matbo-hub app", t && t.id === "matbo-hub" && t.version === "0.1.32");
  check("a plain v tag is still the frozen legacy entry", mod.parseTag("v0.1.31").id === "appshub");
  const e = mod.entryFromRelease({ tag_name: "matbo-hub-v0.1.32", assets: [{ name: "matbohub-win-x64-0.1.32.zip", size: 7, digest: "sha256:" + "ab".repeat(32) }] }, "o/r", "");
  check("rebuilt entry keeps top-level fields", e.asset === "matbohub-win-x64-0.1.32.zip" && e.size === 7);
  check("rebuilt entry carries the windows-x64 download", e.downloads["windows-x64"].asset === e.asset && e.platforms[0] === "windows-x64");

  // A patch update is published beside the full package and named for the version it starts
  // from. It is recorded with the version it comes from, and nothing else in the entry moves.
  const withDelta = mod.entryFromRelease({ tag_name: "matbo-hub-v0.1.32", assets: [
    { name: "matbohub-win-x64-0.1.32.zip", size: 7, digest: "sha256:" + "ab".repeat(32) },
    { name: "matbohub-win-x64-0.1.32-from-0.1.31.delta", size: 3, digest: "sha256:" + "cd".repeat(32) }
  ] }, "o/r", "");
  check("the delta is recorded with the version it starts from",
    withDelta.downloads["windows-x64"].delta.from === "0.1.31" &&
    withDelta.downloads["windows-x64"].delta.asset === "matbohub-win-x64-0.1.32-from-0.1.31.delta" &&
    withDelta.downloads["windows-x64"].delta.sha256 === "cd".repeat(32));
  check("a release with no delta carries none", e.downloads["windows-x64"].delta === undefined);
  check("the full package is still the asset a machine installs",
    withDelta.downloads["windows-x64"].asset === "matbohub-win-x64-0.1.32.zip");

  // The words that let the Hub list an app it has never heard of, taken from one small file
  // rather than from a Hub build.
  const wordsPath = path.join(d, "words.json");
  fs.writeFileSync(wordsPath, JSON.stringify({ apps: {
    "new-app": { name: "New App", description: "One line about it.", category: "Video", categoryAr: "AR", features: ["a", "b"], featuresAr: ["x", "y"], dataFolder: "NewApp" },
    "absent": { name: "Not In The Catalog" } } }));
  const worded = mod.applyWords([{ id: "new-app" }, { id: "keepme" }], wordsPath);
  check("an app takes its name from the words file", worded[0].name === "New App" && worded[0].description === "One line about it.");
  check("its category and features come with it", worded[0].category === "Video" && worded[0].features.length === 2 && worded[0].featuresAr.length === 2);
  check("an app with no words is left alone", worded[1].name === undefined);
  check("a words entry for an app that is not there is ignored", worded.length === 2);

  // Two platforms, two machines, two versions. Each platform is offered its own newest build,
  // and neither can be given the other's package.
  const win = mod.entryFromRelease({ tag_name: "matbo-hub-v0.1.61", published_at: "2026-12-06T00:00:00Z",
    assets: [{ name: "matbohub-win-x64-0.1.61.zip", size: 10, digest: "sha256:" + "ab".repeat(32) }] }, "o/r", "");
  const mac = mod.entryFromRelease({ tag_name: "matbo-hub-v0.1.60", published_at: "2026-12-05T00:00:00Z",
    assets: [{ name: "MatboHub-0.1.60-arm64.dmg", size: 20, digest: "sha256:" + "cd".repeat(32) }] }, "o/r", "");
  check("a release with only a Mac build is a real entry", mac && mac.downloads["macos-arm64"] && !mac.downloads["windows-x64"]);
  check("a Mac entry carries no Windows top-level package", mac && mac.asset === "" && mac.sha256 === "");
  check("each platform records the version it was built from",
    win.downloads["windows-x64"].version === "0.1.61" && mac.downloads["macos-arm64"].version === "0.1.60");

  const merged = mod.merge([win], [mac])[0];
  check("the Mac build stays when the Windows build is ahead", !!merged.downloads["macos-arm64"] && !!merged.downloads["windows-x64"]);
  check("the entry reports the newest of the two", merged.version === "0.1.61");
  check("the Windows download is still the Windows one", merged.downloads["windows-x64"].asset === "matbohub-win-x64-0.1.61.zip");
  check("the Mac download is still the Mac one", merged.downloads["macos-arm64"].asset === "MatboHub-0.1.60-arm64.dmg");
  const back = mod.merge([mac], [win])[0];
  check("the order the two arrive in does not matter", back.version === "0.1.61" && !!back.downloads["macos-arm64"]);

  // One release, two platforms, the names the Mac workflow and the Windows workflow use.
  const both = mod.entryFromRelease({ tag_name: "matbo-hub-v0.1.62", published_at: "2026-12-07T00:00:00Z",
    assets: [
      { name: "MatboHub-0.1.62-win.zip", size: 30, digest: "sha256:" + "12".repeat(32) },
      { name: "MatboHub-0.1.62-mac.dmg", size: 40, digest: "sha256:" + "34".repeat(32) },
    ] }, "o/r", "");
  check("one release can carry both platforms", !!both.downloads["windows-x64"] && !!both.downloads["macos-arm64"]);
  check("the Windows download is the -win file", both.downloads["windows-x64"].asset === "MatboHub-0.1.62-win.zip");
  check("the Mac download is the -mac file", both.downloads["macos-arm64"].asset === "MatboHub-0.1.62-mac.dmg");
  check("both name the same version", both.downloads["windows-x64"].version === "0.1.62" && both.downloads["macos-arm64"].version === "0.1.62");
  check("the entry lists both platforms", both.platforms.length === 2);

  // A package whose name says Mac never becomes the Windows download, whatever else it says.
  const sneaky = mod.entryFromRelease({ tag_name: "matbo-hub-v0.1.62",
    assets: [{ name: "matbohub-win-x64-mac-0.1.62.zip", size: 1, digest: "sha256:" + "ef".repeat(32) }] }, "o/r", "");
  check("a Mac package is never recorded as the Windows one", !sneaky || !sneaky.downloads["windows-x64"]);

  process.exit(failed ? 1 : 0);
})();
