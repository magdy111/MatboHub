const fs=require('fs'),path=require('path'),os=require('os'),assert=require('assert');
process.env.PA_DATA=fs.mkdtempSync(path.join(os.tmpdir(),'pad-'));process.env.PA_ENDPOINT='https://127.0.0.1:9';
// the log lives in the folder the family shares; here it is that folder under the test's own root
process.env.PA_LOG_DIR=path.join(process.env.PA_DATA,'Documents','Instinct Logs');
const Log=require('../src/applog'),E=require('../src/engine');Log.init('9.9.9');
(async()=>{
const ctx={op:'archive',stage:'copy'};
// a failing run: truncated project file
const t=fs.mkdtempSync(path.join(os.tmpdir(),'pl-'));const mk=require('./make-sample');const sm=mk(path.join(t,'Secret Client'),2,0,0);
let err;try{await E.archive(sm.proj,'/nonexistent-dir/Secret Client out.zip',{trace:ctx})}catch(e){err=e}
assert(err);console.log('failed at',ctx.stage,err.code,err.message);
Log.report(ctx,err);await Log.flush();
const q=JSON.parse(fs.readFileSync(path.join(process.env.PA_DATA,'autoreport.json')));
console.log(q.pending.length,'queued (server unreachable)');console.log(q.pending[0].summary);
const all=JSON.stringify(q)+Log.tail(200);
for(const bad of ['Secret Client','pl-','/tmp/',os.userInfo().username.length>2?os.userInfo().username:'@@@']) assert(!all.includes(bad)||bad==='/tmp/'&&false,'leak: '+bad);
// same failure again is not queued twice
Log.report(ctx,err);assert.equal(JSON.parse(fs.readFileSync(path.join(process.env.PA_DATA,'autoreport.json'))).pending.length,1);
// success short form
const ok={op:'restore',stage:'done',kind:'aep',app:'After Effects',version:'head 0001',mode:'full',rewrite:'relinked copy written, original kept untouched',counts:{used:3,missing:0,copied:3,bytes:5e9}};
Log.report(ok);const q2=JSON.parse(fs.readFileSync(path.join(process.env.PA_DATA,'autoreport.json')));console.log('---');console.log(q2.pending[1].summary);
// switch off
Log.setSettings({autoReport:false});Log.report({op:'restore',stage:'done',kind:'drp',counts:{}});assert.equal(JSON.parse(fs.readFileSync(path.join(process.env.PA_DATA,'autoreport.json'))).pending.length,2);
// nothing switches the log off: an older build's switch in a settings file does not stop it
Log.setSettings({log:false});const before=Log.tail(1000);Log.info('this is written anyway');assert(Log.tail(1000)!==before);
assert.equal(Log.logFile(),path.join(process.env.PA_LOG_DIR,'archiver.log'),'the log goes to Documents/Instinct Logs');
// cap: the log rotates above 1 MB
Log.setSettings({log:true});for(let i=0;i<9000;i++)Log.info('x'.repeat(120));assert(fs.existsSync(path.join(Log.logDir(),'archiver.log.1')));
console.log('APPLOG PASS');
})().catch(e=>{console.error(e);process.exit(1)});
