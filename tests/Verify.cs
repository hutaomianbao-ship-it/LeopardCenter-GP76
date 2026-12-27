using Leopard;
using System.Text.Json;
using System.Text;
using System.Runtime.InteropServices;

internal sealed class MemoryBoard : IBoard
{
    internal Snapshot State=Defaults();
    internal int SkipNth=-1;
    internal int FailNth=-1;
    internal bool LateReset;
    internal bool DropMode;
    internal List<(string block,int index,int value)> Log=[];
    internal static Snapshot Defaults()=>new("17K2EMS1.104",68,52,3288,0,67,0,128,13,
        [0,50,56,62,70,75,80],[0,55,60,65,70,75,80],[0,40,49,58,67,76,85],[0,48,56,64,72,79,86]);
    internal static Snapshot ColdBoot()=>Defaults() with {CpuT=[0,50,57,64,71,78,85],Cpu=[0,40,48,56,64,72,80]};
    public Snapshot Read()=>State;
    public void Set(string block,int index,int value)
    {
        Log.Add((block,index,value));
        if(Log.Count==SkipNth)return;
        if(Log.Count==FailNth)throw new IOException("injected fault");
        if(block=="System")
        {
            if(index==9)
            {
                if(DropMode&&value==141)return;
                State=State with {Fan=value};
                if(LateReset&&value==141)State=State with {Cpu=Defaults().Cpu};
            }
            else if(index==7) State=State with {Shift=value};
            else throw new Exception("index");
        }
        else
        {
            if(State.Fan!=13)throw new Exception("curve changed outside automatic mode");
            if(block is not ("CPU" or "VGA")||index is <11 or >17)throw new Exception("bad WMI write");
            var curve=(block=="CPU"?State.Cpu:State.Gpu).ToArray();
            curve[index-11]=value;
            State=block=="CPU"?State with {Cpu=curve}:State with {Gpu=curve};
        }
    }
}

internal sealed class MemoryMux : IMuxBoard
{
    public MuxRegisters Data=new(true,"direct",0,0);
    public int Toggles,WakeRequests;
    public bool DropAck,DropWake,LoseAck;
    public MuxRegisters ReadSwitch()=>Data;
    public void RequestToggle(){Toggles++;Data=Data with {Request=DropAck?1:Data.Current=="hybrid"?6:2};}
    public void EnableWake(MuxRegisters expected)
    {
        if(expected!=Data || !expected.Acknowledged)throw new IOException("unexpected wake");
        WakeRequests++;
        if(!DropWake)Data=Data with {Wake=2,Request=LoseAck?0:Data.Request};
    }
}

internal static class Verify
{
    static int pass;
    static void Assert(bool result,string label)
    {
        if(!result)throw new Exception("FAIL "+label);
        pass++;
    }
    static void Reject(Action action,string label)
    {
        try {action();}catch(Exception e) when (e is IOException or InvalidOperationException or ArgumentException or FormatException)
        {pass++;return;}
        throw new Exception("not rejected: "+label);
    }
    static readonly int[] Cpu=[36,48,57,66,77,88,100],Gpu=[36,52,60,70,82,90,100];
    static void Main(string[] args)
    {
        if(args is ["--gp76-live",var trial])
        {
            Environment.ExitCode=DeviceTrial.Run(trial);return;
        }
        ValidatePower();
        ValidateMux();
        const long at=9_000_000_000;
        var deadline=BoostDeadline.Start(at);
        Assert(deadline.WaitMilliseconds(false,at)==Timeout.Infinite && deadline.Seconds(false,at)==0,"no timer when idle");
        Assert(deadline.WaitMilliseconds(true,at)==300000 && deadline.Seconds(true,at)==300,"boost duration");
        Assert(deadline.Seconds(true,at+1001)==299 && deadline.Seconds(true,at+299999)==1,"rounded boost status");
        Assert(deadline.WaitMilliseconds(true,at+299999)==1 && deadline.WaitMilliseconds(true,at+300000)==0,"exact expiration");
        Assert(deadline.WaitMilliseconds(true,at+8000000)==0 && deadline.WaitMilliseconds(false,at+8000000)==Timeout.Infinite,"late resume and already stopped");
        var orig=MemoryBoard.Defaults();var b=new MemoryBoard();var c=new Controller(b);
        Assert(orig.Layout,"measured layout");
        var alt=MemoryBoard.ColdBoot();
        Assert(alt.Layout && !Controller.Same(alt,orig),"cold boot CPU grid");
        var hw85=new MemoryBoard{State=alt};
        var ec85=new Controller(hw85);
        Reject(()=>ec85.Change("custom",null,Cpu,Gpu),"legacy grid cannot be applied on 85 C table");
        Reject(()=>ec85.Change("custom",null,orig.Cpu,Gpu,orig.CpuT),"other grid skipped");
        Reject(()=>ec85.Change("custom",null,[35,39,57,66,77,88,100],Gpu,alt.CpuT),"respect 85 C grid minimum");
        Assert(hw85.Log.Count==0,"bad 85 C curve blocked before any write");
        var factory85=new Curves(alt.Cpu,alt.Gpu,alt.CpuT);
        var file85=factory85.Format();
        var parsed85=Curves.Load(file85,alt.CpuT);
        Assert(parsed85.Cpu.SequenceEqual(alt.Cpu)&&parsed85.CpuT!.SequenceEqual(alt.CpuT),"85 C factory file roundtrip");
        Reject(()=>Curves.Load(file85,orig.CpuT),"85 C file on 80 C machine rejected");
        Reject(()=>Curves.Load(new Curves(orig.Cpu,orig.Gpu).Format(),alt.CpuT),"80 C file on 85 C machine rejected");
        Reject(()=>new Curves(alt.Cpu,alt.Gpu).Verified(),"85 C factory fan exception restricted to exact grid");
        Reject(()=>new Curves([0,40,48,57,64,72,80],alt.Gpu,alt.CpuT).Verified(),"non-factory curve cannot use factory exception");
        Assert(ec85.Change("custom",null,Cpu,Gpu,alt.CpuT).Fan==141,"85 C custom accepted");
        Assert(Controller.Same(ec85.Change("undo"),alt),"85 C undo restores exact grid");
        Assert(ec85.Change("boost").Cpu.All(x=>x==100) && Controller.Same(ec85.Change("stop"),alt),"85 C boost restores exact grid");
        foreach(var fw in new[]{"17K3EMS1.104","17K2EMS1.105","", "17K2EMS1"})
        {
            b.State=orig with {Firmware=fw};
            Reject(()=>c.Change("boost"),fw);Assert(b.Log.Count==0,"firmware guard");
        }
        b.State=orig with {CpuT=orig.GpuT};Reject(()=>c.Change("boost"),"temperature identity");
        b.State=orig with {Shift=255};Reject(()=>c.Change("profile","eco"),"unknown shift");
        b.State=orig with {Fan=0};Reject(()=>c.Change("auto"),"unknown fan value");
        b.State=orig;Reject(()=>c.Change("write"),"raw write not an operation");
        Reject(()=>c.Change("profile","max"),"unknown scenario");
        Reject(()=>c.Change("stop"),"boost not running");Reject(()=>c.Change("undo"),"no undo");
        foreach(int[] bad in new int[][]{[],[0,50],[0,35,44,44,44,75,85],[10,40,45,55,65,75,95],[0,35,40,48,60,75,101],[0,80,50,65,70,75,85],[0,35,40,48,60,74,99],[0,35,40,48,60,75,84],[-1,35,40,48,60,75,90]})
        {
            Reject(()=>c.Change("custom",null,Cpu,bad),"unsafe gpu curve");
            Reject(()=>c.Change("custom",null,bad,Gpu),"unsafe cpu curve");
        }
        Assert(b.Log.Count==0,"fail closed");
        Assert(b.State.Profile=="bios" && (b.State with {Shift=0xff}).Profile=="unknown","distinguish BIOS default and invalid readings");
        foreach(var label in new[]{"eco","quiet","balanced","turbo","bios"})
        {
            Assert(c.Change("profile",label).Profile==label,"profile "+label);
            Assert(Controller.Same(c.Change("undo"),orig),"restore "+label);
        }
        Assert(c.Change("profile","turbo").Shift==0xc4 && Controller.Same(c.Change("profile","bios"),orig),"restore BIOS default directly from high performance");
        c.Change("custom",null,Cpu,Gpu);
        Assert(b.State.Fan==141&&b.State.Cpu.SequenceEqual(Cpu)&&b.State.Gpu.SequenceEqual(Gpu),"curves");
        var prev=b.State;
        c.Change("boost");
        Assert(b.State.Cpu.Concat(b.State.Gpu).All(x=>x==100)&&c.BeforeBoost!=null,"boost table");
        Reject(()=>c.Change("profile","eco"),"boost isolation");
        Assert(Controller.Same(c.Change("stop"),prev),"return to manual");
        Assert(Controller.Same(c.Change("undo"),orig),"manual undo");
        Assert(Controller.Same(c.Change("boost") with{Fan=13},b.State with{Fan=13}),"boost request");
        Assert(Controller.Same(c.Change("auto"),orig),"auto after boost");
        foreach(bool skip in new[]{true,false})for(int n=1;n<=15;n++)
        {
            var hw=new MemoryBoard{SkipNth=skip?n:-1,FailNth=skip?-1:n};
            var scene=new Controller(hw);
            Reject(()=>scene.Change("custom",null,Cpu,Gpu),"fault at #"+n);
            Assert(Controller.Same(hw.State,orig),"rolled back step "+n);
            Assert(hw.Log.All(x=>x.block=="System"||x.index is >=11 and <=17),"writes constrained");
        }
        foreach(bool reset in new[]{true,false})
        {
            var hw=new MemoryBoard{LateReset=reset,DropMode=!reset};var scene=new Controller(hw);
            Reject(()=>scene.Change("boost"),"firmware ignored mode or curve");
            Assert(Controller.Same(hw.State,orig),"recover after late fault");
        }
        Assert(Snapshot.Rpm(146)==3288 && Snapshot.Rpm(0)==0 && Snapshot.Rpm(1)==-1 && Snapshot.Rpm(65535)==-1,"tach");
        for(int x=0;x<256;x++)Assert(Embedded.DecodeLimit(x)==(x is 188 or 208 or 228?(int?)(x&127):null),"battery range");
        var expected=new Curves(orig.Cpu,orig.Gpu);
        var imported=Curves.Load(expected.Format());
        Assert(imported.Cpu.SequenceEqual(orig.Cpu)&&imported.Gpu.SequenceEqual(orig.Gpu),"preset roundtrip");
        Reject(()=>Curves.Load(expected.Format().Replace("MS-17K2","MS-17K3")),"reject other models");
        Reject(()=>Curves.Load(expected.Format().Replace("56","57")),"reject wrong thresholds");
        Reject(()=>Curves.Load(new string(' ',65537)),"oversized import");
        Reject(()=>new Curves([1,2,3],Gpu).Format(),"reject unvalidated export");
        var packets=Lighting.Pack("#ff8800",50,new(){[26]="#0000ff"});
        Assert(packets.Count==4 && packets.All(p=>p.Length==525 && p[0]==0 && p[1]==14 && p[^2]==8 && p[^1]==57),"KLC header");
        Assert(packets.Select(p=>(int)p[3]).SequenceEqual(new[]{42,11,24,36}),"group counts");
        Assert(packets[0][5]==128 && packets[0][6]==68 && packets[0][7]==0 && packets[0][7+22*12]==128,"scaling");
        Assert(Lighting.Keys.Distinct().Count()==Lighting.Keys.Count,"unique ids");
        Reject(()=>Lighting.Pack("#123456",9,new(){[255]="#aabbcc"}),"unknown LED");
        Reject(()=>Lighting.Pack("#123456",101,null),"brightness");
        Reject(()=>Lighting.Pack("red",100,null),"bad color");
        var off=Lighting.Pack("#ff4499",0,null);
        foreach(var p in off)for(int i=0;i<p[3];i++)Assert(p[5+i*12]==0&&p[6+i*12]==0&&p[7+i*12]==0,"blackout");
        Console.WriteLine($"PASS {pass} checks (memory board, faults, packet validation, decoding).");
        if(!args.Contains("--local"))return;
        Assert(Probe.IsTarget(),"current MSI machine");
        Assert(Power.List().Any(x=>x.Id==Power.Active()),"active power plan");
        var monitor=ScreenInfo.Get();
        Assert(monitor?.Model=="CMN176E" && monitor.Rates.Contains(monitor.Hz),"internal panel identification");
        Assert(monitor!.Route is "direct" or "hybrid" && !monitor.Adapter.Contains("Zako"),"CMN176E output is a physical adapter");
        string? ecRoute=Queries.Safe(RouteReceipt.ReadEcRoute);
        if(ecRoute!=null)Assert(ecRoute==monitor.Route,"Windows and GP76 firmware report the same display route");
        else Console.WriteLine("SKIP non-elevated MSI_Device unavailable. Run the hardware UI checks to verify both routes.");
        Assert(RouteReceipt.CurrentBoot()>=0,"Windows boot instance readable");
        Assert(ScreenInfo.Brightness() is >=0 and <=100,"screen brightness");
        foreach(int rate in monitor!.Rates)Assert(ScreenInfo.TestRate(rate),"CDS_TEST "+rate);
        Assert(monitor.Hz==ScreenInfo.Get()?.Hz,"display still unchanged");
        Assert(Battery.Info()?.Design is >0,"battery capacity");
        Assert(Lighting.Available(),"KLC interface");
        using var hub=new MonitorHub();
        Assert(!hub.Monitoring && !hub.Hardware.Connected && hub.Device==null,"tray startup stays lazy");
        var first=hub.Read();Thread.Sleep(1400);
        var second=JsonSerializer.SerializeToElement(hub.Read(),new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var gpu=second.GetProperty("gpu");var cpu=second.GetProperty("cpu");
        Assert(gpu.GetProperty("name").GetString()!.Contains("RTX 3070 Laptop"),"dGPU");
        Assert(gpu.GetProperty("temp").GetInt32() is >=1 and <=110,"GPU temperature");
        Assert(gpu.GetProperty("total").GetInt64() is >7600 and <=8192,"VRAM");
        Assert(cpu.GetProperty("load").GetInt32() is >=0 and <=100,"CPU");
        Assert(cpu.GetProperty("total").GetDouble() is >38 and <41,"RAM");
        foreach(var endpoint in new[]{"speaker","mic"})
            Assert(second.GetProperty("audio").GetProperty(endpoint).GetProperty("level").GetInt32() is >=0 and <=100,"audio "+endpoint);
        Assert(!second.GetProperty("connected").GetBoolean(),"no automatic privilege request");
        var device=hub.Device;
        hub.Pause();hub.Pause();
        Assert(!hub.Monitoring && hub.Panel==null && hub.Bright==null && hub.Device==device,"release sampling, retain static device");
        var resumed=JsonSerializer.SerializeToElement(hub.Read(true),new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert(hub.Monitoring && !hub.Hardware.Connected && hub.Panel?.Hz==monitor.Hz && hub.Bright!=null,"read after two pauses");
        Assert(resumed.GetProperty("gpu").GetProperty("name").GetString()!.Contains("3070"),"NVML can be reinitialized");
        if(args.Contains("--backup"))
        {
            var desk=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            using var zip=System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(desk,"MControl-v1.4.8-*.zip").First());
            var entry=zip.Entries.First(i=>i.FullName.Replace('\\','/')=="UserData-MControl/fan-curve-state.json");
            using var reader=new StreamReader(entry.Open());
            var actual=Curves.Load(reader.ReadToEnd());
            Assert(actual.Cpu.SequenceEqual(orig.Cpu)&&actual.Gpu.SequenceEqual(orig.Gpu),"actual legacy import");
        }
        Console.WriteLine($"PASS {pass} total including local, read-only checks.");
    }
    static void ValidateMux()
    {
        var stamp=DateTimeOffset.UtcNow;
        var receipt=new RouteReceipt(Guid.NewGuid(),568,stamp,"direct","hybrid","outbound",true);
        string id=receipt.Id.ToString("N");
        Assert(!receipt.CanReturn(568,stamp,id,"direct") && receipt.Verify(568,"hybrid","hybrid").Waiting,"MUX same boot blocked");
        Assert(receipt.Verify(569,"unknown",null).Waiting,"MUX waits for panel driver");
        Assert(receipt.Verify(569,"hybrid",null).Waiting && receipt.Verify(569,"direct",null).Waiting,"missing MSI access keeps pending result");
        Assert(receipt.RestartMatches(569,stamp.AddMinutes(1),id)&&!receipt.RestartMatches(568,stamp,id)&&
            !receipt.RestartMatches(569,stamp.AddMinutes(16),id)&&!receipt.RestartMatches(569,stamp,null),"verify restart token before asking for firmware access");
        var switched=receipt.Verify(569,"hybrid","hybrid");
        Assert(switched.VerifiedAt.HasValue,"cold boot result has timestamp");
        Assert(switched.ConfirmedOutbound(569,"hybrid")&&!switched.ConfirmedOutbound(570,"hybrid")&&
              !switched.ConfirmedOutbound(569,"direct"),"manual return must follow a verified hybrid boot");
        Assert(switched.ReportLine().Contains("开机复核通过")&&!receipt.ReportLine().Contains("复核通过"),"only verified boot gets success report");
        var stopped=receipt with {NotSent=true,Failure="preflight"};
        Assert(!stopped.Waiting && stopped.Verify(569,"hybrid","hybrid")==stopped,"no boot required when firmware not contacted");
        Assert(switched.Passed==true && switched.CanReturn(569,stamp.AddSeconds(74),id,"hybrid"),"MUX return allowed once for registered boot");
        foreach(var altered in new[]{switched with{Phase="single"},switched with{Accepted=false},switched with{Phase="return"},
            switched with{Passed=false},switched with{Source="hybrid"},switched with{Target="direct"},switched with{Ec=null},
            switched with{NotSent=true},switched with{Failure="unknown response"},
            switched with{Boot=569},switched with{Id=Guid.Empty},receipt.Verify(569,"direct","direct"),receipt.Verify(569,"hybrid","direct")})
            Assert(!altered.CanReturn(569,stamp.AddSeconds(73),id,"hybrid"),"invalid trip blocked");
        Assert(!switched.CanReturn(570,stamp,id,"hybrid") && !switched.CanReturn(569,stamp,id,"direct") &&
            !switched.CanReturn(569,stamp.AddMinutes(15),id,"hybrid") && !switched.CanReturn(569,stamp.AddSeconds(-1),id,"hybrid") &&
            !switched.CanReturn(569,stamp,null,"hybrid") && !switched.CanReturn(569,stamp,"123","hybrid"),"expired, mismatched or unregistered trip");
        var restored=new RouteReceipt(Guid.NewGuid(),569,stamp,"hybrid","direct","return",true).Verify(570,"direct","direct");
        Assert(restored.Passed==true && !restored.CanReturn(570,stamp,restored.Id.ToString("N"),"direct"),"no third reboot");
        var sent=new RouteReceipt(Guid.NewGuid(),569,stamp.AddMinutes(1),"hybrid","direct","return",TripStart:568);
        var failed=sent with {Failure="固件未确认显卡切换。未启动关机，请勿重复发送请求。"};
        Assert(failed.CanResumeWake(569,switched,sent,failed),"match interrupted 1.2.0 journal");
        Assert(!failed.CanResumeWake(570,switched,sent,failed) && !failed.CanResumeWake(569,switched,sent, sent) &&
               !failed.CanResumeWake(569,switched,sent with {Id=Guid.NewGuid()},failed),"same boot and receipt sequence required");
        foreach(var first in new[]{switched with{Passed=false},switched with{VerifiedAt=null},switched with{CheckedBoot=570},
                switched with{Boot=550},switched with{VerifiedAt=stamp.AddMinutes(2)},switched with{Id=failed.Id}})
            Assert(!failed.CanResumeWake(569,first,sent,failed),"verified first leg required");
        foreach(var bad in new[]{failed with{Failure=null},failed with{NotSent=true},failed with{Phase="outbound"},failed with{TripStart=null},
                failed with{CheckedBoot=570},failed with{Target="hybrid"},failed with{Accepted=true},failed with{Id=Guid.Empty},
                failed with{Source="direct"},failed with{Failure="timeout"},failed with{Request=1},failed with{Wake=2}})
            Assert(!bad.CanResumeWake(569,switched,bad with {Failure=null},bad),"only the stopped return can be resumed");
        var recovered=sent with{Accepted=true,Request=6,Wake=2,RecoveredAt=stamp.AddHours(1)};
        Assert(recovered.RestartMatches(570,stamp.AddMinutes(61),sent.Id.ToString("N")) &&
            !recovered.RestartMatches(570,stamp.AddMinutes(76),sent.Id.ToString("N")) &&
            !recovered.CanReturn(570,stamp.AddMinutes(61),sent.Id.ToString("N"),"hybrid") &&
            recovered.Passed==null && recovered.Waiting && recovered.ReportLine().Contains("未重复切换"),"recover token for verification only");
        foreach(int raw in new[]{-1,0,1,2,3,4,5,6,7,8,10,13,128,254,255,258})
        {
            var reg=new MuxRegisters(true,"hybrid",raw,0);
            Assert(reg.Acknowledged==(raw is 2 or 3 or 6 or 7) && reg.Idle==(raw==0) && !reg.Armed,"GP76 ACK mask "+raw);
        }
        foreach(int wake in new[]{0,2})
        {
            var fake=new MemoryMux{Data=new(true,"hybrid",6,wake)};
            var mux=new GraphicsSwitch(fake,()=>true,_=>{});
            Assert(mux.ResumeWake("direct").Armed && mux.Pending=="direct" && mux.Requested,"restore direct wake");
            Reject(()=>mux.ResumeWake("direct"),"cannot resume twice");
            Reject(()=>mux.Transition("hybrid","direct"),"recovery must never toggle");
            Assert(fake.Toggles==0 && fake.WakeRequests==(wake==2?0:1),"only fill missing S5 wake");
        }
        foreach(var initial in new MuxRegisters[]{new(false,"hybrid",6,0),new(true,"direct",6,0),new(true,"hybrid",6,1),
            new(true,"hybrid",0,0),new(true,"hybrid",1,0),new(true,"hybrid",2,0),new(true,"hybrid",7,0),new(true,"unknown",6,0)})
        {
            var fake=new MemoryMux{Data=initial};
            var mux=new GraphicsSwitch(fake,()=>true,_=>{});
            Reject(()=>mux.ResumeWake("direct"),"reject unknown recovery state");
            Assert(fake.Toggles==0 && fake.WakeRequests==0 && mux.Pending==null,"invalid return must do nothing");
        }
        foreach(int kind in Enumerable.Range(0,7))
        {
            var fake=new MemoryMux{Data=new(true,"hybrid",6,0),DropWake=kind==0,LoseAck=kind==1};
            bool ac=kind!=2;
            var mux=new GraphicsSwitch(fake,()=>ac,_=>{
                if(kind==3)fake.Data=fake.Data with {Request=0};
                if(kind==4)ac=false;
                if(kind==5)fake.Data=fake.Data with {Wake=2};
            });
            Reject(()=>mux.ResumeWake(kind==6?"hybrid":"direct"),"interrupted wake failure");
            Assert(fake.Toggles==0 && fake.WakeRequests==(kind is 0 or 1?1:0) && mux.Pending==null,"no shutdown after failed recovery");
        }
        foreach(var pair in new[]{("hybrid","direct"),("direct","hybrid")})
        {
            var fake=new MemoryMux{Data=new(true,pair.Item1,0,0)};
            var mux=new GraphicsSwitch(fake,()=>true,_=>{});
            Assert(mux.Transition(pair.Item1,pair.Item2).Wake==2 && mux.Pending==pair.Item2 && mux.Requested,"firmware confirms switch "+pair.Item2);
            Assert(fake.Data.Request==(pair.Item1=="hybrid"?6:2) && fake.Data.Armed,"firmware response by direction");
            Reject(()=>mux.Transition(pair.Item1,pair.Item2),"no repeat on same session");
            Assert(fake.Toggles==1 && fake.WakeRequests==1,"one toggle plus one S5 wake request");
        }
        foreach(var state in new MuxRegisters[]{new(false,"direct",0,0),new(true,"hybrid",0,0),new(true,"direct",0,2),
            new(true,"direct",1,0),new(true,"direct",2,0),new(true,"direct",4,0),new(true,"direct",6,0),new(true,"unknown",0,0)})
        {
            var fake=new MemoryMux{Data=state};
            var mux=new GraphicsSwitch(fake,()=>true,_=>{});
            Reject(()=>mux.Transition("direct","hybrid"),"bad MUX preflight");
            Assert(fake.Toggles==0 && fake.WakeRequests==0,"no write on unsupported MUX");
        }
        foreach(string invalid in new[]{"direct","igpu","0",""})
        {
            var fake=new MemoryMux();
            Reject(()=>new GraphicsSwitch(fake,()=>true,_=>{}).Transition("direct",invalid),"invalid MUX destination");
            Assert(fake.Toggles==0,"MUX no-op blocked");
        }
        foreach(int kind in Enumerable.Range(0,4))
        {
            var fake=new MemoryMux{DropAck=kind==0,DropWake=kind==1};
            var mux=new GraphicsSwitch(fake,()=>kind!=2,_=>{if(kind==3)fake.Data=fake.Data with {Current="hybrid"};});
            Reject(()=>mux.Transition("direct","hybrid"),"failed handshake must not authorize shutdown");
            Assert(mux.Pending==null && fake.Toggles==(kind<2?1:0) && fake.WakeRequests==(kind==1?1:0),"MUX failure stops at correct stage");
        }
    }
    static void ValidatePower()
    {
        const ulong start=0x0042864000DD8640UL;
        const ulong mask=0x00007FFF00007FFFUL;
        ulong register=start;
        int writes=0;
        var caps=new PackagePower(()=>register,(old,next)=>{
            Assert(old==register && ((old^next)&~mask)==0,"RAPL only touches watts");
            register=next;writes++;
        },3);
        foreach(int n in new[]{10,0,44,-1,200})Reject(()=>caps.Change(n),"Reject out-of-range RAPL");
        Assert(writes==0 && caps.Observe(start),"Valid RAPL entry");
        foreach(ulong val in new[]{0ul,start|1ul<<63,start&~0x8000ul,start&~(0x8000ul<<32),start&~mask})
            Assert(!PackagePower.Eligible(val,3),"RAPL lock & enabled");
        Assert(!PackagePower.Eligible(start,4),"RAPL unvalidated unit");
        caps.Change(35);
        Assert(Pawn.PackageLimits(register,3)==(35,45,false),"RAPL 35/45");
        caps.Change(45);
        Assert(Pawn.PackageLimits(register,3)==(45,60,false),"RAPL 45/60");
        caps.Change(null);Assert(register==start && caps.Cap==null,"Exact RAPL restore");
        caps.Change(35);register^=1UL<<22;var altered=register;
        Reject(()=>caps.Change(null),"RAPL external override");
        Assert(caps.Overridden && register==altered && caps.Cap==null,"RAPL external setting wins");
        var refused=new PackagePower(()=>start,(_,_)=>{},3);
        Reject(()=>refused.Change(35),"Silent RAPL rejection");
        int attempts=0,checks=0;
        int Busy(){attempts++;throw new TimeoutException();}
        int Confirmed(){checks++;return 80;}
        Assert(Embedded.Confirm(Busy,()=>true,Confirmed,80,()=>{})==80 && attempts==1 && checks==1,"EC timeout after write rechecks only");
        Reject(()=>Embedded.Confirm(Busy,()=>true,Confirmed,100,()=>{}),"EC read mismatch");
        Reject(()=>Embedded.Confirm(Busy,()=>true,Busy,100,()=>{}),"EC timeout on recheck");
        try{Embedded.Confirm(Busy,()=>false,Confirmed,80,()=>{});Assert(false,"EC timeout before write");}
        catch(TimeoutException){Assert(checks==2,"No retry on pre-write timeout");}
    }
}
