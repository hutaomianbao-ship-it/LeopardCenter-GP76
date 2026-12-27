// Original vector illustration of a 17-inch notebook. Build with node assets/illustration.cjs.
const fs=require('fs'),path=require('path');
const write=(file,s)=>fs.writeFileSync(path.join(__dirname,'../src/Panel/Web/',file),s);
const lerp=(a,b,t)=>a+(b-a)*t, mix=(a,b,t)=>a.map((x,i)=>lerp(x,b[i],t));
const f=x=>Math.round(x*100)/100, xy=point=>point.map(f).join(' ');
const d=points=>'M'+points.map(xy).join('L')+'Z';
const poly=(points,color,attr='')=>'<path d="'+d(points)+'" fill="'+color+'" '+attr+'/>';
const line=(p,q,color,width=1,o=1)=>'<path d="M'+xy(p)+'L'+xy(q)+'" stroke="'+color+'" stroke-width="'+width+'" opacity="'+o+'"/>';
const project=(a,b,c,d)=>(u,v)=>mix(mix(a,b,u),mix(d,c,u),v);
const rect=(surface,u,v,w,h,col,attr='')=>poly([surface(u,v),surface(u+w,v),surface(u+w,v+h),surface(u,v+h)],col,attr);
const grad=(id,cols,x2='100%',y2='0%')=>'<linearGradient id="'+id+'" x2="'+x2+'" y2="'+y2+'">'+cols.map((x,i)=>'<stop offset="'+i/(cols.length-1)+'" stop-color="'+x+'"/>').join('')+'</linearGradient>';
let s='<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 560 292"><defs>';
s+=grad('edge',['#a7bbf8','#394061','#596693','#222841','#889adc'])+grad('deck',['#151a2a','#31394e','#141522','#333850'],'60%','80%')+grad('rim',['#53629c','#7e8edd','#121b34','#10172d','#333966'])+grad('bezel',['#1b1b2f','#080b19','#07091b','#212540'])+grad('glass',['#010923','#11134d','#0b1857','#040c28'],'80%','80%')+grad('silk',['#2f75ff','#5fcbff','#4455ff','#c07cff','#5423ff'])+grad('b',['#251283','#1f3bfc','#45bcff','#153bff','#090c55'])+grad('c',['#0c3ae5','#423aff','#a34aff','#6029ff','#2a23c9'])+grad('lit',['#5197ff','#1b144e','#4951a9','#8e54fc','#4d3c6c']);
s+='<filter id="soft" x="-30%" y="-50%" width="160%" height="200%"><feGaussianBlur stdDeviation="6"/></filter>';
const tl=[142,19],tr=[474,47],br=[436,219],bl=[126,183],face=project(tl,tr,br,bl);
s+='<clipPath id="display"><path d="'+d([face(.018,.039),face(.982,.039),face(.982,.889),face(.018,.889)])+'"/></clipPath></defs>';
s+='<ellipse cx="264" cy="240" rx="218" ry="19" transform="rotate(6 264 240)" fill="#030821" opacity=".8" filter="url(#soft)"/>';
s+=poly([[145,16],[476,44],[479,49],[441,222],[127,185],[140,21]],'url(#rim)','stroke="#8696db" stroke-width="1"');
s+=rect(face,0,0,1,1,'url(#bezel)','stroke="#151727" stroke-width="2"');
s+='<g clip-path="url(#display)">'+rect(face,0,0,1,1,'url(#glass)');
s+='<path fill="url(#c)" d="M100 105Q290 98 460 -12L400 47Q302 112 100 105"/>';
s+='<path fill="url(#silk)" d="M99 116C225 97 331 146 478 -7C357 160 231 103 99 116"/>';
s+='<path fill="url(#b)" d="M90 170C169 67 343 179 502 8C333 224 174 79 90 188Z"/>';
s+='<path fill="url(#silk)" d="M145 213 C220 134 338 171 465 64 C384 187 229 121 145 233Z"/>';
s+='<path fill="url(#c)" d="M83 57C207 113 257 211 393 200Q278 246 174 148Z"/>';
s+='<path fill="url(#b)" d="M222 224Q308 181 496 117Q373 205 222 224"/>';
for(let i=0;i<65;i++){
 s+='<path fill="none" stroke="url(#silk)" opacity="'+f(.1+.5*Math.abs(Math.sin(i*.15)))+'" stroke-width="'+f(.52+.29*Math.cos(i*.47))+'" d="M72 '+f(140-i*1.4)+'C182 '+f(-13+i*2.2)+' 325 '+f(280+i*.12)+' 505 '+f(56-i*1.25)+'"/>';
}
for(let i=0;i<20;i++)s+='<path fill="none" stroke="url(#silk)" opacity="'+f(.85-i*.037)+'" stroke-width=".9" d="M108 '+(128+i*2)+'Q281 '+(90+i*6)+' 480 '+(34+i)+'"/>';
s+='</g><circle cx="308" cy="36" r="1.6" fill="#464966"/>';
s+=line(face(.02,.9),face(.98,.9),'#3b4160',.85,.7);
for(let i=0;i<7;i++)s+=line(face(.480+i*.006,.946),face(.487+i*.006,.929),'#535779',1.1);
const a=[121,181],b=[441,218],c=[333,273],e=[21,223],deck=project(a,b,c,e);
s+=poly([[21,223],[333,273],[441,218],[441,229],[333,283],[38,235],[24,230]],'url(#rim)');
s+=poly([[22,224],[333,274],[330,282],[42,236]],'#14172b');
s+=line([28,228],[333,278],'url(#lit)',2);
s+=rect(deck,0,0,1,1,'url(#deck)','stroke="url(#edge)" stroke-width="1.2"');
for(let i=0;i<2;i++)s+=rect(deck,.05+.80*i,-.038,.106,.088,'#101324','stroke="#52546b" stroke-width=".6"');
s+=rect(deck,.046,.135,.901,.533,'#0b0f20','stroke="#647099" stroke-width=".55"');
for(let j=0;j<6;j++) for(let i=0;i<21;i++){
 let x=.05+i*.04265, y=.15+j*.085, w=.039;
 if(j===5 && i>=4&&i<=9)continue;
 if(j===5 && i===3)w=.295;
 if((i===16&&j!==0)||(j===0&&(i===1||i===6||i===11)))continue;
 let hue=183+i*6.5+j*3;
 let color='hsl('+Math.round(hue)+',94%,68%)';
 s+=rect(deck,x,y,w,.07,'#0e1020','stroke="'+color+'" stroke-opacity=".95" stroke-width=".7"');
 s+=rect(deck,x+.003,y+.003,w-.006,.048,'#262b42');
 s+=rect(deck,x+w*.38,y+.02,w*.22,.018,color);
}
s+=rect(deck,.31,.708,.286,.259,'#20263b','stroke="#646989" stroke-width=".7"');
s+=rect(deck,.83,.748,.05,.108,'#444f87');
s+=rect(deck,.884,.748,.035,.1,'#30395b');
for(let i=0;i<9;i++)s+=line([381+i*4,251-i*2],[381+i*4,256-i*2],'#04081a',2);
s+=line([24,223],[333,273],'url(#edge)',1.6);
s+='</svg>';write('laptop.svg',s);
let w='<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 930 170" preserveAspectRatio="none"><defs>'+grad('light',['#3740ae','#4099fc','#96d3ff','#4857fd','#a670ff'])+'</defs>';
for(let i=0;i<34;i++){
 const y=100+i*3.1;
 w+='<path stroke="url(#light)" stroke-width="'+f(.6+i*.013)+'" fill="none" opacity="'+f(.13+.37*Math.pow(Math.sin(i*.14),2))+'" d="M281 '+f(y+40)+' C510 '+f(y+41)+' 530 '+f(-49+i*6)+' 682 '+f(74+i*2.3)+' S844 '+f(182-i*6)+' 994 '+f(-4-i*3)+'"/>';
}
for(let i=0;i<11;i++)w+='<path fill="none" stroke="#93bbff" stroke-width="1.5" opacity=".13" d="M'+(774+i*18)+' 182l180 -202"/>';
write('field.svg',w+'</svg>');
