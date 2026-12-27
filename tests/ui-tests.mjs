import { readFile } from "node:fs/promises";
import assert from "node:assert/strict";
import { inflateSync } from "node:zlib";
import transitFixture from "./transit-fixture.cjs";
import bundle from "../ui/bundle.cjs";
const source=bundle("mjs");
const api=await import("data:text/javascript;base64,"+Buffer.from(source+
    ";export {cityTime,timeText,driveEstimate,distanceText,layout,chooseAt,drawMap,trafficGeometry,glyph,read,mapLabels,mapScale,modeEstimate,sceneBounds,mapView,zoomAt,viewRequest,waterOutline,"+
    "reliefPng,indexGeometry,visibleGeometry,lotAt,mapEnds,selectRegion,selectTerrain,withContours,terrainRequest,makeRelief,groundHeight,reliefColor,paintRelief,traceContours,contourLabels,nearMapRuns,"+
    "railIndex,railView,stationGroups,stationAt,paintRails,paintStations,"+
    "savedWindows,windowBox,windowChange,sideMap,serviceText,matchesLine,lineColor,contrast,stopAt,orderedTrips,fittingServices,spanTime,transferText,fareText,serviceIssue,transitGuide};").toString("base64"));
let count=0;
function check(actual,expected) {assert.deepEqual(actual,expected);count++;}
check(api.hasCSS,true);
check(api.driveEstimate({seconds:1605,clearSeconds:1471}),"25 min clear · +2m 14s in traffic · excludes parking");
check(api.driveEstimate({seconds:1447,clearSeconds:1447}),"24 min clear · no traffic delay · excludes parking");
check(api.driveEstimate({seconds:1447}),"Estimated road time · excludes parking");
check(api.driveEstimate({seconds:1400,clearSeconds:1500}),"Estimated road time · excludes parking");
check(api.cityTime(60),"≈ 20 min on the city clock");
check([0,36,60,121,3600,3730].map(api.timeText),["Live","36 sec","1 min","2m 1s","1 hr","1 hr 2 min"]);
check([94,118,125].map(api.timeText),["1m 34s","1m 58s","2m 5s"]);
check([0,40,1000,2474].map(api.distanceText),["0 m","40 m","1.0 km","2.47 km"]);
check(api.read("malformed"),{});
check(api.layout([],360,160),null);
{
    const corner=[383,-12,12,12,-17,17,1,108];
    const tower=[1,1,6,0,0,4,2,109];
    const old=[100,70,9,0,0,10,2];
    const lots=[corner,tower,old];
    const state={lots,layers:{buildings:true},places:[{id:31,kind:"station",name:"Airport",lot:[84,0,0,35],x:-260,z:22}]};
    check(api.lotAt(state,391,-4).id,108);
    check(api.lotAt(state,408,13),null);
    check(api.lotAt(state,1,1).id,109);
    check(api.lotAt(state,-190,44).kind,"station");
    check(api.lotAt(state,100,70),null);
    check(api.lotAt({...state,layers:{buildings:false}},1,1),null);
    const geometry={lots,roads:[],reusable:true};
    api.indexGeometry(geometry,[],lots);
    check(api.lotAt({geometry},391,-4).id,108);
    check(api.lotAt({geometry},408,13),null);
    const big=[800,90,480,0,0,100,0,203];
    api.indexGeometry(geometry,[],[big]);
    check(api.lotAt({geometry},1150,8).id,203);
    const path={start:[10,10],end:[80,10],lines:[[1,10,10,20,10,68,10,80,10]]};
    const endpoints={routes:[path],originPin:[0,0],destinationPin:[120,88],originKind:"building",destinationKind:"station"};
    check(api.sceneBounds(endpoints),{l:0,r:120,b:0,t:88});
    check(api.mapEnds(endpoints,path),[[0,0],[120,88]]);
    check(api.mapEnds({originPin:[0,0],destinationPin:[85,9]},path),[[10,10],[80,10]]);
}
const screen={w:1440,h:1080},normal={x:32,y:68,w:448,h:914,minW:356,minH:238};
const base=api.windowBox(null,screen,normal);
check(base,{x:32,y:68,w:448,h:914});
check(api.windowBox({x:800,y:890,w:290,h:120},screen,normal),{x:800,y:834,w:356,h:238});
check(api.windowBox({x:-20,y:-20,w:2000,h:2000},screen,normal),{x:8,y:8,w:1424,h:1064});
check(api.windowBox({x:1000,y:990,w:600,h:600},{w:320,h:200},normal),{x:8,y:8,w:304,h:184});
check(api.windowChange("move",{},base,screen,normal,6000,-199),{x:984,y:8});
check(api.windowChange("e",{},base,screen,normal,30,-300),{x:32,y:68,w:478});
check(api.windowChange("s",{},base,screen,normal,-300,-30),{x:32,y:68,h:884});
check(api.windowChange("se",{},base,screen,normal,-300,-900),{x:32,y:68,w:356,h:238});
check(api.windowChange("se",{},base,screen,normal,5000,5000),{x:32,y:68,w:1400,h:1004});
check(api.sideMap(screen,base).x,494);
check(api.sideMap(screen,{...base,x:900}).x,334);
check(api.savedWindows(),{});
globalThis.window={localStorage:{getItem:()=>'{"panel":{"x":-10,"w":"corrupt","h":330},"guide":{},"other":{"x":42}}'}};
check(api.savedWindows(),{panel:{x:-10,h:330}});
delete globalThis.window;
const straight=(x,y,x2,y2)=>[0,x,y,x+(x2-x)/3,y+(y2-y)/3,x2-(x2-x)/3,y2-(y2-y)/3,x2,y2];
const route={start:[0,0],end:[100,0],lines:[straight(0,0,100,0)],via:"High St",meters:100,seconds:31,
    services:[],delayed:0,length:100,steps:[{at:0,meters:100,text:"Head along High St",kind:"start"},
        {at:100,meters:0,text:"Arrive at Park",kind:"arrive"}]};
const alternate={...route,via:"Dock Rd",lines:[straight(0,0,45,48),straight(45,48,100,0)]};
const s={open:true,start:"Station",end:"Park",mode:0,choice:0,routes:[route,alternate],roads:[],picking:-1,traffic:true};
const comparison={...s,estimates:[62,-1,1743,470]};
check([0,1,2,3].map(i=>api.modeEstimate(comparison,i)),["31 sec","—","29m","7m 50s"]);
check(api.modeEstimate({...s,comparing:true},1),"…");
check(api.modeEstimate({...s,mode:4},1),"");
check(api.modeEstimate({...s,end:null},0),"");
for(const [w,h] of [[362,164],[552,385]]) {
    const t=api.layout(s.routes,w,h);
    check(api.chooseAt(s.routes,t,t.x(50),t.y(0)),0);
    check(api.chooseAt(s.routes,t,t.x(45),t.y(48)),1);
    check(api.chooseAt(s.routes,t,1,1),-1);
    check(t.y(48)<t.y(0),true);
    check(t.x(100)<w && t.x(0)>0,true);
    const labels=api.mapLabels({...s,routes:[{...route,labels:[{name:"High St",x:50,z:0}]},alternate]},t,w,h);
    check(labels.every(l=>l.left>=0&&l.left+l.width<=w&&l.top>=0&&l.top+20<=h),true);
    check(labels.length>0,true);
    check(api.mapScale(t.scale).width<=96.001,true);
    if(w>400) {
        check(labels.filter(l=>l.style==="time").map(l=>l.index),[0,1]);
        for(const [mx,my,factor] of [[144,98,2.7],[403,169,.43],[299,313,1.2]]){
            const coords=t.world(mx,my),v=api.zoomAt(t,factor,mx,my);
            const tx=api.layout(s.routes,w,h,v);
            check(Math.abs(tx.x(coords[0])-mx)<.0001&&Math.abs(tx.y(coords[1])-my)<.0001,true);
            const resized=api.layout(s.routes,w+100,h-52,v);
            check([resized.cx,resized.cz,resized.scale],[tx.cx,tx.cz,tx.scale]);
        }
        const source=api.viewRequest(t,w,h,null,false);
        check(source.length,6);
        const layer={area:[-1000,-1000,1000,1000],scale:t.scale,withStops:false};
        check(api.viewRequest(t,w,h,layer,false),null);
        check(api.viewRequest(t,w,h,layer,true).at(-1),1);
        check(api.viewRequest(t,w,h,{...layer,scale:t.scale*.3},false),source);
        check(api.viewRequest(t,w,h,{...layer,area:[0,0,1,1]},false),source);
        const view=api.mapView(t,t.scale*2,t.cx,t.cz);
        const zoomed=api.layout(s.routes,w,h,view);
        check(zoomed.scale,t.scale*2);
        check(api.chooseAt(s.routes,zoomed,zoomed.x(50),zoomed.y(0)),0);
        check(api.mapView(t,0,352,41).scale<t.scale,true);
        check(api.mapView(t,2,1e4,-1e4,[-200,-100,500,100]),{scale:2,cx:500,cz:-100});
    }
}
for(const scale of [.003,.036,.14,1.25,3.8,11,54]) {
    const w=api.mapScale(scale).width;
    check(w>=47.999&&w<=96.001,true);
}
const draws=[];
const pen=new Proxy({},{get:(t,p)=>typeof t[p]==="undefined"?(...args)=>{draws.push([p,...args]);}:t[p]});
api.drawMap(pen,s,362,164,[50,0]);
check(draws.filter(x=>x[0]==="bezierCurveTo").length,4);
api.drawMap(pen,{...s,water:[2,3,4,10,5,6,9]},362,164,null);
// The background requires one fill per map. A shoreline has its own
// closed curve, including opposite-winding islands and diagonal channels.
check(draws.filter(x=>x[0]==="fillRect").length,2);
check(draws.filter(x=>x[0]==="quadraticCurveTo").length>4,true);
check(api.waterOutline([]),[]);
function paintedTraffic(layer,scale=1,transit=null,nearby=true){
    let curves=0;
    const ink=[];
    const painter=new Proxy({
        beginPath(){curves=0;},bezierCurveTo(){curves++;},
        stroke(){if(curves)ink.push([this.strokeStyle,curves,this.lineWidth]);}
    },{get:(t,p)=>t[p]??(()=>{})});
    const segment={...route,trafficParts:[0,3],transit};
    const roads=[0,1,2,4,3,5].map(weight=>[...route.lines[0].slice(1),weight]);
    const parts=[0,1,1,2,2,0,3,layer===3?15:3,4,2,5,2];
    const tx={...api.layout([segment],362,164),scale};
    api.drawMap(painter,{...s,mode:transit?1:0,routes:[segment],traffic:!!layer,trafficLayer:layer,
        layers:{nearby},trafficParts:parts,roads},362,164,null,null,tx);
    return color=>ink.find(x=>x[0]===color)?.slice(1)||[];
}
const busTrip={legs:[{kind:"ride",line:{type:"Bus",color:"#124555"},first:0,last:0}]};
for(const trip of [null,busTrip]){
    check(paintedTraffic(1,1,trip)("#d74431")[0],1);
    check(paintedTraffic(0,1,trip)("#d74431"),[]);
    check(paintedTraffic(1,1,trip,false)("#d74431")[0],1);
    check(paintedTraffic(2,1,trip)("#d74431"),[]);
}
check(paintedTraffic(0)("#df4938"),[]);
check(paintedTraffic(1,1,null,false)("#df4938"),[]);
check(paintedTraffic(1,.025)("#df4938")[0],1);
check(paintedTraffic(1,.025)("#32b77b")[0],1);
check(paintedTraffic(1,.025)("#f99a30"),[]);
check(paintedTraffic(1,.09)("#f99a30")[0],1);
check(paintedTraffic(1,.09)("#dbbd38"),[]);
check(paintedTraffic(1,.28)("#dbbd38")[0],1);
check(paintedTraffic(1,.28)("#f99a30")[0],1);
check(paintedTraffic(3)("#df4938")[1]>paintedTraffic(1)("#df4938")[1],true);
check(paintedTraffic(2)("#df4938"),[]);
check(paintedTraffic(2)("#91cfe7")[0],1);
{
    const parts=[0,0|(51<<12),0,3|(204<<4),4200,2];
    const roads=[[0,0,0,100,100,100,100,0,4]];
    const before=api.trafficGeometry(parts,roads);
    check(before[32][0][6],before[35][0][0]);
    check(before[32][0][7],before[35][0][1]);
    check(before[34],undefined);
    roads[4200]=roads[0];
    check(api.trafficGeometry(parts,roads)[34].length,1);
}
check(api.waterOutline([1,0,0,0]),[]);
check(api.waterOutline([1,0,0,1,1,1,1]).length,2);
check(api.waterOutline([1,0,1,1,1,0,1]).length,2);
check(api.waterOutline([1,0,0,1,0,1,1]).length,1);
const island=api.waterOutline([1,0,0,3,0,1,1,2,1,1,0,2,3]);
check(island.length,2);
function signedArea(p){
    let area=0;
    for(let i=0;i<p.length;i+=2)area+=p[i]*p[(i+3)%p.length]-p[i+1]*p[(i+2)%p.length];
    return area/2;
}
check(signedArea(island[0])*signedArea(island[1])<0,true);
check(api.waterOutline([1,0,0,1,1e9,1,10]),[]);
// North-up square grid. The original decimetre values, not the shading
// kernel, drive the height badge for a clicked map point.
const grid={cols:3,rows:3,west:-5,north:5,step:5,scale:1,
    heights:[-100,0,100, 0,100,200, 100,200,300]};
check(api.groundHeight(grid,-5,5),-10);
check(api.groundHeight(grid,5,-5),30);
check(api.groundHeight(grid,2.5,2.5),10);
check(api.groundHeight(grid,2.5,-2.5),20);
check(api.groundHeight(grid,-6,0),null);
check(api.groundHeight(grid,0,-5.01),null);
check(api.groundHeight(null,0,0),null);
for(const bad of [null,{}, {...grid,heights:[]},{...grid,cols:9000},{...grid,step:NaN},
    {...grid,west:Infinity},{...grid,heights:Array(9).fill(null)},{...grid,heights:Array(9).fill(-Infinity)}]){
    check(api.makeRelief(bad),null);
}
const relief=api.makeRelief(grid);
check(relief.interval,2);
check(relief.major.length>0&&relief.minor.length>0,true);
check([...relief.major,...relief.minor].every(n=>n>=-5.0001&&n<=5.0001),true);
const level=api.makeRelief({...grid,heights:Array(9).fill(510)});
check(level.major.length+level.minor.length,0);
check(new Set(level.colors).size,1);
check(api.reliefColor(100,.5,.5)>api.reliefColor(100,-.5,-.5),true);
const saddle=api.traceContours({cols:2,rows:2,step:10,west:0,north:10,scale:.1},[2,18,18,2],10);
check(saddle.minor.length,8);
check(saddle.minor.every(v=>[0,5,10].includes(v)),true);
const obstructed=[2,-100,-12,3,-10,0,20,34,60,6];
check(api.nearMapRuns(obstructed,0,0,0),true);
check(api.nearMapRuns(obstructed,-100,-14,1),false);
check(api.nearMapRuns(obstructed,40,59,1),true);
check(api.nearMapRuns(obstructed,40,70,1),false);
check(api.contourLabels({grid,labels:[{x:32,z:1},{x:400,z:400}]},obstructed,[]),[{x:400,z:400}]);
const gt=api.layout([],400,300,{cx:0,cz:8,scale:1},{l:-80,r:80,b:-80,t:80});
const coverage={cols:110,rows:90,step:5,west:-275,north:225,scale:1};
check(api.terrainRequest(gt,400,300,coverage),null);
check(api.terrainRequest(gt,400,300,null),[0,16,200,150,1]);
check(api.terrainRequest(gt,400,300,{...coverage,scale:.5}).length,5);
check(api.terrainRequest(gt,400,300,{...coverage,west:-140}).length,5);
// Retained vector windows are scale independent. Local names, traffic and
// terrain can change independently while a large city is still arriving.
{
    const root={reusable:true,id:3,area:[-8000,-8000,8000,8000],scale:.1,regions:[],
        roads:[],lots:[],withLots:true,withStops:false};
    for(let i=0;i<10000;i++){
        const x=150*(i%100-50),z=150*(Math.floor(i/100)-50);
        root.roads.push([x,z,x+50,z+70,x+100,z-45,x+150,z,2]);
        root.lots.push([x,z,24,3,-3,24,0]);
    }
    const freeway=[-5100,100,-2100,-30,2100,210,6400,40,4];
    const runway=[2000,20,3500,0,0,12,1];
    root.roads.push(freeway);
    root.lots.push(runway);
    api.indexGeometry(root,root.roads.slice(0,4200),root.lots.slice(0,640));
    api.indexGeometry(root,root.roads.slice(4200),root.lots.slice(640));
    const center=api.visibleGeometry(root,gt);
    check(center.roads.length<180&&center.lots.length<180,true);
    check(center.roads.includes(freeway)&&center.lots.includes(runway),true);
    check(center.roads.includes(root.roads[5050]),true);
    check(new Set(center.roads).size,center.roads.length);
    check(root.roads[5050][0],0);
    const city=api.layout([],1540,790,{cx:0,cz:0,scale:.038},{l:-8000,r:8000,b:-8000,t:8000});
    check(api.visibleGeometry(root,city)===root,true);
    check(api.viewRequest(gt,400,300,root,true,true,true),null);
    check(api.viewRequest(gt,400,300,{...root,withLots:false},false,true).length,6);
    check(api.viewRequest(city,1540,790,root,false).length,6);
    check(api.viewRequest(city,1540,790,{...root,whole:true},false),null);
    const metro={id:4,area:[-800,-800,800,800],scale:.98,withStops:false};
    const stopArea={...metro,id:5,scale:1.08,withStops:true};
    root.regions=[metro,stopArea];
    check(api.selectRegion(root,gt,400,300,true).item.id,5);
    check(api.selectRegion(root,gt,400,300,false).item.id,4);
    check(api.selectRegion(root,gt,400,300,false).ready,true);
    root.regions=[];
    check(api.selectRegion(root,gt,400,300,false).ready,false);
    // Compare the index against all control point and parcel bounds.
    for(let n=0;n<24;n++){
        const m=api.layout([],564,380,{cx:Math.cos(n)*7200,cz:Math.sin(n)*6800,scale:.25+n*.04},
            {l:-8000,r:8000,b:-8000,t:8000});
        const local=api.visibleGeometry(root,m);
        const [left,top]=m.world(-20,-20),[right,bottom]=m.world(m.w+20,m.h+20);
        const selected=new Set(local.roads);
        check(root.roads.every(p=>p===freeway||p[0]>right||p[0]+150<left||p[1]-45>top||
            p[1]+70<bottom||selected.has(p)),true);
        const plots=new Set(local.lots);
        check(root.lots.every(p=>p===runway||p[0]-27>right||p[0]+27<left||
            p[1]-27>top||p[1]+27<bottom||plots.has(p)),true);
    }
    const wide={grid:coverage},near={grid:{...coverage,scale:2,step:2.5,west:-137,north:112}};
    check(api.selectTerrain([near,wide],gt,400,300)===wide,true);
    const zoom=api.layout([],400,300,{cx:0,cz:8,scale:2},{l:-80,r:80,b:-80,t:80});
    check(api.selectTerrain([wide,near],zoom,400,300)===near,true);
    check(api.terrainRequest(zoom,400,300,{...coverage,scale:2/1.65}),null);
    const pending=api.makeRelief(grid,false);
    check(pending.major,undefined);
    check(api.withContours(pending).major,relief.major);
    check(api.withContours(pending)===pending,true);
}
// Cohtml may lack raw ImageData. Check PNG byte order, all three base64
// padding cases, and stored blocks that cross the 64 KiB boundary.
for(const [cols,rows] of [[3,3],[5,4],[6,5],[241,159],[278,206]]){
    const colors=Uint32Array.from({length:cols*rows},(_,i)=>(82539*i+345)&0xffffff);
    const tile={grid:{cols,rows},colors};
    const url=api.reliefPng(tile);
    check(url.startsWith("data:image/png;base64,"),true);
    check(api.reliefPng(tile)===url,true);
    const bytes=Buffer.from(url.split(",")[1],"base64");
    check(bytes.toString("base64"),url.split(",")[1]);
    check(bytes.readUInt32BE(16),cols);
    check(bytes.readUInt32BE(20),rows);
    check(bytes.toString("ascii",37,41),"IDAT");
    const data=inflateSync(bytes.subarray(41,41+bytes.readUInt32BE(33)));
    check(data.length,(cols*3+1)*rows);
    let valid=true;
    for(let y=0,p=0,i=0;y<rows;y++){
        if(data[p++]!==0)valid=false;
        for(let x=0;x<cols;x++,p+=3)if(data.readUIntBE(p,3)!==colors[i++])valid=false;
    }
    check(valid,true);
}
let pixels;
api.paintRelief({createImageData:(w,h)=>({data:new Uint8ClampedArray(w*h*4)}),
    putImageData:p=>{pixels=p.data;}},relief);
const pixelFallback=new Array(9);
api.paintRelief({createImageData(){throw Error("unsupported");},putImageData(){},
    fillRect(x,z,w,h){for(let i=x;i<x+w;i++)pixelFallback[z*3+i]=parseInt(this.fillStyle.slice(1),16);}},relief);
check(pixelFallback,[...relief.colors]);
check(pixelFallback.map((_,i)=>(pixels[i*4]<<16)|(pixels[i*4+1]<<8)|pixels[i*4+2]),pixelFallback);
check(pixels.every((v,i)=>i%4!==3||v===255),true);
api.drawMap(pen,{...s,relief},552,385,null);
check(draws.flat().some(x=>typeof x==="number"&&!Number.isFinite(x)),false);
const features=[{name:"Park",kind:"park",x:20,z:0,lot:[2,1,-1,2]},
    {name:"Clinic",kind:"hospital",x:25,z:10},{name:"North",kind:"district",x:50,z:5}];
api.drawMap(pen,{...s,places:features,roads:[[5,4,6,6,8,7,8,9,3]]},552,385,null);
check(draws.some(x=>x[0]==="lineTo"&&x.length===3),true);
for(const glyph of ["Drive","Transit","Walk","Cycle","uturn","pin","roundabout","compass","steps","locate","play","range",
    "layers","railways","terrain","contour","park","school","hospital","police","fire","check","shop","post","parking","landmark"])
    api.glyph(pen,glyph,"#334455");
check(draws.flat().some(x=>typeof x==="number"&&!Number.isFinite(x)),false);
{
    const camera=scale=>api.layout([],1000,660,{scale,cx:0,cz:0},{l:-500,b:-330,r:500,t:330,city:true});
    const layers={places:true,railways:true,stops:true};
    const stop={id:100,station:15,kind:"stop",name:"Central",x:0,z:0,type:"Train",color:"#112abb",service:"North"};
    const adjacent={...stop,id:101,x:18,station:17,name:"Central East",type:"Subway",color:"#229944",service:"Green"};
    const same={...stop,id:102,x:-90};
    const building={...stop,id:15,kind:"station",x:50,color:null,service:null};
    const bus={...stop,id:3,station:0,name:"Bus stop",x:-250,type:"Bus",service:"B2"};
    const terminal={...building,id:4,x:325,type:"Bus",name:"Bus interchange"};
    const group=(scale,pref=layers)=>api.stationGroups([building,terminal],[bus,stop],[stop,adjacent,same],pref,camera(scale),true);
    check(group(.1).length,1);
    check(group(.1)[0].services,["North","Green"]);
    check(group(.1)[0].building.id,15);
    check(group(.1)[0].colors,["#112abb","#229944"]);
    check(group(.1)[0].size>=6.5,true);
    const platforms=scale=>api.mapLabels({layers,routes:[],stations:group(scale)},camera(scale),1000,660,true)
        .filter(l=>l.style==="platform").map(l=>l.text);
    check(platforms(.19),[]);
    check(platforms(.2),["Central"]);
    check(group(.64).length,1);
    check(group(.65).length,3);
    check(group(1.35).length,4);
    check(group(.1,{places:false,railways:true,stops:false}).length,1);
    check(group(.6,{places:true,railways:false,stops:false}).map(g=>g.site.id),[15]);
    check(group(.6,{places:false,railways:false,stops:false}),[]);
    check(api.stationGroups([{...terminal,type:"Cargo"},{...terminal,type:null}],[],null,layers,camera(.3),true),[]);
    check(api.stationAt(group(.1),500,338).site.id,100);
    check(api.stationAt(group(.1),475,338),null);
    check(api.stationAt(group(.65),500-250*.65,338).site.id,3);
    const spaced=Array.from({length:605},(_,i)=>({...stop,id:200+i,station:0,x:(i%31-15)*160,z:(Math.floor(i/31)-10)*160}));
    check(api.stationGroups([],spaced,null,layers,camera(.16),true).length,605);
    check(api.stationGroups([],spaced,null,layers,camera(.023),true).length,605);
    const path=[-380,0,-235,70,265,-70,380,0],back=[380,0,265,-70,-235,70,-380,0];
    const blue={id:1,type:"Train",color:"#0033cc",name:"Coastal Express",curves:[path,back],stops:[stop]};
    const jade={id:2,type:"Tram",color:"#36bc74",name:"T-8",curves:[back],stops:[adjacent]};
    const index=api.railIndex([blue,jade,{...blue,type:"Bus",id:3}]);
    check(index.stops.length,2);
    check(index.bundles.length,1);
    check(index.bundles[0].curves.length,1);
    check(index.bundles[0].lines.length,2);
    const rail=api.railView(index,camera(.85));
    const marks=api.mapLabels({layers,routes:[],rail,stations:group(.85)},camera(.85),1000,660,true);
    check(marks.filter(l=>l.style==="rail").map(l=>l.text).sort(),["Coastal Express","T-8"]);
    check(marks.filter(l=>l.text==="Central").length,1);
    check(api.railView(index,{...camera(.85),x:v=>v+3000}).bundles.length,0);
    const parallel=api.railIndex([{...blue,curves:[[-200,0,-100,0,100,0,200,0]]},
        {...jade,curves:[[200,4,100,4,-100,4,-200,4]]}]);
    const gap=scale=>{
        const tracks=api.railView(parallel,camera(scale)).bundles;
        return tracks[0].curves[0][1]-tracks[1].curves[0][1];
    };
    check(gap(.1)>2.5,true);
    check(gap(1.4).toFixed(1),"5.6");
    check(gap(.1)>2.5,true);
    const strokes=[];
    const brush=new Proxy({stroke(){strokes.push(this.strokeStyle);}},{get:(t,k)=>t[k]??(()=>{})});
    api.paintRails(brush,rail,false);
    check(strokes,["#ffffff",blue.color,jade.color]);
    api.paintStations(pen,group(.65));
    const glyph=name=>{const n=draws.length;api.glyph(pen,name,"#173657");return JSON.stringify(draws.slice(n));};
    check(glyph("Tram")!==glyph("Bus"),true);
    check(glyph("Tram")!==glyph("Train"),true);
}
const data=transitFixture(),trips=data.state.routes,first=trips[0],legs=first.transit.legs;
check(api.serviceText(legs[3].line),"Central and Northern Suburbs Limited");
check(api.serviceText({type:"Tram",number:32,name:" Airport Express "}),"Airport Express");
check(api.serviceText({type:"Bus",number:3,name:"18"}),"18");
check(api.serviceText({type:"Ship",number:4,name:""}),"Ship 4");
check(api.serviceText({type:"Tram",number:3,name:"  "}),"Tram 3");
check(api.serviceText({type:"Bus",number:7}),"Bus 7");
check(api.serviceText({type:"Train",name:"市中心環線"}),"市中心環線");
check(api.matchesLine(legs[3].line,"northern"),true);
check(api.matchesLine(legs[3].line,"bus 1"),true);
check(api.matchesLine(legs[3].line,"train 1"),false);
check(api.lineColor(legs[3].line),"#8cff20");
check(api.lineColor({color:"red"}),"#6550c8");
check(api.contrast("#8cff20"),"#112333");
check(api.contrast("#161E89"),"#ffffff");
check(api.serviceIssue({active:false,offHours:true}),"Off hours");
check(api.serviceIssue({active:false}),"Inactive");
check(api.serviceIssue({active:true,vehicles:0}),"No vehicles");
check(api.serviceIssue({active:true,vehicles:7,shortage:true}),"Vehicle shortage");
check(api.spanTime(0),"0 min");
check([0,1,3].map(api.transferText),["Direct","1 transfer","3 transfers"]);
check([null,-1,0,8].map(api.fareText),["Fare unavailable","Fare unavailable","Free","₡8"]);
check(api.orderedTrips(trips,0),[0,1,2]);
check(api.orderedTrips(trips,1),[2,0,1]);
check(api.orderedTrips(trips,2),[1,2,0]);
check(api.orderedTrips(trips,3),[2,1,0]);
check(api.orderedTrips([...trips,{transit:{fare:-1},seconds:1}],3),[2,1,0,3]);
check(api.fittingServices([],0),0);
check(api.fittingServices([720],50),1);
check(api.fittingServices([290,180],90),1);
check(api.fittingServices([70,75,84,95],324),4);
check(api.fittingServices([70,75,84,95],323.99),3);
check(api.fittingServices([70,75,84,95],261),3);
check(api.fittingServices([70,75,84,95],260.99),2);
check(api.fittingServices([70,75,84,95],176.99),1);
check(api.fittingServices([70,240,56,55],305),1);
check(api.fittingServices(Array(12).fill(60),160),1);
check(api.fittingServices(Array(12).fill(60),161),2);
check(api.fittingServices(Array(12).fill(60),212),3);
check(api.fittingServices(Array(12).fill(60),720),12);
const contrast=[{seconds:610,transit:{total:610,waitSeconds:70,moving:540}},
    {seconds:1455,transit:{total:1455,waitSeconds:1035,moving:420}}];
check(api.orderedTrips(contrast,0),[0,1]);
check(api.orderedTrips(contrast,4),[1,0]);
const tx=api.layout(trips,552,385);
const st=legs[3].stops[3];
check(api.stopAt(first,tx,tx.x(st.x),tx.y(st.z)).id,st.id);
check(api.stopAt(first,tx,-50,9),null);
check(api.stopAt(route,tx,5,5),null);
check(api.transitGuide(first,first.steps[0],first.steps[1],30).title,"Board at Bedford Street · 6");
check(api.transitGuide(first,first.steps[1],first.steps[2],298).summary,"3 stops to Aspen Street");
check(api.transitGuide(first,first.steps[3],first.steps[4],1699).title,"Get off at Aspen Street");
check(api.transitGuide(first,first.steps[3],first.steps[4],1699).distance,348);
check(api.transitGuide(first,first.steps[4],first.steps[5],2047).line.type,"Bus");
check(api.transitGuide(first,first.steps.at(-1),first.steps.at(-1),first.length),null);
check(api.transitGuide(route,route.steps[0],route.steps[1],1),null);
api.drawMap(pen,data.state,552,385,null);
for(const glyph of ["Bus","Tram","Ship","Subway","Airplane","Train","Ferry","clock"])
    api.glyph(pen,glyph,"#334455");
check(draws.flat().some(x=>typeof x==="number"&&!Number.isFinite(x)),false);

// Mount the production component against small test doubles for the game host.
let component,model={},progress={},lastCommand,places=[];
const value=n=>JSON.stringify(n==="state"?model:n==="motion"?progress:places);
globalThis.window={React:{createElement:(type,props,...children)=>({type,props:props||{},children}),
    useMemo:f=>f(),useState:i=>[i,()=>{}],useRef:i=>({current:i}),useEffect:()=>{},Fragment:"fragment"},
    "cs2/api":{bindValue:(g,n)=>n,useValue:value,trigger:(...args)=>{lastCommand=args;}}};
api.default({append:(hook,f)=>{check(hook,"Game");component=f;}});
let host = "Directions";
function flatten(tree) {
    if(!tree)return [];
    if(Array.isArray(tree))return tree.flatMap(flatten);
    if(typeof tree.type==="function"){
        const parent=host;
        host=tree.type.name;
        const subtree=flatten(tree.type(tree.props));
        host=parent;
        return subtree;
    }
    return [tree,...(tree.children||[]).flatMap(flatten)];
}
function press(label,...expected) {
    const target=flatten(component()).find(n=>n.props?.["aria-label"]===label);
    assert.ok(target,"Missing button "+label);
    target.props.onClick();check(lastCommand,["CityDirections","command",...expected]);
}
press("Open directions","open",0);
model=s;
press("Reverse trip","swap",0);
model={...s,canExpand:true};
press("More routes","more",1);
model={...model,expanded:true,searchedMore:true,extraCount:2};
press("Fewer routes","more",0);
model={...model,extraCount:0};
check(flatten(component()).find(n=>n.props?.["aria-label"]==="No other routes").props.disabled,true);
model=s;
press("Hide traffic","traffic",0);
press("Show traffic flow","traffic",1);
press("Show traffic volume","traffic",2);
press("Flow colours and volume by line width","traffic",3);
press("Walk","mode",2);
press("Pick destination on the city","pick",1);
model={...s,picking:1};
press("Pick buildings & stations","pickMode",1);
press("Pick roads","pickMode",2);
press("Pick all","pickMode",0);
model=s;
press("Use selected object as starting point","selected",0);
press("Choose via Dock Rd","route",1);
progress={tags:[[50,46],[32,50]]};
press("Choose 31 sec route","route",1);
check(flatten(component()).filter(n=>n.props?.className?.includes("cd-tag")).length,2);
progress={tags:[[54,41],null]};
check(flatten(component()).filter(n=>n.props?.className?.includes("cd-tag")).length,1);
progress={};
press("Fit trip in the city","fit",0);
press("Preview trip","play",0);
press("Inspect selection","inspect",0);
press("Close directions","close",0);
model={...s,preview:true,playing:true}; progress={step:0,distance:34};
press("Next step","step",1);press("Pause preview","play",0);press("Exit preview","exit",0);
model={...s,mode:4,routes:[route]};press("Follow traveller","follow",0);
model={...s,routes:[],notice:"No route",busy:false};
check(flatten(component()).includes("No route"),true);
const unpinned={...s,start:null,end:null,picking:0,routes:[],limits:[-5600,-2200,3800,6900],mapVersion:11,mapViewId:11};
const world=api.sceneBounds(unpinned),wideView=api.layout([],800,560,null,world);
check(world,{l:-5600,r:3800,b:-2200,t:6900,city:true});
check(wideView.cx,-900);check(wideView.cz,2350);
check(wideView.x(world.r)<=800&&wideView.y(world.t)>=0,true);
check(api.chooseAt([],wideView,150,150),-1);
const empty=api.mapLabels(unpinned,wideView,800,560,true);
check(empty,[]);
const onePin={...unpinned,start:"Quay Street",originPin:[0,0]};
check(api.mapLabels(onePin,wideView,800,560,true).some(n=>n.text==="Quay Street"),true);
const otherPin={...unpinned,end:"East End",destinationPin:[-140,10]};
for(const sample of [unpinned,onePin,otherPin,{...onePin,end:"Stop",destinationPin:[66,58]}]){
    model=sample;
    check(flatten(component()).some(n=>n.props?.["aria-label"]==="Expand overview"),true);
    api.drawMap(pen,sample,800,560,null);
    check(draws.flat().some(x=>typeof x==="number"&&!Number.isFinite(x)),false);
}
check(api.viewRequest(wideView,800,560,null,false,false,true).at(-1),6);
check(api.viewRequest(wideView,800,560,null,true,true,true).at(-1),5);
model={...s,canCompare:true};press("Theoretical best route","theory",1);
model={...s,loadingTheory:true};press("Cancel theoretical search","theory",0);
model={...s,theoretical:true,routes:[{...route,normalSeconds:50}]};press("Show normal routes","theory",0);
check(flatten(component()).some(n=>n.props?.["aria-label"]==="Show traffic flow"),false);
check(flatten(component()).includes("Usual estimate 50 sec"),true);
// Exercise the page controls with a trip longer than the visible panel.
const many={...route,steps:Array.from({length:29},(_,i)=>({kind:"right",text:"Turn "+(i+1),meters:30,at:i*30}))};
model={...s,routes:[many]};
let hookId=0;
const hookState=[];
window.React.useState=initial=>{
    const id=hookId++;
    if(hookState[id]?.host!==host)hookState[id]={host,value:initial};
    return [hookState[id].value,v=>{hookState[id].value=v;}];
};
api.default({append:(hook,f)=>{component=f;}});
const page=()=>{hookId=0;return flatten(component());};
const click=label=>page().find(n=>n.props?.["aria-label"]===label).props.onClick();
click("Show directions");
check(page().includes("Steps 1–3 of 29"),true);
for(let i=0;i<9;i++)click("More directions");
check(page().includes("Steps 28–29 of 29"),true);
check(page().find(n=>n.props?.["aria-label"]==="More directions").props.disabled,true);
click("Turn 29");
check(lastCommand,["CityDirections","command","step",28]);
click("Previous directions");
check(page().includes("Steps 25–27 of 29"),true);
hookState.length=0;
model={...s,preview:true,playing:true};
progress={step:0,distance:37,cursor:[37,0]};
click("Show overview");
check(page().some(n=>n.props?.className==="cd-progress"),true);
click("Close overview");
check(page().some(n=>n.props?.className==="cd-progress"),false);
hookState.length=0;
model=s;
click("Expand overview");
click("Overview route 2, 31 sec");
check(lastCommand,["CityDirections","command","route",1]);
click("Zoom in");
check(page().find(n=>n.props?.["aria-label"]==="Zoom out").props.disabled,false);
click("Reset map zoom");
check(page().find(n=>n.props?.["aria-label"]==="Reset map zoom").props.disabled,true);
check(page().find(n=>n.props?.["aria-label"]==="Zoom out").props.disabled,false);
hookState.length=0;
model={...s,mode:4,following:true,routes:[route]};
progress={a:[32,31]};
check(page().some(n=>n.props?.className==="cd-live-next"),true);
check(page().some(n=>n.props?.className==="cd-dot"),false);
model={...model,routes:[{...route,gap:true}]};
check(page().some(n=>n.props?.className==="cd-live-next"),false);
check(page().includes("Partial path"),true);
hookState.length=0;
model=s;
click("Look up destination");
const address=()=>page().find(n=>n.props?.["aria-label"]==="Street, address or place");
address().props.onChange({target:{value:"12 Elm"}});
check(page().includes("Looking up places…"),true);
places={term:"12 Elm",complete:true,items:[{id:40,name:"12 Elm Street",detail:"Street address"}]};
check(page().includes("12 Elm Street"),true);
address().props.onKeyDown({key:"Enter",stopPropagation(){}});
check(lastCommand,["CityDirections","command","street",81]);
click("Look up starting point");
address().props.onChange({target:{value:"12 Elm"}});
click("Choose 12 Elm Street");
check(lastCommand,["CityDirections","command","street",80]);
console.log(count+" UI checks passed");
