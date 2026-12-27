// Keep the local mod's three-file layout. Browser tests use this exact build.
const fs=require("node:fs"),path=require("node:path");
const panels=["RouteEditor","ComparisonsPanel","ConnectionsPanel"];
const read=name=>fs.readFileSync(path.join(__dirname,name),"utf8");
// Source columns: English, Simplified Chinese, Traditional Chinese, Japanese,
// German. Explicit spaces at field boundaries survive source formatting.
function catalog(){
    const all=Object.create(null);
    const params=s=>(s.match(/\{\d+\}/g)||[]).sort().join();
    for(const file of fs.readdirSync(path.join(__dirname,"locales")).filter(f=>f.endsWith(".tsv")).sort()){
        for(const line of read("locales/"+file).split(/\r?\n/)){
            if(!line.trim())continue;
            const [key,...fields]=line.split("\t").map(s=>s.replace(/\\s/g," "));
            if(!key||all[key]||fields.length!==4||fields.some(s=>!s.trim()||params(s)!==params(key)))
                throw new Error(file+": invalid or duplicate translation for "+key);
            all[key]=fields;
        }
    }
    return all;
}
function bundle(ext){
    const base=read("CityDirections."+ext);
    if(ext==="css")return base+"\n"+panels.map(p=>read(p+".css")).join("\n");
    const slot="// @planner-components";
    if(!base.includes(slot))throw new Error("Missing planner component insertion point");
    const translations=read("localization.js").replace("/* @messages */ {}",()=>JSON.stringify(catalog()));
    return base.replace("// @localization",()=>translations).replace(slot,()=>panels.map(p=>read(p+".js")).join("\n"));
}
module.exports=bundle;
module.exports.catalog=catalog;
if(require.main===module){
    for(const ext of ["mjs","css"])
        fs.writeFileSync(path.join(process.argv[2],"CityDirections."+ext),bundle(ext));
}
