// The Hub's own hubbuild.json: what the Builder reads when it is pointed at this source tree.
// It is the same contract a project uses, so the Hub is packaged and installed like any app,
// and nothing here is special-cased in the Builder.
//
//   node tests/hub-build-manifest/run.js
//
// The paths are checked against the tree, because a manifest that points at a folder the build
// never writes is a build that succeeds and then packages nothing.
const fs = require("node:fs");
const path = require("node:path");

const root = path.join(__dirname, "../..");
let failed = 0;
const check = (name, ok, detail = "") => {
  if (ok) console.log("ok   " + name);
  else { failed++; console.log("FAIL " + name + (detail ? "  (" + detail + ")" : "")); }
};

const file = path.join(root, "hubbuild.json");
check("the Hub carries a hubbuild.json", fs.existsSync(file));
if (!fs.existsSync(file)) process.exit(1);

let m = null;
try { m = JSON.parse(fs.readFileSync(file, "utf8").replace(/^\uFEFF/, "")); } catch (e) { m = null; }
check("it parses", !!m);

if (m) {
  check("the id is the Hub's own app id", m.id === "matbo-hub", String(m.id));
  check("it has a name", typeof m.name === "string" && m.name.trim() !== "");
  check("it says how to build", typeof m.build === "string" && m.build.includes("dotnet publish"));
  check("the build names a project that exists", (() => {
    const hit = /([\w./\\-]+\.csproj)/.exec(m.build || "");
    return !!hit && fs.existsSync(path.join(root, hit[1]));
  })(), String(m.build));
  check("the build asks for the Windows runtime, the way the release does",
    /-r\s+win-x64/.test(m.build || "") && /--self-contained\s+false/.test(m.build || ""));
  check("it says what to take", typeof m.output === "string" && m.output.includes("publish"));
  check("the output sits under the project it builds", String(m.output).startsWith("src/MatboHub.Windows/"));
  check("it names the executable the assembly produces", m.exe === "MatboHub.exe", String(m.exe));
  check("the icon it points at is in the tree",
    typeof m.icon === "string" && fs.existsSync(path.join(root, m.icon)), String(m.icon));
  check("installing the Hub does not relaunch it", m.launchAfterInstall === false);
}

console.log(failed ? `\n${failed} check(s) failed` : "\nthe Hub's own manifest is sound");
process.exit(failed ? 1 : 0);
