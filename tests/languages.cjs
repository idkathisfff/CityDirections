const fs=require("node:fs"),path=require("node:path"),assert=require("node:assert/strict");
const {chromium}=require("playwright");
const {file,installedReact,host,model,transitFixture}=require("./overview-smoke.cjs");
const game=process.env.CITY_DIRECTIONS_GAME||path.join(__dirname,"../..");
const out=path.join(__dirname,"../out/languages");
fs.mkdirSync(out,{recursive:true});
const font=(family,weight,kind)=>{
 const bytes=fs.readFileSync(path.join(game,"Cities2_Data/Content/Game/UI/Fonts/"+family+"-"+kind+".ttf"));
 return "@font-face{font-family:"+family+";font-weight:"+weight+";src:url(data:font/ttf;base64,"+bytes.toString("base64")+")}";
};
async function run(){
 const b=await chromium.launch({executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
 try{
 const page=await b.newPage({viewport:{width:1600,height:1080},offline:true});
 const errors=[];
 page.on("pageerror",e=>errors.push(e.message));
 page.on("console",m=>{if(m.type()==="error")errors.push(m.text().slice(0,130));});
 page.setDefaultTimeout(3500);
 await page.route("**/*",r=>r.fulfill({contentType:"text/html",body:'<!doctype html><html><body></body></html>'}));
 await page.goto("http://citydirections.test");
 await page.addStyleTag({content:"html{font-size:1px;font-family:var(--fontFamily)}body{margin:0;background:#d8e8ea}"+file("css")});
 for(const family of ["Overpass","NotoSansSC","NotoSansTC","NotoSansJP"])
    await page.addStyleTag({content:font(family,400,"Regular")+font(family,600,"Bold")});
 await page.addScriptTag({content:installedReact()});
 for(const r of model.routes)r.steps.forEach((d,i)=>d.target=["Victoria Street","Birdsong Street","Victory Bridge"][i]);
 await page.evaluate(host,{source:file("mjs"),initial:model});
 const langs=["zh-CN","zh-TW","ja-JP","de-DE","en-US"],cat=file.catalog();
 let narrow=false;
 async function picture(id,view){
   await page.evaluate(async()=>{await document.fonts.ready;await new Promise(requestAnimationFrame)});
   const issues=await page.locator(".cd-panel").evaluate(p=>[...p.querySelectorAll("button,span,div")].filter(e=>e.clientWidth&&e.scrollWidth>e.clientWidth+3&&!e.matches(".cd-clip,.cd-scroller,.cd-scroll-area,.cd-chain")&&e.innerText&&e.children.length<8).slice(-7).map(e=>[e.className,e.scrollWidth-e.clientWidth,e.innerText.slice(0,36)]));
   assert.deepEqual(issues,[],id+" "+view+" overflows the panel: "+JSON.stringify(issues));
   await page.locator(".cd-panel").screenshot({path:path.join(out,(narrow?"narrow-":"")+id+"-"+view+".png")});
 }
 const change=async(id,i)=>page.evaluate(async({id,family})=>{
    document.documentElement.lang=id;
    document.documentElement.style.setProperty("--fontFamily",family+",sans-serif");
    await Promise.all([400,600].map(w=>document.fonts.load(w+" 17px "+family)));
    testHost.values.language=id;testHost.render();
 },{id,family:["NotoSansSC","NotoSansTC","NotoSansJP","Overpass","Overpass"][i]});
 for(const compact of [false,true]){
 narrow=compact;
 await page.evaluate(({state,compact})=>{
    localStorage.setItem("CityDirections.windows.v1",JSON.stringify(compact?{panel:{w:340,x:8,y:8}}:{}));
    testHost.values.state=state;testHost.reload();
 },{state:model,compact});
 for(const [i,id] of langs.entries()){
   const t=k=>cat[k]?.[i]||k;
   await change(id,i);
   const btn=k=>page.getByRole("button",{name:t(k),exact:true}).first();
   assert.equal(await page.locator(".cd-title").first().innerText(),t(compact?"Routes":"Directions"));
   assert.equal(await page.locator(".cd-field").first().innerText(),"Victoria Street");
   await picture(id,"drive");
   await btn("Show directions").click();
   assert((await page.locator(".cd-panel").innerText()).includes(t("Turn right onto {0}").replace("{0}","Birdsong Street")));
   await picture(id,"steps");
   await page.evaluate(data=>testHost.reset(data),transitFixture());
   await picture(id,"transit");
   await btn("Show journey details").click();
   await picture(id,"journey");
   await page.locator(".cd-it-ride").first().click();
   await picture(id,"ride");
   await page.evaluate(state=>testHost.reset({state}),model);
   await btn("Route options").click();
   await picture(id,"options");
   await btn("Transit preferences").click();
   await picture(id,"preferences");
   await page.evaluate(state=>testHost.reset({state}),model);
   assert.deepEqual(errors,[]);
   console.log(id+" passed");
 }
 }
 } finally{await b.close()}
}
run().catch(e=>{console.error(String(e).slice(0,450),e.stack?.split("\n").slice(-3));process.exitCode=1});
