const fs = require('fs'), os = require('os'), path = require('path'), assert = require('assert');
const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'trlog-'));
process.env.TR_DATA = dir;
process.env.TR_LOG_DIR = path.join(dir, 'Documents', 'Instinct Logs'); // the shared folder, under the test's own root
process.env.TR_ENDPOINT = 'https://127.0.0.1:1/'; // nothing leaves this machine during a test
const Log = require('../src/applog');
Log.init('1.0.0');

// paths and machine names never reach the log or a report
const dirty = 'failed at C:\\Users\\magdy\\Videos\\secret clip.mp4 and /Users/magdy/Documents/x.txt';
const clean = Log.clean(dirty);
assert(!clean.includes('magdy'), 'the user name is stripped');
assert(!/secret clip/.test(clean), 'the file name is stripped');
assert(clean.includes('<path'), 'a path becomes a placeholder: ' + clean);
assert.equal(Log.clean('nothing here'), 'nothing here');

// the log is written in the one folder the family shares, and nothing switches it off
Log.info('hello');
const file = path.join(dir, 'Documents', 'Instinct Logs', 'transfer.log');
assert.equal(Log.logFile(), file, 'the log goes to Documents/Instinct Logs: ' + Log.logFile());
assert(fs.existsSync(file), 'log file written');
assert(fs.readFileSync(file, 'utf8').includes('hello'));
Log.setSettings({ log: false }); // an older build's switch, still sitting in a settings file
Log.info('still written');
assert(fs.readFileSync(file, 'utf8').includes('still written'), 'there is no switch that turns the log off');
Log.setSettings({ log: true });

// with nothing set, the path is the same folder under the person's own profile
const home = fs.mkdtempSync(path.join(os.tmpdir(), 'trhome-'));
const { execFileSync } = require('child_process');
const printed = execFileSync(process.execPath, ['-e', "const L = require('./src/applog'); L.init('1'); L.info('hi'); process.stdout.write(L.logFile());"], {
  cwd: path.join(__dirname, '..'),
  env: Object.assign({}, process.env, { USERPROFILE: home, TR_DATA: path.join(home, 'data'), TR_LOG_DIR: '' })
}).toString();
assert.equal(printed, path.join(home, 'Documents', 'Instinct Logs', 'transfer.log'), 'the default is Documents/Instinct Logs: ' + printed);
assert(fs.existsSync(printed), 'and the folder is made on the way');

// reports are capped and deduplicated locally, and a failure to send keeps them queued
const ctx = { op: 'copy', stage: 'finished', counts: { total: 3, copied: 2, failed: 1, bytes: 1e8, avgFile: 3e7, parallel: 2, verify: 'on', causes: { 'in-use': 1 } } };
const err = Object.assign(new Error('busy at C:\\Users\\magdy\\a.mp4'), { code: 'EBUSY', cause: 'in-use' });
const summary = Log.summary(ctx, err);
assert(summary.includes('kind: failure') && summary.includes('error code: EBUSY'), 'summary says what happened: ' + summary);
assert(!summary.includes('a.mp4'), 'summary has no file name');
Log.report(ctx, err);
const st = JSON.parse(fs.readFileSync(path.join(dir, 'autoreport.json'), 'utf8'));
assert.equal(st.pending.length, 1, 'one report queued');
assert(!JSON.stringify(st).includes('magdy'), 'queued report carries no user name');
Log.report(ctx, err);
const st2 = JSON.parse(fs.readFileSync(path.join(dir, 'autoreport.json'), 'utf8'));
assert.equal(st2.pending.length, 1, 'the same case is not queued twice');
Log.report(ctx, Object.assign(new Error('busy'), { code: 'EBUSY', cause: 'in-use' }));
assert.equal(JSON.parse(fs.readFileSync(path.join(dir, 'autoreport.json'), 'utf8')).pending.length, 1, 'same signature, still one');
const off = Log.setSettings({ autoReport: false });
assert.equal(off.autoReport, false, 'the report switch is stored');
console.log('applog: PASS');
