// The install step must unpack beside the real folder and only then touch the existing copy.
const fs = require('fs'), path = require('path');
const src = fs.readFileSync(path.join(__dirname, '..', '..', 'src', 'MatboHub.Windows', 'Services', 'InstallService.cs'), 'utf8');
const extract = src.indexOf('ZipFile.ExtractToDirectory(zipPath, staging)');
const del = src.indexOf('Directory.Delete(target, true);');
const problems = [];
if (extract < 0) problems.push('the zip is no longer unpacked into a staging folder');
if (/ExtractToDirectory\(zipPath, target\)/.test(src)) problems.push('the zip is unpacked straight into the live folder');
if (extract >= 0 && del >= 0 && del < extract) problems.push('the existing folder is deleted before the new files are unpacked');
if (problems.length) { console.error('FAIL\n  ' + problems.join('\n  ')); process.exit(1); }
console.log('ok: install unpacks first, then swaps');

// State that decides which version runs must be written whole, never in place.
const dir = path.join(__dirname, '..', '..', 'src', 'MatboHub.Windows', 'Services');
const bad = [];
if (/File\.WriteAllText\(PointerFile\(/.test(src)) bad.push('the version pointer is written in place');
if (/File\.WriteAllText\(PathFor\(/.test(fs.readFileSync(path.join(dir, 'PendingMarker.cs'), 'utf8'))) bad.push('the pending-update marker is written in place');
if (/File\.WriteAllText\(statePath/.test(fs.readFileSync(path.join(dir, 'DownloadService.cs'), 'utf8'))) bad.push('the download resume state is written in place');
// The transfer moved out of DownloadService into DownloadEngine, so the rule follows it:
// whatever file holds the network reads, those reads go through the idle timeout.
const engine = path.join(dir, 'DownloadEngine.cs');
const transfer = fs.existsSync(engine) ? fs.readFileSync(engine, 'utf8') : fs.readFileSync(path.join(dir, 'DownloadService.cs'), 'utf8');
if (!/IdleRead\.ReadAsync/.test(transfer)) bad.push('downloads read without an idle timeout');
if (bad.length) { console.error('FAIL\n  ' + bad.join('\n  ')); process.exit(1); }
console.log('ok: state is written whole, downloads have an idle timeout');
