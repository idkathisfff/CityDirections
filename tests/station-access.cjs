// UI interaction replay against the game's installed React packages.
// Prefer the saved stock diagnostic. A small deterministic fixture supports clean builds.
const assert=require("node:assert/strict");
const fs=require("node:fs"), path=require("node:path");
const {chromium}=require("playwright");
const {host,installedReact,model,file}=require("./overview-smoke.cjs");
const read=p=>JSON.parse(fs.readFileSync(p,"utf8").replace(/^\uFEFF/,""));
const folder=path.join(__dirname,"../out");
const snapshot=path.join(folder,"stock-0.8.0/access-to.json");
const cityFile=path.join(folder,"explore-0.7.6/city.json");
const live=fs.existsSync(snapshot)&&!process.argv.includes("--fixture");
const anchor={x:0,z:0};
function example(){
 const station={name:"Bedford Central",entrances:[{...anchor,name:"Bedford Central",id:123,token:1}],
  platforms:[0,1].map((i)=>({id:i+2,name:"Bedford Central",station:123,calls:[0,1,2].map(j=>({
    token:i*3+j+2,id:100+j+3*i,line:10+j,name:"Bedford Central · "+(j+1),type:j===2?"Tram":"Train",
    service:["North Coast","S2","T3"][j],next:i?"Deerfield Park":"Robin Street",active:true,available:true,
    color:["#1357bd","#b5354a","#047963"][j],x:i*20,z:j*5
  }))}))};
 const lots=[];
 for(let i=-6;i<=6;i++)for(let j=-5;j<=5;j++)if(i||j)lots.push([i*104,j*98,29,0,0,31,lots.length+300,Math.floor(Math.hypot(i,j)*127)]);
 const selected=lots[29];
 return {station,walkingAccess:{...anchor,id:100,line:10,token:2,from:false,lots,total:lots.length,checkedCount:lots.length,unknown:0},
    walkingPath:{name:"Library",site:selected[6],seconds:selected[7],lines:[[0,selected[0],selected[1],-120,0,-20,0,0,0]]}};
}
const input=live?read(snapshot):example();
const reverse=live?read(path.join(folder,"stock-0.8.0/access-from.json")):null;
const {station,walkingAccess:a,walkingPath:t}=input;
const chosen=station.platforms.flatMap(p=>p.calls).find(c=>c.id===a.id);
assert(chosen&&chosen.token===a.token);
const agency=station.entrances[0],x=agency.x,z=agency.z;
async function test(browser,width,height){
 const page=await browser.newPage({viewport:{width,height},offline:true});
 page.setDefaultTimeout(4000);
 const errors=[];page.on("pageerror",e=>errors.push(e.message));
 page.on("console",m=>{if(m.type()==="error"||m.type()==="warning")errors.push(m.text().slice(0,400))});
 await page.route("**/*",r=>r.fulfill({contentType:"text/html",body:"<!doctype html><body></body>"}));
 await page.goto("http://citydirections.test/");
 const font=(w,n)=>"@font-face{font-family:Overpass;font-weight:"+w+";src:url(data:font/ttf;base64,"+
  fs.readFileSync(path.join(process.env.CITY_DIRECTIONS_GAME||path.join(__dirname,"../.."),"Cities2_Data/Content/Game/UI/Fonts/Overpass-"+n+".ttf")).toString("base64")+")}";
 await page.addStyleTag({content:font(400,"Regular")+font(600,"Bold")+"html{font-size:1px;--fontFamily:Overpass;font-family:Overpass}body{margin:0;background:#9db6ba}"+file("css")});
 const detail=live&&fs.existsSync(cityFile)?read(cityFile).mapDetail:{roads:[],lots:[]};
 const state={...model,mapVersion:40,limits:[x-1600,z-1100,x+1600,z+1100],routes:[],choice:0,mode:0,start:"",end:"",picking:0};
 const stationPOI={...agency,kind:"station",type:"Train"};
 const places=[stationPOI,...(detail.places||[]).filter(p=>p.id!==agency.id)];
 const mapDetail={...detail,id:5,mapVersion:40,places,stops:[],whole:true,reusable:true};
 await page.addScriptTag({content:installedReact()});
 await page.evaluate(host,{source:file("mjs"),initial:state});
 await page.evaluate(o=>{
  if(innerWidth>1500){
   localStorage.setItem("CityDirections.windows.v1",JSON.stringify({map:{x:452,y:48,w:1420,h:970}}));
   testHost.reload();
  }
  testHost.reset(o);
 },{state,mapDetail});
 const btn=n=>page.getByRole("button",{name:n,exact:true});
 const call=n=>page.evaluate(key=>JSON.parse(testHost.calls.filter(c=>c[0]===key).at(-1)[1]),n);
 const set=o=>page.evaluate(obj=>{Object.assign(testHost.values,obj);testHost.render();},o);
 const snap=async n=>{
  if(process.argv.includes("--pictures"))await page.screenshot({path:path.join(folder,"visual","access-"+n+"-"+width+".png")});
 };
 try{
  if(width>1500)await btn("Expand overview").click();
  const canvas=page.locator(".cd-map-canvas");
  await canvas.waitFor();
  const center=await canvas.boundingBox();
  if(width>1500)assert(center.width>=1200&&center.height>=840);
  await page.mouse.click(center.x+center.width*.5,center.y+center.height*.5+8);
  await btn("Lines, platforms and walking access").click();
  const [version,seq,op,...ids]=await call("stationRequest");
  assert(version===40&&op===0&&ids.includes(agency.id));
  await set({stationSheet:{...station,sequence:seq}});
  const choices=page.locator(".cd-hub-option");
  const all=[...station.entrances,...station.platforms.flatMap(p=>p.calls)];
  assert.equal(await choices.count(),all.length);
  const row=choices.nth(all.findIndex(c=>c.token===chosen.token));
  await row.click();
  await btn("Walking access").waitFor();
  if(width<1500){
   await page.locator(".cd-hub-title").hover();
   await page.mouse.wheel(0,170);
  }
  await snap("station");
  await btn("Walking access").click();
  const j=await call("walkingRequest");
  assert(j.token===chosen.token&&j.id===chosen.id&&j.line===chosen.line&&j.seconds===900&&!j.from);
  await set({walkingAccess:{...a,sequence:j.sequence}});
  await page.locator(".cd-hub-bands").waitFor();
  const within=a.lots.filter(l=>l[7]>=0&&l[7]<=900).length;
  assert.match(await page.locator(".cd-range-summary").innerText(),new RegExp(within+" buildings"));
  await btn("Within 5 minutes").click();
  const short=a.lots.filter(l=>l[7]>=0&&l[7]<=300).length;
  assert.match(await page.locator(".cd-range-summary").innerText(),new RegExp(short+" buildings"));
  assert.deepEqual(await call("walkingRequest"),j);
  await btn("Within 15 minutes").click();
  const lot=a.lots.find(l=>l[6]===t.site);
  assert(lot&&lot[7]===t.seconds&&t.lines.length);
  const b=await canvas.boundingBox(),scale=Math.min((b.width-24)/2640,(b.height-26)/2640);
  const hitX=b.x+b.width*.5+(lot[0]-chosen.x)*scale;
  const hitY=b.y+b.height*.5+8-(lot[1]-chosen.z)*scale;
  await page.mouse.click(hitX,hitY);
  const pathRequest=await call("walkingTrace");
  assert.deepEqual(pathRequest,{site:t.site,sequence:j.sequence});
  await set({walkingPath:{...t,sequence:j.sequence}});
  await btn("Clear walking path").waitFor();
  assert.equal(await page.locator(".cd-hub-trace .cd-label").textContent(),t.name);
  await snap("walk");
  assert(t.seconds>300);
  await btn("Within 5 minutes").click();
  assert.equal(await page.locator(".cd-hub-trace .cd-label").textContent(),t.name);
  assert.match(await page.locator(".cd-hub-trace").innerText(),/Outside limit/);
  assert.deepEqual(await call("walkingTrace"),pathRequest);
  await snap("outside");
  await btn("Within 15 minutes").click();
  assert.doesNotMatch(await page.locator(".cd-hub-trace").innerText(),/Outside limit/);
  if(!live){
   const far=a.lots.find(l=>l[7]>900);
   assert(far);
   await page.mouse.click(b.x+b.width*.5+far[0]*scale,b.y+b.height*.5+8-far[1]*scale);
   assert.deepEqual(await call("walkingTrace"),{site:far[6],sequence:j.sequence});
   await set({walkingPath:{...t,site:far[6],name:"Across the tracks",seconds:far[7],meters:1360,sequence:j.sequence,lines:[]}});
   assert.match(await page.locator(".cd-hub-trace").innerText(),/Outside limit/);
  }
  await btn("From station").click();
  const other=await call("walkingRequest");assert(other.from&&other.sequence!==j.sequence);
  assert.match(await page.locator(".cd-range-summary").innerText(),/^0 buildings/);
  if(reverse){
   const {walkingAccess:outward,walkingPath:back}=reverse;
   assert(outward.from&&outward.id===other.id&&outward.token===other.token&&outward.line===other.line);
   await set({walkingAccess:{...outward,sequence:other.sequence}});
   assert.match(await page.locator(".cd-range-summary").innerText(),new RegExp(outward.within+" buildings"));
   assert.equal(back.site,t.site);
   await page.mouse.click(hitX,hitY);
   assert.deepEqual(await call("walkingTrace"),{site:back.site,sequence:other.sequence});
   assert.equal(await page.locator(".cd-hub-trace .cd-label").textContent(),"Selected building","reject older inward trace at same site");
   await set({walkingPath:{...back,sequence:other.sequence}});
   assert.equal(await page.locator(".cd-hub-trace .cd-label").textContent(),back.name);
   await btn("Recheck walking access").click();
  }
  await btn("Cancel walking analysis").click();
  assert.deepEqual(await call("walkingRequest"),{});
  await btn("Start transit here").click();
  assert.deepEqual(await call("stationRequest"),[version,seq,1,chosen.token,0]);
  await set({stationSheet:{sequence:seq,applied:true}});
  await btn("Drive").waitFor();
  assert.deepEqual(errors,[]);
  console.log(width+"px "+(live?"stock replay":"fixture")+" station calls "+all.length+", walk counts "+short+" / "+within+", filters, trace and cancellation passed");
 }catch(err){console.log(errors,await page.locator("body").innerText());await snap("error");throw err;}
 finally{await page.close()}
}
(async()=>{const b=await chromium.launch({headless:true,executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
try{await test(b,1920,1080);await test(b,1280,720);}finally{await b.close()}})().catch(e=>{console.error(e);process.exitCode=1});
