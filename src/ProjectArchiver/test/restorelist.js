// Restore page: always-enabled button with a named reason, archive list, refusal handling, log line.
const fs=require('fs'),path=require('path'),os=require('os');
// Needs Chrome and puppeteer-core, which are not part of the app's dependencies. Skips cleanly without them.
const CHROME=process.env.CHROME||'/usr/bin/google-chrome';
let puppeteer;try{puppeteer=require('puppeteer-core')}catch{console.log('SKIP: puppeteer-core is not installed');process.exit(0)}
if(!fs.existsSync(CHROME)){console.log('SKIP: no Chrome at '+CHROME);process.exit(0)}
const {start}=require('../src/server'),mk=require('./make-sample');
const out=process.env.SHOTS||'';
(async()=>{
const t=fs.mkdtempSync(path.join(os.tmpdir(),'pal-'));process.env.LOCALAPPDATA=t;process.env.PA_LOG_DIR=path.join(t,'Instinct Logs');
const Log=require('../src/applog');
const s=mk(path.join(t,'Documentary'),60,77,2);
for(const p of s.used.slice(0,60))fs.truncateSync(p,(3+Math.floor(Math.random()*7))*1e6);
const A={project:s.proj,save:path.join(t,'Documentary.pa.zip'),zip:path.join(t,'Documentary.pa.zip'),dir:path.join(t,'Restored')};
let pickDir=true;
const {srv,port}=await start({pick:async k=>(k==='dir'&&!pickDir)?null:A[k]});
const b=await puppeteer.launch({executablePath:CHROME,args:['--no-sandbox'],defaultViewport:{width:1368,height:840}});
const pg=await b.newPage();await pg.goto(`http://127.0.0.1:${port}/`);
const ok=(c,m)=>{console.log(c?'PASS':'FAIL',m);if(!c)process.exitCode=1};
const shot=n=>out&&pg.screenshot({path:path.join(out,n)});
await pg.click('.rail .t[data-p=r]');
ok(!(await pg.$eval('#rgo',e=>e.disabled)),'button enabled with nothing chosen');
await pg.click('#rgo');
ok(/أرشيف/.test(await pg.$eval('#rhint',e=>e.textContent)),'press with nothing names what is missing: '+await pg.$eval('#rhint',e=>e.textContent));
await shot('r1-missing.png');
await pg.click('.rail .t[data-p=a]');await pg.click('#pickp');await pg.waitForFunction(()=>!document.getElementById('stats').classList.contains('hide'));
await pg.click('#go');await pg.waitForFunction(()=>/اكتملت|فشل|تعذّر/.test(document.getElementById('pres').textContent),{timeout:110000});
ok(fs.existsSync(A.save),'archive made by this build');
await pg.click('.rail .t[data-p=r]');await pg.waitForSelector('#alist button');
ok((await pg.$$('#alist button')).length===1,'archive appears in the list');
await shot('r2-list.png');
// restore through the row (no destination yet -> names the missing destination)
await pg.click('#alist button');await new Promise(r=>setTimeout(r,500));
ok(/وجهة/.test(await pg.$eval('#rhint',e=>e.textContent)),'row press without destination names it');
await pg.click('#pickd');await pg.waitForFunction(()=>document.getElementById('dpath').textContent.length>0);
await pg.click('#alist button');await pg.waitForFunction(()=>document.getElementById('rres').textContent.length>0,{timeout:110000});
const res=await pg.$eval('#rres',e=>e.textContent);console.log(res);
ok(fs.existsSync(A.dir)&&fs.readdirSync(A.dir).length>0,'restored folder has content');
await new Promise(r=>setTimeout(r,600)); // let the 150ms bar transition settle before the shot
const bar=await pg.evaluate(()=>{const f=document.getElementById('rbar');return {fill:f.getBoundingClientRect().width,track:f.parentElement.getBoundingClientRect().width}});
ok(Math.abs(bar.fill-bar.track)<1,'progress bar fill is full: '+JSON.stringify(bar));
await shot('r3-restored.png');
// refusal: fake a running job by pressing twice fast
await pg.evaluate(()=>{window.__r=[];});
const r1=await pg.evaluate(async()=>{const h={'x-app-token':TOKEN};const a=fetch('/api/restore',{method:'POST',headers:h,body:JSON.stringify({zip:S.zip,dest:S.dest,onConflict:'replace'})});const b=fetch('/api/restore',{method:'POST',headers:h,body:JSON.stringify({zip:S.zip,dest:S.dest,onConflict:'replace'})});return [await (await a).json(),await (await b).json()]});
ok(r1[0].started&&!r1[1].started&&r1[1].busy==='restore','second request refused with busy=restore');
await new Promise(r=>setTimeout(r,1500));
// UI path: run a long archive then press restore
await pg.evaluate(()=>{post('/api/archive',{project:S.project||'x',out:'x'}).catch(()=>{})});
await pg.waitForFunction(()=>!document.getElementById('rgo').disabled,{timeout:60000});
await pg.click('#rgo');await new Promise(r=>setTimeout(r,800));
console.log('after UI press:',await pg.$eval('#rhint',e=>e.textContent),'| rgo disabled:',await pg.$eval('#rgo',e=>e.disabled));
ok(!(await pg.$eval('#rgo',e=>e.disabled)),'button not left disabled');
Log.flush();
const log=fs.readFileSync(Log.logFile(),'utf8');
ok(/restore press: no archive chosen|neither archive/.test(log),'rejected press is in the log');
ok(/refused: restore is already running/.test(log),'server refusal is in the log');
await b.close();srv.close();process.exit(process.exitCode||0)})().catch(e=>{console.error(e);process.exit(1)});
