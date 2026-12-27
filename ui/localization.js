// English is the source language. Only translate interface messages, never the
// contents of a text field or the name of a road, service, building or stop.
const messages = /* @messages */ {};
let locale = "en", column = -1;
function setLanguage(id) {
    const code=String(id||"").toLowerCase().replace(/_/g,"-");
    locale=/^(zh|zho)(-|$)/.test(code)?(/-(tw|hk|mo|hant|cht)(-|$)/.test(code)?"zh-TW":"zh-CN"):
        /^de(-|$)/.test(code)?"de":/^ja(-|$)/.test(code)?"ja":"en";
    column=["zh-CN","zh-TW","ja","de"].indexOf(locale);
}
function L(key,...values) {
    if(!key)return key;
    const text=column<0?key:messages[key]?.[column]||key;
    return values.length?text.replace(/\{(\d+)\}/g,(_,i)=>String(values[i]??"")):text;
}
function duration(h,m,s,compact=false) {
    const units=locale==="zh-CN"?["小时","分钟","秒"]:locale==="zh-TW"?[" 小時"," 分鐘"," 秒"]:
        locale==="ja"?["時間","分","秒"]:locale==="de"&&!compact?[" Std."," Min."," Sek."]:["h","m","s"];
    const parts=[];
    if(h)parts.push(h+units[0]);
    if(m||(!h&&!s))parts.push(m+units[1]);
    if(s)parts.push(s+units[2]);
    return parts.join(locale==="de"||locale==="en"||locale==="zh-TW"?" ":"");
}
function minuteSuffix(){
    return locale==="de"?" Min.":locale==="en"?" min":locale==="zh-CN"?"分钟":locale==="zh-TW"?" 分鐘":"分";
}
function railStation(line) {
    return line?.type==="Train"||line?.type==="Subway";
}
function stopCount(line,n){
    return L(locale==="ja"&&railStation(line)?n===1?"{0} rail stop":"{0} rail stops":n===1?"{0} stop":"{0} stops",n);
}
function compactTime(value) {
    if(locale==="zh-TW")return value.replace(/ /g,"").replace("分鐘","分").replace("小時","時");
    if(locale==="de")return value.replace(" Std.","h").replace(" Min.","m").replace(" Sek.","s");
    return value.replace(" hr","h").replace(" min","m");
}
function stepText(d){
    if(column<0||d.kind==="stop")return d.text;
    const name=d.target;
    if(d.kind==="board"){
        const line=name||L("Public transport"),from=d.origin,to=d.alight;
        if(from&&to&&from!==to)return L("Take {0} from {1} to {2}",line,from,to);
        if(from)return L("Take {0} from {1}",line,from);
        return to?L("Take {0} to {1}",line,to):L("Take {0}",line);
    }
    if(d.approach&&locale==="de"&&!name)return "Zu Fuß zur Haltestelle";
    if(d.approach)return L("Walk to {0}",name||L("the stop"));
    if(d.kind==="arrive")return L("Arrive at {0}",name==="End of current path"?L(name):name||L("destination"));
    if(!name&&d.text==="Continue ahead")return L("Continue ahead");
    const phrase={left:"Turn left onto {0}",right:"Turn right onto {0}","slight-left":"Keep left onto {0}",
        "slight-right":"Keep right onto {0}",uturn:"Make a U-turn onto {0}",exit:"Take the exit onto {0}",
        roundabout:"Take the roundabout toward {0}",walk:"Walk along {0}",start:"Head along {0}"};
    if(locale==="de"&&(!name||name==="the road"||name==="the path")){
        return {left:"Links abbiegen",right:"Rechts abbiegen","slight-left":"Links halten",
            "slight-right":"Rechts halten",uturn:"Wenden",exit:"Ausfahrt nehmen",
            roundabout:"In den Kreisverkehr fahren",walk:"Dem Fußweg folgen",start:"Der Straße folgen"}[d.kind]||"Geradeaus weiter";
    }
    const road=!name||name==="the road"||name==="the path"?L(d.kind==="walk"?"the path":"the road"):name;
    return L(phrase[d.kind]||"Continue onto {0}",road);
}
function placeDetail(detail){
    if(!detail)return detail;
    return detail.startsWith("Station · ")?L("Station")+detail.slice(7):L(detail);
}
function notice(text){
    if(column<0||!text)return text;
    if(messages[text])return L(text);
    // Only these fields contain parameterized simulation notices.
    const leg=/^Leg (\d+)\. ([\s\S]+)$/.exec(text);
    if(leg)return L("Leg {0}. {1}",leg[1],notice(leg[2]));
    const unavailable=/^Point (\d+) is unavailable\./.exec(text);
    if(unavailable)return L("Point {0} is unavailable. Pick a building or a nearby street again.",unavailable[1]);
    const pin=/^No (public road|cycle access|footpath) at the (starting point|destination)\./.exec(text);
    if(pin)return L("No {0} at the {1}. Move that pin closer to a usable street.",L(pin[1]),L(pin[2]));
    const match=/^No matching candidate found(?: \(([^)]+)\))?(\..*)$/.exec(text);
    if(match)return L("No matching candidate found")+(match[1]?" ("+L(match[1])+")":"")+L(match[2]);
    const access=/^No verified connection at ([\s\S]+)\. Choose another entrance\.$/.exec(text);
    if(access)return L("No verified connection at {0}. Choose another entrance.",access[1]);
    for(const end of [" is inactive."," is outside its service hours."])
        if(text.endsWith(end))return L("{0}"+end,text.slice(0,-end.length));
    const stopped="Connection analysis stopped. ";
    if(text.startsWith(stopped))return L(stopped)+notice(text.slice(stopped.length));
    return text;
}
