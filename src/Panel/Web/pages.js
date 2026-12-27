'use strict';
function monitor(){
 const speedMap={cpu:['处理器负载',C.load,'%',true],gpu:['独显负载',G.load,'%',true],ram:['内存占用',C.mem,'%',true],ct:['处理器温度',H.package??F.cpuTemp,'°C',true],gt:['显卡温度',G.temp,'°C',true],cw:['处理器功耗',H.watts,' W',false],gw:['显卡功耗',G.watts,' W',false],down:['下载速度',D.net?.down,'',false],up:['上传速度',D.net?.up,'',false]};
 const [label,value,unit,fixed]=speedMap[trend], col=trend[0]==='g'?'var(--purple)':trend==='ram'?'var(--green)':'var(--blue)';
 const points=lines[trend].slice(-45).filter(v=>v!=null),as=n=>n==null?'—':unit?num(n,unit,unit===' W'?1:0):speed(n);
 return '<section class="card">'+sect('实时趋势',select('trend',Object.entries(speedMap).map(([k,v])=>[k,v[0]]),trend))+
 '<div class="spread"><div class="row"><b class="big">'+as(value)+'</b><span class="muted">'+label+'</span></div><span class="sub">最近 '+points.length+' 次采样 · 峰值 '+as(points.length?Math.max(...points):null)+'</span></div>'+
 '<div class="plot">'+(points.length?graph(trend,col,135,fixed,true):'<div class="noPlot">'+(D.connected?'等待传感器数据':btn('连接硬件助手','hardware','shield-check','sm'))+'</div>')+'</div>'+
 '<div class="spread sub"><span>每 '+P.seconds+' 秒刷新</span><span>现在</span></div></section>'+
 '<div class="grid3 compact"><section class="card">'+sect('处理器',tag('i7-10870H'),'cpu')+row('使用率',num(C.load,'%'))+row('平均频率',num(C.ghz,' GHz',2))+row('封装温度',num(H.package,' °C'))+row('封装功耗',num(H.watts,' W',1))+row('CPU 风扇',num(F.cpuRpm,' RPM'))+'</section>'+
 '<section class="card">'+sect('独立显卡',tag('RTX 3070'),'circuit-board')+row('使用率',num(G.load,'%'))+row('核心温度',num(G.temp,' °C'))+row('显存用量',num(G.used,' MB'))+row('实时功耗',num(G.watts,' W',1))+row('GPU 风扇',num(F.gpuRpm,' RPM'))+'</section>'+
 '<section class="card">'+sect('系统资源','','activity')+row('内存用量',num(C.used,' GB',1))+row('可用内存',num(C.total-C.used,' GB',1))+row('网络下载',speed(D.net?.down))+row('网络上传',speed(D.net?.up))+row('运行时间',time(C.uptime))+'</section></div>'+
 (!D.connected?hint('授权后可读取 CPU 温度、封装功耗和双风扇转速。'):'');
}
function hint(s){return '<div class="hint">'+I('shield-check','accent')+'<span class="grow">'+esc(s)+'</span>'+btn('连接硬件助手','hardware','','sm')+'</div>'}
const grid80=[0,50,56,62,70,75,80],grid85=[0,50,57,64,71,78,85];
const cpuGrid=()=>F.cpuT||D.fanGrid||grid80;
const sameGrid=(a,b)=>(a||grid80).join(',')===b.join(',');
function factoryCurve(){
 const cpuT=cpuGrid(),extended=sameGrid(cpuT,grid85);
 return {cpu:extended?[0,40,48,56,64,72,80]:[0,40,49,58,67,76,85],cpuT:[...cpuT],gpu:[0,48,56,64,72,79,86],from:'本机原始曲线',edited:false};
}
function validCurve(value){
 if(!value||![value.cpu,value.gpu].every(a=>Array.isArray(a)&&a.length===7&&a.every(v=>Number.isInteger(v)&&v>=0&&v<=100)))return null;
 const cpuT=value.cpuT??grid80;
 if(!Array.isArray(cpuT)||!cpuT.every(Number.isInteger)||![grid80,grid85].some(g=>sameGrid(cpuT,g)))return null;
 return {cpu:value.cpu,gpu:value.gpu,cpuT};
}
function savedCurve(){
 if(!P.curve)return null;
 try{
   const value=validCurve(JSON.parse(P.curve));
   return value?{...value,edited:true,from:'我的曲线'}:null;
 }catch{return null}
}
function getCurve(){
 if(F.cpu&&!H.boost)return {cpu:[...F.cpu],cpuT:[...F.cpuT],gpu:[...F.gpu],edited:false,from:'固件读回'};
 const saved=savedCurve();
 if(saved&&(!F.cpuT||sameGrid(saved.cpuT,F.cpuT)))return saved;
 return factoryCurve();
}
function fanHead(key){
 const rpm=F[key+'Rpm'], duty=F[key+'Duty'],t=F[key+'Temp'], isGpu=key==='gpu';
 let col=isGpu?'var(--purple)':'var(--blue)';
 return '<section class="card rotor" style="--t:'+col+'"><div class="wheel '+(rpm>0?'spin':'')+'" style="--speed:'+Math.max(.7,5400/(rpm||1))+'s">'+I('fan')+'</div><div class="grow"><div class="spread"><span class="mid">'+key.toUpperCase()+' 风扇</span><span class="mid">'+(t>0?num(t,' °C'):'')+'</span></div><div class="spread"><b class="big">'+num(rpm)+'<small>RPM</small></b><span class="sub">'+(duty==null?'等待连接':'占空比 '+num(duty,'%'))+'</span></div></div></section>';
}
const floor=[0,35,40,48,60,75,85];
function curveTab(){
 const y=curve[editor],x=editor==='cpu'?curve.cpuT||grid80:F.gpuT||[0,55,60,65,70,75,80];
 const mismatch=F.cpuT&&!sameGrid(curve.cpuT,F.cpuT);
 const color=editor==='cpu'?'var(--blue)':'var(--purple)';
 let line='',labels='',dots='',controls='';
 y.forEach((value,i)=>{
  let cx=40+i*90,cy=144-value*1.23;
  line+=(i===0?'M':'L')+cx+' '+cy;
  dots+='<circle cx="'+cx+'" cy="'+cy+'" r="4.8" fill="var(--card)" stroke="'+color+'" stroke-width="2.5"/>';
  labels+='<text x="'+cx+'" y="'+(cy-10)+'" fill="'+color+'" font-size="12" text-anchor="middle">'+value+'%</text><text x="'+cx+'" y="164" text-anchor="middle" fill="var(--muted)" font-size="12">'+x[i]+'°C</text>';
  controls+='<div class="point"><label>'+x[i]+'°C</label>'+slider('point'+i,value,0,100)+'<b class="num" data-number="point'+i+'">'+value+'%</b></div>';
 });
 let grid='';for(let n=0;n<=4;n++)grid+='<path d="M24 '+(144-n*30.75)+'h572" stroke="var(--line2)" stroke-dasharray="3 5"/>';
 const svg='<svg viewBox="0 0 620 175"><defs><linearGradient id="cg" x1="0" y1="0" x2="0" y2="1"><stop stop-color="'+color+'" stop-opacity=".23"/><stop offset="1" stop-color="'+color+'" stop-opacity="0"/></linearGradient></defs>'+grid+'<path fill="url(#cg)" d="'+line+' L580 144 H40 Z"/><path d="'+line+'" fill="none" stroke="'+color+'" stroke-width="2.6" stroke-linejoin="round"/>'+dots+labels+'</svg>';
 return '<section class="card">'+sect('自定义曲线','<div class="row smallsp">'+['cpu','gpu'].map(k=>btn(k.toUpperCase(),'tab:'+k,'','pill'+(editor===k?' on':''))).join('')+'</div>')+
 '<div class="row wrap smallsp">'+['本机原始','加强散热','我的曲线','重新读取'].map((l,i)=>btn(l,'curve:'+i,'','sm',i===2&&!P.curve||i===3&&!F.cpu?'disabled':'')).join('')+'<span class="spacer"></span><small class="muted">'+esc(curve.from)+'</small>'+cap('folder-open','importCurve','从 JSON 文件导入曲线')+cap('download','exportCurve','导出曲线为 JSON 文件')+'</div>'+
 '<div class="curveArea" style="--track:'+color+'"><div class="curveGraph">'+svg+'<p>温度节点沿用本机固件。调整转速百分比时，曲线会保持递增。首段可停转，非零值最低 30%。</p></div><div class="points">'+controls+'</div></div>'+
 '<div class="spread wrap"><span class="small '+(mismatch?'bad':'muted')+'">'+(mismatch?'温区与固件不同，请点击“重新读取”。':'只保存到本机的曲线不会自动应用。')+'</span><div class="row">'+btn('保存曲线','saveCurve','save','btn',mismatch?'disabled':'')+btn('应用双风扇曲线','applyCurve','check','primary',H.boost||mismatch?'disabled':'')+'</div></div></section>';
}
function fans(){
 const label=H.boost?'强冷 · 剩余 '+Math.ceil(H.boost/60)+' 分钟':({13:'自动',29:'安静',141:'自定义'})[F.fan]||'未连接';
 return (!D.connected?hint('已载入本机的七段曲线，可先编辑并保存。读取转速或应用曲线需授权。'):'')+
 '<div class="grid2">'+fanHead('cpu')+fanHead('gpu')+'</div><section class="card spread wrap"><div class="row"><h2>散热模式</h2>'+tag(label)+'</div><div class="row wrap smallsp">'+(H.canUndo&&!H.boost?btn('撤销上一步','undo','rotate-ccw','sm'):'')+btn('恢复自动','auto','wind','btn'+(F.fan===13?' on':''))+btn(H.boost?'结束强冷':'强冷 5 分钟',H.boost?'stop':'boost','snowflake','primary')+'</div></section>'+curveTab();
}
function cpuPower(){
 const capText=H.capChanged?'上限被固件或其他程序改写。请重新连接助手。':H.locked?'固件已锁定手动调节。':!D.connected?'连接硬件助手后可读取长期和短时上限。':!H.canCap?'当前配置不满足手动调节条件。':'只在本次连接期间限制功率。断开或正常退出时恢复，其他程序改写后将停止控制。';
 const current=H.pl1==null||H.pl2==null?'—':num(H.pl1)+' / '+num(H.pl2)+' W';
 return '<section class="card">'+sect('CPU 功率限制',tag(H.cap?'已手动限制':'系统管理'),'zap')+
 '<div class="spread wrap"><div><b class="mid mono">'+current+'</b><div class="sub">RAPL 长期 / 短时上限</div></div><div><b class="mid mono">'+num(H.watts,' W',1)+'</b><div class="sub">当前封装功耗</div></div>'+
 '<div class="row smallsp wrap">'+[[35,45],[45,60]].map(([a,b])=>btn(a+' / '+b+' W','cap:'+a,'','btn'+(a===H.cap?' on':''),!H.canCap||a===H.cap?'disabled':'')).join('')+
 btn('还原','restoreCap','rotate-ccw','btn',H.cap?'':'disabled')+'</div></div>'+
 '<p class="spaced">'+capText+' 寄存器上限不代表实际耗电，温度和主板策略仍会限制功耗。</p></section>';
}
function power(){
 const design=B.design||H.design,h=B.full&&design?Math.min(100,100*B.full/design):null;
 return '<div class="split"><section class="card">'+sect('电池状态',tag(B.charging?'充电中':B.online?'已接电源':'电池供电',B.online?'plug-zap':'battery-medium','badge'))+
 '<div class="batteryBlock"><div class="battery"><div style="width:'+(B.pc||0)+'%"></div></div><b class="big">'+num(B.pc)+'<small>%</small></b><div class="spacer"></div><div class="small muted">'+(B.online?'当前功率':'预计剩余')+'<br><b class="num mid">'+(B.online?num(B.watts,' W',1):time(B.seconds))+'</b></div></div>'+
 row('剩余容量',num(B.remaining/1000,' Wh',2))+row('满充容量',num(B.full/1000,' Wh',2))+row('设计容量',num(design/1000,' Wh',2))+row('电池电压',num(B.volts,' V',2))+'</section>'+
 '<section class="card">'+sect('电池健康度',I('heart-pulse','green'))+'<div class="big">'+num(h,'',1)+'<small>%</small></div>'+progress(h)+'<p>按满充容量与设计容量之比估算，数值会随温度和校准状态变化。</p>'+
 row('估计损耗',h==null?'—':num(100-h,'%',1))+row('循环次数',B.cycles??'未报告')+row('充放电功率',num(B.watts,' W',1))+'</section></div>'+
 '<section class="card">'+sect('充电上限',D.connected?btn(H.limit?'重新读取':'读取上限','limit','refresh-cw','sm'):btn('连接硬件助手','hardware','shield-check','sm'))+
 '<div class="grid3 limits">'+[[60,'长期接电'],[80,'日常平衡'],[100,'外出续航']].map(([p,n])=>btn('<span class="num">'+p+'%</span><span>'+n+'</span>','charge:'+p,'','btn'+(H.limit===p?' on':''),!H.limit||H.limit===p?'disabled':'')).join('')+'</div>'+
 '<p class="spaced">'+(H.limit?'当前上限 '+H.limit+'%。超过上限时不会主动放电。':'此机型需单独读取 EC 上限。仅在两次读数一致且档位可识别时允许设置。')+'</p></section>'+
 '<section class="card">'+sect('性能模式',modeTag())+modeGroup()+planBox()+'<p class="spaced">性能模式调节微星固件的性能与散热策略。Windows 电源计划单独保存。</p></section>'+
 cpuPower()+
 '<div class="row">'+btn('系统电源与睡眠','open:battery','external-link','sm')+btn('高级电源选项','open:power','external-link','sm')+'</div>';
}
function graphicsRoute(){
 const path=D.panel?.route,direct=path==='direct',known=direct||path==='hybrid',mux=H.mux;
 const label=direct?'独显直连':known?'混合输出':'输出未确认';
 const target=direct?'hybrid':'direct',next=direct?'混合输出':'独显直连';
 const rec=S.receipt;
 const resume=S.resumeWake && rec?.waiting && path==='hybrid' && mux?.returnPending && !H.muxSent;
 const problem=S.routeError||(!D.connected?'连接硬件助手后可核对固件状态并切换。':
  !resume&&rec?.waiting&&rec.failure?rec.failure:
  !resume&&(rec?.waiting||H.muxSent)?'已记录切换请求。请完整关机再开机，避免重复操作。':
  !known?'未检测到 CMN176E 内屏的物理输出路径。':
  !F.layout?'当前固件布局未通过核对，已暂停切换。':
  !mux?.supported?'固件没有报告双显卡切换支持。':
  mux.current!==path?'内屏与固件状态不一致，已暂停切换。':
  !resume&&!mux.idle?'固件有待处理的请求，请先完成冷启动。':
  H.encrypted!==false?'无法确认系统盘处于未加密状态，已暂停切换。':
  !B.online||B.pc<20?'接上交流电源并确保电量在 20% 以上。':
  H.cap||H.boost?'请先结束临时强冷并还原 CPU 功率限制。':
  S.rollbackHz?'请先确认当前刷新率。':S.returnIn?'等待返回独显直连。':'');
 const before=rec?.notSent?'上次预检未通过，未发送切换请求。':rec?.passed==null?'':rec.passed?(rec.phase==='return'?'往返测试通过，已恢复独显直连。':'上次冷启动已核对为'+esc(rec.to)+'。'):'上次切换未通过开机核对。';
 return '<section class="card">'+sect('内屏输出',tag(label,'monitor',known?'badge':'tag'),'panels-top-left')+
 '<div class="spread wrap"><div class="grow"><h3>'+esc(D.panel?.adapter||'等待内屏连接')+'</h3><p>'+
 (mux?.supported&&mux.current===path?'固件与内屏输出一致。':'')+esc(problem||(resume?'固件已确认直连请求。下一步将核对自动上电并关机，无需再次切换。':'切换需完整关机并重新上电，应用偏好不改变内屏接线。'))+'</p></div>'+
 '<div class="row wrap smallsp">'+(!D.connected?btn('连接硬件助手','hardware','shield-check','primary'):
  resume?btn(S.age<62?'完成直连切换 · '+(62-S.age)+' 秒':'完成直连切换','resumeMuxWake','power','primary',problem||S.age<62?'disabled':''):
 ((direct&&!problem)?btn(S.age<62?'往返测试 · '+(62-S.age)+' 秒':'往返测试','muxCycle','refresh-cw','btn',S.age<62?'disabled':''):'')+
 btn('切换到'+next,'mux:'+target,'power','primary',problem?'disabled':''))+'</div></div>'+
 (before?'<div class="spread spaced wrap"><span class="small '+(rec.passed?'green':'bad')+'">'+before+'</span>'+btn('查看切换记录','open:routeLog','file-text','link')+'</div>':
  S.routeError?'<div class="row spaced">'+btn('重新核对','refresh','refresh-cw','sm')+'</div>':'')+'</section>';
}
function display(){
 let panel=D.panel;
 return '<div class="grid2"><section class="card">'+sect('内置显示屏',tag(panel?panel.model:'未连接','monitor'))+
 '<div class="screenDemo"><div><span>'+num(panel?.hz)+'<small> Hz</small></span><small>'+(panel?panel.width+' × '+panel.height:'等待内屏')+'</small></div></div>'+
 brightness()+'<div class="lineval"><span>刷新率</span><div class="row smallsp">'+(panel?.rates.map(h=>btn(h+' Hz','hz:'+h,'','pill'+(panel.hz===h?' on':''),panel.hz===h?'disabled':'')).join('')||'—')+'</div></div>'+
 '<div class="lineval"><span>屏幕常亮</span>'+toggle(S.awake,'awake','屏幕常亮')+'</div><p class="spaced">只控制内屏，忽略虚拟显示设备。试用新刷新率后，15 秒内未确认会自动还原。</p></section>'+
 '<section class="card compact">'+sect('独立显卡',tag(G.name?'NVML 已连接':'未连接',null,G.name?'badge':'tag'))+
 '<div class="gpuBrand"><span class="iconbox green">'+I('circuit-board')+'</span><div><h3>'+esc(G.name||'等待 NVIDIA 驱动')+'</h3><div class="sub">驱动 '+esc(G.driver||'—')+' · '+esc(G.state||'—')+'</div></div></div>'+
 '<div class="spread sub"><span>显存占用</span><span>'+num(G.used/1024,' GB',2)+' / '+num(G.total/1024,' GB',0)+'</span></div>'+progress(G.used/G.total*100)+
 row('图形频率',num(G.clock,' MHz'))+row('显存频率',num(G.memClock,' MHz'))+row('实时功耗',num(G.watts,' W',1))+row('当前功率上限',num(G.maxWatts,' W',0))+row('显示引擎',G.active==null?'—':G.active?'已激活':'空闲')+'</section></div>'+
 graphicsRoute()+'<div class="row wrap">'+btn('图形首选项','open:gpu','external-link','sm')+btn('NVIDIA 控制面板','open:nv','external-link','sm')+btn('高级显示设置','open:screen','external-link','sm')+'</div>';
}
const validColor=c=>typeof c==='string'&&/^#[0-9a-f]{6}$/i.test(c);
function validLight(value){
 return validColor(value?.base)&&Number.isInteger(value.brightness)&&value.brightness>=0&&value.brightness<=100&&
   value.keys&&typeof value.keys==='object'&&!Array.isArray(value.keys)&&
   Object.entries(value.keys).every(([id,c])=>keyCodes.has(Number(id))&&validColor(c));
}
function getLight(){
 try{if(P.light){const v=JSON.parse(P.light);if(validLight(v))return v}}catch{}
 return {base:'#678bff',keys:{},brightness:80};
}
const layout=[
 [[41,'Esc'],...[58,59,60,61,62,63,64,65,66,67,68,69].map((id,i)=>[id,'F'+(i+1)]),[70,'Prt'],[73,'Ins'],[76,'Del'],[74,'Home'],[77,'End'],[75,'Pg↑'],[78,'Pg↓']],
 [[53,'~'],...[30,31,32,33,34,35,36,37,38,39].map((id,i)=>[id,(i+1)%10]),[45,'–'],[46,'='],[42,'←',2.1],[83,'Num'],[84,'/'],[85,'*'],[86,'−']],
 [[43,'Tab',1.5],...chars('QWERTYUIOP'),[47,'['],[48,']'],[49,'＼',1.6],[95,'7'],[96,'8'],[97,'9'],[87,'+']],
 [[57,'Caps',1.8],...chars('ASDFGHJKL'),[51,';'],[52,"'"],[40,'Enter',2.35],[92,'4'],[93,'5'],[94,'6'],[88,'Ent']],
 [[225,'Shift',2.35],...chars('ZXCVBNM'),[54,','],[55,'.'],[56,'/'],[229,'Shift',1.65],[82,'↑'],[89,'1'],[90,'2'],[91,'3']],
 [[224,'Ctrl',1.4],[227,'Win',1.25],[226,'Alt',1.2],[44,'Space',5.5],[230,'Alt',1.15],[240,'Fn'],[228,'Ctrl',1.2],[80,'←'],[81,'↓'],[79,'→'],[98,'0',2],[99,'.']]
];
const keyCodes=new Set(layout.flat().map(key=>key[0]));
function chars(s){return [...s].map(c=>[c.charCodeAt(0)-61,c])}
function keyboard(){
 const grid=layout.map(r=>'<div class="keyrow">'+r.map(([id,label,w=1])=>'<button class="key '+(selected.has(id)?'sel':'')+'" data-action="key:'+id+'" style="--k:'+esc(light.keys[id]||light.base)+';flex:'+w+'">'+esc(label)+'</button>').join('')+'</div>').join('');
 return '<section class="card">'+sect('SteelSeries KLC',tag(M.keyboard?'键盘已识别':'未连接','keyboard',M.keyboard?'badge':'tag'))+
 '<div class="spread small"><span class="muted">静态灯光预览 · '+(selected.size?'已选 '+selected.size+' 个按键':'整板')+'</span><div class="row">'+btn('全键盘','all','','sm'+(!selected.size?' on':''))+btn('WASD','wasd','','sm')+btn('方向键','arrows','','sm')+btn('数字区','pad','','sm')+'</div></div>'+
 '<div class="keybed" style="--lum:'+(light.brightness/100)+'">'+grid+'</div><p>点击一个或多个按键再选颜色。选择“全键盘”后选色可覆盖所有分区。键位按 HID 编码示意，个别功能键位置可能不同。</p></section>'+
 '<section class="card">'+sect('颜色与亮度',tag('静态 RGB'))+
 '<div class="swatches row wrap">'+['#678bff','#40c9ff','#55edce','#98e066','#ffe191','#ff965f','#ff597b','#e276ff','#a78aff','#ffffff'].map(c=>'<button class="swatch '+(swatch===c?'chosen':'')+'" style="--k:'+c+'" title="'+c+'" data-action="color:'+c+'"></button>').join('')+'<label class="picker">'+I('pipette')+' 自定义<input type="color" id="color" value="'+esc(swatch)+'"></label><span class="mono muted">'+esc(swatch.toUpperCase())+'</span></div>'+
 '<div class="quickrow spaced">'+I('sun')+'<span>灯光强度</span>'+slider('light',light.brightness)+'<b class="num" data-number="light">'+light.brightness+'%</b></div><div class="spread wrap spaced"><div class="row">'+btn('关灯','off','lightbulb-off')+btn('上次配色','lastLight','history','btn',P.light?'':'disabled')+'</div>'+btn('应用灯光','applyLight','check','primary',M.keyboard?'':'disabled')+'</div></section>'+
 '<p>设备不提供原始颜色读回。仅在点击应用或确认关灯后发送配置。'+btn('SteelSeries GG','open:steel','external-link','link')+'</p>';
}
function sound(){
 const block=(name,label,ic)=>{
  const item=D.audio?.[name],muted=item?.muted;
  return '<section class="card">'+sect(label,item?tag(muted?'已静音':'未静音',null,muted?'tag':'badge'):tag('未连接'))+
   '<div class="audioDevice"><span class="iconbox accent">'+I(ic)+'</span><div><h3>'+esc(item?.label||'未找到默认设备')+'</h3><p>Windows 默认'+(name==='mic'?'输入':'输出')+'设备</p></div></div>'+
   '<div class="quickrow">'+I('audio-lines')+'<span>音量</span>'+slider(name,item?.level??0,0,100,'',item?'':'disabled')+'<b class="num" data-number="'+name+'">'+num(item?.level,'%')+'</b></div>'+
   '<div class="lineval"><span>'+label+'静音</span>'+(item?toggle(muted,'mute:'+name,label+'静音'):'—')+'</div></section>';
 };
 return '<div class="grid2">'+block('speaker','扬声器','volume-1')+block('mic','麦克风','mic')+'</div>'+
 '<section class="card">'+sect('快捷键',toggle(P.hotkey,'pref:hotkey','全局快捷键'))+
 row('显示或隐藏控制中心','<kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>L</kbd>')+
 row('重新检测设备','<kbd>F5</kbd>')+row('关闭当前对话框或返回首页','<kbd>Esc</kbd>')+
 '<p class="spaced">开关只控制全局快捷键。其余按键在控制中心窗口内生效，保留系统和键盘原有的 Fn 功能。</p></section>'+
 '<section class="card spread wrap"><div><h3>系统音频</h3><p>直接读取音量和静音状态，不录制声音。</p></div><div class="row">'+btn('音量合成器','open:mixer','audio-lines')+btn('系统声音设置','open:audio','external-link')+'</div></section>';
}
function settings(){
 const setting=(title,description,id,on)=>'<div class="lineval"><div class="grow"><h3>'+title+'</h3><div class="sub">'+description+'</div></div>'+toggle(on,'pref:'+id,title)+'</div>';
 return '<div class="grid2"><section class="card compact">'+sect('本机信息',tag(M.target?'机型匹配':'基础模式','laptop',M.target?'badge':'tag'))+
 row('设备',esc(M.model))+row('主板',esc(M.board))+row('BIOS',esc(M.bios))+row('EC 固件',esc(F.firmware||'连接后读取'))+row('系统',esc(M.os?.replace('Microsoft ',''))+' · '+M.build)+row('CPU','Core i7-10870H · 16 线程')+
 row('物理内存',(M.memory||[]).map(m=>m.gb+' GB').join(' + '))+(M.disks||[]).map((d,i)=>row('磁盘 '+(i+1),esc(d.model)+' · '+d.size+' GB')).join('')+
 '<div class="row wrap spaced">'+btn('重新检测','refresh','refresh-cw','sm')+btn('导出诊断','export','download','sm')+btn('机型支持','open:support','external-link','sm')+'</div></section>'+
 '<section class="card preferences">'+sect('应用偏好',tag('v1.3.0'))+
 '<div class="lineval"><h3>采样间隔</h3>'+select('seconds',[1,2,3,5].map(x=>[x,x+' 秒']),P.seconds)+'</div>'+
 setting('浅色主题','切换界面配色','theme',P.lightTheme)+setting('关闭时最小化到托盘','关闭后释放界面内存，双击托盘图标恢复','tray',P.toTray)+setting('开机启动','登录 Windows 后在托盘运行','startup',S.startup)+setting('启动时连接硬件助手',S.startup?'登录后通过高权限任务自动连接，无需再次点击授权':'手动连接时将请求管理员授权','hardware',P.autoHardware)+setting('唤醒后恢复性能偏好','仅恢复本次运行中手动选择的模式和计划','wake',P.restoreOnWake)+setting('全局快捷键','Ctrl + Alt + L 显示或隐藏窗口','hotkey',P.hotkey)+'</section></div>'+
 '<section class="card">'+sect('接口与诊断',btn('打开日志目录','open:files','folder-open','link'))+
 '<div class="row wrap">'+tag('MSI WMI · '+(D.connected?'已连接':'待授权'),'shield-check')+tag('PawnIO · '+(M.driver?'已安装':'未安装'))+tag('NVML · '+(G.name?'可用':'未连接'))+tag('HID · '+(M.keyboard?'1038:1122':'未连接'))+'</div>'+
 '<p class="spaced">使用本机的 MSI 数据接口，不安装 MSI_ACPI 提供程序。配置和诊断保存在本机。使用硬件控制前请先退出其他风扇管理软件。</p>'+
 (S.history.length?'<div class="history">'+S.history.slice(0,6).map(h=>'<p>'+esc(h)+'</p>').join('')+'</div>':'')+
 '<div class="spread spaced"><div class="row">'+btn(D.connected?'断开硬件助手':'连接硬件助手','hardware','shield-check')+btn('退出程序','exit','power','btn')+'</div><span class="sub">Leopard Center · 非微星官方软件</span></div></section>';
}

