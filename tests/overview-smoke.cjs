// Optional offline browser check for the shipped module. Needs Playwright
// and a local Chromium. A small host implements the UI calls used by this mod.
// This checks layout, real canvas drawing and mouse coordinates, not game APIs.
const fs = require("node:fs");
const path = require("node:path");
const assert = require("node:assert/strict");
const transitFixture = require("./transit-fixture.cjs");
const { chromium } = require("playwright");
const file = require("../ui/bundle.cjs");
// Optional renderer check against the React packages shipped in 1.7.0f1.
// Only instantiate React, Scheduler and ReactDOM in an offline test page.
// Never run the game bootstrap or put runtime code in a release.
function installedReact() {
    const base=process.env.CITY_DIRECTIONS_GAME||path.join(__dirname,"../..");
    const js=fs.readFileSync(path.join(base,"Cities2_Data/Content/Game/UI/index.js"),"utf8");
    function factory(id,end,feature){
        const a=js.indexOf(","+id+":"),b=js.indexOf(","+end+":",a);
        if(a<0||b<a||!js.slice(a,b).includes(feature))throw Error("Unrecognized game UI. Use the standard test host.");
        return js.slice(a+1,b);
    }
    return "(()=>{const modules={"+[factory(5287,6540,".useLayoutEffect="),factory(7463,9982,".unstable_scheduleCallback="),
        factory(2551,5338,".createRoot=")].join(",")+"};"+
        "const react={},scheduler={},dom={};modules[5287]({},react);modules[7463]({},scheduler);"+
        "modules[2551]({},dom,id=>{if(id===6540)return react;if(id===9982)return scheduler;throw Error('Unexpected module '+id);});"+
        "window.React=react;window.testReactDOM=dom;})();";
}
const bezier = (a,b) => [0,...a,a[0]*.65+b[0]*.35,a[1]*.65+b[1]*.35,
    a[0]*.35+b[0]*.65,a[1]*.35+b[1]*.65,...b];
const lines = points => points.slice(1).map((b,i)=>bezier(points[i],b));
const routes = [
    [[0,0],[320,40],[660,450],[880,460],[1000,540]],
    [[0,0],[60,480],[460,610],[860,570],[1000,540]],
    [[0,0],[310,150],[760,145],[950,350],[1000,540]]
].map((p,i)=>({
    via:["Elm Street","Mulberry Street","Autumn Street"][i],lines:lines(p),
    start:p[0],end:p[p.length-1],meters:[2474,3182,3205][i],seconds:[94,118,125][i],
    services:[],delayed:0,labels:[],length:2474,steps:[
        {text:"Head along Victoria Street",at:0,meters:368,kind:"start"},
        {text:"Turn right onto Birdsong Street",at:368,meters:2106,kind:"right"},
        {text:"Arrive at Victory Bridge",at:2474,meters:0,kind:"arrive"}]
}));
const model={open:true,start:"Victoria Street",end:"Victory Bridge",picking:-1,
    mode:0,choice:0,routes,roads:[],water:[],estimates:[94,1470,1743,470],traffic:true};

async function host({source,initial}) {
    const calls=[], values={state:initial,motion:{},suggestions:[]};
    const hooks=new Map(),effects=[],alive=new Set(),cleanups=new Map();
    function hook() {
        const key=current+"."+slot++;
        alive.add(key);
        return key;
    }
    function forget(key) {
        cleanups.get(key)?.();
        cleanups.delete(key);
        hooks.delete(key);
    }
    let current,slot,main,scheduled=false;
    function schedule() {
        if(!scheduled){scheduled=true;queueMicrotask(render);}
    }
    if(!window.testReactDOM)window.React={
        Fragment:Symbol("fragment"),
        createElement:(type,props,...children)=>({type,props:props||{},children}),
        useMemo:fn=>fn(),
        // Rebuild layout effects with the mock's replacement DOM nodes.
        // The separate --game-react run uses the game's real hook semantics.
        useLayoutEffect(fn){window.React.useEffect(fn);},
        useEffect(fn,deps) {
            const key=hook(),last=hooks.get(key);
            // The mock replaces canvas elements on every render. Repeat drawing
            // effects, but keep subscribed events alive until dependencies change.
            if(cleanups.has(key)&&deps&&last?.every((v,i)=>Object.is(v,deps[i])))return;
            effects.push(()=>{
                forget(key);
                hooks.set(key,deps);
                const cleanup=fn();
                if(typeof cleanup==="function")cleanups.set(key,cleanup);
            });
        },
        useState(initial) {
            const key=hook();
            if(!hooks.has(key))hooks.set(key,initial);
            return [hooks.get(key),v=>{
                if(typeof v==="function")v=v(hooks.get(key));
                if(hooks.get(key)!==v){hooks.set(key,v);schedule();}
            }];
        },
        useRef(initial) {
            const key=hook();
            if(!hooks.has(key))hooks.set(key,{current:initial});
            return hooks.get(key);
        }
    };
    window["cs2/api"]={
        bindValue:(_,key)=>key,
        useValue:key=>key==="language"?values.language||"en-US":JSON.stringify(values[key]),
        trigger:(_,type,cmd,arg)=>{
            calls.push([type,cmd,arg]);
            if(type==="command"&&cmd==="route"){
                values.state.choice=arg;
                schedule();
            }
            if(type==="command"&&(cmd==="line"||cmd==="showVehicle")){
                values.state[cmd==="line"?"lineView":"shownVehicle"]=arg;
                schedule();
            }
        }
    };
    function mount(v,index) {
        if(Array.isArray(v)||v?.type===window.React.Fragment) {
            const out=document.createDocumentFragment();
            (Array.isArray(v)?v:v.children).forEach((c,i)=>out.append(mount(c,index+"/"+i)));
            return out;
        }
        if(v==null||typeof v==="boolean")return document.createDocumentFragment();
        if(typeof v!=="object")return document.createTextNode(String(v));
        if(typeof v.type==="function"){
            current=index+v.type.name+(v.props.key??"");slot=0;
            return mount(v.type(v.props),current);
        }
        const el=document.createElement(v.type);
        for(const [key,value] of Object.entries(v.props)) {
            if(key==="ref")value.current=el;
            else if(key==="style")Object.assign(el.style,value);
            else if(key==="className")el.className=value;
            else if(key.startsWith("on"))el.addEventListener(key.slice(2).toLowerCase(),value);
            else if(key==="disabled")el.disabled=!!value;
            else if(key!=="key")el.setAttribute(key,value);
        }
        v.children.forEach((c,i)=>el.append(mount(c,index+"/"+i)));
        return el;
    }
    const mod=await import(URL.createObjectURL(new Blob([source],{type:"text/javascript"})));
    mod.default({append:(_,component)=>{main=component;}});
    const dom=window.testReactDOM;
    let instance=0;
    const root=dom?.createRoot(document.body.appendChild(document.createElement("div")));
    function render() {
        scheduled=false;
        if(dom) {
            dom.flushSync(()=>root.render(window.React.createElement(window.React.Fragment,null,
                window.React.createElement("span",{"data-hud":"present",style:{position:"absolute"}}),
                window.React.createElement(main,{key:instance}))));
            return;
        }
        alive.clear();
        document.body.replaceChildren(mount(window.React.createElement(main,{key:instance}),"app"));
        for(const key of hooks.keys())if(!alive.has(key))forget(key);
        for(const f of effects.splice(0))f();
    }
    window.testHost={values,calls,render,reload:()=>{
        mod.default({append:(_,component)=>{main=component;}});
        instance++;
        render();
    },reset:data=>{
        Object.assign(values,data);
        instance++;
        for(const key of hooks.keys())forget(key);
        render();
    }};render();
}
async function longTrips(page,width,scale,btn,rect,near,slide) {
    const data=transitFixture(true);
    const names=data.state.routes.map(t=>t.services);
    await page.evaluate(d=>testHost.reset(d),data);
    const chain=page.locator(".cd-trip-option").first().locator(".cd-services");
    const resize=async(w,h)=>{
        const r=await rect(".cd-panel");
        if(h!=null)await slide(".cd-panel .cd-size-se",w-r.width/scale,h-r.height/scale);
        else await slide(".cd-panel .cd-size-e",w-r.width/scale,0);
        near((await rect(".cd-panel")).width,w*scale,"long trip width");
    };
    const snap=async name=>{
        if(width!==1920||!process.argv.includes("--sample"))return;
        await page.evaluate(()=>{document.body.style.background="transparent";});
        const dir=path.join(__dirname,"../out");
        fs.mkdirSync(dir,{recursive:true});
        const area=await rect(".cd-panel");
        await page.screenshot({path:path.join(dir,"CityDirections-"+name+".png"),omitBackground:true,
            clip:{x:area.x-18,y:area.y-18,width:area.width+36,height:area.height+36}});
    };
    const atEnd=async bottom=>{
        const area=await rect(".cd-viewport");
        await page.mouse.move(area.x+area.width*.62,area.y+area.height*.55);
        await page.mouse.wheel(0,bottom?8000:-8000);
        await page.waitForFunction(end=>{
            const node=document.querySelector(".cd-scroll-thumb");
            return node&&Number(node.getAttribute("aria-valuenow"))===(end?Number(node.getAttribute("aria-valuemax")):0);
        },bottom);
    };
    const checkBadges=async expected=>{
        const rows=await page.locator(".cd-trip-option").evaluateAll(cards=>cards.map(card=>{
            const box=el=>el.getBoundingClientRect();
            const area=box(card.querySelector(".cd-services")),eta=box(card.querySelector(".cd-time"));
            const badges=Array.from(card.querySelectorAll(".cd-change:not(.cd-offrow) .cd-service"));
            const more=card.querySelector(".cd-more");
            const right=box(more||badges.at(-1)).right;
            return {labels:badges.map(el=>el.innerText),extra:more?.innerText||"",info:more?.title,
                fits:right<=area.right+1&&right<eta.left&&eta.right<=box(card.querySelector(".cd-it-open")).left+1,
                complete:badges.every(el=>{const clip=el.querySelector(".cd-clip");return clip.scrollWidth<=clip.clientWidth+1;})};
        }));
        assert.equal(rows.length,4,"all four choices appear on the same page");
        if(expected!==undefined)assert.equal(rows[0].labels.length,expected,"badge capacity "+JSON.stringify(rows[0]));
        for(const [i,row] of rows.entries()){
            assert.ok(row.fits&&row.complete,"reserved time, no clipping "+JSON.stringify(row));
            const hidden=names[i].slice(row.labels.length);
            assert.deepEqual(row.labels,names[i].slice(0,row.labels.length));
            assert.equal(row.extra,hidden.length?"+"+hidden.length:"");
            if(hidden.length)assert.equal(row.info,hidden.join(" → "));
        }
        return rows;
    };
    await resize(905);
    const wide=await checkBadges(4);
    assert.equal(wide[1].labels.length,5,"wide window shows fifth service");
    assert.equal(await page.locator(".cd-it-pages").count(),0);
    await snap("wide-routes");
    const budget=await chain.evaluate(node=>({
        reserved:document.querySelector(".cd-panel").getBoundingClientRect().width-node.getBoundingClientRect().width,
        sizes:Array.from(node.querySelectorAll(".cd-change"),el=>el.getBoundingClientRect().width)
    }));
    const full=(budget.reserved+budget.sizes.reduce((a,b)=>a+b,0))/scale;
    await resize(Math.ceil(full)+1);
    await checkBadges(4);
    await resize(Math.floor(full)-1);
    await checkBadges(3);
    await snap("compact-routes");
    await resize(356);
    const narrow=await checkBadges();
    assert.ok(narrow[0].labels.length<3,"extra badges collapse in a narrow panel");
    const firstName=names[0][0];
    names[0][0]="West Wharf to Central Market Limited";
    await page.evaluate(value=>{
        const first=testHost.values.state.routes[0].transit.legs[1];
        first.line={...first.line,name:value};
        testHost.render();
    },names[0][0]);
    await checkBadges(1);
    const wrapped=await chain.locator(".cd-change").first().boundingBox();
    assert.ok(wrapped.height>40*scale,"very long first line wraps in the available space");
    names[0][0]=firstName;
    await page.evaluate(name=>{
        testHost.values.state.routes[0].transit.legs[1].line.name=name;
        testHost.render();
    },firstName);
    await resize(780,852);
    await checkBadges(4);
    await page.evaluate(()=>{
        testHost.values.state.routes[0].transit.legs[3].line.name="A very long replacement name ".repeat(6);
        testHost.render();
    });
    await page.waitForFunction(()=>document.querySelector(".cd-trip-option .cd-more")?.innerText==="+3");
    await page.evaluate(()=>{
        testHost.values.state.routes[0].transit.legs[3].line.name="IR70";
        testHost.render();
    });
    await checkBadges(4);
    await btn("View journey 2").click();
    assert.equal(await page.locator(".cd-journey .cd-it-ride").count(),5);
    assert.equal(await page.locator(".cd-journey .cd-it-walk").count(),6);
    assert.equal(await page.locator(".cd-it-pages").count(),0);
    assert.deepEqual(await page.locator(".cd-journey .cd-service").allTextContents(),names[1]);
    const title=await rect(".cd-head"),tools=await rect(".cd-it-tools");
    const max=async()=>Number(await page.locator(".cd-scroll-thumb").getAttribute("aria-valuemax"));
    const startMax=await max();
    assert.ok(startMax>80);
    await snap("journey");
    await atEnd(true);
    near((await rect(".cd-head")).y,title.y,"fixed heading");
    near((await rect(".cd-it-tools")).y,tools.y,"fixed footer");
    const end=await btn("Walking directions to Crescent Lane").boundingBox();
    assert.ok(end.y>title.y+title.height&&end.y+end.height<=tools.y,"last walk on screen");
    await snap("journey-end");
    await btn("Ride details for CT5").click();
    assert.equal(await page.locator(".cd-it-call").count(),24,"long sequence has no pages");
    assert.equal(await page.locator(".cd-it-pages").count(),0);
    assert.equal(await page.locator(".cd-scroll-thumb").getAttribute("aria-valuenow"),"0");
    await atEnd(true);
    await btn("Locate City Hall").click();
    assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","locateStop",1523]);
    await btn("Return to journey").click();
    near((await btn("Walking directions to Crescent Lane").boundingBox()).y,end.y,"return to same transfer");
    await btn("Walking directions to Crescent Lane").click();
    assert.equal(await page.locator(".cd-it-walk-detail .cd-step").count(),12);
    await resize(356,238);
    await atEnd(true);
    await btn("Continue to crossing 12").click();
    assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","step",data.state.routes[1].steps.length-2]);
    await btn("Return to journey").click();
    await atEnd(true);
    const last=await btn("Walking directions to Crescent Lane").boundingBox();
    assert.ok(last.y+last.height<=(await rect(".cd-it-tools")).y,"smallest panel shows last walk");
    await btn("Toggle journey map").click();
    assert.ok(await page.locator(".cd-atlas").isVisible());
    await btn("Toggle journey map").click();
    await btn("Reset directions window").click();
    await atEnd(false);
    await btn("Return to route choices").click();
    await btn("Fare").click();
    await btn("View journey 4").click();
    await btn("Return to route choices").click();
    assert.equal(await btn("Fare").getAttribute("aria-pressed"),"true");
    await page.evaluate(()=>testHost.reset({state:{open:false}}));
    console.log(width+"px continuous trips, badge fitting, live renames, fixed tools and scroll restoration passed");
}
async function windows(page,width,height,screen) {
    const scale=height/1080;
    const btn=label=>page.getByRole("button",{name:label,exact:true});
    const rect=selector=>page.locator(selector).boundingBox();
    const near=(actual,value,label)=>assert.ok(Math.abs(actual-value)<2.5,label+" got "+actual+" expected "+value);
    const slide=async(selector,dx,dy)=>{
        const r=await rect(selector);
        assert.ok(r,"No grip "+selector);
        const x=r.x+r.width/2,y=r.y+r.height/2;
        await page.mouse.move(x,y);
        await page.mouse.down();
        await page.mouse.move(x+dx*scale,y+dy*scale,{steps:4});
        await page.mouse.up();
        assert.equal(await page.locator(".cd-capture").count(),0,"window released");
    };
    const original=transitFixture();
    await page.evaluate(data=>testHost.reset(data),original);
    const name=original.state.routes[0].transit.legs[3].line.name;
    const labels=await page.locator(".cd-trip-option").first().locator(".cd-service").allTextContents();
    assert.deepEqual(labels,["Train 1",name]);
    const start=await rect(".cd-panel");
    const count=await page.evaluate(()=>testHost.calls.length);
    await slide(".cd-panel .cd-title",160,36);
    const moved=await rect(".cd-panel");
    near(moved.x,start.x+160*scale,"horizontal drag");
    near(moved.y,start.y+36*scale,"vertical drag");
    await slide(".cd-panel .cd-size-se",130,-335);
    const sized=await rect(".cd-panel");
    near(sized.width,moved.width+130*scale,"width resize");
    near(sized.height,moved.height-335*scale,"height resize");
    near((await rect(".cd-map")).width,sized.width-32*scale,"inline map adapts");
    assert.equal(await page.evaluate(()=>testHost.calls.length),count,"no game commands during drag");
    assert.ok(await page.locator(".cd-scroll-thumb").isVisible());
    await screen("Resized");
    const firstTop=(await rect(".cd-body")).y;
    const consumed=await page.locator(".cd-viewport").evaluate(node=>{
        const e=new WheelEvent("wheel",{deltaY:220,deltaMode:0,cancelable:true,bubbles:true});
        node.dispatchEvent(e);
        return e.defaultPrevented;
    });
    assert.ok(consumed,"scroll is consumed by the panel");
    await page.waitForFunction(top=>document.querySelector(".cd-body").getBoundingClientRect().top<top,firstTop-100*scale);
    assert.ok((await rect(".cd-body")).y<firstTop-100*scale,"wheel scroll");
    await slide(".cd-scroll-thumb",0,280);
    const end=await rect(".cd-inspect");
    assert.ok(end.y+end.height<sized.y+sized.height,"lower controls accessible");
    await screen("Scrolled");
    await btn("Show journey details").click();
    near((await rect(".cd-panel")).width,sized.width,"details retain width");
    near((await rect(".cd-panel")).x,sized.x,"details retain left");
    await btn("Return to route choices").click();
    near((await rect(".cd-inspect")).y,end.y,"return to scrolled choices");
    await slide(".cd-scroll-thumb",0,-450);
    await btn("Expand overview").click();
    const originalMap=await rect(".cd-atlas");
    await slide(".cd-map-head .cd-title",65,75);
    const map=await rect(".cd-atlas");
    near(map.x,originalMap.x+65*scale,"overview drag x");
    near(map.y,originalMap.y+75*scale,"overview drag y");
    await slide(".cd-atlas .cd-size-se",-84,71);
    const big=await rect(".cd-atlas");
    near(big.width,map.width-84*scale,"overview width");
    near(big.height,map.height+71*scale,"overview height");
    near((await rect(".cd-map-canvas")).height,big.height-36*scale,"canvas follows height");
    near((await rect(".cd-panel")).x,sized.x,"map movement preserves planner");
    await btn("Zoom in").click();
    await slide(".cd-map-canvas",23,18);
    near((await rect(".cd-atlas")).x,big.x,"canvas pan does not drag map window");
    await slide(".cd-map-head .cd-title",-545,0);
    await slide(".cd-panel .cd-title",0,0);
    await btn("Bring overview to front").click();
    assert.ok(await page.evaluate(()=>Number(document.querySelector(".cd-atlas").style.zIndex)>
        Number(document.querySelector(".cd-panel").style.zIndex)),"overlapping map can be recovered");
    await btn("Reset overview window").click();
    near((await rect(".cd-atlas")).width,originalMap.width,"reset map");
    await btn("Shrink overview").click();
    await btn("Collapse directions").click();
    await btn("Open directions").click();
    near((await rect(".cd-panel")).height,sized.height,"height after collapse");
    await page.evaluate(()=>{testHost.values.state.open=false;testHost.render();});
    await page.evaluate(()=>{testHost.values.state.open=true;testHost.render();});
    near((await rect(".cd-panel")).x,sized.x,"position after re-open");
    const prefs=await page.evaluate(()=>JSON.parse(localStorage.getItem("CityDirections.windows.v1")));
    assert.deepEqual(Object.keys(prefs),["panel"]);
    assert.deepEqual(Object.keys(prefs.panel).sort(),["h","w","x","y"]);
    await page.evaluate(()=>testHost.reload());
    near((await rect(".cd-panel")).x,sized.x,"restored after UI reload");
    near((await rect(".cd-panel")).width,sized.width,"width after UI reload");
    near((await rect(".cd-panel")).height,sized.height,"height after UI reload");
    await slide(".cd-panel .cd-size-e",-390,0);
    near((await rect(".cd-panel")).width,356*scale,"minimum width");
    near((await rect(".cd-panel")).height,sized.height,"right edge respects height");
    await screen("Narrow");
    await slide(".cd-panel .cd-size-s",0,-120);
    near((await rect(".cd-panel")).height,sized.height-120*scale,"bottom edge height");
    await slide(".cd-panel .cd-title",4000,4000);
    const edge=await rect(".cd-panel");
    assert.ok(edge.x+edge.width<=width && edge.y+edge.height<=height,"kept in bounds");
    await page.setViewportSize({width:Math.floor(width*.8),height:Math.floor(height*.83)});
    await page.waitForFunction(()=>document.querySelector(".cd-panel").getBoundingClientRect().right<=innerWidth);
    const adjusted=await rect(".cd-panel");
    assert.ok(adjusted.x>=0&&adjusted.y>=0&&adjusted.y+adjusted.height<=Math.floor(height*.83),
        "screen resize keeps title, controls and handles accessible");
    await page.setViewportSize({width,height});
    await page.waitForFunction(x=>Math.abs(document.querySelector(".cd-panel").getBoundingClientRect().x-x)<2,edge.x);
    await btn("Reset directions window").click();
    near((await rect(".cd-panel")).width,start.width,"reset planner");
    near((await rect(".cd-panel")).y,start.y,"reset top");
    if(await page.evaluate(()=>!!window.testReactDOM)){
        await page.evaluate(unit=>{document.documentElement.style.fontSize=unit+"px";},scale*1.19);
        await page.waitForFunction(()=>document.querySelector(".cd-panel").getBoundingClientRect().bottom<=innerHeight);
        const scaled=await rect(".cd-panel");
        near(scaled.width,start.width*1.19,"UI scale change");
        assert.ok(scaled.y>=0&&scaled.y+scaled.height<=height,"height bounded at large UI scale");
        await page.evaluate(()=>{document.documentElement.style.fontSize="";});
        await page.waitForFunction(y=>Math.abs(document.querySelector(".cd-panel").getBoundingClientRect().top-y)<2,start.y);
    }
    await page.evaluate(()=>{
        testHost.values.state.preview=true;
        testHost.values.motion={step:5,distance:2230};testHost.render();
    });
    const guide=await rect(".cd-guide");
    assert.equal(await page.locator(".cd-guide .cd-service").textContent(),name);
    assert.ok(await page.locator(".cd-guide .cd-service .cd-clip").evaluate(el=>el.scrollWidth<=el.clientWidth+1));
    await screen("GuideNamed");
    await slide(".cd-green .cd-count",184,120);
    near((await rect(".cd-guide")).x,guide.x+184*scale,"move preview");
    await slide(".cd-guide .cd-size-se",100,90);
    near((await rect(".cd-guide")).width,guide.width+100*scale,"resize preview");
    await btn("Reset preview window").click();
    near((await rect(".cd-guide")).width,guide.width,"reset preview");
    await page.evaluate(()=>{testHost.values.motion.step=3;testHost.render();});
    assert.match(await page.locator(".cd-advice").innerText(),/Central and Northern Suburbs Limited/);
    await page.evaluate(()=>{testHost.values.state.preview=false;testHost.render();});
    assert.equal(await page.locator(".cd-restore").count(),0);
    // A renamed line has the same numeric identity. Updating the state must
    // update the label without changing the selected path or window layout.
    await page.evaluate(()=>{testHost.values.state.routes[0].transit.legs[3].line.name="Marina Link";testHost.render();});
    assert.deepEqual(await page.locator(".cd-trip-option").first().locator(".cd-service").allTextContents(),["Train 1","Marina Link"]);
    await page.evaluate(()=>{testHost.values.state.transitPicker=1;testHost.render();});
    await btn("Lines (4)").click();
    await btn("Open Train 1 stops").click();
    await btn("Expand overview").click();
    await page.evaluate(()=>{testHost.values.directory.items[0].line.name="Harbour Express";testHost.render();});
    assert.equal(await page.locator(".cd-map-head .cd-title").innerText(),"Harbour Express");
    assert.equal(await page.locator(".cd-it-active-line .cd-line-name").innerText(),"Harbour Express");
    await btn("Shrink overview").click();
    await btn("Return to lines").click();
    await page.evaluate(originalName=>{testHost.values.directory.items[1].line.name=originalName;testHost.render();},name);
    const custom=page.getByRole("button",{name:"Open "+name+" stops",exact:true});
    assert.equal(await custom.locator(".cd-line-name").innerText(),name);
    await screen("LinesNamed");
    if(await page.evaluate(()=>!!window.testReactDOM)){
        const input=page.getByRole("textbox",{name:"Find stops and lines"});
        for(const q of ["NORTHERN","Bus 1"]){
            await input.fill(q);
            assert.deepEqual(await page.locator(".cd-it-line .cd-line-name").allTextContents(),[name]);
        }
    }
    await longTrips(page,width,scale,btn,rect,near,slide);
    if(width===1920 && process.argv.includes("--sample")){
        const demo=transitFixture();
        for(const item of demo.directory.items)Object.assign(item.line,[
            {name:"Harbour Express",color:"#0d7167"},{name:"Central and Northern Suburbs Limited",color:"#1559b6"},
            {name:"North Shore Line",color:"#a33550"},{name:"Garden Tram",color:"#7351b5"}][item.line.id-1]);
        await page.evaluate(d=>{testHost.reset(d);document.body.style.background="transparent";},demo);
        await slide(".cd-panel .cd-size-e",120,0);
        await btn("Expand overview").click();
        const main=await rect(".cd-panel"),atlas=await rect(".cd-atlas");
        await slide(".cd-atlas .cd-size-se",115,(main.height-atlas.height)/scale);
        const map=await rect(".cd-atlas");
        const dir=path.join(__dirname,"../out");
        fs.mkdirSync(dir,{recursive:true});
        await page.screenshot({path:path.join(dir,"CityDirections-transit.png"),omitBackground:true,
            clip:{x:main.x-22,y:main.y-22,width:map.x+map.width-main.x+44,height:Math.max(main.height,map.height)+44}});
    }
    console.log(width+"x"+height+" custom names, dragging, resizing, clamping, scroll, map and reset passed");
}
async function main() {
    const runtime=process.argv.includes("--game-react")?installedReact():null;
    const browser=await chromium.launch({headless:true,executablePath:process.env.CITY_DIRECTIONS_CHROMIUM||undefined});
    try {
        for(const [width,height] of [[1920,1080],[1280,720],[1280,960]]) {
            const page=await browser.newPage({viewport:{width,height},offline:true});
            page.setDefaultTimeout(4000);
            const errors=[];page.on("pageerror",e=>errors.push(e.message));
            page.on("console",m=>{if(m.type()==="error")errors.push(m.text().slice(0,180));});
            await page.route("**/*",r=>r.fulfill({contentType:"text/html",body:"<!doctype html><html><head></head><body></body></html>"}));
            await page.goto("http://citydirections.test/");
            await page.addStyleTag({content:"html{font-size:"+height/1080+"px;--fontFamily:Arial,sans-serif;font-family:Arial,sans-serif}body{margin:0;background:#47744d}"+file("css")});
            if(runtime){
                await page.addScriptTag({content:runtime});
                assert.ok(await page.evaluate(()=>!!window.testReactDOM?.createRoot),"game React host");
                if(width===1920)console.log("Offline game UI runtime",await page.evaluate(()=>[React.version,testReactDOM.version]));
            }
            await page.evaluate(host,{source:file("mjs"),initial:model});
            const btn=label=>page.getByRole("button",{name:label,exact:true});
            const panel=await page.locator(".cd-panel").boundingBox();
            assert.ok(panel.y+panel.height < height*.929,"panel leaves space for HUD");
            await btn("Expand overview").click();
            const map=page.locator(".cd-map-canvas");
            const box=await map.boundingBox();
            assert.ok(box.x>=panel.x+panel.width && box.x+box.width<width,"map fits alongside the planner");
            assert.equal(await page.locator(".cd-map-eta").count(),3);
            await btn("Overview route 2, 1m 58s").click();
            assert.equal(await page.evaluate(()=>testHost.values.state.choice),1);
            const paint=()=>map.evaluate(el=>el.toDataURL().slice(-8000));
            const before=await paint();
            await btn("Zoom in").click();
            assert.notEqual(await paint(),before,"zoom changes rendered canvas");
            const beforeDrag=await paint();
            await map.dispatchEvent("mousedown",{clientX:box.x+70,clientY:box.y+85,button:0});
            await map.dispatchEvent("mousemove",{clientX:box.x+118,clientY:box.y+100,buttons:1});
            await map.dispatchEvent("mouseup",{clientX:box.x+118,clientY:box.y+100});
            assert.notEqual(await paint(),beforeDrag,"drag changes rendered canvas");
            assert.equal(await page.evaluate(()=>testHost.values.state.choice),1,"drag preserves route");
            await btn("Reset map zoom").click();
            assert.equal(await paint(),before,"reset restores route bounds");
            await btn("Choose via Elm Street").click();
            await btn("Shrink overview").click();
            await page.evaluate(()=>{
                Object.assign(testHost.values.state,{preview:true,playing:true});
                testHost.values.motion={step:0,distance:142,cursor:[130,38]};testHost.render();
            });
            await btn("Show overview").click();
            assert.equal(await page.locator(".cd-progress").count(),1);
            assert.match(await page.locator(".cd-count").innerText(),/226 m/);
            await page.evaluate(()=>{
                Object.assign(testHost.values.state,{mode:4,following:true,preview:false,playing:false});
                testHost.values.motion={a:[50,50]};testHost.render();
            });
            assert.equal(await page.locator(".cd-dot").count(),0);
            assert.match(await page.locator(".cd-live-next").innerText(),/Birdsong/);
            await page.evaluate(data=>testHost.reset(data),transitFixture());
            const screen=async name=>{
                const area=page.locator(".cd-panel,.cd-guide");
                const bounds=await area.boundingBox();
                assert.ok(bounds.y+bounds.height<height*.955,name+" exceeds available height "+(bounds.y+bounds.height));
                if(process.argv.includes("--preview") && width===1920){
                    const snapshot=await area.screenshot();
                    console.log(name+" PNG:"+snapshot.toString("base64"));
                }
            };
            await screen("Transit");
            await btn("Transfers").click();
            assert.equal(await page.evaluate(()=>testHost.values.state.choice),1);
            await btn("Less walking").click();
            assert.equal(await page.evaluate(()=>testHost.values.state.choice),2);
            await btn("Fare").click();
            assert.equal(await page.evaluate(()=>testHost.values.state.choice),2);
            await btn("Fastest").click();
            assert.equal(await page.evaluate(()=>testHost.values.state.choice),0);
            await btn("Show journey details").click();
            await screen("Journey");
            await btn("Ride details for Central and Northern Suburbs Limited").click();
            await screen("Ride");
            assert.match(await page.locator(".cd-arrivals").innerText(),/Boarding/);
            assert.match(await page.locator(".cd-load").first().innerText(),/73 \/ 80/);
            await btn("Departures at Spruce Street").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","departures",200]);
            await page.evaluate(()=>{testHost.values.state.station=200;testHost.render();});
            await screen("Station");
            assert.match(await page.locator(".cd-station").innerText(),/Same stop/);
            assert.match(await page.locator(".cd-station").innerText(),/Off hours/);
            await btn("Return to ride").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","departures",0]);
            await page.evaluate(()=>{testHost.values.state.station=0;testHost.render();});
            assert.equal(await page.locator(".cd-it-call").count(),9);
            assert.equal(await page.locator(".cd-it-pages").count(),0);
            await btn("Locate Elm Street · 10").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","locateStop",208]);
            await btn("Return to journey").click();
            await btn("Walking directions to Spruce Street").click();
            await screen("Walk");
            await btn("Show walk in city").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","walkLocation",2]);
            await btn("Return to journey").click();
            await btn("Toggle journey map").click();
            assert.ok(await page.locator(".cd-big-map").isVisible());
            await btn("Return to route choices").click();
            await btn("Browse stops and lines").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","browse",1]);
            await page.evaluate(()=>{testHost.values.state.transitPicker=1;testHost.render();});
            await screen("Directory");
            await btn("Busiest").click();
            assert.match(await page.locator(".cd-it-take").first().innerText(),/13 waiting/);
            await btn("Lines (4)").click();
            await btn("Open Train 1 stops").click();
            assert.equal(await page.locator(".cd-fleet-marker").count(),2);
            await page.locator(".cd-fleet-marker.cd-full").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","showVehicle",27]);
            assert.match(await page.locator(".cd-vehicle-info").innerText(),/840 \/ 840/);
            await btn("Fit line in city").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","fitLine",0]);
            await btn("Expand overview").click();
            assert.equal(await page.locator(".cd-map-eta").count(),0);
            await btn("Shrink overview").click();
            await btn("Use Garden Street · 3 on Train 1").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","useStop",102]);
            await screen("Line");
            await btn("Return to lines").click();
            await btn("Near start").click();
            await page.locator(".cd-it-row").nth(1).getByRole("button",{name:/Departures at/}).click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","departures",200]);
            await page.evaluate(()=>{testHost.values.state.station=200;testHost.render();});
            await screen("Board");
            await btn("End here").click();
            assert.deepEqual(await page.evaluate(()=>testHost.calls.at(-1)),["command","useStop",200]);
            await page.evaluate(()=>{testHost.values.departures.live=null;testHost.render();});
            assert.match(await page.locator(".cd-arrivals").innerText(),/unavailable/);
            await page.evaluate(()=>{testHost.values.departures={id:200,removed:true};testHost.render();});
            assert.match(await page.locator(".cd-hint").innerText(),/changed/);
            await page.evaluate(data=>{
                data.state.preview=true;
                data.motion={step:1,distance:298,cursor:[200,220]};
                testHost.reset(data);
            },transitFixture());
            await btn("Show overview").click();
            await screen("Guide");
            assert.match(await page.locator(".cd-turn").innerText(),/Market Street/);
            assert.match(await page.locator(".cd-now").innerText(),/3 stops to Aspen/);
            await page.evaluate(()=>{testHost.values.motion.step=3;testHost.render();});
            assert.match(await page.locator(".cd-turn").innerText(),/Get off at Aspen/);
            await page.evaluate(data=>{
                Object.assign(data.state,{routes:[],start:null,end:null,picking:0});
                data.directory={items:[],nearOrigin:false};
                testHost.reset(data);
            },transitFixture());
            assert.match(await page.locator(".cd-near").innerText(),/no passenger lines/);
            await windows(page,width,height,screen);
            console.log(width+"x"+height+" transit choices, journey, live arrivals, steps, stop picking and directory passed");
            assert.deepEqual(errors,[]);
            console.log(width+"x"+height+" canvas, route selection, zoom, drag, guidance and Follow passed");
            await page.close();
        }
    } finally {await browser.close();}
}
module.exports={file,installedReact,host,model,lines,transitFixture};
if(require.main===module)main().catch(error=>{console.error(error);process.exitCode=1;});
