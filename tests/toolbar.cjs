// Offline slot lifecycle with the installed game's React, native theme and
// toolbar dimensions. No game files are redistributed with the mod.
const {chromium}=require("playwright");
const fs=require("node:fs"),path=require("node:path"),assert=require("node:assert/strict");
const {file,installedReact,model}=require("./overview-smoke.cjs");
const game=process.env.CITY_DIRECTIONS_GAME||path.join(__dirname,"../..");
const css=fs.readFileSync(path.join(game,"Cities2_Data/Content/Game/UI/index.css"),"utf8");
const js=fs.readFileSync(path.join(game,"Cities2_Data/Content/Game/UI/index.js"),"utf8");
const row=js.match(/infoMenuLayout:"([\w-]+)"/)[1];
const native=js.match(/button:"(button_\w+)",icon:"icon_\w+"\};\w+\.add\("game-ui\/common\/input\/button\/floating-icon-button/)[1];
const theme=css.match(/[^{}]+\{[^{}]*\}/g).filter(x=>x.startsWith("."+native)||x.startsWith("."+row+"{")||x.startsWith("."+row+">")).join("\n");
const vars=["floatingToggleSize","floatingToggleBorderRadius","accentColorNormal","accentColorLight","accentColorNormal-hover","accentColorNormal-pressed","gap2"].map(k=>css.match(new RegExp("--"+k+":[^;]+"))[0]).join(";");
async function test(b,w,h,unit){
 const p=await b.newPage({viewport:{width:w,height:h},offline:true});
 const errors=[];
 p.on("pageerror",e=>errors.push(e.message));
 p.on("console",m=>{if(["error","warning"].includes(m.type()))errors.push(m.text().slice(0,180));});
 p.setDefaultTimeout(3500);
 await p.route("**/*",r=>r.fulfill({contentType:"text/html",body:'<html><body><div id="root"></div></body></html>'}));
 await p.goto("http://citydirections.test");
 await p.addStyleTag({content:"html{"+vars+";font-size:"+unit+"px;--fontFamily:Segoe UI}body{margin:0;background:#596e63;font-family:Segoe UI}button{border:0;box-sizing:border-box}."+row+"{flex-direction:row}.tip{position:absolute;white-space:nowrap;top:49rem;left:90rem;background:#152533;color:white;padding:7rem 12rem;border-radius:6rem;font-size:16rem}"+theme+file("css")});
 await p.addScriptTag({content:installedReact()});
 await p.evaluate(async({source,model,row,native})=>{
  const R=window.React,h=R.createElement,D=window.testReactDOM;
  const calls=[],target={};
  const state={open:false};
  window["cs2/api"]={bindValue:(_,key)=>key,useValue:key=>JSON.stringify(key==="state"?state:{}),
    trigger:(_,kind,cmd,n)=>{
      if(kind!=="command")return;
      calls.push(cmd);
      if(cmd==="open")Object.assign(state,model);
      if(cmd==="close")state.open=false;
      if(cmd==="exit")state.preview=false;
      queueMicrotask(render);
    }};
  window["cs2/ui"]={
    FOCUS_DISABLED:Symbol("disabled"),
    Button:({variant,onSelect,selected,children,debugName,focusKey,className,...props})=>{
       if(variant!=="floating"||debugName!=="City Directions")throw Error("Unexpected button");
       return h("button",{...props,className:native+" "+className+(selected?" selected":""),onClick:onSelect},children);
    },
    Tooltip:({tooltip,children})=>{const [hover,show]=R.useState(false);return h(R.Fragment,null,
      R.cloneElement(children,{onMouseEnter:()=>show(true),onMouseLeave:()=>show(false)}),hover?h("div",{className:"tip"},tooltip):null);}
  };
  const mod=await import(URL.createObjectURL(new Blob([source],{type:"text/javascript"})));
  mod.default({append:(slot,component)=>{if(target[slot])throw Error("Duplicate slot");target[slot]=component;}});
  if(!target.GameTopLeft||!target.Game)throw Error("Missing toolbar or planner");
  let slot=true;
  const root=D.createRoot(document.getElementById("root"));
  function render(){
    D.flushSync(()=>root.render(h(R.Fragment,null,h("div",{className:row},
      h("button",{className:native,id:"info",style:{color:"white",fontSize:"23rem",fontWeight:700}},"i"),
      h("button",{className:native,id:"before",style:{color:"white",fontSize:"25rem"}},"≡"),
      slot?h(target.GameTopLeft):null,h("button",{className:native,id:"after",style:{color:"white",fontSize:"22rem"}},"+")),
      h(target.Game))));
  }
  window.probe={calls,state,render,slot(v){slot=v;render();}};render();
 },{source:file("mjs"),model,row,native});
 const icon=p.locator(".cd-directions-toggle");
 await icon.waitFor();
 assert.equal(await p.locator(".cd-launch,.cd-fallback-slot").count(),0);
 const rect=await icon.boundingBox(),prev=await p.locator("#before").boundingBox(),next=await p.locator("#after").boundingBox();
 assert.equal(await icon.textContent(),"");
 assert(Math.abs(rect.width-40*unit)<1&&rect.width===prev.width&&rect.height===prev.height&&rect.y===prev.y);
 assert(prev.x+prev.width<rect.x&&rect.x+rect.width<next.x);
 assert(await icon.evaluate(el=>el.querySelector("canvas").getContext("2d").getImageData(0,0,64,64).data.filter((x,i)=>i%4===3&&x>100).length>350));
 await icon.hover();
 assert.equal(await p.locator(".tip").innerText(),"City Directions");
 if(process.argv.includes("--pictures")){
  const folder=path.join(__dirname,"../out/check-091");fs.mkdirSync(folder,{recursive:true});
  await p.screenshot({path:path.join(folder,"toolbar-"+w+".png"),clip:{x:0,y:0,width:Math.round(560*unit),height:Math.round(115*unit)}});
 }
 await icon.click();
 await p.locator(".cd-panel").waitFor();
 assert.equal(await icon.getAttribute("aria-pressed"),"true");
 await icon.click();await p.locator(".cd-trip-dot").waitFor();
 assert.equal(await p.locator(".cd-panel").count(),0);
 assert.match(await p.locator(".tip").innerText(),/City Directions.*km/);
 await p.evaluate(()=>probe.slot(false));await p.locator(".cd-fallback-slot").waitFor();
 await p.evaluate(()=>probe.slot(true));await p.locator(".cd-fallback-slot").waitFor({state:"detached"});
 assert.equal(await icon.count(),1);
 await icon.click();await p.locator(".cd-panel").waitFor();
 await p.getByRole("button",{name:"Collapse directions",exact:true}).click();
 await p.locator(".cd-trip-dot").waitFor();
 await icon.click();
 await p.getByRole("button",{name:"Close directions",exact:true}).click();
 await p.locator(".cd-panel").waitFor({state:"detached"});
 assert.equal(await icon.count(),1);
 assert.equal(await icon.getAttribute("aria-pressed"),"false");
 assert.equal(await p.locator(".cd-trip-dot").count(),0);
 assert.deepEqual(await p.evaluate(()=>probe.calls.filter(c=>["open","close"].includes(c))),["open","close"]);
 assert.deepEqual(errors,[]);
 console.log(w+"x"+h+" at "+unit+"px/rem: native style, row spacing, icon, tooltip, toggle, trip, remount and close passed");
 await p.close();
}
(async()=>{const b=await chromium.launch({headless:true,executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
 try{for(const [w,h,unit] of [[1280,720,1],[1920,1080,1],[2560,1600,1.5]])await test(b,w,h,unit);}
 finally{await b.close();}})().catch(e=>{console.error(e);process.exitCode=1;});
