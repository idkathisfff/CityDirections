const conResult=api.bindValue(group,"connectionResult","{}");
    const conWatch=api.bindValue(group,"connectionTracking","{}");
    function ConnectionsPanel({s,r,ui,back,overview,collapse,showPaths}){
        const obs=s.mode===4;
        const [mode,time]=useState("now"),[minutes,setMinutes]=useState(15);
        const [id,setId]=useState(0),[refresh,reload]=useState(0),[which,expand]=useState(-1);
        const [path,setPath]=useState(-1);
        const raw=api.useValue(conResult),watch=api.useValue(conWatch);
        const row=useMemo(()=>read(raw),[raw]),reading=useMemo(()=>read(watch),[watch]);
        const data=id&&row.sequence===id?row:null,live=id&&reading.sequence===id?reading:null;
        const plan=data?.plan;
        const sec=x=>x===0?"0 sec":timeText(x);
        const delta=x=>x===0?"No change":(x>0?"+":"−")+sec(Math.abs(x));
        const act=action=>request("connectionRequest",{sequence:id,action});
        const opening=obs?0:s.mapVersion;
        useEffect(()=>{
            const sequence=stamp();
            setId(sequence);setPath(-1);expand(-1);showPaths(null);
            request("connectionRequest",{sequence,action:"open",revision:s.mapVersion,choice:s.choice,mode,seconds:mode==="now"?0:60*minutes});
            return ()=>request("connectionRequest",{sequence,action:"close"});
        },[s.choice,opening,obs,mode,minutes,refresh]);
        function focus(i){
            const lines=data?.details?.[i]?.transfer?.lines;
            if(lines?.length&&path!==i){
                showPaths({key:"transfer-"+id+"-"+i,before:[],after:lines});
                setPath(i);
            }else{showPaths(null);setPath(-1);}
        }
        function hint(text){return h("div",{className:"cd-con-meta"},text);}
        const label=(title,value)=>h("div",{className:"cd-con-row"},txt(title,"cd-con-meta"),txt(value,"cd-con-strong"));
        const header=h("div",{className:"cd-head",...ui.frame.header},
            round("prev","Return to trip",back),txt(obs?"Track this trip":ui.box.w<410?"Connections":"Departures & transfers","cd-title"),
            ui.reveal,ui.frame.resetButton,round("refresh","Refresh forecast",()=>reload(n=>n+1)),
            round("min","Collapse directions",collapse),round("close","Close directions",action("close")));
        function observed(){
            return h(React.Fragment,null,
                h("div",{className:"cd-con-summary"},
                    txt(data.name||"Traveller","cd-label"),txt(data.to||"Destination","cd-sub"),
                    h("div",{className:"cd-con-time"},sec(live?.now||0)+" elapsed"),
                    hint("Simulation time · "+distanceText(data.meters)+" at start")),
                live?h("div",{className:"cd-con-card"},
                    txt(live.state,"cd-label"),
                    !live.done?label("Remaining",distanceText(live.left)):null,
                    data.expected?label("Initial simulation estimate",sec(data.expected)):hint("No road prediction for this path."),
                    live.comparable?label("Observed difference",delta(live.now-data.expected)):null,
                    live.missing?hint(distanceText(live.missing)+" of lanes unobserved"):null,
                    live.done&&!live.comparable?hint("Excluded from timing comparisons."):null):null,
                overview,
                h("div",{className:"cd-hint"},"Tracks the remaining path from this point while this panel is open. Vehicle changes or a reroute end the observation. Parking time is excluded."));
        }
        function options(){
            return h(React.Fragment,null,
                h("div",{className:"cd-it-tabs"},["Now","Leave later","Arrive by"].map((name,i)=>{
                    const key=["now","later","by"][i];
                    return button(name,()=>{if(key==="by"&&mode==="now")setMinutes(30);time(key);},name,"cd-con-tab"+(mode===key?" cd-hub-on":""),{key,"aria-pressed":mode===key});
                })),
                mode!=="now"?h("div",{className:"cd-con-row cd-con-clock"},
                    button("Five minutes earlier",()=>setMinutes(m=>Math.max(1,m-5)),"−5","cd-con-adjust",{disabled:minutes<=1}),
                    button("One minute earlier",()=>setMinutes(m=>m-1),"−","cd-con-adjust",{disabled:minutes<=1}),
                    txt((mode==="by"?"By +":"In ")+minutes+" min","cd-label"),
                    button("One minute later",()=>setMinutes(m=>m+1),"+","cd-con-adjust",{disabled:minutes>=120}),
                    button("Five minutes later",()=>setMinutes(m=>Math.min(120,m+5)),"+5","cd-con-adjust",{disabled:minutes>=120})):null,
                hint("Times from this snapshot use simulation minutes."));
        }
        function watchLine(i,step){
            const w=live?.states?.[i];if(!w)return null;
            const arrival=live.states[i-1]?.arrive;
            const margin=w.leave>=0&&arrival>=0?w.leave-arrival-step.walk:null;
            return h("div",{className:"cd-con-watch"},
                txt(w.state,"cd-label"),
                w.open>=0?hint("Seen at stop after "+sec(w.open)):null,
                w.leave>=0?label("Departure",sec(w.leave)+" · "+delta(w.leave-w.expected)):null,
                margin!=null?label("After the transfer walk",margin<0?"Short by "+sec(-margin):sec(margin)+" spare"):null,
                w.arrive>=0?label("Arrival",sec(w.arrive)+" · "+delta(w.arrive-w.alight)):null);
        }
        function ride(item,i){
            const {step:t,board,missed,transfer,line}=item;
            const isOpen=which===i||which===-1&&i===(data.details.length>1?1:0);
            const walk=i?(t.walk?sec(t.walk)+" walk · "+distanceText(t.meters):"Same pedestrian access"):null;
            const walkMap=path===i;
            const next=missed?delta(missed.finish-plan.finish):"";
            return h("div",{className:"cd-con-card",key:i},
                i?h("div",{className:"cd-con-row"},txt(walk,"cd-con-meta"),
                    transfer?button(walkMap?"Show whole journey":"Show transfer walk",()=>focus(i),
                        walkMap?"Full trip":"Trace walk","cd-text cd-con-link"):null):null,
                button("Connection "+(i+1)+" "+t.service,()=>expand(isOpen?-2:i),
                    h(React.Fragment,null,serviceBadge(line,true),h("div",{className:"cd-grow"},
                        txt(t.from,"cd-label"),txt("To "+t.to,"cd-con-meta")),icon(isOpen?"prev":"next",16,blue)),
                    "cd-con-heading",{"aria-expanded":isOpen}),
                h("div",{className:"cd-con-row"},
                    txt(t.estimated?"Estimated wait":i?"Time to spare":"Boarding wait","cd-con-meta"),
                    txt(sec(t.wait),"cd-con-strong")),
                watchLine(i,t),
                isOpen?h(React.Fragment,null,
                    t.service?.length>14?hint(t.service):null,
                    t.full>=0?hint("A full vehicle was skipped."):null,
                    t.earlier>=0?hint("Reach this stop "+sec(t.ready-t.earlier)+" sooner for an earlier departure."):null,
                    h("div",{className:"cd-con-delta"},
                        h("div",{className:"cd-con-row"},txt("If you miss it","cd-label"),txt(next,"cd-con-strong")),
                        t.following>=0?hint("Next departure in "+sec(t.following)):null,
                        missed?hint("Arrive in "+sec(missed.finish)+(missed.changed>1?" · "+(missed.changed-1)+" later connection"+(missed.changed===2?"":"s")+" changed":"")+(missed.estimated?" · estimated onward wait":"")):
                            hint(t.estimated?"Interval estimate only. No specific departure to skip.":"No later complete connection found on the current boards.")),
                    label("Ride time",sec(t.ride)),
                    label("Simulation ride",sec(t.run)),
                    h("div",{className:"cd-con-cap"},(t.hours||"Service")+" · "+(item.waiting>=0?item.waiting+" waiting":"queue unknown")),
                    board.length?h(React.Fragment,null,
                        h("div",{className:"cd-con-row cd-con-column"},h("span",null,"Departs"),h("span",null,"Spacing"),h("span",null,"Aboard now")),
                        board.map((b,j)=>h("div",{key:j,className:"cd-con-row cd-con-column"+(b.selected?" cd-con-selected":"")},
                            h("span",null,b.here?"Here · "+sec(b.leaves):sec(b.leaves)),
                            h("span",null,b.gap>=0?sec(b.gap):"—"),
                            h("span",null,b.full?"Full":b.capacity?b.count+" / "+b.capacity:"—")))):
                        hint("No live departures matched this direction."),
                    walkMap&&transfer?.steps?.map((step,k)=>h("div",{key:k,className:"cd-con-meta"},step.text+(step.meters>0?" · "+distanceText(step.meters):"")))):null);
        }
        function journey(){
            return h(React.Fragment,null,
                h("div",{className:"cd-con-summary"},
                    h("div",{className:"cd-con-row"},txt(sec(plan.seconds),"cd-con-time"),txt("Simulation "+sec(plan.simulation),"cd-label")),
                    hint(sec(data.walking)+" walk · "+sec(plan.waiting)+" wait · "+sec(data.riding)+" ride"),
                    label(plan.start?"Leave in "+sec(plan.start):"Leave now","Arrive in "+sec(plan.finish)),
                    plan.estimated?hint("Includes a frequency or average wait."):null,
                    data.simulated?hint("Uses this itinerary with usual departures and traffic."):null),
                live?h("div",{className:"cd-con-watch"},
                    txt((live.done?"Watch ended · ":"Following · ")+sec(live.now),"cd-label"),
                    hint("Vehicle observations only. A passenger boarding cannot be confirmed.")):null,
                path>=0?button("Return to full route",()=>focus(path),"Show whole journey","cd-text"):null,
                overview,
                data.details.map(ride),
                data.options.length?h("div",{className:"cd-con-card"},txt("Departure options","cd-label"),
                    hint("Latest start for each departure with no extra margin."),
                    h("div",{className:"cd-con-row cd-con-column"},h("span",null,"Leave in"),h("span",null,"Board in"),h("span",null,"Arrive in")),
                    data.options.map((o,i)=>h("div",{className:"cd-con-row cd-con-column"+(o.first===plan.first?" cd-con-selected":""),key:i},
                        h("span",null,sec(o.start)),h("span",null,sec(o.board)),h("span",null,(mode==="by"&&o.finish>data.seconds?"Late · ":o.estimated?"≈ ":"")+sec(o.finish))))):null,
                data.direct>0&&mode==="now"?hint("Direct option in the route list · "+sec(data.direct)):null,
                h("div",{className:"cd-hint"},"Checks this route against the current fleet. Capacity can change before boarding. Refresh to check again."));
        }
        const content=h(React.Fragment,null,obs?null:options(),
            !data?h("div",{className:"cd-hint"},obs?"Reading path…":"Checking platforms and departures…"):
            data.error?h("div",{className:"cd-note"},data.error):data.observed?observed():plan?journey():null);
        const footer=obs?button(s.following?"Stop camera":"Follow camera",action("follow"),s.following?"Stop camera":"Follow camera","cd-action cd-tint cd-con-action"):
            plan?button(live?"Stop tracking":"Track this trip",()=>act(live?"stop":"track"),live?"Stop tracking":"Track this trip","cd-action cd-tint cd-con-action",
                {disabled:!live&&data.details.every(item=>item.step.estimated)}):null;
        return h(Panel,{ui,header,content,footer,cls:" cd-transit cd-con",page:obs?"watch":"connections"});
    }
