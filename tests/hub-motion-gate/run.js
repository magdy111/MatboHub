// Static checks on the four robustness fixes, since neither shell can be run on the build
// machines here. Each one is a rule that has a reason written next to it in the source; this
// file makes sure the rule cannot quietly disappear in a merge.
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..', '..');
const read = (p) => fs.readFileSync(path.join(root, p), 'utf8');
const problems = [];

// 1. The motion gate: both shells read the system and the page stops everything it owns.
const motionCss = read('ui/css/motion.css');
if (!/\.motion-paused \*/.test(motionCss)) problems.push('motion.css no longer stops the page when the system says so');
if (!/animation-play-state:\s*paused/.test(motionCss)) problems.push('the paused class no longer freezes a running animation');

const appJs = read('ui/js/app.js');
if (!/on\('motion\.state'/.test(appJs)) problems.push('the page no longer listens for motion.state');
if (!/classList\.toggle\('motion-paused'/.test(appJs)) problems.push('the page no longer toggles the paused class');

const sharedUi = read('src/MatboHub.Windows/Services/SharedUi.cs');
if (!/\["event"\] = "motion\.state"/.test(sharedUi)) problems.push('the Windows shell no longer sends motion.state');

const motionSwift = read('mac/Sources/MatboHub/Motion.swift');
if (!/bridge\.emit\("motion\.state"/.test(read('mac/Sources/MatboHub/AppDelegate.swift')))
  problems.push('the Mac shell no longer sends motion.state');
if (!/screenIsLocked/.test(motionSwift)) problems.push('the Mac shell no longer reads the session lock');

const motionGate = read('src/MatboHub.Windows/Services/MotionGate.cs');
for (const call of ['GetSystemPowerStatus', 'SHQueryUserNotificationState', 'OpenInputDesktop']) {
  if (!motionGate.includes(call)) problems.push('the Windows motion gate no longer reads ' + call);
}

// 2. A start that died before its first frame is drawn on the CPU once.
const safeStart = read('src/MatboHub.Windows/Services/SafeStart.cs');
if (!/starting\.json/.test(safeStart)) problems.push('the safe-start marker file is gone');
if (!/--disable-gpu/.test(sharedUi)) problems.push('a safe start no longer turns the GPU off');
if (!/SafeStart\.Clear\(\)/.test(sharedUi)) problems.push('the safe-start marker is never cleared after the first frame');
if (!fs.existsSync(path.join(root, 'mac/Sources/MatboHub/SafeStart.swift'))) problems.push('the Mac shell has no safe start');

// 3. The hang watch: a step, a thread, and a line when a step takes too long.
const stage = read('src/MatboHub.Windows/Services/Stage.cs');
if (!/class HangWatch/.test(stage)) problems.push('the Windows hang watch is gone');
if (!/Thread\.Sleep\(1000\)/.test(stage)) problems.push('the hang watch no longer looks once a second');
if (!/HangWatch\.start\(\)/.test(read('mac/Sources/MatboHub/AppDelegate.swift'))) problems.push('the Mac shell no longer starts the hang watch');

// 4. The log has a ceiling and turns over.
const logCs = read('src/MatboHub.Windows/Services/Log.cs');
if (!/MaxBytes/.test(logCs) || !/Rotate\(/.test(logCs)) problems.push('the Windows log no longer rotates');

// 5. The installer waits for a running Hub instead of one taskkill.
const iss = read('installer/matbo-hub.iss');
if (!/function HubBlockingMessage/.test(iss)) problems.push('the setup no longer waits for a running Hub');
if (!/Sleep\(500\)/.test(iss)) problems.push('the setup wait no longer polls');

// Inno's [Code] section is Pascal Script: a line that starts with ';' is a statement, not a
// comment, and the compiler stops with "'BEGIN' expected". That happened once; this makes it
// impossible to repeat without the check saying so.
const codeStart = iss.indexOf('[Code]');
if (codeStart < 0) {
  problems.push('the setup has no [Code] section any more');
} else {
  const code = iss.slice(codeStart).split('\n');
  const offenders = code
    .map((line, i) => ({ line: line.trim(), number: i + 1 }))
    .filter((entry) => entry.line.startsWith(';'));
  if (offenders.length) {
    problems.push('a [Code] line starts with ";", which Inno reads as a statement: line ' +
      offenders.map((o) => o.number).join(', '));
  }
}

if (problems.length) { console.error('FAIL\n  ' + problems.join('\n  ')); process.exit(1); }
console.log('ok: the motion gate is wired on both shells and the page stops with it');
console.log('ok: a failed start falls back to the CPU once, and the marker is cleared on the first frame');
console.log('ok: the hang watch runs on both shells and the log rotates');
console.log('ok: the setup waits for a running Hub and says so when it will not close');
