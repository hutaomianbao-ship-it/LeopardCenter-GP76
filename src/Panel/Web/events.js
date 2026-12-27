'use strict';
function selectColor(c){
 swatch=c;
 if(!selected.size){light.base=c;light.keys={}}else for(const id of selected)light.keys[id]=c;
 paint();
}
function doAction(action){
 const [key,arg]=action.split(':');
 if(key==='cancelReturn'){send('cancelReturn');return}
 if(key==='accept'||key==='cancel'){closeAsk(key==='accept');return}
 if(dialog)return;
 if(['min','max','close','exit','hide'].includes(key)){send(key);return}
 if(key==='go'){navigate(arg);return}
 if(busy){toast('当前操作正在处理。');return}
 switch(key){
  case 'hardware':
   if(!D.connected)connect();
   else ask('断开硬件助手？','常规监控和设备设置仍可使用。临时强冷和本次设置的 CPU 功率限制将先恢复。','断开',()=>send('disconnect'),'shield-off');break;
  case 'trend':trend=arg;navigate('monitor');break;
  case 'awake':send('awake',!S.awake);break;
  case 'mode':
   if(modeLock())return toast(modeLock(),false);
   if(!modes[arg])return;
   if(!D.connected)return connect(arg);
   requireHw(()=>{
    if(F.profile===arg&&!H.boost && F.fan===(arg==='quiet'?29:13))return toast('当前已是'+modeText[arg]+'模式');
    if(H.boost)return toast('请先在风扇散热页结束强冷。',false);
    ask('切换至'+modeText[arg]+'模式？','将调整微星固件性能档位，风扇切换为'+(arg==='quiet'?'安静':'自动')+'模式。Windows 电源计划保持不变。'+(F.fan===141?'当前自定义曲线将暂停。':''),'应用',()=>send('profile',arg),modes[arg][0])
   });break;
  case 'applyCurve':
   requireHw(()=>ask('应用双风扇曲线？','将写入两路风扇转速表并开启自定义模式。请保持电脑通风，应用后观察温度和转速。','写入并校验',()=>send('custom',null,{cpu:curve.cpu,gpu:curve.gpu,cpuT:curve.cpuT||grid80}),'fan'));break;
  case 'saveCurve':case 'exportCurve':send(key,{cpu:curve.cpu,gpu:curve.gpu,cpuT:curve.cpuT||grid80});break;
  case 'importCurve':send('importCurve');break;
  case 'mute':{
   const item=D.audio[arg],toggleMute=()=>send('sound',!item.muted,{input:arg==='mic',label:item.label});
   if(arg==='mic'&&item.muted)ask('取消麦克风静音？','有权限使用麦克风的应用将可以接收声音。','取消静音',toggleMute,'mic','保持静音');
   else toggleMute();
   break;
  }
  case 'auto':requireHw(()=>send('auto'));break;
  case 'undo':requireHw(()=>ask('撤销上一步硬件操作？','将恢复上一次更改之前的性能档位、散热模式和两条风扇曲线。','还原',()=>send('undo'),'history'));break;
  case 'boost':
   requireHw(()=>ask('开启 5 分钟强冷？','两条曲线将临时调至 100%，风扇音量会增大。到时或正常退出后恢复原配置。','开启强冷',()=>send('boost'),'snowflake'));break;
  case 'stop':send('stop');break;
  case 'tab':editor=arg;paint();break;
  case 'curve':
   if(arg==='0')curve={...factoryCurve(),edited:true};
   if(arg==='1')curve={cpu:[36,48,57,66,77,88,100],gpu:[36,52,60,70,82,90,100],cpuT:[...cpuGrid()],from:'加强散热',edited:true};
   if(arg==='2'){
     const saved=savedCurve();
     if(!saved)return toast('保存的曲线不可用。',false);
     if(F.cpuT&&!sameGrid(saved.cpuT,F.cpuT))return toast('保存的曲线使用另一套 CPU 温区，未替换当前曲线。',false);
     curve=saved;
   }
   if(arg==='3'){curve=getCurve();send('refresh')}
   paint();break;
  case 'limit':requireHw(()=>send('readLimit'));break;
  case 'cap':
   requireHw(()=>ask('限制 CPU 封装功率？','本次连接将长期上限调为 '+arg+' W，短时上限调为 '+(arg==='35'?45:60)+' W。性能可能降低。还原、断开助手或正常退出时，会尝试恢复此前的上限。','限制并核对',()=>send('powerCap',Number(arg)),'zap'));break;
  case 'restoreCap':requireHw(()=>send('restoreCap'));break;
  case 'resumeMuxWake':{
    const id=S.receipt?.id;
    if(!S.resumeWake||!id||!H.mux?.returnPending||S.age<62)return;
    requireHw(()=>ask('完成独显直连切换并关机？','固件已收到直连请求，程序只核对并补齐自动上电设置。请保存工作并保持接电。若 30 秒后仍未启动，请按电源键。登录后将核对内屏输出。','完成并关机',()=>send('resumeMuxWake',id),'power'));break;
  }
  case 'mux':
    requireHw(()=>ask('切换到'+(arg==='direct'?'独显直连':'混合输出')+'并关机？','请保存工作并保持接电。固件确认后，Windows 将完整关机，电脑会尝试自动开机。若 30 秒后仍未启动，请按电源键。登录后重新打开控制中心可核对实际输出。','切换并关机',()=>send('mux',arg),'power'));break;
  case 'muxCycle':
    requireHw(()=>ask('测试混合输出并恢复独显直连？','测试会完整关机上电两次。请先保存工作并保持接电。第一次登录后将核对混合输出，倒计时后请求管理员权限再切回直连。可取消返回。若程序未恢复，请打开控制中心并手动切回独显直连。','开始往返测试',()=>send('muxCycle'),'refresh-cw'));break;
  case 'charge':
   requireHw(()=>ask('将充电上限设为 '+arg+'%？','该值保存在嵌入式控制器中。若当前电量高于上限，系统将等待正常放电。','确认设置',()=>send('charge',Number(arg)),'battery-charging'));break;
  case 'hz':send('hz',Number(arg));break;
  case 'color':selectColor(arg);break;
  case 'key':if(selected.has(+arg))selected.delete(+arg);else selected.add(+arg);paint();break;
  case 'all':selected.clear();paint();break;
  case 'wasd':selected=new Set([26,4,22,7]);paint();break;
  case 'arrows':selected=new Set([79,80,81,82]);paint();break;
  case 'pad':selected=new Set(Array.from({length:17},(_,i)=>83+i));paint();break;
  case 'lastLight':light=getLight();selected.clear();swatch=light.base;paint();break;
  case 'off':case 'applyLight':
    ask(key==='off'?'关闭键盘灯光？':'将配色写入键盘？','将覆盖当前灯光，设备无法读回此前的颜色。请先退出其他键盘灯光软件。','确认发送',()=>{
      send('light',key==='off'?{...light,brightness:0}:light)
    },'keyboard');break;
  case 'open':send('open',arg);break;
  case 'refresh':case 'export':send(key);break;
  case 'pref':
   let on=!({tray:P.toTray,hotkey:P.hotkey,hardware:P.autoHardware,wake:P.restoreOnWake,theme:P.lightTheme,startup:S.startup})[arg];
   send('pref',on,{name:arg});break;
 }
}
document.addEventListener('pointerdown',e=>{
 if(e.button!==0)return;
 const t=e.target;
 if(t.dataset.edge){send('size',+t.dataset.edge);return}
 if(t.closest('[data-drag]')&&!t.closest('button,select,input') && !dialog)send('drag');
});
document.addEventListener('dblclick',e=>{if(e.target.closest('header')&&!e.target.closest('button'))send('max')});
document.addEventListener('click',e=>{const t=e.target.closest('[data-action]');if(t&&!t.disabled)doAction(t.dataset.action)});
document.addEventListener('keydown',e=>{
 if(e.key==='Escape'){if(dialog)closeAsk();else if(route!=='home')navigate('home')}
 if(e.key==='Tab'&&dialog){const b=$$('#modal button');e.preventDefault();(document.activeElement===b[0]?b[1]:b[0]).focus()}
 if(e.key==='Enter'&&e.target.getAttribute('role')==='button')doAction(e.target.dataset.action);
 if(e.key==='F5')send('refresh');
});
document.addEventListener('input',e=>{
 let t=e.target,k=t.dataset.slider;
 if(t.id==='color'){selectColor(t.value);return}
 if(!k)return;
 let n=+t.value;
 if(k==='bright')brightDraft=n;
 t.style.setProperty('--percent',100*(n-t.min)/(t.max-t.min)+'%');
 if(k.startsWith('point')){
  const i=+k.slice(5),a=curve[editor];if(i===0&&n>0&&n<30)n=n<15?0:30;
  const minimum=editor==='cpu'&&sameGrid(curve.cpuT,grid85)?[0,40,48,56,64,75,85]:floor;
  for(let j=0;j<a.length;j++)a[j]=Math.max(a[j],minimum[j]);
  n=Math.max(n,minimum[i]);t.value=n;t.style.setProperty('--percent',n+'%');
  a[i]=n;for(let j=i-1;j>=0;j--)a[j]=Math.min(a[j],a[j+1]);for(let j=i+1;j<7;j++)a[j]=Math.max(a[j],a[j-1]);
  curve.edited=true;curve.from='编辑中';cancelAnimationFrame(raf);raf=requestAnimationFrame(paint);
 }else if(k==='light'){light.brightness=n;$('.keybed')?.style.setProperty('--lum',n/100)}
 const out=$('[data-number="'+k+'"]');if(out)out.textContent=n+'%';
});
document.addEventListener('change',e=>{
 let t=e.target,k=t.dataset.slider,what=t.dataset.choose;
 // Keep the brightness thumb focused while the asynchronous WMI write is
 // running. Blurring first allowed the busy-state repaint to snap it back and
 // made a normal drag feel like a short freeze.
 if(k==='bright'){brightDraft=+t.value;brightPending=true;send('bright',brightDraft);return}
 if(t.matches('input[type=range],select'))t.blur();
 if(k==='speaker'||k==='mic'){send('sound',+t.value,{input:k==='mic',label:D.audio[k].label});return}
 if(k?.startsWith('point'))paint();
 if(what==='plan')send('plan',t.value);
 if(what==='seconds')send('pref',+t.value,{name:'seconds'});
 if(what==='trend'){trend=t.value;paint()}
});
send('ready');
