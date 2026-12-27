using Leopard;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;

// These opt-in, attended tests are excluded from both production executables and the normal test run.
// The only test modes are fixed transactions for this particular GP76. Each logs its own baseline.
internal static class DeviceTrial
{
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    static string path="";
    static void Log(string step,object? value=null)
    {
        string line=JsonSerializer.Serialize(new{at=DateTimeOffset.Now,step,value},Json);
        File.AppendAllText(path,line+Environment.NewLine);
        Console.WriteLine(line);
    }
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }
    public static int Run(string trial)
    {
        if(trial is not ("light" or "power" or "inspect" or "modes" or "fans" or "charge" or "boost" or "caps"))return 2;
        path=Path.Combine(AppContext.BaseDirectory,$"gp76-{trial}-{DateTime.Now:yyyyMMdd-HHmmss}.jsonl");
        try
        {
            Require(Probe.IsTarget(),"MSI GP76 hardware mismatch");
            Require(SystemInformation.PowerStatus.PowerLineStatus==PowerLineStatus.Online,"Requires AC power");
            Require(Session.Conflict()==null,"Other hardware controller running");
            using var mutex=new Mutex(false,@"Local\Leopard-GP76-control");
            bool held;
            try {held=mutex.WaitOne(0);}catch(AbandonedMutexException){held=true;}
            Require(held,"Disconnect existing hardware session first");
            try
            {
                Log("start",new{trial,plan=Power.Active(),panel=ScreenInfo.Get(),battery=Battery.Read(Battery.Info())});
                if(trial=="light")Light();
                else if(trial=="power")PowerTrial();
                else
                {
                    using var identity=WindowsIdentity.GetCurrent();
                    Require(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),"Start this hardware trial using normal UAC");
                    using var session=new Session();
                    HardwareTrial(session,trial);
                }
                Log("complete");return 0;
            }
            finally{mutex.ReleaseMutex();}
        }
        catch(Exception e){Log("error",e.ToString());return 1;}
    }
    static void Light()
    {
        Require(Lighting.Available(),"KLC device absent");
        // Only the specific off-state captured in the original profile is eligible for this test.
        var desk=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        using var zip=System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(desk,"MControl-v1.4.8-*.zip").Single());
        var item=zip.Entries.Single(i=>i.FullName.Replace('\\','/')=="UserData-MControl/lighting-known-state.json");
        Require(item.Length<65536,"Invalid backup size");
        using var stream=item.Open();
        using var doc=JsonDocument.Parse(stream);
        var root=doc.RootElement;
        Require(root.GetProperty("Key").GetString()?.EndsWith("GP76 Leopard 10UG")==true &&
            root.GetProperty("ActiveRequest").GetProperty("effect").GetString()=="off" &&
            root.GetProperty("LastRequest").GetProperty("effect").GetString()=="off","Last saved state not off");
        var saved=root.GetProperty("SavedRequest");
        string color=saved.GetProperty("color").GetString()!;
        Require(color=="#D23D1D" && saved.GetProperty("effect").GetString()=="steady","Unexpected last saved colour");
        Require(Preferences.Load().Light==null,"Newer lighting settings are present");
        Log("baseline-from-backup",new{active="off",color,at=root.GetProperty("UpdatedAtUtc").GetString()});
        try
        {
            Lighting.Apply(color,35,null);
            Log("steady-sent",new{color,scale=35,reports=4,commit=true});
            Thread.Sleep(3500);
        }
        finally
        {
            Lighting.Apply(color,0,null);
            Log("off-sent",new{reports=4,commit=true});
        }
        Thread.Sleep(500);Require(Lighting.Available(),"Lost device");
        Log("KLC-present");
    }
    static void PowerTrial()
    {
        string old=Power.Active()??throw new IOException("No active scheme");
        const string balanced="381b4222-f694-41f0-9685-ff5bb260df2e";
        Require(old=="8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c","Unexpected scheme");
        int? original=ScreenInfo.Brightness();Log("original",new{old,original});
        try
        {
            Power.Set(balanced);Thread.Sleep(2000);
            Log("balanced",Power.Active());Require(Power.Active()==balanced,"Plan did not stick");
        }
        finally
        {
            if(Power.Active()==balanced)Power.Set(old);
            Thread.Sleep(1200);
            Log("restored",new{active=Power.Active(),brightness=ScreenInfo.Brightness()});
            Require(Power.Active()==old,"Plan not restored");
        }
    }
    static void HardwareTrial(Session session,string trial)
    {
        JsonElement Step(string label,Request? change=null,int delay=0)
        {
            if(delay>0)Thread.Sleep(delay);
            var result=JsonSerializer.SerializeToElement(session.Dispatch(change??new("read")),Json).GetProperty("hw");
            Log(label,result);return result;
        }
        static Snapshot Snap(JsonElement val)=>val.GetProperty("snapshot").Deserialize<Snapshot>(Json)!;
        static int Limit(JsonElement val)=>val.GetProperty("limit").GetInt32();
        static void Safe(JsonElement reading)
        {
            var s=Snap(reading);
            Require(s.Layout && s.CpuTemp is >10 and <84 && s.GpuTemp is >10 and <80 && s.CpuRpm is >=0 && s.GpuRpm is >=0 &&
                reading.GetProperty("package").TryGetInt32(out var t) && t<91,"Temperature or controller guard");
            Require(SystemInformation.PowerStatus.PowerLineStatus==PowerLineStatus.Online,"AC disconnected");
            Require(Session.Conflict()==null,"Conflicting controller");
        }
        var first=Step("baseline");var orig=Snap(first);
        var fresh=Step("stable",delay:1300);
        Require(orig.Layout && Controller.Same(orig,Snap(fresh)),"Baseline changed");
        if(trial=="inspect")
        {
            ReadOemVariable();
            var route=Queries.First(@"root\wmi","MSI_Device",o=>o["Device"]);
            Log("MSI_Device:first",route);
            try
            {
                Log("windows-protection",Queries.First(@"root\cimv2\security\MicrosoftVolumeEncryption","Win32_EncryptableVolume WHERE DriveLetter='C:'",
                    o=>new {protection=o["ProtectionStatus"],conversion=o["ConversionStatus"]}));
            }
            catch(Exception ex){Log("windows-protection-unavailable",ex.Message);}
            Step("original-limit",new("readLimit"));return;
        }
        Safe(fresh);
        if(trial=="caps")
        {
            using var meter=new Pawn(true);
            var msr=meter.Cpu(0x610);
            var units=meter.Cpu(0x606);
            Log("original-cpu-limits",new{msr=msr.ToString("X16"),units=units.ToString("X16")});
            Require(fresh.GetProperty("canCap").GetBoolean() && fresh.GetProperty("pl1").GetInt32()==200 &&
                fresh.GetProperty("pl2").GetInt32()==200 && PackagePower.Processor(),"Not the measured RAPL baseline");
            foreach(int watt in new[]{35,45})
            {
                var target=PackagePower.Lower(msr,units,watt);
                try
                {
                    var result=Step($"set-{watt}",new("powerCap",Limit:watt),900);
                    Require(result.GetProperty("cap").GetInt32()==watt && meter.Cpu(0x610)==target,"Limit write or register mismatch");
                    for(int i=1;i<=3;i++)
                    {
                        Safe(Step($"confirm-{watt}-{i}",delay:1100));
                        Require(meter.Cpu(0x610)==target,"Limit changed unexpectedly");
                    }
                }
                finally
                {
                    if(meter.Cpu(0x610)==target)Step("reset-cap",new("restoreCap"),950);
                    Thread.Sleep(1000);
                    Log("cpu-limit-restore-read",meter.Cpu(0x610).ToString("X16"));
                    Require(meter.Cpu(0x610)==msr,"Full RAPL restore failed");
                }
            }
        }
        else if(trial=="charge")
        {
            var limit=Limit(Step("original-limit",new("readLimit")));
            Require(limit==100,"Unexpected starting charge limit");
            try
            {
                Require(Limit(Step("limit80",new("charge",Limit:80),1300))==80,"80% rejected");
                Require(Limit(Step("verify80",new("readLimit"),1700))==80,"80% did not stick");
            }
            finally
            {
                try { Step("restore-limit",new("charge",Limit:limit),1200); }
                catch(Exception e)
                {
                    Log("restore-check",e.Message);
                    var r=Limit(Step("reread-limit",new("readLimit"),1500));
                    if(r!=limit)Step("restore-original",new("charge",Limit:limit),1300);
                }
                Require(Limit(Step("verify-original",new("readLimit"),1800))==limit,"Original charge limit not confirmed");
            }
        }
        else
        {
            Require(Controller.Same(orig,MemoryBoard.Defaults())||Controller.Same(orig,MemoryBoard.ColdBoot()),"Unexpected original curves or BIOS mode");
            string[] modes=trial=="modes"?["balanced","eco","quiet","turbo"]:[trial];
            foreach(string mode in modes)
            {
                var before=Step("before-"+mode,delay:850);
                Require(Controller.Same(orig,Snap(before)),"Baseline lost");Safe(before);
                Request change=mode switch
                {
                    "fans"=>new("custom",Cpu:[40,50,60,70,78,86,92],Gpu:[40,53,61,69,77,85,93],CpuT:orig.CpuT),
                    "boost"=>new("boost"),
                    _=>new("profile",mode)
                };
                bool applied=false;
                try
                {
                    var result=Step(mode,change);applied=true;
                    Safe(result);
                    for(int i=1;i<=(mode is "fans" or "boost"?6:3);i++)
                    {
                        var next=Step(mode+"-"+i,delay:1100);Safe(next);
                        Require(Controller.Same(Snap(result),Snap(next)),"Firmware silently reset");
                    }
                }
                finally
                {
                    if(applied)Step("restore-"+mode,new(mode=="boost"?"stop":"undo"),850);
                    var restored=Step("verify-"+mode,delay:1700);
                    Require(Controller.Same(orig,Snap(restored)),"Restore mismatch");
                }
            }
        }
        var final=Step("final",delay:1400);
        Require(Controller.Same(orig,Snap(final)),"Final state changed");
    }

    // Only the MSI vendor's variable is inspected. No firmware-variable or SMI write code.
    [StructLayout(LayoutKind.Sequential)]struct Privilege {public uint Count,Low;public int High;public uint Attributes;}
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool OpenProcessToken(nint handle,uint access,out Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool LookupPrivilegeValue(string? system,string name,out long luid);
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool AdjustTokenPrivileges(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token,bool disable,ref Privilege privilege,int length,out Privilege old,out int done);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern uint GetFirmwareEnvironmentVariableEx(string name,string guid,[Out]byte[] buffer,uint length,out uint attrs);
    static void ReadOemVariable()
    {
        using var p=Process.GetCurrentProcess();
        if(!OpenProcessToken(p.Handle,40,out var token)) {Log("token-error",Marshal.GetLastWin32Error());return;}
        using(token)
        {
            if(!LookupPrivilegeValue(null,"SeSystemEnvironmentPrivilege",out var luid))return;
            var state=new Privilege{Count=1,Low=(uint)luid,High=(int)(luid>>32),Attributes=2};
            if(!AdjustTokenPrivileges(token,false,ref state,16,out var old,out _)|| Marshal.GetLastWin32Error()!=0)
            {Log("privilege-error",Marshal.GetLastWin32Error());return;}
            try
            {
                byte[] data=new byte[4096];
                uint size=GetFirmwareEnvironmentVariableEx("MsiDCVarData","{DD96BAAF-145E-4F56-B1CF-193256298E99}",data,(uint)data.Length,out uint attrs);
                int err=Marshal.GetLastWin32Error();
                Log("oem-variable-read-only",new{size,attrs,err=size==0?err:0,header=Convert.ToHexString(data.AsSpan(0,Math.Min(12,(int)size)))});
            }
            finally {if(old.Count!=0)AdjustTokenPrivileges(token,false,ref old,16,out _,out _);}
        }
    }
}
