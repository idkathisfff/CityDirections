import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import bundle from "../ui/bundle.cjs";
const code=bundle("mjs"), catalog=bundle.catalog();
const api=await import("data:text/javascript;base64,"+Buffer.from(code+
    ";export {L,setLanguage,stepText,serviceText,serviceNumber,stopCount,notice,distanceText,timeText,transferText,transitGuide}").toString("base64"));
const {L,setLanguage,stepText,serviceText,notice,distanceText,timeText,transferText}=api;
for(const [,key] of code.matchAll(/\bL\("([^"]+)"\s*[,)]/g))assert.ok(catalog[key],"Missing "+key);
const fallback=readFileSync(new URL("../src/GeneratedNames.cs",import.meta.url),"utf8");
const names=[...fallback.matchAll(/\{("[^"]+"),new\[\]\{([^\n]+)\}\}/g)];
assert.ok(names.length>20);
for(const [,key,row] of names)assert.deepEqual(JSON.parse("["+row+"]"),catalog[JSON.parse(key)]);
for(const [id,col] of [["zh-Hans",0],["zh_CN",0],["zh-Hant",1],["zh-TW",1],["zh-HK",1],
    ["ja-JP",2],["ja",2],["de-DE",3],["de-AT",3],["en-US",-1],["fr-FR",-1],[null,-1]]){
    setLanguage(id);
    for(const [key,row] of Object.entries(catalog))assert.equal(L(key),col<0?key:row[col]);
    const street="Bus 1 from Home to Park {1}",dest="Line",service="Train 1";
    assert.equal(serviceText({type:"Bus",number:1,name:street}),street);
    assert.equal(serviceText({type:"Train",number:1,name:service}),service);
    assert.equal(stepText({kind:"stop",text:"Back"}),"Back");
    assert.equal(L("City Directions"),"City Directions");
    const take=stepText({kind:"board",text:"Take "+service+" from "+street+" to "+dest,target:service,origin:street,alight:dest});
    for(const item of [street,dest,service])assert.ok(take.includes(item));
    if(col<0){assert.equal(timeText(60),"1 min");continue}
    for(const kind of ["left","right","slight-left","slight-right","start","uturn","roundabout","straight","walk","exit","arrive"]){
        const turn=stepText({kind,target:street,text:"Turn left onto "+street});
        assert.ok(turn.includes(street)&&!turn.startsWith("Turn "),kind);
    }
    for(const key of ["Leg 2. This vehicle has left the line.","No matching candidate found (excluded line). Relax a route option and retry.",
        "No public road at the destination. Move that pin closer to a usable street.","Line 3 is inactive.",
        "Point 1 is unavailable. Pick a building or a nearby street again.","No verified connection at Park. Choose another entrance."]){
        assert.notEqual(notice(key),key);
        assert.ok(!notice(key).includes("{"));
    }
}
setLanguage("de");
assert.equal(distanceText(2474),"2,47 km");
assert.equal(transferText(1),"1 Umstieg");
assert.equal(transferText(3),"3 Umstiege");
setLanguage("ja");
assert.equal(stepText({kind:"right",target:"川通り"}),"右折して川通りへ");
assert.equal(api.stopCount({type:"Train"},3),"3駅");
assert.equal(api.stopCount({type:"Bus"},2),"2停留所");
assert.equal(timeText(3600),"1時間");
setLanguage("zh-Hant");
assert.equal(L("Subway"),"捷運");
assert.equal(L("Bus"),"公車");
setLanguage("zh-Hans");
assert.equal(L("Subway"),"地铁");
assert.equal(L("Bus"),"公交车");
console.log(Object.keys(catalog).length+" messages passed language, fallback, formatting and name checks");
