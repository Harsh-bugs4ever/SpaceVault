"use strict";
// ---------- talking to Windows ----------
const waiting=new Map();let seq=0;
function call(cmd,args){return new Promise((ok,no)=>{const id=++seq;waiting.set(id,{ok,no});chrome.webview.postMessage(JSON.stringify({id,cmd,args:args||{}}))})}
chrome.webview.addEventListener("message",e=>{const m=JSON.parse(e.data);if(m.ev){if(m.ev==="progress")onProgress(m.data);return}
  const w=waiting.get(m.id);waiting.delete(m.id);if(w)m.ok?w.ok(m.data):w.no(new Error(m.error))});
let toastTimer;function toast(t){const e=document.getElementById("toast");e.textContent=t;e.style.display="block";clearTimeout(toastTimer);toastTimer=setTimeout(()=>e.style.display="none",Math.max(4500,t.length*60))}
const tryDo=fn=>async(...a)=>{try{return await fn(...a)}catch(e){toast(e.message)}};

// ---------- state ----------
const S={page:"home",info:null,sum:null,node:null,view:"pie",apps:null,since:0,clean:null,big:null,hist:null,months:3,appShow:"unused",appFind:"",bigSel:new Set(),pickSel:{},scanning:null,loading:null};
const DAY=864e5,main=document.getElementById("main"),nav=document.getElementById("nav");
const OLD=Date.UTC(1990,0);
function ago(t){if(!t||t<OLD)return"Unknown";const d=Math.floor((Date.now()-t)/DAY);if(d<1)return"Today";if(d<2)return"Yesterday";if(d<31)return d+" days ago";if(d<365){const m=Math.round(d/30.4);return m+(m===1?" month ago":" months ago")}const y=d/365;return(y<1.5?"1 year":Math.round(y)+" years")+" ago"}
const date=t=>t>=OLD?new Date(t).toLocaleDateString(undefined,{day:"numeric",month:"short",year:"numeric"}):"";

const ICON={home:"M4 11 12 4l8 7M6 10v10h12V10",map:"M12 3a9 9 0 1 0 9 9h-9zM15 3.5A9 9 0 0 1 20.5 9H15z",apps:"M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z",clean:"M5 7h14M9 7V4h6v3M7 7l1 13h8l1-13",big:"M6 3h8l5 5v13H6zM14 3v5h5",hist:"M3 17l6-6 4 4 8-9M21 6v5M21 6h-5"};
const icon=n=>s("svg",{viewBox:"0 0 24 24","aria-hidden":true},s("path",{d:ICON[n]}));
const MARK={ok:["var(--good)","M3.5 8.5l3 3 6-7"],warn:["var(--warn)","M8 3v6M8 12v.5"],bad:["var(--crit)","M8 3v6M8 12v.5"],none:["var(--axis)","M5 8h6"]};
function flag(kind,text){const[c,d]=MARK[kind];return h("span.flag",0,s("svg",{viewBox:"0 0 16 16","aria-hidden":true},s("circle",{cx:8,cy:8,r:8,fill:c}),s("path",{d,fill:"none",stroke:kind==="warn"||kind==="none"?"#0b0b0b":"#fff","stroke-width":1.8,"stroke-linecap":"round","stroke-linejoin":"round"})),text)}

function drawNav(){
  const items=[["home","Overview"],["map","Folders"],["apps","Apps"],["clean","Clean up"],["big","Biggest files"],["hist","Changes"]];
  fill(nav,h("div.brand",0,s("svg",{viewBox:"0 0 32 32",width:24,height:24,"aria-hidden":true},[["var(--s1)",0,2.9],["var(--s2)",3,4.4],["var(--s3)",4.5,6.18]].map(([c,a,b])=>s("path",{d:arc(16,16,7,15,a,b),fill:c}))),"SpaceVault"),
    items.map(([id,t])=>h("button.navb",{"aria-current":S.page===id?"page":null,disabled:(id==="map"||id==="big")&&!S.sum||!!S.scanning,onclick:()=>go(id)},icon(id),t)),
    h("div.navfoot",0,S.info?(S.info.admin?"Running as administrator":"Nothing is deleted without asking you first."):""))}
function go(p){hideTip();S.page=p;main.scrollTop=0;draw();main.focus({preventScroll:true})}
function draw(){drawNav();hideTip();if(S.scanning){main.replaceChildren(scanView());return}main.replaceChildren(h("div.wrap",0,({home:homeView,map:mapView,apps:appsView,clean:cleanView,big:bigView,hist:histView})[S.page]()))}
const wait=t=>h("div.card.empty",0,t);
const head=(t,p,...right)=>h("div.head",0,h("div",0,h("h1",0,t),p?h("p",0,p):""),h("div.row",0,right));

// ---------- scanning ----------
function scanView(){const x=S.scanning;return h("div.wrap",0,h("div.card",{style:"max-width:640px;margin:12vh auto 0;width:100%"},h("h1",0,"Scanning "+x.path),h("div.bar",0,h("i",{id:"pbar"})),h("div.row",{style:"justify-content:space-between"},h("span",{id:"pnum"},"Starting…"),h("button.btn",{onclick:()=>call("cancel")},"Cancel")),h("p.path",{id:"ppath"}," "),h("p.dim",{style:"margin-top:12px"},"SpaceVault only reads names, sizes and dates. It doesn't open your files.")))}
function onProgress(d){const b=document.getElementById("pbar");if(!b||!S.scanning)return;const t=S.scanning.used;b.style.width=t?Math.min(99,100*d.bytes/t)+"%":"60%";document.getElementById("pnum").textContent=`${n0(d.files)} files, ${size(d.bytes)}`;document.getElementById("ppath").textContent=d.path}
const scan=tryDo(async path=>{const d=S.info.drives.find(x=>x.root.toLowerCase()===path.toLowerCase());S.scanning={path,used:d?d.total-d.free:0};draw();
  try{const r=await call("scan",{path});if(r){S.sum=r;S.node=null;S.big=null;S.hist=null;S.clean=null;S.apps=null;S.bigSel.clear();S.pickSel={};S.info=await call("init");S.node=await call("node",{path:r.root});if(!r.isDrive)S.page="map";else S.page="home"}}
  finally{S.scanning=null;draw()}
  if(S.sum)background()});
async function background(){try{await loadApps();draw();await loadClean();draw()}catch(e){toast(e.message)}}
async function loadApps(refresh){const r=await call("apps",{refresh:!!refresh});S.apps=r.apps;S.since=r.since}
async function loadClean(){S.cleanErr=null;try{S.clean=await call("cleanup")}catch(e){S.cleanErr=e.message;throw e}}
const pickFolder=tryDo(async()=>{const p=await call("pickFolder");if(p)scan(p)});
const elevate=tryDo(async()=>{await call("elevate")});
async function refreshSum(){S.info=await call("init");if(S.sum){S.sum=await call("use",{path:S.sum.root});if(S.node)try{S.node=await call("node",{path:S.node.path})}catch{S.node=await call("node",{path:S.sum.root})}S.big=null}}

// ---------- shared pieces ----------
/** Top seven get a colour; the rest are grouped so colours never repeat. */
function parts(node,withHidden){
  const kids=node.children.filter(c=>c.size>0),top=kids.slice(0,kids.length===8?8:7),rest=kids.slice(top.length);
  const out=top.map((c,i)=>({name:c.name,value:c.size,color:i<7?SLOT(i):"var(--s8)",note:c.what,path:c.path,go:c.dir?()=>openNode(c.path):null}));
  const other=rest.reduce((a,c)=>a+c.size,0)+node.moreSize;if(other>0)out.push({name:`${n0(rest.length+node.more)} smaller items`,value:other,color:"var(--other)"});
  const hid=withHidden?hidden():0;if(hid>0)out.push({name:"Can't be read without admin",value:hid,color:"var(--hidden)",note:"Space that is in use but that Windows doesn't let SpaceVault look into: restore points, protected folders and the file system's own records."});
  return out}
function hidden(){const m=S.sum;if(!m||!m.isDrive)return 0;const x=m.total-m.free-m.size;return x>(m.total-m.free)*.005?x:0}
function kindParts(cats){return cats.map((v,i)=>({name:S.info.kinds[i],value:v,color:KIND(i)}))}
const openNode=tryDo(async path=>{S.node=await call("node",{path});S.rings=null;S.page="map";main.scrollTop=0;draw()});
const recycle=tryDo(async paths=>{const r=await call("recycle",{paths});if(!r)return false;toast(`Moved ${r.count===1?"1 item":r.count+" items"} (${size(r.moved)}) to the Recycle Bin.${r.failed?` ${r.failed} could not be moved.`:""} Empty the bin in Clean up to free the space.`);await refreshSum();S.clean=null;draw();loadClean().then(draw).catch(()=>{});return true});
const openPath=tryDo(p=>call("open",{path:p}));
function adminNote(){if(S.info.admin||!hidden()||hidden()<1*2**30)return"";return h("div.note",0,h("p",0,`${size(hidden())} is in places Windows hides from normal programs. Scan as administrator to see more of it, and to get better app usage records.`),h("button.btn",{onclick:elevate},"Restart as administrator"))}

// ---------- apps: is it used? ----------
const VERDICT={used:["In use","ok","var(--s1)"],unused:["Not used lately","bad","var(--s2)"],none:["No sign of use","warn","var(--s4)"],unsure:["Can't tell","none","var(--other)"],keep:["Needed, keep","ok","var(--s3)"]};
function verdict(a){
  const lim=S.months*30.4*DAY,now=Date.now();
  if(a.kind==="runtime")return["keep","Other programs depend on it."];
  if(a.kind==="driver")return["keep","Supports your hardware."];
  if(a.kind==="security")return["keep","Protects this PC. Only remove it if you're replacing it."];
  if(a.windows)return["keep","Part of Windows."];
  if(/onedrive/i.test(a.name)||/onedrive/i.test(a.sharedWith||""))return["unsure","It can sync your files without being opened. Check that nothing important depends on it."];
  if(a.last&&now-a.last<lim)return["used","Opened "+ago(a.last).toLowerCase()+"."];
  if(a.kind==="tool")return["unsure",a.running||a.service?"Runs in the background or is used by other programs.":"Used from a terminal or by other programs, which Windows doesn't record here."];
  if(a.last)return["unused",`Last opened ${date(a.last)}.`+(a.running?" Still running in the background.":"")];
  if(a.installed&&now-a.installed<lim)return["unsure","Installed or updated "+ago(a.installed).toLowerCase()+". No record of you opening it yet."];
  if(a.running||a.service)return["unsure","Runs in the background, but there is no record of you opening it."];
  return["none","Windows has no record of you opening it"+(S.since?" (records go back to "+date(S.since)+")":"")+"."]}
function judged(){return(S.apps||[]).map(a=>{const[v,why]=verdict(a);return{...a,v,why}})}
const sum=(l,f)=>l.reduce((a,x)=>a+f(x),0);

// ---------- pages ----------
function homeView(){
  const m=S.sum,out=[head("Your storage","See what fills your drives, and what you can remove.",m?h("button.btn",{onclick:report},"Save PDF report"):"",h("button.btn",{onclick:pickFolder},"Scan a folder…"))];
  out.push(h("div.drives",0,S.info.drives.map(d=>{const used=d.total-d.free,low=d.free/d.total<.1,cur=m&&m.root===d.root;return h("div.card.drive",0,
    h("div.top",0,h("h2",0,(d.label||(d.system?"Windows drive":"Drive"))+" ("+d.root.slice(0,2)+")"),low?flag("bad","Low on space"):""),
    h("div",0,h("span.hero",0,size(d.free))," free"),h("div.meter"+(low?".low":""),0,h("i",{style:`width:${100*used/d.total}%`})),
    h("div.top",0,h("span.dim",0,`${size(used)} used of ${size(d.total)}`),h("button.btn"+(cur?"":(d.system||!m)?".main":""),{onclick:()=>scan(d.root)},cur?"Scan again":"Scan "+d.root.slice(0,2))))})));
  if(!m){out.push(h("div.card.empty",0,"Scan a drive to see a chart of what is using it. This usually takes under a minute or two."));return out}
  if(!m.isDrive||!S.node)return out;
  const pf=S.clean&&S.clean.find(c=>c.id==="pagefiles");
  if(pf)out.push(h("div.note.alert",0,h("p",0,flag("bad",""),h("b",0," A damaged Windows setting is using "+size(pf.size)+"."),` Windows made ${pf.paths.length} page files (extra memory on disk) where one is normal. You can fix this in Windows' own settings.`),h("button.btn.main",{onclick:()=>go("clean")},"See how to fix it")));
  out.push(adminNote());
  const root=S.rootNode&&S.rootNode.root===m.root&&S.rootNode.t===m.finished&&S.rootNode.size===m.size?S.rootNode.node:null;
  if(!root){call("node",{path:m.root}).then(n=>{S.rootNode={root:m.root,t:m.finished,size:m.size,node:n};if(S.page==="home")draw()}).catch(e=>toast(e.message));out.push(wait("Drawing the chart…"));return out}
  const J=S.apps?judged():null,un=J&&J.filter(a=>a.v==="unused"||a.v==="none"),C=S.clean,safe=C&&C.filter(c=>c.group==="safe"||c.group==="rebuild"),rev=C&&C.filter(c=>c.group==="review");
  const line=(v,t,d,p)=>h("div.it",0,h("div",0,h("div",0,t),h("div.sub",0,d)),h("span.v.num",0,v),h("button.btn.small",{onclick:()=>go(p),"aria-label":"Review: "+t},"Review"));
  out.push(h("div.two",0,
    h("div.card",0,h("div.head",0,h("div",0,h("h2",0,"What is using "+m.root.slice(0,2)),h("p",0,"Click a slice to look inside that folder.")),h("button.btn",{onclick:()=>openNode(m.root)},"Browse all folders")),pieWithLegend(parts(root,true),"Space used by folder",size(m.total-m.free),"used","tall")),
    h("div.stack",0,
      h("div.card",0,h("h2",0,"Space you can get back"),h("div.big3",0,
        C?line(size(sum(safe,c=>c.size)),"Caches and leftovers","Safe to clear. Apps recreate what they need.","clean"):h("div.it",0,h("span.dim",0,"Looking for caches and leftovers…")),
        J?line(size(sum(un,a=>a.size)),`${un.length} apps you don't seem to use`,`Not opened in the last ${S.months} months, or no record of use.`,"apps"):h("div.it",0,h("span.dim",0,"Checking which apps you use…")),
        rev&&rev.length?line(size(sum(rev,c=>c.size)),"Files to check yourself","Old installers and packages from idle projects.","clean"):"")),
      h("div.card",0,h("h2",0,"By type of file"),pieWithLegend(kindParts(m.cats),"Space used by file type",size(m.size),"in files","sm")))));
  out.push(h("p.sub",0,`Scanned ${n0(m.files)} files in ${n0(m.dirs)} folders in ${Math.round(m.seconds)} seconds. Sizes show real space used on disk.`+(m.linked>2**28?` ${size(m.linked)} of files that Windows lists in two places are counted once.`:"")));
  return out}

/** One table row. Folders open in place, like a tree; the name opens the folder's own page. */
function treeRow(c,total,depth,color){
  let kids=null;const arrow=c.dir&&c.files>0?h("button.twist",{"aria-expanded":"false","aria-label":"Expand "+c.name},"›"):h("span.twist"),row=h("tr",0,
    h("td",0,h("div.name",{style:`padding-left:${depth*22}px`},arrow,depth?"":h("i.sw",{style:"background:"+(color||"var(--other)")}),h("div",0,c.dir?h("button.link.t",{onclick:()=>openNode(c.path)},c.name):h("span.t",0,c.name),h("div.sub",0,c.denied?"Partly or fully hidden without administrator. ":"",c.what)))),
    h("td.num",0,size(c.size)),h("td",0,h("div.share",0,h("i",{style:`width:${total?100*c.size/total:0}%`}))),h("td.num",0,c.dir?n0(c.files):""),h("td",{title:date(c.last),style:"white-space:nowrap"},c.last?ago(c.last):""),
    h("td.acts",0,h("button.btn.small",{onclick:()=>openPath(c.path),"aria-label":"Show "+c.name+" in Explorer"},"Show"),h("button.btn.small",{disabled:!!c.locked,title:c.locked||"You can restore it from the Recycle Bin",onclick:()=>recycle([c.path]),"aria-label":"Move "+c.name+" to the Recycle Bin"},"Recycle")));
  row.shut=()=>{if(kids){for(const k of kids){if(k.shut)k.shut();k.remove()}kids=null;arrow.setAttribute("aria-expanded","false")}};
  if(arrow.tagName==="BUTTON")arrow.onclick=tryDo(async()=>{if(kids){row.shut();return}
    arrow.disabled=true;try{const n=await call("node",{path:c.path});if(kids)return;const show=n.children.slice(0,60),rest=n.children.length-show.length+n.more;
      kids=show.map(k=>treeRow(k,n.size,depth+1));if(rest)kids.push(h("tr",0,h("td",{colspan:6},h("button.link",{style:`padding-left:${(depth+1)*22+26}px`,onclick:()=>openNode(c.path)},`${n0(rest)} more in ${c.name}`))));
      row.after(...kids);arrow.setAttribute("aria-expanded","true")}finally{arrow.disabled=false}});
  return row}
function places(){const r=S.sum.root.toLowerCase();return S.info.places.filter(p=>p.toLowerCase().startsWith(r)&&S.sum.isDrive)}

function mapView(){
  const n=S.node;if(!n)return wait("Loading…");
  const segs=[],base=S.sum.root;let acc=base.replace(/\\$/,"");segs.push([base,base]);for(const p of n.path.slice(acc.length).split("\\").filter(Boolean)){acc+="\\"+p;segs.push([p,acc])}
  const P=parts(n,n.isRoot),color=new Map(P.filter(p=>p.path).map(p=>[p.path,p.color]));
  let chart;const total=sum(P,p=>p.value);
  if(!P.length)chart=h("div.empty",0,n.denied?"Windows doesn't allow this folder to be read. Restart as administrator to see inside.":"This folder uses no space.");
  else if(S.view==="pie")chart=pieWithLegend(P,"Space used inside "+n.name,size(total),n.isRoot&&S.sum.isDrive?"used":"in this folder","tall");
  else if(S.view==="blocks"){chart=h("div",{style:"margin-top:14px"});requestAnimationFrame(()=>chart.append(blocks(P,chart.clientWidth,400)))}
  else{const r=S.rings&&S.rings.path===n.path?S.rings:null;if(!r){call("rings",{path:n.path}).then(x=>{S.rings=x;if(S.page==="map"&&S.view==="rings")draw()});chart=h("div.empty",0,"Drawing…")}
    else chart=h("div",{style:"margin-top:14px"},h("div",{style:"max-width:470px;margin:0 auto"},rings(r,p=>color.get(p)||"var(--other)",openNode)),h("p.sub",{style:"text-align:center;margin:10px 0"},"The inner ring is what's directly in this folder. Each ring further out is one level deeper."),h("div.keys",{style:"justify-content:center"},P.filter(p=>p.path&&p.go).map(p=>h("span",0,h("i.sw",{style:"background:"+p.color}),p.name))))}
  const views=[["pie","Pie"],["rings","Rings"],["blocks","Blocks"]];
  return[h("div.head",0,h("div.crumbs",0,segs.map(([t,p],i)=>i===segs.length-1?h("span",0,t):[h("button",{onclick:()=>openNode(p)},t),h("span.dim",{style:"font-weight:400;padding:0"},"›")])),
      h("div.row",0,h("div.pick",{role:"group","aria-label":"Chart type"},views.map(([id,t])=>h("button",{"aria-pressed":String(S.view===id),onclick:()=>{S.view=id;draw()}},t))),h("button.btn",{onclick:()=>openPath(n.path)},"Open in Explorer"))),
    places().length?h("div.row",{role:"group","aria-label":"Go to"},h("span.dim",0,"Go to"),places().map(p=>h("button.btn.small",{title:p,onclick:()=>openNode(p)},p.toLowerCase().endsWith("\\local")?"App data (Local)":p.toLowerCase().endsWith("\\roaming")?"App data (Roaming)":p.split("\\").pop()))):"",
    h("div.two",0,h("div.card",0,h("h2",0,"What takes up the space"),chart),
      h("div.card",0,h("h2",0,"About this folder"),h("p",{style:"color:var(--ink);margin-top:8px"},n.what),
        h("dl",0,h("dt",0,"Size"),h("dd",0,size(n.size)),h("dt",0,"Contains"),h("dd",0,`${n0(n.files)} files, ${n0(n.dirs)} folders`),h("dt",0,"Last changed"),h("dd",{title:date(n.last)},ago(n.last)),h("dt",0,"Belongs to"),h("dd",0,({system:"Windows",app:"Programs",cache:"Temporary data",yours:"You",dev:"Developer tools"})[n.tag]||"Unknown")),
        h("h2",{style:"margin-top:22px"},"Types of file inside"),segbar(kindParts(n.cats),true),
        h("div.legend",{style:"margin-top:8px"},kindParts(n.cats).filter(k=>k.value>0).sort((a,b)=>b.value-a.value).slice(0,5).map(k=>h("div.leg",0,h("i.sw",{style:"background:"+k.color}),h("span.nm",0,k.name),h("span.num",0,size(k.value)),h("span.num.dim",0,pct(k.value,n.size))))))),
    h("div.card",0,h("h2",0,"Everything in this folder"),h("p",0,"Use the arrow to look inside a folder here, or click its name to open it with its own chart."),h("div.tablewrap",0,h("table",0,h("thead",0,h("tr",0,h("th",0,"Name"),h("th.num",0,"Size"),h("th",0,"Share"),h("th.num",0,"Files"),h("th",0,"Last changed"),h("th",0,h("span",{"aria-label":"Actions"})))),
      h("tbody",0,n.children.map(c=>treeRow(c,n.size,0,color.get(c.path))))),
      n.more?h("p.sub",{style:"padding:10px"},`And ${n0(n.more)} smaller items, ${size(n.moreSize)} in total.`):""))]}

function appsView(){
  if(!S.apps){if(!S.loading){S.loading=loadApps().catch(e=>toast(e.message)).finally(()=>{S.loading=null;if(S.page==="apps")draw()})}return[head("Apps"),wait("Checking your installed apps and when you last opened them…")]}
  const J=judged(),by=v=>J.filter(a=>a.v===v),q=S.appFind.toLowerCase();
  const tabs=[["unused","Suggested to remove",a=>a.v==="unused"||a.v==="none"],["unsure","Can't tell",a=>a.v==="unsure"],["used","In use",a=>a.v==="used"],["keep","Keep",a=>a.v==="keep"],["all","All",()=>true]];
  const f=tabs.find(t=>t[0]===S.appShow)[2],list=J.filter(a=>f(a)&&(!q||(a.name+" "+a.publisher).toLowerCase().includes(q)));
  const body=h("tbody",0,list.map(a=>h("tr",0,h("td",0,h("div.t",0,a.name),h("div.sub",0,[a.publisher,a.store?"Microsoft Store":""].filter(Boolean).join(" · "))),h("td",0,flag(VERDICT[a.v][1],VERDICT[a.v][0]),h("div.sub",0,a.why)),
    h("td",{style:"white-space:nowrap",title:a.evidence||""},a.last?date(a.last):"No record"),h("td.num",{title:a.sizeFrom==="measured"?"Measured on disk":a.sizeFrom==="installer"?"Reported by the installer, not measured":""},a.sharedWith?h("div.sub",0,"Part of "+a.sharedWith):a.size?(a.sizeFrom==="installer"?"~":"")+size(a.size):"Unknown"),
    h("td.acts",0,a.folder?h("button.btn.small",{onclick:()=>openPath(a.folder),"aria-label":"Show "+a.name+" in Explorer"},"Show"):"",a.v==="keep"?"":h("button.btn.small",{onclick:tryDo(async()=>{if(await call("uninstall",{id:a.id}))toast("Finish in the window that opened. Then choose Check again.")}),"aria-label":"Uninstall "+a.name},"Uninstall")))));
  const search=h("input",{type:"search",placeholder:"Find an app",value:S.appFind,"aria-label":"Find an app",oninput:e=>{S.appFind=e.target.value;const p=e.target.selectionStart;draw();const i=main.querySelector("input[type=search]");i.focus();i.setSelectionRange(p,p)}});
  const un=[...by("unused"),...by("none")];
  return[head("Apps",`Based on the records Windows keeps when you open an app${S.since?", going back to "+date(S.since):""}. It's a good hint, not proof: check before you uninstall.`,h("button.btn",{onclick:tryDo(async()=>{S.apps=null;S.loading=loadApps(true).finally(()=>{S.loading=null;draw()});draw();await S.loading})},"Check again")),
    h("div.row",0,h("span",0,"Not opened for"),h("div.pick",{role:"group","aria-label":"Not opened for"},[1,3,6].map(m=>h("button",{"aria-pressed":String(S.months===m),onclick:()=>{S.months=m;draw()}},m===1?"1 month":m+" months"))),search),
    h("div.card",0,h("h2",0,`${un.length} apps you may not need use ${size(sum(un,a=>a.size))}`),segbar(["used","keep","unsure","none","unused"].map(v=>({name:`${VERDICT[v][0]} (${by(v).length})`,value:sum(by(v),a=>a.size),color:VERDICT[v][2],ink:v==="none"?"#0b0b0b":null})))),
    h("div.card",0,h("div.pick",{role:"group","aria-label":"Show"},tabs.map(([id,t,fn])=>h("button",{"aria-pressed":String(S.appShow===id),onclick:()=>{S.appShow=id;draw()}},`${t} (${J.filter(fn).length})`))),
      list.length?h("div.tablewrap",0,h("table",0,h("thead",0,h("tr",0,h("th",0,"App"),h("th",{style:"width:38%"},"Usage"),h("th",0,"Last opened"),h("th.num",0,"Size"),h("th",0,""))),body)):h("div.empty",0,"No apps here."),
      list.some(a=>a.sizeFrom==="installer")?h("p.sub",{style:"padding:10px"},"~ means the size comes from the app's installer and could not be measured."):"")]}

function cleanView(){
  if(!S.clean&&S.cleanErr)return[head("Clean up","",h("button.btn",{onclick:()=>{S.cleanErr=null;draw()}},"Try again")),wait("The list could not be loaded: "+S.cleanErr)];
  if(!S.clean){if(!S.loadingC)S.loadingC=loadClean().catch(e=>toast(e.message)).finally(()=>{S.loadingC=null;if(S.page==="clean")draw()});return[head("Clean up"),wait("Looking for files you can clear…")]}
  const C=S.clean,G=(id,t,d)=>{const l=C.filter(c=>c.group===id);return l.length?h("div.card",0,h("div.head",0,h("div",0,h("h2",0,t),h("p",0,d)),h("span.v",{style:"font-size:20px;font-weight:600"},size(sum(l,c=>c.size)))),h("div",{style:"margin-top:6px"},l.map(item))):""};
  const run=c=>tryDo(async e=>{const card=e.target.closest(".card");card.classList.add("busy");try{const r=await call("clean",{id:c.id});if(!r)return;await loadClean();await refreshSum();toast(`Freed about ${size(r.freed)}.${r.skipped?` ${n0(r.skipped)} files in use were left alone.`:""}`)}finally{card.classList.remove("busy");draw()}});
  function item(c){
    const act=c.action==="bin"?h("button.btn",{onclick:run(c)},"Empty bin"):c.action==="clean"?h("button.btn",{onclick:run(c),"aria-label":"Clear "+c.title},"Clear"):c.action==="show"?h("button.btn",{onclick:()=>openPath(c.paths[0])},"Show file"):c.action==="memory"?h("button.btn.main",{onclick:tryDo(()=>call("settings",{page:"memory"}))},"Open the setting"):c.action==="storage"?h("button.btn",{onclick:tryDo(()=>call("settings",{page:"storage"}))},"Open Windows Settings"):"";
    const row=h("div.item",0,h("div",0,h("div",0,c.title),h("div.sub",0,c.why),c.command?h("div",{style:"margin-top:6px"},h("code",0,c.command)):""),h("span.num",0,size(c.size)),h("div.acts",0,act));
    if(c.action!=="pick")return row;
    const sel=S.pickSel[c.id]||(S.pickSel[c.id]=new Set()),btn=h("button.btn",{disabled:!sel.size,onclick:async()=>{if(await recycle([...sel]))sel.clear()}}),upd=()=>{btn.textContent=sel.size?`Recycle ${sel.size} (${size(sum(c.files.filter(f=>sel.has(f.path)),f=>f.size))})`:"Select files below";btn.disabled=!sel.size};upd();row.lastChild.append(btn);
    return h("div",{style:"border-bottom:1px solid var(--line)"},row,h("details",{style:"padding-bottom:12px",open:sel.size>0},h("summary",0,`Choose from ${c.files.length} items`),h("div.tablewrap",0,h("table",0,h("tbody",0,c.files.map(f=>h("tr",0,h("td",{style:"width:36px"},h("input",{type:"checkbox",checked:sel.has(f.path),"aria-label":f.path,onchange:e=>{e.target.checked?sel.add(f.path):sel.delete(f.path);upd()}})),h("td",0,h("div.t",{style:"overflow-wrap:anywhere"},f.path),f.note?h("div.sub",0,f.note):""),h("td",{style:"white-space:nowrap"},ago(f.last)),h("td.num",0,size(f.size)))))))))}
  return[head("Clean up","Clear what you don't need. SpaceVault always asks before it deletes.",h("button.btn",{onclick:()=>{S.clean=null;draw()}},"Check again")),
    G("guide","Bigger steps","These need another tool or a Windows setting, so SpaceVault only shows you how."),
    G("safe","Safe to clear","Temporary files and caches. Deleted permanently, and recreated by apps when needed."),
    G("rebuild","Developer downloads","Copies your tools can download again. The next install or build will be slower."),
    G("review","Check these yourself","Pick what you don't need. It goes to the Recycle Bin."),
    C.length?"":wait("Nothing worth clearing was found."),
    S.sum?"":h("p.sub",0,"Scan your Windows drive to also find packages in projects you haven't touched.")]}

function bigView(){
  if(!S.big){call("big").then(b=>{S.big=b;if(S.page==="big")draw()}).catch(e=>toast(e.message));return[head("Biggest files"),wait("Loading…")]}
  const sel=S.bigSel,B=S.big,btn=h("button.btn.main",{onclick:async()=>{if(await recycle([...sel])){sel.clear();draw()}}}),label=h("span"),bar=h("div.selbar",0,label,btn);
  const upd=()=>{const t=sum(B.filter(f=>sel.has(f.path)),f=>f.size);label.textContent=`${sel.size} selected, ${size(t)}`;btn.textContent="Move to Recycle Bin";bar.style.display=sel.size?"flex":"none"};upd();
  const max=B.length?B[0].size:1;
  return[head("Biggest files",`The ${B.length} largest files on ${S.sum.root}. Files that Windows or your programs need can't be selected.`),
    h("div.card",0,B.length?h("div.tablewrap",{style:"margin-top:0"},h("table",0,h("thead",0,h("tr",0,h("th",0,""),h("th",0,"File"),h("th",0,"Type"),h("th",0,"Last changed"),h("th",0,""),h("th.num",0,"Size"),h("th",0,""))),h("tbody",0,B.map(f=>h("tr",0,
      h("td",{title:f.locked||""},h("input",{type:"checkbox",disabled:!!f.locked,checked:sel.has(f.path),"aria-label":"Select "+f.name,onchange:e=>{e.target.checked?sel.add(f.path):sel.delete(f.path);upd()}})),
      h("td",0,h("div.t",{style:"overflow-wrap:anywhere"},f.name),h("div.sub",0,f.path.slice(0,-f.name.length-1)),f.locked?h("div.sub",0,f.locked):""),h("td",{style:"white-space:nowrap"},S.info.kinds[f.kind]),h("td",{style:"white-space:nowrap",title:date(f.last)},ago(f.last)),
      h("td",0,h("div.share",0,h("i",{style:`width:${100*f.size/max}%`}))),h("td.num",0,size(f.size)),h("td.acts",0,h("button.btn.small",{onclick:()=>openPath(f.path),"aria-label":"Show "+f.name+" in Explorer"},"Show"))))))):h("div.empty",0,"No files over 10 MB."),bar)]}

function histView(){
  if(!S.hist){call("history").then(x=>{S.hist=x;if(S.page==="hist")draw()}).catch(e=>toast(e.message));return[head("Changes"),wait("Loading…")]}
  const H=S.hist;if(!H.points.length)return[head("Changes","See what grew between scans."),wait("Scan your drive to start tracking.")];
  const max=Math.max(1,...H.changes.map(c=>Math.abs(c.delta))),t=H.points[H.points.length-1].total;
  return[head("Changes","SpaceVault saves folder sizes after each scan of a drive, on this PC only, so you can see what grew."),
    h("div.card",0,h("h2",0,"Used space on "+H.root.slice(0,2)),h("div",{style:"margin-top:14px"},trend(H.points,t))),
    h("div.card",0,h("h2",0,"What changed since the previous scan"),
      !H.from?h("div.empty",0,"This was the first scan. Scan again in a few days to see which folders grew."):!H.changes.length?h("div.empty",0,`No folder changed by 20 MB or more since ${new Date(H.from).toLocaleString()}.`):
      [h("p",0,`From ${new Date(H.from).toLocaleString()} to ${new Date(H.to).toLocaleString()}`),h("div.keys",{style:"margin-top:10px"},h("span",0,h("i.sw",{style:"background:var(--pos)"}),"Grew"),h("span",0,h("i.sw",{style:"background:var(--neg)"}),"Shrank")),
       h("div.tablewrap",0,h("table",0,h("tbody",0,H.changes.map(c=>{const w=100*Math.abs(c.delta)/max,up=c.delta>0;return h("tr",0,h("td",0,h("button.link",{style:"overflow-wrap:anywhere",onclick:()=>S.sum?openNode(c.path):openPath(c.path)},c.path)),h("td.num",0,(up?"+":"")+size(c.delta)),
         h("td",{style:"width:38%"},h("div",{style:"display:grid;grid-template-columns:1fr 1fr;height:12px"},h("div",{style:"border-right:1px solid var(--axis)"},up?"":h("div",{style:`height:12px;margin-left:auto;width:${w}%;background:var(--neg);border-radius:4px 0 0 4px`})),h("div",0,up?h("div",{style:`height:12px;width:${w}%;background:var(--pos);border-radius:0 4px 4px 0`}):""))))}))))])]}

// ---------- PDF ----------
const report=tryDo(async()=>{
  const m=S.sum,root=await call("node",{path:m.root});if(!S.big)S.big=await call("big");if(!S.apps)await loadApps();if(!S.clean)await loadClean();
  const P=parts(root,true),un=judged().filter(a=>a.v==="unused"||a.v==="none").slice(0,25),T=(heads,rows)=>h("table",0,h("thead",0,h("tr",0,heads.map((x,i)=>h(i===heads.length-1?"th.num":"th",0,x)))),h("tbody",0,rows.map(r=>h("tr",0,r.map((x,i)=>h(i===r.length-1?"td.num":"td",0,x))))));
  document.getElementById("report").replaceChildren(h("h1",0,"Storage report for "+m.root.slice(0,2)),h("p.dim",0,`${date(m.finished)}. ${size(m.free)} free of ${size(m.total)}.`),
    h("section",0,h("h2",0,"What is using the space"),pieWithLegend(P,"By folder",size(m.total-m.free),"used")),h("section",0,h("h2",0,"By type of file"),pieWithLegend(kindParts(m.cats),"By type",size(m.size),"in files")),
    h("section",0,h("h2",0,"What the main folders are for"),T(["Folder","What it is","Size"],root.children.slice(0,10).map(c=>[c.name,c.what,size(c.size)]))),
    h("section.long",0,h("h2",0,`Apps not opened in ${S.months} months, or with no record of use`),un.length?T(["App","Usage","Size"],un.map(a=>[a.name,a.why,a.size?size(a.size):"Unknown"])):h("p",0,"None found.")),
    h("section.long",0,h("h2",0,"Space that can be cleared"),T(["Item","Details","Size"],S.clean.map(c=>[c.title,c.why,size(c.size)]))),h("section.long",0,h("h2",0,"Biggest files"),T(["File","Last changed","Size"],S.big.slice(0,20).map(f=>[f.path,date(f.last),size(f.size)]))));
  const p=await call("pdf");if(p)toast("Saved "+p)});

(async()=>{try{S.info=await call("init");draw();if(window.AUTOSCAN){const d=S.info.drives.find(x=>x.system);if(d)scan(d.root)}}catch(e){toast(e.message)}})();
