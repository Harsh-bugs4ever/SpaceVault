"use strict";
// Small chart kit. All names come from the user's disk, so text is only ever set as text, never as HTML.
const SVGNS="http://www.w3.org/2000/svg";
function add(el,kids){for(const k of kids.flat(9))if(k!=null&&k!==false)el.append(k.nodeType?k:String(k));return el}
function props(el,p){for(const k in p||{}){const v=p[k];if(v==null||v===false)continue;if(k.startsWith("on"))el.addEventListener(k.slice(2),v);else if(k==="style")el.style.cssText=v;else el.setAttribute(k,v===true?"":v)}return el}
function h(tag,p,...kids){const [t,...c]=tag.split(".");const el=document.createElement(t||"div");if(c.length)el.className=c.join(" ");return add(props(el,p),kids)}
function s(tag,p,...kids){const [t,...c]=tag.split(".");const el=document.createElementNS(SVGNS,t);if(c.length)el.setAttribute("class",c.join(" "));return add(props(el,p),kids)}

function size(b){const neg=b<0;b=Math.abs(b);const u=["bytes","KB","MB","GB","TB"];let i=0;while(b>=1024&&i<4){b/=1024;i++}
  return (neg?"−":"")+(i===0?Math.round(b):b>=100?Math.round(b).toLocaleString():b.toFixed(1))+" "+u[i]}
function pct(v,t){if(!t)return"0%";const p=100*v/t;return p>0&&p<1?"<1%":Math.round(p)+"%"}
/** Swap an element's content; lists may be nested. */
function fill(el,...kids){el.replaceChildren();return add(el,kids)}
const n0=n=>Number(n).toLocaleString();

const tip=document.getElementById("tip");
function hideTip(){tip.style.display="none"}
function showTip(x,y,value,label,extra){tip.replaceChildren(h("b",0,value),h("span",0,label),extra?h("div.sub",0,extra):"");tip.style.display="block";
  const r=tip.getBoundingClientRect();tip.style.left=Math.max(6,Math.min(innerWidth-r.width-8,x+14))+"px";tip.style.top=(y+18+r.height>innerHeight?y-r.height-12:y+18)+"px"}
function tipOn(el,value,label,extra){
  el.addEventListener("pointermove",e=>showTip(e.clientX,e.clientY,value,label,extra));el.addEventListener("pointerleave",hideTip);
  el.addEventListener("focus",()=>{if(!el.matches(":focus-visible"))return;const r=el.getBoundingClientRect();showTip(r.left+r.width/2,r.top+r.height/2,value,label,extra)});el.addEventListener("blur",hideTip);return el}
function keyGo(fn){return e=>{if(e.key==="Enter"||e.key===" "){e.preventDefault();fn()}}}

const inkOn=c=>c==="var(--s4)"||c==="var(--hidden)"?"#0b0b0b":c==="var(--other)"?"var(--other-ink)":"#fff";
const SLOT=i=>i<7?`var(--s${i+1})`:"var(--other)";
const KIND=i=>i<8?`var(--s${i+1})`:"var(--other)";

function arc(cx,cy,r0,r1,a0,a1){if(a1-a0>=Math.PI*2-1e-4)a1=a0+Math.PI*2-1e-3;const big=a1-a0>Math.PI?1:0,p=(r,a)=>(cx+r*Math.sin(a)).toFixed(2)+" "+(cy-r*Math.cos(a)).toFixed(2);
  return`M${p(r1,a0)}A${r1} ${r1} 0 ${big} 1 ${p(r1,a1)}L${p(r0,a1)}A${r0} ${r0} 0 ${big} 0 ${p(r0,a0)}Z`}

/** Pie with a hole for the total. parts: [{name,value,color,go?,note?}] */
function pie(parts,title,center,sub){
  const total=parts.reduce((a,p)=>a+p.value,0)||1,g=s("g");let a=0;const slices=[];
  for(const p of parts){const w=p.value/total*Math.PI*2;if(w<=0){slices.push(null);continue}
    const el=s("path."+(p.go?"slice.go":"slice"),{d:arc(160,160,82,156,a,a+w),fill:p.color,tabindex:0,role:p.go?"button":"img","aria-label":`${p.name}, ${size(p.value)}, ${pct(p.value,total)}`});
    tipOn(el,size(p.value)+"  ·  "+pct(p.value,total),p.name,p.note);
    if(p.go){el.addEventListener("click",()=>{hideTip();p.go()});el.addEventListener("keydown",keyGo(p.go))}
    g.append(el);slices.push(el);
    if(w>.42){const m=a+w/2;g.append(s("text.pct",{x:160+119*Math.sin(m),y:160-119*Math.cos(m),fill:inkOn(p.color)},pct(p.value,total)))}
    a+=w}
  const svg=s("svg.chart",{viewBox:"0 0 320 320",role:"group","aria-label":title},g,s("text.cbig",{x:160,y:164},center),s("text.csmall",{x:160,y:184},sub||""));
  return{svg,slices,total}}
function legend(parts,total){return h("div.legend",0,parts.map(p=>h(p.go?"button.leg":"div.leg",{onclick:p.go||null,title:p.name},h("i.sw",{style:"background:"+p.color}),h("span.nm",0,p.name),h("span.num",0,size(p.value)),h("span.num.dim",0,pct(p.value,total)))))}
/** Pie and its list, linked so pointing at one highlights the other. */
function pieWithLegend(parts,title,center,sub,shape){
  const c=pie(parts,title,center,sub),l=legend(parts,c.total),box=h("div.chartrow"+(shape?"."+shape:""),0,c.svg,l);
  parts.forEach((p,i)=>{const a=c.slices[i],b=l.children[i],on=v=>()=>{c.svg.classList.toggle("hot",v);if(a)a.classList.toggle("on",v);b.classList.toggle("on",v)};
    for(const e of[a,b])if(e){e.addEventListener("pointerenter",on(true));e.addEventListener("pointerleave",on(false))}});
  return box}

/** Folders inside folders, as rings. Colour marks the top-level folder; outer rings fade. */
function rings(root,colorOf,go){
  const g=s("g"),R=[62,104,132,152,166];
  (function draw(n,a0,span,depth,color){let a=a0;for(const k of n.kids||[]){const w=span*k.size/(n.size||1);const c=depth===0?colorOf(k.path):color;
    if(w>.006){const el=s("path.slice.go",{d:arc(170,170,R[depth],R[depth+1],a,a+w),fill:c,"fill-opacity":[1,.74,.52,.36][depth],tabindex:depth<2?0:null,role:"button","aria-label":k.name+", "+size(k.size)});
      tipOn(el,size(k.size)+"  ·  "+pct(k.size,root.size),k.path);el.addEventListener("click",()=>{hideTip();go(k.path)});el.addEventListener("keydown",keyGo(()=>go(k.path)));g.append(el);
      if(depth<3)draw(k,a,w,depth+1,c)}
    a+=w}})(root,0,Math.PI*2,0);
  return s("svg.chart",{viewBox:"0 0 340 340",role:"group","aria-label":"Folders inside folders"},g,s("text.cbig",{x:170,y:174,style:"font-size:21px"},size(root.size)))}

/** Squarified blocks: area = size. */
function blocks(parts,W,H){
  const box=h("div.map",{style:`height:${H}px`});parts=parts.filter(p=>p.value>0);const total=parts.reduce((a,p)=>a+p.value,0);if(!total)return box;
  let items=parts.map(p=>({p,a:p.value/total*W*H})).sort((a,b)=>b.a-a.a),x=0,y=0,w=W,hh=H;
  const worst=(r,side)=>{const t=r.reduce((a,i)=>a+i.a,0);return Math.max(...r.map(i=>Math.max(side*side*i.a/(t*t),t*t/(side*side*i.a))))};
  while(items.length){const side=Math.min(w,hh);let r=[items[0]],i=1;while(i<items.length&&worst([...r,items[i]],side)<=worst(r,side))r.push(items[i++]);
    const t=r.reduce((a,i)=>a+i.a,0)/side;let o=0;
    for(const it of r){const l=it.a/t,[X,Y,WW,HH]=w>=hh?[x,y+o,t,l]:[x+o,y,l,t];o+=l;const p=it.p;
      const el=h(p.go?"button.tile.go":"div.tile",{style:`left:${X}px;top:${Y}px;width:${Math.max(1,WW-2)}px;height:${Math.max(1,HH-2)}px;background:${p.color};color:${inkOn(p.color)};${WW<60||HH<44?"padding:0":""}`,onclick:p.go?()=>{hideTip();p.go()}:null,"aria-label":p.name+", "+size(p.value)},WW>=60&&HH>=44?[h("b",0,p.name),size(p.value)]:"");
      box.append(tipOn(el,size(p.value)+"  ·  "+pct(p.value,total),p.name,p.note))}
    if(w>=hh){x+=t;w-=t}else{y+=t;hh-=t}items=items.slice(r.length)}
  return box}

/** One whole split into parts, with amounts inside where they fit. */
function segbar(parts,thin){const total=parts.reduce((a,p)=>a+p.value,0)||1;
  const bar=h("div.seg"+(thin?".thin":""),0,parts.filter(p=>p.value>0).map(p=>{const share=p.value/total;return tipOn(h("div",{style:`flex:${share} 1 0;background:${p.color};color:${p.ink||inkOn(p.color)}`,tabindex:0,role:"img","aria-label":p.name+", "+size(p.value)},!thin&&share>.11?size(p.value):""),size(p.value)+"  ·  "+pct(p.value,total),p.name)}));
  return h("div",0,bar,h("div.keys",0,parts.filter(p=>p.value>0).map(p=>h("span",0,h("i.sw",{style:"background:"+p.color}),p.name))))}

/** Used space over time against the drive's capacity. */
function trend(points,total){
  const W=900,H=250,L=62,R=80,T=22,B=30,GB=2**30,max=total/GB,step=[5,10,25,50,100,200,250,500,1000,2000].find(v=>max/v<=5)||4000;
  const t0=points[0].time,t1=points[points.length-1].time,X=t=>t1===t0?(L+W-R)/2:L+(t-t0)/(t1-t0)*(W-L-R),Y=v=>H-B-v/GB/max*(H-T-B),g=s("g");
  for(let v=0;v<max*.95;v+=step)g.append(s("line",{x1:L,x2:W-R,y1:Y(v*GB),y2:Y(v*GB),stroke:v?"var(--line)":"var(--axis)"}),s("text.axis",{x:L-8,y:Y(v*GB)+4,"text-anchor":"end"},v+" GB"));
  g.append(s("line",{x1:L,x2:W-R,y1:Y(total),y2:Y(total),stroke:"var(--ink2)","stroke-width":1.5,"stroke-dasharray":"6 4"}),s("text.axis",{x:W-R,y:Y(total)-7,"text-anchor":"end"},"Drive is full at "+size(total)));
  const day=t=>new Date(t).toLocaleDateString(undefined,{day:"numeric",month:"short"});
  g.append(s("text.axis",{x:X(t0),y:H-8,"text-anchor":t1===t0?"middle":"start"},day(t0)));if(day(t1)!==day(t0))g.append(s("text.axis",{x:X(t1),y:H-8,"text-anchor":"end"},day(t1)));
  if(points.length>1){const d=points.map((p,i)=>(i?"L":"M")+X(p.time)+" "+Y(p.used)).join("");g.append(s("path",{d:d+`L${X(t1)} ${Y(0)}L${X(t0)} ${Y(0)}Z`,fill:"var(--s1)","fill-opacity":.1}),s("path",{d,fill:"none",stroke:"var(--s1)","stroke-width":2,"stroke-linejoin":"round"}))}
  const last=points[points.length-1];g.append(s("circle",{cx:X(last.time),cy:Y(last.used),r:5,fill:"var(--s1)",stroke:"var(--card)","stroke-width":2}),s("text.axis",{x:X(last.time)+10,y:Y(last.used)+4,style:"fill:var(--ink);font-weight:600"},size(last.used)));
  const cross=s("line",{y1:T,y2:H-B,stroke:"var(--axis)",visibility:"hidden"});g.append(cross);
  const svg=s("svg.chart",{viewBox:`0 0 ${W} ${H}`,role:"img","aria-label":`Used space over ${points.length} scans, now ${size(last.used)}`},g);
  svg.addEventListener("pointermove",e=>{const r=svg.getBoundingClientRect(),x=(e.clientX-r.left)/r.width*W;const p=points.reduce((a,b)=>Math.abs(X(b.time)-x)<Math.abs(X(a.time)-x)?b:a);cross.setAttribute("x1",X(p.time));cross.setAttribute("x2",X(p.time));cross.setAttribute("visibility","visible");showTip(e.clientX,e.clientY,size(p.used)+" used",new Date(p.time).toLocaleString(undefined,{dateStyle:"medium",timeStyle:"short"}),size(p.total-p.used)+" free")});
  svg.addEventListener("pointerleave",()=>{cross.setAttribute("visibility","hidden");hideTip()});return svg}
