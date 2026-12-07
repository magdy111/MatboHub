// Static checks on the Setup script, since Inno Setup cannot run on the build machines here.
const fs = require('fs');
const path = require('path');
const iss = fs.readFileSync(path.join(__dirname, '..', '..', 'installer', 'matbo-hub.iss'), 'utf8');
const problems = [];

const prep = iss.slice(iss.indexOf('function PrepareToInstall'));
const body = prep.slice(0, prep.indexOf('\nend;') + 5);

// An open Hub must be ended before the files are replaced, or the Start button at the end opens
// a second copy that quits at the single-instance check and leaves the old version running.
if (!/taskkill[^\n]*\/IM MatboHub\.exe/.test(body)) problems.push('PrepareToInstall does not end a running MatboHub.exe');
if (!/taskkill[^\n]*\/IM AppsHub\.exe/.test(body)) problems.push('PrepareToInstall no longer ends the old AppsHub.exe');

// An uninstall must never take the Builder's two marker files with the data folder. These three
// checks were lost once already, when a merge resolved this file to one side and took the other
// side's fixes with it, so they sit here with the reason written down.
if (/\[UninstallDelete\][^\[]*localappdata[^\n]*(MatboHub|AppsHub)/.test(iss)) problems.push('UninstallDelete removes the data folder whole, which would delete builder.unlock');
const emptier = iss.slice(iss.indexOf('procedure EmptyDataFolder'));
if (!/builder\.unlock/.test(emptier) || !/builder\.grant/.test(emptier) || !/usPostUninstall/.test(emptier)) problems.push('the uninstall step no longer keeps builder.unlock and builder.grant');
if (!/EmptyDataFolder\(ExpandConstant\('\{localappdata\}\\MatboHub'\)\)/.test(iss)) problems.push('the uninstall no longer empties the MatboHub data folder');

// The runtime check must not go back to the name that never matched the real 2.x package, and
// a machine that has the runtime healthy must not be sent to download it again.
if (/Microsoft\.WindowsAppRuntime\.2\.7\*/.test(iss.replace(/\/\/[^\n]*/g, ''))) problems.push('the runtime check matches the package name Microsoft.WindowsAppRuntime.2.7*, which is not the name of the real package');
if (!/Check: RuntimeBroken/.test(iss) || !/--quiet --force/.test(iss)) problems.push('a broken runtime is no longer repaired with --force');
if (!/function NeedRuntime\(\): Boolean;\s*begin\s*Result := RuntimeState\(\) <> 0;/.test(iss)) problems.push('NeedRuntime is not "anything but healthy"');

if (problems.length) { console.error('FAIL\n  ' + problems.join('\n  ')); process.exit(1); }
console.log('ok: setup ends a running Hub before replacing it');
console.log('ok: uninstall keeps builder.unlock and builder.grant');
console.log('ok: runtime check matches the real package and repairs with --force');
