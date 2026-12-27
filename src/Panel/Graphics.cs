using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
namespace Leopard;

// The receipt is evidence of a request, never evidence of the new display path.
// A new Windows boot, the CMN176E adapter and the live EC bit all have to agree.
internal sealed record RouteReceipt(Guid Id,int Boot,DateTimeOffset Time,string Source,string Target,
    string Phase,bool Accepted=false,int? CheckedBoot=null,string? Observed=null,string? Ec=null,bool? Passed=null,
    string? Adapter=null,int? Hertz=null,int? Request=null,int? Wake=null,string? Failure=null,bool NotSent=false,
    DateTimeOffset? VerifiedAt=null,int? TripStart=null,DateTimeOffset? RecoveredAt=null)
{
    public bool Waiting=>!NotSent && CheckedBoot==null;
    public string From=>Name(Source);
    public string To=>Name(Target);
    public static string Name(string? path)=>path switch{"direct"=>"独显直连","hybrid"=>"混合输出",_=>"未知输出"};
    public bool ConfirmedOutbound(int boot,string current)=>
        Phase=="outbound" && !NotSent && Failure==null && Accepted && Passed==true && CheckedBoot==boot && Boot!=boot &&
        Source=="direct" && Target=="hybrid" && Observed=="hybrid" && Ec=="hybrid" && current=="hybrid" &&
        Id!=Guid.Empty;
    private DateTimeOffset RegisteredAt=>Phase=="return"?RecoveredAt??Time:Time;
    public bool RestartMatches(int boot,DateTimeOffset now,string? token)=>
        boot>=0 && Boot!=boot && Accepted && !NotSent && Failure==null && Id!=Guid.Empty &&
        token==Id.ToString("N") && RegisteredAt>=Time && now>=RegisteredAt && now-RegisteredAt<TimeSpan.FromMinutes(15);
    // 1.2.0 stopped on 0x06 before writing the S5 field. Match the complete
    // journal sequence on the same boot. A receipt never authorizes a toggle.
    public bool CanResumeWake(int boot,RouteReceipt outbound,RouteReceipt sent,RouteReceipt failed)=>
        boot>=0 && Boot==boot && Waiting && !Accepted && Phase=="return" && Source=="hybrid" && Target=="direct" &&
        Failure=="固件未确认显卡切换。未启动关机，请勿重复发送请求。" && Id!=Guid.Empty && Id!=outbound.Id &&
        Passed==null && VerifiedAt==null && Request==null && Wake==null && RecoveredAt==null &&
        TripStart==outbound.Boot && outbound.ConfirmedOutbound(boot,Source) && outbound.VerifiedAt<=Time &&
        sent==(this with {Failure=null}) && failed==this;
    public bool MatchesJournal(int boot)
    {
        if(!Waiting || Boot!=boot || Phase!="return" || Failure==null)return false;
        try
        {
            var journal=new FileInfo(HistoryName);
            if(!journal.Exists || journal.Length>4*1024*1024)return false;
            var tail=File.ReadLines(HistoryName).TakeLast(3).Select(line=>line.Length<=16384
                ?JsonSerializer.Deserialize<RouteReceipt>(line,Program.Json):null).ToArray();
            return tail is [RouteReceipt first,RouteReceipt sent,RouteReceipt failed] && CanResumeWake(boot,first,sent,failed);
        }
        catch(Exception ex){Program.Log("回程记录核对 "+ex.Message);return false;}
    }
    public bool CanReturn(int boot,DateTimeOffset now,string? token,string current)=>
        ConfirmedOutbound(boot,current) && RestartMatches(boot,now,token);
    public RouteReceipt Verify(int boot,string route,string? ec)
    {
        if(boot<0 || Boot==boot || !Waiting || route is not ("direct" or "hybrid") || ec is not ("direct" or "hybrid"))return this;
        return this with {CheckedBoot=boot,Observed=route,Ec=ec,Passed=route==Target && ec==Target,VerifiedAt=DateTimeOffset.UtcNow};
    }
    public static string FileName=>Path.Combine(Program.Root,"graphics-check.json");
    private static string HistoryName=>Path.Combine(Program.Root,"graphics-history.jsonl");
    public static string ReportName=>Path.Combine(Program.Root,"显卡切换结果.txt");
    public string ReportLine()
    {
        string when=(VerifiedAt??RegisteredAt).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
        string prefix=when+"    "+From+" → "+To+"    ";
        if(NotSent)return prefix+"预检未通过，没有发送固件请求。";
        if(Waiting && Accepted && RecoveredAt!=null)return prefix+"已核对原请求及自动上电状态，未重复切换，等待开机复核。";
        if(Waiting)return prefix+(Failure!=null?"响应异常，请勿重复切换。":Accepted?"固件已确认，等待开机复核。":"正在向固件发送请求。");
        var result=Passed==true?(Phase=="return"&&TripStart.HasValue?"往返通过，已恢复独显直连。":"开机复核通过。"):"开机复核未通过。";
        return prefix+result+Environment.NewLine+
            $"    启动编号 {Boot} → {CheckedBoot}    内屏 {Name(Observed)}    固件 {Name(Ec)}    {Adapter}    {Hertz} Hz";
    }
    public static int CurrentBoot()=>Queries.Safe(()=>Convert.ToInt32(Registry.GetValue(
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters","BootId",-1)),-1);
    public static RouteReceipt? Load()
    {
        if(!File.Exists(FileName))return null;
        if(new FileInfo(FileName).Length>16384)throw new IOException("显卡切换记录过大，请检查日志。");
        var item=JsonSerializer.Deserialize<RouteReceipt>(File.ReadAllText(FileName),Program.Json);
        if(item is not {Boot:>=0,Phase:"single" or "outbound" or "return"} ||
           (item.Source,item.Target) is not (("direct","hybrid") or ("hybrid","direct")))throw new IOException("显卡切换记录无效。");
        return item;
    }
    public void Save()
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(this,Program.Json);
        using(var file=new FileStream(FileName+".tmp",FileMode.Create,FileAccess.Write,FileShare.None))
        {file.Write(bytes);file.Flush(true);}
        File.Move(FileName+".tmp",FileName,true);
        File.AppendAllText(HistoryName,System.Text.Encoding.UTF8.GetString(bytes)+Environment.NewLine);
        try{File.AppendAllText(ReportName,ReportLine()+Environment.NewLine,System.Text.Encoding.UTF8);}
        catch(Exception ex){Program.Log("显卡报告 "+ex.Message);}
    }
    public static string? ReadEcRoute()
    {
        using var q=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM MSI_Device");
        q.Options.Timeout=TimeSpan.FromSeconds(4);
        using var devices=q.Get();
        foreach(ManagementObject entry in devices)using(entry)
            if(entry["Active"] is true && entry["InstanceName"]?.ToString()?.EndsWith("_0",StringComparison.Ordinal)==true)
                return entry["Device"] is {} value && Convert.ToInt32(value) is >=0 and <=255
                    ?(Convert.ToInt32(value)&64)!=0?"direct":"hybrid":null;
        return null;
    }
}

internal sealed partial class MainWindow
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern int RegisterApplicationRestart(string command,uint flags);
    [DllImport("kernel32.dll")]static extern int UnregisterApplicationRestart();
    private RouteReceipt? receipt;
    private bool resumeWake;
    private string? routeError;
    private int returnIn;
    private bool returnStopped,checkingRoute;
    private static readonly long launchStamp=Stopwatch.GetTimestamp();
    private static int InstanceAge()=>(int)Stopwatch.GetElapsedTime(launchStamp).TotalSeconds;
    private void StopReturning()
    {
        if(returnIn>0)Notify("已取消返回，电脑将保持当前输出模式。",true);
        returnStopped=true;returnIn=0;
        SendState();
    }
    private async Task<string?> ReadDisplayFirmware()
    {
        if(hub?.Hardware.Connected!=true)return await Task.Run(()=>Queries.Safe(RouteReceipt.ReadEcRoute));
        await gate.WaitAsync();
        try
        {
            if(disposed||!hub.Hardware.Connected)return null;
            return await Task.Run(()=>
            {
                hub.Hardware.Query(new{cmd="checkMux"});
                var mux=hub.Hardware.Last?.GetProperty("mux");
                return mux is {ValueKind:JsonValueKind.Object} value && value.GetProperty("supported").GetBoolean()
                    ?value.GetProperty("current").GetString():null;
            });
        }
        finally{gate.Release();}
    }
    private async Task CheckDisplayOnStart(bool registeredLaunch=true)
    {
        if(review || checkingRoute || disposed || hub==null)return;
        checkingRoute=true;
        try
        {
            var item=RouteReceipt.Load();
            if(item==null)return;
            receipt=item;
            int boot=RouteReceipt.CurrentBoot();
            resumeWake=item.MatchesJournal(boot);
            if(!item.Waiting || boot==item.Boot || boot<0){SendState();return;}
            var token=registeredLaunch && options is ["--verify-route",var nonce]?nonce:null;
            bool autoRestore=item.RestartMatches(boot,DateTimeOffset.UtcNow,token);
            if(registeredLaunch)ShowGraphics();
            routeError="正在核对内屏与固件，请稍候。";SendState();
            bool triedHelper=launchHardware || hub.Hardware.Connected;
            int stable=0;
            for(int n=0;n<16 && !disposed;n++)
            {
                var panel=await Task.Run(()=>Queries.Safe(ScreenInfo.Get));
                var route=panel?.Route;
                var ec=await ReadDisplayFirmware();
                if(disposed)return;
                if(ec==null && !hub.Hardware.Connected)
                {
                    if(autoRestore && !triedHelper && Visible && !busy && !returnStopped)
                    {
                        triedHelper=true;
                        routeError="需要硬件助手权限才能读取固件，连接后继续核对。";SendState();
                        await Run("connect",default);
                        if(disposed)return;
                        if(hub.Hardware.Connected)continue;
                    }
                    routeError="已开机，请连接硬件助手核对显卡。此步骤不会重新发送切换请求。";
                    Program.Log(routeError);SendState();return;
                }
                stable=route==item.Target && ec==route ? stable+1 : 0;
                if(route is "direct" or "hybrid" && ec is "direct" or "hybrid" && (stable>=2 || (n==15 && route!=item.Target)))
                {
                    item=item.Verify(boot,route,ec) with {Adapter=panel!.Adapter,Hertz=panel.Hz};item.Save();receipt=item;
                    routeError=null;
                    var message=item.Passed==true?
                        (item.Phase=="return"?"往返测试通过，已恢复独显直连。":"冷启动已核对，当前为"+item.To+"。"):
                        "输出未通过双重核对，已停止后续切换。";
                    Notify(message,item.Passed==true);SendState();
                    if(!item.CanReturn(boot,DateTimeOffset.UtcNow,token,route))return;
                    // Only the registered restart of an explicitly confirmed round trip can
                    // reach this path. A file alone never authorizes a second shutdown.
                    int count=Math.Max(20,65-InstanceAge());
                    for(int i=count;i>0 && !disposed && !returnStopped;i--)
                    {
                        returnIn=i;SendState();await Task.Delay(1000);
                    }
                    returnIn=0;SendState();
                    if(disposed||returnStopped||busy||!Visible||WindowState==FormWindowState.Minimized||
                        !item.CanReturn(RouteReceipt.CurrentBoot(),DateTimeOffset.UtcNow,token,ScreenInfo.Get()?.Route??""))return;
                    if(!hub.Hardware.Connected)await Run("connect",default);
                    if(!disposed && !returnStopped && hub.Hardware.Connected && Visible && !busy && WindowState!=FormWindowState.Minimized)
                        await Run("muxReturn",default);
                    return;
                }
                await Task.Delay(2000);
            }
            if(!disposed){routeError="内屏与固件还未匹配，已停止自动切换。驱动就绪后按 F5 重新核对。";Program.Log(routeError);SendState();}
        }
        catch(Exception ex){routeError=ex.Message;Program.Log("切换复核 "+ex.Message);if(!disposed)SendState();}
        finally{checkingRoute=false;}
    }

    private async Task SwitchDisplay(string target,string phase,string? recoveryId=null)
    {
        if(review || hub==null || !hub.Hardware.Connected)throw new IOException("请先连接硬件助手。");
        if(rollbackHz.HasValue || returnIn>0)throw new IOException("请先结束正在进行的显示操作。");
        var h=hub.Hardware;
        int boot=RouteReceipt.CurrentBoot();
        if(boot<0)throw new IOException("无法记录本次启动，未发送切换请求。");
        var previous=RouteReceipt.Load();
        bool recover=phase=="resumeWake";
        if(recover)
        {
            if(!Visible || WindowState==FormWindowState.Minimized || !resumeWake || target!="direct" ||
                previous==null || previous!=receipt || recoveryId!=previous.Id.ToString() || !previous.MatchesJournal(boot))
                throw new IOException("回程记录不匹配，未执行上电操作。");
        }
        else if(previous?.Waiting==true)throw new IOException("上一次请求尚未复核，请先完成冷启动。");
        if((phase=="outbound" || recover) && InstanceAge()<62)
            throw new IOException("Windows 需要应用已运行至少一分钟才能在开机后恢复。请在 "+(63-InstanceAge())+" 秒后重试。");
        await Task.Run(()=>h.Query(new{cmd="checkMux"}));
        var hw=h.Last??throw new IOException("助手未返回显卡状态。");
        if(hw.GetProperty("mux").ValueKind!=JsonValueKind.Object || !hw.GetProperty("mux").GetProperty(recover?"returnPending":"idle").GetBoolean() ||
            !hw.GetProperty("snapshot").GetProperty("layout").GetBoolean() ||
            hw.GetProperty("encrypted").ValueKind!=JsonValueKind.False || hw.GetProperty("muxSent").GetBoolean())
            throw new IOException("硬件或系统盘状态不允许切换，请检查显示页。");
        if(hw.GetProperty("cap").ValueKind==JsonValueKind.Number || hw.GetProperty("boost").GetInt32()>0)
            throw new IOException("请先结束短时强冷并还原 CPU 功率限制。");
        var actual=await Task.Run(ScreenInfo.Get);
        if(actual==null || actual.Route!=hw.GetProperty("mux").GetProperty("current").GetString() ||
            (actual.Route,target) is not (("direct","hybrid") or ("hybrid","direct")))
            throw new IOException("内屏路径未确认或已是目标模式。");
        if(phase=="return" && (returnStopped || !Visible || WindowState==FormWindowState.Minimized ||
            previous==null || options is not ["--verify-route",var key] ||
            !previous.CanReturn(boot,DateTimeOffset.UtcNow,key,actual.Route)))throw new IOException("返回测试凭据已失效。");
        if(phase=="outbound" && target!="hybrid")throw new IOException("请先确认本机为独显直连。");
        if(SystemInformation.PowerStatus.PowerLineStatus!=PowerLineStatus.Online ||
            SystemInformation.PowerStatus.BatteryLifePercent<0.2f)throw new IOException("请连接交流电源并确保电量至少 20%。");
        // An explicitly confirmed manual switch back can finish a verified first leg even after the
        // app has been updated. This never relaxes the one-time restart-token check above.
        bool completing=target=="direct" && previous?.ConfirmedOutbound(boot,actual.Route)==true;
        var request=recover?previous!:new RouteReceipt(Guid.NewGuid(),boot,DateTimeOffset.UtcNow,actual.Route,target,
            completing?"return":phase,TripStart:completing?previous!.Boot:null);
        if(RegisterApplicationRestart("--verify-route "+request.Id.ToString("N"),7)!=0)
            throw new IOException("Windows 未能登记开机复核，未发送显卡切换请求。");
        try
        {
            if(recover)
            {
                // An interrupted return never goes through the toggle command.
                await Task.Run(()=>h.Query(new{cmd="resumeMuxWake",value="direct"}));
            }
            else
            {
                request.Save();receipt=request;
                await Task.Run(()=>h.Query(new{cmd="mux",value=target},switching:true));
            }
            if(h.Last?.GetProperty("muxPending").GetString()!=target)
                throw new IOException("固件没有返回相符的请求状态，请勿重复切换。");
            var mux=h.Last.Value.GetProperty("mux");
            if(!mux.GetProperty("armed").GetBoolean() || (recover && !mux.GetProperty("returnPending").GetBoolean()))
                throw new IOException("未能核对固件确认与自动上电状态，请勿重复切换。");
            resumeWake=false;
            receipt=request with {Accepted=true,Failure=null,RecoveredAt=recover?DateTimeOffset.UtcNow:null,
                Request=mux.GetProperty("request").GetInt32(),Wake=mux.GetProperty("wake").GetInt32()};
            receipt.Save();
            if(recover)Program.Log("回程沿用原显卡请求，已核对自动上电状态，未重复发送切换。");
            Program.Log($"显卡切换已获固件确认，等待冷启动 {request.From} → {request.To}");
        }
        catch(Exception ex)
        {
            UnregisterApplicationRestart();
            if(!recover && receipt?.Id==request.Id)
            {
                receipt=receipt with {Failure=ex.Message,NotSent=ex is MuxPreflightException};
                try{receipt.Save();}catch(Exception logError){Program.Log("显卡切换记录 "+logError.Message);}
            }
            throw;
        }
        // No /f, no hybrid shutdown. The GP76 controller receives its own wake request above.
        var exe=Path.Combine(Environment.SystemDirectory,"shutdown.exe");
        using var process=Process.Start(new ProcessStartInfo(exe,"/sg /t 0")
            {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})
            ??throw new IOException("未启动关机，请完整关机再开机。");
        await process.WaitForExitAsync();
        if(process.ExitCode!=0)throw new IOException("Windows 未接受关机，请手动完整关机再开机。");
    }
}
