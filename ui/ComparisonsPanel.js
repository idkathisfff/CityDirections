const comparisonData=api.bindValue(group,"comparisons","{}");

    // Round once for display, after doing the comparison in the same units.
    function cmpTime(n){
        if(!Number.isFinite(n)||n<0)return "—";
        const whole=Math.round(n),seconds=whole%60,minutes=Math.floor(whole/60),hours=Math.floor(minutes/60);
        if(minutes===0)return seconds+" sec";
        return (hours?hours+"h ":"")+minutes%60+"m"+(seconds?" "+seconds+"s":"");
    }
    function cmpClock(minute){
        if(!Number.isFinite(minute))return "—";
        const pad=v=>(v<10?"0":"")+v;
        return pad(Math.floor(minute/60))+":"+pad(minute%60);
    }
    function cmpDelta(n){
        return Math.abs(n)<.5?"Same time":cmpTime(Math.abs(n))+(n<0?" faster":" slower");
    }
    function cmpChange(row){
        return row.after&&row.before?row.after.seconds-row.before.seconds:null;
    }
    function cmpStats(list){
        const deltas=list.map(cmpChange).filter(n=>n!==null).sort((a,b)=>a-b);
        const n=deltas.length,mid=Math.floor(n/2);
        return {count:n,median:n?(deltas[mid]+deltas[n-1-mid])*.5:0,
            failures:list.filter(r=>r.checkedNow&&!r.after).length};
    }

    function ComparisonsPanel({s,r,ui,back,overview,collapse,initial,showPaths}){
        const [page,setPage]=useState(initial==="why"?"why":"trips"),[order,setOrder]=useState(0);
        const [form,setForm]=useState(null),[name,setName]=useState(""),[reverse,toggle]=useState(false);
        const [view,setView]=useState(0),[confirm,ask]=useState(false);
        const id=useRef(null);
        if(id.current===null)id.current=stamp();
        const raw=api.useValue(comparisonData),reply=useMemo(()=>read(raw),[raw]);
        const board=reply?.sequence===id.current?reply:null;
        const rows=board?.trips||[],places=board?.places||[],reason=board?.why;
        const busy=!board||board.busy,selected=rows.find(row=>row.id===board?.focus);
        function post(verb,data={}){
            ask(false);
            request("tripRequest",{sequence:id.current,verb,mapVersion:s.mapVersion,choice:s.choice,...data});
        }
        useEffect(()=>{
            post(initial==="why"?"why":"list");
            return ()=>request("tripRequest",{sequence:id.current,verb:"close"});
        },[]);
        useEffect(()=>{if(board?.applied)back();},[board?.applied]);
        const hasExplanation=page==="why"&&reason;
        const mapData=hasExplanation?reason:page==="trips"&&!form&&selected?board.paths:null;
        const mapKey=mapData?(hasExplanation?"explain":"saved"+selected.id):"";
        const onePath=!!(hasExplanation?reason.same:selected?.same);
        useEffect(()=>{
            if(!mapData){showPaths(null);return;}
            showPaths({key:mapKey+"-"+view,
                before:view===2||onePath?[]:mapData.before||[],
                after:view===1&&!onePath?[]:onePath?mapData.before:mapData.after||[]});
        },[mapData,view,mapKey,onePath]);
        function leave(){
            if(form){setForm(null);return;}
            if(selected&&page==="trips"){post("focus",{id:0});return;}
            if(page!=="why"&&initial==="why"){setPage("why");post("why");return;}
            back();
        }
        const canSave=r&&!r.gap&&!s.busy&&!s.loadingMore&&!s.loadingTheory;
        function create(kind,slot=0){
            setName("");toggle(false);setForm({kind,slot});
        }
        function submit(){
            if(busy||!form)return;
            post(form.kind,{slot:form.slot,name:name.trim(),reverse:form.kind==="save"&&reverse,
                fromWhy:page==="why"&&!!reason&&!reason.theoretical});
            setPage(form.kind==="place"?"places":"trips");setForm(null);setView(0);
        }
        function tab(next){
            setPage(next);post("list");setForm(null);setView(0);
        }
        const title=form?form.kind==="save"?"Save trip":"Save place":page==="why"?"Why this route?":
            page==="places"?"Saved places":selected?"Compare trip":"Saved trips";
        const header=h("div",{className:"cd-head",...ui.frame.header},
            round("prev","Back from comparisons",leave),txt(title,"cd-title"),
            overview?null:ui.reveal,ui.frame.resetButton,
            round("min","Collapse directions",collapse),round("close","Close comparisons",back));
        const note=text=>h("div",{className:"cd-hint"},text);
        const label=text=>txt(text,"cd-label");
        const sub=text=>txt(text,"cd-sub");
        const stack=(...parts)=>h("div",{className:"cd-cmp-stack"},...parts);
        const line=(...parts)=>h("div",{className:"cd-cmp-line"},...parts);
        const card=(...parts)=>h("div",{className:"cd-cmp-card"},...parts);
        const actionButton=(text,fn,primary=false,disabled=false)=>button(text,fn,text,
            "cd-action "+(primary?"cd-solid":"cd-tint"),{disabled:!!disabled});
        const link=(text,fn,disabled=false)=>button(text,fn,text,"cd-text",{disabled:!!disabled});
        const pair=(...parts)=>h("div",{className:"cd-actions"},...parts);
        function choices(items,current,pick){
            return h("div",{className:"cd-cmp-tabs"},items.map((t,i)=>button(t,()=>pick(i),t,
                "cd-cmp-pill"+(current===i?" cd-cmp-on":""),{key:i,"aria-pressed":i===current})));
        }
        const session=note("Saved in this city until you exit or load a save.");
        function mapBlock(first,second){
            const pair=mapData?.before?.length&&mapData?.after?.length&&!onePath;
            return stack(pair?choices(["Both paths",first,second],view,setView):null,overview,pair?
                line(h("span",{className:"cd-cmp-old"},"Dashed · "+first),h("span",{className:"cd-cmp-new"},"Solid · "+second)):null);
        }
        function comparisonTable(a,b,first,second,mode){
            const transit=mode===1;
            const item=(text,x,y)=>h("div",{className:"cd-cmp-row"},
                h("span",{className:"cd-cmp-key"},text),txt(x),b?txt(y):null);
            return card(item("",first,second),
                item("Journey",cmpTime(a.seconds),cmpTime(b?.seconds)),
                a.clear>0||b?.clear>0?item("Clear trip",a.clear>0?cmpTime(a.clear):"—",b?.clear>0?cmpTime(b.clear):"—"):null,
                item("Distance",distanceText(a.meters),b?distanceText(b.meters):"—"),
                transit?item("Transfers",String(a.transfers),String(b?.transfers)):null,
                transit?item("Walking",distanceText(a.walkMeters),b?distanceText(b.walkMeters):"—"):null,
                transit?item("Waiting",cmpTime(a.wait),cmpTime(b?.wait)):null,
                transit?item("Riding",cmpTime(a.ride),cmpTime(b?.ride)):null,
                a.simulation>0?item("Simulation",cmpTime(a.simulation),b?.simulation?cmpTime(b.simulation):"—"):null,
                item("City time",cmpClock(a.minute),cmpClock(b?.minute)));
        }
        function breakdown(a,mode){
            const transit=mode===1,clear=a.clear>0&&a.clear>=a.walk;
            const delta=a.seconds-a.clear-a.wait;
            const values=[];
            const add=(text,n,color)=>values.push({text,n,color});
            if(transit)add("Walking",a.walk,"#3583e7");
            add(transit?(clear?"Clear ride":"Ride"):mode===0&&clear?"Clear drive":modes[mode],clear?a.clear-a.walk:a.seconds-a.wait-a.walk,"#067766");
            if(clear&&Math.abs(delta)>=.5)add(delta<0?"Running difference":transit?"Extra ride time":"Traffic delay",delta,"#d9703a");
            if(transit)add("Waiting",a.wait,"#eaa534");
            return card(line(txt(a.label,"cd-label"),txt(cmpTime(a.seconds),"cd-label cd-cmp-positive")),
                delta>=0?h("div",{className:"cd-cmp-strip"},values.map(v=>h("div",{key:v.text,
                    style:{width:(100*v.n/a.seconds)+"%",backgroundColor:v.color}}))):null,
                values.map(v=>h("div",{key:v.text,className:"cd-cmp-line"},
                    h("span",{className:"cd-cmp-dot",style:{backgroundColor:v.color}}),h("div",{className:"cd-grow"},v.text),
                    h("span",null,(v.n<0?"−":"")+cmpTime(Math.abs(v.n))))),
                transit?sub((a.transfers?a.transfers+" transfer"+(a.transfers===1?"":"s"):"Direct")+" · "+distanceText(a.walkMeters)+" walking"):null,
                sub((a.simulation>0?"Simulation "+cmpTime(a.simulation)+" · ":"")+"Checked at "+cmpClock(a.minute)),
                !clear&&(transit||mode===0)?note("A separate clear-time estimate is unavailable."):null);
        }
        function why(){
            if(!reason)return busy?null:link("Retry comparison",()=>post("why"));
            const {selected:a,other:b,same,mode}=reason;
            const isIdeal=reason.otherKind==="clear";
            const alt=reason.otherKind==="usual"?"Usual":isIdeal?"Clear pick":"Other";
            const delta=b?a.seconds-b.seconds:0;
            const summary=!b?"Only one path was verified.":same?"The same path was selected in both searches.":
                Math.abs(delta)<.5?"Different paths have the same estimated time.":
                "The selected path is "+cmpDelta(delta)+" in usual conditions.";
            return stack(breakdown(a,mode),h("div",{className:"cd-cmp-lead"},summary),
                reason.theoretical?note("This is the selected clear route with usual conditions restored."):null,
                b&&!same?stack(sub("Other path · "+b.label),comparisonTable(a,b,"Selected",alt,mode)):null,
                mapBlock("Selected",alt),
                reason.filtered?note("Both candidates use your transit options."):null,
                !reason.theoretical&&Math.abs(reason.original-a.seconds)>=1?note("The original estimate was "+cmpTime(reason.original)+". This check sampled current conditions."):null,
                mode===1?note("Extra ride time can include stops and vehicle differences. Transfer walks count toward walking."):null);
        }
        function saveForm(){
            const trip=form.kind==="save",endpoint=form.slot?s.end:s.start;
            const placeholder=trip?s.start+" → "+s.end:endpoint;
            const current=page==="why"&&reason&&!reason.theoretical?reason.selected.seconds:r?.seconds;
            return stack(card(label(placeholder),sub(trip?modes[s.mode]+" · "+cmpTime(current)+(s.theoretical?" · Clear":""):form.slot?"Destination":"Starting point")),
                h("div",{className:"cd-searchrow cd-cmp-name"},h("input",{value:name,type:"text",maxLength:64,autoFocus:true,
                    placeholder,"aria-label":trip?"Trip name":"Place name",onChange:e=>setName(e.target.value),
                    onKeyDown:e=>{e.stopPropagation();if(e.key==="Enter")submit();if(e.key==="Escape")leave();}})),
                trip?button("Also save reverse",()=>toggle(!reverse),h(React.Fragment,null,
                    h("span",{className:"cd-cmp-toggle"+(reverse?" cd-cmp-chosen":"")},reverse?icon("check",15,light):null),
                    "Also save reverse"),"cd-cmp-check",{"aria-pressed":reverse,disabled:rows.length>=9}):null,
                trip&&reverse?note("The return trip gets its own search and baseline."):null,session);
        }
        function placesList(){
            return stack(places.map(p=>h("div",{key:p.id,className:"cd-cmp-card"},
                line(h("div",{className:"cd-grow"},label(p.name),sub(p.valid?p.kind+(p.label&&p.label!==p.name?" · "+p.label:""):"Place no longer available")),
                    button("Remove "+p.name,()=>post("removePlace",{id:p.id}),icon("close",18),"cd-round")),
                p.valid?pair([0,1].map(i=>button("Use "+p.name+(i?" as destination":" as start"),
                    ()=>post("use",{slot:i,id:p.id}),i?"End here":"Start here","cd-action cd-tint",{key:i,disabled:busy}))):null,
                p.platform&&s.mode!==2&&s.mode!==1?sub("Using this platform switches to Transit."):null)),
                places.length?null:note("Choose a start or destination, then save it for another trip."),session);
        }
        function changeText(t){
            const dx=cmpChange(t);
            return dx!==null?cmpDelta(dx):t.reason?"Unresolved":t.before?cmpTime(t.before.seconds):"Pending";
        }
        function tripList(){
            const sorted=rows.slice(),stats=cmpStats(rows);
            if(order)sorted.sort((a,b)=>{
                if(order===3)return Number(!!b.reason)-Number(!!a.reason)||(a.after?.transfers??99)-(b.after?.transfers??99);
                const x=cmpChange(a),y=cmpChange(b);
                if(x===null||y===null)return Number(x===null)-Number(y===null);
                return (order===1?1:-1)*(x-y);
            });
            return stack(stats.count||stats.failures?
                stack(label(stats.count+" of "+rows.length+" compared"),sub((stats.count?"Median · "+cmpDelta(stats.median)+" · ":"")+stats.failures+" unresolved"),
                    choices(["Saved","Faster","Slower","Issues"],order,setOrder)):null,
                sorted.map(t=>button("Compare "+t.name,()=>{setView(0);post("focus",{id:t.id});},h(React.Fragment,null,
                    h("div",{className:"cd-grow"},label(t.name),sub(modes[t.mode]+" · "+t.start+" → "+t.end),
                        t.reason?sub(t.reason):t.after?sub(cmpTime(t.before.seconds)+" → "+cmpTime(t.after.seconds)):null),
                    h("span",{className:"cd-cmp-change "+((cmpChange(t)??0)>0||t.reason?"cd-cmp-negative":"cd-cmp-positive")},changeText(t)),
                    icon("next",17,blue)),"cd-cmp-pick",{key:t.id,disabled:busy})),
                rows.length?null:note("Save a route before editing a road or service, then check the same trip again."),session);
        }
        function details(t){
            const a=t.before,b=t.after;
            return stack(label(t.name),sub("From "+t.start),sub("To "+t.end),
                sub(modes[t.mode]+(t.theoretical?" · Clear":" · Usual")+(t.wider?" · More routes":"")+(t.preferences?" · Saved options":"")),
                t.reason?note(t.reason):null,
                b&&a?h("div",{className:"cd-cmp-lead"},changeText(t)+" · "+(t.same?"Same path":t.missing?"Old path unavailable":"Path changed")):null,
                a?comparisonTable(a,b,"Saved","Now",t.mode):null,
                a?sub("Saved · "+a.label):null,b&&!t.same?sub("Now · "+b.label):null,
                a?mapBlock("Saved","Now"):null,
                b?note("Current best among matching options. Traffic and departures may differ between checks."):null,
                b&&a?link("Replace baseline",()=>post("replace",{id:t.id}),busy):null,
                confirm?pair(link("Keep trip",()=>ask(false)),link("Confirm removal",()=>post("remove",{id:t.id}),busy)):
                    link("Remove saved trip",()=>ask(true),busy),
                note("Open trip restores the endpoints and mode, then runs a fresh search."));
        }
        function actions(){
            if(busy)return pair(link("Cancel check",()=>post("cancel")));
            if(form)return pair(actionButton("Cancel",leave),actionButton(form.kind==="save"?"Save trip":"Save place",submit,true));
            if(page==="why")return pair(actionButton("Recheck",()=>post("why")),actionButton("Save trip",()=>create("save"),true,!canSave||rows.length>=10));
            if(page==="places")return pair(actionButton("Save start",()=>create("place",0),false,!s.start||places.length>=20),
                actionButton("Save end",()=>create("place",1),true,!s.end||places.length>=20));
            if(selected)return pair(actionButton("Open trip",()=>post("open",{id:selected.id})),actionButton("Recheck trip",()=>post("check",{id:selected.id}),true));
            return pair(actionButton("Save trip",()=>create("save"),false,!canSave||rows.length>=10),
                actionButton("Check all",()=>post("check"),true,!rows.length));
        }
        const content=stack(!form&&page!=="why"&&!selected?choices(["Trips · "+rows.length,"Places · "+places.length],page==="places"?1:0,
                i=>tab(i?"places":"trips")):null,
            !form&&board?.notice?note(board.notice):null,
            !form&&board?.undo?link("Undo baseline change",()=>post("undo"),busy):null,
            busy?note(board?.total?"Checking "+Math.min(board.total,board.done+1)+" of "+board.total+"…":"Loading…"):null,
            !board?null:form?saveForm():page==="why"?why():page==="places"?placesList():selected?details(selected):tripList());
        return h(Panel,{ui,header,content,footer:actions(),cls:" cd-cmp",page:"cmp-"+page+"-"+(form?.kind||selected?.id||"")});
    }
