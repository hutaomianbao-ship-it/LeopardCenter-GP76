using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Leopard;

internal sealed record Request(string Cmd,string? Value=null,int[]? Cpu=null,int[]? Gpu=null,int? Limit=null,int[]? CpuT=null);

internal readonly record struct BoostDeadline(long End)
{
    internal const int Duration=300_000;
    public static BoostDeadline Start(long now)=>new(now+Duration);
    public int WaitMilliseconds(bool active,long now)=>active?(int)Math.Clamp(End-now,0,Duration):Timeout.Infinite;
    public int Seconds(bool active,long now)=>active?Math.Max(1,(WaitMilliseconds(true,now)+999)/1000):0;
}

internal sealed class Session : IDisposable
{
    private readonly Board board=new();
    private readonly Controller controller;
    private readonly Pawn? cpu;
    private readonly PackagePower? powerLimit;
    private readonly GraphicsSwitch graphics;
    public bool MuxSent=>graphics.Requested;
    private MuxRegisters? mux;
    private bool? encrypted;
    private readonly double joules;
    private readonly ulong units;
    private readonly int tj;
    private uint? lastEnergy;
    private long lastAt;
    private int? limit;
    private BoostDeadline boost;
    private long lastWrite=-600;
    static readonly string[] Conflicts=["MControl","M-Control","FanControl","Dragon Center","DragonCenter","DCv2","MSI Center","MSI.CentralServer","MSI.CentralServer.Host","GhostDeck","ThrottleStop","XTUService"];
    public static string? Conflict()
    {
        foreach(var name in Conflicts)
        {
            var all=Process.GetProcessesByName(name);
            foreach(var p in all)p.Dispose();
            if(all.Length!=0)return name;
        }
        return null;
    }
    public Session()
    {
        controller=new Controller(board);
        graphics=new(board,GraphicsSwitch.ReadyPower,Thread.Sleep);
        try{mux=board.ReadSwitch();encrypted=GraphicsSwitch.SystemEncrypted();}catch{}
        try
        {
            cpu=new Pawn(true); tj=(int)(cpu.Cpu(0x1a2)>>16 & 255); units=cpu.Cpu(0x606);joules=Math.Pow(2,-(int)(units>>8 & 31));
            powerLimit=cpu.PowerSession(units);
        }
        catch {cpu?.Dispose();cpu=null;}
    }
    public int ExpiryWait=>boost.WaitMilliseconds(controller.BeforeBoost!=null,Environment.TickCount64);
    public void Expire()
    {
        if(ExpiryWait==0)controller.Change("stop");
    }
    public object Dispatch(Request msg)
    {
        Expire();
        if(msg.Cmd=="checkMux")
        {
            mux=board.ReadSwitch();encrypted=GraphicsSwitch.SystemEncrypted();
        }
        else if(msg.Cmd!="read")
        {
            if((graphics.Requested || mux is {Idle:false,Supported:true}) &&
                msg.Cmd is not ("stop" or "restoreCap" or "readLimit" or "resumeMuxWake"))
                throw new IOException("有显卡切换请求正在等待冷启动，请先核对内屏。");
            if(Environment.TickCount64-lastWrite<600)throw new InvalidOperationException("请稍候再应用。");
            if(msg.Cmd is not ("stop" or "auto" or "restoreCap") && Conflict() is string other)throw new IOException("请先退出 "+other+"，避免多个控制程序同时写入。");
            lastWrite=Environment.TickCount64;
            if(msg.Cmd is "mux" or "resumeMuxWake")
            {
                if(controller.BeforeBoost!=null || powerLimit?.Cap!=null)
                    throw new IOException("请先结束临时强冷并还原 CPU 功率限制。");
                if(!board.Read().Layout || GraphicsSwitch.SystemEncrypted()!=false)
                    throw new IOException("无法确认当前固件或系统盘保护状态，未切换显卡。");
                string? from=msg.Value switch {"direct"=>"hybrid","hybrid"=>"direct",_=>null};
                mux=msg.Cmd=="resumeMuxWake"?graphics.ResumeWake(msg.Value):graphics.Transition(from,msg.Value);
            }
            else if(msg.Cmd is "powerCap" or "restoreCap")
            {
                if(powerLimit==null)throw new IOException("当前处理器无法控制功耗上限。");
                if(msg.Cmd=="powerCap" && (!board.Read().Layout || msg.Limit is not (35 or 45)))throw new IOException("请使用已验证的 CPU 限制档位。");
                powerLimit.Change(msg.Cmd=="powerCap"?msg.Limit:null);
            }
            else if(msg.Cmd=="charge" || msg.Cmd=="readLimit")
            {
                if(!board.Read().Layout)throw new IOException("此固件未通过接口核对。");
                if(msg.Cmd=="charge" && (msg.Limit==null || !limit.HasValue))throw new IOException("请先读取当前充电上限。");
                int? expected=limit;limit=null;
                using var ec=new Embedded();
                limit=ec.Charge(msg.Cmd=="charge"?msg.Limit:null,expected);
            }
            else
            {
                controller.Change(msg.Cmd,msg.Value,msg.Cpu,msg.Gpu,msg.CpuT);
                if(msg.Cmd=="boost")boost=BoostDeadline.Start(Environment.TickCount64);
            }
        }
        var snapshot=board.Read();
        int? package=null; double? watts=null; int? mhz=null;
        double? pl1=null,pl2=null;bool? locked=null;bool canCap=false;
        if(cpu!=null)
        {
            try
            {
                var now=Stopwatch.GetTimestamp();
                var power=(uint)cpu.Cpu(0x611);
                var seconds=Stopwatch.GetElapsedTime(lastAt,now).TotalSeconds;
                if(lastEnergy is uint previous && seconds is >0.1 and <90)
                {
                    double w=unchecked(power-previous)*joules/seconds;
                    if(w is >0 and <220) watts=Math.Round(w,1);
                }
                lastAt=now;lastEnergy=power;
                var status=cpu.Cpu(0x1b1);
                int t=tj-(int)((status>>16)&127);
                if(t is >5 and <=110 && tj is >=80 and <=115)package=t;
                int speed=(int)(cpu.Cpu(0x198)>>8 & 255)*100;
                if(speed is >=400 and <=5500)mhz=speed;
                var raw=cpu.Cpu(0x610);
                (pl1,pl2,locked)=Pawn.PackageLimits(raw,units);
                canCap=powerLimit?.Observe(raw)==true;
            }catch{}
        }
        return new {ok=true,hw=new {snapshot,watts,package,mhz,pl1,pl2,locked,canCap,cap=powerLimit?.Cap,capChanged=powerLimit?.Overridden,design=board.Design,limit,
            mux,encrypted,muxSent=graphics.Requested,muxPending=graphics.Pending,
            canUndo=controller.Undo!=null,boost=boost.Seconds(controller.BeforeBoost!=null,Environment.TickCount64)}};
    }
    public void Dispose()
    {
        if(powerLimit?.Cap!=null)
            try{powerLimit.Change(null);}catch{}
        if(controller.BeforeBoost!=null)
            try {controller.Change("stop");}
            catch {try{controller.Change("auto");}catch{}}
        cpu?.Dispose();
    }
}

internal static class Channel
{
    [DllImport("kernel32.dll")]static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out int pid);
    public static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static void Serve(string pipeName,int pid)
    {
        if(!Guid.TryParseExact(pipeName,"N",out _)||pid<1||!Probe.IsTarget())return;
        using var pipe=new NamedPipeClientStream(".","Leopard."+pipeName,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        pipe.Connect(5000);
        if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out int owner) || owner!=pid)return;
        using var client=Process.GetProcessById(pid);
        string? path=client.MainModule?.FileName;
        if(!string.Equals(path,Path.Combine(AppContext.BaseDirectory,"LeopardCenter.exe"),StringComparison.OrdinalIgnoreCase))return;
        using var reader=new StreamReader(pipe,Encoding.UTF8,false,4096,true);
        using var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,true){AutoFlush=true};
        using var hold=new Mutex(false,@"Local\Leopard-GP76-control");
        bool acquired;
        try {acquired=hold.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
        if(!acquired)return;
        // Mutex ownership stays on this thread. With no timed boost, a pipe read
        // sleeps until a command or EOF (including a parent process crash).
        try
        {
            using var session=new Session();
            while(!client.HasExited)
            {
                string? line;
                if(session.ExpiryWait==Timeout.Infinite)line=reader.ReadLine();
                else
                {
                    var next=reader.ReadLineAsync();
                    while(!next.Wait(session.ExpiryWait))session.Expire();
                    line=next.GetAwaiter().GetResult();
                }
                if(line==null || line.Length>2048 || client.HasExited)return;
                try
                {
                    var req=JsonSerializer.Deserialize<Request>(line,Json) ?? throw new IOException("请求为空。");
                    var response=session.Dispatch(req);
                    writer.WriteLine(JsonSerializer.Serialize(response,Json));
                }
                catch(Exception ex){writer.WriteLine(JsonSerializer.Serialize(new{ok=false,error=ex.Message,muxSent=session.MuxSent},Json));}
            }
        }
        catch(Exception ex){if(pipe.IsConnected)writer.WriteLine(JsonSerializer.Serialize(new{ok=false,error=ex.Message},Json));}
        finally{hold.ReleaseMutex();}
    }
}
