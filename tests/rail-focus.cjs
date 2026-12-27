// Run with Node. Add --browser to replay the mod offline using the existing
// Playwright test host, local Chromium and the installed game's React bundle.
const assert=require("node:assert/strict");
const fs=require("node:fs");
const path=require("node:path");
const source=require("../ui/bundle.cjs")("mjs");
const curve=[100,310,390,310,660,310,900,310];
const lines=["Train","Subway","Tram"].map((type,i)=>{
    const name=["Riverside","West Loop","T8"][i],color=["#087d84","#a22d7c","#e57c16"][i],id=i+1;
    return {type,id,name,color,number:id,curves:[i===1?[900,310,660,310,390,310,100,310]:curve],
        stops:[100,900].map((x,j)=>({x,z:310,kind:"stop",id:id*100+j,line:id,name:j?"Eastbank":"Central",
            station:10+j,type,color,service:name}))};
});

async function geometry(){
    const api=await import("data:text/javascript;base64,"+Buffer.from(source+
        "\nexport {railIndex,railView,railAt,stationGroups,paintRails};").toString("base64"));
    const tx={x:x=>x,y:y=>y,scale:1,w:1000,h:620};
    const index=api.railIndex(lines);
    const rail=api.railView(index,tx);
    const ids=(rail,x,y)=>api.railAt(rail,x,y).map(l=>l.id);
    assert.deepEqual(ids(rail,550,312),[1,2,3]);
    assert.deepEqual(ids(rail,550,325),[]);
    assert.deepEqual(ids(api.railView(index,tx,5),550,310),[1,3]);
    const bend=[50,0,50,400,950,400,950,0];
    const bent=api.railView(api.railIndex([{...lines[0],curves:[bend]},{...lines[1],name:lines[0].name,
        color:lines[0].color,curves:[bend]}]),tx);
    assert.deepEqual(ids(bent,500,300),[1,2],"Pick identical names and colours independently");
    assert.deepEqual(ids(bent,500,0),[],"Avoid hitting a chord across a bend");
    const marker={...index.stops[0],kind:"station",id:10,service:null,color:null};
    const groups=layers=>api.stationGroups([marker],index.stops,index.stops,{railways:true,...layers},tx,true);
    const group=groups({})[0];
    assert.deepEqual(group.tokens,[-100,-200,-300,10]);
    assert.deepEqual(group.members.map(p=>p.id),[100,200,300,10]);
    assert.deepEqual(groups({railMask:4})[0].tokens,[-300]);
    assert.deepEqual(groups({railMask:4,stops:true})[0].tokens,group.tokens,"Transit stops stays independent");
    const opacity={};
    const pen=new Proxy({stroke(){opacity[this.strokeStyle]=this.globalAlpha;}},{get:(t,k)=>t[k]??(()=>{})});
    api.paintRails(pen,{...rail,focus:[lines[0],lines[2]]},true);
    assert.equal(opacity[lines[0].color],1);
    assert.equal(opacity[lines[2].color],1);
    assert.ok(opacity[lines[1].color]<.5);
    console.log("Rail grouping, shared tracks, curves, masks and focus passed");
}

async function browserCheck(){
    const {chromium}=require("playwright");
    const {host,installedReact,model,file}=require("./overview-smoke.cjs");
    const browser=await chromium.launch({headless:true,executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
    try{
        const page=await browser.newPage({viewport:{width:1280,height:720},offline:true});
        page.setDefaultTimeout(3500);
        const errors=[];
        page.on("pageerror",e=>errors.push(e.message));
        page.on("console",m=>{if(m.type()==="error"||m.type()==="warning")errors.push(m.text().slice(0,550));});
        await page.route("**/*",r=>r.fulfill({contentType:"text/html",body:"<!doctype html><body></body>"}));
        await page.goto("http://citydirections.test/");
        await page.addStyleTag({content:"html{font-size:1px;--fontFamily:Arial;font-family:Arial}body{margin:0}"+file("css")});
        await page.addScriptTag({content:installedReact()});
        const state={...model,mapVersion:40,limits:[0,0,1000,620],routes:[],start:"",end:"",picking:0};
        const railMap={mapVersion:40,lines};
        await page.evaluate(host,{source,initial:state});
        await page.evaluate(o=>testHost.reset(o),{state,railMap,mapDetail:{
            id:2,mapVersion:40,roads:[],lots:[],whole:true,reusable:true}});
        const button=name=>page.getByRole("button",{name,exact:true});
        const badge=name=>page.locator(".cd-place-rail").filter({hasText:name});
        const focus=()=>page.locator(".cd-rail-focus .cd-rail-name").allTextContents();
        const snap=async name=>{
            if(process.argv.includes("--pictures"))await page.locator(".cd-map").screenshot({
                path:path.join(__dirname,"../out/visual/rail-focus-"+name+".png")});
        };
        assert.deepEqual(errors,[]);
        assert.equal(await button("Map layers").count(),1,await page.locator("body").innerText());
        await button("Map layers").click();
        await button("Railways").click();
        await button("Map layers").click();
        await button("Expand overview").click();
        const canvas=page.locator(".cd-map-canvas");
        const box=await canvas.boundingBox();
        const scale=Math.min((box.width-24)/1000,(box.height-26)/620);
        const x=box.x+box.width/2+160*scale,y=box.y+box.height/2+8;
        await snap("start");
        await page.mouse.move(x,y);
        await page.mouse.down();await page.mouse.move(x+12,y);await page.mouse.up();
        assert.equal(await page.locator(".cd-rail-picker").count(),0,"drag is never a pick");
        await button("Reset map zoom").click();
        await page.mouse.click(x,y);
        await page.locator(".cd-rail-picker").waitFor();
        assert.equal(await page.locator(".cd-rail-picker .cd-rail-name").count(),3);
        await snap("shared");
        await page.locator(".cd-rail-picker .cd-rail-name").first().click();
        assert.deepEqual(await focus(),["Riverside"]);
        await badge("T8").click();
        await page.keyboard.press("Escape");
        assert.deepEqual(await focus(),["Riverside"]);
        await badge("T8").click();
        await button("Compare T8 with Riverside").click();
        assert.deepEqual(await focus(),["Riverside","T8"]);
        await button("Zoom in").click();
        await button("Shrink overview").click();
        assert.deepEqual(await focus(),["Riverside","T8"]);
        await snap("compare");
        await button("Map layers").click();
        await button("Train lines").click();
        await button("Map layers").click();
        assert.deepEqual(await focus(),["T8"]);
        assert.equal(await badge("Riverside").count(),0);
        await button("Clear railway focus").click();
        assert.deepEqual(await focus(),[]);
        await button("Expand overview").click();
        await page.evaluate(obj=>{testHost.values.state=obj;testHost.render();},{...model,mapVersion:40});
        await badge("West Loop").click();
        assert.deepEqual(await focus(),["West Loop"]);
        await snap("trip");
        const actions=await page.evaluate(()=>testHost.calls.filter(c=>c[0]==="mapPoint"||
            c[0]==="command"&&["route","line"].includes(c[1])));
        assert.deepEqual(actions,[],"Inspection preserves the trip, pins and map mode");
        await page.evaluate(()=>{testHost.values.state.mapVersion++;testHost.render();});
        assert.deepEqual(await focus(),[]);
        assert.deepEqual(errors,[]);
        console.log("Offline rail gestures, chooser, compare, zoom, filters, trip and revision checks passed");
    }finally{await browser.close();}
}

geometry().then(()=>process.argv.includes("--browser")&&browserCheck())
    .catch(error=>{console.error(error);process.exitCode=1;});
