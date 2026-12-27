using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Leopard;

internal sealed partial class MainWindow
{
    private enum Presentation { Unknown, Open, Minimized, Tray }
    private Presentation presentation;
    private int visibilityChange;
    private const int TrayDelay=1800, MinimizeDelay=30000;
    private readonly System.Windows.Forms.Timer releaseTimer=new(),boostTimer=new();
    private WebView2? surface;
    private WebView2 browser=>surface??throw new InvalidOperationException("界面还未就绪。");
    private bool PanelVisible=>Visible && WindowState!=FormWindowState.Minimized;
    private Color PanelBackground=>prefs.LightTheme?Color.FromArgb(241,244,250):Color.FromArgb(13,16,24);
    private JsonElement? viewState;
    private bool openGraphics,initializing;
    private Action? detachView;
    private long lastFailure;
    private int failedAttempts;

    private void HidePanel()
    {
        if(returnIn>0)StopReturning();
        Hide();
    }
    private void ShowGraphics()
    {
        openGraphics=true;
        Reveal();
        if(ready && data!=null){openGraphics=false;Post(new{kind="showGraphics"});}
    }
    private void TrackVisibility()
    {
        if(disposed || exiting || hub==null)return;
        var next=!Visible?Presentation.Tray:PanelVisible?Presentation.Open:Presentation.Minimized;
        if(next==presentation)return;
        presentation=next;visibilityChange++;
        releaseTimer.Stop();
        if(PanelVisible)
        {
            if(surface==null){_=CreateSurface();return;}
            SetMemoryGoal(true);
            if(ready){timer.Start();_=RefreshData(true);}
            return;
        }
        timer.Stop();
        if(returnIn>0)StopReturning();
        if(surface==null)return;
        if(next==Presentation.Tray)Post(new{kind="hidePanel"});
        SetMemoryGoal(false);
        ScheduleRelease(next==Presentation.Tray?TrayDelay:MinimizeDelay);
    }
    private void ScheduleRelease(int delay)
    {
        if(disposed || exiting || PanelVisible || surface==null)return;
        releaseTimer.Interval=delay;
        releaseTimer.Start();
    }
    private void SetMemoryGoal(bool active)
    {
        try
        {
            if(surface?.CoreWebView2 is {} web)
                web.MemoryUsageTargetLevel=active?CoreWebView2MemoryUsageTargetLevel.Normal:CoreWebView2MemoryUsageTargetLevel.Low;
        }
        catch(Exception ex) when(ex is NotImplementedException or COMException or InvalidOperationException or NotSupportedException)
        { /* Older runtimes still release the full controller after the grace period. */ }
    }
    private bool CanRelease=>!initializing && !busy && !checkingRoute && rollbackHz==null && gate.CurrentCount>0;
    private async Task ReleaseHiddenView()
    {
        releaseTimer.Stop();
        if(disposed || exiting || PanelVisible || surface is not {} old || hub==null)return;
        if(!CanRelease){ScheduleRelease(750);return;}
        int stamp=visibilityChange;
        JsonElement? saved=null;
        if(ready)
        {
            try
            {
                // Only the local editor state goes through this path. Confirmation
                // callbacks, hardware values and authorization never come from it.
                string json=await old.CoreWebView2.ExecuteScriptAsync("snapshotView()").WaitAsync(TimeSpan.FromSeconds(3));
                if(json.Length>32768)throw new IOException("界面临时数据过大。");
                var snap=JsonSerializer.Deserialize<JsonElement>(json);
                if(snap.ValueKind==JsonValueKind.Object)saved=snap;
                else if(snap.ValueKind!=JsonValueKind.Null)throw new IOException("界面临时数据无效。");
            }
            catch(Exception ex)
            {
                // Retain the live editor on a transient script timeout.
                if(!disposed && !exiting && stamp==visibilityChange && surface==old)
                {
                    Program.Log("暂缓释放编辑器 "+ex.Message);
                    ScheduleRelease(15000);
                }
                return;
            }
        }
        if(disposed || exiting || stamp!=visibilityChange || PanelVisible || surface!=old)return;
        if(!CanRelease){ScheduleRelease(750);return;}
        if(saved!=null)viewState=saved;
        ReleaseSurface();
        data=null;
        hub.Pause();
        // This is a one-shot collection after disposing an entire page. Return
        // unused GC segments while idle, never trim the process working set.
        BeginInvoke(()=>
        {
            if(!disposed && !exiting && !PanelVisible && surface==null && !busy && gate.CurrentCount>0)
                GC.Collect(GC.MaxGeneration,GCCollectionMode.Aggressive,blocking:true,compacting:true);
        });
    }
    private void ReleaseSurface()
    {
        if(surface is not {} old)return;
        surface=null;ready=false;initializing=false;
        var detach=detachView;detachView=null;
        try{detach?.Invoke();}
        catch(Exception ex){Program.Log("界面事件 "+ex.Message);}
        try{Controls.Remove(old);}
        finally{old.Dispose();}
    }

    // Tray suspension stops regular polling. The helper owns the actual boost
    // deadline and rollback. Only re-read the indicator once the deadline passes.
    private async Task SyncBoostEnd()
    {
        boostTimer.Stop();
        if(disposed || exiting || !trayBoost || hub==null)return;
        if(busy || !gate.Wait(0)){boostTimer.Interval=1200;boostTimer.Start();return;}
        try
        {
            await Task.Run(hub.Hardware.Poll);
            if(!disposed)CaptureTrayState();
        }
        catch(Exception ex){Program.Log("强冷读回 "+ex.Message);}
        finally{gate.Release();}
        if(!disposed && PanelVisible)await RefreshData(true);
    }
    private async Task CreateSurface()
    {
        if(disposed || exiting || surface!=null || !PanelVisible)return;
        BackColor=PanelBackground;
        var page=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor};
        surface=page;initializing=true;Invalidate();
        try
        {
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Root,review?"Preview":"WebView"),
                new CoreWebView2EnvironmentOptions("--disable-features=msEdgeSidebarV2 --disable-background-networking"));
            if(disposed || exiting || surface!=page)return;
            Controls.Add(page);
            await page.EnsureCoreWebView2Async(env);
            if(disposed || exiting || surface!=page)return;
            var web=page.CoreWebView2;
            BindView(page,web);
            if(!PanelVisible)SetMemoryGoal(false);
            web.Navigate(Origin+"index.html");
        }
        catch(Exception ex)
        {
            if(!disposed && !exiting && surface==page)RecoverView(page,ex.Message);
        }
        finally{if(surface==page)initializing=false;}
    }
    private void RecoverView(WebView2 page,string reason)
    {
        if(exiting || disposed || surface!=page)return;
        Program.Log("WebView "+reason);
        ready=false;timer.Stop();
        if(returnIn>0)StopReturning();
        BeginInvoke(async ()=>
        {
            if(disposed || exiting || surface!=page)return;
            ReleaseSurface();
            if(review){Environment.ExitCode=1;exiting=true;Close();return;}
            long now=Environment.TickCount64;
            failedAttempts=now-lastFailure<30000?failedAttempts+1:1;
            lastFailure=now;
            if(!PanelVisible)return;
            if(failedAttempts<=2)
            {
                await Task.Delay(350*failedAttempts);
                await CreateSurface();
                return;
            }
            HidePanel();
            Notify("界面未能加载，请检查 Microsoft Edge WebView2 运行时后从托盘重试。",false,true);
        });
    }
    private void BindView(WebView2 page,CoreWebView2 web)
    {
        var sets=web.Settings;
        sets.AreDevToolsEnabled=false;sets.AreDefaultContextMenusEnabled=false;sets.AreBrowserAcceleratorKeysEnabled=false;
        sets.IsZoomControlEnabled=false;sets.IsStatusBarEnabled=false;sets.IsPinchZoomEnabled=false;
        sets.IsPasswordAutosaveEnabled=false;sets.IsGeneralAutofillEnabled=false;sets.AreHostObjectsAllowed=false;
        web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        void Resource(object? sender,CoreWebView2WebResourceRequestedEventArgs e)
        {
            if(e.Request.Uri.StartsWith(Origin,StringComparison.Ordinal))
            {
                var file=e.Request.Uri[Origin.Length..];
                var mime=Path.GetExtension(file) switch{".js"=>"text/javascript",".css"=>"text/css",".svg"=>"image/svg+xml",".html"=>"text/html",_=>null};
                if(mime!=null && !file.Contains('/') && !file.Contains('\\'))
                {
                    try
                    {
                        e.Response=web.Environment.CreateWebResourceResponse(Program.Resource("web."+file),200,"OK","Content-Type: "+mime+"; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; style-src 'self' 'unsafe-inline'; script-src 'self'; img-src 'self' data:; connect-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'");
                        return;
                    }catch{}
                }
            }
            e.Response=web.Environment.CreateWebResourceResponse(Stream.Null,404,"Not Found","");
        }
        void Popup(object? sender,CoreWebView2NewWindowRequestedEventArgs e)=>e.Handled=true;
        void Navigate(object? sender,CoreWebView2NavigationStartingEventArgs e)=>e.Cancel=e.Uri!=Origin+"index.html";
        void Permission(object? sender,CoreWebView2PermissionRequestedEventArgs e)=>e.State=CoreWebView2PermissionState.Deny;
        void Download(object? sender,CoreWebView2DownloadStartingEventArgs e)=>e.Cancel=true;
        void Failed(object? sender,CoreWebView2ProcessFailedEventArgs e)
        {
            if(e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.BrowserProcessExited)
                RecoverView(page,e.ProcessFailedKind.ToString());
        }
        async void MessageReceived(object? sender,CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                if(disposed || exiting || surface!=page || e.Source!=Origin+"index.html")return;
                var json=e.WebMessageAsJson;
                if(json.Length>24000)return;
                var m=JsonSerializer.Deserialize<JsonElement>(json);
                string cmd=m.GetProperty("cmd").GetString()??"";
                if(!PanelVisible && cmd is not ("ready" or "error" or "cancelReturn" or "bootFrame"))return;
                switch(cmd)
                {
                    case "ready":
                        if(ready)return;
                        ready=true;
                        if(!review && revealBootOnReady)
                        {
                            revealBootOnReady=false;
                            Post(new{kind="replayBoot"});
                        }
                        if(PanelVisible){timer.Start();await RefreshData(true);}
                        if(!disposed && !exiting && surface==page)await StartSession();
                        break;
                    case "bootFrame":
                        if(review)break;
                        revealBootOnReady=false;
                        if(!Visible)Show();
                        if(WindowState==FormWindowState.Minimized)WindowState=wasMaximized?FormWindowState.Maximized:FormWindowState.Normal;
                        Opacity=1;
                        Activate();TrackVisibility();
                        break;
                    case "cancelReturn":StopReturning();break;
                    case "muxReturn":break;
                    case "error":Program.Log("前端 "+m.GetProperty("value").GetString());break;
                    case "close":case "exit":
                        BeginInvoke(()=>{if(disposed || surface!=page)return;if(cmd=="exit")exiting=true;Close();});
                        break;
                    case "hide":HidePanel();break;
                    case "min":wasMaximized=Enlarged;WindowState=FormWindowState.Minimized;break;
                    case "max":MaximizePanel();break;
                    case "drag":if(!Enlarged){ReleaseCapture();SendMessage(Handle,0xa1,2,0);}break;
                    case "size":if(!Enlarged){int h=m.GetProperty("value").GetInt32();if(h>=10&&h<=17){ReleaseCapture();SendMessage(Handle,0xa1,h,0);}}break;
                    default:await Run(cmd,m);break;
                }
            }
            catch(Exception ex){Program.Log(ex.Message);Notify(ex.Message,false);}
        }
        web.NewWindowRequested+=Popup;
        web.NavigationStarting+=Navigate;
        web.PermissionRequested+=Permission;
        web.DownloadStarting+=Download;
        web.WebResourceRequested+=Resource;
        web.WebMessageReceived+=MessageReceived;
        web.ProcessFailed+=Failed;
        detachView=()=>
        {
            web.ProcessFailed-=Failed;
            web.WebMessageReceived-=MessageReceived;
            web.WebResourceRequested-=Resource;
            web.DownloadStarting-=Download;
            web.PermissionRequested-=Permission;
            web.NavigationStarting-=Navigate;
            web.NewWindowRequested-=Popup;
        };
    }
}
