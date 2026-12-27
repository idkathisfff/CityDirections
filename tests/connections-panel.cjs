// Offline replay with the game's bundled React runtime.
const assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path");
const {chromium}=require("playwright");
const fixture=require("./transit-fixture.cjs");
const {host,installedReact,file}=require("./overview-smoke.cjs");
const folder=path.join(__dirname,"../out");
function response(r) {
 const plan={start:0,finish:403,seconds:563,simulation:403,waiting:103};
 const legs=r.transit.legs.filter(l=>l.line);
 return {plan,walking:120,riding:340,mode:"now",direct:664,
   details:legs.map(({from,to,line},i)=>({
    line,step:{from,to,leg:i?3:1,service:line.name,hours:line.schedule,walk:67,meters:92,ready:i?219:38,following:252,
      ride:170,run:90,wait:i?40:63,earlier:i?160:-1,full:-1,estimated:false},
    waiting:19,board:[{leaves:111,count:76,capacity:80,gap:45},{leaves:156,count:28,capacity:80,gap:45,selected:true}],
    transfer:i?{lines:r.lines.slice(1,3),steps:[{text:"Take the eastern stairs",meters:92}]}:null,
    missed:{finish:546,changed:i?1:2}})),
   options:[{start:31,board:66,finish:403},{start:92,board:127,finish:546}]};
}
async function test(browser,width,height) {
 const page=await browser.newPage({viewport:{width,height},offline:true});
 const errors=[];page.on("pageerror",e=>errors.push(e.message));
 page.on("console",m=>{if(["error","warning"].includes(m.type()))errors.push(m.text().slice(0,260));});
 page.setDefaultTimeout(4500);
 await page.route("**/*",r=>r.fulfill({contentType:"text/html",body:"<!doctype html><body></body>"}));
 await page.goto("http://citydirections.test/");
 const font=(w,n)=>"@font-face{font-family:Overpass;font-weight:"+w+";src:url(data:font/ttf;base64,"+
  fs.readFileSync(path.join(process.env.CITY_DIRECTIONS_GAME||path.join(__dirname,"../.."),"Cities2_Data/Content/Game/UI/Fonts/Overpass-"+n+".ttf")).toString("base64")+")}";
 await page.addStyleTag({content:font(400,"Regular")+font(600,"Bold")+"html{font-size:1px;--fontFamily:Overpass;font-family:Overpass}body{margin:0;background:#9db6ba}"+file("css")});
 const d=fixture();d.state.mapVersion=83;
 if(width>1500)await page.evaluate(()=>localStorage.setItem("CityDirections.windows.v1",JSON.stringify({map:{x:505,y:68,w:1383,h:952}})));
 await page.addScriptTag({content:installedReact()});
 await page.evaluate(host,{source:file("mjs"),initial:d.state});
 await page.evaluate(o=>testHost.reset(o),d);
 const btn=n=>page.getByRole("button",{name:n,exact:true});
 const call=()=>page.evaluate(()=>JSON.parse(testHost.calls.filter(c=>c[0]==="connectionRequest").at(-1)[1]));
 const set=o=>page.evaluate(obj=>{Object.assign(testHost.values,obj);testHost.render();},o);
 const capture=async n=>{if(process.argv.includes("--pictures"))await page.screenshot({path:path.join(folder,"visual","connection-"+n+"-"+width+".png")});};
 try{
  await btn("Departures and transfers").evaluate(e=>e.click());
  await btn("Arrive by").waitFor();
  const first=await call();assert.equal(first.action,"open");
  assert.equal(first.mode,"now");assert.equal(first.choice,0);
  const sample={...response(d.state.routes[0]),sequence:first.sequence};
  await set({connectionResult:sample});
  await btn("Track this trip").waitFor();
  assert.match(await page.locator(".cd-con-delta").innerText(),/2m 23s/);
  await capture("top");
  await btn("Show transfer walk").evaluate(e=>e.click());
  await btn("Show whole journey").waitFor();
  assert.match(await page.locator(".cd-con-card").last().locator("..").innerText(),/eastern stairs/);
  await btn("Show whole journey").evaluate(e=>e.click());
  await btn("Track this trip").click();
  assert.equal((await call()).action,"track");
  await set({connectionTracking:{sequence:first.sequence,now:235,states:[
    {state:"At exit stop",open:13,leave:41,arrive:135,expected:44,alight:130},
    {state:"In service",open:179,leave:193,arrive:-1,expected:200,alight:295}]}});
  await page.getByText("Short by 9 sec",{exact:true}).waitFor();
  await btn("Stop tracking").click();assert.equal((await call()).action,"stop");
  await btn("Arrive by").click();const second=await call();
  assert.deepEqual([second.mode,second.seconds],["by",1800]);
  await page.locator(".cd-con-card").first().waitFor({state:"detached"});
  await btn("Five minutes later").click();assert.equal((await call()).seconds,2100);
  await btn("Leave later").click();const later=await call();assert.equal(later.mode,"later");
  await set({connectionResult:{sequence:later.sequence,error:"No current departure"}});
  await page.locator(".cd-con .cd-note").waitFor();
  if(process.argv.includes("--stock")){
   const captureFolder=path.join(folder,"stock-0.9.0");
   const names=fs.readdirSync(captureFolder).filter(n=>/^connections-\d+\.json$/.test(n));
   assert(names.length>0,"No captured stock departure board");
   let matched=0;
   for(const name of names){
    const item=JSON.parse(fs.readFileSync(path.join(captureFolder,name),"utf8"));
    assert.equal(item.plan.seconds,item.plan.waiting+item.walking+item.riding);
    assert.equal(item.plan.simulation,item.plan.finish-item.plan.start);
    const mapFile=path.join(captureFolder,name.replace("connections-","connections-map-"));
    const scene=fs.existsSync(mapFile)?JSON.parse(fs.readFileSync(mapFile,"utf8")):null;
    if(scene){
     const route=scene.state.routes[scene.state.choice];
     assert(route?.lines?.length>0&&scene.cartography.roads?.length>0,"Missing route or background in "+mapFile);
     const rides=route.transit.legs.filter(l=>l.kind==="ride");
     assert.deepEqual(rides.map(l=>[l.line.id,l.from,l.to]),item.details.map(l=>[l.line.id,l.step.from,l.step.to]),"Mismatched journey "+name);
     await page.evaluate(o=>testHost.reset({...o,conditions:[],departures:{},connectionTracking:{},connectionResult:{}}),scene);
     await btn("Departures and transfers").evaluate(e=>e.click());
     await btn("Arrive by").waitFor();
     await page.waitForFunction(({revision,choice})=>{
      const call=testHost.calls.filter(c=>c[0]==="connectionRequest").at(-1);
      const q=call?JSON.parse(call[1]):{};
      return q.action==="open"&&q.revision===revision&&q.choice===choice&&q.mode==="now";
     },{revision:scene.state.mapVersion,choice:scene.state.choice});
     matched++;
    }else{
     // Older captures can check the reply but cannot supply a matched image.
     await btn("Now").click();await btn("Refresh forecast").click();
    }
    const latest=await call();
    await set({connectionResult:{...item,sequence:latest.sequence}});
    await btn("Track this trip").waitFor();
    assert.equal(await page.locator(".cd-con-heading").count(),item.details.length);
    assert.doesNotMatch(await page.locator(".cd-con").innerText(),/NaN|undefined|Infinity/);
    if(scene){
     await page.locator(".cd-map-canvas").first().waitFor();
     await page.mouse.move(width-4,height-4);
     await capture(name.slice(0,-5));
     if(width>1500){
      await btn("Expand overview").click();
      await btn("Shrink overview").waitFor();
      const map=await page.locator(".cd-map-canvas").last().boundingBox();
      assert(map.width>1100&&map.height>700,"Expanded map extent");
      await page.mouse.move(width-4,height-4);
      await capture(name.slice(0,-5)+"-expanded");
      if(item.details.some(d=>d.transfer?.lines?.length)){
       await btn("Show transfer walk").first().evaluate(e=>e.click());
       await btn("Show whole journey").waitFor();
       // Let the local atlas settle at the transfer scale. This replay
       // has only the route's original cartography and no live tile replies.
       if(process.argv.includes("--pictures"))await page.waitForTimeout(450);
       await capture(name.slice(0,-5)+"-transfer");
       await btn("Show whole journey").evaluate(e=>e.click());
      }
      await btn("Shrink overview").click();
     }
    }
   }
   console.log("Stock forecasts replayed",names.length,"with",matched,"matched route maps");
  }
  await btn("Return to trip").click();
  await btn("Departures and transfers").waitFor();assert.equal((await call()).action,"close");
  await set({state:{...d.state,mode:4}});
  await btn("Track this trip").evaluate(e=>e.click());
  await btn("Follow camera").waitFor();const observing=await call();
  await set({connectionResult:{sequence:observing.sequence,observed:true,name:"Car",to:"Central",meters:1234,expected:190},
      connectionTracking:{sequence:observing.sequence,done:true,comparable:true,now:184,state:"Reached endpoint"}});
  await page.locator(".cd-con-card").waitFor();assert.match(await page.locator(".cd-con-card").innerText(),/Observed difference/);
  assert.deepEqual(errors,[]);
  console.log(width+"px connection panel passed with departures, exact walks, missed train, stale data and tracking");
 }catch(err){await capture("error");console.log(errors,await page.locator("body").innerText());throw err;}
 finally{await page.close();}
}
(async()=>{const b=await chromium.launch({headless:true,executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
try{await test(b,1280,720);await test(b,1920,1080);}finally{await b.close();}})().catch(e=>{console.error(e);process.exitCode=1;});
