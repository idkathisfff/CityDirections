const editorBinding=api.bindValue(group,"editor","{}");
    const defaultPrefs={maxTransfers:-1,maxWalk:-1,maxLegWalk:-1,excludeLine:0,allowed:[],preferDirect:false};
    const filtered=p=>!!(p&&(p.maxTransfers>=0||p.maxWalk>=0||p.maxLegWalk>=0||p.excludeLine>0||p.allowed?.length||p.preferDirect));
    const plannerTitles={options:"Route options",why:"Why this route?",saved:"Saved places & trips",connections:"Departures & transfers"};
    const editorModes={via:"Via",visits:"Stops",park:"Park & ride",filters:"Transit"};
    const editorNames={via:"Driving through point",visits:"Ordered stops",park:"Park and ride",filters:"Transit preferences"};
    const editorInk=["#175dd3","#007465","#6952be","#bf5642"];
    function usePlanTools(s,r){
        const raw=api.useValue(editorBinding);
        const data=useMemo(()=>read(raw),[raw]);
        const [page,setPage]=useState(""),[view,pan]=useState(null),[paths,showPaths]=useState(null);
        const [kind,setKind]=useState("via"),[onward,setOnward]=useState(1),[points,setPoints]=useState([]);
        const [history,record]=useState([]),[replacing,replace]=useState(null),[sequence,setSequence]=useState(0);
        const [hint,setHint]=useState("");
        const editing=page==="options"&&kind!=="filters";
        const ready=!!(s.start&&s.end&&!s.busy&&!s.loadingTheory&&!s.loadingMore);
        const result=sequence&&data.sequence===sequence?data:null;
        const solved=!!(result?.legs?.length&&!result.running&&result.seconds>0);
        const reset=()=>{pan(null);showPaths(null);record([]);setPoints([]);setSequence(0);replace(null);setHint("");};
        const back=()=>{
            if(page==="options")request("editorRequest",{action:"clear"});
            setPage("");reset();
        };
        function open(which){
            reset();
            if(s.picking>=0)send("cancel");
            if(which==="options"){
                setKind(s.mode===1?"filters":s.mode===0?"via":"visits");
                setOnward(1);request("editorRequest",{action:"catalog"});
            }
            setPage(which);
        }
        function changeKind(k){
            if(k===kind)return;
            request("editorRequest",{action:"clear"});
            reset();setKind(k);setOnward(1);
        }
        function plan(next,connection=onward){
            setHint("");replace(null);setPoints(next);
            if(!next.length){
                request("editorRequest",{action:"clear"});setSequence(0);return;
            }
            const id=stamp();setSequence(id);
            request("editorRequest",{sequence:id,action:"plan",version:s.mapVersion,kind,
                mode:kind==="visits"?s.mode:0,onward:connection,points:next.map(p=>({x:p.x,z:p.z,id:p.id||0,dwell:p.dwell||0}))});
        }
        function change(next,connection=onward){
            record(history.slice(-11).concat([{points,onward,view}]));
            setOnward(connection);plan(next,connection);
        }
        function undo(){
            if(!history.length)return;
            const old=history[history.length-1];
            record(history.slice(0,-1));pan(old.view);setOnward(old.onward);plan(old.points,old.onward);
        }
        function put(point,index=null){
            if(!ready){setHint("Choose a start and destination first.");return;}
            const i=kind==="visits"?(index??replacing??points.length):0;
            if(i>=3){setHint("Select a stop to move it, or remove one first.");return;}
            const next=points.slice();
            if(next.some((p,j)=>j!==i&&Math.hypot(p.x-point.x,p.z-point.z)<3)){
                setHint("That point is already in the list.");return;
            }
            next[i]={...point,dwell:points[i]?.dwell??(kind==="park"?90:0)};
            change(next);
        }
        function mapPick(scene,x,z,index,scale){
            if(!ready)return;
            let place=kind!=="via"?lotAt(scene,x,z):null;
            if(kind==="park"){
                let nearest=null,dist=16;
                for(const p of data.parking||[]){
                    if(p.active===false)continue;
                    if(place?.id===p.id){nearest=p;break;}
                    const d=Math.hypot(p.x-x,p.z-z)*scale;
                    if(d<dist){nearest=p;dist=d;}
                }
                if(!nearest){setHint("Select a parking symbol or choose a facility from the list.");return;}
                place=nearest;
            }
            put(place?{x:place.x,z:place.z,id:place.id,name:place.name}:{x,z,id:0},index);
        }
        useEffect(()=>{
            if(page&&(!s.open||s.preview||s.transitPicker>=0&&s.mode===1))back();
        },[s.open,s.preview,s.transitPicker,s.mode,page]);
        useEffect(()=>{
            if(!page||!window.addEventListener)return;
            const handle=e=>{
                if(e.key!=="Escape"||e.defaultPrevented)return;
                e.preventDefault();e.stopPropagation();
                if(replacing!=null)replace(null);else back();
            };
            window.addEventListener("keydown",handle);
            return ()=>window.removeEventListener("keydown",handle);
        },[page,replacing]);
        const overlay=useMemo(()=>{
            const lines=[];
            if(paths){
                if(paths.before?.length)lines.push({lines:paths.before,dash:true,color:"#86519b"});
                if(paths.after?.length)lines.push({lines:paths.after,color:blue});
            }else if(solved){
                for(const leg of result.legs)if(leg.lines?.length)
                    lines.push({lines:leg.lines,color:editorInk[leg.mode]||blue});
            }
            if(!lines.length)return null;
            const bounds=routeBounds(lines);
            return {lines,bounds:Number.isFinite(bounds.l)?bounds:null};
        },[paths,solved,result]);
        const handles=result?.points?.length===points.length?result.points:points;
        return {page,open,back,finish:()=>{setPage("");reset();},title:L(plannerTitles[page]),view,pan,overlay,showPaths,editing,kind,changeKind,onward,points,handles,
            undo,canUndo:history.length>0,change,put,mapPick,replace,replacing,ready,result,solved,hint,
            waiting:!!(sequence&&(!result||result.running)),data,filtered:filtered(data.preferences)};
    }

    function PlanActions({s,r,planner,ui}){
        if(s.mode===4)return r?button(L("Track this trip"),()=>planner.open("connections"),L("Track this trip"),"cd-text"):null;
        const compact=ui.box.w<(locale==="de"?505:locale==="ja"?410:380);
        const entry=(page,marker,name,short)=>button(L(plannerTitles[page]),()=>planner.open(page),
            h(React.Fragment,null,icon(marker,16,blue),txt(compact?short:name)),"cd-pa-link",
            {disabled:!!s.loadingTheory});
        return h("div",{className:"cd-pa-toolbar"},
            entry("options","tune",planner.filtered?L("Options •"):L("Route options"),planner.filtered?L("Options •"):L("Options")),
            r&&!r.gap?entry("why","clock",L("Why this route?"),L("Why?")):null,
            entry("saved","bookmark",L("Saved"),L("Saved")));
    }
    function PlanDepartures({planner}){
        return button(L("Departures and transfers"),()=>planner.open("connections"),
            h(React.Fragment,null,icon("clock",18,blue),txt(L("Departures & transfers")),icon("next",17,blue)),"cd-pa-depart");
    }
    function PlannerPaint({plan,previewPin,tx,density}){
        const ref=useRef(null);
        const points=plan.handles,overlay=plan.overlay;
        afterLayout(()=>{
            const c=ref.current?.getContext("2d");if(!c)return;
            c.clearRect(0,0,ref.current.width,ref.current.height);
            c.save();c.scale(density,density);c.lineCap="round";c.lineJoin="round";
            const {x,y}=tx;
            const ends=[];
            // Some builds of the game UI do not expose Canvas line dashes.
            // Keep the baseline distinguishable on those hosts as well.
            function dashedCurve(l,i){
                let a=x(l[i]),b=y(l[i+1]);
                const ex=x(l[i+6]),ey=y(l[i+7]);
                const n=limit(Math.ceil(Math.hypot(ex-a,ey-b)/3),5,512);
                for(let j=1;j<=n;j++){
                    const t=j/n,u=1-t;
                    const coord=k=>u*u*u*l[k]+3*u*u*t*l[k+2]+3*u*t*t*l[k+4]+t*t*t*l[k+6];
                    const nx=x(coord(i)),ny=y(coord(i+1));
                    let remaining=Math.hypot(nx-a,ny-b);
                    while(remaining>0.001){
                        const step=Math.min(remaining,9-phase),f=step/remaining;
                        a+=(nx-a)*f;b+=(ny-b)*f;
                        if(drawing)c.lineTo(a,b);else c.moveTo(a,b);
                        remaining-=step;phase+=step;
                        if(phase>=8.999){phase=0;drawing=!drawing;}
                    }
                }
            }
            let phase=0,drawing=true;
            if(overlay)for(const segment of overlay.lines){
                c.beginPath();
                let first,last;
                for(const l of segment.lines){
                    if(l.length<8)continue;
                    const i=l.length===9?1:0;
                    if(!first)first=[x(l[i]),y(l[i+1])];
                    last=[x(l[i+6]),y(l[i+7])];
                    c.moveTo(x(l[i]),y(l[i+1]));
                    if(segment.dash&&!c.setLineDash)dashedCurve(l,i);
                    else c.bezierCurveTo(x(l[i+2]),y(l[i+3]),x(l[i+4]),y(l[i+5]),...last);
                }
                if(!first)continue;
                ends.push([first,last]);
                if(c.setLineDash)c.setLineDash(segment.dash?[9,9]:[]);
                c.lineWidth=segment.dash?11:8;c.strokeStyle="#ffffff";c.stroke();
                c.lineWidth=segment.dash?8:4.8;c.strokeStyle=segment.color;c.stroke();
            }
            if(c.setLineDash)c.setLineDash([]);
            function mark(x,y,color,r){
                c.beginPath();c.arc(x,y,r,0,Math.PI*2);c.fillStyle=color;c.fill();
                c.lineWidth=2.2;c.strokeStyle="#ffffff";c.stroke();
            }
            if(ends.length){
                mark(...ends[0][0],ink,6);
                mark(...ends[ends.length-1][1],"#c52827",7);
            }
            const symbols={
                P:[-3,5,-3,-5,1,-5,3,-3,3,-1,1,1,-3,1],
                1:[-2,-3,0,-5,0,5],2:[-3,-3,-2,-5,2,-5,3,-3,3,-1,-3,5,3,5],
                3:[-3,-5,3,-5,0,0,2,0,3,2,3,3,1,5,-2,5,-3,4]
            };
            function badge(p,label,color,r){
                const px=x(p.x),py=y(p.z);
                if(px<-r||py<-r||px>tx.w+r||py>tx.h+r)return;
                mark(px,py,color,r);
                const path=symbols[label];if(!path)return;
                c.beginPath();c.moveTo(px+path[0],py+path[1]);
                for(let i=2;i<path.length;i+=2)c.lineTo(px+path[i],py+path[i+1]);
                c.lineWidth=2;c.strokeStyle="#fff";c.stroke();
            }
            if(plan.editing&&plan.kind==="park"){
                const cells=new Set();
                for(const p of plan.data.parking||[]){
                    if(p.active===false)continue;
                    const key=Math.floor(x(p.x)/24)+"/"+Math.floor(y(p.z)/24);
                    if(!cells.has(key)){badge(p,"P","#48627e",10);cells.add(key);}
                }
            }
            if(previewPin&&points[previewPin.index]){
                const p=points[previewPin.index];c.beginPath();c.moveTo(x(p.x),y(p.z));c.lineTo(x(previewPin.x),y(previewPin.z));
                c.strokeStyle="#004caa";c.lineWidth=2.5;c.stroke();
            }
            points.forEach((p,i)=>badge(previewPin?.index===i?previewPin:p,plan.kind==="park"?"P":String(i+1),plan.replacing===i?"#8846a8":"#006954",13));
            c.restore();
        },[points,tx,density,overlay,plan.data.parking,plan.replacing,plan.kind,previewPin]);
        if(!plan.editing&&!overlay)return null;
        return h("canvas",{ref,className:"cd-walk-paint",width:Math.ceil(tx.w*density),height:Math.ceil(tx.h*density),"aria-hidden":true});
    }

    const optText=(label,fn,active=false,extra={})=>button(label,fn,label,"cd-opt-chip"+(active?" cd-opt-selected":""),{"aria-pressed":active,...extra});
    const optCaption=t=>h("div",{className:"cd-opt-caption"},t);
    function OptSearch({label,value,change}){
        return h("div",{className:"cd-searchrow"},
            icon("search",18,blue),h("input",{type:"text",value,placeholder:label,maxLength:75,
                "aria-label":label,onChange:e=>change(e.target.value),onKeyDown:e=>e.stopPropagation()}),
            value?round("close",L("Clear search"),()=>change("")):null);
    }
    function TransitOptions({prefs,set,lines}){
        const [query,type]=useState(""),[linePicker,toggle]=useState(false);
        const types=[...new Set(lines.map(l=>l.type))].sort();
        const match=lines.filter(l=>l.name.toLowerCase().includes(query.toLowerCase())).slice(0,32);
        const update=(field,value)=>set({...prefs,[field]:value});
        const limitRow=(name,field,values,unit)=>h(React.Fragment,null,optCaption(name),
            h("div",{className:"cd-opt-chips"},values.map(n=>{
                const label=n<0?L("Any"):unit?distanceText(n):String(n);
                return optText(label,()=>update(field,n),prefs[field]===n,{key:n,"aria-label":name+" "+label});
            })));
        function toggleType(kind){
            let next=prefs.allowed.length?prefs.allowed.slice():types.slice();
            if(next.includes(kind)){if(next.length===1)return;next=next.filter(t=>t!==kind);}
            else next.push(kind);
            update("allowed",next.length===types.length?[]:next);
        }
        const excluded=lines.find(l=>l.id===prefs.excludeLine);
        return h(React.Fragment,null,
            h("div",{className:"cd-opt-help"},L("Applies to transit searches, including onward rides. Other modes keep their own routes.")),
            optCaption(L("Service types")),
            types.length?h("div",{className:"cd-opt-chips"},types.map(t=>{
                const on=!prefs.allowed.length||prefs.allowed.includes(t);
                return button(L("Include {0}",L(t)),()=>toggleType(t),h(React.Fragment,null,icon(t,16,on?blue:ink),txt(L(t))),
                    "cd-opt-chip"+(on?" cd-opt-selected":""),{key:t,"aria-pressed":on});
            })):h("div",{className:"cd-opt-help"},L("All available services")),
            limitRow(L("Maximum transfers"),"maxTransfers",[-1,0,1,2,3,4]),
            limitRow(L("Total walking"),"maxWalk",[-1,300,600,1000,2000],true),
            limitRow(L("Longest single walk"),"maxLegWalk",[-1,150,300,600,1000],true),
            button(L("Prefer a direct service"),()=>update("preferDirect",!prefs.preferDirect),
                h(React.Fragment,null,txt(L("Prefer a direct service")),icon(prefs.preferDirect?"check":"plus",18,blue)),
                "cd-opt-row"+(prefs.preferDirect?" cd-opt-selected":""),{"aria-pressed":prefs.preferDirect}),
            button(L("Choose line to exclude"),()=>toggle(!linePicker),h(React.Fragment,null,txt(L("Exclude a line")),
                txt(excluded?.name||(prefs.excludeLine?L("Unavailable"):L("None")),"cd-opt-value"),icon("next",15,blue)),"cd-opt-row"),
            linePicker?h(React.Fragment,null,h(OptSearch,{label:L("Find a line"),value:query,change:type}),
                optText(L("Allow all lines"),()=>{update("excludeLine",0);toggle(false);},!prefs.excludeLine),
                match.map(l=>button(L("Exclude {0}",l.name),()=>{update("excludeLine",l.id);toggle(false);},
                    h(React.Fragment,null,serviceBadge(l,true),txt(L(l.type),"cd-sub")),"cd-opt-row",{key:l.id})),
                match.length?null:h("div",{className:"cd-opt-help"},L("No matching line."))):null);
    }
    function EditorLeg({leg,number}){
        const [expanded,toggle]=useState(false);
        const rides=(leg.journey?.legs||[]).filter(l=>l.line);
        const details=leg.journey?.legs||leg.steps||[];
        return h("div",{className:"cd-opt-leg"},
            button(L("Leg {0} details",number),()=>toggle(!expanded),h(React.Fragment,null,
                icon(modes[leg.mode],19,editorInk[leg.mode]||blue),
                h("div",{className:"cd-grow"},txt(leg.to||L(modes[leg.mode]),"cd-label"),
                    txt(L(modes[leg.mode])+" · "+distanceText(leg.meters)+(rides.length?" · "+rides.map(l=>serviceText(l.line)).join(" / "):""),"cd-sub")),
                txt(timeText(leg.seconds),"cd-label"),icon(expanded?"prev":"next",15,blue)),"cd-opt-row",{"aria-expanded":expanded}),
            expanded?details.map((item,i)=>h("div",{key:i,className:"cd-opt-detail"},
                item.line?h(React.Fragment,null,serviceBadge(item.line,true),txt((item.from||L("Board"))+" → "+(item.to||L("Get off")),"cd-sub")):
                txt(item.text?stepText(item):L("Walk to {0}",item.to||leg.to),"cd-sub"),
                txt(item.seconds>0?timeText(item.seconds):item.meters>0?distanceText(item.meters):"","cd-sub"))):null,
            leg.dwell>0?h("div",{className:"cd-opt-help"},L("+ {0} at this stop",timeText(leg.dwell))):null);
    }
    function RouteEditor({s,r,ui,planner:p,overview,back,collapse}){
        const [draft,setDraft]=useState(null),[query,type]=useState(""),[pickLot,list]=useState(false);
        const [visibleLots,showLots]=useState(24);
        const prefs=draft||{...defaultPrefs,...p.data.preferences};
        const {kind,result,points,solved}=p;
        const filter=kind==="filters",parking=kind==="park",visits=kind==="visits";
        const head=h("div",{className:"cd-head",...ui.frame.header},round("prev",L("Back to directions"),back),
            txt(L("Route options"),"cd-title"),ui.reveal,ui.frame.resetButton,
            round("min",L("Collapse directions"),collapse),round("close",L("Close directions"),action("close")));
        const choices=(s.mode===0?["via","visits","park","filters"]:["visits","filters"]);
        function update(index,fields){p.change(points.map((pt,i)=>i===index?{...pt,...fields}:pt));}
        function shift(i,d){
            const copy=points.slice();[copy[i],copy[i+d]]=[copy[i+d],copy[i]];p.change(copy);
        }
        function stop(point,i){
            const title=result?.points?.[i]?.name||point.name||(parking?L("Parking facility"):kind==="via"?L("Through point"):L("Stop ")+(i+1));
            const hold=+point.dwell||0,step=parking?10:30;
            return h("div",{className:"cd-opt-stop",key:i},
                h("div",{className:"cd-opt-flex"},h("div",{className:"cd-opt-num"},parking?"P":i+1),
                    button(L("Move stop {0}",i+1),()=>parking?list(true):p.replace(p.replacing===i?null:i),
                        txt(title),"cd-opt-name"+(p.replacing===i?" cd-opt-selected":"")),
                    visits&&i>0?round("prev",L("Move stop {0} earlier",i+1),()=>shift(i,-1)):null,
                    visits&&i<points.length-1?round("next",L("Move stop {0} later",i+1),()=>shift(i,1)):null,
                    round("close",L("Remove stop {0}",i+1),()=>p.change(points.filter((_,j)=>j!==i)))),
                kind==="via"?null:h("div",{className:"cd-opt-flex cd-opt-hold"},
                    txt(parking?L("Parking allowance"):L("Time at stop"),"cd-sub"),
                    button(L("Reduce stop {0} time",i+1),()=>update(i,{dwell:Math.max(0,hold-step)}),"−","cd-opt-step",{disabled:hold<=0}),
                    txt(hold?timeText(hold):L("None"),"cd-opt-duration"),
                    button(L("Increase stop {0} time",i+1),()=>update(i,{dwell:hold+step}),"+","cd-opt-step",{disabled:hold>=3600})));
        }
        const lots=p.data.parking||[];
        const matching=lots.filter(l=>l.name.toLowerCase().includes(query.toLowerCase()));
        const distance=p=>s.originPin?Math.hypot(p.x-s.originPin[0],p.z-s.originPin[1]):0;
        matching.sort((a,b)=>Number(a.active===false)-Number(b.active===false)||distance(a)-distance(b));
        const parkList=parking&&p.ready?h(React.Fragment,null,
            h("div",{className:"cd-opt-chips"},[1,2].map(mode=>optText(mode===1?L("Then transit"):L("Then walk"),
                ()=>p.change(points,mode),p.onward===mode,{key:mode}))),
            button(L("Find a parking facility"),()=>list(!pickLot),h(React.Fragment,null,icon("parking",18,blue),txt(L("Find parking")),txt(String(lots.length),"cd-sub")),"cd-opt-row"),
            pickLot?h(React.Fragment,null,h(OptSearch,{label:L("Parking facility"),value:query,change:type}),
                matching.slice(0,visibleLots).map(l=>button(L("Park at {0}",l.name),()=>{p.put(l);list(false);type("");},
                    h(React.Fragment,null,txt(l.name),txt(l.active===false?L("Closed"):s.originPin?L("{0} away",distanceText(Math.hypot(l.x-s.originPin[0],l.z-s.originPin[1]))):L("Select"),"cd-sub")),
                    "cd-opt-row",{key:l.id,disabled:l.active===false,"data-facility":l.id})),
                matching.length>visibleLots?button(L("More parking facilities"),()=>showLots(n=>n+24),
                    L("Show more parking (")+(matching.length-visibleLots)+")","cd-text"):null,
                !matching.length?h("div",{className:"cd-opt-help"},L("No matching facilities.")):null):null):null;
        const help=!p.ready?L("Choose your origin and destination in Directions first."):
            parking?(solved?L("Choose another P to compare a different facility."):L("Select a P on the map or find a facility below. Space, internal access and fees are unverified.")):
            p.replacing!==null?L("Click a new position for stop {0}.",p.replacing+1):
            visits?(points.length===3?L("Select a stop to replace it. Arrows change the order."):L("Click the map to add up to three stops in order. Drag a number to move it.")):
            L("Click a road to pass through it without stopping. Drag the numbered point to adjust.");
        const content=h(React.Fragment,null,
            h("div",{className:"cd-opt-tabs"},choices.map(k=>optText(L(editorModes[k]),()=>{p.changeKind(k);list(false);type("");},k===kind,
                {key:k,"aria-label":L(editorNames[k])}))),
            filter?h(TransitOptions,{prefs,set:setDraft,lines:p.data.lines||[]}):
                h(React.Fragment,null,
                    p.ready?h("div",{className:"cd-it-trip-ends"},txt(s.start),icon("next",15,"#697786"),txt(s.end)):null,
                    h("div",{className:"cd-opt-help"},help),
                    p.ready?overview:null,
                    parkList,
                    p.hint?h("div",{className:"cd-note"},L(p.hint)):null,
                    points.map(stop),
                    p.waiting?h("div",{className:"cd-hint"},L("Checking each leg…")):null,
                    notice(result?.notice)?h("div",{className:solved?"cd-opt-help":"cd-note"},notice(result.notice)):null,
                    solved?h(React.Fragment,null,
                        h("div",{className:"cd-opt-total"},txt(timeText(result.seconds),"cd-opt-eta"),txt(distanceText(result.meters),"cd-label")),
                        result.simulationSeconds>0?h(SimulationTime,{seconds:result.simulationSeconds}):null,
                        result.legs.map((l,i)=>h(EditorLeg,{leg:l,number:i+1,key:result.sequence+"-"+i}))):null));
        function apply(reset){
            request("editorRequest",reset?{action:"reset"}:{action:"preferences",preferences:prefs});
            // The preference command is the only request in this frame.
            p.finish();
        }
        const footer=h("div",{className:"cd-actions cd-opt-footer"},
            filter?button(L("Reset transit preferences"),()=>apply(true),L("Reset"),"cd-action cd-tint"):
                button(L("Undo last edit"),p.undo,L("Undo"),"cd-action cd-tint",{disabled:!p.canUndo}),
            filter?button(L("Apply transit preferences"),()=>apply(false),L("Apply"),"cd-action cd-solid"):
                button(L("Return to original trip"),back,L("Original trip"),"cd-action cd-solid"));
        return h(Panel,{ui,header:head,content,footer,cls:" cd-transit cd-route-editor",page:"editor-"+kind});
    }
