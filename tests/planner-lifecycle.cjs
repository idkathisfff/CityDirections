// Cross-panel regression. No city, network or bundled game assets are needed in the release.
const assert=require("node:assert/strict"),path=require("node:path"),fs=require("node:fs");
const {host,model,file,installedReact}=require("./overview-smoke.cjs");
const {chromium}=require("playwright");
async function main(){
 const b=await chromium.launch({headless:true,executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
 const p=await b.newPage({viewport:{width:1280,height:720},offline:true});
 const errors=[];
 p.on("pageerror",e=>errors.push(e.message));
 p.on("console",m=>{if(["error","warning"].includes(m.type()))errors.push(m.text().slice(0,210));});
 p.setDefaultTimeout(4800);
 try{
  await p.route("**/*",r=>r.fulfill({contentType:"text/html",body:"<!doctype html><body></body>"}));
  await p.goto("http://citydirections.test/");
  const font=(w,n)=>"@font-face{font-family:Overpass;font-weight:"+w+";src:url(data:font/ttf;base64,"+
   fs.readFileSync(path.join(process.env.CITY_DIRECTIONS_GAME||path.join(__dirname,"../.."),"Cities2_Data/Content/Game/UI/Fonts/Overpass-"+n+".ttf")).toString("base64")+")}";
  await p.addStyleTag({content:font(400,"Regular")+font(600,"Bold")+"html{font-size:1px;--fontFamily:Overpass;font-family:Overpass}body{margin:0;background:#9db6ba}"+file("css")});
  const trip={...model,mapVersion:80,choice:2,limits:[-2000,-2000,2000,2000]};
  await p.addScriptTag({content:installedReact()});
  await p.evaluate(()=>{
   localStorage.setItem("CityDirections.windows.v1",JSON.stringify({panel:{x:8,y:6,w:340,h:698}}));
   CanvasRenderingContext2D.prototype.setLineDash=undefined;
  });
  await p.evaluate(host,{source:file("mjs"),initial:trip});
  const btn=n=>p.getByRole("button",{name:n,exact:true}).first();
  const act=async n=>btn(n).evaluate(node=>node.click());
  const reset=state=>p.evaluate(state=>testHost.reset({state}),state);
  const layout=async()=>{
   const problems=await p.evaluate(()=>{
    const panel=document.querySelector(".cd-panel");
    if(!panel)return ["no panel"];
    const parent=panel.getBoundingClientRect();
    return [...panel.querySelectorAll(".cd-head button,.cd-pa-toolbar button,.cd-opt-tabs button,.cd-opt-chips button,.cd-opt-footer button")].filter(el=>{
     const r=el.getBoundingClientRect();
     return r.right>parent.right+1||r.left<parent.left-1||r.width<14;
    }).map(e=>e.title);
   });
   assert.deepEqual(problems,[]);
  };
  await reset({...trip,start:"",end:"",routes:[],choice:0,picking:0});
  await act("Saved places & trips");
  await p.keyboard.press("Escape");
  await btn("Route options").waitFor();
  await reset(trip);
  await layout();
  if(process.argv.includes("--pictures"))await p.screenshot({path:path.join(__dirname,"../out/visual/planner-compact.png")});
  for(let j=0;j<4;j++){
   await act("Route options");await layout();
   await act("Transit preferences");await layout();
   await act("Back to directions");
   await act("Why this route?");
   const seq=await p.evaluate(()=>JSON.parse(testHost.calls.filter(c=>c[0]==="tripRequest").at(-1)[1]).sequence);
   await p.evaluate(sequence=>{
    const data=testHost.values.state;
    const row=i=>({seconds:data.routes[i].seconds,label:data.routes[i].via,clear:90,meters:1180,simulation:52});
    testHost.values.comparisons={sequence,why:{selected:row(2),other:row(0),original:125,same:false,mode:0,before:data.routes[2].lines,after:data.routes[0].lines}};
    testHost.render();
   },seq);
   await p.locator(".cd-walk-paint").waitFor();
   await layout();
   await p.keyboard.press("Escape");
   await btn("Route options").waitFor();
   assert.equal(await p.locator(".cd-walk-paint").count(),0);
   assert.equal(await p.evaluate(()=>testHost.values.state.choice),2);
  }
  await act("Route options");
  await reset({open:false});await btn("Open directions").waitFor();
  await reset(trip);
  await btn("Route options").waitFor();
  assert.equal(await p.locator(".cd-route-editor").count(),0);
  assert.deepEqual(errors,[]);
  console.log("Passed 340px controls, no pins, 4 panel round trips, retained route, fallback dashes, close and reopen.");
 }catch(e){console.log(errors);throw e;}
 finally{await b.close();}
}
main().catch(e=>{console.error(e);process.exitCode=1});
