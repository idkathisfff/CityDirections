/*!
 * Cities: Skylines II UI Module
 * Id: CityDirections
 * Author: City Directions
 * Version: 0.9.2
 * Dependencies:
 */
// Uses the React and binding instances supplied by the Cities II UI host.
// The module has no npm dependencies and no network calls.
export const hasCSS = true;
// @localization
const group = "CityDirections";
const modes = ["Drive", "Transit", "Walk", "Cycle"];
const ink = "#263740", blue = "#0b57d0", light = "#ffffff";
const selection = ["#3077f1","#fca52c","#d74431","#3077f1","#6550c8"];
const flowInk=["#32b77b","#dbbd38","#f99a30","#df4938"];
const volumeInk=["#91cfe7","#479dd5","#5768db","#4227a3"];
const trafficCache=new WeakMap();

// Split only at a colour change. Reuse both the source cubics and the
// clipped pieces across pans, zooms and live ETA updates.
function trafficGeometry(parts,roads,route=false){
    const cached=trafficCache.get(parts);
    if(cached?.roads===roads && cached.size===roads.length)return cached.groups;
    const groups=[];
    for(let i=0;i+1<parts.length;i+=2){
        const r=roads[parts[i]],ink=parts[i+1];
        if(!r)continue; // geometry page still in flight
        const weight=route?0:r[8];
        if(weight===3||weight===5)continue;
        const level=route?0:weight===0?0:weight===1?1:2;
        const key=level*16+(ink&15);
        const group=groups[key]||(groups[key]=[]);
        if(!route && ink<16){group.push(r);continue;}
        const start=((ink>>4)&255)/255,end=1-(ink>>12)/255,span=end-start;
        const piece=[];
        for(let j=0;j<2;j++){
            const k=route?j+1:j;
            const a=r[k],b=r[k+2],c=r[k+4],d=r[k+6];
            const p=3*(b-a),q=3*(c-2*b+a),u=d-3*c+3*b-a;
            const at=t=>a+t*(p+t*(q+t*u));
            const tangent=t=>span*(p+t*(2*q+3*t*u))/3;
            piece[j]=at(start);piece[j+2]=piece[j]+tangent(start);
            piece[j+6]=at(end);piece[j+4]=piece[j+6]-tangent(end);
        }
        group.push(piece);
    }
    trafficCache.set(parts,{roads,size:roads.length,groups});
    return groups;
}
function trafficKey(s,w,big){
    return big && w>=440 && s.traffic && s.layers?.nearby!==false && !!s.trafficParts?.length;
}
const timeText = s => {
    if (s <= 0) return L("Live");
    s = Math.max(1,Math.round(s));
    if(column>=0){
        if(s<600)return duration(0,Math.floor(s/60),s%60);
        const minutes=Math.round(s/60);
        return duration(Math.floor(minutes/60),minutes%60,0);
    }
    if (s < 60) return Math.max(1,Math.round(s)) + " sec";
    if (s < 600 && s%60) return Math.floor(s/60)+"m "+s%60+"s";
    let m = Math.round(s / 60);
    return m < 60 ? m + " min" : Math.floor(m / 60) + " hr" + (m % 60 ? " " + m % 60 + " min" : "");
};
// The stock city clock advances a day per 262144 ticks, with 60 ticks
// per second of vehicle motion. Keep the same primary units as walking.
const cityTime = seconds => L("≈ {0} on the city clock",timeText(Math.round(seconds*60*1440/262144)*60 || 60));
const elapsedText = (seconds,normal) => normal>0 ? L(" · usual ")+timeText(normal) : " · "+cityTime(seconds);
function driveEstimate(r) {
    if(!(r.clearSeconds>0 && r.seconds>=r.clearSeconds))return L("Estimated road time · excludes parking");
    const delay=r.seconds-r.clearSeconds;
    return L("{0} clear · {1} · excludes parking",timeText(r.clearSeconds),delay?L("+{0} in traffic",timeText(delay)):L("no traffic delay"));
}
const distanceText = n => {
    const v=n<1000?String(Math.round(Math.max(0,n))):(n/1000).toFixed(n<10000?2:1).replace(/(\.\d)0$/,"$1");
    const unit=locale==="zh-CN"?(n<1000?"米":"公里"):locale==="zh-TW"?(n<1000?" 公尺":" 公里"):(n<1000?" m":" km");
    return (locale==="de"?v.replace(".",","):v)+unit;
};
function modeEstimate(s,index) {
    if (!s.start || !s.end || s.mode===4) return "";
    const route=s.mode===index && s.routes[s.choice];
    const seconds=route?route.seconds:s.estimates&&s.estimates[index];
    if (!seconds) return s.comparing?"…":"";
    if (seconds<0) return "—";
    return compactTime(timeText(seconds));
}
function read(raw) {
    try { return JSON.parse(raw || "{}") || {}; } catch (_) { return {}; }
}

// Store window positions in game UI units. The renderer can change the size
// of a rem independently of the desktop resolution or aspect ratio.
const windowKey="CityDirections.windows.v1";
const rangeKey="CityDirections.cameraRange";
const limit=(v,lo,hi)=>Math.max(lo,Math.min(v,Math.max(lo,hi)));
const rem=v=>v+"rem";
const inset=8;
function savedWindows() {
    const result={};
    try {
        const data=read(window.localStorage.getItem(windowKey));
        for(const key of ["panel","guide","map"]) {
            const item={};
            for(const field of ["x","y","w","h"]) {
                const n=data[key]?.[field];
                if(Number.isFinite(n))item[field]=n;
            }
            if(Object.keys(item).length)result[key]=item;
        }
    }catch(_){/* Some game hosts do not expose local storage. */}
    return result;
}
function windowBox(prefs,screen,defaults) {
    const box=prefs||{};
    const w=limit(box.w??defaults.w,Math.min(defaults.minW,screen.w-2*inset),screen.w-2*inset);
    const h=limit(box.h??defaults.h,Math.min(box.h==null?1:defaults.minH,screen.h-2*inset),screen.h-2*inset);
    return {x:limit(box.x??defaults.x,inset,screen.w-w-inset),
        y:limit(box.y??defaults.y,inset,screen.h-h-inset),w,h};
}
function sideMap(screen,panel) {
    const space=screen.w-2*inset-panel.w-14;
    const w=space>=330?Math.min(552,space):Math.min(552,screen.w-2*inset);
    const right=panel.x+panel.w+14;
    const left=panel.x-14-w;
    const x=right+w<=screen.w-inset?right:left>=inset?left:
        panel.x+panel.w/2<screen.w/2?screen.w-w-inset:inset;
    return {x,y:panel.y,w,h:421,minW:324,minH:242};
}
function windowChange(kind,start,box,screen,defaults,dx,dy) {
    const next={...start};
    if(kind==="move") {
        next.x=limit(Math.round(box.x+dx),inset,screen.w-box.w-inset);
        next.y=limit(Math.round(box.y+dy),inset,screen.h-box.h-inset);
    }else{
        // Preserve auto height when resizing only the right edge.
        next.x=box.x;next.y=box.y;
        if(kind!=="s")next.w=limit(Math.round(box.w+dx),defaults.minW,screen.w-box.x-inset);
        if(kind!=="e")next.h=limit(Math.round(box.h+dy),defaults.minH,screen.h-box.y-inset);
    }
    return next;
}

// Transit times are elapsed estimates in the game's movement units.
const spanTime=s=>s>0?timeText(s):L("0 min");
const fareText=n=>n==null||n<0?L("Fare unavailable"):n===0?L("Free"):"₡"+n;
const transferText=n=>n===0?L("Direct"):n===1?L("1 transfer"):L("{0} transfers",n);
const serviceNumber=line=>L(line.type||"Line")+(line.number>0?" "+line.number:"");
const serviceText=line=>typeof line.name==="string"&&line.name.trim()?line.name.trim():serviceNumber(line);
function matchesLine(line,query) {
    return [serviceText(line),serviceNumber(line)].some(label=>label.toLowerCase().includes(query));
}
const serviceIssue=(line,vehicles=line.vehicles)=>line.offHours?L("Off hours"):!line.active?L("Inactive"):
    vehicles===0?L("No vehicles"):line.shortage?L("Vehicle shortage"):"";
const serviceHours=line=>L(line.schedule)||L("Hours unavailable");
const lineColor=line=>/^#[\da-f]{6}$/i.test(line?.color||"")?line.color:"#6550c8";
function contrast(hex){
    const c=[1,3,5].map(i=>parseInt(hex.slice(i,i+2),16)/255).map(v=>v<=.04045?v/12.92:((v+.055)/1.055)**2.4);
    return c[0]*.2126+c[1]*.7152+c[2]*.0722>.205?"#112333":light;
}
function orderedTrips(routes,sort) {
    const field=["total","walkMeters","transfers","fare","moving"][sort]||"total";
    const value=r=>{
        const t=r.transit;
        if(field==="moving"&&t)return t.moving??t.walkSeconds+t.rideSeconds;
        const n=t?.[field];return n>=0?n:Infinity;
    };
    return routes.map((_,i)=>i).sort((a,b)=>value(routes[a])-value(routes[b])||routes[a].seconds-routes[b].seconds||a-b);
}
function stopAt(route,tx,mx,my){
    if(!tx||!route?.transit)return null;
    let best=null,limit=10*10;
    for(const leg of route.transit.legs)for(const stop of leg.stops||[]){
        const d=(tx.x(stop.x)-mx)**2+(tx.y(stop.z)-my)**2;
        if(d<limit){limit=d;best=stop;}
    }
    return best;
}
// The count pill has a fixed slot, including the gap on its left. Each
// measured service already includes its own leading transfer arrow.
const moreWidth=n=>n>0?32+9*(String(n).length-1):0;
function fittingServices(widths,room) {
    let used=0,visible=widths.length?1:0;
    for(let i=0;i<widths.length;i++){
        used+=widths[i];
        if(used>room)break;
        if(used+moreWidth(widths.length-i-1)<=room)visible=i+1;
    }
    return visible;
}
function transitGuide(r,d,next,along) {
    const trip=r.transit;
    if(!trip||!trip.complete||!d||d.kind==="arrive")return null;
    const ride=trip.legs[d.leg];
    if(!ride)return null;
    if(!ride.line){
        const board=trip.legs[next.leg];
        if(!board||!board.line)return null;
        return {line:board.line,distance:Math.max(0,next.at-along),
            title:L("Board at {0}",board.from),summary:L("Towards {0}",board.to),walking:true};
    }
    const index=d.stop+1,stop=ride.stops[index];
    if(!stop)return null;
    const remaining=ride.stops.length-index,final=remaining===1;
    const after=trip.legs[d.leg+1],connection=trip.legs[d.leg+2];
    const change=after?after.line?L("Change to {0}",serviceText(after.line)):
        (connection?.line?L("Then walk {0} to {1}",distanceText(after.meters),serviceText(connection.line)):L("Then walk {0} to your destination",distanceText(after.meters))):L("Last stop of your trip");
    return {line:ride.line,distance:Math.max(0,stop.at-along),
        title:final?L("Get off at {0}",stop.name):L("Next stop · ")+stop.name,
        summary:final?change:L(locale==="ja"&&!railStation(ride.line)?"{0} more stops to {1}":"{0} stops to {1}",remaining,ride.to),walking:false};
}

// Small, original vector glyphs, drawn on the same Canvas2D surface the
// game uses for its charts. No browser icon fonts or remote images.
function glyph(c, name, color, inset=0) {
    c.save();
    if(!inset)c.clearRect(0,0,64,64);
    c.scale((inset||64)/24,(inset||64)/24);
    c.strokeStyle = color; c.fillStyle = color;
    c.lineJoin = "round"; c.lineCap = "round"; c.lineWidth = 1.9;
    function line(...v) {
        c.beginPath(); c.moveTo(v[0],v[1]);
        for (let i = 2; i < v.length; i+=2) c.lineTo(v[i],v[i+1]);
        c.stroke();
    }
    function dot(x,y,r,fill=true) {
        c.beginPath(); c.arc(x,y,r,0,Math.PI*2);
        if (fill) c.fill(); else c.stroke();
    }
    function box(x,y,w,h,r) {
        c.beginPath(); c.moveTo(x+r,y); c.lineTo(x+w-r,y); c.quadraticCurveTo(x+w,y,x+w,y+r);
        c.lineTo(x+w,y+h-r); c.quadraticCurveTo(x+w,y+h,x+w-r,y+h);
        c.lineTo(x+r,y+h); c.quadraticCurveTo(x,y+h,x,y+h-r); c.lineTo(x,y+r);
        c.quadraticCurveTo(x,y,x+r,y); c.stroke();
    }
    switch(name) {
        case "grip":
            for(const x of [9,15])for(const y of [5,12,19])dot(x,y,1.65);
            break;
        case "resize":
            line(5,20,20,5);line(12,20,20,12);dot(19.4,19.4,1.2);break;
        case "restore":
            box(4,5,16,14,2);line(4,9,20,9);line(9,9,9,19);break;
        case "theory":
            dot(5,18,2.5,false);line(7,16,16,7);line(10,5,19,5,19,14);
            line(5,3,5,9);line(2,6,8,6);line(17,16,17,22);line(14,19,20,19);break;
        case "contour":
            for(let v=0;v<3;v++){
                c.beginPath();c.moveTo(2,10+v*5);
                c.bezierCurveTo(11,10+v*5,10,-1+v*5,22,5+v*5);c.stroke();
            }
            break;
        case "terrain":
            line(1.5,19,8.5,6,16.2,19,1.5,19);line(12.5,12.6,16.4,6.5,22.5,19,16.2,19);
            line(5.8,11.5,8,12.8,9.7,10.9,12.5,13);break;
        case "layers":
            line(2,8,12,3,22,8,12,13,2,8);line(2,12,12,17,22,12);line(2,16,12,21,22,16);break;
        case "directions-pin":
            c.lineWidth=2.25;
            dot(4.9,18.6,2.5,false);
            c.beginPath();c.moveTo(7.5,18.6);c.lineTo(12.5,18.6);
            c.bezierCurveTo(17,18.6,17,12.2,12.5,12.2);c.lineTo(7.9,12.2);
            c.bezierCurveTo(3.5,12.2,3.5,5.6,7.9,5.6);c.lineTo(10.4,5.6);c.stroke();
            c.beginPath();c.moveTo(17.5,13.4);
            c.bezierCurveTo(16.7,12.3,12.5,8.6,12.5,6.2);
            c.arc(17.5,6.2,5,Math.PI,2*Math.PI);
            c.bezierCurveTo(22.5,8.6,18.3,12.3,17.5,13.4);c.closePath();
            c.moveTo(19.5,6.2);c.arc(17.5,6.2,2,0,-2*Math.PI,true);c.fill();
            break;
        case "bookmark": line(5,3,19,3,19,21,12,16,5,21,5,3);break;
        case "tune":
            line(3,7,8,7);line(14,7,21,7);dot(11,7,3,false);
            line(3,17,12,17);line(18,17,21,17);dot(15,17,3,false);break;
        case "viaPoint":
            dot(5,18,2.5,false);dot(19,6,2.5,false);line(7,17,11,13,11,8,16,6);break;
        case "park":
            c.beginPath();c.moveTo(12,2);c.lineTo(4,12);c.lineTo(7,12);c.lineTo(2,18);
            c.lineTo(22,18);c.lineTo(17,12);c.lineTo(20,12);c.closePath();c.fill();line(12,17,12,22);break;
        case "school":
            line(1,9,12,4,23,9,12,14,1,9);line(6,12,6,16,12,19,18,16,18,12);line(22,10,22,17);break;
        case "hospital":
            c.fillRect(9,3,6,18);c.fillRect(3,9,18,6);break;
        case "shop":
            box(4,8,16,12,2);line(8,10,8,7,10,4,14,4,16,7,16,10);break;
        case "building":
            line(2,21,22,21);line(4,20,4,3,15,3,15,20);line(15,9,20,9,20,20);
            for(const y of [6,10,14])for(const x of [7,11])c.fillRect(x,y,2,2);
            line(9,20,9,18,11,18,11,20);break;
        case "landmark":
            line(3,9,12,3,21,9,3,9);line(3,20,21,20);for(const x of [6,12,18])line(x,10,x,17);break;
        case "parking":
            line(7,21,7,4,14,4,17,6,17,11,14,13,7,13);break;
        case "post":
            box(3,5,18,14,2);line(4,7,12,13,20,7);break;
        case "police":case "fire":
            line(12,3,21,6,19,15,12,21,5,15,3,6,12,3);dot(12,11,3);break;
        case "check":
            line(4,12,10,18,21,6);break;
        case "range":
            dot(10.25,10.25,7,false);line(15.4,15.4,21.5,21.5);line(7,10.25,13.5,10.25);break;
        case "Drive":
            box(3,10,18,8,2); line(4,10,6.5,4.5,17.5,4.5,20,10);
            line(5,18,5,20); line(19,18,19,20); dot(7,14,1.2); dot(17,14,1.2); break;
        case "Tram":
            // Side-on streetcar, rooftop current collector and continuous rail.
            line(7,2,17,2);line(13,2,9,4.5,13,7);
            line(3,7,19,7,22,13,22,17,2,17,2,13,3,7);
            line(2,13,22,13);line(8,7,8,13);line(15,7,15,13);
            dot(6,18,1.8);dot(18,18,1.8);line(1.5,21.5,22.5,21.5);break;
        case "railways":
            line(8,2,4,22);line(16,2,20,22);
            line(5,5,19,5);line(4,10,20,10);line(3,15,21,15);line(2,20,22,20);break;
        case "Bus":
            box(4,3,16,16,3);line(4,6,20,6);line(4,13,20,13);
            line(7,19,7,21);line(17,19,17,21);dot(8,16,1);dot(16,16,1);break;
        case "Ferry": case "Ship":
            line(4,16,2,12,12,8,22,12,20,16);line(6,10,6,5,18,5,18,10);line(10,5,10,2,14,2,14,5);
            line(2,19,6,21,12,19,18,21,22,19);break;
        case "Airplane":
            line(12,2,12,21);line(2,14,12,8,22,14);line(8,21,12,19,16,21);break;
        case "clock":
            dot(12,12,9,false);line(12,6,12,12,16,14);break;
        case "people":
            dot(9,8,3.3,false);line(3,20,3,17,6,14,12,14,15,17,15,20);dot(17,8,2.1,false);line(17,14,20,15,21,19);break;
        case "Train":case "Subway":case "Transit": case "board":
            box(5,3,14,15,4); line(5,11,19,11); line(9,6,15,6); dot(8.5,14.5,1.1); dot(15.5,14.5,1.1);
            line(9,18,6,21); line(15,18,18,21); break;
        case "Walk": case "walk":
            dot(13.5,3.7,2.1); line(6,13,7.5,9,12,7,15,11,18,12);
            line(12,7,10.5,14,15,17,16,21); line(10.5,14,9,18,6,21); break;
        case "Cycle":
            c.lineWidth=1.7; dot(5,16,4,false); dot(19,16,4,false);
            line(5,16,9,9,13,16,5,16); line(13,16,17,9,9,9); line(19,16,16,5,13,5); line(7,6,10,6); break;
        case "pin": case "arrive":
            c.beginPath(); c.moveTo(12,22); c.bezierCurveTo(10,18,4,13,4,9.5);
            c.arc(12,9.5,8,Math.PI,Math.PI*2); c.bezierCurveTo(20,13,14,18,12,22); c.fill();
            c.fillStyle=light; dot(12,9.4,3.1); break;
        case "origin": dot(12,12,6.25,false); break;
        case "compass": case "start":
            c.beginPath(); c.moveTo(12,2); c.lineTo(21,21); c.lineTo(12,17); c.lineTo(3,21); c.closePath(); c.fill(); break;
        case "swap":
            line(4,8,8,4,12,8); line(8,4,8,19); line(12,16,16,20,20,16); line(16,20,16,5); break;
        case "overview":
            line(2.5,5,9,3,15,6,21.5,4,21.5,19,15,21,9,18,2.5,20,2.5,5); line(9,3,9,18); line(15,6,15,21); break;
        case "expand":
            line(9,3,3,3,3,9); line(15,21,21,21,21,15); line(3,15,3,21,9,21); line(15,3,21,3,21,9); break;
        case "locate": dot(12,12,7,false); dot(12,12,3); line(12,2,12,5); line(12,19,12,22); line(2,12,5,12); line(19,12,22,12); break;
        case "steps": for(let i=5;i<=19;i+=7) {dot(4,i,1.6);line(9,i,21,i);} break;
        case "pause": c.lineWidth=4; line(8,5,8,19); line(16,5,16,19); break;
        case "play": c.beginPath(); c.moveTo(7,3);c.lineTo(21,12);c.lineTo(7,21);c.closePath();c.fill();break;
        case "next": line(9,5,16,12,9,19); break;
        case "prev": line(15,5,8,12,15,19); break;
        case "close": line(5,5,19,19); line(5,19,19,5); break;
        case "min": line(4,12,20,12);break;
        case "plus": line(4,12,20,12);line(12,4,12,20);break;
        case "refresh":
            c.beginPath(); c.arc(12,12,8,0,Math.PI*1.78);c.stroke();line(18.5,2,18.5,7.5,13,7.5);break;
        case "traffic": box(6,1.8,12,20.4,4); dot(12,6,1.6);dot(12,12,1.6);dot(12,18,1.6);break;
        case "search": dot(10,10,6.5,false);line(15,15,21,21);break;
        case "check": line(4,12,10,18,20,6);break;
        case "right": case "left":
            if(name==="left"){c.translate(24,0);c.scale(-1,1);}
            line(6,21,6,8,20,8);line(15,3,20,8,15,13);break;
        case "slight-right": case "slight-left": case "exit":
            if(name==="slight-left"){c.translate(24,0);c.scale(-1,1);}
            line(6,21,6,15,18,3);line(10,3,18,3,18,11);break;
        case "uturn": line(18,21,18,8,15,4,9,4,6,8,6,17);line(2,13,6,17,10,13);break;
        case "roundabout": dot(12,12,6,false);line(12,22,12,18);line(18,12,22,8);line(17,8,22,8,22,13);break;
        default: line(12,21,12,3);line(5,10,12,3,19,10);
    }
    c.restore();
}

function routeBounds(routes) {
    let l=Infinity, r=-Infinity, b=Infinity, t=-Infinity;
    for(const route of routes) for(const line of route.lines) for(let i=1;i<line.length;i+=2) {
        l=Math.min(l,line[i]); r=Math.max(r,line[i]); b=Math.min(b,line[i+1]); t=Math.max(t,line[i+1]);
    }
    return {l,r,b,t};
}
function sceneBounds(s){
    const bounds=routeBounds(s.routes);
    if(Number.isFinite(bounds.l))for(const p of [s.originKind&&s.originPin,s.destinationKind&&s.destinationPin]){
        if(!p)continue;
        bounds.l=Math.min(bounds.l,p[0]);bounds.r=Math.max(bounds.r,p[0]);
        bounds.b=Math.min(bounds.b,p[1]);bounds.t=Math.max(bounds.t,p[1]);
    }
    if(Number.isFinite(bounds.l)||!s.limits)return bounds;
    const [l,b,r,t]=s.limits;
    return {l,b,r,t,city:true};
}
function layout(routes,w,h,view=null,bounds=routeBounds(routes)) {
    const {l,r,b,t}=bounds;
    if(!Number.isFinite(l) || w<=74 || h<=52) return null;
    const fit=Math.min((w-(bounds.plan?118:bounds.city?24:74))/Math.max(r-l,15),
        (h-(bounds.plan?Math.min(90,h*.58):bounds.city?26:52))/Math.max(t-b,15));
    const scale=view?.scale||fit*(view?.zoom||1);
    const cx=view?.cx??((l+r)*.5-(view?.x||0)/scale);
    const cz=view?.cz??((t+b)*.5+(view?.y||0)/scale);
    const ox=w*.5,oy=h*.5+(bounds.plan?-6:8);
    return {x:v=>ox+(v-cx)*scale,y:v=>oy-(v-cz)*scale,scale,fit,cx,cz,w,h,
        world:(mx,my)=>[cx+(mx-ox)/scale,cz-(my-oy)/scale]};
}

// Store the centre in game coordinates. Resizing or expanding the window
// cannot turn an old pixel offset into a jump across the city.
function mapMinimum(tx,limits){
    if(!limits)return Math.min(tx.fit/2,.009);
    const city=Math.min((tx.w-40)/Math.max(limits[2]-limits[0],100),(tx.h-40)/Math.max(limits[3]-limits[1],100));
    return Math.min(tx.fit*.85,city*.85);
}
function mapView(tx,scale,cx,cz,limits){
    const min=mapMinimum(tx,limits),max=Math.max(3.5,tx.fit*4);
    const [x0,z0,x1,z1]=limits||[-60000,-60000,60000,60000];
    return {scale:limit(scale,min,max),cx:limit(cx,Math.min(x0,tx.cx),Math.max(x1,tx.cx)),
        cz:limit(cz,Math.min(z0,tx.cz),Math.max(z1,tx.cz))};
}
function zoomAt(tx,factor,mx,my,limits){
    const [x,z]=tx.world(mx,my);
    const scale=mapView(tx,tx.scale*factor,tx.cx,tx.cz,limits).scale;
    const ratio=tx.scale/scale;
    return mapView(tx,scale,x+(tx.cx-x)*ratio,z+(tx.cz-z)*ratio,limits);
}
function insideMap(area,x,z,hw,hh){
    return area&&x-hw>=area[0]&&z-hh>=area[1]&&x+hw<=area[2]&&z+hh<=area[3];
}
function viewRequest(tx,w,h,detail,stops,lots=true,browseTraffic=false){
    const [cx,cz]=tx.world(w*.5,h*.5);
    const hw=w*.5/tx.scale,hh=h*.5/tx.scale;
    const covered=insideMap(detail?.area,cx,cz,hw,hh);
    if(detail?.reusable){
        // Vector geometry is independent of scale. Turning off a layer
        // should not throw away the data needed when it comes back on.
        if((detail.whole||covered)&&(!lots||detail.withLots!==false))return null;
    }else if(covered && detail.withStops===stops && (detail.withLots!==false)===lots &&
        !!detail.browseTraffic===browseTraffic && tx.scale>=detail.scale*.74 && tx.scale<=detail.scale*1.36)return null;
    return [cx,cz,hw,hh,tx.scale,(stops?1:0)|(lots?0:2)|(browseTraffic?4:0)];
}

// Each curve or lot has exactly one owner cell. Keeping an extra cell
// around the view catches shapes crossing boundaries. A long curve can
// cross the whole view, so those few shapes are always candidates.
// The source arrays retain their original order for traffic references.
const cellSize=384;
function indexGeometry(detail,roads,lots){
    if(!detail.reusable)return;
    if(!detail.cells){detail.cells=new Map();detail.wide={roads:[],lots:[]};}
    function cell(p,wide){
        if(wide)return detail.wide;
        const key=Math.floor(p[0]/cellSize)+4096*Math.floor(p[1]/cellSize);
        let bucket=detail.cells.get(key);
        if(!bucket)detail.cells.set(key,bucket={roads:[],lots:[]});
        return bucket;
    }
    for(const p of roads){
        let wide=false;
        for(let i=2;i<8;i++)if(Math.abs(p[i]-p[i%2])>cellSize){wide=true;break;}
        cell(p,wide).roads.push(p);
    }
    for(const p of lots){
        cell(p,Math.abs(p[2])+Math.abs(p[4])>cellSize||
            Math.abs(p[3])+Math.abs(p[5])>cellSize).lots.push(p);
    }
}
// Test the same oriented rectangle that was painted. Clicks use the
// existing map cells. No household names or address index in the UI.
function lotAt(s,x,z){
    if(s.layers?.buildings===false)return null;
    let best=Infinity,hit=null;
    function inside(cx,cz,a,b,c,d){
        const det=a*d-b*c;
        if(Math.abs(det)<.01)return false;
        const u=(x-cx)*d-(z-cz)*c,v=(z-cz)*a-(x-cx)*b;
        return Math.abs(u)<=Math.abs(det)&&Math.abs(v)<=Math.abs(det);
    }
    for(const p of s.places||[]){
        if(!(p.id>0)||!p.lot||!inside(p.x,p.z,...p.lot))continue;
        const dist=(p.x-x)**2+(p.z-z)**2;
        if(dist<best){hit=p;best=dist;}
    }
    if(hit)return hit;
    function check(list){
        for(const q of list){
            if(!(q[7]>0)||!inside(q[0],q[1],q[2],q[3],q[4],q[5]))continue;
            const dist=(q[0]-x)**2+(q[1]-z)**2;
            if(dist>=best)continue;
            best=dist;
            hit={id:q[7],x:q[0],z:q[1],name:"Building",kind:"building",lot:q.slice(2,6)};
        }
    }
    const detail=s.geometry;
    if(detail?.cells){
        const col=Math.floor(x/cellSize),row=Math.floor(z/cellSize);
        for(let v=row-1;v<=row+1;v++)for(let u=col-1;u<=col+1;u++){
            const bucket=detail.cells.get(u+v*4096);
            if(bucket)check(bucket.lots);
        }
        check(detail.wide.lots);
    }else check(s.lots||[]);
    return hit;
}
function mapEnds(s,picked){
    return [s.originKind&&s.originPin||picked?.start||s.originPin,
        s.destinationKind&&s.destinationPin||picked?.end||s.destinationPin];
}
function visibleGeometry(detail,view){
    const cells=detail.cells;
    if(!cells||detail.roads.length+detail.lots.length<1200)return detail;
    const x0=Math.floor(view.world(-20,0)[0]/cellSize)-1;
    const x1=Math.floor(view.world(view.w+20,0)[0]/cellSize)+1;
    const z0=Math.floor(view.world(0,view.h+20)[1]/cellSize)-1;
    const z1=Math.floor(view.world(0,-20)[1]/cellSize)+1;
    if((x1-x0+1)*(z1-z0+1)>=cells.size*.72)return detail;
    const roads=detail.wide.roads.slice(),lots=detail.wide.lots.slice();
    for(let z=z0;z<=z1;z++)for(let x=x0;x<=x1;x++){
        const bucket=cells.get(x+4096*z);
        if(!bucket)continue;
        for(const r of bucket.roads)roads.push(r);
        for(const p of bucket.lots)lots.push(p);
    }
    return {roads,lots};
}
function baseScene(scene,view){
    const detail=scene.geometry;
    if(!detail?.cells)return scene;
    let {roads,lots}=visibleGeometry(detail,view);
    // Hold the previous area behind a new one until the last page arrives.
    if(detail.backup){
        const prior=visibleGeometry(detail.backup,view);
        roads=prior.roads.concat(roads);
        if(scene.layers.buildings)lots=prior.lots.concat(lots);
    }
    return {...scene,roads,lots};
}

// A region only adds local names, stops and more precise shoreline samples.
// Prefer the nearest cached resolution that covers the current screen.
function selectRegion(detail,tx,w,h,stops){
    if(!detail?.reusable||!tx)return {item:detail,ready:true};
    const [x,z]=tx.world(w*.5,h*.5),hw=w*.5/tx.scale,hh=h*.5/tx.scale;
    let item=detail,score=Infinity;
    for(const r of [detail,...detail.regions]){
        if(!insideMap(r.area,x,z,hw,hh))continue;
        const cost=Math.abs(Math.log(tx.scale/r.scale))+(stops&&!r.withStops?10:0);
        if(cost<score){score=cost;item=r;}
    }
    return {item,ready:score<=Math.log(2.35)};
}

// Terrain is a separate, optional layer. Reuse a padded grid during small
// pans. Its world coordinates are metres east and north, with north at row 0.
function terrainRequest(tx,w,h,grid){
    const [cx,cz]=tx.world(w*.5,h*.5),hw=w*.5/tx.scale,hh=h*.5/tx.scale;
    if(grid && tx.scale>=grid.scale*.54 && tx.scale<=grid.scale*1.88 &&
        cx-hw>=grid.west+grid.step && cx+hw<=grid.west+(grid.cols-2)*grid.step &&
        cz+hh<=grid.north-grid.step && cz-hh>=grid.north-(grid.rows-2)*grid.step)return null;
    return [cx,cz,hw,hh,tx.scale];
}
function selectTerrain(tiles,tx,w,h){
    if(!tx)return tiles[0]||null;
    let best=null,score=Infinity;
    const [x,z]=tx.world(w*.5,h*.5);
    for(const tile of tiles){
        const g=tile.grid;
        const covers=x-w*.5/tx.scale>=g.west+g.step&&x+w*.5/tx.scale<=g.west+(g.cols-2)*g.step&&
            z+h*.5/tx.scale<=g.north-g.step&&z-h*.5/tx.scale>=g.north-(g.rows-2)*g.step;
        const cost=Math.abs(Math.log(tx.scale/g.scale))+(covers?0:50);
        if(cost<score){best=tile;score=cost;}
    }
    return best;
}
function groundHeight(grid,x,z){
    if(!grid)return null;
    const {heights,cols,rows,step}=grid;
    const u=(x-grid.west)/step,v=(grid.north-z)/step;
    if(!(u>=0 && v>=0 && u<=cols-1 && v<=rows-1))return null;
    const i=Math.min(cols-2,Math.floor(u)),j=Math.min(rows-2,Math.floor(v));
    const idx=j*cols+i,dx=u-i,dy=v-j;
    return Math.round(((heights[idx]*(1-dx)+heights[idx+1]*dx)*(1-dy)+
        (heights[idx+cols]*(1-dx)+heights[idx+cols+1]*dx)*dy)/10);
}

// Elevation bands blend from green lowlands to pale rocky peaks. A slope
// facing northwest gets the most light. Flat ground keeps the base tint.
const elevationColors=[
    [0,218,244,230],[110,204,235,216],[240,185,224,201],[500,161,209,180],
    [800,176,213,193],[1200,201,220,210],[1800,226,232,225],[2500,244,246,242]
];
function reliefColor(height,east,south,highlight=0){
    let k=1;
    while(k<elevationColors.length-1&&height>elevationColors[k][0])k++;
    const a=elevationColors[k-1],b=elevationColors[k];
    const f=limit((height-a[0])/(b[0]-a[0]),0,1);
    const norm=1/Math.sqrt(1+east*east+south*south);
    const shade=33*(east*.71+south*.65)*norm-6*(1-norm)+highlight;
    const r=limit(Math.round(a[1]+(b[1]-a[1])*f+shade*1.16),0,255);
    const g=limit(Math.round(a[2]+(b[2]-a[2])*f+shade),0,255);
    const blue=limit(Math.round(a[3]+(b[3]-a[3])*f+shade*.74),0,255);
    return (r<<16)|(g<<8)|blue;
}
// Some versions of the game expose drawImage but no ImageData. Encode a
// small RGB PNG locally so a tile still costs just one canvas draw. Its
// uncompressed DEFLATE blocks are bounded by the grid size (at most three).
let pngCrc;
function reliefPng(tile){
    if(tile.png)return tile.png;
    if(!pngCrc){
        pngCrc=new Uint32Array(256);
        for(let i=0;i<256;i++){
            let n=i;
            for(let k=0;k<8;k++)n=(n>>>1)^((n&1)?0xedb88320:0);
            pngCrc[i]=n;
        }
    }
    const {cols,rows}=tile.grid;
    const raw=(3*cols+1)*rows,length=raw+5*Math.ceil(raw/65535)+6;
    const bytes=new Uint8Array(57+length);
    let p=0,start;
    function word(n){
        bytes[p++]=n>>>24;bytes[p++]=n>>>16;bytes[p++]=n>>>8;bytes[p++]=n;
    }
    function chunk(type,size){
        word(size);start=p;word(type);
    }
    function finish(){
        let crc=0xffffffff;
        for(let i=start;i<p;i++)crc=(crc>>>8)^pngCrc[(crc^bytes[i])&255];
        word(~crc);
    }
    word(0x89504e47);word(0x0d0a1a0a);
    chunk(0x49484452,13);word(cols);word(rows);
    bytes[p++]=8;bytes[p++]=2;p+=3;finish();
    chunk(0x49444154,length);bytes[p++]=0x78;bytes[p++]=1;
    let left=raw,block=0,a=1,b=0;
    function put(v){
        if(!block){
            block=Math.min(65535,left);
            bytes[p++]=block===left?1:0;
            bytes[p++]=block;bytes[p++]=block>>8;
            bytes[p++]=~block;bytes[p++]=(~block)>>8;
            left-=block;
        }
        block--;bytes[p++]=v;
        a+=v;if(a>=65521)a-=65521;
        b+=a;if(b>=65521)b-=65521;
    }
    for(let y=0,k=0;y<rows;y++){
        put(0);
        for(let x=0;x<cols;x++){
            const rgb=tile.colors[k++];
            put(rgb>>>16);put((rgb>>>8)&255);put(rgb&255);
        }
    }
    word((b<<16)|a);finish();
    chunk(0x49454e44,0);finish();
    const chars="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    const pieces=["data:image/png;base64,"];
    let part="";
    for(let i=0;i<p;i+=3){
        const n=(bytes[i]<<16)|(bytes[i+1]<<8)|bytes[i+2];
        part+=chars[n>>>18]+chars[(n>>>12)&63]+(i+1<p?chars[(n>>>6)&63]:"=")+(i+2<p?chars[n&63]:"=");
        if(part.length>=8192){pieces.push(part);part="";}
    }
    pieces.push(part);
    return tile.png=pieces.join("");
}
function paintRelief(c,tile){
    const {cols,rows}=tile.grid,rgb=tile.colors;
    // Use direct pixel transfer where the host supports it.
    if(c.createImageData && c.putImageData)try{
        const pixels=c.createImageData(cols,rows);
        for(let i=0,j=0;i<rgb.length;i++,j+=4){
            const p=rgb[i];
            pixels.data[j]=p>>16;pixels.data[j+1]=(p>>8)&255;
            pixels.data[j+2]=p&255;pixels.data[j+3]=255;
        }
        c.putImageData(pixels,0,0);
        return;
    }catch(_){}
    if(c.drawImage&&typeof document!=="undefined"&&!tile.noImage){
        let image,timer,live=true;
        function dispose(){
            live=false;
            if(timer!=null)clearTimeout(timer);
            if(image)image.onload=image.onerror=null;
        }
        function fallback(){
            if(!live)return;
            dispose();tile.noImage=true;
            paintReliefRuns(c,tile);
        }
        try{
            image=document.createElement("img");
            image.onload=()=>{
                if(!live)return;
                try{c.drawImage(image,0,0);dispose();}catch(_){fallback();}
            };
            image.onerror=fallback;
            timer=setTimeout(fallback,1250);
            image.src=reliefPng(tile);
            return dispose;
        }catch(_){dispose();}
    }
    paintReliefRuns(c,tile);
}
function paintReliefRuns(c,tile){
    const {cols,rows}=tile.grid,rgb=tile.colors;
    const palette=new Map();
    for(let y=0;y<rows;y++){
        let x=0;
        while(x<cols){
            const p=rgb[y*cols+x],start=x++;
            while(x<cols&&rgb[y*cols+x]===p)x++;
            if(!palette.has(p))palette.set(p,"#"+(0x1000000+p).toString(16).slice(1));
            c.fillStyle=palette.get(p);c.fillRect(start,y,x-start,1);
        }
    }
}
function makeRelief(grid,lines=true){
    if(!grid)return null;
    const {cols,rows,heights:h,step,scale,west,north}=grid;
    if(!Number.isInteger(cols)||!Number.isInteger(rows)||cols<3||rows<3||cols>278||rows>206||
        !Array.isArray(h)||h.length!==rows*cols||!Number.isFinite(west)||!Number.isFinite(north)||
        !(step>=1&&step<=100000&&scale>0&&scale<=1e5)||
        h.some(v=>!Number.isFinite(v)||Math.abs(v)>500000))return null;
    const smooth=new Float32Array(h.length),colors=new Uint32Array(h.length);
    let min=Infinity,max=-Infinity;
    // A binomial kernel suppresses spikes from cut roads and the stepped
    // edges of land lots. Clicks sample the original, unsmoothed heights.
    for(let y=0,i=0;y<rows;y++)for(let x=0;x<cols;x++,i++){
        const w=x?-1:0,e=x+1<cols?1:0,n=y?-cols:0,s=y+1<rows?cols:0;
        const v=(4*h[i]+2*(h[i+w]+h[i+e]+h[i+n]+h[i+s])+
            h[i+n+w]+h[i+n+e]+h[i+s+w]+h[i+s+e])/160;
        smooth[i]=v;min=Math.min(min,v);max=Math.max(max,v);
    }
    const gain=1.14/step;
    // Preserve the shape of distant ridges. Near ground level, smooth the
    // steep one-sample steps introduced by roads and building foundations.
    const detail=limit((step-4)/48,0,.36);
    for(let y=0,i=0;y<rows;y++)for(let x=0;x<cols;x++,i++){
        const e=x+1<cols?i+1:i,w=x?i-1:i;
        const s=y+1<rows?i+cols:i,n=y?i-cols:i;
        const east=(smooth[e]-smooth[w])*(1-detail)+(h[e]-h[w])*.1*detail;
        const south=(smooth[s]-smooth[n])*(1-detail)+(h[s]-h[n])*.1*detail;
        const crest=(smooth[i]-(smooth[e]+smooth[w]+smooth[s]+smooth[n])*.25)/step;
        const accent=limit(crest*52,-6,7);
        colors[i]=reliefColor(smooth[i],east*gain,south*gain,accent);
    }
    const tile={grid,colors,smooth,range:max-min};
    return lines?withContours(tile):tile;
}
// Contours are opt-in. Only trace a tile once, even across zoom changes.
function withContours(tile){
    if(!tile?.grid||tile.major)return tile;
    const {grid,smooth}=tile;
    const required=Math.max(1.78/grid.scale,tile.range/42);
    let interval=[2,5,10,20,25,50,100,200,250,500,1000,2000,5000,10000,20000].find(n=>n>=required)||20000;
    let contours;
    while(!(contours=traceContours(grid,smooth,interval)))interval*=2;
    tile.smooth=null;
    return Object.assign(tile,{interval},contours);
}
// Interpolate contour crossings along each cell edge. At a saddle the
// centre decides which of the two ridges continues through the cell.
function traceContours(grid,values,interval){
    const {cols,rows,west,north,step,scale}=grid;
    const major=[],minor=[],labels=[],occupied=new Set();
    const u=new Float32Array(4),v=new Float32Array(4);
    function segment(i,j,level){
        if(Math.abs(u[i]-u[j])+Math.abs(v[i]-v[j])<.0001)return;
        const index=level%5===0;
        const path=index?major:minor;
        path.push(west+u[i]*step,north-v[i]*step,west+u[j]*step,north-v[j]*step);
        if(!index||!level||labels.length>=260)return;
        const dx=u[j]-u[i],dy=v[j]-v[i];
        if(Math.abs(dx)<.35 || Math.abs(dy)>Math.abs(dx)*1.15)return;
        const a=(u[i]+u[j])*.5,b=(v[i]+v[j])*.5;
        const cell=Math.floor(a*step*scale/97)+4096*Math.floor(b*step*scale/67);
        if(occupied.has(cell))return;
        occupied.add(cell);
        labels.push({x:west+a*step,z:north-b*step,name:(level*interval)+" m",
            angle:Math.round(Math.atan(dy/dx)*180/Math.PI)});
    }
    for(let y=0;y+1<rows;y++)for(let x=0;x+1<cols;x++){
        const k=y*cols+x,a=values[k],b=values[k+1],c=values[k+cols+1],d=values[k+cols];
        const first=Math.floor(Math.min(a,b,c,d)/interval)+1,last=Math.floor(Math.max(a,b,c,d)/interval);
        for(let level=first;level<=last;level++){
            const z=level*interval;
            let k=0;
            if((a<z)!==(b<z)){u[k]=x+(z-a)/(b-a);v[k++]=y;}
            if((b<z)!==(c<z)){u[k]=x+1;v[k++]=y+(z-b)/(c-b);}
            if((c<z)!==(d<z)){u[k]=x+(z-d)/(c-d);v[k++]=y+1;}
            if((d<z)!==(a<z)){u[k]=x;v[k++]=y+(z-a)/(d-a);}
            if(k===2)segment(0,1,level);
            if(k===4){
                if(((a+b+c+d)*.25<z)===(a<z)){segment(0,1,level);segment(2,3,level);}
                else {segment(3,0,level);segment(1,2,level);}
            }
            if(major.length+minor.length>112000)return null;
        }
    }
    return {major,minor,labels};
}
function paintContours(c,tile,x,y){
    c.lineCap="round";
    for(const path of [tile.minor,tile.major]){
        if(!path.length)continue;
        c.beginPath();
        for(let i=0;i<path.length;i+=4){
            c.moveTo(x(path[i]),y(path[i+1]));c.lineTo(x(path[i+2]),y(path[i+3]));
        }
        c.lineWidth=path===tile.major?.83:.51;
        c.strokeStyle=path===tile.major?"rgba(44,85,71,.38)":"rgba(48,97,77,.21)";
        c.stroke();
    }
}
// The shore and developed-area masks are ordered south to north. Check
// the footprint of the entire rotated caption, not only its anchor point.
function nearMapRuns(runs,x,z,margin){
    if(!runs?.length)return false;
    const size=runs[0];
    let lo=0,hi=Math.floor((runs.length-1)/3);
    while(lo<hi){
        const mid=(lo+hi)>>1;
        if(runs[2+mid*3]+size<z-margin)lo=mid+1;
        else hi=mid;
    }
    for(let i=1+lo*3;i+2<runs.length;i+=3){
        if(runs[i+1]>z+margin)break;
        if(runs[i]<=x+margin && x-margin<=runs[i]+size*runs[i+2])return true;
    }
    return false;
}
function contourLabels(tile,water,land){
    if(!tile)return [];
    const margin=42/tile.grid.scale;
    return tile.labels.filter(p=>!nearMapRuns(water,p.x,p.z,margin)&&!nearMapRuns(land,p.x,p.z,margin));
}

// Turn run-length samples into a single path once, even while panning.
// Directed marching squares keeps islands as holes in the filled water path.
function waterOutline(runs) {
    if(!runs||runs.length<4||!(runs[0]>0))return [];
    const cell=runs[0];
    let x0=Infinity,z0=Infinity,x1=-Infinity,z1=-Infinity;
    for(let i=1;i+2<runs.length;i+=3){
        x0=Math.min(x0,runs[i]);x1=Math.max(x1,runs[i]+cell*runs[i+2]);
        z0=Math.min(z0,runs[i+1]);z1=Math.max(z1,runs[i+1]);
    }
    const cols=Math.round((x1-x0)/cell)+2,rows=Math.round((z1-z0)/cell)+3;
    if(!(cols>2&&rows>2&&cols*rows<500000))return [];
    const grid=new Uint8Array(cols*rows),stride=2*cols;
    for(let i=1;i+2<runs.length;i+=3){
        const row=1+Math.round((runs[i+1]-z0)/cell),col=1+Math.round((runs[i]-x0)/cell);
        grid.fill(1,row*cols+col,row*cols+col+runs[i+2]);
    }
    const edges=new Map();
    for(let row=0;row<rows-1;row++)for(let col=0;col<cols-1;col++){
        const p=row*cols+col;
        const mask=grid[p]+grid[p+1]*2+grid[p+cols+1]*4+grid[p+cols]*8;
        if(!mask||mask===15)continue;
        const corner=2*row*stride+2*col;
        const a=corner+1,b=corner+stride+2,c=corner+stride*2+1,d=corner+stride;
        switch(mask){
            case 1:edges.set(a,d);break;
            case 2:edges.set(b,a);break;
            case 3:edges.set(b,d);break;
            case 4:edges.set(c,b);break;
            case 5:edges.set(a,d);edges.set(c,b);break;
            case 6:edges.set(c,a);break;
            case 7:edges.set(c,d);break;
            case 8:edges.set(d,c);break;
            case 9:edges.set(a,c);break;
            case 10:edges.set(b,a);edges.set(d,c);break;
            case 11:edges.set(b,c);break;
            case 12:edges.set(d,b);break;
            case 13:edges.set(a,b);break;
            case 14:edges.set(d,a);break;
        }
    }
    const paths=[];
    for(const start of edges.keys()){
        let p=start;
        const ring=[];
        while(edges.has(p)){
            ring.push(x0+((p%stride)-1)*cell*.5,z0+(Math.floor(p/stride)-1)*cell*.5);
            const next=edges.get(p);
            edges.delete(p);p=next;
        }
        if(p!==start||ring.length<6)continue;
        // Round the sample grid steps along long banks. Process the whole
        // closed ring once and leave small islands and channels intact.
        const n=ring.length;
        if(n<24){paths.push(ring);continue;}
        const bank=new Array(n);
        for(let i=0;i<n;i++){
            bank[i]=(6*ring[i]+4*(ring[(i+n-2)%n]+ring[(i+2)%n])+
                ring[(i+n-4)%n]+ring[(i+4)%n])/16;
        }
        paths.push(bank);
    }
    return paths;
}
function paintWater(c,coast,x,y,color="#8dd9eb") {
    if(!coast.length)return;
    c.beginPath();
    for(const path of coast){
        const last=path.length-2;
        c.moveTo(x((path[last]+path[0])*.5),y((path[last+1]+path[1])*.5));
        for(let i=0;i<=last;i+=2){
            const next=i===last?0:i+2;
            c.quadraticCurveTo(x(path[i]),y(path[i+1]),
                x((path[i]+path[next])*.5),y((path[i+1]+path[next+1])*.5));
        }
        c.closePath();
    }
    c.fillStyle=color;c.fill();
}

const railModes=["Train","Subway","Tram"];
const isRail=type=>type==="Train"||type==="Subway"||type==="Tram";
const railEnabled=(type,mask=7)=>isRail(type)&&(mask & (1<<railModes.indexOf(type)))!==0;
// Map units per metre, independent of the game's screen resolution.
const stationNameScale=.2, busScale=.65;

// Keep each physical curve once, even if a service uses the same track
// twice. Reversed cubics share the same stripe order through a junction.
function railIndex(lines){
    const tracks=new Map(),stops=[];
    for(const line of lines){
        if(!isRail(line.type))continue;
        for(const p of line.stops||[])stops.push(p);
        for(const c of line.curves||[]){
            if(c.length!==8||!c.every(Number.isFinite))continue;
            const reverse=c[0]>c[6]||c[0]===c[6]&&c[1]>c[7];
            const v=reverse?[c[6],c[7],c[4],c[5],c[2],c[3],c[0],c[1]]:c;
            const key=v.join(",");
            const track=tracks.get(key);
            if(!track)tracks.set(key,{v:c,lines:[line]});
            else if(!track.lines.includes(line))track.lines.push(line);
        }
    }
    const bundles=new Map();
    for(const {v,lines} of tracks.values()){
        const key=lines.map(l=>l.id).join("/");
        if(!bundles.has(key))bundles.set(key,{lines,curves:[]});
        bundles.get(key).curves.push(v);
    }
    const result=Array.from(bundles.values());
    return {bundles:result,stops,lines:lines.filter(l=>isRail(l.type)),spacing:result.length>1?trackSpacing(result):null};
}

function railView(index,tx,mask=7){
    if(!index||!tx)return null;
    const {x,y,w,h,scale}=tx,bundles=[],paths=new Map();
    for(const source of index.bundles){
        const lines=mask===7?source.lines:source.lines.filter(l=>railEnabled(l.type,mask)),curves=[],points=[];
        if(!lines.length)continue;
        const stripe=limit((2.65+Math.min(1.35,scale*3))/Math.sqrt(lines.length),1.35,4);
        for(const c of source.curves){
            const a=x(c[0]),b=y(c[1]),g=x(c[6]),k=y(c[7]);
            const u=x(c[2]),v=y(c[3]),e=x(c[4]),f=y(c[5]);
            if(Math.min(a,u,e,g)>w+12||Math.max(a,u,e,g)<-12||
               Math.min(b,v,f,k)>h+12||Math.max(b,v,f,k)<-12)continue;
            const projected=[a,b,u,v,e,f,g,k];
            const pair=index.spacing?.get(c);
            if(pair)for(const end of pair){
                if(!railEnabled(end.neighbor,mask))continue;
                const offset=.5*Math.max(0,stripe-end.gap*scale);
                // Move each control with its endpoint to preserve the tangent.
                projected[end.k]+=end.nx*offset;projected[end.k+1]-=end.nz*offset;
                projected[end.j]+=end.nx*offset;projected[end.j+1]-=end.nz*offset;
            }
            curves.push(projected);
            const n=limit(Math.ceil((Math.hypot(u-a,v-b)+Math.hypot(e-u,f-v)+Math.hypot(g-e,k-f))/14),1,240);
            for(let i=0;i<n;i++){
                const t=(i+.5)/n,r=1-t;
                const px=r*r*r*a+3*t*r*r*u+3*t*t*r*e+t*t*t*g;
                const py=r*r*r*b+3*t*r*r*v+3*t*t*r*f+t*t*t*k;
                if(px<0||py<0||px>w||py>h)continue;
                const prev=points[points.length-1];
                if(!prev||Math.abs(px-prev[0])+Math.abs(py-prev[1])>5)points.push([px,py]);
            }
        }
        if(!curves.length)continue;
        bundles.push({curves,lines,stripe,points});
        for(const line of lines){
            if(!paths.has(line))paths.set(line,[]);
            const path=paths.get(line);
            for(const p of points)path.push(p);
        }
    }
    return {bundles,paths};
}

// Only run on a click. Reject invisible branches by the projected cubic's
// control bounds, then measure the whole stripe bundle, including bends.
function railAt(rail,x,y){
    const hits=new Map();
    for(const {lines,curves,stripe} of rail?.bundles||[]){
        const radius=5+stripe*lines.length*.5;
        for(const p of curves){
            if(Math.min(p[0],p[2],p[4],p[6])>x+radius||Math.max(p[0],p[2],p[4],p[6])<x-radius||
                Math.min(p[1],p[3],p[5],p[7])>y+radius||Math.max(p[1],p[3],p[5],p[7])<y-radius)continue;
            const len=Math.hypot(p[2]-p[0],p[3]-p[1])+Math.hypot(p[4]-p[2],p[5]-p[3])+Math.hypot(p[6]-p[4],p[7]-p[5]);
            const n=limit(Math.ceil(len/5),2,400);
            let a=p[0],b=p[1],best=Infinity;
            for(let j=1;j<=n;j++){
                const t=j/n,r=1-t;
                const u=r*r*r*p[0]+3*r*r*t*p[2]+3*r*t*t*p[4]+t*t*t*p[6];
                const v=r*r*r*p[1]+3*r*r*t*p[3]+3*r*t*t*p[5]+t*t*t*p[7];
                const dx=u-a,dy=v-b;
                const k=limit(((x-a)*dx+(y-b)*dy)/(dx*dx+dy*dy||1),0,1);
                best=Math.min(best,(x-a-k*dx)**2+(y-b-k*dy)**2);
                a=u;b=v;
            }
            if(best>radius*radius)continue;
            for(const line of lines)if(!hits.has(line)||best<hits.get(line))hits.set(line,best);
        }
    }
    return [...hits.keys()].sort((a,b)=>hits.get(a)-hits.get(b)||a.id-b.id);
}

// Two parallel lanes often have different cubics just four metres apart.
// Find close parallel sections once in world space. The screen projection
// can then adjust their spacing at any zoom without searching all over again.
function trackSpacing(bundles){
    const cells=new Map(),ends=[],spacing=new Map();
    for(const bundle of bundles){
        if(bundle.lines.length!==1)continue;
        for(const p of bundle.curves)for(const k of [0,6]){
            const j=k?4:2,x=p[k],y=p[k+1];
            const dx=p[j]-x,dy=p[j+1]-y,len=Math.hypot(dx,dy);
            if(len<.03)continue;
            const col=Math.floor(x/10),row=Math.floor(y/10),key=col+row*65536;
            if(!cells.has(key))cells.set(key,[]);
            const end={bundle,p,k,j,x,y,col,row,nx:-dy/len,ny:dx/len};
            cells.get(key).push(end);
            ends.push(end);
        }
    }
    for(const a of ends){
        let best=100,separation=0,neighbor;
        for(let y=a.row-1;y<=a.row+1;y++)for(let x=a.col-1;x<=a.col+1;x++){
            const cell=cells.get(x+y*65536);
            if(!cell)continue;
            for(const b of cell){
                if(a.bundle===b.bundle||Math.abs(a.nx*b.nx+a.ny*b.ny)<.985)continue;
                const dx=a.x-b.x,dy=a.y-b.y,d=dx*dx+dy*dy;
                if(d>=best)continue;
                const gap=dx*a.nx+dy*a.ny;
                if(Math.abs(gap)<.1)continue;
                separation=gap;
                neighbor=b.bundle.lines[0].type;
                best=d;
            }
        }
        if(!separation)continue;
        if(!spacing.has(a.p))spacing.set(a.p,[]);
        const sign=Math.sign(separation);
        spacing.get(a.p).push({k:a.k,j:a.j,nx:a.nx*sign,nz:a.ny*sign,gap:Math.abs(separation),neighbor});
    }
    return spacing;
}

function paintRails(c,rail,subdued){
    if(!rail)return;
    c.save();
    const focus=rail.focus;
    for(const halo of [true,false])for(const {curves,lines,stripe} of rail.bundles){
        for(let i=0;i<(halo?1:lines.length);i++){
            const faded=focus?.length&&!(halo?lines.some(l=>focus.includes(l)):focus.includes(lines[i]));
            c.globalAlpha=faded ? .24 : subdued&&!focus?.length ? .72 : 1;
            const offset=halo?0:(i-(lines.length-1)/2)*stripe;
            c.beginPath();
            for(const p of curves){
                const dx=p[6]-p[0],dy=p[7]-p[1],d=offset/Math.max(.1,Math.hypot(dx,dy));
                const ox=-dy*d,oy=dx*d;
                c.moveTo(p[0]+ox,p[1]+oy);
                c.bezierCurveTo(p[2]+ox,p[3]+oy,p[4]+ox,p[5]+oy,p[6]+ox,p[7]+oy);
            }
            c.lineWidth=halo?stripe*lines.length+2.3:stripe+.15;
            c.strokeStyle=halo?light:lineColor(lines[i]);
            c.stroke();
        }
    }
    c.restore();
}

// The clickable marker, name and circle use the very same representative
// platform. Merge within a station first, then by distance to a fixed anchor
// (never by chaining a string of adjacent stops along an entire street).
function stationGroups(places,stops,railStops,layers,tx,big){
    if(!tx)return [];
    const candidates=[],owners=new Map(),cells=new Map(),groups=[];
    const priority={Train:1,Subway:2,Tram:3,Ferry:4,Ship:4,Airplane:5,Bus:6};
    function offer(p){
        if(!p.id||!p.name||p.type==="Cargo")return;
        if(tx.scale<busScale&&(p.type==="Bus"||p.type==="Taxi"||p.type==="None"||!p.type))return;
        const x=tx.x(p.x),y=tx.y(p.z);
        if(x< -12||y< -12||x>tx.w+12||y>tx.h+12)return;
        candidates.push({p,x,y,rank:(p.kind==="station"?10:0)+(priority[p.type]||7)});
    }
    const enabled=type=>layers.railways&&railEnabled(type,layers.railMask);
    if(layers.railways)for(const p of railStops||[])if(enabled(p.type))offer(p);
    if(layers.stops)for(const p of stops||[])if(!railStops?.length||!enabled(p.type))offer(p);
    for(const p of places||[])if(p.kind==="station"&&(layers.places||layers.stops||enabled(p.type)))offer(p);
    candidates.sort((a,b)=>a.rank-b.rank||a.p.id-b.p.id);
    const cell=32;
    for(const {p,x,y} of candidates){
        const col=Math.floor(x/cell),row=Math.floor(y/cell),owner=p.kind==="station"?p.id:p.station;
        let g=owner?owners.get(owner):null;
        if(!g){
            let best=Infinity;
            for(let j=row-1;j<=row+1;j++)for(let i=col-1;i<=col+1;i++){
                const bucket=cells.get(i+j*4096);
                if(!bucket)continue;
                for(const a of bucket){
                    const d=(a.x-x)**2+(a.y-y)**2;
                    const same=a.site.name===p.name;
                    const radius=Math.min(same?30:22,(same?90:54)*tx.scale);
                    if(d<=radius*radius&&d<best){best=d;g=a;}
                }
            }
        }
        if(!g){
            g={x,y,site:p,services:[],colors:[],members:[],tokens:[],type:priority[p.type]?p.type:p.type==="Taxi"?"Drive":"Transit"};
            groups.push(g);
            const key=col+row*4096;
            if(!cells.has(key))cells.set(key,[]);
            cells.get(key).push(g);
        }
        if(owner)owners.set(owner,g);
        if(p.kind==="station")g.building=p;
        const token=p.kind==="station"?p.id:-p.id;
        if(!g.tokens.includes(token)){g.tokens.push(token);g.members.push(p);}
        if(p.service&&!g.services.includes(p.service))g.services.push(p.service);
        if(p.color&&!g.colors.includes(p.color))g.colors.push(p.color);
    }
    for(const g of groups){
        const rail=g.members.some(p=>enabled(p.type)),change=g.colors.length>1;
        g.size=tx.scale<stationNameScale?(big?7.7:6.8)+(change?1:0):(big?10:8);
        const col=Math.floor(g.x/cell),row=Math.floor(g.y/cell);
        for(let j=row-1;j<=row+1;j++)for(let i=col-1;i<=col+1;i++){
            const bucket=cells.get(i+j*4096);
            if(bucket)for(const b of bucket)if(b!==g)
                g.size=Math.min(g.size,Math.max(1.7,Math.hypot(b.x-g.x,b.y-g.y)*.5-1.6));
        }
        g.rail=rail;
        g.color=g.colors[0]||(g.type==="Tram"?"#047f76":"#166fa7");
    }
    return groups;
}
function stationAt(groups,x,y){
    let nearest=null,best=Infinity;
    for(const g of groups||[]){
        const d=(x-g.x)**2+(y-g.y)**2;
        if(d<best&&d<=(g.size+3)**2){nearest=g;best=d;}
    }
    return nearest;
}
function paintStations(c,groups){
    for(const g of groups||[]){
        const {x,y,size,color,colors}=g;
        const symbol=size>=6.5,hub=colors.length>1&&symbol;
        const fill=hub?"#263d53":color;
        c.beginPath();c.arc(x,y,size,0,2*Math.PI);
        c.fillStyle=symbol?fill:light;c.fill();
        c.strokeStyle=symbol?light:colors.length>1?"#263d53":color;
        c.lineWidth=hub?3:symbol?1.6:size<3?1.35:2.2;c.stroke();
        if(symbol){
            if(hub){
                const step=2*Math.PI/colors.length;
                c.lineWidth=1.8;
                for(let i=0;i<colors.length;i++){
                    c.beginPath();c.arc(x,y,size-.5,i*step,(i+1)*step);
                    c.strokeStyle=colors[i];c.stroke();
                }
            }
            c.save();c.translate(x-size*.75,y-size*.75);
            glyph(c,g.type,contrast(fill),size*1.5);
            c.restore();
        }else if(colors.length>1&&size>=4){
            const step=2*Math.PI/colors.length;
            for(let i=0;i<colors.length;i++){
                c.beginPath();c.moveTo(x,y);c.arc(x,y,size-2.1,i*step,(i+1)*step);
                c.fillStyle=colors[i];c.fill();
            }
        }
    }
}

function drawMap(c,s,w,h,progress,view=null,tx=layout(s.routes,w,h,view,sceneBounds(s)),density=2,coast=waterOutline(s.water),labels=[],urban=waterOutline(s.land),pass="all") {
    if (!tx) return;
    const {x,y}=tx;
    c.save();
    c.clearRect(0,0,Math.ceil(w*density),Math.ceil(h*density));
    c.scale(density,density);
    if(pass!=="overlay"){
        if(s.relief){
            if(s.layers?.contours)paintContours(c,s.relief,x,y);
            paintWater(c,urban,x,y,"rgba(247,248,250,.66)");
        }else{
            c.fillStyle=urban.length?"#d6f5e4":"#f5f7f9";c.fillRect(0,0,w,h);
            paintWater(c,urban,x,y,"#f7f8fa");
        }
    }
    function parcel(px,pz,a,b,d,e,fill,shrink,grouped=false){
        const width=(Math.abs(a)+Math.abs(d))*tx.scale,depth=(Math.abs(b)+Math.abs(e))*tx.scale;
        const cx=x(px),cy=y(pz);
        if(cx+width<0||cx-width>w||cy+depth<0||cy-depth>h)return;
        // At city scale a single plot can be smaller than a display pixel.
        // Retain the block pattern without making every tiny house a full dot.
        if(grouped&&width+depth<.5){
            const d=.21;
            c.moveTo(cx-d,cy-d);c.lineTo(cx+d,cy-d);c.lineTo(cx+d,cy+d);c.lineTo(cx-d,cy+d);c.closePath();
            return;
        }
        if(shrink){a*=.91;b*=.91;d*=.91;e*=.91;}
        if(!grouped)c.beginPath();
        c.moveTo(x(px-a-d),y(pz-b-e));c.lineTo(x(px+a-d),y(pz+b-e));
        c.lineTo(x(px+a+d),y(pz+b+e));c.lineTo(x(px-a+d),y(pz-b+e));c.closePath();
        if(!grouped){
            c.fillStyle=fill;c.fill();
            if(tx.scale>.55)stroke("#ffffff",.8);
        }
    }
    const parcels=tx.scale<.13?["#dde3e9","#f4e3b9","#e5dde6","#d5deef"]:["#e6e9ee","#f9edcf","#ece6eb","#e2e7f5"];
    if(pass!=="overlay"&&s.layers?.buildings!==false&&s.lots?.length){
        if(tx.scale>.55){
            for(const q of s.lots)parcel(q[0],q[1],q[2],q[3],q[4],q[5],parcels[q[6]]||parcels[0],true);
        }else for(let k=0;k<4;k++){
            let count=0;
            c.fillStyle=parcels[k];c.beginPath();
            for(const q of s.lots)if(q[6]===k){
                parcel(q[0],q[1],q[2],q[3],q[4],q[5],null,true,true);
                if(++count===768){c.fill();c.beginPath();count=0;}
            }
            if(count)c.fill();
        }
    }
    const tints={park:"#b8edcf",hospital:"#fadce1",school:"#eee9da",shop:"#ffedca",airport:"#e4e8fa"};
    if(pass!=="overlay")for(const p of s.places||[]){
        if(!p.lot || (p.kind!=="park"&&s.layers?.buildings===false))continue;
        parcel(p.x,p.z,...p.lot,tints[p.kind]||"#e5e7f0",false);
    }
    if(pass!=="overlay")paintWater(c,coast,x,y);
    c.lineJoin="round"; c.lineCap="round";
    function curve(v,i=0) {
        const ax=x(v[i]),ay=y(v[i+1]),bx=x(v[i+2]),by=y(v[i+3]),
            cx=x(v[i+4]),cy=y(v[i+5]),dx=x(v[i+6]),dy=y(v[i+7]);
        if(Math.max(ax,bx,cx,dx)<-6||Math.min(ax,bx,cx,dx)>w+6||
            Math.max(ay,by,cy,dy)<-6||Math.min(ay,by,cy,dy)>h+6)return;
        c.moveTo(ax,ay);
        c.bezierCurveTo(bx,by,cx,cy,dx,dy);
    }
    function stroke(col, width) { c.strokeStyle=col; c.lineWidth=width; c.stroke(); }
    const detail=limit(tx.scale*10,0,3);
    const zoom=limit(Math.sqrt(tx.scale)*2.1,.34,3.4);
    const streets=[[],[],[],[],[],[]];
    if(pass!=="overlay")for(const r of s.roads||[])(streets[r[8]]||streets[0]).push(r);
    const wideScale=limit(tx.scale/.087,.32,1);
    for(const weight of [5,3,0,1,2,4]){
        if(!streets[weight].length)continue;
        c.beginPath();
        for(const road of streets[weight])curve(road);
        if(weight===5){
            stroke("#c3d5cd",(.7+zoom*.54)*Math.max(.56,wideScale));
        }else if(weight===3){
            stroke("#a2abbc",(.8+zoom*1.3)*Math.max(.65,wideScale));
            if(detail>.55)stroke("#fafaff",.20+zoom*.7);
        }else{
            const main=weight>=2,highway=weight===4;
            const schematic=(highway?2.2:main?1.55:weight===1?.95:.45)+zoom*(main?3.5:weight===1?2.4:1.65);
            const width=Math.max(schematic*Math.max(wideScale,main?.56:.32),Math.min(38,tx.scale*(highway?12:main?16:weight===1?10:6)));
            stroke(highway?"#798db8":main?"#a3b6d1":tx.scale<.15?"#b8c9d9":"#d0dce7",width+(highway?1.55:1.05)*wideScale);
            stroke(highway?"#b3c5e8":main?"#d6e1ee":tx.scale>.095?"#ffffff":"#cbd9e5",width);
        }
    }
    if(pass==="base"){c.restore();return;}
    function traffic(parts,roads,onRoute=false){
        if(!s.traffic||!parts?.length||!roads?.length)return;
        const groups=trafficGeometry(parts,roads,onRoute);
        const palette=s.trafficLayer===2?volumeInk:flowInk;
        // Draw smaller streets first. Progressively reveal collectors and
        // local streets as the pixels per metre increase, independent of DPI.
        for(let key=0;key<groups.length;key++){
            const curves=groups[key];
            if(!curves)continue;
            const level=key>>4,load=(key>>2)&3,band=key&3;
            const opacity=onRoute||level===2?1:level===1?
                limit((tx.scale-.047)/.035,0,1):limit((tx.scale-.13)/.065,0,1);
            if(!opacity)continue;
            c.beginPath();
            for(const road of curves)curve(road);
            const thickness=(level===2?1.25:level===1?.9:.68)+detail*(level===2?.6:.43);
            c.globalAlpha=onRoute?1:opacity*(level===2?.96:level===1?.9:.82);
            const col=onRoute&&s.trafficLayer!==2?selection[band-1]:palette[band];
            stroke(col,onRoute?(s.mode===1?3.6:4.6):thickness*(s.trafficLayer===3?.8+load*.28:1));
        }
        c.globalAlpha=1;
    }
    if(s.layers?.nearby!==false)traffic(s.trafficParts,s.roads);
    paintRails(c,s.rail,!!s.routes.length);
    // A pin or transfer sometimes sits in a tight bend. A short leader
    // connects a displaced name to its own stop, below the route strokes.
    for(const label of labels){
        if(!label.anchor)continue;
        const [a,b]=label.anchor;
        const left=limit(a,label.left+4,label.left+label.width-4);
        const top=limit(b,label.top+3,label.top+17);
        if(Math.hypot(a-left,b-top)<15)continue;
        c.beginPath();c.moveTo(a,b);c.lineTo(left,top);
        stroke("#ffffff",2.8);
        stroke(label.line?lineColor(label.line):label.style==="end"?"#c15c52":label.style==="start"?"#4a5a6e":"#5684b2",1.15);
    }
    if(tx.scale>=stationNameScale)paintStations(c,s.stations);
    function route(r,chosen) {
        if(chosen && r.transit){
            for(const stage of r.transit.legs) {
                if(stage.kind==="walk"){
                    let carry=0;
                    for(let k=stage.first;k<=stage.last;k++){
                        const l=r.lines[k];
                        if(!l)continue;
                        let px=x(l[1]),py=y(l[2]);
                        for(let j=1;j<=14;j++){
                            const t=j/14,u=1-t;
                            const get=i=>u*u*u*l[i]+3*t*u*u*l[i+2]+3*t*t*u*l[i+4]+t*t*t*l[i+6];
                            const qx=x(get(1)),qy=y(get(2)),len=Math.hypot(qx-px,qy-py);
                            if(len>0)for(;carry<len;carry+=7){
                                const cx=px+(qx-px)*carry/len,cy=py+(qy-py)*carry/len;
                                if(cx>=-4&&cy>=-4&&cx<w+4&&cy<h+4)circle(cx,cy,2.4,blue,light);
                            }
                            carry-=len;px=qx;py=qy;
                        }
                    }
                } else {
                    c.beginPath();
                    for(let k=stage.first;k<=stage.last;k++)if(r.lines[k])curve(r.lines[k],1);
                    stroke("#344558",8);stroke(lineColor(stage.line),5.5);
                }
            }
            traffic(r.trafficParts,r.lines,true);
            const occupied=new Set();
            // Give board, transfer, alight and selected stops priority.
            for(let pass=0;pass<2;pass++)for(const stage of r.transit.legs)if(stage.stops) {
                stage.stops.forEach((p,i)=>{
                    const important=i===0||i===stage.stops.length-1||s.focusedStop===p.id;
                    if(important!==(pass===0))return;
                    const px=x(p.x),py=y(p.z);
                    if(px< -10||px>w+10||py< -10||py>h+10)return;
                    const key=Math.round(py/10)*4096+Math.round(px/10);
                    if(!important&&occupied.has(key))return;
                    occupied.add(key);
                    if(s.focusedStop===p.id)circle(px,py,11,"#b8d5ff",blue);
                    circle(px,py,important?5:(h<220?2.5:3.2),light,"#324456");
                    if(important)circle(px,py,2.4,lineColor(stage.line));
                });
            }
            return;
        }
        c.beginPath();
        for(const seg of r.lines) curve(seg,1);
        stroke(chosen?"#1846a4":"#808d9e",chosen?7:5.6);
        if(!chosen) {stroke("#bfccdf",3.75);return;}
        for(let style=0;style<=4;style++) {
            c.beginPath();
            for(const seg of r.lines) if(seg[0]===style) curve(seg,1);
            stroke(selection[!s.traffic && (style===1 || style===2)?0:style],4.6);
        }
        traffic(r.trafficParts,r.lines,true);
    }
    s.routes.forEach((r,i)=>{if(i!==s.choice)route(r,false);});
    const picked=s.routes[s.choice];
    if(picked)route(picked,true);
    if(tx.scale<stationNameScale)paintStations(c,s.stations);
    function circle(px,py,r,fill,outline) {
        c.beginPath(); c.arc(px,py,r,0,2*Math.PI); c.fillStyle=fill; c.fill();
        if(outline)stroke(outline,2);
    }
    if(s.network){c.restore();return;}
    const [origin,end]=mapEnds(s,picked);
    function frontage(pin,road){
        if(!pin||!road)return;
        const px=x(pin[0]),py=y(pin[1]),dx=x(road[0])-px,dy=y(road[1])-py;
        const n=Math.min(52,Math.floor(Math.hypot(dx,dy)/6));
        if(n<2)return;
        for(let i=1;i<n;i++)circle(px+dx*i/n,py+dy*i/n,1.7,"#40586e");
        circle(px+dx,py+dy,3,light,"#40586e");
    }
    if(s.originKind)frontage(origin,picked?.start);
    if(s.destinationKind)frontage(end,picked?.end);
    if(origin)circle(x(origin[0]),y(origin[1]),5,light,"#354054");
    if(!end){c.restore();return;}
    const px=x(end[0]),py=y(end[1]);
    c.beginPath(); c.moveTo(px,py); c.lineTo(px-7,py-11); c.lineTo(px+7,py-11);c.closePath();
    c.fillStyle="#dc3829";c.fill();
    circle(px,py-14,8,"#dc3829"); circle(px,py-14,3,"#94221a");
    if(progress) circle(x(progress[0]),y(progress[1]),6,blue,light);
    c.restore();
}

function chooseAt(routes,tx,mx,my) {
    if(!tx) return -1;
    let closest=13*13, choice=-1;
    routes.forEach((r,index)=>{
        for(const s of r.lines) {
            let ax=tx.x(s[1]), ay=tx.y(s[2]);
            for(let j=1;j<=10;j++) {
                const t=j/10,k=1-t;
                const val=i=>k*k*k*s[i]+3*t*k*k*s[i+2]+3*t*t*k*s[i+4]+t*t*t*s[i+6];
                const bx=tx.x(val(1)),by=tx.y(val(2)),dx=bx-ax,dy=by-ay;
                const f=Math.max(0,Math.min(1,((mx-ax)*dx+(my-ay)*dy)/(dx*dx+dy*dy+.00001)));
                const d=(mx-ax-f*dx)**2+(my-ay-f*dy)**2;
                if(d<closest){closest=d;choice=index;}
                ax=bx; ay=by;
            }
        }
    });
    return choice;
}

function mapScale(scale) {
    const max=96/scale;
    const unit=10**Math.floor(Math.log10(max));
    const metres=(max>=5*unit?5:max>=2.5*unit?2.5:max>=2*unit?2:1)*unit;
    return {width:metres*scale,text:distanceText(metres)};
}

const mapSymbols={
    park:["park","#11855d"],hospital:["hospital","#cb4358"],
    airport:["Airplane","#176dcc"],school:["school","#62788c"],landmark:["landmark","#874bc4"],
    shop:["shop","#087abf"],police:["police","#2769bc"],fire:["fire","#c45e32"],
    post:["post","#586d9c"],parking:["parking","#5373a7"]
};
function mapTextWidth(name){
    return Array.from(name).reduce((n,c)=>n+(c.charCodeAt(0)>255?13.5:/[ijlt .·1]/.test(c)?4.8:/[A-ZMW]/.test(c)?9:7.3),0);
}
const nearbyOffsets=[[0,-23],[0,7],[12,-10],[-12,-10]];
// Keep the name over the street segment it describes. Sliding an entire
// name to one side can put a waterfront street out over the bay.
const streetOffsets=[[0,-10],[0,-23],[0,7]];
const stopOffsets=[[0,-31],[0,14],[19,-10],[-19,-10],[0,-52],[-19,-33],[19,-33],[-19,9],[19,9],
    [36,-10],[-36,-10],[36,9],[-36,9],[48,-24],[-48,-24],[55,-10],[-55,-10]];
// A second route can run parallel to a pin just inside the label's width.
// Only reach across that route if the nearer positions are all blocked.
const pinOffsets=stopOffsets.slice();
for(const gap of [28,42])pinOffsets.push([19,gap],[-19,gap],[19,-gap-20],[-19,-gap-20]);
for(const gap of [72,91,110,129])pinOffsets.push([gap,-10],[-gap,-10],[gap,12],[-gap,12],[gap,-32],[-gap,-32]);
for(const gap of [55,62,72,84,91])pinOffsets.push([gap,18],[-gap,18],[gap,-22],[-gap,-22]);

// Lay out English or custom street names without depending on a Canvas
// font. Cohtml draws the actual text using the game's own UI typeface.
function mapLabels(s,tx,w,h,big=w>500) {
    const picked=s.routes[s.choice],out=[],seen=new Set();
    const maxLabels=limit(Math.round(w*h/(big?12700:14500)),big?10:5,big?56:14);
    const reserved=[[0,0,s.layers?.terrain&&(!s.relief||s.layers.contours)?188:56,45],[w-47,0,w,big?123:47],[w-(big?132:118),h-41,w,h],
        [0,h-46,trafficKey(s,w,big)?(w>=640&&s.trafficLayer===3?448:296):big?108:146,h]];
    const focus=s.rail?.focus;
    if(focus?.length)reserved.push([45,0,Math.min(w-45,400),47]);
    const tracks=[];
    // Look up route samples in screen space. A label only needs to test
    // the few blocks that overlap its bounds, even with many alternatives.
    const columns=Math.floor(w/42)+1,rows=Math.floor(h/42)+1;
    const blocks=new Array(columns*rows),markers=new Array(columns*rows);
    function near(left,top,right,bottom,visit,grid=blocks){
        const leftCell=Math.max(0,Math.floor(left/42)),rightCell=Math.min(columns-1,Math.floor(right/42));
        const last=Math.min(rows-1,Math.floor(bottom/42));
        for(let j=Math.max(0,Math.floor(top/42));j<=last;j++)for(let i=leftCell;i<=rightCell;i++){
            const list=grid[j*columns+i];
            if(!list)continue;
            for(const p of list)if(visit(p))return true;
        }
        return false;
    }
    function coversStation(rect,gap){
        const [l,t,r,b]=rect,pad=gap+11;
        return near(l-pad,t-pad,r+pad,b+pad,m=>{
            const d=m.size+1+gap;
            return m.x+d>l&&m.x-d<r&&m.y+d>t&&m.y-d<b;
        },markers);
    }
    const [origin,destination]=mapEnds(s,picked);
    for(const pin of [origin,destination]) {
        if(!pin)continue;
        const x=tx.x(pin[0]), y=tx.y(pin[1]);
        reserved.push([x-13,y-26,x+13,y+10]);
    }
    for(const route of s.routes) {
        const trace=[];
        for(const l of route.lines) {
            const ax=tx.x(l[1]),ay=tx.y(l[2]),dx=tx.x(l[7]),dy=tx.y(l[8]);
            if((ax<0&&dx<0&&tx.x(l[3])<0&&tx.x(l[5])<0)||(ax>w&&dx>w&&tx.x(l[3])>w&&tx.x(l[5])>w)||
               (ay<0&&dy<0&&tx.y(l[4])<0&&tx.y(l[6])<0)||(ay>h&&dy>h&&tx.y(l[4])>h&&tx.y(l[6])>h))continue;
            const len=Math.hypot(dx-ax,dy-ay);
            const n=limit(Math.ceil(len/(big?8:7)),1,42);
            for(let k=0;k<n;k++){
                const t=k/n,u=1-t;
                const get=i=>u*u*u*l[i]+3*t*u*u*l[i+2]+3*t*t*u*l[i+4]+t*t*t*l[i+6];
                const a=tx.x(get(1)),b=tx.y(get(2));
                if(a<0||a>w||b<0||b>h)continue;
                const prev=trace[trace.length-1];
                if(!prev||Math.abs(prev[0]-a)+Math.abs(prev[1]-b)>4){
                    const point=[a,b,tracks.length];trace.push(point);
                    const cell=Math.floor(b/42)*columns+Math.floor(a/42);
                    if(!blocks[cell])blocks[cell]=[];
                    blocks[cell].push(point);
                }
            }
        }
        tracks.push(trace);
    }
    // Put times on separated parts of the alternatives. When two routes
    // share a street the cards remain unambiguous even at low zoom.
    if(big && s.mode!==4 && !s.network) for(let j=0;j<tracks.length && out.length<5;j++){
        const index=(s.choice+j)%tracks.length,trace=tracks[index];
        const text=timeText(s.routes[index].seconds);
        const width=Math.max(73,text.length*8.6+16),half=width/2;
        let best=null,score=-Infinity;
        for(let k=0;k<trace.length;k+=Math.max(1,Math.floor(trace.length/80))) {
            const [x,y]=trace[k];
            if(x<half+6||x>w-half-6||y<42||y>h-5)continue;
            const rect=[x-half,y-37,x+half,y-5];
            if(reserved.some(r=>rect[0]<r[2]+5&&rect[2]>r[0]-5&&rect[1]<r[3]+6&&rect[3]>r[1]-6))continue;
            let apart=72,overlap=0;
            const reach=Math.max(72,half+2);
            near(x-reach,y-72,x+reach,y+72,point=>{
                const dx=Math.abs(x-point[0]),dy=y-point[1];
                if(point[2]!==index)apart=Math.min(apart,dx+Math.abs(dy));
                if(dx<half+2 && dy>8 && dy<38)overlap+=point[2]===index?1:3;
                return apart<12;
            });
            if(apart<12)continue;
            const value=apart-4*overlap-22*Math.abs(k/trace.length-.5);
            if(value>score){score=value;best=rect;}
        }
        if(!best)continue;
        reserved.push(best);
        out.push({text,left:best[0],top:best[1],width,index,style:"time"});
    }
    function place(label,x,z,style,site=null,marker=null) {
        if (!label || seen.has(label) || seen.size>=maxLabels) return;
        const pin=style==="start"||style==="end",important=pin||style==="chosen";
        const a=tx.x(x),b=tx.y(z);
        if(a<0 || a>w || b<0 || b>h)return;
        const pictogram=mapSymbols[style];
        const size=big?11:8;
        let symbol=null;
        if(pictogram){
            const rect=[a-size,b-size,a+size,b+size];
            if(rect[0]<3||rect[1]<3||rect[2]>w-3||rect[3]>h-3||
                coversStation(rect,3)||reserved.some(r=>rect[0]<r[2]+3&&rect[2]>r[0]-3&&rect[1]<r[3]+3&&rect[3]>r[1]-3) ||
                near(a-size-4,b-size-4,a+size+4,b+size+4,p=>Math.abs(p[0]-a)<size+4&&Math.abs(p[1]-b)<size+4))return;
            symbol={x:a,y:b,size,icon:pictogram[0],color:pictogram[1],rect};
        }
        const name=style==="district"?label.toUpperCase():label;
        const units=mapTextWidth(name);
        const width=Math.min(big?196:Math.min(151,w*.39),Math.ceil(units+16));
        let best=null,minimum=Infinity,angle=0;
        if(style==="street"&&big&&tx.scale>.075&&Math.abs(site?.angle||0)<66)angle=site?.angle||0;
        if(style==="contour")angle=site.angle;
        const radius=marker?marker.size:size;
        const offsets=symbol?[[size+4,-10],[-size-4,-10],[0,size+3],[0,-size-23]]:
            marker?[[radius+5,-10],[-radius-5,-10],[0,radius+5],[0,-radius-25],
            [radius+4,-radius-21],[-radius-4,-radius-21],[radius+4,radius+1],[-radius-4,radius+1],
            [0,-radius-38],[0,radius+18],[0,-radius-51],[0,radius+31]]:
            pin?pinOffsets:important?stopOffsets:style==="contour"?[[0,-10]]:style==="street"?streetOffsets:nearbyOffsets;
        const gap=marker?3:important||style==="near"?4:big?7:4;
        const rad=angle*Math.PI/180;
        const hx=angle?Math.abs(Math.cos(rad))*width/2+Math.abs(Math.sin(rad))*10:width/2;
        const hy=angle?Math.abs(Math.sin(rad))*width/2+Math.abs(Math.cos(rad))*10:10;
        for(let k=0;k<offsets.length;k++) {
            if(k===stopOffsets.length&&minimum<=5)break;
            const [dx,dy]=offsets[k];
            const left=Math.max(5,Math.min(w-width-5,a+dx-(dx>0?0:dx<0?width:width/2)));
            const top=b+dy,right=left+width,bottom=top+20;
            const rect=[left+width/2-hx,top+10-hy,left+width/2+hx,top+10+hy];
            if(rect[0]<3 || rect[1]<3 || rect[2]>w-3 || rect[3]>h-3 ||
                coversStation(rect,gap)||reserved.some(r=>rect[0]<r[2]+gap && rect[2]>r[0]-gap && rect[1]<r[3]+gap && rect[3]>r[1]-gap))continue;
            if(symbol && left<a+size+1&&right>a-size-1&&top<b+size+1&&bottom>b-size-1)continue;
            let penalty=Math.abs(left+width*.5-a)*.01+Math.abs(top+10-b)*.02;
            near(rect[0]-2,rect[1]-2,rect[2]+2,rect[3]+2,p=>{
                if(p[0]>rect[0]-2&&p[0]<rect[2]+2&&p[1]>rect[1]-2&&p[1]<rect[3]+2)
                    penalty+=marker&&p.length===2?1:3;
                return penalty>minimum||penalty>5;
            });
            if(penalty<minimum){best={rect,left,top};minimum=penalty;}
        }
        if(!best || minimum>5)return;
        if(style==="contour"&&(minimum>=3||Math.abs(best.left+width/2-a)>1))return;
        reserved.push(best.rect);
        if(symbol)reserved.push(symbol.rect);
        seen.add(label);
        out.push({text:name,left:best.left,top:best.top,width,style,angle,symbol,marker,site:style==="contour"?null:site,
            anchor:important||marker&&Math.abs(best.top+10-b)>25?[a,b]:null});
    }
    if(!s.network){
        if(destination)place(s.end,destination[0],destination[1],"end");
        if(origin)place(s.start,origin[0],origin[1],"start");
    }
    if (picked?.transit&&tx.scale>=stationNameScale) {
        const rides=picked.transit.legs.filter(stage=>stage.stops?.length);
        // Transfers deserve the limited space before stops next to the pins.
        const limit=big?Math.ceil(maxLabels*.53):3;
        for(let j=0;j+1<rides.length&&seen.size<limit;j++){
            const stops=rides[j].stops,p=stops[stops.length-1],q=rides[j+1].stops[0];
            place(p.name,p.x,p.z,"chosen");
            if(seen.size<limit)place(q.name,q.x,q.z,"chosen");
        }
        if(rides.length&&(big||s.network)){
            const last=rides[rides.length-1].stops;
            for(const p of [rides[0].stops[0],last[last.length-1]])
                if(seen.size<limit)place(p.name,p.x,p.z,"chosen");
        }
    } else if (big&&!picked?.transit) {
        for (let j=0;j<s.routes.length;j++) {
            const i=(s.choice+j)%s.routes.length,route=s.routes[i];
            const via=(route.labels||[]).find(label=>label.name===route.via);
            if(via)place(via.name,via.x,via.z,i===s.choice?"chosen":"other");
        }
    }
    // Route times and trip endpoints retain priority. All station symbols
    // remain visible even when there's no room for their names.
    const stops=s.stations||[];
    for(const m of stops){
        const cell=limit(Math.floor(m.y/42),0,rows-1)*columns+limit(Math.floor(m.x/42),0,columns-1);
        if(!markers[cell])markers[cell]=[];
        markers[cell].push(m);
    }
    const named=tx.scale<stationNameScale?[]:stops.slice().sort((a,b)=>Number(b.rail)-Number(a.rail)||
        b.services.length-a.services.length||Number(isRail(b.type))-Number(isRail(a.type))||
        Math.abs(a.x-w/2)+Math.abs(a.y-h/2)-Math.abs(b.x-w/2)-Math.abs(b.y-h/2));
    const budget=Math.ceil(maxLabels*(s.rail?.paths.size ? .85 : s.layers?.stops ? .62 : .28));
    function stationName(m){
        if(seen.size>=budget||m.size<3)return;
        const active=stopAt(picked,tx,m.x,m.y);
        if(active&&seen.has(active.name))return;
        const p=m.site;
        place(p.name,p.x,p.z,"platform",p,m);
    }
    if(s.rail){
        // Keep station names and street labels beside the tracks.
        for(const bundle of s.rail.bundles)for(const p of bundle.points){
            const cell=Math.floor(p[1]/42)*columns+Math.floor(p[0]/42);
            if(!blocks[cell])blocks[cell]=[];
            blocks[cell].push(p);
        }
        for(const m of named)if(m.rail&&m.services.length>1)stationName(m);
        // Put the badge on a visible section of its own line. Short branches
        // get first choice, so a long through-service can't take every slot.
        const badges=[];
        const lines=Array.from(s.rail.paths).sort((a,b)=>
            Number(!!focus?.includes(b[0]))-Number(!!focus?.includes(a[0]))||a[1].length-b[1].length);
        // Bound the placement work during a pan across a dense network.
        const samples=limit(Math.floor(640/Math.max(lines.length,1)),20,90);
        for(const [line,points] of lines){
            if(!points.length)continue;
            const text=serviceText(line),width=Math.min(big?190:125,Math.ceil(mapTextWidth(text))+34,w*.42);
            let best=null,min=Infinity;
            const side=width/2+22;
            for(const [dx,dy] of [[0,0],[0,-28],[0,28],[-side,0],[side,0]]){
                if(best&&(!best.anchor||dx<0))break;
                for(let i=0;i<points.length;i+=Math.ceil(points.length/samples)){
                    const [px,py]=points[i],x=px+dx,y=py+dy,left=x-width/2,top=y-10;
                    if(left<5||top<5||left+width>w-5||top+20>h-5)continue;
                    if(reserved.some(r=>left<r[2]+5&&left+width>r[0]-5&&top<r[3]+5&&top+20>r[1]-5))continue;
                    if(tracks.length&&near(left-5,top-5,left+width+5,top+25,p=>p.length>2&&Math.abs(p[0]-x)<width/2+4&&Math.abs(p[1]-y)<14))continue;
                    let cost=Math.abs(.5-i/points.length)+Math.hypot(x/w-.5,y/h-.5)*.4;
                    if(near(left-40,top-40,left+width+40,top+60,m=>{
                        const separation=Math.max(Math.abs(x-m.x)-width*.5,Math.abs(y-m.y)-10);
                        cost+=Math.max(0,40-separation)*.018;
                        return separation<m.size+6;
                    },markers))continue;
                    for(const b of badges)cost+=Math.max(0,180-Math.hypot(x-b[0],y-b[1]))*.017;
                    if(cost<min){best={text,style:"rail",left,top,width,line,anchor:dx||dy?[px,py]:null};min=cost;}
                }
            }
            if(!best)continue;
            badges.push([best.left+width*.5,best.top+10]);
            reserved.push([best.left,best.top,best.left+width,best.top+20]);
            out.push(best);
        }
    }
    for(const m of named){
        if(seen.size>=budget)break;
        stationName(m);
    }
    const places=s.places||[];
    function group(kind,cap){
        if(kind==="street"?s.layers?.streets===false:s.layers?.places===false)return;
        let count=0;
        for(const p of places)if(p.kind===kind){
            const before=out.length;
            place(p.name,p.x,p.z,kind,p);
            if(before!==out.length&&++count>=cap)break;
        }
    }
    group("district",big?5:1);
    group("airport",1);
    group("street",big?3:1);
    if(picked?.transit&&tx.scale>=stationNameScale){
        const target=Math.ceil(maxLabels*.78);
        for(const stage of picked.transit.legs)for(const p of stage.stops||[]){
            if(seen.size>=target)break;
            const station=stationAt(stops,tx.x(p.x),tx.y(p.z));
            if(station&&seen.has(station.site.name))continue;
            place(p.name,p.x,p.z,"near");
        }
    }else if(!picked?.transit)for(const p of picked?.labels||[])place(p.name,p.x,p.z,"near");
    if(big||!picked||tx.scale>.055){
        const cap=Math.max(1,Math.round(maxLabels*(s.rail?.paths.size ? .045 : .13)));
        group("hospital",cap);
        group("shop",cap);
        group("park",cap);
        group("school",cap);
        group("landmark",cap);
        if(tx.scale>(s.rail?.paths.size ? .35 : .13))for(const kind of ["post","fire","police","parking"])group(kind,cap);
    }
    if(big&&s.contours?.length){
        let count=0;
        for(const p of s.contours){
            const prior=out.length;
            place(p.name,p.x,p.z,"contour",p);
            if(out.length!==prior && ++count>=Math.max(1,Math.floor(maxLabels*.13)))break;
        }
    }
    group("street",maxLabels);
    return out;
}

export default function register(registry) {
    const React=window.React, api=window["cs2/api"];
    const {createElement:h,useState,useMemo,useRef,useEffect}=React;
    const gameLanguage=api.bindValue(group,"language","en-US");
    const model=api.bindValue(group,"state","{}");
    const cartography=api.bindValue(group,"cartography","{}");
    const mapDetail=api.bindValue(group,"mapDetail","{}");
    const mapBatch=api.bindValue(group,"mapBatch","{}");
    const mapRegion=api.bindValue(group,"mapRegion","{}");
    const railMap=api.bindValue(group,"railMap","{}");
    const mapPlace=api.bindValue(group,"mapPlace","{}");
    const terrain=api.bindValue(group,"terrain","{}");
    const nearbyTraffic=api.bindValue(group,"nearbyTraffic","{}");
    const motion=api.bindValue(group,"motion","{}");
    const directory=api.bindValue(group,"directory","{}");
    const conditions=api.bindValue(group,"conditions","[]");
    const departures=api.bindValue(group,"departures","{}");
    const lineMap=api.bindValue(group,"lineMap","{}");
    const fleet=api.bindValue(group,"fleet","{}");
    const send=(action,arg=0)=>api.trigger(group,"command",action,arg);
    const action=(k,n=0)=>()=>send(k,n);

    function Icon({name,size=21,color=ink}) {
        const ref=useRef(null);
        useEffect(()=>{
            if(!ref.current) return;
            const ctx=ref.current.getContext("2d");
            if(ctx) glyph(ctx,name,color);
        },[name,color]);
        return h("canvas",{className:"cd-icon",ref,width:64,height:64,"aria-hidden":true,
            style:{width:size+"rem",height:size+"rem"}});
    }
    const icon=(name,size=21,color=ink)=>h(Icon,{name,size,color});
    const button=(label,onClick,children,cls="",more={})=>h("button",{
        type:"button","aria-label":label,title:label,onClick,className:"cd-btn "+cls+(more.disabled?" cd-disabled":""),...more
    },children);
    const round=(name,label,fn)=>button(label,fn,icon(name,21),"cd-round");

    const afterLayout=React.useLayoutEffect||useEffect;
    // The game owns the top-left row, including spacing and HUD scaling.
    // Only pass the icon state across the two mounts. Keep the large route
    // binding, window state and input handlers in the main Game component.
    const gameUI=window["cs2/ui"];
    const toolbar=!!gameUI?.Button;
    let slot=null,launcher=null;
    function LauncherIcon({label,tip,active,parked,activate,fallback=false}){
        const props={"aria-label":label,"aria-pressed":active,type:"button"};
        const glyph=icon("directions-pin",28,active?"#10364e":light);
        const tool=toolbar?h(gameUI.Button,{...props,variant:"floating",focusKey:gameUI.FOCUS_DISABLED,
            selected:active,onSelect:activate,debugName:"City Directions",className:"cd-directions-toggle"},glyph):
            h("button",{...props,className:"cd-directions-toggle cd-plain-toggle"+(active?" selected":""),onClick:activate},glyph);
        const node=h("div",{className:"cd-directions-slot"+(fallback?" cd-fallback-slot":""),
            title:gameUI?.Tooltip?undefined:tip},tool,parked?h("div",{className:"cd-trip-dot","aria-hidden":true}):null);
        return gameUI?.Tooltip?h(gameUI.Tooltip,{tooltip:tip,direction:"down"},node):node;
    }
    function ToolbarSlot(){
        const [view,setView]=useState(null);
        afterLayout(()=>{
            slot=setView;
            if(launcher){launcher.host(true);setView(launcher.view);}
            return ()=>{
                if(slot!==setView)return;
                slot=null;
                if(launcher)launcher.host(false);
            };
        },[]);
        return view?h(LauncherIcon,view):null;
    }
    function Launcher({activate,active=false,parked=false,eta="",label}){
        const [hosted,host]=useState(!!slot);
        const click=useRef(activate);
        click.current=activate;
        const tip="City Directions"+(eta?" · "+eta:"")+(active?" · "+label:"");
        const view=useMemo(()=>({activate:()=>click.current(),active,parked,tip,label}),[active,parked,tip,label]);
        afterLayout(()=>{
            if(!toolbar)return;
            launcher={host,view};
            if(slot)slot(view);
            host(!!slot);
        },[view]);
        afterLayout(()=>()=>{
            if(launcher?.host===host){launcher=null;if(slot)slot(null);}
        },[]);
        return hosted?null:h(LauncherIcon,{...view,fallback:true});
    }
    if(toolbar)registry.append("GameTopLeft",ToolbarSlot);
    let remembered=savedWindows();
    function useWindows(open,kind,transit) {
        const root=useRef(null),ruler=useRef(null),drag=useRef(null);
        const [screen,setScreen]=useState({w:1920,h:1080,unit:1});
        const [prefs,update]=useState(remembered),latest=useRef(prefs);
        const [moving,grab]=useState("");
        const [front,raise]=useState("map");
        const anchor=useRef(null),screenRef=useRef(screen);
        const guide=kind==="guide";
        const defaults={x:guide?prefs.panel?.x??32:32,y:guide?prefs.panel?.y??68:transit?68:86,
            w:guide?transit?448:373:transit?448:394,h:guide?194:238,
            minW:guide?330:transit?356:340,minH:guide?194:238};
        const box=windowBox(prefs[kind],screen,defaults),side=anchor.current||sideMap(screen,box);
        const map=windowBox(prefs.map,screen,side);
        function checkScreen() {
            if(!root.current||!ruler.current)return;
            const unit=ruler.current.getBoundingClientRect().width/100,rect=root.current.getBoundingClientRect();
            if(!(unit>0&&rect.width>=320&&rect.height>=200))return;
            const w=Math.round(rect.width/unit),h=Math.round(rect.height/unit);
            if(!Number.isFinite(w+h)||w<320||h<200)return;
            const previous=screenRef.current;
            if(Math.abs(w-previous.w)>1||Math.abs(h-previous.h)>1||Math.abs(unit-previous.unit)>.002){
                screenRef.current={w,h,unit};
                setScreen(screenRef.current);
            }
        }
        afterLayout(()=>{
            checkScreen();
            // A thumbnail pass can switch render targets for a single frame.
            // Keep the live desktop layout until the new size is stable.
            let timer;
            const resize=()=>{
                clearTimeout(timer);
                timer=setTimeout(()=>{if(drag.current)resize();else checkScreen();},120);
            };
            if(window.addEventListener)window.addEventListener("resize",resize);
            const observer=window.ResizeObserver?new window.ResizeObserver(resize):null;
            if(observer&&ruler.current)observer.observe(ruler.current);
            if(observer&&root.current)observer.observe(root.current);
            return ()=>{
                clearTimeout(timer);
                if(window.removeEventListener)window.removeEventListener("resize",resize);
                if(observer)observer.disconnect();
            };
        },[]);
        useEffect(()=>()=>{if(drag.current)drag.current.end();},[open,kind]);
        function save() {
            remembered=latest.current;
            try{window.localStorage.setItem(windowKey,JSON.stringify(remembered));}catch(_){}
        }
        function reset(key) {
            const next={...latest.current};
            if(key==="map")anchor.current=null;
            delete next[key];
            update(next);latest.current=next;save();
        }
        function track(e,action,move,done,unit=screen.unit) {
            if(e.button>0||drag.current)return;
            e.preventDefault();e.stopPropagation();
            const x=e.clientX,y=e.clientY;
            let changed=false,lastX=0,lastY=0,pending=false,ticket;
            const flush=()=>{
                if(!pending)return;
                pending=false;
                move(lastX,lastY);
            };
            const motion=ev=>{
                if(drag.current?.motion!==motion)return;
                const dx=(ev.clientX-x)/unit,dy=(ev.clientY-y)/unit;
                if(!Number.isFinite(dx+dy)||(!changed&&Math.abs(dx)+Math.abs(dy)<2))return;
                if(dx===lastX&&dy===lastY)return;
                lastX=dx;lastY=dy;
                changed=true;
                if(pending)return;
                pending=true;
                if(window.requestAnimationFrame)ticket=window.requestAnimationFrame(flush);
                else flush();
            };
            const end=ev=>{
                if(drag.current?.end!==end)return;
                // On slow frames the release may carry the only (or last)
                // new coordinates. A focus change carries no position.
                if(ev?.type==="mouseup")motion(ev);
                drag.current=null;
                if(pending){
                    if(ticket!=null&&window.cancelAnimationFrame)window.cancelAnimationFrame(ticket);
                    flush();
                }
                if(window.removeEventListener){
                    window.removeEventListener("mousemove",motion,true);
                    window.removeEventListener("mouseup",end,true);
                    window.removeEventListener("blur",end);
                }
                grab("");
                if(changed&&done)done();
            };
            drag.current={motion,end};grab(action);
            // Mouse events are supported in both the game and the offline
            // test host. Keep tracking when the cursor outruns a small handle.
            if(window.addEventListener){
                window.addEventListener("mousemove",motion,true);
                window.addEventListener("mouseup",end,true);
                window.addEventListener("blur",end);
            }
        }
        function controls(key,rect,standard) {
            function start(action,e) {
                for(let node=e.target;node&&node!==e.currentTarget;node=node.parentNode)
                    if(/^(button|input)$/i.test(node.tagName))return;
                raise(key);
                // Read the actual box once per gesture, including automatic
                // height. All later positions are relative to this origin.
                checkScreen();
                const desktop=screenRef.current;
                const actual=e.currentTarget.parentNode.getBoundingClientRect();
                const initial={...rect,h:Math.round(actual.height/desktop.unit),w:Math.round(actual.width/desktop.unit)};
                track(e,action,(dx,dy)=>{
                    const item=windowChange(action,prefs[key],initial,desktop,standard,dx,dy);
                    const next={...prefs,[key]:item};
                    latest.current=next;update(next);
                },save,desktop.unit);
            }
            const name=L(key==="map"?"overview":key==="guide"?"preview":"directions");
            const header={onMouseDown:e=>start("move",e),title:L("Drag to move {0}",name)};
            const resetButton=prefs[key]?button(L("Reset {0} window",name),()=>reset(key),
                icon("restore",18,key==="guide"?light:ink),"cd-round cd-restore"):null;
            const grips=["e","s","se"].map(dir=>h("div",{key:dir,role:"button",
                className:"cd-size cd-size-"+dir,onMouseDown:e=>start(dir,e),
                "aria-label":L(dir==="e"?"Resize {0} width":dir==="s"?"Resize {0} height":"Resize {0} window",name),
                title:L("Drag to resize {0}",name)},dir==="se"?icon("resize",17,"#617d99"):null));
            return {header,resetButton,grips,style:{left:rem(rect.x),top:rem(rect.y),width:rem(rect.w),
                zIndex:front===key?3:2},activate:e=>{if(front!==key&&(e.target===e.currentTarget||e.target.tagName==="CANVAS"))raise(key);}};
        }
        const frame=controls(kind,box,defaults),atlas=controls("map",map,side);
        const showMap=()=>raise("map");
        const fixed=prefs[kind]?.h!=null;
        // Leave space for the game toolbar below an auto-sized panel.
        const bottom=fixed || prefs[kind]?.y!=null?inset:Math.max(inset,screen.h*.055);
        const maxHeight=screen.h-box.y-bottom;
        const overlap=map.x<box.x+box.w&&box.x<map.x+map.w&&map.y<box.y+(fixed?box.h:maxHeight)&&box.y<map.y+map.h;
        const reveal=front!=="map"&&overlap?round("overview",L("Bring overview to front"),showMap):null;
        frame.style.maxHeight=rem(maxHeight);
        if(fixed)frame.style.height=rem(box.h);
        const rememberMap=visible=>{anchor.current=visible?side:null;};
        const wrap=(content,popout=null)=>h("div",{className:"cd-root cd-lang-"+locale,lang:locale,ref:root},
            h("div",{className:"cd-measure",ref:ruler}),content,popout,
            moving?h("div",{className:"cd-capture cd-active-"+moving,
                onMouseUp:e=>drag.current?.end(e),onMouseMove:e=>drag.current?.motion(e)}):null);
        return {frame,atlas,box,map,screen,track,fixed,maxHeight,wrap,kind,showMap,reveal,rememberMap,
            inline:{width:box.w-(guide?12:32),height:164,stretch:fixed,panelHeight:box.h,unit:screen.unit}};
    }

    function Panel({ui,header,content,footer=null,cls="",page,positions}) {
        const outer=useRef(null),viewport=useRef(null),body=useRef(null),rail=useRef(null),thumb=useRef(null);
        const offset=useRef(positions?.current[page]||0),previous=useRef(page);
        const limits=useRef({available:0,overflow:0,length:0,travel:1});
        const {frame,fixed,screen}=ui;
        // Flex layout owns the frame and the viewport. A measurement may only
        // position the content and the absolute scrollbar, never size a parent
        // or schedule a React render. Cohtml may round fractional rem values
        // differently on consecutive passes (especially during save thumbnails).
        function place(value){
            if(!body.current||!thumb.current)return;
            const {overflow,travel}=limits.current;
            const pos=limit(value,0,overflow);
            offset.current=pos;
            if(positions)positions.current[page]=pos;
            body.current.style.top=rem(-pos);
            thumb.current.style.top=rem(overflow?pos/overflow*travel:0);
            thumb.current.setAttribute("aria-valuenow",Math.round(pos));
        }
        function sync(){
            if(!viewport.current||!body.current||!rail.current||!thumb.current)return;
            const available=viewport.current.getBoundingClientRect().height/screen.unit;
            const full=body.current.getBoundingClientRect().height/screen.unit;
            if(!(available>0&&full>0))return;
            const overflow=full>available+1.8?full-available:0;
            const length=limit(available*available/full,Math.min(26,available),available);
            limits.current={available,overflow,length,travel:Math.max(1,available-length)};
            rail.current.style.display=overflow?"flex":"none";
            rail.current.style.height=rem(available);
            thumb.current.style.height=rem(length);
            thumb.current.setAttribute("aria-valuemax",Math.round(overflow));
            place(offset.current);
        }
        afterLayout(()=>{
            if(previous.current!==page){
                previous.current=page;
                offset.current=positions?.current[page]||0;
            }
            sync();
        });
        // Native listeners consume scrolling before the city camera gets it.
        afterLayout(()=>{
            const node=outer.current;
            if(!node||!window.addEventListener)return;
            function wheel(e) {
                if(!e.deltaY)return;
                e.stopPropagation();e.preventDefault();
                const delta=e.deltaMode===1?e.deltaY*34:e.deltaMode===2?e.deltaY*limits.current.available:e.deltaY/screen.unit;
                place(offset.current+delta);
            }
            node.addEventListener("wheel",wheel);
            const observer=window.ResizeObserver?new window.ResizeObserver(sync):null;
            if(observer&&body.current&&viewport.current){
                observer.observe(body.current);
                observer.observe(viewport.current);
            }
            return ()=>{
                node.removeEventListener("wheel",wheel);
                if(observer)observer.disconnect();
            };
        },[page,screen.unit]);
        const guide=ui.kind==="guide";
        return h("div",{ref:outer,className:(guide?"cd-guide":"cd-panel")+cls+(fixed?" cd-locked":""),style:frame.style,
            onMouseDown:frame.activate},header,
            h("div",{className:"cd-scroll-area"},
              h("div",{ref:viewport,className:"cd-viewport"},
                  h("div",{ref:body,className:"cd-body"},content)),
              h("div",{ref:rail,className:"cd-scroll-rail",onMouseDown:e=>{
                    if(e.target!==e.currentTarget)return;
                    e.stopPropagation();e.preventDefault();
                    const y=(e.clientY-e.currentTarget.getBoundingClientRect().top)/screen.unit;
                    const {length,overflow,travel}=limits.current;
                    place((y-length/2)*overflow/travel);
                }},
                h("div",{ref:thumb,className:"cd-scroll-thumb",title:L("Scroll directions"),role:"scrollbar",
                    "aria-valuemin":0,onMouseDown:e=>{
                        const start=offset.current,{overflow,travel}=limits.current;
                        ui.track(e,"scroll",(_,dy)=>place(start+dy*overflow/travel));
                    }}))),
            footer,frame.grips);
    }

    function TrafficPicker({s}) {
        const layer=s.trafficLayer??(s.traffic?1:0);
        const help=[L("Hide traffic"),L("Show traffic flow"),L("Show traffic volume"),L("Flow colours and volume by line width")];
        return h("div",{className:"cd-traffic",role:"group","aria-label":L("Traffic overlay")},
            h("span",null,L("Traffic")),
            [L("Off"),L("Flow"),L("Volume"),L("Both")].map((name,i)=>button(help[i],action("traffic",i),name,
                "cd-zoom-choice"+(layer===i?" cd-on":""),{key:i,"aria-pressed":layer===i})));
    }
    const layerOptions=[["terrain","Terrain","terrain"],["contours","Contour lines","contour"],
        ["places","Places","landmark"],["streets","Street names","overview"],
        ["buildings","Building lots","restore"],["railways","Railways","railways"],
        ["stops","Transit stops","Transit"],["nearby","Nearby traffic","traffic"]];
    let layerPrefs={terrain:false,contours:false,places:true,streets:true,buildings:true,railways:false,railMask:7,stops:false,nearby:true};
    let lastRailFocus=null;
    let lastViewport=null,nextViewport=0,geometry=null;

    // Each page is acknowledged by the next request, so the game cannot
    // flood its UI with an entire city in one binding update. Keep the
    // current page across inline/expanded remounts. Ignore old replies.
    function useGeometry(state){
        const raw=api.useValue(mapDetail),page=api.useValue(mapBatch);
        const [,redraw]=useState(0);
        const data=useMemo(()=>{
            if(!state.mapVersion)return null;
            if(geometry&&geometry.raw===raw&&geometry.version===state.mapVersion)return geometry.data;
            const d=read(raw);
            if(d.mapVersion!==state.mapVersion||!d.roads)return null;
            d.part=d.painted=0;d.lots=d.lots||[];d.drawn=Date.now();
            d.regions=[];d.active=d.id;d.watching=!!d.browseTraffic;
            indexGeometry(d,d.roads,d.lots);
            if(d.reusable&&d.more&&geometry?.version===d.mapVersion){
                d.backup=geometry.data.backup||geometry.data;
            }
            geometry={raw,version:state.mapVersion,data:d};
            return d;
        },[state.mapVersion,raw]);
        useEffect(()=>{
            if(!data?.more||state.busy)return;
            const item=read(page);
            if(item.id===data.id&&item.mapVersion===data.mapVersion&&item.part===data.part+1){
                data.roads.push(...item.roads);
                data.lots.push(...item.lots);
                indexGeometry(data,item.roads,item.lots);
                if(!item.more)data.backup=null;
                data.part=item.part;
                data.more=item.more;
                if(!data.more||Date.now()-data.drawn>450){
                    // The binding itself re-renders on every reply. Change
                    // the canvas revision only when a repaint is actually due.
                    data.drawn=Date.now();data.painted=data.part;redraw(n=>n+1);
                }
            }
            if(data.more)api.trigger(group,"mapPage",JSON.stringify([data.mapVersion,data.id,data.part+1]));
        },[data,page,state.busy]);
        return data;
    }

    // Local labels never replace the current streets, parcel index or live
    // traffic references. Keep a small set of areas to support backtracking.
    function useRegion(state,detail,tx,w,h,layers,browse){
        const raw=api.useValue(mapRegion);
        const last=useRef("");
        const options=useMemo(()=>{
            if(!detail?.reusable)return detail;
            const r=read(raw);
            if(r.mapVersion===state.mapVersion&&r.detailId===detail.id&&r.area&&r.scale>0&&
                !detail.regions.some(a=>a.id===r.id)){
                detail.regions.unshift(r);
                if(detail.regions.length>6)detail.regions.pop();
            }
            return detail;
        },[detail,raw,state.mapVersion]);
        const {item,ready}=selectRegion(options,tx,w,h,layers.stops);
        const traffic=browse&&layers.nearby;
        useEffect(()=>{
            if(!detail?.reusable||!tx||state.busy||state.loadingMore||
                viewRequest(tx,w,h,detail,layers.stops,layers.buildings,traffic))return;
            let id,cx,cz,hw,hh,scale=tx.scale,flags=(layers.stops?1:0)|(traffic?4:0);
            if(ready){
                last.current="";
                if(detail.watching===traffic && (detail.active===item.id||!detail.localTraffic||
                    !(browse?traffic:state.traffic)))return;
                // A cached zoom can still change the live traffic area.
                // Send only the new bounds.
                const a=item.area;
                cx=(a[0]+a[2])*.5;cz=(a[1]+a[3])*.5;
                hw=(a[2]-a[0])*.5;hh=(a[3]-a[1])*.5;
                id=item.id;flags|=8;
            }else{
                [cx,cz]=tx.world(w*.5,h*.5);
                hw=w*.72/tx.scale;hh=h*.72/tx.scale;
            }
            const stamp=[detail.id,cx,cz,hw,hh,scale,flags].join("/");
            if(last.current===stamp)return;
            const timer=setTimeout(()=>{
                last.current=stamp;
                if(!id){
                    do{id=nextViewport=nextViewport%1000000+1;}
                    while(id===detail.id||detail.regions.some(r=>r.id===id));
                }
                detail.active=id;detail.watching=traffic;
                api.trigger(group,"region",JSON.stringify([state.mapVersion,detail.id,id,cx,cz,hw,hh,scale,flags]));
            },ready?95:235);
            return ()=>clearTimeout(timer);
        },[detail,tx?.cx,tx?.cz,tx?.scale,w,h,layers.stops,layers.buildings,traffic,browse,
            item,ready,state.traffic,state.busy,state.loadingMore,state.mapVersion]);
        return item;
    }

    let nextGround=0,groundCache=null;
    function requestGround(version,area){
        nextGround=nextGround%1000000+1;
        if(!area[4])groundCache=null;
        api.trigger(group,"terrainView",JSON.stringify([version,nextGround,...area]));
    }
    function useTerrain(state,enabled,tx,w,h){
        const raw=api.useValue(terrain);
        const cache=useMemo(()=>{
            if(!enabled||!state.mapVersion)return null;
            if(groundCache?.version!==state.mapVersion)
                groundCache={version:state.mapVersion,items:[],accepted:0};
            const item=read(raw);
            if(item.mapVersion===state.mapVersion&&item.id===nextGround&&groundCache.accepted!==item.id){
                groundCache.accepted=item.id;
                const tile=makeRelief(item.grid,false);
                if(!tile)groundCache.failed={unavailable:true};
                else{
                    groundCache.failed=null;
                    const list=groundCache.items;
                    list.unshift(tile);
                    // Keep the widest tile for Fit, plus four recent views.
                    if(list.length>5){
                        let widest=list[0];
                        for(const t of list)if(t.grid.scale<widest.grid.scale)widest=t;
                        list.splice(list[5]===widest?4:5,1);
                    }
                }
            }
            return groundCache;
        },[state.mapVersion,enabled,raw]);
        if(!cache)return null;
        const best=selectTerrain(cache.items,tx,w,h);
        return cache.failed&&(!best||!tx||terrainRequest(tx,w,h,best.grid))?cache.failed:best;
    }
    function useTerrainRequest(state,enabled,tile,tx,w,h){
        const last=useRef("");
        useEffect(()=>{
            if(!enabled){last.current="";return;}
            if(!tx||!state.mapVersion||state.busy||state.loadingMore||tile?.unavailable)return;
            const query=terrainRequest(tx,w,h,tile?.grid);
            if(!query){last.current="";return;}
            const stamp=state.mapVersion+"/"+query.join("/");
            if(last.current===stamp)return;
            const timer=setTimeout(()=>{
                last.current=stamp;requestGround(state.mapVersion,query);
            },230);
            return ()=>clearTimeout(timer);
        },[enabled,tile,state.mapVersion,state.busy,state.loadingMore,tx?.cx,tx?.cz,tx?.scale,w,h]);
    }

    // Stretch one pixel per sample with the host's normal bilinear filtering.
    // The street and water canvas covers this relief without changing hit tests.
    function Relief({tile,tx}){
        const ref=useRef(null);
        afterLayout(()=>{
            const c=ref.current?.getContext("2d");
            if(c)return paintRelief(c,tile);
        },[tile]);
        const g=tile.grid,size=g.step*tx.scale;
        return h("canvas",{ref,className:"cd-relief","aria-hidden":true,width:g.cols,height:g.rows,
            style:{left:rem(tx.x(g.west)-size*.5),top:rem(tx.y(g.north)-size*.5),
                width:rem(size*g.cols),height:rem(size*g.rows)}});
    }

    // Keep geography in a padded canvas. A pan moves its pixels and the
    // lightweight route layer immediately. Redraw the geometry once settled.
    function Geography({s,tx,w,h:height,coast,urban,part}){
        const ref=useRef(null),last=useRef(null);
        const bw=Math.ceil(w*1.22),bh=Math.ceil(height*1.22);
        // Shading sits on its own canvas. Only a change in transparency or
        // in the visible contour paths needs a new street drawing.
        const relief=s.layers.contours?s.relief:!!s.relief;
        const d=Math.min(2,Math.sqrt(3500000/(bw*bh)),4096/Math.max(bw,bh));
        afterLayout(()=>{
            const canvas=ref.current;
            if(!tx||!canvas)return;
            const prior=last.current,{buildings,contours}=s.layers;
            function place(source){
                const ratio=tx.scale/source.scale;
                const style=canvas.style;
                style.left=rem(tx.x(source.cx)-bw*ratio*.5);
                style.top=rem(tx.y(source.cz)-(bh*.5+8)*ratio);
                style.width=rem(bw*ratio);style.height=rem(bh*ratio);
            }
            function paint(){
                const ctx=canvas.getContext("2d");
                if(!ctx)return;
                const view=layout(s.routes,bw,bh,tx,{l:0,r:1,b:0,t:1});
                drawMap(ctx,baseScene(s,view),bw,bh,null,null,view,d,coast,[],urban,"base");
                last.current={view,bw,bh,roads:s.roads,places:s.places,relief,coast,urban,part,buildings,contours};
                place(view);
            }
            if(!prior||prior.bw!==bw||prior.bh!==bh||prior.roads!==s.roads||prior.places!==s.places||
                prior.relief!==relief||prior.contours!==contours||prior.part!==part||prior.coast!==coast||prior.urban!==urban||prior.buildings!==buildings){
                paint();return;
            }
            const scale=tx.scale/prior.view.scale;
            // Scaling down the previous bitmap can expose empty gutters.
            // Refresh immediately if the padding would run out mid-gesture.
            if(Math.abs(tx.x(prior.view.cx)-w*.5)+w*.5>bw*scale*.5 ||
                Math.abs(tx.y(prior.view.cz)-height*.5-8*scale)+height*.5>bh*scale*.5){
                paint();return;
            }
            place(prior.view);
            if(Math.abs(scale-1)<.02 && Math.abs(tx.cx-prior.view.cx)*tx.scale<w*.09 &&
                Math.abs(tx.cz-prior.view.cz)*tx.scale<height*.09)return;
            const timer=setTimeout(paint,170);
            return ()=>clearTimeout(timer);
        },[tx,s.roads,s.places,relief,coast,urban,part,bw,bh,s.layers.buildings,s.layers.contours]);
        return h("canvas",{ref,className:"cd-geography","aria-hidden":true,
            width:Math.ceil(bw*d),height:Math.ceil(bh*d)});
    }
    const banks=new WeakMap();
    function outline(runs){
        if(!runs?.length)return [];
        if(!banks.has(runs))banks.set(runs,waterOutline(runs));
        return banks.get(runs);
    }
    function MapView({s:state,big,toggle,progress,guiding=false,vehicles=[],size,explore,planner}) {
        const raw=api.useValue(cartography);
        const background=useMemo(()=>state.network?null:read(raw),[raw,state.network]);
        const rawTraffic=api.useValue(nearbyTraffic);
        const heat=useMemo(()=>read(rawTraffic),[rawTraffic]);
        const detail=useGeometry(state);
        const empty=!state.routes.length;
        const browse=empty&&!state.network;
        // Expanding the list can change the route bounds, even though the
        // trip has not changed. Keep an explicitly panned or zoomed view.
        const key=[state.mapViewId??state.mapVersion,state.mode,state.network?state.id:0,empty?"city":state.start,empty?"":state.end].join("/");
        const [stored,changeView]=useState(lastViewport);
        const walk=explore?.active&&explore.run;
        const plan=planner?.page?planner:null, overlay=plan?.overlay;
        const [previewPin,setPreviewPin]=useState(null);
        const [walkView,panWalk]=useState(null);
        const active=plan?plan.view:walk?(walkView?.sequence===walk.sequence?walkView.view:null):stored?.key===key?stored.view:null;
        const [pref,setLayers]=useState(layerPrefs);
        const layers=useMemo(()=>{
            const base=browse?{...pref,nearby:!!pref.cityTraffic}:pref;
            return (state.pickMode===1||plan?.editing)&&!base.buildings?{...base,buildings:true}:base;
        },[browse,pref,state.pickMode,plan?.editing]);
        const [layerMenu,showLayers]=useState(false);
        const [marked,mark]=useState(null);
        const info=read(api.useValue(mapPlace));
        const point=marked?.key===key&&marked.revision===state.mapVersion&&marked.filter===(state.pickMode||0)?marked:null;

        const ref=useRef(null),frame=useRef(null),drag=useRef(null),moved=useRef(false);
        const tick=useRef(null),queued=useRef(null),listeners=useRef({}),lastRequest=useRef("");
        const [fitted,setFitted]=useState(164);
        const wide=state.mode===1&&!guiding;
        const width=size?size.width:big?552:wide?416:362,baseHeight=size?size.height:big?385:164;
        const height=size?.stretch?fitted:baseHeight;
        // The outer frame has an independent CSS height. Only the drawing
        // coordinates and the absolute canvas respond to the actual free space.
        afterLayout(()=>{
            if(!frame.current||!size?.stretch)return;
            const update=()=>{
                if(!frame.current)return;
                const h=Math.round(frame.current.getBoundingClientRect().height/size.unit);
                if(h>0)setFitted(previous=>Math.abs(h-previous)>1?h:previous);
            };
            update();
            if(!window.ResizeObserver)return;
            const observer=new window.ResizeObserver(update);
            observer.observe(frame.current);
            return ()=>observer.disconnect();
        },[width,size?.stretch,size?.unit,size?.panelHeight,state]);
        const bounds=useMemo(()=>{
            if(overlay?.bounds)return {...overlay.bounds,plan:true};
            if(!walk&&state.routes?.length&&(plan||!guiding&&!state.network&&height<=215))return {...sceneBounds(state),plan:true};
            if(!walk)return sceneBounds(state);
            const {x,z}=explore.choice;
            const d=explore.budget*1.4+60;
            return {l:x-d,r:x+d,b:z-d,t:z+d,city:true};
        },[state.routes,state.limits,state.originKind,state.destinationKind,state.originPin,state.destinationPin,walk,explore?.budget,overlay?.bounds,!!plan,height<=215,guiding,state.network]);
        const tx=useMemo(()=>layout(state.routes,width,height,active,bounds),[bounds,width,height,active]);
        const region=useRegion(state,detail,tx,width,height,layers,browse);
        const railRaw=api.useValue(railMap);
        const railway=useMemo(()=>{
            const r=read(railRaw);
            if(r.mapVersion!==state.mapVersion||!r.mapVersion)return null;
            return {...railIndex(r.lines||[]),unavailable:r.unavailable};
        },[railRaw,state.mapVersion]);
        useEffect(()=>{
            if(!layers.railways||railway||!state.mapVersion||state.busy)return;
            api.trigger(group,"railways",JSON.stringify([state.mapVersion]));
        },[layers.railways,railway,state.mapVersion,state.busy]);
        const [savedFocus,setFocus]=useState(lastRailFocus);
        const [railMenu,showRail]=useState(null);
        const focus=useMemo(()=>layers.railways&&railway&&savedFocus?.revision===state.mapVersion?
            savedFocus.ids.map(id=>railway.lines.find(l=>l.id===id&&railEnabled(l.type,layers.railMask))).filter(Boolean):[],
            [savedFocus,railway,layers.railways,layers.railMask,state.mapVersion]);
        const chooser=layers.railways&&railway&&railMenu?.index===railway&&railMenu.key===key?railMenu:null;
        const projectedRail=useMemo(()=>layers.railways?railView(railway,tx,layers.railMask):null,
            [layers.railways,layers.railMask,railway,tx]);
        const rail=useMemo(()=>projectedRail?{...projectedRail,focus}:null,[projectedRail,focus]);
        const places=region?.places||background?.places||state.places;
        const stops=region?.stops||state.stops;
        const stations=useMemo(()=>stationGroups(places,stops,layers.railways?railway?.stops:null,layers,tx,big),
            [places,stops,railway,layers,tx,big]);
        const ground=useTerrain(state,layers.terrain,tx,width,height);
        const relief=ground?.grid?(layers.contours?withContours(ground):ground):null;
        const contours=useMemo(()=>layers.contours?contourLabels(relief,region?.water||background?.water,region?.land):null,
            [layers.contours,relief,region,background]);
        const s=useMemo(()=>{
            const scene={roads:[],...background,...state,layers,relief,contours,rail,stations};
            if(walk||overlay)Object.assign(scene,{routes:[],rail:null,stations:[],originPin:null,destinationPin:null,start:null,end:null});
            if(detail){scene.roads=detail.roads;scene.lots=detail.lots;scene.geometry=detail;}
            if(region)for(const k of ["water","places","land","stops"])scene[k]=region[k];
            if(browse){scene.traffic=layers.nearby;scene.trafficLayer=1;}
            if(walk||overlay)scene.traffic=false;
            scene.trafficParts=heat.id===(state.network?state.id:0)&&heat.layer===scene.trafficLayer&&
                (heat.detailId||0)===(detail?.id||0)?heat.parts:null;
            return scene;
        },[background,state,heat,detail,region,layers,browse,relief,contours,rail,stations,walk,!!overlay]);
        const urban=useMemo(()=>outline(s.land),[s.land]);
        const coast=useMemo(()=>outline(s.water),[s.water]);
        useTerrainRequest(state,layers.terrain,ground,tx,width,height);
        const density=Math.min(2,Math.sqrt(2600000/(width*height)),4096/Math.max(width,height));
        const labels=useMemo(()=>{
            if(!tx||(walk||overlay)&&!big)return [];
            const items=mapLabels(s,tx,width,height,big);
            if(overlay)return items.filter(l=>l.style==="street");
            if(!walk)return items;
            // Reserve the station, building and walk before putting street
            // names on top. A Bezier lies within the box of its controls.
            const blocks=[];
            function reserve(x,z){
                blocks.push([tx.x(x)-12,tx.y(z)-12,tx.x(x)+12,tx.y(z)+12]);
            }
            reserve(explore.data?.x??explore.choice.x,explore.data?.z??explore.choice.z);
            if(explore.picked)reserve(...explore.picked);
            for(const l of explore.route?.lines||[]){
                const i=l.length===9?1:0;
                const xs=[0,2,4,6].map(j=>tx.x(l[i+j])),ys=[1,3,5,7].map(j=>tx.y(l[i+j]));
                blocks.push([Math.min(...xs)-6,Math.min(...ys)-6,Math.max(...xs)+6,Math.max(...ys)+6]);
            }
            return items.filter(l=>l.style==="street"&&!blocks.some(([x,y,r,b])=>
                l.left<r&&l.left+l.width>x&&l.top<b&&l.top+20>y));
        },[locale,s,tx,big,walk,!!overlay,explore?.picked,explore?.route,explore?.data?.x,explore?.data?.z]);
        const ruler=tx?mapScale(tx.scale):null;
        afterLayout(()=>{
            if(!ref.current) return;
            const ctx=ref.current.getContext("2d");
            if(ctx) drawMap(ctx,s,width,height,null,active,tx,density,coast,labels,urban,"overlay");
            if(ctx&&tx&&point?.lot){
                const [a,b,c,d]=point.lot;
                ctx.save();ctx.scale(density,density);ctx.beginPath();
                for(const [u,v] of [[-1,-1],[1,-1],[1,1],[-1,1]]){
                    const x=tx.x(point.x+u*a+v*c),y=tx.y(point.z+u*b+v*d);
                    if(u===-1&&v===-1)ctx.moveTo(x,y);else ctx.lineTo(x,y);
                }
                ctx.closePath();ctx.fillStyle="rgba(39,122,223,.18)";ctx.fill();
                ctx.strokeStyle="#1769d9";ctx.lineWidth=2;ctx.stroke();ctx.restore();
            }
        },[s,tx,coast,labels,urban,point,detail?.painted]);
        // Ask for one padded viewport after the gesture settles. Reuse it
        // while still in bounds, even if a live ETA or vehicle changed.
        useEffect(()=>{
            if(!state.mapVersion||!tx||state.busy||state.loadingMore)return;
            const request=viewRequest(tx,width,height,detail,layers.stops,layers.buildings,browse&&layers.nearby);
            if(!request){lastRequest.current="";return;}
            const stamp=state.mapVersion+"/"+request.join("/");
            if(lastRequest.current===stamp)return;
            const timer=setTimeout(()=>{
                lastRequest.current=stamp;
                nextViewport=nextViewport%1000000+1;
                api.trigger(group,"viewport",JSON.stringify([state.mapVersion,nextViewport,...request]));
            },180);
            return ()=>clearTimeout(timer);
        },[state.mapVersion,state.busy,state.loadingMore,tx?.cx,tx?.cz,tx?.scale,width,height,detail,layers.stops,layers.buildings,layers.nearby,browse]);

        function commit(view){
            if(plan){plan.pan(view);return;}
            if(walk){panWalk({sequence:walk.sequence,view});return;}
            lastViewport={key,view};
            changeView(lastViewport);
        }
        function flush(){
            tick.current=null;
            const pending=queued.current;
            queued.current=null;
            if(pending&&pending.key===key)commit(pending.view);
        }
        function update(view,throttle=false){
            if(marked)mark(null);
            if(railMenu)showRail(null);
            if(layerMenu)showLayers(false);
            if(!throttle||!window.requestAnimationFrame){queued.current=null;commit(view);return;}
            queued.current={key,view};
            if(tick.current==null)tick.current=window.requestAnimationFrame(flush);
        }
        function zoomBy(n,mx=width*.5,my=height*.5,throttle=false){
            const current=queued.current?.view;
            const source=current?layout(s.routes,width,height,current,bounds):tx;
            if(source)update(zoomAt(source,n,mx,my,s.limits),throttle);
        }
        function local(e){
            const r=ref.current.getBoundingClientRect();
            return [(e.clientX-r.left)*width/r.width,(e.clientY-r.top)*height/r.height];
        }
        function wheel(e){
            if(!tx||!e.deltaY||e.shiftKey&&!big)return;
            e.preventDefault();e.stopPropagation();
            const [mx,my]=local(e);
            const units=e.deltaMode===1?e.deltaY*32:e.deltaMode===2?e.deltaY*height:e.deltaY;
            zoomBy(Math.pow(2,-limit(units,-240,240)/170),mx,my,true);
        }
        function down(e) {
            moved.current=false;
            if(!tx||e.button>0)return;
            const box=ref.current.getBoundingClientRect();
            if(!(box.width>0&&box.height>0))return;
            if(ref.current.focus)ref.current.focus();
            drag.current={x:e.clientX,y:e.clientY,tx,sx:width/box.width,sy:height/box.height};
            if(plan?.editing&&plan.kind!=="park"){
                const [px,py]=local(e);
                const index=plan.handles.findIndex(p=>Math.hypot(px-tx.x(p.x),py-tx.y(p.z))<=16);
                if(index>=0)drag.current.point=index;
            }
        }
        function move(e,release=false) {
            const d=drag.current;
            if(!d)return;
            if(!release&&e.buttons===0){up(e);return;}
            if(d.lastX===e.clientX&&d.lastY===e.clientY)return;
            d.lastX=e.clientX;d.lastY=e.clientY;
            const dx=(e.clientX-d.x)*d.sx,dy=(e.clientY-d.y)*d.sy;
            if(!moved.current&&Math.abs(dx)+Math.abs(dy)<4)return;
            moved.current=true;
            if(ref.current)ref.current.style.cursor="grabbing";
            if(d.point!=null){
                const [px,py]=local(e);
                const [x,z]=d.tx.world(px,py);
                if(!release)setPreviewPin({index:d.point,x,z});
                return;
            }
            update(mapView(d.tx,d.tx.scale,d.tx.cx-dx/d.tx.scale,d.tx.cz+dy/d.tx.scale,s.limits),true);
        }
        function up(e){
            if(!drag.current)return;
            // A slow frame can deliver the release before any drag moves.
            // Apply it before the subsequent click can drop a map pin.
            if(e&&Number.isFinite(e.clientX)&&Number.isFinite(e.clientY))move(e,true);
            if(tick.current!=null&&queued.current){
                if(window.cancelAnimationFrame)window.cancelAnimationFrame(tick.current);
                flush();
            }
            if(ref.current)ref.current.style.cursor="";
            if(drag.current?.point!=null){
                if(moved.current&&e&&Number.isFinite(e.clientX)&&plan?.editing){
                    const [px,py]=local(e);
                    if(px>=0&&px<=width&&py>=0&&py<=height)plan.mapPick(s,...tx.world(px,py),drag.current.point,tx.scale);
                }
                setPreviewPin(null);
            }
            drag.current=null;
        }
        listeners.current={wheel,move,up};
        afterLayout(()=>{
            const node=frame.current;
            if(!node||!window.addEventListener)return;
            const scroll=e=>listeners.current.wheel(e);
            const dragMove=e=>listeners.current.move(e);
            const end=e=>listeners.current.up(e);
            node.addEventListener("wheel",scroll,{passive:false});
            window.addEventListener("mousemove",dragMove,true);
            window.addEventListener("mouseup",end,true);
            window.addEventListener("blur",end);
            return ()=>{
                node.removeEventListener("wheel",scroll);
                window.removeEventListener("mousemove",dragMove,true);
                window.removeEventListener("mouseup",end,true);
                window.removeEventListener("blur",end);
                if(tick.current!=null&&window.cancelAnimationFrame)window.cancelAnimationFrame(tick.current);
                tick.current=queued.current=drag.current=null;
            };
        },[key,walk]);
        function keyPan(e){
            if(!tx)return;
            const step=(e.shiftKey?160:64)/tx.scale;
            const arrows={ArrowLeft:[-step,0],ArrowRight:[step,0],ArrowUp:[0,step],ArrowDown:[0,-step]};
            const delta=arrows[e.key];
            if(delta)update(mapView(tx,tx.scale,tx.cx+delta[0],tx.cz+delta[1],s.limits));
            else if(e.key==="+"||e.key==="=")zoomBy(1.65);
            else if(e.key==="-")zoomBy(1/1.65);
            else if(e.key==="0"||e.key==="Home")update(null);
            else if(e.key==="Escape"){
                if(chooser)showRail(null);
                else if(marked||layerMenu){mark(null);showLayers(false);}
                else if(focus.length)focusLines([]);
                else return;
            }
            else return;
            e.stopPropagation();e.preventDefault();
        }
        function click(e) {
            if(moved.current||!tx){moved.current=false;return;}
            if(layerMenu){showLayers(false);return;}
            if(chooser){showRail(null);return;}
            const [mx,my]=local(e);
            if(plan){
                if(plan.editing)plan.mapPick(s,...tx.world(mx,my),null,tx.scale);
                return;
            }
            if(walk){
                explore.inspect(walkHit(explore.data?.lots,tx,mx,my,explore.budget));
                return;
            }
            const canPick=!guiding&&!s.network&&s.mode!==4&&!s.loadingTheory&&s.mapVersion;
            const filter=canPick?s.pickMode||0:0;
            const [wx,wz]=tx.world(mx,my);
            const label=canPick?labels.find(l=>l.site&&(
                l.symbol&&Math.hypot(mx-l.symbol.x,my-l.symbol.y)<=l.symbol.size+3||
                mx>=l.left&&mx<l.left+l.width&&my>=l.top&&my<=l.top+20)):null;
            const marker=canPick&&filter!==2?(label?.marker||stationAt(stations,mx,my)):null;
            const named=marker?.site||label?.site;
            const building=filter===2||!canPick?null:
                marker?.building||(named?.id>0&&named.kind!=="stop"&&named.kind!=="street"?named:lotAt(s,wx,wz));
            const picking=s.picking===0||s.picking===1;
            if(!picking||(!filter&&!building&&!marker)){
                const stop=!guiding&&!marker?stopAt(s.routes[s.choice],tx,mx,my):null;
                if(stop){mark(null);send("locateStop",stop.id);return;}
                const choice=marker?-1:chooseAt(s.routes,tx,mx,my);
                if(choice>=0){mark(null);if(choice!==s.choice)send("route",choice);return;}
            }
            // A new trip opens in automatic start-pick mode. Keep explicit
            // building and street tools, station symbols and named places first.
            if((!picking||browse&&!filter&&!building)&&!marker&&!label&&rail){
                const lines=railAt(rail,mx,my);
                if(lines.length){inspectRail(lines,mx,my);return;}
            }
            if(!canPick)return;
            const site=filter===2?null:filter===1?building:named?.kind==="stop"?named:building||named;
            const [x,z]=site?[site.x,site.z]:[wx,wz];
            const id=site?.kind==="stop"?-site.id:site&&site===building?site.id:0;
            if(id>0)api.trigger(group,"placeInfo",JSON.stringify([s.mapVersion,id,x,z]));
            mark({x,z,key,revision:s.mapVersion,filter,site:id,lot:site?.lot,kind:site?.kind,services:marker?.services.join(" · "),
                members:marker?.tokens||(site?.kind==="station"&&id?[id]:null),
                name:filter===1&&!id?L("No building here"):site?.name||L("Map point")});
        }
        function usePoint(slot){
            api.trigger(group,"mapPoint",JSON.stringify([s.mapVersion,slot,marked.x,marked.z,marked.site]));
            mark(null);
        }
        function toggleLayer(id){
            if(id==="railways"&&layers.railways)focusLines([]);
            const field=browse&&id==="nearby"?"cityTraffic":id;
            if(id==="terrain"&&layers.terrain&&s.mapVersion)requestGround(s.mapVersion,[0,0,0,0,0]);
            layerPrefs={...pref,[field]:!layers[id]};
            setLayers(layerPrefs);
        }
        function focusLines(lines){
            lastRailFocus=lines.length?{revision:state.mapVersion,ids:lines.map(l=>l.id)}:null;
            setFocus(lastRailFocus);showRail(null);
        }
        function inspectRail(lines,x,y){
            mark(null);showLayers(false);
            if(lines.length===1&&(!focus.length||focus.includes(lines[0])))focusLines(lines);
            else showRail({lines,index:railway,key,x,y,page:0});
        }
        function toggleRail(i){
            const mask=layers.railMask^(1<<i);
            focusLines(focus.filter(l=>railEnabled(l.type,mask)));
            layerPrefs={...pref,railways:!!mask,railMask:mask||7};
            setLayers(layerPrefs);
        }
        function railChip(line){
            const color=lineColor(line);
            return h(React.Fragment,null,h("span",{className:"cd-rail-swatch",style:{backgroundColor:color}},
                icon(line.type,15,contrast(color))),txt(serviceText(line)));
        }
        function railPicker(){
            if(!chooser)return null;
            const {lines,x,y}=chooser;
            const count=limit(Math.floor((height-52)/34),1,6);
            const pages=Math.ceil(lines.length/count),page=Math.min(pages-1,chooser.page);
            const visible=lines.slice(page*count,page*count+count);
            const w=Math.min(288,width-12),hgt=42+visible.length*34;
            return h("div",{className:"cd-rail-picker",style:{
                left:rem(limit(x-w*.5,6,width-w-6)),top:rem(limit(y>hgt+16?y-hgt-10:y+10,5,height-hgt-5))}},
                h("div",{className:"cd-rail-option"},
                    h("span",{className:"cd-grow"},lines.length>1?L("Lines here · ")+lines.length:L("Line options")),
                    pages>1?button(L("Previous lines"),()=>showRail({...chooser,page:page-1}),icon("prev",16),"cd-round",{disabled:!page}):null,
                    pages>1?button(L("More lines here"),()=>showRail({...chooser,page:page+1}),icon("next",16),"cd-round",{disabled:page===pages-1}):null,
                    button(L("Dismiss line options"),()=>showRail(null),icon("close",16),"cd-round")),
                visible.map(line=>{
                    const name=serviceText(line),selected=focus.includes(line);
                    const duplicate=lines.some(l=>l!==line&&serviceText(l)===name);
                    const description=duplicate?name+" · "+serviceNumber(line):name;
                    const other=focus.find(l=>l!==line);
                    return h("div",{className:"cd-rail-option",key:line.id},
                        button(L("Focus {0}",description),()=>focusLines([line]),
                            h(React.Fragment,null,railChip(line),duplicate?h("span",null,serviceNumber(line)):null),
                            "cd-rail-name",{"aria-pressed":selected}),
                        other&&!selected?button(L("Compare {0} with {1}",name,serviceText(other)),()=>focusLines([other,line]),
                            L("Compare"),"cd-rail-compare"):button(L("Focus only {0}",name),()=>focusLines([line]),L("Focus"),"cd-rail-compare"));
                }));
        }
        const layerHeight=height-(layers.railways?32:0);
        const wideLayers=layerHeight<(big?228:186);
        const details=point&&point.site>0&&info?.mapVersion===s.mapVersion&&info.site===point.site?info:null;
        const unavailable=point&&(point.filter===1&&!point.site||details?.missing);
        const subtitle=unavailable?(details?.missing?L("This place changed. Select it again."):L("Zoom in and select a building or station.")):
            point?.services||(point?.site>0?placeDetail(details?.detail)||(point.kind==="station"?L("Station"):L("Building")):null);
        const px=point&&tx?tx.x(point.x):0,py=point&&tx?tx.y(point.z):0;
        const elevation=point?groundHeight(relief?.grid,point.x,point.z):null;
        const terrainKey=ground?.unavailable?L("No elevation data"):!relief?L("Loading terrain…"):
            layers.contours&&(relief.major.length||relief.minor.length)?L("{0} m contours",relief.interval):null;
        const canZoomIn=tx&&tx.scale<Math.max(3.5,tx.fit*4);
        const canZoomOut=tx&&tx.scale>mapMinimum(tx,s.limits);
        return h("div",{ref:frame,className:"cd-map"+(big?" cd-big-map":wide?" cd-transit-map":"")+(relief?" cd-has-relief":""),
            onKeyDown:e=>{if(e.key==="Escape"&&(chooser||focus.length))keyPan(e);},
            style:{width:rem(width),height:rem(baseHeight)}},
            relief&&tx?h(Relief,{tile:relief,tx}):null,
            h(Geography,{s,tx,w:width,h:height,coast,urban,part:detail?.painted}),
            h("canvas",{ref,onClick:click,onMouseDown:down,tabIndex:0,onKeyDown:keyPan,
                onDoubleClick:e=>{if(!moved.current&&!plan?.editing)zoomBy(2,...local(e));},
                title:L("Drag to pan · Scroll or double-click to zoom · Press 0 to fit"),
                width:Math.ceil(width*density),height:Math.ceil(height*density),className:"cd-map-canvas",
                "aria-label":walk?L("Walking access. Select a checked building to trace its walk."):s.network?L("Full line, stops and vehicles"):browse?L("City map. Click a place to plan a trip."):L("Overhead view of routes. Choose a route here or in the list.")}),
            explore?.active&&explore.choice?h(WalkPaint,{explore,tx,density}):null,
            plan&&tx?h(PlannerPaint,{plan,previewPin,tx,density}):null,
            browse&&!detail?h("div",{className:"cd-map-loading"},s.busy?L("Finding a route…"):L("Loading city map…")):
                layers.railways&&(!railway||railway.unavailable||!railway.stops.length)?
                h("div",{className:"cd-map-loading"},!railway?L("Loading railways…"):railway.unavailable?L("Railways unavailable"):L("No passenger rail lines")):null,
            labels.map(l=>{
                const style={left:l.left+"rem",top:l.top+"rem",width:l.width+"rem"};
                if(l.style==="time"){
                    const selected=l.index===s.choice;
                    return button(L("Overview route ")+(l.index+1)+", "+l.text,action("route",l.index),
                        h(React.Fragment,null,l.text,h("div",{className:"cd-tip"})),
                        "cd-map-eta"+(selected?" cd-map-selected":""),{key:"eta"+l.index,style,"aria-pressed":selected});
                }
                if(l.style==="rail"){
                    const selected=focus.includes(l.line);
                    const color=lineColor(l.line);
                    // Keep muted chips opaque so track colours never bleed through the name.
                    style.backgroundColor=focus.length&&!selected ? color.replace(/[\da-f]{2}/ig,
                        pair=>Math.round(191+parseInt(pair,16)*.25).toString(16)) : color;
                    style.color=contrast(style.backgroundColor);
                    if(walk)return h("div",{className:"cd-place cd-place-rail",key:"rail"+l.line.id,
                        style:{...style,pointerEvents:"none"}},icon(l.line.type,15,style.color),txt(l.text));
                    return button(L(focus.length&&!selected?"Line options for {0}":"Focus {0}",l.text),
                        ()=>inspectRail([l.line],l.left+l.width/2,l.top+10),
                        h(React.Fragment,null,icon(l.line.type,15,style.color),txt(l.text)),
                        "cd-place cd-place-rail",
                        {key:"rail"+l.line.id,style,"aria-pressed":selected});
                }
                if(l.angle)style.transform="rotate("+l.angle+"deg)";
                if(l.symbol)style.color=l.symbol.color;
                const m=l.symbol;
                return h(React.Fragment,{key:"name"+l.text},
                    m?h("div",{className:"cd-poi",style:{
                        left:rem(m.x-m.size),top:rem(m.y-m.size),width:rem(2*m.size),height:rem(2*m.size),
                        backgroundColor:m.color}},icon(m.icon,big?15:12,light)):null,
                    h("div",{className:"cd-place cd-place-"+l.style+(l.marker?" cd-place-"+l.site.kind:"")+
                        (m?" cd-place-poi":""),style},l.text));
            }),
            tx&&s.network?vehicles.map(v=>{
                const x=tx.x(v.x),y=tx.y(v.z);
                if(x<0||x>width||y<0||y>height)return null;
                const selected=s.shownVehicle===v.id;
                const load=v.seats>0?v.onboard+"/"+v.seats:"";
                const style={left:x+"rem",top:y+"rem",transform:"rotate("+Math.atan2(v.dx,v.dz)+"rad)"};
                return button(L("Locate vehicle ")+v.id+" · "+(v.next||L("In service"))+" "+load,action("showVehicle",v.id),
                    icon("compass",big?14:11,light),"cd-fleet-marker"+(big?" cd-fleet-large":"")+
                        (v.seats>0&&v.onboard>=v.seats?" cd-full":"")+(selected?" cd-tracked":""),
                        {key:"vehicle-"+v.id,style,"aria-pressed":selected});
            }):null,
            progress && tx?h("div",{className:"cd-progress",style:{
                left:tx.x(progress[0])+"rem",top:tx.y(progress[1])+"rem"}}):null,
            ruler?h("div",{className:"cd-scale",style:{width:ruler.width+"rem"}},ruler.text):null,
            h("div",{className:"cd-north"},icon("compass",15,"#535d69"),L("N")),
            trafficKey(s,width,big)&&!point?h("div",{className:"cd-traffic-key"},
                s.trafficLayer===2?L("Low"):L("Fast"),
                h("div",{className:"cd-traffic-swatches"},(s.trafficLayer===2?volumeInk:flowInk)
                    .map(col=>h("div",{key:col,style:{backgroundColor:col}}))),
                s.trafficLayer===2?L("High"):L("Slow"),
                s.trafficLayer===3&&width>=640?h("span",null,L("Thicker = more traffic")):null):null,
            focus.length&&!chooser&&!point&&!layerMenu?h("div",{className:"cd-rail-focus",style:{maxWidth:rem(Math.min(340,width-100))}},
                focus.map(l=>button(L("Focus only {0}",serviceText(l)),()=>focusLines([l]),railChip(l),"cd-rail-name",{key:l.id})),
                button(L("Clear railway focus"),()=>focusLines([]),icon("close",16),"cd-round")):
            layers.terrain&&terrainKey&&(!layerMenu||height>300)?h("div",{className:"cd-terrain-key"},icon("terrain",16,"#366450"),terrainKey):null,
            big?null:button(guiding?L("Close overview"):L("Expand overview"),toggle,icon(guiding?"close":"expand",18),"cd-expand"),
            h("div",{className:"cd-zoom"+(big?"":" cd-zoom-mini")},
                button(L("Zoom in"),()=>zoomBy(1.65),icon("plus",18),"cd-round",{disabled:!canZoomIn}),
                button(L("Zoom out"),()=>zoomBy(1/1.65),icon("min",18),"cd-round",{disabled:!canZoomOut}),
                button(L("Reset map zoom"),()=>update(null),icon("locate",18,blue),"cd-round",{disabled:!active})),
            button(L("Map layers"),()=>{mark(null);showRail(null);showLayers(!layerMenu);},h(React.Fragment,null,
                icon(layers.terrain?"terrain":"layers",18,layerMenu?blue:layers.terrain?"#217451":ink),big?L("Layers"):null),
                "cd-layer-toggle"+(layerMenu?" cd-layer-on":""),{"aria-expanded":layerMenu}),
            layerMenu?h("div",{className:"cd-layer-menu"+(layerHeight<(big?298:250)?" cd-layers-tight":"")+
                (wideLayers?" cd-layers-wide":"")+(layers.railways?" cd-rail-open":"")},
                layerOptions.filter(([id])=>(id!=="contours"||layers.terrain)&&(!s.theoretical||id!=="nearby")).map(([id,name,glyph])=>
                button(L(name),()=>toggleLayer(id),h(React.Fragment,null,icon(glyph,17,layers[id]?blue:ink),L(name),
                    layers[id]?icon("check",16,blue):null),"cd-layer-entry"+(layers[id]?" cd-layer-on":""),
                    {key:id,"aria-pressed":layers[id]}))):null,
            layerMenu&&layers.railways?h("div",{className:"cd-rail-modes"+(wideLayers?" cd-rail-wide":"")},
                railModes.map((name,i)=>{
                    const on=railEnabled(name,layers.railMask);
                    return button(L("{0} lines",L(name)),()=>toggleRail(i),L(name),"cd-rail-mode"+(on?" cd-on":""),
                        {key:name,"aria-pressed":on});
                })):null,
            railPicker(),
            point&&tx?h(React.Fragment,null,
                h("div",{className:"cd-drop-pin",style:{left:rem(px),top:rem(py)}}),
                h("div",{className:"cd-point-card",style:{left:rem(limit(px-129,5,width-263)),
                    top:rem(limit(py>(subtitle?120:99)?py-(subtitle?114:92):py+12,5,height-(subtitle?106:84)))}},
                    h("div",{className:"cd-point-head"},txt(details?.name||point.name,"cd-grow"),
                        elevation!=null?h("span",{className:"cd-elevation",title:L("Estimated ground elevation relative to sea level")},
                            icon("terrain",14,"#386551"),"≈ "+elevation+" m"):null,
                        button(L("Dismiss map point"),()=>mark(null),icon("close",16),"cd-round")),
                    point.members?.length&&explore?
                        button(L("Lines, platforms and walking access"),()=>{mark(null);explore.start(point.members);},
                            h(React.Fragment,null,txt(point.services||placeDetail(details?.detail)||L("Lines & platforms"),"cd-point-sub"),L("Explore"),icon("next",15,blue)),
                            "cd-hub-link"):subtitle?txt(subtitle,"cd-point-sub"):null,
                    unavailable?null:h("div",{className:"cd-point-actions"},
                        button(L("Set start here"),()=>usePoint(0),L("Start here"),"cd-text"),
                        button(L("Set destination here"),()=>usePoint(1),L("End here"),"cd-text"),
                        button(L("View point in city"),()=>usePoint(2),L("In city"),"cd-text")))):null);
    }
    function MapWindow({s,ui,close,vehicles=[],title=L("Route overview")}) {
        const {atlas,map,screen}=ui;
        const [full,maximize]=useState(false);
        const w=full?screen.w-inset*2:map.w,hgt=full?screen.h-inset*2:map.h;
        const style=full?{left:rem(inset),top:rem(inset),width:rem(w),height:rem(hgt),zIndex:6}:atlas.style;
        return h("div",{className:"cd-atlas"+(full?" cd-full-map":""),style,onMouseDown:atlas.activate},
            h("div",{className:"cd-map-head",...(full?{}:atlas.header)},
                full?icon("overview",18,blue):icon("grip",18,"#617d99"),txt(title,"cd-title"),
                full?null:atlas.resetButton,
                round(full?"restore":"expand",full?L("Restore overview size"):L("Maximize overview"),()=>maximize(!full)),
                round("min",L("Shrink overview"),close)),
            h(MapView,{s,big:true,vehicles,explore:s.network?null:ui.explore,planner:s.network?null:ui.planner,size:{width:w,height:hgt-36}}),full?null:atlas.grips);
    }
    function PickKind({s}){
        const select=s.pickMode||0;
        return h("div",{className:"cd-pick-kind"},
            [[L("All"),"pin"],[L("Buildings & stations"),"building"],[L("Roads"),"overview"]].map(([name,glyph],id)=>
                button(L("Pick {0}",column<0?name.toLowerCase():name),action("pickMode",id),h(React.Fragment,null,
                    icon(glyph,16,select===id?blue:"#44586b"),name),
                    "cd-kind"+(select===id?" cd-kind-on":""),{key:id,"aria-pressed":select===id})));
    }
    function Fields({s,find}) {
        const field=i=>{
            const name=i?s.end:s.start, label=i?L("destination"):L("starting point"), active=s.picking===i;
            return h("div",{className:"cd-field-row"},
                icon((i?s.destinationKind:s.originKind)==="station"?"Transit":(i?s.destinationKind:s.originKind)?"building":i?"pin":"origin",
                    22,i?"#d63b32":"#465665"),
                button(L("Pick {0} on the city",label),action("pick",i),
                    h("span",{className:"cd-clip"},active?(i?L("Pick destination"):L("Pick start")):
                        name || (i?L("Choose destination"):L("Choose starting point"))),
                    "cd-field"+(active?" cd-picking":"")+(!name?" cd-empty":"")),
                button(L("Look up {0}",label),()=>find(i),icon("search",18,blue),"cd-micro"),
                button(L("Use selected object as {0}",label),action("selected",i),icon("locate",19,blue),"cd-micro"));
        };
        return h("div",{className:"cd-fields"},
            h("div",{className:"cd-field-stack"},field(0),h("div",{className:"cd-dots"},"· · ·"),field(1)),
            round("swap",L("Reverse trip"),action("swap")));
    }
    function Theory({s,r,compact=false}){
        if(!s.theoretical&&!s.loadingTheory&&!s.canCompare)return null;
        const active=s.theoretical&&r,transit=s.mode===1;
        if(compact)return active?h("div",{className:"cd-ideal-note"},
            icon("theory",16,"#086961"),L("Theoretical · ")+timeText(r.seconds)+" · "+
                (transit?L("No traffic or waiting"):L("No traffic"))):null;
        const label=s.loadingTheory?L("Cancel theoretical search"):active?L("Show normal routes"):L("Theoretical best route");
        const sub=s.loadingTheory?transit?L("Checking stops and walking links…"):L("Checking clear roads…"):
            active?L("Usual estimate ")+timeText(r.normalSeconds)+(transit?" · "+L("{0} wait",spanTime(r.normalWait)):""):
            transit?L("Ignore traffic and waiting at stops"):L("Ignore traffic and keep speed limits");
        return button(label,action("theory",active||s.loadingTheory?0:1),h(React.Fragment,null,
            icon("theory",21,"#086961"),
            h("div",{className:"cd-grow"},
                h("b",null,L("Theoretical best route")),
                txt(sub,"cd-ideal-caption")),
            active||s.loadingTheory?h("span",{className:"cd-ideal-back"},active?L("Back"):L("Cancel")):
                icon("next",18,"#086961")),
            "cd-ideal"+(active?" cd-ideal-active":""),{"aria-pressed":!!active,title:label});
    }
    function MoreRoutes({s}){
        if(!s.canExpand||s.busy)return null;
        const count=s.routes.length;
        const exhausted=s.searchedMore && s.extraCount===0;
        const label=s.loadingMore?L("Searching…"):exhausted?L("No other routes"):s.expanded?L("Fewer routes"):L("More routes");
        return h("div",{className:"cd-options"},
            h("b",null,count===1?L("1 route"):L("{0} routes",count)),
            button(label,action("more",s.expanded?0:1),h(React.Fragment,null,
                icon(s.expanded||exhausted?"min":"plus",16,blue),label),"cd-text cd-tint",
                {disabled:s.loadingMore||exhausted,"aria-expanded":!!s.expanded,
                    title:s.expanded?L("Show the first choices and keep the selected route"):L("Check more paths between these pins")}));
    }
    function SimulationTime({seconds,normal}) {
        if(!(seconds>0))return null;
        return h("div",{className:"cd-simulation",title:L("The main estimate uses posted speeds. Simulation shows elapsed trip time at 60 ticks per second, independent of playback speed or FPS.")},
            icon("clock",15,"#516575"),
            h("span",null,L("Simulation ")+timeText(seconds)+elapsedText(seconds,normal)));
    }
    function RouteCards({s,select}) {
        return h("div",{className:"cd-routes"},s.routes.map((r,i)=>{
            const on=i===s.choice, ob=s.mode===4;
            const title=r.services.length?r.services.join("  →  "):r.via?L("via {0}",r.via):L("Route ")+(i+1);
            const shortest=s.routes.every(a=>r.seconds<=a.seconds);
            const info=ob?(r.gap?L("Partial path"):L("Remaining path")):r.services.length?
                (r.services.length===1?L("Direct service"):r.services.length===2?L("1 transfer"):L("{0} transfers",r.services.length-1)):
                s.mode===0 && s.theoretical && r.seconds>0?L("{0} km/h average",Math.round(3.6*r.meters/r.seconds)):
                s.mode===0 && s.traffic && r.delayed>15?L(s.trafficLayer===2?"{0} high volume":"{0} slow",distanceText(r.delayed)):
                s.routes.length>1 && shortest?L("Fastest estimate"):
                s.mode===0?L("Driving"):s.mode===2?L("On foot"):L("Cycling");
            return button(L("Choose {0}",title),()=>select(i),
                h(React.Fragment,null,
                    h("div",{className:"cd-radio"+(on?" cd-radio-on":"")},on?h("div",null):null),
                    h("div",{className:"cd-grow"},
                        h("div",{className:"cd-label cd-clip"},title),
                        h("div",{className:"cd-sub"},info)),
                    h("div",{className:"cd-end"},
                        h("div",{className:"cd-time"+(shortest&&!ob?" cd-best":"")},ob?L("Live"):timeText(r.seconds)),
                        h("div",{className:"cd-sub"},distanceText(r.meters)))),
                "cd-route"+(on?" cd-current":""),{key:i,"aria-pressed":on});
        }));
    }
    function Steps({route,s}) {
        // Cohtml builds vary in how they deliver mouse wheel events. Keep
        // every instruction accessible with buttons, even on a long trip.
        const [page,go]=useState(0), size=3, total=route.steps.length;
        const current=Math.min(page,Math.max(0,Math.ceil(total/size)-1));
        const first=current*size,end=Math.min(first+size,total);
        return h("div",{className:"cd-steps"},
            total>size?h("div",{className:"cd-paging"},
                button(L("Previous directions"),()=>go(Math.max(0,current-1)),icon("prev",17,blue),"cd-round",{disabled:!first}),
                h("span",null,L("Steps {0}–{1} of {2}",first+1,end,total)),
                button(L("More directions"),()=>go(current+1),icon("next",17,blue),"cd-round",{disabled:end>=total})):null,
            route.steps.slice(first,end).map((d,i)=>
            button(stepText(d),action("step",i+first),h(React.Fragment,null,
                icon(d.kind,22,d.kind==="arrive"?"#d53a31":ink),
                h("span",{className:"cd-steptext"},stepText(d)),
                h("span",{className:"cd-sub"},d.meters>0?distanceText(d.meters):"")),
                "cd-step",{key:i+first,disabled:s.mode===4})));
    }
    function Floating({s,r}) {
        const pos=read(api.useValue(motion));
        const label=(key,spot,node,cls)=>spot?h("div",{key,className:"cd-float "+cls,
            style:{left:spot[0]+"%",top:spot[1]+"%"}},node):null;
        const tags=r && !s.preview && s.picking<0 && pos.tags ? s.routes.map((route,i)=>{
            const on=i===s.choice, value=s.mode===4?distanceText(route.meters):(s.theoretical?L("Ideal · "):"")+timeText(route.seconds);
            const content=h(React.Fragment,null,icon(s.mode===4?"compass":modes[s.mode],18,on?light:ink),
                h("span",null,value));
            const css="cd-bubble"+(on?" cd-bubble-on":"");
            return label("t"+i,pos.tags[i],on?h("div",{className:css},content):
                button(L("Choose {0} route",value),action("route",i),content,css),"cd-tag");
        }):null;
        const focus=pos.stopLabel;
        return h(React.Fragment,null,tags,
            s.following||s.lineView?null:label("from",pos.a,h("div",{className:"cd-dot"}),"cd-from"),
            s.lineView?null:label("to",pos.b,icon("pin",43,"#e44132"),"cd-to"),
            focus&&!s.preview?label("stop",focus.xy,h("div",{className:"cd-stop-label"},
                icon(focus.type,22,ink),txt(focus.name),h("div",{className:"cd-tip"})),"cd-station-tag"):null);
    }
    function Guide({s,r,ui}) {
        const [overview,toggle]=useState(false);
        const m=read(api.useValue(motion));
        const i=Math.max(0,Math.min(r.steps.length-1,m.step||0));
        const d=r.steps[i], next=r.steps[i+1] || d;
        const remaining=Math.max(0,r.length-(m.distance||0));
        const toNext=Math.max(0,next.at-(m.distance||0));
        const last=i===r.steps.length-1;
        const inspect=!s.playing && i>0 && !last && Math.abs(d.at-(m.distance||0))<1;
        const ride=transitGuide(r,d,next,m.distance||0);
        const header=h("div",{className:"cd-green",...ui.frame.header},
                icon(ride?ride.walking?"Walk":ride.line.type:inspect?d.kind:next.kind,46,light),
                h("div",{className:"cd-grow"},
                    h("div",{className:"cd-count"},s.theoretical?L("Ideal · "):"",ride?distanceText(ride.distance):last?L("Arrived"):inspect?L("Step {0}",i+1):distanceText(toNext)),
                    h("div",{className:"cd-turn"},ride?ride.title:inspect?stepText(d):stepText(next))),
                ui.frame.resetButton,button(L("Back to routes"),action("exit"),icon("close",23,light),"cd-round cd-glass"));
        const content=h(React.Fragment,null,
            h("div",{className:"cd-now"},
                ride?h("div",{className:"cd-grow cd-advice"},serviceBadge(ride.line,ride.walking),txt(ride.summary)):
                    txt(last?L("End of preview"):inspect?L("In {0}",distanceText(toNext))+" · "+stepText(next):stepText(d)),
                button(overview?L("Hide overview"):L("Show overview"),()=>toggle(!overview),icon("overview",20,light),"cd-round cd-glass")),
            overview?h(MapView,{s,big:false,toggle:()=>toggle(false),progress:m.cursor,guiding:true,size:ui.inline}):null,
            h("div",{className:"cd-play-row"},
                button(L("Previous step"),action("step",i-1),icon("prev"),"cd-round",{disabled:i===0}),
                button(s.playing?L("Pause preview"):L("Play preview"),action("play"),
                    icon(s.playing?"pause":"play",20,light),"cd-round cd-solid"),
                button(L("Next step"),action("step",i+1),icon("next"),"cd-round",{disabled:last}),
                h("div",{className:"cd-grow"},
                    h("div",{className:"cd-label"},L("{0} left",distanceText(remaining))),
                    h("div",{className:"cd-sub"},L("Preview · ")+(i+1)+L(" of ")+r.steps.length)),
                button(L("Exit preview"),action("exit"),L("Exit"),"cd-text")),
            h("div",{className:"cd-bar"},h("div",{style:{width:(100*(1-remaining/Math.max(1,r.length)))+"%"}})));
        return h(Panel,{ui,header,content,page:"guide",cls:r.transit?" cd-transit cd-it-guide":""});
    }

    const suggestions=api.bindValue(group,"suggestions","[]");
    function FindStreet({slot,done}) {
        const [text,setText]=useState("");
        const reply=read(api.useValue(suggestions));
        const matches=reply.term===text.trim() && Array.isArray(reply.items);
        const list=matches?reply.items:[];
        const choose=entry=>{send("street",entry.id*2+slot);done();};
        useEffect(()=>{
            const id=setTimeout(()=>api.trigger(group,"find",text),180);
            return ()=>clearTimeout(id);
        },[text]);
        return h("div",{className:"cd-find"},
            h("div",{className:"cd-searchrow"},icon("search",21),
                h("input",{type:"text",value:text,placeholder:L("Street, address, building or station"),maxLength:80,autoFocus:true,
                    "aria-label":L("Street, address or place"),onChange:e=>setText(e.target.value),onKeyDown:e=>{
                        e.stopPropagation();
                        if(e.key==="Escape")done();
                        if(e.key==="Enter" && list.length && reply.complete)choose(list[0]);
                    }}),
                round("close",L("Cancel street search"),done)),
            h("div",{className:"cd-hint"},slot?L("Choose a destination"):L("Choose a starting point")),
            list.map(entry=>button(L("Choose {0}",entry.name),()=>choose(entry),
                h(React.Fragment,null,icon(entry.detail==="Street"?"overview":entry.detail?.startsWith("Station")?"Transit":"building",20,blue),
                    h("div",{className:"cd-grow"},h("span",{className:"cd-clip"},entry.name),
                        h("span",{className:"cd-sub cd-clip"},placeDetail(entry.detail)))),"cd-street",{key:entry.id})),
            !matches||!reply.complete?h("div",{className:"cd-hint"},L("Looking up places…")):
                !list.length?h("div",{className:"cd-hint"},L("No matches. Try a street name or a number followed by the street.")):null);
    }

    // Transit uses the same city pins, camera and map as the other modes.
    const txt=(text,cls="")=>h("span",{className:"cd-clip "+cls,title:text},text);
    function serviceBadge(line,compact=false,iconOnly=false) {
        const bg=lineColor(line),fg=contrast(bg);
        const text=serviceText(line);
        return h("span",{className:"cd-service"+(iconOnly?" cd-service-symbol":compact?" cd-service-short":""),title:text,
            style:{backgroundColor:bg,color:fg}},icon(line.type,compact?17:19,fg),iconOnly?null:txt(text));
    }
    const serviceHeading=line=>h("span",{className:"cd-line-name",title:serviceText(line)},serviceText(line));
    function pageTurn(index,total,set,label=L("Page")){
        if(total<2)return null;
        const i=Math.min(index,total-1);
        return h("div",{className:"cd-paging cd-it-pages"},
            button(L("Previous ")+label,()=>set(i-1),icon("prev",17,blue),"cd-round",{disabled:i<1}),
            h("span",null,label+" "+(i+1)+L(" of ")+total),
            button(L("Next ")+label,()=>set(i+1),icon("next",17,blue),"cd-round",{disabled:i+1>=total}));
    }
    function MiniTabs({options,current,choose}) {
        return h("div",{className:"cd-it-tabs"},options.map((title,i)=>button(title,()=>choose(i),title,
            "cd-it-tab"+(current===i?" cd-it-picked":""),{key:title,"aria-pressed":current===i})));
    }
    function useServiceMap(s) {
        const raw=api.useValue(lineMap),live=api.useValue(fleet);
        const data=useMemo(()=>({...read(raw),focusedStop:s.focusedStop,shownVehicle:s.shownVehicle,
            traffic:s.traffic,trafficLayer:s.trafficLayer,mapVersion:s.mapVersion,limits:s.limits}),
            [raw,s.focusedStop,s.shownVehicle,s.traffic,s.trafficLayer,s.mapVersion,s.limits]);
        const fleetData=useMemo(()=>read(live),[live]);
        const vehicles=fleetData.line===s.lineView?fleetData.vehicles:[];
        return {data,fleetData,vehicles};
    }
    function LineWindow({s,ui}) {
        const {data,vehicles}=useServiceMap(s);
        const raw=api.useValue(directory);
        const current=useMemo(()=>read(raw).items?.find(item=>item.line.id===s.lineView)?.line,[raw,s.lineView]);
        if(!data.routes||data.id!==s.lineView)return null;
        return h(MapWindow,{s:data,ui,vehicles,title:serviceText(current||data.routes[0].transit.legs[0].line),
            close:()=>ui.expandLine(0)});
    }
    function ServiceMap({s,line,ui}) {
        const {data,vehicles,fleetData}=useServiceMap(s);
        const chosen=vehicles.find(v=>v.id===s.shownVehicle);
        if(data.id!==line.id||!data.routes)return null;
        const shape=data.routes[0];
        const usage=fleetData.capacity>0?" · "+L("{0} / {1} aboard",fleetData.riders,fleetData.capacity):"";
        const legend=vehicles.length?L("{0} in service",vehicles.length)+usage:serviceIssue(line)||L("No vehicles in service");
        return h("div",{className:"cd-line-map"},
            h("div",{className:"cd-it-between"},
                txt(L(shape.gap?"{0} partial line":"{0} line",distanceText(shape.meters))+" · "+legend,"cd-it-small"),
                button(L("Fit line in city"),action("fitLine"),h(React.Fragment,null,icon("locate",17,blue),L("Fit line")),"cd-text")),
            h(TrafficPicker,{s}),
            ui.lineBig===line.id?null:h(MapView,{s:data,big:false,toggle:()=>ui.expandLine(line.id),vehicles,size:ui.inline}),
            chosen?h("div",{className:"cd-it-between cd-vehicle-info"},
                icon(line.type,18,blue),txt(chosen.boarding?L("Boarding at {0}",chosen.next||L("Stop unavailable")):L("Next · ")+(chosen.next||L("Stop unavailable")),"cd-it-bold"),
                txt(chosen.seats>0?chosen.onboard+" / "+chosen.seats:L("In service"),"cd-it-side"),
                button(L("Recenter on vehicle"),action("showVehicle",chosen.id),icon("locate",18,blue),"cd-round"),
                round("close",L("Clear vehicle"),action("showVehicle",0))):
                vehicles.length?h("div",{className:"cd-it-small cd-line-key"},
                    icon("compass",15,blue),L("Choose a vehicle · orange means full")):null);
    }
    function NetworkSummary({lines}) {
        let vehicles=0,riders=0,waiting=0,known=false;
        for(const item of lines){
            vehicles+=item.line.vehicles;
            riders+=item.line.riders;
            for(const stop of item.stops)if(stop.waiting>=0){known=true;waiting+=stop.waiting;}
        }
        return h("div",{className:"cd-network-summary"},[
            [lines.length,lines.length===1?L("Line"):L("Lines")],[vehicles,L("Vehicles")],[riders,L("On board")],[known?waiting:"—",L("Waiting")]
        ].map(([n,title])=>h("div",{key:title},h("b",null,n),h("span",{className:"cd-it-small"},title))));
    }
    function TransitDirectory({s,small=false,ui}) {
        const raw=api.useValue(directory),data=useMemo(()=>read(raw),[raw]);
        const [view,setView]=useState(0),[q,query]=useState(""),[page,go]=useState(0);
        const lines=data.items||[];
        const key=s.lineView||0;
        const active=lines.find(item=>item.line.id===key);
        const slot=s.transitPicker>=0?s.transitPicker:s.picking===0||!s.start?0:1;
        const rows=useMemo(()=>{
            const search=q.trim().toLowerCase();
            const result=[];
            for(const item of lines) {
                const line=item.line;
                if(active && key!==line.id)continue;
                const matched=!search || matchesLine(line,search);
                if(view===1&&!active){
                    if(matched||item.stops.some(p=>p.name.toLowerCase().includes(search)))result.push({line});
                } else {
                    for(const p of item.stops){
                        if(!matched&&!p.name.toLowerCase().includes(search))continue;
                        if(!active&&(!p.active||!line.active))continue;
                        if(!active&&view===2&&p.waiting<0)continue;
                        result.push({line,stop:p});
                    }
                }
            }
            if(view===0&&!active)result.sort((a,b)=>a.stop.distance-b.stop.distance||a.stop.number-b.stop.number);
            if(view===2&&!active)result.sort((a,b)=>b.stop.waiting-a.stop.waiting||a.stop.distance-b.stop.distance);
            return result;
        },[data,q,view,key]);
        const size=small?3:active?4:6,total=Math.ceil(rows.length/size);
        const current=Math.max(0,Math.min(total-1,page)),begin=current*size;
        function list(v){setView(v);query("");if(key)send("line",0);go(0);}
        function selectLine(id){
            if(small){send("browse",slot);return;}
            send("line",id);go(0);query("");
        }
        const row=({line,stop})=>{
            if(!stop){
                const status=serviceIssue(line)||(line.interval>0?L("Every {0}",timeText(line.interval)):L("{0} vehicles",line.vehicles));
                return button(L("Open {0} stops",serviceText(line)),()=>selectLine(line.id),h(React.Fragment,null,
                    serviceBadge(line,true,true),h("div",{className:"cd-grow"},
                        serviceHeading(line),txt(stopCount(line,line.stops)+" · "+serviceHours(line)+" · "+fareText(line.fare),"cd-it-small")),
                    txt(status,"cd-it-side"),icon("next",15,blue)),"cd-it-row cd-it-line",{key:line.id});
            }
            const extra=!stop.active?L(" · Inactive"):stop.waiting>=0?" · "+L("{0} waiting",stop.waiting):"";
            const context=active?L("Stop ")+stop.number+" · "+L("{0} away",distanceText(stop.distance))+extra:view===2?
                L("{0} waiting",stop.waiting)+" · "+serviceText(line)+" · "+L("{0} away",distanceText(stop.distance)):
                serviceText(line)+" · "+L("{0} away",distanceText(stop.distance))+extra;
            return h("div",{className:"cd-it-row"+(s.focusedStop===stop.id?" cd-stop-picked":""),key:stop.id},
                button(L("Use {0} on {1}",stop.name,serviceText(line)),action("useStop",stop.id),
                    h(React.Fragment,null,active?h("span",{className:"cd-stop-n"},stop.number):serviceBadge(line,true,true),
                        h("div",{className:"cd-grow"},txt(stop.name,"cd-it-bold"),
                            txt(context,"cd-it-small cd-stop-context"))),"cd-it-take"),
                clockButton(stop),button(L("Locate {0}",stop.name),action("locateStop",stop.id),icon("locate",19,blue),"cd-round"));
        };
        const empty=!data.items?L("Loading services…"):!lines.length?L("This city has no passenger lines yet."):
            q.trim()?L("No matching stops or lines."):view===2?L("No queue data available."):L("No active stops available.");
        if(s.station>0&&!small)return h(Station,{s,slot,key:s.station});
        if(small)return h("div",{className:"cd-near"},
            lines.length?h(NetworkSummary,{lines}):null,
            h("div",{className:"cd-it-between"},h("span",{className:"cd-it-bold"},data.nearOrigin?L("Stops near your start"):L("Stops near map centre")),
                button(L("Browse stops and lines"),action("browse",slot),L("All stops & lines"),"cd-text")),
            rows.length?rows.slice(0,size).map(row):h("div",{className:"cd-hint"},empty));
        return h("div",{className:"cd-directory"},
            h("div",{className:"cd-it-between"},
                button(L("Return to trip"),action("back"),h(React.Fragment,null,icon("prev",17,blue),L("Trip")),"cd-text"),
                h(MiniTabs,{options:[L("Set start"),L("Set destination")],current:slot,choose:i=>{send("browse",i);go(0);}})),
            h("div",{className:"cd-searchrow"},icon("search",21),
                h("input",{type:"text",value:q,maxLength:80,
                    "aria-label":L("Find stops and lines"),onChange:e=>{query(e.target.value);go(0);},
                    onKeyDown:e=>{e.stopPropagation();if(e.key==="Escape")send("back");}}),
                q?round("close",L("Clear stop search"),()=>{query("");go(0);}):
                    h("span",{className:"cd-it-placeholder"},active?L("Find a stop on this line"):L("Stop, line or service type"))),
            active?h("div",{className:"cd-it-active-line"},
                h("div",{className:"cd-it-between"},button(L("Return to lines"),()=>list(1),icon("prev",18,blue),"cd-round"),
                    serviceBadge(active.line,false,true),h("div",{className:"cd-grow cd-line-title"},serviceHeading(active.line))),
                h("div",{className:"cd-it-small"},[serviceIssue(active.line),serviceHours(active.line),
                    stopCount(active.line,active.line.stops),L("{0} vehicles",active.line.vehicles),fareText(active.line.fare)].filter(Boolean).join(" · "))):
                h(MiniTabs,{options:[data.nearOrigin?L("Near start"):L("Near map centre"),L("Lines (")+lines.length+")",L("Busiest")],current:view,choose:list}),
            active?h(ServiceMap,{s,line:active.line,key,ui}):null,
            notice(s.notice)?h("div",{className:"cd-note"},notice(s.notice)):null,
            h("div",{className:"cd-it-small cd-it-inset"},view===1&&!active?L("Choose a line to see its map, vehicles and stops"):
                view===2&&!active?L("Largest queues first · clock for departures"):
                slot===0?L("Choose a start · clock for departures"):L("Choose a destination · clock for departures")),
            rows.length?rows.slice(begin,begin+size).map(row):h("div",{className:"cd-hint"},empty),
            pageTurn(current,total,go,L("Results")));
    }

    function ServiceChain({rides,unit,available,duration}) {
        const row=useRef(null);
        const [fit,setFit]=useState(rides.length);
        const names=rides.map(l=>serviceText(l.line)).join("\n");
        const shown=Math.min(Math.max(1,fit),rides.length),hidden=rides.length-shown;
        afterLayout(()=>{
            const node=row.current;
            if(!node||rides.length<2)return;
            const badges=Array.from(node.querySelectorAll(".cd-change"));
            function measureRow() {
                const room=node.getBoundingClientRect().width;
                if(!room)return;
                const widths=badges.map(el=>el.getBoundingClientRect().width/unit);
                if(widths.length!==rides.length||widths.some(w=>!(w>0)))return;
                const count=fittingServices(widths,room/unit);
                setFit(previous=>previous===count?previous:count);
            }
            measureRow();
            if(!window.ResizeObserver)return;
            const observer=new window.ResizeObserver(measureRow);
            observer.observe(node);
            for(const el of badges)observer.observe(el);
            return ()=>observer.disconnect();
        },[unit,available,duration,names,rides.length]);
        // Keep the overflow badges measurable when the panel grows. They are
        // outside the row layout and hidden from the pointer and screen readers.
        return h("div",{ref:row,className:"cd-chain cd-services"+(shown===1?" cd-single":"")},
            rides.map((leg,j)=>h("div",{key:j,className:"cd-change"+(j>=shown?" cd-offrow":""),
                "aria-hidden":j>=shown},
                j?icon("next",15,"#647387"):null,serviceBadge(leg.line,rides.length>1))),
            hidden?h("span",{className:"cd-more",style:{width:rem(moreWidth(hidden))},
                title:rides.slice(shown).map(leg=>serviceText(leg.line)).join(" → ")},
                h("span",null,"+"+hidden)):null);
    }
    function Connections({s,open,unit,width,sort,setSort,direct}) {
        const sorted=i=>{
            const ids=orderedTrips(s.routes,i);
            return direct&&i===0?ids.sort((a,b)=>Number(s.routes[a].transit.transfers>0)-Number(s.routes[b].transit.transfers>0)):ids;
        };
        const order=sorted(sort);
        const fastest=Math.min(...s.routes.map(r=>r.seconds));
        const moving=t=>t.moving??t.walkSeconds+t.rideSeconds;
        const least=Math.min(...s.routes.map(r=>moving(r.transit)));
        const choose=i=>{setSort(i);const first=sorted(i)[0];if(first!==s.choice)send("route",first);};
        return h("div",{className:"cd-connections"},
            order.length>1?h(MiniTabs,{options:[direct?L("Direct first"):L("Fastest"),L("Less walking"),L("Transfers"),L("Fare"),L("In motion")],current:sort,choose}):
                s.theoretical?null:h("div",{className:"cd-it-label"},L("Transit journey · includes waiting")),
            !s.theoretical&&sort===4?h("div",{className:"cd-sort-note"},L("Sorted by walking + riding time. Totals include waiting.")):null,
            order.map(i=>{
                const r=s.routes[i],t=r.transit,selected=i===s.choice;
                const rides=t.legs.filter(leg=>leg.line);
                const from=rides[0]?.from||s.start;
                const walk=t.walkMeters>0?L("{0} walk",distanceText(t.walkMeters)):L("At the stop");
                const sub=transferText(t.transfers)+" · "+walk+" · "+fareText(t.fare);
                const dark=selected?" cd-current":"";
                const short=moving(t)===least&&r.seconds>fastest;
                const summary=rides.map(leg=>serviceText(leg.line)).join(L(" then "));
                return h("div",{key:i,className:"cd-trip-option"+dark},
                    button(L("Select journey {0} via {1}",i+1,summary),()=>{if(selected)open();else send("route",i);},
                        h(React.Fragment,null,h("div",{className:"cd-it-between"},
                            h(ServiceChain,{rides,unit,available:width,duration:r.seconds}),
                            h("span",{className:"cd-time"+(r.seconds===fastest?" cd-best":"")},timeText(r.seconds))),
                        txt(sub,"cd-it-bold cd-it-trip-sub"),
                        h("span",{className:"cd-it-small cd-clip cd-route-times"},
                            h("span",{className:short||sort===4&&moving(t)===least?"cd-moving-best":""},L("{0} in motion",spanTime(moving(t)))),
                            " · "+L("{0} wait",spanTime(t.waitSeconds))),
                        txt(L("Board at {0}",from),"cd-it-small")),
                        "cd-it-select",{"aria-pressed":selected}),
                    button(L("View journey {0}",i+1),()=>{if(!selected)send("route",i);open();},
                        icon("next",20,blue),"cd-it-open"));
            }));
    }
    function compactTimeForBar(value){
        return locale==="de"||locale==="zh-TW"?compactTime(value):value;
    }
    function TimeBreakdown({trip}) {
        const sections=[[L("Walk"),trip.walkSeconds,"#4285e6"],[L("Wait"),trip.waitSeconds,"#e7a230"],[L("Ride"),trip.rideSeconds,"#118677"]];
        return h("div",{className:"cd-costs"},
            h("div",{className:"cd-split"},sections.map(([label,seconds,color])=>
                h("div",{key:label,style:{width:100*seconds/Math.max(1,trip.total)+"%",backgroundColor:color}}))),
            h("div",{className:"cd-it-between"},sections.map(([label,seconds,color])=>
                h("div",{key:label,className:"cd-it-metric"},h("div",{style:{backgroundColor:color}}),
                    h("span",null,label+" "),h("b",null,compactTimeForBar(spanTime(seconds)))))),
            trip.simulationSeconds>0?h(SimulationTime,{seconds:trip.simulationSeconds}):
                h("div",{className:"cd-city-time"},cityTime(trip.total)));
    }
    const clockButton=stop=>button(L("Departures at {0}",stop.name),action("departures",stop.id),icon("clock",18,blue),"cd-round");
    function ServiceNow({line,stop,current,heading,available=true,planned=false}) {
        const stats=current||line,n=stats.vehicles;
        const q=current?.waiting??stop?.waiting;
        const frequency=line.interval>0?L("Every {0}",timeText(line.interval)):L("Interval unavailable");
        const arrivals=line.active&&available&&current?.arrivals||[];
        const moments=arrivals.map((x,i)=>i===0&&current.boardingNow?L("Boarding"):x<=0?L("Due"):timeText(x));
        const paired=arrivals.length>0&&current.departures?.length===arrivals.length;
        const extended=paired&&current.boardingNow&&current.departures[0]===0;
        const selected=planned&&paired&&current.plannedIndex>=0&&current.plannedIndex<arrivals.length?current.plannedIndex:-1;
        const row=(label,times,kind)=>h("div",{className:"cd-board-row "+kind},
            h("span",{className:"cd-board-name"},label),
            times.map((value,i)=>h("span",{key:i,className:"cd-board-time"+(i===selected?" cd-planned":"")},compactTime(value))));
        const issue=!available?L("Inactive stop"):serviceIssue(line,n)||(current?.serving===0?L("No active vehicles"):"");
        const load=(name,riders,capacity)=>{
            if(!(capacity>0)||!(riders>=0))return null;
            const percent=Math.max(0,Math.min(100,Math.round(100*riders/capacity)));
            return h("div",{className:"cd-load"},
                h("div",{className:"cd-load-track"},h("div",{style:{width:percent+"%",backgroundColor:percent>90?"#ba5835":"#21806e"}})),
                h("span",{className:percent>90?"cd-limited":"cd-it-small"},name+"  "+riders+" / "+capacity+
                    (riders>=capacity?L(" · Full"):percent>90?L(" · Busy"):"")));
        };
        return h("div",{className:"cd-live-service"},
            h("div",{className:"cd-it-between"},h("b",null,heading),
                h("span",{className:issue?"cd-limited":"cd-it-small"},issue||frequency)),
            paired?h("div",{className:"cd-live-board"},
                selected>=0?row(L("From now"),moments.map((_,i)=>i===selected?L("Planned"):["1st","2nd","3rd"][i]),"cd-board-order"):null,
                row(L("Est. arrival"),moments,"cd-arrivals"),
                row(L("Est. departure"),current.departures.map((t,i)=>t>0?spanTime(t):extended&&i===0?L("Due"):L("Now")),"cd-next-departure"),
                extended?h("div",{className:"cd-wait-note"},L("Departure is due. Boarding is still in progress.")):null):
                h("div",{className:"cd-arrivals"},icon("clock",18,"#256354"),
                    txt(moments.length?L("Est. arrivals · ")+moments.join(" · "):L("Arrival times unavailable"))),
            h("div",{className:"cd-it-between cd-it-small"},
                h("span",null,q>=0?L("{0} waiting",q):L("Queue unavailable")),
                h("span",null,L(n===1?"{0} vehicle on line":"{0} vehicles on line",n))),
            arrivals.length?load(current.boardingNow?L("Boarding now"):L("Next vehicle"),current.nextRiders,current.nextCapacity):null,
            load(L("Whole line"),stats.riders,stats.capacity));
    }
    function Station({s,slot=-1}) {
        const data=read(api.useValue(departures));
        const [page,set]=useState(0);
        const {line,stop,live,next,others=[]}=data;
        const size=4,pages=Math.ceil(others.length/size),current=Math.max(0,Math.min(pages-1,page));
        const head=slot<0?null:h("div",{className:"cd-it-between"},
            button(L("Return to stops"),action("departures",0),h(React.Fragment,null,icon("prev",18,blue),L("Stops")),"cd-text"),
            h("b",null,L("Stop departures")));
        if(data.id!==s.station||data.removed||!line||!stop)return h("div",null,head,
            h("div",{className:"cd-hint"},data.removed?L("This stop has changed. Recalculate the trip."):L("Checking this stop…")));
        return h("div",{className:"cd-station"},head,
            h("div",{className:"cd-it-row cd-ride-head"},serviceBadge(line,false,true),
                h("div",{className:"cd-grow"},txt(stop.name,"cd-it-bold"),
                txt(L("Next · ")+next,"cd-it-small")),
                button(L("Locate {0}",stop.name),action("locateStop",stop.id),icon("locate",21,blue),"cd-round")),
            h("div",{className:"cd-it-small cd-platform-meta"},
                serviceHeading(line),txt(L(line.type)+" · "+serviceHours(line)+" · "+fareText(line.fare))),
            h(ServiceNow,{line,stop,current:live,heading:L("At this stop now"),available:data.available}),
            slot>=0?h("div",{className:"cd-actions"},
                button(slot===0?L("Start here"):L("End here"),action("useStop",stop.id),slot===0?L("Start here"):L("End here"),"cd-action cd-solid"),
                button(L("View in city"),action("locateStop",stop.id),L("View in city"),"cd-action cd-tint")):null,
            notice(s.notice)?h("div",{className:"cd-note"},notice(s.notice)):null,
            others.length?h("div",{className:"cd-it-between cd-it-seq-head"},h("b",null,L("Other services")),
                h("span",{className:"cd-it-small"},L("Within 125 m"))):null,
            others.slice(current*size,(current+1)*size).map(other=>{
                const status=other.available===false?L("Inactive stop"):serviceIssue(other.line);
                return button(L("Departures for {0} at {1}",serviceText(other.line),other.stop.name),action("departures",other.stop.id),
                    h(React.Fragment,null,serviceBadge(other.line,true),
                        h("div",{className:"cd-grow"},txt(other.stop.name,"cd-it-bold"),
                            txt(status||L("Next · ")+other.next,"cd-it-small")),
                        txt(other.same?L("Same stop"):distanceText(other.distance),"cd-it-side"),icon("next",17,blue)),
                    "cd-it-row cd-it-line",{key:other.stop.id});
            }),
            pageTurn(current,pages,set,L("Services")),
            h("div",{className:"cd-hint"},others.length?L("Nearby distances are straight-line estimates. Use a trip to check the walk."):L("No other passenger services within 125 m.")));
    }
    function PlannedWait({leg}){
        const source={boarding:L("Boarding now"),live:L("Live estimate"),interval:L("Service interval"),
            average:L("Stop average"),frequency:L("Typical wait"),unknown:L("No timing data")}[leg.waitBasis];
        if(!source)return null;
        const arrival=leg.untilArrival;
        const wait=leg.wait;
        let note;
        if(arrival>=0){
            if(wait<=0)note=leg.waitBasis==="boarding"&&!leg.readyIn?L("Board now. Departure is due."):
                L("Due to leave as you reach the stop. This connection is tight.");
            else if(arrival===0)note=L(leg.readyIn>0?"Boarding when you reach the stop. Leaves {0} later.":
                "Boarding now. Leaves in {0}.",spanTime(wait));
            else note=L(leg.readyIn>0?"Arrives {0} after you":"Arrives in {0}",spanTime(arrival))+
                (wait>arrival?" · "+L(wait-arrival>=60?"{0} at the stop":"{0} boarding",spanTime(wait-arrival)):"");
        }else if(leg.waitBasis==="interval")note=L("Estimated from the last departure and the service interval.");
        else if(leg.waitBasis==="average")note=L("Based on recent waits at this stop.");
        else if(leg.waitBasis==="frequency")note=L("Half the service interval. No live departure could be matched.");
        else note=L("No wait included. Departure time is unavailable.");
        return h("div",{className:"cd-plan-wait"},
            h("div",{className:"cd-it-between"},h("b",null,(arrival>=0?L("Wait at stop"):L("Planned wait"))+
                    (leg.waitBasis==="unknown"?"":" · "+(wait===0?L("No wait"):spanTime(wait)))),
                h("span",null,source)),
            leg.waitReason==="full"?h("div",{className:"cd-wait-note"},L("The vehicle boarding now is full.")):
                leg.waitReason==="early"&&leg.readyIn>0?h("div",{className:"cd-wait-note"},
                    L("You reach the stop in {0}, after an earlier departure.",spanTime(leg.readyIn))):null,
            h("div",{className:"cd-wait-note"},note));
    }
    function RideSpeeds({leg}){
        const speeds=leg.speeds;
        if(!speeds||!(speeds.limit>0&&speeds.peak>0&&leg.seconds>0))return null;
        const bus=leg.line.type==="Bus"||leg.line.type==="Trolleybus";
        const label=leg.line.type||"Train";
        const vehicle=column<0?label.toLowerCase():L(label);
        const basis={boarding:L("Boarding now"),expected:L("Expected {0}",vehicle),fleet:L("Fleet estimate"),
            line:L("Line model"),estimate:L("Estimated {0}",vehicle)}[speeds.basis]||L("Fleet estimate");
        const stat=(label,value)=>h("div",{className:"cd-speed-stat"},
            h("span",null,label),h("b",null,value,h("span",null," km/h")));
        const average=Math.round(leg.meters*3.6/leg.seconds);
        return h("div",{className:"cd-ride-speeds"},
            h("div",{className:"cd-it-between"},h("b",null,L("{0} speeds",L(label))),h("span",null,basis)),
            h("div",{className:"cd-speed-stats"},
                stat(L("Ride average"),average),stat(L("Possible peak"),speeds.peak),
                stat(speeds.basis==="estimate"?L("Assumed limit"):L("{0} limit",L(label)),speeds.limit)),
            h("div",{className:"cd-speed-note"},
                speeds.assumedRates?L("Acceleration and braking are estimated."):L("Includes acceleration and braking."),
                speeds.partial?(bus?L(" Some road limits are unavailable."):L(" Some track limits are unavailable.")):""));
    }
    function RideDetail({s,leg}) {
        const stops=leg.stops||[];
        const line=leg.line;
        const now=read(api.useValue(conditions));
        const live=Array.isArray(now)&&now.find(x=>x.line===line.id&&x.stop===stops[0]?.id);
        return h("div",{className:"cd-ride-detail"},
            h("div",{className:"cd-it-row cd-ride-head"},serviceBadge(line,false,true),
                h("div",{className:"cd-grow"},serviceHeading(line),
                    txt(L(line.type)+" · "+serviceHours(line)+" · "+L("{0} ticket",fareText(line.fare)),"cd-it-small")),
                h("b",null,spanTime(leg.seconds))),
            h("div",{className:"cd-city-time"},leg.simulationSeconds>0?L("Simulation ")+timeText(leg.simulationSeconds)+
                elapsedText(leg.simulationSeconds):cityTime(leg.seconds),
                line.type==="Bus"||line.type==="Tram"?(leg.measuredStops?" · "+L(leg.measuredStops===1?"{0} timed segment":"{0} timed segments",leg.measuredStops):L(" · Estimated ride")):"",
                leg.trafficSeconds>0?L(" · Includes {0} extra for slow traffic",timeText(leg.trafficSeconds)):""),
            !s.theoretical&&leg.waitBasis?h(PlannedWait,{leg}):null,
            leg.speeds?h(RideSpeeds,{leg}):null,
            h(ServiceNow,{line,stop:stops[0],current:live,heading:L("At boarding stop now"),
                planned:!s.theoretical&&leg.untilArrival>=0}),
            h("div",{className:"cd-stop-sequence"},
                h("div",{className:"cd-it-between cd-it-seq-head"},h("b",null,stopCount(line,Math.max(0,stops.length-1))+" · "+distanceText(leg.meters)),
                    h("span",{className:"cd-it-small"},L("From boarding"))),
                stops.map((p,i)=>{
                    const first=i===0,last=i===stops.length-1;
                    const label=first?L("Board"):last?L("Get off"):L("Stop ")+p.number;
                    const waiting=(first?live?.waiting:live?.queues?.[p.id])??p.waiting;
                    return h("div",{key:p.id+"-"+i,className:"cd-it-between"+(s.focusedStop===p.id?" cd-stop-picked":"")},
                        button(L("Locate {0}",p.name),action("locateStop",p.id),h(React.Fragment,null,
                        h("span",{className:"cd-rail"},
                            h("span",{className:"cd-it-line-path",style:{backgroundColor:lineColor(line),top:first?"50%":"0",bottom:last?"50%":"0"}}),
                            h("span",{className:"cd-it-station"+(first||last?" cd-major":"")})),
                        h("div",{className:"cd-grow"},
                            txt(p.name,first||last?"cd-it-bold":""),txt(label+(waiting>=0?" · "+L("{0} waiting",waiting):""),"cd-it-small")),
                        h("span",{className:"cd-it-side"},first?L("Start"):"+"+spanTime(p.seconds)),icon("locate",16,blue)),
                        "cd-it-call"),clockButton(p));
                }),
                stops.length<2?h("div",{className:"cd-hint"},L("Stop sequence unavailable for this ride.")):null),
            h("div",{className:"cd-hint"},s.theoretical?L("Waiting is excluded. Clocks show live arrivals."):
                leg.waitBasis?L("Select a stop clock to see current arrivals."):
                L("Planned wait {0} · select a clock to see arrivals at that stop.",spanTime(leg.wait))));
    }
    function WalkDetail({leg,r,index}) {
        const steps=r.steps.map((d,i)=>({d,i})).filter(({d})=>d.kind!=="arrive"&&d.kind!=="board"&&d.segment>=leg.first&&d.segment<=leg.last);
        return h("div",{className:"cd-it-walk-detail"},
            h("div",{className:"cd-it-row cd-ride-head"},icon("Walk",28,blue),h("div",{className:"cd-grow"},
                txt(L("Walk to {0}",leg.to||L("the stop")),"cd-it-bold"),txt((leg.from||L("Starting point"))+" · "+distanceText(leg.meters),"cd-it-small")),
                h("b",null,spanTime(leg.seconds))),
            steps.map(({d,i})=>button(stepText(d),action("step",i),
                h(React.Fragment,null,icon(d.kind,21,ink),h("div",{className:"cd-steptext"},stepText(d)),
                    h("span",{className:"cd-it-small"},distanceText(d.meters))),"cd-step",{key:i})),
            !steps.length?h("div",{className:"cd-hint"},L("Use the dotted path in the overview to find this connection.")):null,
            button(L("Show walk in city"),action("walkLocation",index),h(React.Fragment,null,icon("locate",18,blue),L("Show walk in city")),"cd-text"));
    }
    function Timeline({r,pick}) {
        const trip=r.transit;
        return h("div",{className:"cd-journey"},
            h("div",{className:"cd-it-between cd-it-total"},
                h("span",null,timeText(r.seconds)),
                h("div",{className:"cd-it-side"},distanceText(r.meters)+" · "+transferText(trip.transfers)+" · "+fareText(trip.fare))),
            h(TimeBreakdown,{trip}),
            !trip.complete||r.gap?h("div",{className:"cd-note"},L("Parts of this trip have missing stops or geometry.")):null,
            trip.legs.map((leg,index)=>{
                if(!leg.line){
                    const transfer=index>0 && index<trip.legs.length-1;
                    const title=transfer?L("Transfer walk"):L("Walk");
                    return button(L("Walking directions to {0}",leg.to),()=>pick(index),h(React.Fragment,null,
                        h("span",{className:"cd-walk-mark"},icon("Walk",23,blue)),
                        h("div",{className:"cd-grow"},txt(title+" · "+distanceText(leg.meters),"cd-it-bold"),
                            txt(L("To {0}",leg.to||L("the next stop")),"cd-it-small")),
                        h("b",null,spanTime(leg.seconds)),icon("next",18,blue)),"cd-it-walk",{key:index});
                }
                const n=leg.stops.length-1;
                const next=leg.stops[1]?.name;
                const longHold=leg.untilArrival>=0&&leg.wait-leg.untilArrival>=60;
                const waitText=leg.waitBasis==="unknown"?L("Wait unknown"):leg.wait===0?L("No wait"):
                    longHold?(leg.untilArrival===0?(leg.readyIn>0?L("Boarding on arrival"):L("Boarding now")):
                    L(leg.readyIn>0?"Arrives {0} after you":"Arrives {0} from now",spanTime(leg.untilArrival))):
                    L(leg.untilArrival>=0?"{0} to depart":"{0} wait",spanTime(leg.wait));
                return button(L("Ride details for {0}",serviceText(leg.line)),()=>pick(index),h(React.Fragment,null,
                    h("div",{className:"cd-it-between"},h("div",{className:"cd-chain"+(serviceText(leg.line).length>15?" cd-ride-long":"")},
                        serviceBadge(leg.line),txt(next?L("Next · ")+next:serviceHours(leg.line),"cd-it-small")),
                        h("b",null,spanTime(leg.seconds))),
                    h("div",{className:"cd-rail-row"},h("div",{className:"cd-it-track",style:{backgroundColor:lineColor(leg.line)}},
                        h("div",{className:"cd-rail-start"}),h("div",{className:"cd-rail-end"})),
                        h("div",{className:"cd-grow"},
                            txt(leg.from||L("Boarding stop"),"cd-it-bold"),
                            txt((n>0?stopCount(leg.line,n):L("Stops unavailable"))+" · "+waitText+" · "+fareText(leg.line.fare),"cd-it-small"),
                            txt(leg.to||L("Alighting stop"),"cd-it-bold")),
                        icon("next",18,blue)),
                    longHold?h("div",{className:"cd-hold-note"},icon("clock",15,"#456376"),
                        h("span",null,L("{0} at the stop before departure",spanTime(leg.wait-leg.untilArrival)))):null),"cd-it-ride",{key:index});
            }));
    }
    function TripDetail({s,r,back,big,enlarge,collapse,ui}) {
        const [legIndex,pick]=useState(-1);
        const positions=useRef({});
        const leg=r.transit.legs[legIndex];
        const short=ui.box.w-(ui.frame.resetButton?36:0)-(big&&ui.reveal?36:0)<348;
        const title=short?(s.station?L("Departures"):leg?leg.line?L("Ride"):L("Walk"):L("Journey")):
            s.station?L("Stop departures"):leg?leg.line?L("Ride details"):L("Walking directions"):L("Journey details");
        const header=h("div",{className:"cd-head",...ui.frame.header},
                round("prev",s.station?L("Return to ride"):leg?L("Return to journey"):L("Return to route choices"),
                    s.station?action("departures",0):()=>leg?pick(-1):back()),
                h("div",{className:"cd-title"},title),
                big?ui.reveal:null,ui.frame.resetButton,round("min",L("Collapse directions"),collapse),round("close",L("Close directions"),action("close")));
        const content=h(React.Fragment,null,
            h("div",{className:"cd-it-trip-ends"},txt(s.start),icon("next",15,"#697786"),txt(s.end)),
            s.theoretical&&!s.station?h(Theory,{s,r,compact:true}):null,
            !s.theoretical&&!s.station&&!leg&&ui.planner?h(PlanDepartures,{planner:ui.planner}):null,
            s.station?h(Station,{s,key:s.station}):leg?leg.line?h(RideDetail,{s,leg}):h(WalkDetail,{leg,r,index:legIndex}):h(Timeline,{r,pick}));
        const footer=h("div",{className:"cd-it-tools"},
            button(L("Fit trip in the city"),action("fit"),h(React.Fragment,null,icon("locate",18,blue),L("Fit route")),"cd-text"),
            button(L("Toggle journey map"),()=>enlarge(!big),h(React.Fragment,null,icon("overview",18,blue),big?L("Hide map"):L("Map")),"cd-text"+(big?" cd-tint":"")),
            button(L("Preview trip"),action("play"),h(React.Fragment,null,icon("compass",19,light),L("Preview")),"cd-action cd-solid"));
        return h(Panel,{ui,header,content,footer,positions,cls:" cd-transit cd-trip-detail",page:[s.choice,s.station,legIndex].join("/")});
    }

    const sheetData=api.bindValue(group,"stationSheet","{}");
    const accessData=api.bindValue(group,"walkingAccess","{}");
    const pathData=api.bindValue(group,"walkingPath","{}");
    let nextSheet=0;
    const stamp=()=>nextSheet=nextSheet%100000000+1;
    const request=(name,data)=>api.trigger(group,name,JSON.stringify(data));
    function useInspector(s,visible){
        const [record,setRecord]=useState(null),[choice,select]=useState(null);
        const [run,setRun]=useState(null),[budget,setBudget]=useState(900),[picked,setPicked]=useState(null);
        const v=record?.version,sequence=record?.sequence;
        const raw=api.useValue(sheetData),scan=api.useValue(accessData),path=api.useValue(pathData);
        const sheet=useMemo(()=>read(raw),[raw]),coverage=useMemo(()=>read(scan),[scan]),trace=useMemo(()=>read(path),[path]);
        const matches=!!record&&v===s.mapVersion&&visible;
        const current=matches&&sheet.sequence===sequence?sheet:null;
        const active=matches&&!current?.applied;
        const data=run&&coverage.sequence===run.sequence?coverage:null;
        const route=picked&&run&&trace.sequence===run.sequence&&trace.site===picked[6]?trace:null;
        function start(members){
            const id=stamp();
            setRecord({sequence:id,version:s.mapVersion,members});
            select(null);setRun(null);setPicked(null);
            request("stationRequest",[s.mapVersion,id,0,...members]);
        }
        function close(){
            if(record)request("stationRequest",[v,sequence,-1]);
            setRecord(null);select(null);setRun(null);setPicked(null);
        }
        function back(){
            if(run){request("walkingRequest",{});setRun(null);setPicked(null);}
            else close();
        }
        function calculate(from){
            if(!choice)return;
            const job={sequence:stamp(),token:choice.token,id:choice.id,line:choice.line||0,from,seconds:900};
            setPicked(null);setRun(job);request("walkingRequest",job);
        }
        function inspect(lot){
            setPicked(lot);
            request("walkingTrace",lot?{sequence:run.sequence,site:lot[6]}:{});
        }
        useEffect(()=>{if(record&&(!matches||current?.applied))close();},[matches,current?.applied]);
        useEffect(()=>{
            if(!active||!window.addEventListener)return;
            const handle=e=>{
                if(e.key!=="Escape"||e.defaultPrevented)return;
                e.preventDefault();e.stopPropagation();
                if(picked)inspect(null);else back();
            };
            window.addEventListener("keydown",handle);
            return ()=>window.removeEventListener("keydown",handle);
        },[active,sequence,run,picked]);
        return {active,current,start,choice,select,back,close,run,calculate,budget,setBudget,picked,inspect,data,route,
            refresh:()=>start(record.members),apply:slot=>request("stationRequest",[v,sequence,1,choice.token,slot])};
    }

    const bandColors=["#067766","#2075db","#8656c3","#94a3b6"];
    const bandIndex=t=>t<0?3:t<=300?0:t<=600?1:t<=900?2:3;
    function walkHit(lots,tx,mx,my,budget){
        const [x,z]=tx.world(mx,my);
        let best=null,distance=Infinity;
        for(const lot of lots||[]){
            const [px,pz,a,b,c,d,,seconds]=lot;
            if(seconds<0)continue;
            const u=x-px,v=z-pz,det=a*d-b*c,ds=(u*u+v*v)*tx.scale*tx.scale;
            const inside=Math.abs(det)>.00001&&Math.abs(d*u-c*v)<=Math.abs(det)&&Math.abs(a*v-b*u)<=Math.abs(det);
            // An uncoloured, checked lot is useful for investigating detours.
            // Require a direct hit. Keep the touch margin for coloured lots.
            if(seconds>budget&&!inside)continue;
            const value=inside?(seconds<=budget?-1:0)-1/(1+ds):ds;
            if((inside||ds<=49)&&value<distance){best=lot;distance=value;}
        }
        return best;
    }
    function WalkPaint({explore:e,tx,density}){
        const ref=useRef(null);
        const {data,budget,choice,route,picked,run}=e;
        afterLayout(()=>{
            const c=ref.current?.getContext("2d");
            if(!tx||!c||!choice)return;
            c.clearRect(0,0,ref.current.width,ref.current.height);
            c.save();c.scale(density,density);
            const x=tx.x,y=tx.y;
            if(run){
                const lots=data?.lots||[];
                const groups=[[],[],[],[]];
                for(const lot of lots){
                    const [u,v,,,,,,time]=lot;
                    if(time>budget||x(u)<-70||x(u)>tx.w+70||y(v)<-70||y(v)>tx.h+70)continue;
                    groups[bandIndex(time)].push(lot);
                }
                for(const k of [3,2,1,0]){
                    if(!groups[k].length)continue;
                    c.fillStyle=bandColors[k];c.globalAlpha=k===3?.42:.84;c.beginPath();
                    for(const [px,pz,a,b,i,j] of groups[k]){
                        if(tx.scale*Math.max(Math.hypot(a,b),Math.hypot(i,j))<1.5){
                            c.rect(x(px)-1.4,y(pz)-1.4,2.8,2.8);continue;
                        }
                        c.moveTo(x(px-a-i),y(pz-b-j));c.lineTo(x(px+a-i),y(pz+b-j));
                        c.lineTo(x(px+a+i),y(pz+b+j));c.lineTo(x(px-a+i),y(pz-b+j));c.closePath();
                    }
                    c.fill();
                }
                c.globalAlpha=1;
                if(route?.lines?.length){
                    c.beginPath();c.lineCap="round";c.lineJoin="round";
                    for(const l of route.lines){
                        const i=l.length===9?1:0;
                        c.moveTo(x(l[i]),y(l[i+1]));
                        c.bezierCurveTo(x(l[i+2]),y(l[i+3]),x(l[i+4]),y(l[i+5]),x(l[i+6]),y(l[i+7]));
                    }
                    c.lineWidth=7;c.strokeStyle="#ffffff";c.stroke();
                    c.lineWidth=3.8;c.strokeStyle="#093886";c.stroke();
                }
            }
            function dot(px,pz,col){
                c.beginPath();c.arc(x(px),y(pz),7,0,Math.PI*2);
                c.fillStyle=col;c.fill();c.strokeStyle="#ffffff";c.lineWidth=2.6;c.stroke();
            }
            if(picked)dot(picked[0],picked[1],"#b72d33");
            dot(data?.x??choice.x,data?.z??choice.z,choice.color||"#132f55");
            c.restore();
        },[tx,density,choice,data,route,picked,run,budget]);
        return tx?h("canvas",{ref,className:"cd-walk-paint",width:Math.ceil(tx.w*density),height:Math.ceil(tx.h*density),"aria-hidden":true}):null;
    }
    function StationExplorer({ui,s,e,overview,collapse}){
        const {current:d,choice,run,data,picked,route,budget}=e;
        const blocked=choice?.available===false;
        const platform=!!choice?.line;
        const useTransit=platform&&(s.mode===0||s.mode===3);
        const chooseable=choice&&!blocked&&!(platform&&s.pickMode===1);
        const header=h("div",{className:"cd-head",...ui.frame.header},
            round("prev",run?L("Back to station"):L("Return to trip"),e.back),
            txt(run?L("Walking access"):L("Lines & platforms"),"cd-title"),
            overview?null:ui.reveal,ui.frame.resetButton,round("refresh",run?L("Recheck walking access"):L("Reload station"),run?()=>e.calculate(run.from):e.refresh),
            round("min",L("Collapse directions"),collapse),round("close",L("Close station details"),e.close));
        function option(p,nearby=false){
            const on=choice?.token===p.token,service=!!p.line;
            const heading=service?p.service:p.name;
            let label=service?(p.next?L("Next · ")+p.next:L("Stop ")+p.ordinal):nearby?L("Nearby entrance"):L("Station entrance");
            if(service&&p.next&&p.ordinal&&calls.some(g=>g.calls.some(c=>c.token!==p.token&&c.service===p.service&&c.next===p.next)))
                label=L("Stop ")+p.ordinal+" · "+p.next;
            if(service&&p.available===false)label=L("Stop unavailable");
            else if(service&&(!p.active||p.offHours))label+=L(" · Off service");
            return button((service?p.service:L("Entrance"))+" · "+label,()=>e.select(p),
                h(React.Fragment,null,
                    service?serviceBadge({...p,name:p.service},true):icon("Walk",22,blue),
                    h("div",{className:"cd-grow"},service?null:txt(heading,"cd-label"),
                        txt(label,"cd-hub-next")),
                    icon(on?"check":"next",17,on?blue:"#71859a")),
                "cd-hub-option"+(on?" cd-hub-chosen":""),{key:p.token,"aria-pressed":on});
        }
        const calls=d?.platforms||[],entries=d?.entrances||[];
        const shortTitle=platform?choice.service+" · "+(choice.next||choice.name):choice?.name;
        const foot=!run&&choice&&!notice(d?.error)?h("div",{className:"cd-hub-foot"},
            txt(shortTitle,"cd-label"),
            blocked?txt(L("This platform is unavailable."),"cd-sub"):h(React.Fragment,null,
            chooseable?h("div",{className:"cd-actions"},
                [0,1].map(i=>button(useTransit?(i?L("End transit here"):L("Start transit here")):(i?L("End here"):L("Start here")),()=>e.apply(i),
                    useTransit?(i?L("End transit here"):L("Start transit here")):(i?L("End here"):L("Start here")),"cd-action cd-tint",{key:i,disabled:!!s.busy}))):
                txt(L("Choose an entrance to set a building pin."),"cd-sub"),
            button(L("Walking access"),()=>e.calculate(false),h(React.Fragment,null,icon("Walk",19,light),L("Walking access")),
                "cd-action cd-solid cd-hub-start",{disabled:!!s.busy}))):null;
        function access(){
            const bands=[0,0,0];
            for(const lot of data?.lots||[]){const k=bandIndex(lot[7]);if(k<3)bands[k]++;}
            const within=bands.reduce((a,b,i)=>a+(i<budget/300?b:0),0);
            const progress=data?.total?Math.min(100,data.checkedCount/data.total*100):0;
            const pending=!data||!!data.running;
            const duration=route?.seconds??picked?.[7];
            const traceText=notice(route?.notice)||(duration===0?L("At entrance"):
                L("{0} walk",timeText(duration||0))+(route?.meters?" · "+distanceText(route.meters):"")+
                (duration>budget?L(" · Outside limit"):"")+(route?"":L(" · Tracing path…")));
            return h(React.Fragment,null,
                txt(shortTitle,"cd-sub"),
                h("div",{className:"cd-it-tabs"},[false,true].map(from=>button(from?L("From station"):L("To station"),
                    ()=>{if(run.from!==from)e.calculate(from);},from?L("From station"):L("To station"),
                    "cd-hub-filter"+(from===run.from?" cd-hub-on":""),{key:String(from),"aria-pressed":run.from===from}))),
                h("div",{className:"cd-range-summary"},h("span",null,L("{0} buildings",within)),
                    h("span",null,L("Within {0} min",budget/60))),
                h("div",{className:"cd-hub-bands"},[300,600,900].map((b,i)=>button(L("Within {0} minutes",b/60),
                    ()=>e.setBudget(b),
                    h(React.Fragment,null,h("span",{className:"cd-hub-bar",style:{backgroundColor:bandColors[i]}}),
                        h("span",null,["0–5","5–10","10–15"][i]+minuteSuffix()),h("span",{className:"cd-label"},bands[i])),
                    "cd-hub-band"+(b===budget?" cd-hub-on":""),{key:b,"aria-pressed":b===budget}))),
                overview,
                picked?h("div",{className:"cd-hub-trace"},h("div",{className:"cd-grow"},
                    txt(route?.name||L("Selected building"),"cd-label"),
                    txt(traceText,"cd-sub")),
                    round("close",L("Clear walking path"),()=>e.inspect(null))):h("div",{className:"cd-hint"},L("Select a checked building to trace its walk.")),
                pending?h("div",{className:"cd-hub-progress"},h("div",{style:{width:progress+"%"}})):null,
                h("div",{className:"cd-hub-status"},h("div",{className:"cd-grow"},
                    txt(!data?L("Checking nearby entrances…"):L("{0} / {1} checked",data.checkedCount,data.total)+(data.limited?L(" · nearest only"):""),"cd-label"),
                    txt(L("{0} unknown (grey) · {1} outside limit",data?.unknown||0,Math.max(0,(data?.checkedCount||0)-(data?.unknown||0)-within)),"cd-sub")),
                    pending?button(L("Cancel walking analysis"),e.back,L("Cancel"),"cd-text"):null),
                notice(data?.notice)?h("div",{className:"cd-note"},notice(data.notice)):null,
                h("div",{className:"cd-hint"},L("Nearby lots within 1.4 km · Recheck after edits.")));
        }
        const content=h(React.Fragment,null,
            txt(d?.name||L("Station details"),"cd-hub-title"),
            run?access():!d?h("div",{className:"cd-hint"},L("Looking up platforms…")):notice(d.error)?
                h("div",{className:"cd-note"},notice(d.error)):h(React.Fragment,null,overview,
                d.stale?h("div",{className:"cd-note"},L("Some stops changed. Refresh the map for current options.")):null,
                h("div",{className:"cd-hint"},L("Choose an entrance or a service direction.")),
                entries.map(p=>option(p,p.nearby)),
                calls.map((p,i)=>h("div",{className:"cd-hub-group",key:p.id},
                    txt((p.nearby?L("Nearby · "):"")+(p.name===d.name?L("Stop group ")+(i+1):p.name),"cd-hub-caption"),
                    p.calls.map(c=>option(c)))),
                !calls.length?h("div",{className:"cd-hint"},L("No passenger lines found at this entrance.")):null));
        return h(Panel,{ui,header,content,footer:foot,cls:" cd-transit cd-hub",page:run?"access":"station"});
    }
    // @planner-components
    function Directions() {
        setLanguage(api.useValue(gameLanguage));
        const raw=api.useValue(model);
        const s=useMemo(()=>read(raw),[raw]);
        const [collapsed,collapse]=useState(false), [big,enlarge]=useState(false);
        const [details,showSteps]=useState(false), [finder,find]=useState(-1);
        const [sort,setSort]=useState(0),choicePositions=useRef({});
        const [rangeMenu,toggleRange]=useState(false);
        useEffect(()=>{
            try{
                const value=Number(window.localStorage.getItem(rangeKey));
                if(value>=1&&value<=3)send("cameraRange",value);
            }catch(_){}
        },[]);
        function changeRange(value){
            try{window.localStorage.setItem(rangeKey,String(value));}catch(_){}
            send("cameraRange",value);
        }
        const r=s.open && s.routes && s.routes[s.choice];
        const observing=s.mode===4, viewing=!!(r && s.preview);
        const transit=s.mode===1, browsing=transit&&s.transitPicker>=0, journey=transit&&r&&r.transit;
        const ui=useWindows(s.open&&!collapsed,viewing?"guide":"panel",transit);
        const hub=useInspector(s,!!s.open&&!collapsed&&!viewing&&!browsing&&!observing);
        ui.explore=hub;
        const planner=usePlanTools(s,r);
        ui.planner=planner;
        useEffect(()=>{
            if(!journey){choicePositions.current={};setSort(0);}
        },[!!journey,s.start,s.end]);
        const [lineBig,expandLine]=useState(0);
        ui.lineBig=lineBig;ui.expandLine=expandLine;
        useEffect(()=>{if(!browsing||s.lineView!==lineBig)expandLine(0);},[browsing,s.lineView]);
        useEffect(()=>{
            if(!s.open || s.picking>=0 || s.loadingTheory || (!r&&!s.busy))showSteps(false);
            if(!s.open || (observing&&!r))enlarge(false);
            if(!s.open || observing) find(-1);
            if(!s.open){collapse(false);toggleRange(false);geometry=null;groundCache=null;lastViewport=null;}
        },[s.open,s.picking,!!r,observing,s.busy,s.loadingTheory]);
        function select(i) {send("route",i);showSteps(false);}
        const hasMap=!!r || (!observing&&!!s.mapVersion&&!!s.limits);
        const secondary=!s.open||collapsed||viewing?null:browsing?
            lineBig&&s.lineView===lineBig&&!s.station?h(LineWindow,{s,ui}):null:
            hasMap&&big&&finder<0?h(MapWindow,{s,ui,title:planner.title||(hub.active&&hub.run?L("Walking access"):s.theoretical?L("Theoretical best route"):r?L("Route overview"):L("City overview")),close:()=>enlarge(false)}):null;
        const wasVisible=useRef(false);
        afterLayout(()=>{
            ui.rememberMap(!!secondary);
            if(secondary&&!wasVisible.current)ui.showMap();
            wasVisible.current=!!secondary;
        },[!!secondary]);
        const minimize=()=>{collapse(true);find(-1);send("cancel");};
        const active=!!s.open&&!collapsed;
        const launch=h(Launcher,{active,parked:!!s.open&&collapsed,
            eta:collapsed&&r&&!observing?(s.theoretical?L("Ideal · "):"")+timeText(r.seconds)+" · "+distanceText(r.meters):"",
            label:viewing?L("Exit preview"):active?L("Hide directions"):L("Open directions"),
            activate:!s.open?action("open"):viewing?action("exit"):collapsed?()=>collapse(false):minimize});
        const shell=child=>ui.wrap(h(React.Fragment,null,launch,child),secondary);
        if(!s.open)return shell(null);
        if(viewing)return shell(h(React.Fragment,null,h(Floating,{s,r}),h(Guide,{s,r,ui})));
        if(planner.page&&!collapsed){
            const map=big||!hasMap?null:h(MapView,{s,big:false,planner,size:{...ui.inline,stretch:false,height:ui.maxHeight<650?166:213},toggle:()=>enlarge(true)});
            const component=planner.page==="options"?RouteEditor:planner.page==="connections"?ConnectionsPanel:ComparisonsPanel;
            return shell(h(component,{s,r,ui,planner,initial:planner.page,overview:map,back:planner.back,
                showPaths:planner.showPaths,collapse:minimize}));
        }
        if(hub.active){
            const height=hub.run?limit((ui.fixed?ui.box.h:ui.maxHeight)-470,160,246):174;
            const map=big?null:h(MapView,{s,big:false,explore:hub,size:{...ui.inline,stretch:false,height},toggle:()=>enlarge(true)});
            return shell(h(StationExplorer,{ui,s,e:hub,overview:map,collapse:minimize}));
        }
        if(journey && details && !browsing&&!collapsed)return shell(h(React.Fragment,null,
            h(Floating,{s,r}),h(TripDetail,{s,r,big,enlarge,ui,back:()=>showSteps(false),collapse:minimize,key:s.choice})));
        const headWidth=ui.box.w-(ui.frame.resetButton?36:0)-(secondary&&ui.reveal?36:0);
        const title=observing?L("Live path"):transit?headWidth<342?L("Transit"):L("Public transit"):
            headWidth<306?L("Routes"):L("Directions");
        const header=h("div",{className:"cd-head",...ui.frame.header},
            icon("grip",18,"#617d99"),h("div",{className:"cd-title cd-clip"},title),
            secondary?ui.reveal:null,ui.frame.resetButton,
            button(L("City camera zoom range"),()=>toggleRange(!rangeMenu),icon("range",21,rangeMenu?blue:ink),
                "cd-round"+(rangeMenu?" cd-tint":""),{"aria-expanded":rangeMenu}),
            !observing && (s.start||s.end||transit)?round("refresh",L("Recalculate routes"),action("refresh")):null,
            round("min",L("Collapse directions"),minimize),
            round("close",L("Close directions"),action("close")));
        const tabs=h("div",{className:"cd-modes"},modes.map((name,i)=>{
            const eta=modeEstimate(s,i);
            return button(L(name),()=>{send("mode",i);showSteps(false);find(-1);},
                h(React.Fragment,null,icon(name,23,s.mode===i?blue:"#465567"),h("span",null,L(name)),
                    eta?h("span",{className:"cd-mode-time"},eta):null),
                "cd-mode"+(s.mode===i?" cd-mode-on":"")+(eta?" cd-mode-timed":""),{key:name,"aria-pressed":s.mode===i});
        }));
        const status=notice(s.notice)?h("div",{className:"cd-note"},notice(s.notice)):null;
        const hint=s.picking===2?h("div",{className:"cd-hint"},L("Zoom in and click a moving vehicle or resident.")):
            s.picking===0||s.picking===1?h(PickKind,{s}):
            !r&&!s.busy&&!notice(s.notice)&&!observing?h("div",{className:"cd-hint"},L("Click a place on the map to plan a trip.")):null;
        const next=observing && r && !r.gap && r.steps[1];
        const labels=observing && r?h("div",{className:"cd-observed"},
            h("div",{className:"cd-label cd-clip"},s.start),
            h("div",{className:"cd-sub cd-clip"},s.end==="End of current path"?L("Following the current path"):L("Toward {0}",s.end)),
            next&&s.following?h("div",{className:"cd-live-next"},icon(next.kind,29,light),
                h("div",{className:"cd-grow"},h("div",{className:"cd-label"},distanceText(next.at)),
                    h("div",null,stepText(next)))):null):null;
        const summary=r?h("div",{className:"cd-summary"},
            button(L("Fit trip in the city"),action("fit"),h(React.Fragment,null,icon("locate",18,blue),L("Fit route")),"cd-text"),
            transit?button(L("Browse stops and lines"),action("browse",s.picking===0?0:1),
                h(React.Fragment,null,icon("Transit",17,blue),L("Stops & lines")),"cd-text"):null,
            button(L("Clear trip"),action("clear"),L("Clear"),"cd-text")):null;
        const overview=hasMap&&!big?h(MapView,{s,big:false,explore:hub,size:r?ui.inline:{...ui.inline,height:transit?222:260},
            toggle:()=>enlarge(true)}):null;
        const timing=r && !observing?h("div",{className:"cd-hint cd-estimate"},
            s.theoretical?(transit?L("No traffic or waiting. Favors fewer transfers."):L("Clear roads. Includes turns and braking.")):
            r.gap?L("Some route geometry is unavailable."):transit?
                (s.approach?L("Using a walkable approach near the stop."):s.estimates?.[2]>0 && s.estimates[2]<r.seconds?L("Walking is {0} faster.",timeText(r.seconds-s.estimates[2])):L("Estimates include walking, waiting and riding.")) :
                s.mode===0?driveEstimate(r):L("Estimated travel time")):null;
        const footer=r&&!s.loadingTheory?h("div",{className:"cd-actions"},
            button(journey?L("Show journey details"):details?L("Show routes"):L("Show directions"),()=>showSteps(!details),
                h(React.Fragment,null,icon(details?"overview":"steps",19,blue),journey?L("Journey details"):details?L("Routes"):L("Steps")),"cd-action cd-tint"),
            observing?button(s.following?L("Stop following"):L("Follow traveller"),action("follow"),
                h(React.Fragment,null,icon("locate",19,light),s.following?L("Stop following"):L("Follow")),"cd-action cd-solid"):
                button(L("Preview trip"),action("play"),h(React.Fragment,null,icon("compass",19,light),L("Preview")),"cd-action cd-solid")):null;
        const zoomOptions=rangeMenu?h("div",{className:"cd-camera"},
            h("div",{className:"cd-camera-top"},L("City camera"),
                s.cameraAvailable===false?txt(L("Unavailable"),"cd-muted"):
                [1,2,3].map(value=>{
                    const selected=(s.cameraRange||3)===value;
                    return button(value===1?L("Restore standard city zoom"):L("Extend city zoom to {0}×",value),
                        ()=>changeRange(value),value===1?L("Standard"):value+"×","cd-zoom-choice"+(selected?" cd-on":""),
                        {key:value,"aria-pressed":selected});
                })),
            h("div",{className:"cd-camera-help"},s.cameraAvailable===false?
                L("The current camera controls its own zoom range."):L("Scroll over the city to zoom. This also works with Directions closed."))):null;
        const content=h(React.Fragment,null,zoomOptions,tabs,
            browsing?h(TransitDirectory,{s,ui}):observing?labels:finder>=0?h(FindStreet,{slot:finder,done:()=>find(-1)}):h(Fields,{s,find:i=>{send("cancel");find(i);}}),
            finder>=0||browsing?null:h(React.Fragment,null,hint,status,
                s.busy?h("div",{className:"cd-hint"},transit?L("Checking passenger lines and connections…"):r?L("Checking alternative routes…"):L("Finding a route…")):null,
                summary,h(PlanActions,{s,r,planner,ui}),r&&!s.theoretical&&(s.mode===0||observing||transit)?h(TrafficPicker,{s}):null,overview,
                !observing?h(Theory,{s,r,compact:details}):null,
                !details&&!observing?h(MoreRoutes,{s}):null,
                journey?h(Connections,{s,unit:ui.screen.unit,width:ui.box.w,sort,setSort,direct:planner.data.preferences?.preferDirect,open:()=>showSteps(true)}):r?(details?h(Steps,{key:s.choice,route:r,s}):h(RouteCards,{s,select})):
                    transit&&!s.busy?h(TransitDirectory,{s,small:true,ui}):null,
                r&&!r.gap&&(s.mode===0||transit)?h(SimulationTime,{seconds:r.simulationSeconds,
                    normal:s.theoretical?r.normalSimulationSeconds:0}):null,timing,
                journey&&!s.theoretical?h(PlanDepartures,{planner}):null,footer,
                !r && (s.start || s.end) && !observing?button(L("Clear pins"),action("clear"),L("Clear pins"),"cd-text cd-clear"):null,
                h("div",{className:"cd-inspect"},
                    button(L("Inspect selection"),action("inspect"),h(React.Fragment,null,icon("locate",18,blue),
                        observing?L("Inspect another traveller"):L("Inspect traveller")),"cd-text"),
                    s.picking>=0?button(L("Stop picking pins"),action("cancel"),L("Cancel"),"cd-text"):null)));
        const panel=h(Panel,{ui,header,content,cls:transit?" cd-transit":"",
            positions:!browsing&&finder<0?choicePositions:null,
            page:[s.mode,browsing,s.lineView,s.station,details,finder,!!r].join("/")});
        return shell(h(React.Fragment,null,h(Floating,{s,r}),collapsed?null:panel));
    }
    // Fail locally if a future game change breaks one of our screens. Never
    // retry on a timer or unmount the rest of the game's React tree.
    if(!React.Component){registry.append("Game",Directions);return;}
    class DirectionsBoundary extends React.Component {
        constructor(props){super(props);this.state={failed:false};}
        static getDerivedStateFromError(){return {failed:true};}
        componentDidCatch(error){
            try{send("close");}catch(_){}
            if(typeof console!=="undefined"&&console.warn)console.warn("City Directions panel closed",String(error));
        }
        render(){
            if(!this.state.failed)return h(Directions);
            return h("div",{className:"cd-root"},h(Launcher,{label:L("Reopen directions"),activate:()=>{
                this.setState({failed:false});
                send("open");
            }}));
        }
    }
    registry.append("Game",DirectionsBoundary);
}
