// UI replay of comparisons, actual panel bindings with deterministic prices.
const assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path"),{chromium}=require("playwright");
const {host,installedReact,model,file}=require("./overview-smoke.cjs");
const selected={label:"Valley Highway",seconds:364,clear:328,meters:3750,minute:510,simulation:195,wait:0,walk:0,walkMeters:0,transfers:0};
const other={...selected,label:"Bedford Street",seconds:383,clear:351,meters:3610,simulation:204};
const transit={label:"Bus 1",seconds:309,clear:174,meters:1470,minute:530,simulation:240,wait:95,walk:0,ride:214,walkMeters:0,transfers:0};
const paths={before:model.routes[0].lines,after:model.routes[1].lines};
const why={selected,other,same:false,mode:0,otherKind:"clear",theoretical:false,original:364,...paths};
const trip={id:4,name:"Morning commute",mode:0,before:selected,start:"Bedford Street",end:"Elm Street"};
const place={id:8,name:"Office",kind:"Building",valid:true,label:"16 Elm Street"};
const state={...model,mapVersion:10,mapViewId:20,limits:[-1500,-1500,1800,1800]};
const capture=i=>JSON.parse(fs.readFileSync(path.join(__dirname,"../out/stock-0.9.0/board-"+i+".json"),"utf8"));

async function replayStock(page,width,btn,call,set,snap,verify){
 const drive=capture(2),saved=capture(4),checked=capture(5),replacement=capture(6),undo=capture(7),bus=capture(11);
 const oldCity=JSON.parse(fs.readFileSync(path.join(__dirname,"../out/explore-0.7.6/city.json"),"utf8"));
 assert(drive.why.selected.clear>0&&drive.why.selected.seconds>0);
 assert(drive.why.before.length>0&&bus.why.before.length>0);
 for(const board of [drive,bus]){
   const detail=board.why;
   if(detail.other)assert.equal(detail.selected.frame,detail.other.frame);
   if(detail.same)assert.deepEqual(detail.before,detail.after);
 }
 const trip=checked.trips[0];
 assert.equal(checked.trips.length,2);
 assert.equal(trip.start,checked.trips[1].end);
 assert.equal(trip.end,checked.trips[1].start);
 for(const [i,row] of checked.trips.entries()){
   assert.deepEqual(saved.trips[i].before,row.before);
   assert(row.after.seconds>0);
   assert.deepEqual(undo.trips[i].before,row.before);
 }
 assert.deepEqual(replacement.trips[0].before,trip.after);
 assert.equal(replacement.undo,trip.id);
 assert.equal(undo.undo,0);
 const tr=bus.why.selected;
 assert.equal(tr.seconds,tr.ride+tr.walk+tr.wait);
 const scene=async (board,start,end)=>{
   const t=board.why.selected,lines=board.why.before;
   const a=lines[0].slice(1,3),b=lines.at(-1).slice(-2);
   const route={...state.routes[0],lines,start:a,end:b,via:t.label,meters:t.meters,seconds:t.seconds,
     clearSeconds:t.clear,simulationSeconds:t.simulation,length:t.meters};
   const current={...state,start,end,mode:board.why.mode,limits:oldCity.state.limits,
     originPin:a,destinationPin:b,routes:[route],traffic:false};
   await page.evaluate(data=>{
     if(innerWidth>1500){
       localStorage.setItem("CityDirections.windows.v1",JSON.stringify({map:{x:452,y:48,w:1420,h:970}}));
       testHost.reload();
     }
     testHost.reset(data);
   },{state:current,mapDetail:{...oldCity.mapDetail,mapVersion:current.mapVersion},comparisons:{}});
   if(width>1500)await btn("Expand overview").click();
   await btn("Why this route?").click();
   await set({...board,sequence:(await call("why")).sequence});
   assert((await page.locator(".cd-cmp").innerText()).includes(t.label));
   assert.equal(await page.locator(".cd-cmp-strip").count(),1);
   await verify();
 };
 await scene(drive,trip.start,trip.end);
 await snap("stock-drive");
 await btn("Close comparisons").click();
 await btn("Saved places & trips").click();
 const {sequence}=await call("list");
 await set({...checked,sequence});
 assert.match(await page.locator(".cd-cmp").innerText(),/2 of 2 compared/);
 await btn("Compare "+trip.name).click();
 assert.equal((await call("focus")).id,trip.id);
 await set({...replacement,sequence});
 await btn("Undo baseline change").evaluate(el=>el.click());
 await call("undo");await set({...undo,sequence});
 if(trip.same)assert.equal(await btn("Both paths").count(),0,"Skip duplicate path controls");
 await verify();await snap("stock-detail");
 await btn("Close comparisons").click();
 await scene(bus,"Elm Street · 8","Elm Street · 12");
 assert.match(await page.locator(".cd-cmp").innerText(),/Waiting/);
 await snap("stock-bus");
 console.log("Stock comparison replay at "+width+": frozen benchmark, opposite directions, repricing and "+tr.label+" component sum passed");
}
async function run(browser,width,height){
 const page=await browser.newPage({viewport:{width,height},offline:true});
 const errors=[];
 page.setDefaultTimeout(3600);
 page.on("pageerror",e=>errors.push(e.message));
 page.on("console",m=>{if(m.type()==="error"||m.type()==="warning")errors.push(m.text().slice(0,600));});
 await page.route("**/*",r=>r.fulfill({contentType:"text/html",body:"<!doctype html><body></body>"}));
 await page.goto("http://compare.test/");
 const font=(w,n)=>"@font-face{font-family:Overpass;font-weight:"+w+";src:url(data:font/ttf;base64,"+
  fs.readFileSync(path.join(process.env.CITY_DIRECTIONS_GAME||path.join(__dirname,"../.."),"Cities2_Data/Content/Game/UI/Fonts/Overpass-"+n+".ttf")).toString("base64")+")}";
 await page.addStyleTag({content:font(400,"Regular")+font(600,"Bold")+"html{font-size:1px;--fontFamily:Overpass;font-family:Overpass}body{margin:0;background:#9db6ba}"+file("css")});
 await page.addScriptTag({content:installedReact()});
 await page.evaluate(host,{source:file("mjs"),initial:state});
 const btn=n=>page.getByRole("button",{name:n,exact:true});
 const call=async verb=>{
  const q=await page.evaluate(()=>JSON.parse(testHost.calls.filter(c=>c[0]==="tripRequest").at(-1)[1]));
  assert.equal(q.verb,verb);return q;
 };
 const set=o=>page.evaluate(obj=>{testHost.values.comparisons=obj;testHost.render();},o);
 const snap=async n=>{
  if(!process.argv.includes("--pictures"))return;
  const folder=path.join(__dirname,"../out/visual");
  fs.mkdirSync(folder,{recursive:true});
  await page.screenshot({path:path.join(folder,"compare-"+n+"-"+width+".png")});
 };
 const verify=async()=>{
  assert.deepEqual(errors,[]);
  assert(await page.locator(".cd-cmp").evaluate(n=>n.getBoundingClientRect().bottom<=innerHeight+1));
  const bounds=await page.locator(".cd-cmp").boundingBox();
  const bad=await page.locator(".cd-cmp button").evaluateAll((buttons,b)=>buttons.filter(el=>{
    const r=el.getBoundingClientRect();
    return r.width&&r.height&&(r.left<b.x-1||r.right>b.x+b.width+1);
  }).map(el=>el.getAttribute("aria-label")),bounds);
  assert.deepEqual(bad,[]);
 };
 try{
  if(process.argv.includes("--stock"))return await replayStock(page,width,btn,call,set,snap,verify);
  if(width>=1600)await btn("Expand overview").click();
  await btn("Why this route?").click();
  const {sequence}=await call("why");
  await set({sequence:sequence+193,why});
  assert.equal(await page.locator(".cd-cmp-lead").count(),0,"Reject stale reply");
  await set({sequence,why});
  assert.match(await page.locator(".cd-cmp-lead").innerText(),/19 sec faster/);
  const content=page.locator(".cd-cmp");
  assert.match(await content.innerText(),/36 sec/);
  await verify();await snap("why");
  await btn("Save trip").click();
  assert.match(await content.innerText(),/6m 4s/,"Save the quoted time, even if the route card was stale");
  await page.getByRole("textbox",{name:"Trip name"}).fill(trip.name);
  await btn("Also save reverse").click();
  await btn("Save trip").click();
  const q=await call("save");
  assert.equal(q.name,trip.name);assert(q.reverse&&q.fromWhy);
  const rows=[trip,{...trip,id:5,name:"Evening return"}];
  await set({sequence,trips:rows});
  await btn("Check all").click();
  await call("check");
  await set({sequence,trips:rows,busy:true,total:2,done:1});
  await btn("Cancel check").click();await call("cancel");
  rows[0]={...trip,after:other,checkedNow:true};
  rows[1]={...rows[1],reason:"A saved endpoint changed or lost access.",checkedNow:true};
  await set({sequence,trips:rows});
  assert.match(await content.innerText(),/1 of 2 compared/);
  await btn("Issues").click();await verify();await snap("list");
  await btn("Compare Morning commute").click();
  assert.equal((await call("focus")).id,4);
  await set({sequence,trips:rows,focus:4,paths});
  assert.match(await content.innerText(),/19 sec slower/);await verify();await snap("detail");
  await btn("Replace baseline").evaluate(el=>el.click());
  assert.equal((await call("replace")).id,4);
  await set({sequence,trips:rows,focus:4,paths,undo:4});
  await btn("Undo baseline change").evaluate(el=>el.click());
  await call("undo");
  await btn("Back from comparisons").click();
  rows[1]={...rows[1],reason:"",after:{...selected,seconds:330}};
  await set({sequence,trips:rows});
  await btn("Compare Evening return").click();
  assert.equal((await call("focus")).id,5);
  await set({sequence,trips:rows,focus:5,paths});
  assert.match(await content.innerText(),/34 sec faster/);
  assert.match(await content.innerText(),/5m 30s/);
  assert.doesNotMatch(await content.innerText(),/6m 23s/,"Now must belong to the newly focused trip");
  await btn("Close comparisons").click();
  await btn("Saved places & trips").click();
  const request=await call("list");
  await set({sequence:request.sequence,places:[],trips:rows});
  await btn("Places · 0").click();
  await btn("Save start").click();
  await page.getByRole("textbox",{name:"Place name"}).fill(place.name);
  await btn("Save place").click();
  assert.equal((await call("place")).slot,0);
  await set({sequence:request.sequence,places:[place],trips:rows});
  await btn("Use Office as destination").click();
  assert.equal((await call("use")).slot,1);
  await set({sequence:request.sequence,applied:true});
  await btn("Why this route?").click();
  const seq=(await call("why")).sequence;
  await set({sequence:seq,why:{...why,mode:1,selected:transit,other:transit,same:true,original:309}});
  assert.match(await content.innerText(),/40 sec/);assert.match(await content.innerText(),/1m 35s/);
  await snap("transit");await verify();
  await btn("Close comparisons").click();
  assert.equal(await page.evaluate(()=>testHost.values.state.choice),0);
  console.log("Comparisons at "+width+": fixed-path pricing, stale replies, bookmarks, reverse, recheck, undo and transit breakdown passed");
 }catch(e){console.error(errors,await page.locator("body").innerText());await snap("error");throw e;}
 finally{await page.close();}
}
(async()=>{const browser=await chromium.launch({headless:true,executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
 try{await run(browser,1920,1080);await run(browser,1280,720);}finally{await browser.close();}})()
 .catch(e=>{console.error(e);process.exitCode=1;});
