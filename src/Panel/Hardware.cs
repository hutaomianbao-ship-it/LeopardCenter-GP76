using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Leopard;

internal sealed class MuxPreflightException(string message):IOException(message);

internal sealed class Hardware : IDisposable
{
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out int pid);
    private NamedPipeServerStream? pipe;
    private StreamReader? input;
    private StreamWriter? output;
    private Process? helper;
    public bool Connected=>pipe?.IsConnected==true;
    public JsonElement? Last {get;private set;}
    public string? Fault {get;private set;}
    public void Connect()
    {
        if(Connected)return;
        Dispose();Fault=null;
        using(var bios=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
        {
            if((string?)bios?.GetValue("SystemProductName")!="GP76 Leopard 10UG" ||
               (string?)bios.GetValue("BaseBoardProduct")!="MS-17K2" || (string?)bios.GetValue("BIOSVersion")!="E17K2IMS.30F")
                throw new IOException("仅适配 GP76 10UG 和已验证的 E17K2IMS.30F 固件。普通监控仍可使用。");
        }
        var exe=Path.Combine(AppContext.BaseDirectory,"Leopard.Hardware.exe");
        if(!File.Exists(exe))throw new IOException("硬件助手缺失，请将两个程序放在同一文件夹。");
        string key=Guid.NewGuid().ToString("N");
        var p=new NamedPipeServerStream("Leopard."+key,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        pipe=p;
        try
        {
            helper=Process.Start(new ProcessStartInfo(exe,"--connect "+key+" "+Environment.ProcessId)
                {UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden});
            if(helper==null)throw new IOException("硬件助手未启动。");
            using var timeout=new CancellationTokenSource(15000);
            p.WaitForConnectionAsync(timeout.Token).GetAwaiter().GetResult();
            if(!GetNamedPipeClientProcessId(p.SafePipeHandle,out int client) || client!=helper.Id)throw new IOException("无法验证硬件助手。");
            input=new(p,Encoding.UTF8,false,4096,true);
            output=new(p,new UTF8Encoding(false),4096,true){AutoFlush=true};
            Query(new{cmd="read"});
        }
        catch(System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode==1223)
        {
            Dispose();throw new IOException("已取消授权，基础监控仍然可用。");
        }
        catch {Dispose();throw;}
    }
    public void Query(object payload,bool switching=false)
    {
        if(!Connected || input==null || output==null)throw new IOException("请先连接硬件助手。");
        string? line;
        try
        {
            output.WriteLine(JsonSerializer.Serialize(payload));
            line=input.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(16)).GetAwaiter().GetResult();
            if(line==null)throw new IOException("硬件助手已断开，请重新连接。");
        }
        catch{Dispose();throw;}
        using var doc=JsonDocument.Parse(line);
        var root=doc.RootElement;
        if(!root.GetProperty("ok").GetBoolean())
        {
            string error=root.GetProperty("error").GetString()??"操作未完成";
            if(switching && root.TryGetProperty("muxSent",out var sent) && sent.ValueKind==JsonValueKind.False)
                throw new MuxPreflightException(error);
            throw new IOException(error);
        }
        Last=root.GetProperty("hw").Clone();
        Fault=null;
    }
    public void Poll()
    {
        if(!Connected){Last=null;return;}
        try {Query(new{cmd="read"});}
        catch(Exception ex){ Last=null;Fault=ex.Message; }
    }
    public void Dispose()
    {
        Last=null;
        try{input?.Dispose();output?.Dispose();}catch{}
        pipe?.Dispose();helper?.Dispose();
        pipe=null;input=null;output=null;helper=null;
    }
}

internal sealed class MonitorHub : IDisposable
{
    public readonly Hardware Hardware=new();
    // Tray commands only need the hardware channel. Don't create graphics,
    // audio, battery or CPU telemetry while Windows is starting in the tray.
    private CpuMonitor? cpu;
    private Nvidia? gpu;
    private NetSpeed? net;
    private Battery.Health? info;
    private long slow,lastHw;
    private bool skipProfile;
    public string? ReadOnlyProfile {get;private set;}
    private int[]? fanGrid;
    private object? battery;
    public ScreenInfo.Panel? Panel {get;private set;}
    public int? Bright {get;private set;}
    public object? Device {get;private set;}
    public List<Power.Plan> Plans {get;private set;}=[];
    internal bool Monitoring=>cpu!=null || gpu!=null || net!=null;
    internal void SetBrightness(int level)=>Bright=level;
    public void Inspect()
    {
        Device=Queries.Machine();Plans=Power.List();info=Queries.Safe(Battery.Info);slow=0;
    }
    public object Read(bool force=false)
    {
        if(Device==null)Inspect();
        cpu??=new();gpu??=new();net??=new();
        long now=Environment.TickCount64;
        if(force||now>slow)
        {
            slow=now+6000;
            battery=Queries.Safe(()=>Battery.Read(info));
            Bright=ScreenInfo.Brightness();Panel=Queries.Safe(ScreenInfo.Get);
            if(Hardware.Connected)ReadOnlyProfile=null;
            else if(!skipProfile || force)
            {
                ReadOnlyProfile=Queries.Safe(Queries.ReadProfile);
                skipProfile=ReadOnlyProfile==null;
            }
        }
        if(Hardware.Connected && (now>lastHw ||force))
        {
            Hardware.Poll();lastHw=now+2600;
            if(Hardware.Last is {} hw && hw.GetProperty("snapshot").GetProperty("layout").GetBoolean())
                fanGrid=hw.GetProperty("snapshot").GetProperty("cpuT").Deserialize<int[]>();
        }
        return new {cpu=cpu.Read(),gpu=gpu.Read(),net=net.Read(),audio=Audio.Read(),battery,bright=Bright,panel=Panel,fanGrid,
            active=Power.Active(),hw=Hardware.Connected?Hardware.Last:null,readOnlyProfile=ReadOnlyProfile,connected=Hardware.Connected,fault=Hardware.Fault,
            time=DateTimeOffset.Now.ToUnixTimeMilliseconds()};
    }
    public void Pause()
    {
        cpu?.Dispose();gpu?.Dispose();
        cpu=null;gpu=null;net=null;battery=null;Panel=null;Bright=null;
        slow=lastHw=0;
    }
    public void Dispose(){Hardware.Dispose();Pause();}
}
