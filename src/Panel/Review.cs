using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace Leopard;
internal sealed partial class MainWindow
{
    private async Task ReviewWindowControls(string dir,List<string> report)
    {
        var web=browser.CoreWebView2;
        var initial=Bounds;
        var area=Screen.FromControl(this).WorkingArea;
        async Task VerifyCaption(string label,FormWindowState expected)
        {
            for(int n=0;n<24 && WindowState!=expected;n++)await Task.Delay(60);
            await Task.Delay(250);
            if(WindowState!=expected)throw new IOException("窗口状态异常 "+WindowState+" / "+expected);
            if(expected!=FormWindowState.Minimized)
            {
                string result=await web.ExecuteScriptAsync("""
                    (() => {
                      const captions=[...document.querySelectorAll('#caption button')];
                      if(captions.length!==3||captions.some(b=>!b.querySelector('svg.windowGlyph')||b.clientWidth<35||b.clientHeight<30))return 'invalid';
                      if(!document.querySelector('.brand img').naturalWidth)return 'missing logo';
                      return captions.map(b=>b.getAttribute('aria-label')).join(' ');
                    })()
                    """);
                var title=JsonSerializer.Deserialize<string>(result);
                if(title!="最小化 "+label+" 关闭")throw new IOException("窗口图标错误 "+title);
            }
            report.Add($"window {expected} {Bounds} workingArea={area}");
        }
        await VerifyCaption("最大化",FormWindowState.Normal);
        await web.ExecuteScriptAsync("document.querySelector('#caption [data-action=max]').click()");
        await VerifyCaption("还原",FormWindowState.Maximized);
        if(Bounds!=area)throw new IOException("最大化边界异常 "+Bounds+" / "+area);
        await using(var file=File.Create(Path.Combine(dir,"maximized.png")))
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
        await web.ExecuteScriptAsync("document.querySelector('#caption [data-action=min]').click()");
        await VerifyCaption("",FormWindowState.Minimized);
        Reveal();
        await VerifyCaption("还原",FormWindowState.Maximized);
        await web.ExecuteScriptAsync("document.querySelector('#caption [data-action=max]').click()");
        await VerifyCaption("最大化",FormWindowState.Normal);
        if(Bounds!=initial)throw new IOException("还原后坐标或尺寸不符 "+Bounds+" / "+initial);
        await web.ExecuteScriptAsync("document.querySelector('#caption [data-action=min]').click()");
        await VerifyCaption("",FormWindowState.Minimized);
        Reveal();
        await VerifyCaption("最大化",FormWindowState.Normal);
        if(Bounds!=initial)throw new IOException("还原最小化窗口后尺寸不符。");
    }
    void ReviewTray(string dir,List<string> report)
    {
        var old=prefs.LightTheme;
        try
        {
            foreach(bool isLight in new[]{false,true})
            {
                prefs.LightTheme=isLight;
                BuildTray(context);
                if(launchHardware && Profiles.Any(p=>p.Key==trayProfile) &&
                    context.Items.OfType<TrayMenu.Entry>().Single(i=>i.Current).Symbol!=trayProfile)
                    throw new IOException("托盘中的性能档位与固件不匹配。");
                string name=isLight?"trayLight":"trayDark";
                context.CreateControl();
                context.PerformLayout();
                context.Size=context.GetPreferredSize(Size.Empty);
                context.Items[0].Select();
                using var bmp=new Bitmap(context.Width,context.Height);
                if(notificationIcon.Width!=SystemInformation.SmallIconSize.Width)throw new IOException("托盘图标尺寸错误。");
                if(!isLight)
                {
                    using var icon=notificationIcon.ToBitmap();
                    icon.Save(Path.Combine(dir,"trayIcon.png"),System.Drawing.Imaging.ImageFormat.Png);
                    var colors=Enumerable.Range(0,icon.Width).SelectMany(x=>Enumerable.Range(0,icon.Height).Select(y=>icon.GetPixel(x,y))).ToArray();
                    if(!colors.Any(c=>c.B>c.R+80)|| !colors.Any(c=>c.R>220&&c.G>220&&c.B>220)||colors.Any(c=>c.R>c.B+50))
                        throw new IOException("托盘图标配色与蓝底白龙不符。");
                }
                context.DrawToBitmap(bmp,context.ClientRectangle);
                bmp.Save(Path.Combine(dir,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
                report.Add($"{name} {context.Width}x{context.Height} dpi={context.DeviceDpi} tray={notificationIcon.Width} items={context.Items.Count} color={context.BackColor.ToArgb():X8}");
            }
        }
        finally{prefs.LightTheme=old;}
    }

    private async Task Review()
    {
        try
        {
            string dir=Path.Combine(Program.Root,"Screens");Directory.CreateDirectory(dir);
            var web=browser.CoreWebView2;
            var report=new List<string>();
            await Task.Delay(2400);
            // Review reproduces the state shown to the user. It never runs the
            // startup verifier, changes the journal or initiates a switch.
            receipt=RouteReceipt.Load();
            resumeWake=receipt?.MatchesJournal(RouteReceipt.CurrentBoot())==true;
            SendState();
            if(launchHardware && hub?.Hardware.Connected!=true)
                throw new IOException("评审需要硬件助手，但本次未能连接。");
            if(hub?.Hardware.Connected==true)
            {
                if(options.Contains("--check-limit"))await Run("readLimit",default);
                await RefreshData(true);
                if(hub.Hardware.Last is not {} hw || !hw.GetProperty("snapshot").GetProperty("layout").GetBoolean())
                    throw new IOException("未读到有效的本机固件布局。");
                if(hw.GetProperty("mux").GetProperty("current").GetString()!=hub.Panel?.Route)
                    throw new IOException("内屏与固件报告的显卡不同。");
                if(hw.GetProperty("mux").GetProperty("returnPending").GetBoolean() && receipt?.Failure!=null && !resumeWake)
                    throw new IOException("未能匹配中断的回程记录。");
                if(options.Contains("--check-limit") && hw.GetProperty("limit").ValueKind!=JsonValueKind.Number)
                    throw new IOException("充电上限读取失败。");
                report.Add(JsonSerializer.Serialize(data,Program.Json));
            }
            if(launchHardware)await Task.Delay(3900);
            var smoke=await web.ExecuteScriptAsync("""
                (() => {
                  const check=(v,s)=>{if(!v)throw Error(s)};
                  for(const r of Object.keys(routes)){
                    document.querySelector('[data-route="'+r+'"]').click();
                    check(route===r && document.querySelector('main section'),'route '+r);
                  }
                  navigate('fans');
                  const save=structuredClone(curve);
                  check(sameGrid(factoryCurve().cpuT,cpuGrid()),'factory curve grid');
                  if(F.cpuT&&sameGrid(F.cpuT,grid85)){
                    doAction('curve:0');
                    check(curve.cpu[6]===80&&curve.cpuT[6]===85,'85 degree preset');
                    let cpuSlider=document.querySelector('[data-slider=point2]');cpuSlider.value=20;
                    cpuSlider.dispatchEvent(new Event('input',{bubbles:true}));
                    check(curve.cpu[2]===48&&curve.cpu[6]===85,'85 degree floor');
                  }
                  document.querySelector('[data-action="tab:gpu"]').click();
                  document.querySelector('[data-action="curve:1"]').click();
                  let slider=document.querySelector('[data-slider=point4]');slider.value=97;
                  slider.dispatchEvent(new Event('input',{bubbles:true}));
                  check(curve.gpu[4]===97 && curve.gpu[5]>=97,'coupled fan thresholds');
                  slider.value=0;slider.dispatchEvent(new Event('input',{bubbles:true}));
                  check(curve.gpu[4]===60 && curve.gpu[3]<=60,'fan floor');
                  curve=save;editor='cpu';
                  navigate('keyboard');
                  doAction('wasd');selectColor('#ff3388');
                  check(light.keys[26]==='#ff3388'&&Object.keys(light.keys).length===4,'WASD');
                  doAction('all');light=getLight();swatch=light.base;
                  navigate('home');doAction('trend:gpu');
                  check(route==='monitor'&&trend==='gpu','GPU detail');trend='cpu';
                  navigate('power');
                  check(document.querySelectorAll('[data-action^="cap:"]').length===2,'PL1/PL2 presets');
                  for(const view of ['power','home']){
                    navigate(view);
                    check($$('.mode').length>=5,'all performance modes');
                    const selected=$$('.mode.on[aria-pressed=true]');
                    if(D.connected&&F.layout){
                      check(selected.length===1&&selected[0].dataset.action==='mode:'+F.profile,'firmware selection');
                      check(selected[0].querySelector('.modeCheck')&&getComputedStyle(selected[0]).opacity==='1','visible selection');
                      if(pendingGraphics())check($$('.mode:disabled').length===$$('.mode').length&&$('.modeNotice [data-action="go:display"]'),'graphics lock notice');
                    }
                  }
                  // Modal tests use local view models and cancel every dialog.
                  const restore={D,H,F,S,B};
                  try{
                    D={...D,connected:true,panel:{...D.panel,route:'hybrid'}};
                    H={...H,encrypted:false,muxSent:false,cap:null,boost:0,mux:{supported:true,idle:true,current:'hybrid'}};
                    B={...B,online:true,pc:90};
                    S={...S,receipt:null,resumeWake:false,age:65};
                    for(const k of Object.keys(modes)){
                      F={...F,layout:true,profile:k,fan:k==='quiet'?29:13};paint();
                      check($$('.mode.on').length===1&&$('.mode.on').dataset.action==='mode:'+k,'sticky active mode '+k);
                      const next=k==='turbo'?'bios':'turbo';
                      $('[data-action="mode:'+next+'"]').click();
                      check(!$('#modal').hidden&&$('#modal h2').textContent.includes(modeText[next]),'profile confirmation '+next);
                      closeAsk(false);check($('.mode.on').dataset.action==='mode:'+k,'cancel keeps previous profile');
                    }
                    for(const current of ['hybrid','direct']){
                      D.panel.route=current;H.mux.current=current;navigate('display');
                      const select=$('[data-action^="mux:"]');
                      check(select&&!select.disabled&&select.dataset.action===(current==='direct'?'mux:hybrid':'mux:direct'),'correct MUX destination');
                      select.click();check(!$('#modal').hidden,'MUX confirmation');closeAsk(false);
                    }
                    D.panel.route='hybrid';H.mux={supported:true,idle:false,current:'hybrid',returnPending:true};
                    S={...S,receipt:{id:'review',waiting:true},resumeWake:true,age:10};paint();
                    check($('[data-action=resumeMuxWake]').disabled&&!$('[data-action^="mux:"]'),'wait for restart registration');
                    S.age=65;paint();$('[data-action=resumeMuxWake]').click();
                    check(!$('#modal').hidden&&$('#modal h2').textContent.includes('完成独显直连'),'wake-only confirmation');closeAsk(false);
                    B.online=false;paint();check($('[data-action=resumeMuxWake]').disabled,'AC required for wake');
                  }finally{({D,H,F,S,B}=restore);paint()}
                  navigate('display');
                  if(D.connected){
                    check(document.querySelector('[data-action^="mux:"],[data-action="resumeMuxWake"]'),'MUX button');
                    doAction('muxCycle');
                    check(!document.querySelector('#modal').hidden,'MUX confirmation');closeAsk(false);
                  }
                  navigate('home');connect();check(!document.querySelector('#modal').hidden,'connect dialog');closeAsk(false);
                  return 'UI smoke checks OK';
                })()
                """);
            if(smoke!="\"UI smoke checks OK\"")throw new IOException("页面交互检查失败。"+smoke);
            report.Add(smoke);
            await ReviewWindowControls(dir,report);
            foreach(string page in new[]{"home","monitor","fans","power","powerLimits","display","keyboard","sound","settings","settingsBottom","homeLight","small"})
            {
                if(page=="small")Size=MinimumSize;
                string route=page switch{"small" or "homeLight"=>"home","powerLimits"=>"power","settingsBottom"=>"settings",_=>page};
                prefs.LightTheme=page=="homeLight";
                await web.ExecuteScriptAsync("P.lightTheme="+(page=="homeLight"?"true":"false")+";navigate('"+route+"');");
                if(page is "powerLimits" or "settingsBottom")
                    await web.ExecuteScriptAsync("document.querySelector('main').scrollTop=document.querySelector('main').scrollHeight;");
                await Task.Delay(400);
                using var file=File.Create(Path.Combine(dir,page+".png"));
                await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
                var state=await web.ExecuteScriptAsync("({w:innerWidth,h:innerHeight,over:[...document.querySelectorAll('main,section,.card,button,.metric,nav')].filter(el=>el.scrollWidth>el.clientWidth+3).map(el=>[el.className,el.scrollWidth,el.clientWidth]),height:document.querySelector('main').scrollHeight,pages:document.querySelectorAll('.card').length,errors:window.errors||[]})");
                var layout=JsonSerializer.Deserialize<JsonElement>(state);
                report.Add(page+" "+state);
                if(layout.GetProperty("over").GetArrayLength()!=0 || layout.GetProperty("errors").GetArrayLength()!=0 ||
                   layout.GetProperty("pages").GetInt32()==0)throw new IOException("布局或脚本检查失败 "+page+" "+state);
                if(launchHardware && hub?.Hardware.Connected!=true)throw new IOException("硬件助手在评审中断开。");
            }
            ReviewTray(dir,report);
            if(options.Contains("--lifecycle"))await ReviewLifecycle(dir,report);
            File.WriteAllLines(Path.Combine(dir,"results.txt"),report);
        }catch(Exception ex){Environment.ExitCode=1;Program.Log(ex.ToString());}
        finally{exiting=true;Close();}
    }
}
