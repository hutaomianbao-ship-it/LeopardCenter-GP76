'use strict';
const $=s=>document.querySelector(s), $$=s=>Array.from(document.querySelectorAll(s));
const ipc=window.chrome.webview, send=(cmd,value,extra={})=>ipc.postMessage({cmd,value,...extra});
window.errors=[];window.onerror=(msg,path,line)=>{errors.push(msg+' '+line);send('error',msg+' '+path+':'+line)};
const esc=x=>String(x??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const I=(key,cl='')=>'<svg class="ico '+cl+'" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">'+(icons[key]||icons.info)+'</svg>';
const btn=(text,action,ic='',cl='btn',attr='')=>'<button class="'+cl+'" data-action="'+action+'" '+attr+'>'+(ic?I(ic):'')+text+'</button>';
const toggle=(on,action,title='')=>btn('',action,'','toggle'+(on?' on':''),'role="switch" aria-label="'+esc(title)+'" aria-checked="'+!!on+'"');
const cap=(ic,action,title,cl='box')=>btn('',action,ic,cl,'aria-label="'+title+'" title="'+title+'"');
const tag=(s,ic='',cl='tag')=>'<span class="'+cl+'">'+(ic?I(ic):'')+s+'</span>';
const sect=(name,more='',ic='')=>'<div class="sectitle"><h2>'+(ic?I(ic):'')+name+'</h2>'+more+'</div>';
const row=(a,b)=>'<div class="lineval"><span>'+a+'</span><span>'+b+'</span></div>';
const num=(x,unit='',n=null)=>x==null||!Number.isFinite(+x)||x===-1?'—':(n==null?x:Number(x).toFixed(n))+unit;
const time=t=>Number.isFinite(t)?Math.floor(t/3600)+' 时 '+Math.floor(t/60%60)+' 分':'—';
const progress=val=>'<div class="bar"><i style="width:'+Math.max(0,Math.min(100,val||0))+'%"></i></div>';
function slider(id,v,min=0,max=100,cl='',attr=''){return '<input class="'+cl+'" type="range" data-slider="'+id+'" aria-label="'+id+'" min="'+min+'" max="'+max+'" value="'+v+'" style="--percent:'+Math.round(100*(v-min)/(max-min))+'%" '+attr+'>'}
function select(id,options,active){return '<select class="select" aria-label="'+id+'" data-choose="'+id+'">'+options.map(([value,label])=>'<option value="'+esc(value)+'" '+(active==value?'selected':'')+'>'+esc(label)+'</option>').join('')+'</select>'}
const routes={home:['layout-dashboard','系统概览'],monitor:['activity','实时监控'],fans:['fan','风扇散热'],power:['battery-charging','电源与电池'],display:['monitor','显示与显卡'],keyboard:['keyboard','键盘灯光'],sound:['audio-lines','声音与快捷键'],settings:['settings','设置与设备']};
const modes={bios:['cpu','默认'],eco:['leaf','节能'],quiet:['feather','安静'],balanced:['gauge','平衡'],turbo:['rocket','高性能']};
const modeText={bios:'BIOS 默认',sport:'运动',eco:'节能',quiet:'安静',balanced:'平衡',turbo:'高性能'};
let S=null,D={},C={},B={},G={},H={},F={},P={},M={},busy=false,route='home',trend='cpu',dialog=null,toastTimer,raf,first=true,lastSample=0;
// Keep the value being dragged visible while the asynchronous WMI write is
// running. Sensor samples can arrive during a drag and still contain the old
// brightness, which used to make the number jump backwards.
let brightDraft=null,brightPending=false;
const bootStarted=performance.now();
const bootHoldMs=3000;
const bootExitMs=1800;
let bootReady=false;
document.body.classList.add('bootPlaying');
function releaseBoot(splash=$('#bootSplash')){
 if(!splash)return;
 splash.classList.add('bootRelease');
 setTimeout(()=>{splash.style.visibility='hidden'},bootExitMs+120);
}
function revealBoot(){
 if(bootReady)return;
 bootReady=true;
 const wait=Math.max(0,bootHoldMs-(performance.now()-bootStarted));
 setTimeout(()=>releaseBoot(),wait);
}
function replayBoot(){
 const current=$('#bootSplash');
 if(!current)return;
 const splash=current.cloneNode(true);
 splash.classList.remove('bootRelease');
 current.replaceWith(splash);
 splash.style.visibility='visible';
 document.body.classList.remove('bootPlaying');
 void splash.offsetWidth;
 document.body.classList.add('bootPlaying');
 requestAnimationFrame(()=>send('bootFrame'));
 setTimeout(()=>releaseBoot(splash),bootHoldMs);
}
let light=null,curve=null,editor='cpu',selected=new Set(),swatch='#678bff',rateEnd=0;
const lines={cpu:[],gpu:[],ram:[],ct:[],gt:[],cw:[],gw:[],down:[],up:[]};
const navItem=k=>btn('<span>'+routes[k][1]+'</span>','go:'+k,routes[k][0],'nav','title="'+routes[k][1]+'" data-route="'+k+'"');
$('#nav').innerHTML='<div class="navTitle">概览</div>'+navItem('home')+navItem('monitor')+'<div class="navTitle">设备控制</div>'+['fans','power','display','keyboard','sound'].map(navItem).join('');
$('#bottom').innerHTML=navItem('settings');
const windowGlyphs={
 min:'<path d="M1 6.5h10"/>',
 max:'<rect x="1.5" y="1.5" width="9" height="9" rx=".8"/>',
 restore:'<path d="M3.5 3.5V2a.5.5 0 0 1 .5-.5h6a.5.5 0 0 1 .5.5v6a.5.5 0 0 1-.5.5H8.5"/><rect x="1.5" y="3.5" width="7" height="7" rx=".7"/>',
 close:'<path d="m1.5 1.5 9 9m0-9-9 9"/>'
};
function captionGlyph(name){
 return '<svg class="windowGlyph" viewBox="0 0 12 12" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1" stroke-linecap="butt" stroke-linejoin="round">'+windowGlyphs[name]+'</svg>';
}
$('#caption').innerHTML=[['min','最小化'],['max','最大化'],['close','关闭']].map(([action,label])=>
 btn(captionGlyph(action),action,'','caps'+(action==='close'?' quit':''),'title="'+label+'" aria-label="'+label+'"')).join('');
function windowCaption(maximized){
 const button=$('#caption [data-action=max]'),label=maximized?'还原':'最大化';
 if(button.title!==label){
   button.title=label;button.setAttribute('aria-label',label);
   button.innerHTML=captionGlyph(maximized?'restore':'max');
 }
 $('#edges').hidden=!!maximized;
 document.body.classList.toggle('maximized',!!maximized);
}
$('#edges').innerHTML=['left:0;inset-block:6px;width:5px;cursor:w-resize','right:0;inset-block:6px;width:5px;cursor:e-resize','top:0;inset-inline:6px;height:5px;cursor:n-resize','top:0;left:0;cursor:nw-resize','top:0;right:0;cursor:ne-resize','bottom:0;inset-inline:6px;height:5px;cursor:s-resize','bottom:0;left:0;cursor:sw-resize','bottom:0;right:0;cursor:se-resize'].map((a,i)=>'<i data-edge="'+(10+i)+'" style="min-width:5px;min-height:5px;'+a+'"></i>').join('');
// Keep only editor inputs and navigation in memory while the WebView is gone.
// Never persist a modal, a callback, a permission or a device reading as truth.
function snapshotView(){
 if(first)return null;
 return {route,trend,editor,scroll:Math.round($('main').scrollTop),curve:curve?.edited?curve:null,
   light,selected:[...selected],swatch,lastSample,lines};
}
function restoreView(v){
 if(!v||typeof v!=='object')return;
 if(Object.hasOwn(routes,v.route))route=v.route;
 if(Object.hasOwn(lines,v.trend))trend=v.trend;
 if(['cpu','gpu'].includes(v.editor))editor=v.editor;
 const draft=validCurve(v.curve);
 if(draft)curve={...draft,from:typeof v.curve.from==='string'?v.curve.from.slice(0,32):'编辑中',edited:true};
 if(validLight(v.light)){
   light=v.light;
   if(Array.isArray(v.selected))selected=new Set(v.selected.filter(x=>keyCodes.has(x)));
   swatch=validColor(v.swatch)?v.swatch:light.base;
 }
 if(Number.isFinite(v.lastSample)&&D.time>=v.lastSample&&D.time-v.lastSample<=16000&&
    Object.keys(lines).every(k=>Array.isArray(v.lines?.[k])&&v.lines[k].length<=45&&v.lines[k].every(x=>x===null||Number.isFinite(x)))){
   lastSample=v.lastSample;
   for(const k in lines)lines[k]=v.lines[k];
 }
}
function navigate(dest){
 if(!Object.hasOwn(routes,dest))return;
 route=dest;$('#heading').textContent=routes[route][1];
 $$('.nav').forEach(el=>el.classList.toggle('active',el.dataset.route===route));
 $('#view').innerHTML='';paint();$('main').scrollTop=0;
}
function toast(text,success=true){
 const t=$('#toast');t.innerHTML=I(success?'circle-check':'circle-alert',success?'green':'bad')+'<span>'+esc(text)+'</span>';t.classList.add('show');clearTimeout(toastTimer);
 toastTimer=setTimeout(()=>t.classList.remove('show'),success?3100:5800);
}
function ask(title,text,yes,cb,ic='info',no='取消',cancel=null){
 dialog={cb,cancel};const el=$('#modal');el.hidden=false;
 el.innerHTML='<div class="card dialog" role="dialog" aria-modal="true"><div class="iconbox accent">'+I(ic)+'</div><h2>'+title+'</h2><p>'+esc(text)+'</p><div class="row">'+btn(no,'cancel')+btn(yes,'accept','','primary')+'</div></div>';
 el.querySelector('button').focus({preventScroll:true});
}
function closeAsk(ok=false){
 if(!dialog)return;
 const a=dialog;dialog=null;$('#modal').hidden=true;
 if(ok)a.cb();else a.cancel?.();
}
function connect(profile){ask('连接 GP76 硬件助手','Windows 将请求管理员权限，以读取温度、功耗和双风扇数据。连接时只读取状态，不会自动应用配置。'+(profile?'连接成功后将确认是否切换到'+modeText[profile]+'模式。':''),'连接',()=>send('connect',profile),'shield-check')}
function requireHw(fn){
 if(!D.connected){connect();return}
 if(!F.layout){toast(D.fault||'未通过固件布局校验，暂时无法写入。',false);return}
 fn();
}
function graph(key,col,height=56,fixed=true,axis=false){
 let list=lines[key],range=fixed?100:Math.max(1,...list.map(v=>v??0))*1.16;
 let pts=list.map((v,i)=>v==null?null:[list.length<2?400:i*400/(list.length-1),+(height-3-(height-7)*Math.min(1,Math.max(0,v/range))).toFixed(2)]);
 let paths=[],line=[];
 for(const p of pts){if(p)line.push(p);else if(line.length){paths.push(line);line=[]}}
 if(line.length)paths.push(line);
 let id='g'+key,svg='<svg viewBox="0 0 404 '+height+'" preserveAspectRatio="none"><defs><linearGradient id="'+id+'" x1="0" x2="0" y1="0" y2="1"><stop stop-color="'+col+'" stop-opacity=".30"/><stop offset="1" stop-color="'+col+'" stop-opacity=".015"/></linearGradient></defs>';
 if(axis)for(let i=0;i<5;i++)svg+='<path d="M0 '+(3+(height-6)*i/4)+'h403" stroke="var(--line2)" stroke-dasharray="3 5"/>';
 if(!axis)svg+='<path d="M0 '+(height-3)+'H400" stroke="'+col+'" stroke-opacity=".17"/>';
 for(const line of paths){
  let d='M'+line[0].join(' ');
  for(let j=1;j<line.length;j++){let a=line[j-1],b=line[j],mid=(a[0]+b[0])/2;d+=' C'+mid+' '+a[1]+','+mid+' '+b[1]+','+b.join(' ')}
  svg+='<path d="'+d+' L'+line.at(-1)[0]+' '+height+' L'+line[0][0]+' '+height+' Z" fill="url(#'+id+')"/><path d="'+d+'" fill="none" stroke="'+col+'" stroke-width="1.85" stroke-linecap="round" vector-effect="non-scaling-stroke"/>';
 }
 if(pts.at(-1)){let [x,y]=pts.at(-1);svg+='<path d="M'+x+' '+y+'h.01" stroke="'+col+'" stroke-width="5" stroke-linecap="round" vector-effect="non-scaling-stroke"/>'}
 return svg+'</svg>';
}
function sample(){
 if(!D.time || D.time>=lastSample && D.time-lastSample<550)return;
 if(D.time<lastSample || D.time-lastSample>16000)Object.values(lines).forEach(row=>row.length=0);
 lastSample=D.time;
 const series={cpu:C.load,gpu:G.load,ram:C.mem,ct:H.package??F.cpuTemp,gt:G.temp,cw:H.watts,gw:G.watts,down:D.net?.down,up:D.net?.up};
 for(let k in lines){lines[k].push(series[k]??null);if(lines[k].length>45)lines[k].shift()}
}
function speed(n){return n==null?'—':n>1048576?num(n/1048576,' MB/s',1):num(n/1024,' KB/s',1)}
function pList(){return select('plan',S.plans.map(p=>[p.id,p.name+(S.plans.filter(t=>t.name===p.name).length>1?' · '+p.id.slice(0,5):'')]),D.active)}
function planBox(){return '<div class="plans" title="由 Windows 独立管理，不会更改上方的微星性能模式"><span class="row smallsp">'+I('zap','muted')+'Windows 电源计划</span>'+pList()+'</div>'}
function pendingGraphics(){
 return !!(S.receipt?.waiting||H.muxSent||H.mux?.supported&&!H.mux.idle);
}
function modeLock(){
 if(pendingGraphics())return S.resumeWake?'请先完成独显直连切换':'请先核对显卡切换结果';
 if(!D.connected)return '';
 if(!F.layout)return '固件未通过核对';
 return H.boost?'请先结束强冷':'';
}
function modeTag(){
 if(!D.connected)return '<div class="row">'+(D.readOnlyProfile?tag('当前 · '+modeText[D.readOnlyProfile],'check'):'')+
   btn(D.readOnlyProfile?'连接调节':'连接查看档位','hardware','shield-check','link')+'</div>';
 const name=modeText[F.profile];
 return '<div class="row">'+(H.boost?btn('结束强冷','stop','snowflake','link'):H.canUndo&&!modeLock()?btn('撤销','undo','rotate-ccw','link'):'')+
  tag(name?'当前 · '+name:F.profile==='unknown'?'档位未识别':'正在读取',name?'check':'')+'</div>';
}
function modeGroup(){
 const reason=modeLock(),gpu=pendingGraphics();
 const hint=reason?'<div class="modeNotice" role="status">'+I('lock')+'<span>'+reason+'</span>'+(gpu?btn('查看','go:display','chevron-right','link'):'')+'</div>':'';
 const profile=D.connected?F.profile:D.readOnlyProfile;
 const choices=profile==='sport'?{...modes,sport:['flame','运动']}:modes;
 return '<div class="modes" role="group" aria-label="微星性能模式">'+Object.entries(choices).map(([k,[ic,text]])=>{
  const active=profile===k,readOnly=k==='sport',label=modeText[k];
  const title=reason||(!D.connected?'连接硬件助手后可切换':readOnly?'仅显示固件当前档位':(active?'当前模式为':'切换到')+label);
  return btn(text+(active?'<span class="modeCheck">'+I('check')+'</span>':''),'mode:'+k,ic,'mode'+(active?' on':''),
    'aria-label="'+label+'" aria-pressed="'+active+'" title="'+title+'" '+(reason||readOnly?'disabled':''));
 }).join('')+'</div>'+hint;
}
function brightness(){
 const value=brightDraft??D.bright;
 return '<div class="quickrow">'+I('sun')+'<span>屏幕亮度</span>'+slider('bright',value??5,5,100,'',value==null?'disabled':'')+'<b class="mono" data-number="bright">'+num(value,'%')+'</b></div>';
}
function metric(key,ic,title,abbr,load,second,detailA,detailB,col){
 return '<section class="card metric" role="button" tabindex="0" data-action="trend:'+key+'" style="--t:'+col+'"><div class="mhead"><div class="row"><span class="iconbox">'+I(ic)+'</span><span class="mname">'+title+'<small>'+abbr+'</small></span></div><span>'+second+'</span></div><div class="mgraph"><div class="big">'+num(load)+'<small>%</small></div><div class="graph">'+graph(key,col)+'</div></div><div class="mfoot"><span>'+detailA+'</span><span>'+detailB+'</span></div></section>';
}
function metrics(){
 let ct=H.package??F.cpuTemp;
 return '<div class="grid3">'+metric('cpu','cpu','处理器','CPU',C.load,ct?I('thermometer')+num(ct,'°C'):'',num(C.ghz,' GHz',2),H.watts!=null?num(H.watts,' W',1):'8 核 · 16 线程','var(--blue)')+
 metric('gpu','circuit-board','显卡','GPU',G.load,G.temp?I('thermometer')+num(G.temp,'°C'):'',num(G.clock,' MHz'),num(G.watts,' W',1),'var(--purple)')+
 metric('ram','memory-stick','内存','RAM',C.mem,'DDR4',num(C.used,' GB',1)+' / '+num(C.total,' GB',1),'3200 MT/s','var(--green)')+'</div>';
}
function home(){
 const ram=M.memory?.reduce((a,b)=>a+b.gb,0);
 return '<section class="hero"><div><div class="eyebrow">MSI  /  GP SERIES</div><h2>'+esc(M.model)+'</h2><div class="heroline">Core i7-10870H<i></i>RTX 3070 Laptop<i></i>'+num(ram,' GB')+'</div></div><img src="laptop.svg" alt="">'+cap('arrow-up-right','go:settings','设备详情')+'</section>'+
 metrics()+'<div class="split"><section class="card">'+sect('性能模式',modeTag())+modeGroup()+planBox()+'</section>'+
 '<section class="card">'+sect('快捷控制',cap('settings-2','go:display','显示与显卡'))+'<div class="quicklist">'+brightness()+
 '<div class="quickrow">'+I('fan')+'<span>风扇散热</span><div class="spacer"></div>'+(D.connected?'<span class="muted small">'+(H.boost?'强冷中':num(F.cpuRpm)+' / '+num(F.gpuRpm)+' RPM')+'</span>':'')+btn(D.connected?'调节':'连接后查看',D.connected?'go:fans':'hardware','chevron-right','link')+'</div>'+
 '<div class="quickrow">'+I('monitor')+'<span>屏幕常亮</span><div class="spacer"></div>'+toggle(S.awake,'awake','屏幕常亮')+'</div></div></section></div>'+
 '<div class="footStats"><span>'+I('clock-3')+'运行时间 '+time(C.uptime)+'</span><div class="spacer"></div><span>'+I('arrow-down','green')+speed(D.net?.down)+'</span><span>'+I('arrow-up','accent')+speed(D.net?.up)+'</span></div>';
}
// Preserve focus, range drags, page scroll and open selection menus across samples.
function sync(el,html){
 const temp=document.createElement('template');temp.innerHTML=html;
 function patch(a,b){
  if(a.nodeType!==b.nodeType||a.nodeName!==b.nodeName){a.replaceWith(b.cloneNode(true));return}
  if(a.nodeType===3){if(a.data!==b.data)a.data=b.data;return}
  if(a===document.activeElement&&a.matches('input,select'))return;
  if(a.matches('input,select')&&a.type!=='color'&&a.value!==b.value)a.value=b.value;
  if(a.isEqualNode(b))return;
  for(const atr of Array.from(a.attributes))if(!b.hasAttribute(atr.name))a.removeAttribute(atr.name);
  for(const atr of b.attributes)if(a.getAttribute(atr.name)!==atr.value)a.setAttribute(atr.name,atr.value);
  children(a,b);
  if(a.matches('input,select')&&a.type!=='color')a.value=b.value;
 }
 function children(a,b){
  while(a.childNodes.length>b.childNodes.length)a.lastChild.remove();
  for(let i=0;i<b.childNodes.length;i++){if(!a.childNodes[i])a.append(b.childNodes[i].cloneNode(true));else patch(a.childNodes[i],b.childNodes[i])}
 }
 children(el,temp.content);
}
let lastKeyboardStatus;
function paint(fromSample=false){
 if(!S)return;
 document.body.classList.toggle('light',!!P.lightTheme);
 sync($('#connection'),'<span class="iconbox '+(D.connected?'green':'accent')+'">'+I(D.connected?'shield-check':'shield-plus')+'</span><span><strong>'+(D.connected?'硬件已连接':'连接硬件助手')+'</strong><small>'+(D.connected?esc(F.firmware||'等待传感器'):'启用风扇与温控')+'</small></span>');
 sync($('#headStatus'),(busy?'<span class="live"><i class="spinner"></i>处理中</span>':'<span class="live"><i class="dot"></i>实时监控</span>')+
 '<button class="row smallsp" data-action="go:power" title="电源与电池">'+I(B.online?'plug-zap':'battery-medium',B.online?'green':'')+(B.online?'已接电源':'电池供电')+' · '+num(B.pc,'%')+'</button>'+cap(P.lightTheme?'moon':'sun','pref:theme','切换主题'));
 // Sensor updates do not change the 100+ key preview or its editors.
 const kb=route==='keyboard'?JSON.stringify([M.keyboard,P.light,D.fault,S.returnIn]):null;
 if(fromSample===true&&kb!==null&&kb===lastKeyboardStatus&&$('#view .keybed'))return;
 lastKeyboardStatus=kb;
 const pages={home,monitor,fans,power,display,keyboard,sound,settings};
 sync($('#view'),(S.returnIn?'<div class="hint">'+I('refresh-cw','accent')+'<span class="grow">混合输出已核对。'+S.returnIn+' 秒后将请求还原独显直连，再次关机上电。请先保存工作。</span>'+btn('取消返回','cancelReturn','','sm')+'</div>':'')+(D.fault?'<div class="hint bad">'+I('triangle-alert')+esc(D.fault)+'</div>':'')+pages[route]());
}
ipc.addEventListener('message',e=>{
 const data=e.data;
 if(data.kind==='hidePanel'){if(!rateEnd)closeAsk(false);return}
 if(data.kind==='curveApplied'){
   if(curve&&['cpu','gpu','cpuT'].every(k=>sameGrid(curve[k],data[k])))curve.edited=false;
   return;
 }
 if(data.kind==='lightOff'){if(light){light.brightness=0;paint()}return}
 if(data.kind==='windowState'){windowCaption(data.maximized);return}
 if(data.kind==='showGraphics'){navigate('display');return}
 if(data.kind==='replayBoot'){replayBoot();return}
 if(data.kind==='confirmProfile'){if(D.connected&&modes[data.value]&&!dialog)doAction('mode:'+data.value);return}
 if(data.kind==='import'){curve={...data.curves,edited:true,from:'文件导入'};paint();return}
 if(data.kind==='toast'){toast(data.text,data.success);return}
 if(data.kind==='busy'){busy=true;paint();return}
 if(data.kind!=='state')return;
 windowCaption(data.maximized);
 S=data;D=S.data||{};C=D.cpu||{};G=D.gpu||{};H=D.hw||{};F=H.snapshot||{};B=D.battery||{};M=S.device||{};P=S.prefs||{};busy=S.busy;
 if(brightPending&&!busy){brightPending=false;brightDraft=null}
 if(first)restoreView(data.viewState);
 if(!curve||!curve.edited && F.cpu && !H.boost)curve=getCurve();
 if(!light){light=getLight();swatch=light.base}
 sample();
 if(first){
   first=false;navigate(route);
   const scroll=data.viewState?.scroll;
   if(Number.isFinite(scroll)&&scroll>0)$('main').scrollTop=scroll;
   delete S.viewState;
   revealBoot();
 }else paint(true);
 if(S.rollbackHz&&!rateEnd){rateEnd=Date.now()+15000;ask('保留新的刷新率？','15 秒内没有确认将自动恢复 '+S.rollbackHz+' Hz。','保留',()=>send('keepHz'),'monitor','恢复',()=>send('revertHz'))}
 if(!S.rollbackHz&&rateEnd){rateEnd=0;dialog=null;$('#modal').hidden=true}
});


