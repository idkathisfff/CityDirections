// Offline interaction regression for Route options. The game React runtime
// and final bundle are real. Only the city and replies are deterministic.
const assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path");
const {chromium}=require("playwright");
const {host,installedReact,model,file}=require("./overview-smoke.cjs");
const out=path.join(__dirname,"../out/visual");
const defaults={allowed:[],maxTransfers:-1,maxWalk:-1,maxLegWalk:-1,excludeLine:0,preferDirect:false};
const catalog={preferences:defaults,lines:[
 {id:42,name:"North Coast",type:"Train",color:"#004fb7"},
 {id:57,name:"T3",type:"Tram",color:"#067461"},
 {id:74,name:"284",type:"Bus",color:"#fbc950"}],
 parking:[{id:219,x:500,z:300,name:"Central garage",active:true},
 {id:220,x:700,z:80,name:"Waterfront",active:false}]};
const edge=(a,b)=>[0,...a,a[0]*.6+b[0]*.4,a[1]*.6+b[1]*.4,a[0]*.4+b[0]*.6,a[1]*.4+b[1]*.6,...b];
const lines=points=>points.slice(1).map((p,i)=>edge(points[i],p));
function result(request){
 const before=[0,0],after=[1000,540],points=request.points.map(p=>[p.x,p.z]);
 const via=request.kind==="via";
 const dest=via?[after]:[...points,after];
 const legs=dest.map((p,i)=>({
   mode:request.kind==="park"&&i===1?request.onward:0,
   from:i?"Central garage":model.start,to:i===dest.length-1?model.end:"Central garage",
   lines:via?lines([before,...points,after]):lines([i?points[i-1]:before,p]),
   meters:1480,seconds:104,simulationSeconds:52,dwell:request.points[i]?.dwell||0,
   steps:[{text:"Turn left on Elm Street",meters:130}],journey:null}));
 const dwell=legs.reduce((n,l)=>n+l.dwell,0);
 return {...catalog,sequence:request.sequence,kind:request.kind,running:false,points:request.points,
     legs,seconds:104*legs.length+dwell,simulationSeconds:52*legs.length+dwell,meters:1480*legs.length};
}
async function run(browser,width,height){
 const page=await browser.newPage({viewport:{width,height},offline:true});
 page.setDefaultTimeout(4000);
 const errors=[];
 page.on("pageerror",e=>errors.push(e.message));
 page.on("console",m=>{if(["error","warning"].includes(m.type()))errors.push(m.text().slice(0,260))});
 await page.route("**/*",r=>r.fulfill({contentType:"text/html",body:"<!doctype html><body></body>"}));
 await page.goto("http://citydirections.test/");
 const face=(w,n)=>"@font-face{font-family:Overpass;font-weight:"+w+";src:url(data:font/ttf;base64,"+
  fs.readFileSync(path.join(process.env.CITY_DIRECTIONS_GAME||path.join(__dirname,"../.."),"Cities2_Data/Content/Game/UI/Fonts/Overpass-"+n+".ttf")).toString("base64")+")}";
 await page.addStyleTag({content:face(400,"Regular")+face(600,"Bold")+"html{font-size:1px;--fontFamily:Overpass;font-family:Overpass}body{margin:0;background:#9db6ba}"+file("css")});
 const roads=[];
 for(let z=-950;z<=1500;z+=100)roads.push([...edge([-1500,z],[2500,z]).slice(1),1]);
 for(let x=-1400;x<=2500;x+=130)roads.push([...edge([x,-1100],[x,1700]).slice(1),1]);
 const state={...model,roads,mapVersion:50,limits:[-1300,-800,2200,1400],choice:2,originPin:[0,0],destinationPin:[1000,540]};
 await page.addScriptTag({content:installedReact()});
 await page.evaluate(host,{source:file("mjs"),initial:state});
 await page.evaluate(o=>{
  if(innerWidth>1500){
   localStorage.setItem("CityDirections.windows.v1",JSON.stringify({map:{x:452,y:48,w:1420,h:970}}));
   testHost.reload();
  }
  testHost.reset(o);
 },{state,editor:catalog});
 const btn=n=>page.getByRole("button",{name:n,exact:true});
 const requests=()=>page.evaluate(()=>testHost.calls.filter(c=>c[0]==="editorRequest").map(c=>JSON.parse(c[1])));
 const last=async action=>{
  const req=(await requests()).at(-1);assert.equal(req?.action,action);return req;
 };
 const set=editor=>page.evaluate(e=>{testHost.values.editor=e;testHost.render()},editor);
 const snap=async label=>{
  if(!process.argv.includes("--pictures"))return;
  fs.mkdirSync(out,{recursive:true});
  await page.screenshot({path:path.join(out,"editor-"+label+"-"+width+".png")});
 };
 const rect=el=>el.boundingBox();
 // The planner uses a bounded virtual scroll area. Scroll over the panel,
 // not over the map (which independently consumes wheel events).
 async function reveal(el){
  await el.waitFor();
  if(!await el.evaluate(node=>!!node.closest(".cd-viewport")))return;
  const clip=await rect(page.locator(".cd-panel .cd-viewport"));
  for(let attempt=0;attempt<4;attempt++){
   const b=await rect(el);
   if(b.y>=clip.y-1&&b.y+b.height<=clip.y+clip.height+1)return;
   const y=clip.y+clip.height/2;
   await page.mouse.move(clip.x+2,y);
   await page.keyboard.down("Shift");
   try{await page.mouse.wheel(0,b.y+b.height/2-y)}finally{await page.keyboard.up("Shift")}
   await page.waitForTimeout(60);
  }
 }
 const click=async name=>{await reveal(btn(name));await btn(name).click()};
 const canvas=page.locator(".cd-map-canvas");
 const tip=async(x,y)=>{
   await reveal(canvas);
   const b=await rect(canvas);
   return [b.x+x*b.width,b.y+y*b.height];
 };
 const hit=async(x,y)=>page.mouse.click(...await tip(x,y));
 async function stock(label){
  const filename=path.join(out,"../stock-0.9.0","editor-"+label+".json");
  const {state:s,cartography,request:q,editor:e}=JSON.parse(fs.readFileSync(filename,"utf8").replace(/^\uFEFF/,""));
  assert.equal(q.version,s.mapVersion);
  assert.equal(q.sequence,e.sequence);
  assert(s.start&&s.end&&s.routes.length&&e.legs.length);
  assert.equal(e.seconds,e.legs.reduce((sum,l)=>sum+l.seconds+l.dwell,0));
  assert.equal(e.simulationSeconds,e.legs.reduce((sum,l)=>sum+l.simulationSeconds+l.dwell,0));
  await page.evaluate(data=>testHost.reset(data),{state:s,cartography,
   editor:{preferences:e.preferences,lines:e.lines,parking:e.parking}});
  if(width>1500)await click("Expand overview");
  await click("Route options");
  if(q.kind==="park"){
   await click("Park and ride");
   if(q.onward===2)await click("Then walk");
   await click("Find a parking facility");
   const lot=e.parking.find(l=>l.id===q.points[0].id);
   assert(lot?.active);
   // Multiple facilities share their name. The distance-sorted UI must
   // select the captured site even when catalog iteration order differs.
   const choice=page.locator('[data-facility="'+lot.id+'"]');
   for(let n=0;n<Math.ceil(e.parking.length/24)&&!await choice.count();n++)
     await click("More parking facilities");
   assert.equal(await choice.getAttribute("aria-label"),"Park at "+lot.name);
   await reveal(choice);
   await choice.click();
  }else{
   if(q.kind==="visits")await click("Ordered stops");
   // Project every captured click into the current map. Assert the emitted
   // world coordinate before supplying its corresponding native response.
   const x=[],z=[];
   for(const r of s.routes)for(const l of r.lines)for(let k=1;k<l.length;k+=2){x.push(l[k]);z.push(l[k+1]);}
   if(s.originKind&&s.originPin){x.push(s.originPin[0]);z.push(s.originPin[1]);}
   if(s.destinationKind&&s.destinationPin){x.push(s.destinationPin[0]);z.push(s.destinationPin[1]);}
   const [left,right,bottom,top]=[Math.min(...x),Math.max(...x),Math.min(...z),Math.max(...z)];
   for(const [i,p] of q.points.entries()){
    await reveal(canvas);
    const b=await rect(canvas);
    const scale=Math.min((b.width-118)/Math.max(15,right-left),
        (b.height-Math.min(90,b.height*.58))/Math.max(15,top-bottom));
    const px=b.x+b.width*.5+(p.x-(left+right)*.5)*scale;
    const py=b.y+b.height*.5-6-(p.z-(bottom+top)*.5)*scale;
    await page.mouse.click(px,py);
    const emitted=(await last("plan")).points[i];
    assert(emitted&&Math.hypot(emitted.x-p.x,emitted.z-p.z)*scale<2,"stock "+label+" point "+i);
   }
   for(const [i,p] of q.points.entries())for(let k=0;k<p.dwell;k+=30)await click("Increase stop "+(i+1)+" time");
  }
  const req=await last("plan");
  assert.equal(req.kind,q.kind);
  assert.deepEqual(req.points.map(p=>[p.id,p.dwell]),q.points.map(p=>[p.id,p.dwell]));
  if(q.kind==="park")assert.equal(req.onward,q.onward);
  await set({...e,sequence:req.sequence});
  await page.locator(".cd-opt-total").waitFor();
  const legs=page.locator(".cd-opt-leg");
  assert.equal(await legs.count(),e.legs.length);
  for(const [i,l] of e.legs.entries()){
   assert((await btn("Leg "+(i+1)+" details").textContent()).includes(l.to));
   if(l.dwell){
    const text=await legs.nth(i).innerText();
    assert(text.includes("at this stop"));
    assert(text.includes(await page.locator(".cd-opt-duration").nth(i).innerText()));
   }
  }
  for(const [i,p] of e.points.entries())assert.equal(await btn("Move stop "+(i+1)).textContent(),p.name);
  await reveal(canvas);
  const paints=await page.locator(".cd-walk-paint").evaluate(c=>{
   const ctx=c.getContext("2d"),pixels=ctx.getImageData(0,0,c.width,c.height).data;
   const counts=[0,0,0];
   for(let i=0;i<pixels.length;i+=4){
    if(pixels[i+3]<190)continue;
    const n=(pixels[i]<<16)+(pixels[i+1]<<8)+pixels[i+2];
    if(n===0x175dd3)counts[0]++;
    if(n===0x007465)counts[1]++;
    if(n===0x6952be)counts[2]++;
   }
   return counts;
  });
  for(const l of e.legs)assert(paints[l.mode]>3,"missing mode "+l.mode+" on "+label);
  await snap("stock-"+label);
  if(q.kind==="park"){
   await click("Leg 2 details");
   const leg=e.legs[1];
   const details=legs.nth(1).locator(".cd-opt-detail");
   const expected=leg.journey?.legs||leg.steps;
   assert.equal(await details.count(),expected.length);
   assert(expected.length>0);
   for(const [i,step] of expected.entries()){
    const row=await details.nth(i).textContent();
    if(step.line){
     assert(row.includes(step.from)&&row.includes(step.to));
     assert(row.includes(step.line.name));
    }else assert(row.includes(step.text||step.to));
   }
   await reveal(details.first());
   await snap("stock-"+label+"-details");
  }
  await click("Return to original trip");
  await btn("Route options").waitFor();
  assert.equal(await page.evaluate(()=>testHost.values.state.choice),s.choice);
  console.log(width+"px stock "+label+", "+e.legs.length+(e.legs.length===1?" leg":" legs")+", "+e.seconds+" seconds, "+e.meters+" m, names and painted geometry verified");
 }
 try{
  if(process.argv.includes("--stock")){
   for(const which of ["via","visits","three-visits","park-walk","park-transit"])await stock(which);
   assert.deepEqual(errors,[]);
   return;
  }
  if(width>1500)await click("Expand overview");
  await click("Route options");
  await last("catalog");
  await btn("Driving through point").waitFor();
  const viewport=await rect(page.locator(".cd-panel .cd-viewport"));
  assert(viewport.width>=315&&viewport.height>=102,"editor needs a full-width scroll area");
  if(width>1500)assert((await rect(canvas)).width>1100);
  const start=await tip(.35,.5);
  await page.mouse.click(...start);
  const one=await last("plan");
  assert.equal(one.kind,"via");assert.equal(one.points.length,1);
  const count=(await requests()).length;
  await page.mouse.move(...start);await page.mouse.down();
  await page.mouse.move(...await tip(.63,.35),{steps:8});
  assert.equal((await requests()).length,count,"no routing while dragging");
  await page.mouse.up();await page.waitForTimeout(60);
  const dragged=await last("plan");
  assert.equal((await requests()).length,count+1,"exactly one route on release");
  assert.notDeepEqual(dragged.points,one.points);
  await set(result(one));
  assert.equal(await page.locator(".cd-opt-total").count(),0,"late result ignored");
  await set(result(dragged));await btn("Leg 1 details").waitFor();
  await snap("via");
  await click("Undo last edit");
  assert.deepEqual((await last("plan")).points,one.points);
  await click("Ordered stops");
  await last("clear");
  for(const [x,y] of [[.25,.52],[.51,.35],[.72,.54]])await hit(x,y);
  const chain=await last("plan");
  assert.equal(chain.kind,"visits");assert.equal(chain.points.length,3);
  await hit(.33,.70);
  assert.deepEqual(await last("plan"),chain,"three stop bound");
  await click("Increase stop 1 time");
  await click("Move stop 1 later");
  const shuffled=await last("plan");
  assert.deepEqual(shuffled.points,[chain.points[1],{...chain.points[0],dwell:30},chain.points[2]]);
  await set(result(shuffled));
  await click("Leg 4 details");
  assert.match(await page.locator(".cd-panel").innerText(),/Turn left on Elm Street/);
  await click("Remove stop 3");
  assert.equal((await last("plan")).points.length,2);
  await click("Undo last edit");
  assert.deepEqual((await last("plan")).points,shuffled.points);
  await click("Park and ride");
  await click("Find a parking facility");
  assert(await btn("Park at Waterfront").isDisabled());
  await click("Park at Central garage");
  const park=await last("plan");
  assert.equal(park.kind,"park");assert.equal(park.onward,1);
  assert.equal(park.points[0].id,219);assert.equal(park.points[0].dwell,90);
  await click("Then walk");
  await click("Reduce stop 1 time");
  const parkWalk=await last("plan");
  assert.equal(parkWalk.onward,2);assert.equal(parkWalk.points[0].dwell,80);
  await set(result(parkWalk));await btn("Leg 2 details").waitFor();
  await snap("park");
  await click("Return to original trip");
  await last("clear");await btn("Route options").waitFor();
  await click("Route options");
  await click("Transit preferences");
  await click("Include Bus");
  await click("Maximum transfers 1");
  await click("Total walking 600 m");
  await click("Longest single walk 300 m");
  await click("Prefer a direct service");
  await click("Choose line to exclude");
  const query=page.getByRole("textbox",{name:"Find a line"});
  await reveal(query);await query.fill("north");
  await click("Exclude North Coast");
  await snap("filters");
  await click("Apply transit preferences");
  const prefs=(await last("preferences")).preferences;
  assert.deepEqual(prefs,{...defaults,allowed:["Train","Tram"],excludeLine:42,maxTransfers:1,maxWalk:600,maxLegWalk:300,preferDirect:true});
  await set({...catalog,preferences:prefs});
  await click("Route options");await click("Transit preferences");
  assert.equal(await btn("Include Bus").getAttribute("aria-pressed"),"false");
  await click("Reset transit preferences");
  await last("reset");
  await set(catalog);
  await click("Route options");await hit(.6,.5);
  const abandoned=await last("plan");
  await page.keyboard.press("Escape");
  await btn("Route options").waitFor();await last("clear");
  await set(result(abandoned));
  assert.equal(await page.locator(".cd-opt-total").count(),0);
  assert.deepEqual(await page.evaluate(()=>testHost.values.state),state);
  assert.equal(await page.evaluate(()=>testHost.calls.filter(c=>c[0]==="mapPoint"||
      c[0]==="command"&&["route","pick","mode","clear","swap"].includes(c[1])).length),0);
  const transit=require("./transit-fixture.cjs")();
  transit.state.mapVersion=54;
  transit.editor={...catalog,preferences:prefs};
  await page.evaluate(data=>testHost.reset(data),transit);
  await click("Route options");
  assert.equal(await btn("Transit preferences").getAttribute("aria-pressed"),"true");
  assert.equal(await btn("Maximum transfers 1").getAttribute("aria-pressed"),"true");
  assert.equal(await btn("Driving through point").count(),0);
  assert.equal(await btn("Park and ride").count(),0);
  await click("Ordered stops");
  await hit(.46,.48);
  const change=await last("plan");
  assert.equal(change.mode,1);
  assert.equal(change.version,54);
  await set({...result(change),running:true});
  assert.equal(await page.locator(".cd-opt-total").count(),0,"no misleading partial total");
  const warning="No matching candidate found. Check transit preferences.";
  await set({...catalog,preferences:prefs,sequence:change.sequence,running:false,legs:[],notice:warning});
  await page.getByText(warning,{exact:true}).waitFor();
  await click("Return to original trip");
  assert.deepEqual(await page.evaluate(()=>testHost.values.state),transit.state);
  assert.deepEqual(errors,[]);
  console.log(width+"px editor via release, visits, dwell, parking, preferences, stale replies and cancel passed");
 }catch(e){
  console.error(width,errors,await page.locator("body").innerText(),(await requests()).slice(-2));
  await snap("error");throw e;
 }finally{await page.close()}
}
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
 try{await run(browser,1920,1080);await run(browser,1280,720)}finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
