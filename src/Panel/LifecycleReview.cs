using System.Diagnostics;
using System.Text.Json;

namespace Leopard;
internal sealed partial class MainWindow
{
    // In-process, read-only integration checks for the real WinForms and WebView2
    // lifetimes. --review prevents hardware writes and uses temporary preferences.
    private async Task ReviewLifecycle(string dir,List<string> report)
    {
        static void Require(bool condition,string reason)
        {
            if(!condition)throw new IOException("后台检查失败 "+reason);
        }
        static async Task Until(Func<bool> complete,string reason,int timeout=15000)
        {
            var sw=Stopwatch.StartNew();
            while(!complete())
            {
                Require(sw.ElapsedMilliseconds<timeout,reason);
                await Task.Delay(30);
            }
        }
        async Task<string> Js(string source)=>await browser.CoreWebView2.ExecuteScriptAsync(source);
        async Task CheckScript(string condition,string reason)
        {
            var state=await Js("Boolean("+condition+")");
            Require(state=="true",reason+" "+state);
        }
        var client=hub!.Hardware;
        var profile=trayProfile;
        int actions=commandId;
        string progressPath=Path.Combine(dir,"lifecycle.txt");
        File.WriteAllText(progressPath,"");
        void Step(string text)
        {
            report.Add(text);
            File.AppendAllText(progressPath,DateTime.Now.ToString("HH:mm:ss.fff")+" "+text+Environment.NewLine);
        }
        Require(review && started && ready && PanelVisible && client.Connected==launchHardware,"initial session");
        await CheckScript("""
            (()=>{
              if(validCurve({cpu:[1],gpu:[2]})||validLight({base:'#abcdef',brightness:10,keys:{255:'#ffffff'}}))return false;
              if(validCurve({...factoryCurve(),cpuT:[0,1,2]})||validLight({base:'bad',brightness:50,keys:{}}))return false;
              doAction('trend:gpu');navigate('fans');doAction('tab:gpu');doAction('curve:1');
              const slider=$('[data-slider="point4"]');slider.value=93;
              slider.dispatchEvent(new Event('input',{bubbles:true}));
              navigate('keyboard');doAction('wasd');selectColor('#40c9ff');
              const brightness=$('[data-slider="light"]');brightness.value=67;
              brightness.dispatchEvent(new Event('input',{bubbles:true}));
              navigate('power');$('main').scrollTop=140;
              return $('main').scrollTop>100&&curve.edited&&curve.gpu[4]===93&&light.brightness===67;
            })()
            ""","seed drafts");
        string stateCheck="""
            trend==='gpu' && editor==='gpu' && curve.edited && curve.gpu[4]===93 && curve.gpu[5]===93 &&
            light.brightness===67 && selected.size===4 && selected.has(26) && swatch==='#40c9ff' &&
            light.keys[26]==='#40c9ff' && Object.keys(light.keys).length===4 && !dialog && $('#modal').hidden &&
            !busy && !first && !window.errors.length && document.querySelector('main section')!=null
            """;
        var originalPid=browser.CoreWebView2.BrowserProcessId;
        await Js("$('#caption [data-action=close]').click()");
        await Until(()=>!Visible,"close button");
        await Task.Delay(220);
        Require(!timer.Enabled && releaseTimer.Enabled && ready,"short grace");
        Reveal();
        await Task.Delay(TrayDelay+250);
        Require(ready && timer.Enabled && !releaseTimer.Enabled && browser.CoreWebView2.BrowserProcessId==originalPid,"quick restore");
        await CheckScript(stateCheck,"grace period draft");
        Step("quick reopen OK, original browser retained");
        int rounds=options.Contains("--stress")?12:4;
        bool testMinimize=options.Contains("--long-minimize");
        for(int i=1;i<=rounds;i++)
        {
            bool minimize=testMinimize && i==rounds;
            if(i==2)MaximizePanel();
            if(i==3)MaximizePanel();
            bool wasFull=Enlarged;
            string route=i switch{1=>"power",2=>"keyboard",3=>"fans",4=>"monitor",_=>"home"};
            await Js("navigate('"+route+"');$('main').scrollTop="+(i==1?140:0));
            if(i==2)await Js("connect()");
            int pid=checked((int)browser.CoreWebView2.BrowserProcessId);
            using var webProcess=Process.GetProcessById(pid);
            var timerCheck=Stopwatch.StartNew();
            if(minimize)await Js("$('#caption [data-action=min]').click()");
            else if(i==1)await Js("$('#caption [data-action=close]').click()");
            else HidePanel();
            await Until(()=>!PanelVisible,"hide");
            Require(!timer.Enabled && releaseTimer.Enabled,"poll stopped");
            if(minimize)
            {
                await Task.Delay(TrayDelay+250);
                Require(surface!=null && ready,"minimize grace");
            }
            await Until(()=>surface==null,"view not released",minimize?MinimizeDelay+15000:15000);
            long released=timerCheck.ElapsedMilliseconds;
            Require(!ready && !timer.Enabled && !hub.Monitoring && data==null && detachView==null && Controls.Count==0,"release state");
            Require(client.Connected==launchHardware && trayProfile==profile && !busy && started,"tray assistant state");
            Require(viewState is {} snapshot && !snapshot.TryGetProperty("dialog",out _) && !snapshot.TryGetProperty("cmd",out _),"view state isolation");
            BuildTray(context);
            var entries=context.Items.OfType<TrayMenu.Entry>().ToArray();
            Require(entries.Any(x=>x.Symbol=="open") && entries.Any(x=>x.Symbol=="exit") && entries.Any(x=>x.Symbol=="sun"||x.Symbol=="moon"),"tray controls");
            if(launchHardware && profile is not null)Require(entries.Any(x=>x.Current && x.Symbol==profile),"tray profile");
            await Until(()=>webProcess.HasExited,"browser did not exit");
            long stopped=timerCheck.ElapsedMilliseconds;
            if(options.Contains("--stress"))await Task.Delay(1500);
            using var process=Process.GetCurrentProcess();
            Step($"released round={i} minimized={minimize} viewMs={released} browserExitMs={stopped} handles={process.HandleCount} commitMiB={process.PrivateMemorySize64/1048576d:0.0} heapMiB={GC.GetTotalMemory(false)/1048576d:0.0}");
            prefs.LightTheme=i%2==0;
            timerCheck.Restart();
            Reveal();
            await Until(()=>ready && data!=null && viewState==null && PanelVisible && !busy,"reopened view");
            await CheckScript(stateCheck+" && route==='"+route+"' && document.body.classList.contains('light')==="+(prefs.LightTheme?"true":"false"),"restore "+route);
            if(i==1)await CheckScript("Math.abs($('main').scrollTop-140)<3","restore scroll");
            if(i==2)await CheckScript("$$('.key.sel').length===4 && $('[data-slider=light]').value==='67'","restored keyboard preview");
            if(i==3)await CheckScript("$('[data-slider=point4]').value==='93' && $('.pill.on').textContent==='GPU'","restored GPU editor");
            if(route=="home" && profile!=null && launchHardware)
                await CheckScript("$('.mode.on')?.dataset.action==='mode:"+profile+"'","restored mode highlight");
            Require(timer.Enabled && hub.Monitoring && client.Connected==launchHardware && commandId==actions &&
                trayProfile==profile && Enlarged==wasFull && Controls.Count==1 && failedAttempts==0,"no repeated startup or action");
            Step($"restored round={i} ms={timerCheck.ElapsedMilliseconds} page={route} connected={client.Connected} profile={profile} maximized={wasFull}");
        }
        Step("Lifecycle checks OK");
    }
}
