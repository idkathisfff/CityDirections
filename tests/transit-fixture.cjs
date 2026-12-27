// Synthetic local streets for UI checks only. Tests cover a transfer, direct
// journeys, a free service, long connections and similar stop names.
module.exports=function transitFixture(long=false,example=null){
    const train={id:1,type:"Train",number:1,color:"#e7a31d",name:"Train 1",active:true,interval:156,fare:8,stops:6,
        vehicles:4,riders:1143,capacity:3360,schedule:"Day & night"};
    const bus={id:2,type:"Bus",number:1,color:"#8cff20",name:"Central and Northern Suburbs Limited",active:true,interval:61,fare:8,stops:14,
        vehicles:25,riders:960,capacity:2000,schedule:"Day & night"};
    const other={...train,id:3,name:"Train 2",number:2,color:"#c01526"};
    const tram={...bus,id:4,type:"Tram",name:"Tram 6",number:6,color:"#294db3",fare:0};
    const trips=[];
    const bez=(a,b,k)=>[k,...a,a[0]*.7+b[0]*.3,a[1]*.7+b[1]*.3,a[0]*.3+b[0]*.7,a[1]*.3+b[1]*.7,...b];
    const route=(legs)=>{
        const lines=[],steps=[],start=[0,0],end=[4000,1700],services=[];
        let at=0,last=start;
        const t={legs:[],walkSeconds:0,walkMeters:0,waitSeconds:0,rideSeconds:0,fare:0,complete:true};
        for(const [line,from,to,meters,seconds,wait,points] of legs) {
            const first=lines.length;
            const leg={kind:line?"ride":"walk",from,to,meters,seconds,wait,first,at,line};
            if(line){
                services.push(line.name);
                t.fare+=line.fare;
                t.rideSeconds+=seconds;t.waitSeconds+=wait;
                leg.stops=[last,...points].map(([x,z],i)=>({id:line.id*100+i,x,z,waiting:i*10+2,number:i+1,at:at+i*meters/points.length,
                    seconds:Math.round(seconds*i/points.length),name:i===0?from:i===points.length?to:"Market Street · "+(i+1)}));
            } else {
                t.walkSeconds+=seconds;t.walkMeters+=meters;
            }
            steps.push({segment:first,at,text:line?"Take "+line.name:"Walk to "+to,kind:line?"board":"walk",
                meters:line?meters/points.length:meters,leg:t.legs.length,stop:line?0:-1});
            if(line)leg.stops.slice(1,-1).forEach((p,i)=>steps.push({segment:first+i+1,at:p.at,text:p.name,
                kind:"stop",meters:meters/points.length,leg:t.legs.length,stop:i+1}));
            for(const point of points){lines.push(bez(last,point,line?4:3));last=point;}
            leg.last=lines.length-1;t.legs.push(leg);at+=meters;
        }
        t.boardings=services.length;t.transfers=t.boardings-1;t.total=t.rideSeconds+t.waitSeconds+t.walkSeconds;
        steps.push({segment:lines.length-1,at,text:"Arrive at "+legs.at(-1)[2],kind:"arrive",meters:0});
        trips.push({start,end,meters:at,seconds:t.total,wait:t.waitSeconds,via:services[0],services,steps,lines,length:at,labels:[],transit:t});
    };
    route([[null,"Bedford Street","Bedford Street · 6",80,56,0,[[135,125]]],
        [train,"Bedford Street · 6","Aspen Street",1967,99,125,[[350,340],[700,870],[1400,890]]],
        [null,"Aspen Street","Spruce Street",177,122,0,[[1560,1010]]],
        [bus,"Spruce Street","Elm Street · 10",8356,520,105,[[1770,1020],[2040,980],[2380,720],[2540,710],[2980,930],[3350,1210],[3740,1280],[4000,1700]]]]);
    route([[null,"Bedford Street","Bedford Street · 4",19,14,0,[[20,60]]],
        [other,"Bedford Street · 4","Robin Street · 5",2495,96,97,[[140,1440],[820,1540],[2790,1630]]],
        [null,"Robin Street · 5","Elm Street",1292,928,0,[[3880,1650],[4000,1700]]]]);
    route([[tram,"Bedford Street","Elm Street",6226,1060,180,[[740,-110],[1420,70],[3400,235],[4000,1700]]]]);
    const items=[train,bus,other,tram].map(line=>({line,stops:Array.from({length:line.stops},(_,i)=>({
        id:line.id*100+i,number:i+1,active:true,name:i===0?"Bedford Street":"Garden Street · "+(i+1),distance:(i+1)*100,waiting:i
    }))}));
    const live={line:2,stop:200,arrivals:[0,58,113],boardingNow:true,waiting:16,vehicles:25,serving:24,riders:960,capacity:2000,nextRiders:73,nextCapacity:80};
    const shape={...trips[0],transit:{legs:[{...trips[0].transit.legs[1],first:0,last:trips[0].lines.length-1}]}};
    const data={state:{open:true,start:"Bedford Street",end:"Elm Street · 10",picking:-1,mode:1,choice:0,routes:trips,
        roads:[],water:[],estimates:[174,1027,1822,623],transitPicker:-1,focusedStop:0,station:0},
        directory:{items,nearOrigin:true},
        lineMap:{id:1,mode:1,choice:0,network:true,roads:[],water:[],routes:[shape]},
        fleet:{line:1,riders:860,capacity:1680,vehicles:[
            {id:27,x:770,z:860,dx:1,dz:0,onboard:840,seats:840,next:"Garden Street",boarding:false},
            {id:28,x:3000,z:980,dx:.7,dz:.7,onboard:20,seats:840,next:"Aspen Street",boarding:true}]},
        departures:{id:200,stop:trips[0].transit.legs[3].stops[0],line:bus,available:true,next:"Market Street · 2",live,
            others:[{line:tram,stop:items[3].stops[0],same:true,distance:0,next:"Library"},
                {line:train,stop:items[0].stops[0],same:false,distance:82,next:"Hickory Street"},
                {line:{...other,offHours:true},stop:items[2].stops[0],same:false,distance:95,next:"Garden Street"}]},
        conditions:[live]};
    if(long){
        // The screenshots illustrate a four-service card and a five-ride
        // timeline. Fill in the unseen portions with synthetic connections.
        Object.assign(data.state,{start:"Arborview Street",end:"Crescent Lane",estimates:[1980,2520,0,0]});
        trips.length=0;
        const lines=[
            [bus,"PRI790","#04c4c9",3],[train,"IR70","#ee4c82",15],[train,"IC30 S'EX","#ed2024",26],
            [bus,"E6","#1256ab",12],[tram,"CT5","#593e94",14],[bus,"SEL80","#82c4b0",2]
        ].map(([base,name,color,fare],i)=>({...base,name,id:11+i,color,fare}));
        function connect(ids,walks,times,waits,index){
            const legs=[],count=ids.length;
            const point=f=>[4000*f,1700*f+Math.sin(f*Math.PI)*[780,-600,410,-900][index]];
            const from=["Arborview Street · 8","Seletar · 13","Kluang · 3","Market Street · 2","Elm Square · 5"];
            const to=["Seletar Station","Kluang · 14","Market Street","Elm Square","City Hall"];
            if(index===0)from[0]="Underhill Street · 7";
            for(let i=0;i<count;i++){
                const next=(i+.05)/count,steps=i===count-1?23:i===0?11:i===1?1:6;
                legs.push([null,i?to[i-1]:data.state.start,from[i],walks[i],Math.round(walks[i]/1.4),0,[point(next)]]);
                legs.push([lines[ids[i]],from[i],to[i],Math.round(times[i]*38.5),times[i],waits[i],
                    Array.from({length:steps},(_,j)=>point(next+.9*(j+1)/(steps*count)))]);
            }
            legs.push([null,to[count-1],data.state.end,walks[count],Math.round(walks[count]/1.4),0,[point(1)]]);
            route(legs);
        }
        connect([0,1,2,3],[90,180,210,260,310],[280,84,663,284],[113,153,109,84],0);
        connect([5,1,2,3,4],[80,70,250,170,360,570],[584,84,600,340,285],[142,153,111,108,126],1);
        connect([0,2],[180,420,210],[1420,1880],[128,139],2);
        connect([3],[180,170],[4100],[110],3);
        const last=trips[1].transit.legs.at(-1);
        const steps=trips[1].steps;
        const original=steps.at(-2);
        steps.splice(steps.length-2,1,...Array.from({length:12},(_,i)=>({...original,
            text:"Continue to crossing "+(i+1),meters:last.meters/12,at:last.at+last.meters*i/12})));
    }
    if(example){
        trips.length=0;
        route(example);
        Object.assign(data.state,{start:example[0][1],end:example.at(-1)[2],estimates:[0,trips[0].seconds,0,0]});
    }
    return data;
};
