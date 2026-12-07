const assert = require('assert');
const C = require('../src/classify');
// every cause has a sentence in both languages, and an action
for (const key of Object.keys(C.CAUSES)) {
  for (const lang of ['ar', 'en']) {
    const p = C.proposal({ cause: key }, lang);
    assert(p.label && p.what && p.approve, 'missing text for ' + key + ' ' + lang);
    assert(p.what.length > 10, 'the sentence must say what will happen: ' + key);
  }
}
assert.equal(C.causeOf({ code: 'EBUSY' }), 'in-use');
assert.equal(C.causeOf({ code: 'ENOSPC' }), 'space');
assert.equal(C.causeOf({ code: 'ENAMETOOLONG' }), 'name-length');
assert.equal(C.causeOf({ code: 'EACCES' }), 'permission');
assert.equal(C.causeOf({ code: 'ENOENT' }), 'source-gone');
assert.equal(C.causeOf({ code: 'WAT' }), 'unknown');
assert.equal(C.causeOf({ cause: 'drive-offline', code: 'ENOENT' }), 'drive-offline', 'an explicit cause wins over the code');
assert.equal(C.proposal({ code: 'EBUSY' }).transient, true, 'in-use retries on its own');
assert.equal(C.proposal({ code: 'EEXIST' }).action, 'keep-both', 'a conflict never overwrites');
assert.equal(C.proposal({ code: 'ENOSPC' }).transient, false, 'space needs a decision');
const s = C.summaryOf({ code: 'ENOSPC', message: 'no space left on device' });
assert(s.startsWith('space') && s.includes('ENOSPC'), 'summary names the cause and the code');
assert(!s.includes('/'), 'summary carries no path');
console.log('classify: PASS', Object.keys(C.CAUSES).length, 'causes');
