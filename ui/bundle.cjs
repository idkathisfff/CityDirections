// Keep the local mod's three-file layout. Browser tests use this exact build.
const fs=require("node:fs"),path=require("node:path");
const panels=["RouteEditor","ComparisonsPanel","ConnectionsPanel"];
const read=name=>fs.readFileSync(path.join(__dirname,name),"utf8");
function bundle(ext){
    const base=read("CityDirections."+ext);
    if(ext==="css")return base+"\n"+panels.map(p=>read(p+".css")).join("\n");
    const slot="// @planner-components";
    if(!base.includes(slot))throw new Error("Missing planner component insertion point");
    return base.replace(slot,()=>panels.map(p=>read(p+".js")).join("\n"));
}
module.exports=bundle;
if(require.main===module){
    for(const ext of ["mjs","css"])
        fs.writeFileSync(path.join(process.argv[2],"CityDirections."+ext),bundle(ext));
}
