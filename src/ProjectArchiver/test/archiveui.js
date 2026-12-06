// Archive page: the zero-clip reason is shown, and missing clips are explained instead of a dead checkbox.
const fs=require('fs'),path=require('path'),os=require('os');
// Needs Chrome and puppeteer-core, which are not part of the app's dependencies. Skips cleanly without them.
const CHROME=process.env.CHROME||'/usr/bin/google-chrome';
let puppeteer;try{puppeteer=require('puppeteer-core')}catch{console.log('SKIP: puppeteer-core is not installed');process.exit(0)}
if(!fs.existsSync(CHROME)){console.log('SKIP: no Chrome at '+CHROME);process.exit(0)}
const {start}=require('../src/server'),mk=require('./make-sample');
const out=process.env.SHOTS||'';
(async()=>{
const t=fs.mkdtempSync(path.join(os.tmpdir(),'pau-'));process.env.LOCALAPPDATA=t;
const empty=mk(path.join(t,'Empty'),0,3,0), full=mk(path.join(t,'Full'),40,5,2);
const A={project:empty.proj};
const {srv,port}=await start({pick:async k=>A[k]});
const b=await puppeteer.launch({executablePath:CHROME,args:['--no-sandbox'],defaultViewport:{width:1368,height:840}});
const pg=await b.newPage();await pg.goto(`http://127.0.0.1:${port}/`);
const ok=(c,m)=>{console.log(c?'PASS':'FAIL',m);if(!c)process.exitCode=1};
const shot=n=>out&&pg.screenshot({path:path.join(out,n)});
await pg.click('#pickp');await pg.waitForFunction(()=>!document.getElementById('stats').classList.contains('hide'));
ok(await pg.$eval('#go',e=>e.disabled),'start stays disabled with 0 used clips');
const eta=await pg.$eval('#eta',e=>e.textContent);
ok(/لا مقاطع مستخدمة/.test(eta),'reason shown next to it: '+eta);
ok(await pg.$eval('#eta',e=>e.className.includes('err')),'reason styled as a blocking message');
ok((await pg.$$('#keepm')).length===0,'no dead checkbox');
const note=await pg.$eval('[data-k=keepmiss_note]',e=>e.textContent);
ok(note.length>10,'missing-clip note shown: '+note);
ok(await pg.$eval('#files',e=>e.classList.contains('hide')),'file list card hidden when empty');
await shot('a1-empty.png');
A.project=full.proj;await pg.click('#pickp');await pg.waitForFunction(()=>/الوقت المتوقع/.test(document.getElementById('eta').textContent),{timeout:20000});
ok(!(await pg.$eval('#go',e=>e.disabled)),'start enabled when clips exist');
const eta2=await pg.$eval('#eta',e=>e.textContent);
ok(/الوقت المتوقع/.test(eta2),'estimate back when clips exist: '+eta2);
ok(!(await pg.$eval('#files',e=>e.classList.contains('hide'))),'file list card shown when there are files');
await shot('a2-ready.png');
await b.close();srv.close();process.exit(process.exitCode||0)})().catch(e=>{console.error(e);process.exit(1)});
