using System.Text.Json;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Leopard;

internal sealed partial class MainWindow : Form
{
    const string Origin="https://leopard.invalid/";
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName="LeopardCenter";
    const string StartupTask=@"Leopard Center (高权限)";
    const string StartupMarker=@"Software\LeopardCenter";
    [DllImport("user32.dll")]static extern bool RegisterHotKey(nint window,int id,uint mods,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(nint window,int id);
    [DllImport("user32.dll")]static extern bool ReleaseCapture();
    [DllImport("user32.dll")]static extern nint SendMessage(nint hwnd,int msg,nint wParam,nint lParam);
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(nint handle,int attr,ref int value,int size);
    private readonly NotifyIcon tray;
    private readonly TrayMenu context;
    private readonly Icon notificationIcon;
    private readonly Stream iconFile=Program.Resource("app.ico");
    private readonly System.Windows.Forms.Timer timer=new();
    private readonly System.Windows.Forms.Timer rateTimer=new(){Interval=15000};
    private readonly Preferences prefs;
    private readonly bool review,launchHardware,launchTray;
    private bool exiting,ready,busy,awake,disposed,started;
    // Keep the native window hidden until the WebView has painted its first boot frame.
    private bool revealBootOnReady;
    private int? rollbackHz;
    private int commandId;
    private string? resumePlan,resumeProfile;
    private readonly SemaphoreSlim gate=new(1,1);
    private MonitorHub? hub;
    private object? data;
    private readonly List<string> history=[];
    private bool Enlarged=>WindowState==FormWindowState.Maximized;
    private bool wasMaximized;
    private readonly string[] options;

    public MainWindow(string[] args)
    {
        options=args;
        review=args.Contains("--review");
        prefs=review?new():Preferences.Load();
        launchTray=!review && args.Contains("--tray");
        launchHardware=(!review && prefs.AutoHardware)||args.Contains("--hardware");
        Text="Leopard Center · 控制中心";Icon=new Icon(iconFile,SystemInformation.IconSize);
        notificationIcon=new Icon(Icon,SystemInformation.SmallIconSize);
        BackColor=PanelBackground;AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;
        var area=Screen.PrimaryScreen!.WorkingArea;
        double scale=DeviceDpi/96d;
        int w=Math.Min(area.Width-24,(int)(1176*scale));
        int h=Math.Min(area.Height-26,(int)(786*scale));
        MinimumSize=new(Math.Min(w,(int)(830*scale)),Math.Min(h,(int)(540*scale)));
        Bounds=new(area.Left+(area.Width-w)/2,area.Top+(area.Height-h)/2,w,h);
        UpdateMaximumBounds();
        Resize+=(_,_)=>{UpdateCaption();TrackVisibility();};
        VisibleChanged+=(_,_)=>TrackVisibility();
        LocationChanged+=(_,_)=>{if(WindowState==FormWindowState.Normal)UpdateMaximumBounds();};
        if(review){ShowInTaskbar=false;Opacity=0;}
        else if(!launchTray){Opacity=0;revealBootOnReady=true;}
        if(launchTray)Opacity=0;
        context=new TrayMenu(Icon);
        context.Opening+=(_,_)=>BuildTray(context);
        BuildTray(context);
        tray=new NotifyIcon {Icon=notificationIcon,Text="Leopard Center · GP76",ContextMenuStrip=context,Visible=!review};
        tray.DoubleClick+=(_,_)=>Reveal();
        timer.Tick+=async(_,_)=>await RefreshData();
        rateTimer.Tick+=async(_,_)=>await RevertRate();
        releaseTimer.Tick+=async(_,_)=>await ReleaseHiddenView();
        boostTimer.Tick+=async(_,_)=>await SyncBoostEnd();
        Shown+=(_,_)=>Setup();
        FormClosing+=OnClose;
        FormClosed+=OnClosed;
        SystemEvents.PowerModeChanged+=OnPower;
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x312 && m.WParam==17){if(PanelVisible)HidePanel();else Reveal();return;}
        base.WndProc(ref m);
    }
    private static readonly (string Key,string Label)[] Profiles=[("bios","BIOS 默认"),("eco","节能"),("quiet","安静"),("balanced","平衡"),("turbo","高性能")];
    private string? trayProfile;
    private bool trayBoost,trayLocked=true;
    // Capture each completed reading on the UI thread. The menu may be opened
    // while the helper is busy polling, so it must not depend on acquiring gate.
    private void CaptureTrayState()
    {
        trayProfile=null;trayBoost=false;trayLocked=true;
        boostTimer.Stop();
        if(hub?.Hardware.Last is not {} hw)return;
        trayProfile=hw.GetProperty("snapshot").GetProperty("profile").GetString();
        int remaining=hw.GetProperty("boost").GetInt32();
        trayBoost=remaining>0;
        if(trayBoost && !disposed){boostTimer.Interval=Math.Clamp(remaining,1,300)*1000+350;boostTimer.Start();}
        var mux=hw.GetProperty("mux");
        trayLocked=!hw.GetProperty("snapshot").GetProperty("layout").GetBoolean() ||
            hw.GetProperty("muxSent").GetBoolean() || (mux.ValueKind==JsonValueKind.Object &&
            mux.GetProperty("supported").GetBoolean() && !mux.GetProperty("idle").GetBoolean());
    }
    private void BuildTray(TrayMenu menu)
    {
        menu.ResetItems(prefs.LightTheme);
        menu.Item("打开控制中心","open",(_,_)=>Reveal());
        if(hub?.Hardware.Connected==true)
        {
            menu.Line();
            bool unlocked=!busy&&!trayLocked&&receipt?.Waiting!=true;
            if(receipt?.Waiting==true || trayLocked)
                menu.Item("查看硬件状态","connect",(_,_)=>ShowGraphics());
            foreach(var (key,label) in Profiles)
            {
                menu.Item(label,key,async(_,_)=>await Run("profile",JsonSerializer.SerializeToElement(new{value=key}),true),unlocked&&!trayBoost,key==trayProfile);
            }
            menu.Item(trayBoost?"结束强冷":"恢复自动散热","auto",async(_,_)=>await Run(trayBoost?"stop":"auto",default,true),unlocked||(!busy&&trayBoost));
        }else menu.Item("连接硬件助手","connect",async(_,_)=>{Reveal();await Run("connect",default);},!busy&&hub!=null);
        menu.Line();
        menu.Item(prefs.LightTheme?"切换到深色模式":"切换到浅色模式",prefs.LightTheme?"moon":"sun",
            async(_,_)=>await Run("pref",JsonSerializer.SerializeToElement(new{name="theme",value=!prefs.LightTheme}),true),!busy&&hub!=null);
        menu.Item("退出","exit",(_,_)=>{exiting=true;Close();});
        menu.Finish();
    }
    public void Reveal()
    {
        if(disposed || exiting)return;
        bool alreadyVisible=PanelVisible && Opacity>.99;
        if(!alreadyVisible)
        {
            // Prepare the boot curtain while the native window remains transparent.
            Opacity=0;
            revealBootOnReady=true;
            if(ready)
            {
                revealBootOnReady=false;
                Post(new{kind="replayBoot"});
            }
        }
        if(!Visible)Show();
        if(WindowState==FormWindowState.Minimized)WindowState=wasMaximized?FormWindowState.Maximized:FormWindowState.Normal;
        Activate();TrackVisibility();
        if(alreadyVisible && ready)_=RefreshData(true);
    }
    private void UpdateMaximumBounds()
    {
        var monitor=Screen.FromRectangle(Bounds);
        var area=monitor.WorkingArea;
        area.Offset(-monitor.Bounds.Left,-monitor.Bounds.Top);
        if(MaximizedBounds!=area)MaximizedBounds=area;
    }
    private void UpdateCaption()
    {
        if(disposed || WindowState==FormWindowState.Minimized)return;
        if(wasMaximized==Enlarged)return;
        wasMaximized=Enlarged;
        if(IsHandleCreated)
        {
            int corner=wasMaximized?1:2;
            DwmSetWindowAttribute(Handle,33,ref corner,sizeof(int));
        }
        Post(new{kind="windowState",maximized=wasMaximized});
    }
    private void MaximizePanel()
    {
        if(!Enlarged)UpdateMaximumBounds();
        WindowState=Enlarged?FormWindowState.Normal:FormWindowState.Maximized;
        UpdateCaption();
    }
    private void Setup()
    {
        int round=2;DwmSetWindowAttribute(Handle,33,ref round,sizeof(int));
        if(launchTray){Hide();Opacity=1;}
        if(!review && prefs.Hotkey && !RegisterHotKey(Handle,17,0x4003,0x4c))prefs.Hotkey=false;
        hub=new MonitorHub();
        timer.Interval=prefs.Seconds*1000;
        if(launchTray)_=StartSession();
        TrackVisibility();
    }
    // A fresh WebView is only a new view. Startup permissions, display
    // verification and opt-in tests are run once per process.
    private async Task StartSession()
    {
        if(started || disposed || hub==null)return;
        started=true;
        if(launchHardware && !hub.Hardware.Connected)await Run("connect",default);
        if(disposed)return;
        if(review){_=Review();return;}
        await CheckDisplayOnStart();
    }
    private bool Startup=>Registry.GetValue(@"HKEY_CURRENT_USER\"+StartupMarker,"ElevatedStartup",null) is 1;
    private void StartupOption(bool on)
    {
        var exe=Environment.ProcessPath??throw new IOException("无法确定控制中心路径。");
        var info=new ProcessStartInfo("schtasks.exe")
        {UseShellExecute=true,Verb="runas",CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        info.ArgumentList.Add(on?"/create":"/delete");
        info.ArgumentList.Add("/tn");info.ArgumentList.Add(StartupTask);
        if(on)
        {
            info.ArgumentList.Add("/sc");info.ArgumentList.Add("ONLOGON");
            info.ArgumentList.Add("/delay");info.ArgumentList.Add("0000:15");
            info.ArgumentList.Add("/tr");info.ArgumentList.Add("\""+exe+"\" --tray --hardware");
            info.ArgumentList.Add("/rl");info.ArgumentList.Add("HIGHEST");
        }
        info.ArgumentList.Add("/f");
        using var process=Process.Start(info)
            ??throw new IOException("无法启动 Windows 任务计划程序。");
        process.WaitForExit();
        if(process.ExitCode!=0)throw new IOException("Windows 未确认高权限开机启动，请在 UAC 提示中重试。");
        using var run=Registry.CurrentUser.CreateSubKey(RunKey);
        run.DeleteValue(RunName,false);
        using var marker=Registry.CurrentUser.CreateSubKey(StartupMarker);
        if(on)marker.SetValue("ElevatedStartup",1);
        else marker.DeleteValue("ElevatedStartup",false);
        if(Startup!=on)throw new IOException("Windows 未确认高权限开机启动。");
    }
    private void Post(object v)
    {
        if(disposed || !ready || surface is not {IsDisposed:false} page)return;
        try{page.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(v,Program.Json));}
        catch(Exception ex) when(ex is COMException or InvalidOperationException)
        {Program.Log("界面消息 "+ex.Message);}
    }
    private void SendState()
    {
        if(hub==null || !ready || data==null || disposed || !PanelVisible)return;
        Post(new{kind="state",device=hub.Device,plans=hub.Plans,data,prefs,awake,history,startup=Startup,rollbackHz,busy,
            receipt,routeError,resumeWake,returnIn,age=InstanceAge(),maximized=Enlarged,viewState});
        viewState=null;
        if(openGraphics){openGraphics=false;Post(new{kind="showGraphics"});}
    }
    private async Task RefreshData(bool force=false)
    {
        if(hub==null || disposed || exiting || busy || !ready || !PanelVisible)return;
        if(!gate.Wait(0))return;
        try
        {
            data=await Task.Run(()=>hub.Read(force));
            if(disposed)return;
            CaptureTrayState();
            SendState();
        }
        catch(Exception ex){Program.Log("监控 "+ex.Message);}
        finally{gate.Release();}
    }
    private void Notify(string text,bool success,bool showTray=false)
    {
        if(disposed)return;
        string note=DateTime.Now.ToString("HH:mm:ss")+"  "+text;
        history.Insert(0,note);if(history.Count>25)history.RemoveAt(25);
        Program.Log(text);
        Post(new{kind="toast",text,success});
        if(!review && (showTray||!PanelVisible))tray.ShowBalloonTip(2500,"Leopard Center",text,success?ToolTipIcon.Info:ToolTipIcon.Warning);
    }
    private void OnPower(object sender,PowerModeChangedEventArgs args)
    {
        if(args.Mode!=PowerModes.Resume||disposed)return;
        int previous=commandId;
        BeginInvoke(async ()=>
        {
            await Task.Delay(3500);
            if(disposed||exiting||commandId!=previous)return;
            if(trayBoost && !PanelVisible)await SyncBoostEnd();
            if(disposed||exiting||commandId!=previous)return;
            if(prefs.RestoreOnWake && resumePlan!=null)
                await Run("plan",JsonSerializer.SerializeToElement(new{value=resumePlan}));
            if(prefs.RestoreOnWake && resumeProfile!=null && hub?.Hardware.Connected==true && commandId==previous+(resumePlan!=null?1:0))
                await Run("profile",JsonSerializer.SerializeToElement(new{value=resumeProfile}));
            await RefreshData(true);
        });
    }
    private async Task RevertRate()
    {
        if(busy||!rollbackHz.HasValue)return;
        await Run("revertHz",default);
    }
    private async void OnClose(object? sender,FormClosingEventArgs e)
    {
        if(disposed)return;
        bool normal=e.CloseReason==CloseReason.UserClosing;
        if(normal && returnIn>0)StopReturning();
        if(!exiting && normal && prefs.ToTray){e.Cancel=true;HidePanel();return;}
        if(normal && (busy||gate.CurrentCount==0||rollbackHz.HasValue))
        {
            e.Cancel=true;exiting=true;
            await Task.Delay(300);
            if(disposed)return;
            if(!busy && rollbackHz.HasValue)await RevertRate();
            if(!disposed)Close();
        }
    }
    private void OnClosed(object? sender,FormClosedEventArgs e)
    {
        disposed=true;SystemEvents.PowerModeChanged-=OnPower;
        timer.Stop();rateTimer.Stop();timer.Dispose();rateTimer.Dispose();
        releaseTimer.Dispose();boostTimer.Dispose();
        if(awake)try{Power.KeepAwake(false);}catch(Exception ex){Program.Log(ex.Message);}
        if(prefs.Hotkey&&!review)UnregisterHotKey(Handle,17);
        tray.Visible=false;tray.Dispose();
        context.Dispose();notificationIcon.Dispose();Icon?.Dispose();iconFile.Dispose();
        if(gate.CurrentCount>0)hub?.Dispose();
        ReleaseSurface();
    }
}
