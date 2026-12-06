const fs = require('fs'), os = require('os'), path = require('path'), assert = require('assert');
const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'trlog-'));
process.env.TR_DATA = dir;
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

// the log writes, and the switch turns it off
Log.info('hello');
const file = path.join(dir, 'logs', 'transfer.log');
assert(fs.existsSync(file), 'log file written');
assert(fs.readFileSync(file, 'utf8').includes('hello'));
Log.setSettings({ log: false });
Log.info('while off');
assert(!fs.readFileSync(file, 'utf8').includes('while off'), 'logging respects the switch');
Log.setSettings({ log: true });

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
