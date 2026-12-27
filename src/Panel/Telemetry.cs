using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Leopard;

internal static class Queries
{
    public static T? Safe<T>(Func<T> func,T? fallback=default)
    {
        try {return func();}catch{return fallback;}
    }
    public static T? First<T>(string ns,string name,Func<ManagementObject,T> read)
    {
        using var search=new ManagementObjectSearcher(ns,"SELECT * FROM "+name);
        search.Options.Timeout=TimeSpan.FromSeconds(3);
        using var results=search.Get();
        foreach(ManagementObject o in results)using(o){return read(o);}
        return default;
    }
    // Some Windows accounts can read MSI_System without the privileged helper.
    // A denied read is an unknown profile, never an assumed BIOS default.
    public static string? ReadProfile()
    {
        using var key=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        if(key?.GetValue("SystemProductName") as string!="GP76 Leopard 10UG" ||
           key.GetValue("BaseBoardProduct") as string!="MS-17K2" || key.GetValue("BIOSVersion") as string!="E17K2IMS.30F")return null;
        using var q=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM MSI_System");
        q.Options.Timeout=TimeSpan.FromSeconds(3);
        using var rows=q.Get();
        var data=new Dictionary<int,int>();
        foreach(ManagementObject row in rows)using(row)
            if(row["Active"] is true && int.TryParse(row["InstanceName"]?.ToString()?.Split('_').Last(),out int i) && row["System"]!=null)
                data.Add(i,Convert.ToInt32(row["System"]));
        if(data.Count!=21 || data[1]!=2 || data[19]!=226 || data[9] is not (13 or 29 or 141))return null;
        var profile=PerformanceProfile.Decode(data[7],data[9]);
        return profile=="unknown"?null:profile;
    }
    public static object Machine()
    {
        using var key=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        using var cpu=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        string model=key?.GetValue("SystemProductName")?.ToString()??"";
        string board=key?.GetValue("BaseBoardProduct")?.ToString()??"";
        var disks=new List<object>();
        var memory=new List<object>();
        Safe(()=>{
            using var dq=new ManagementObjectSearcher("SELECT Model,Size FROM Win32_DiskDrive WHERE InterfaceType <> 'USB'");
            using var data=dq.Get();
            foreach(ManagementObject disk in data) using(disk)disks.Add(new{model=disk["Model"],size=Math.Round(Convert.ToDouble(disk["Size"])/1e9)});
            using var mq=new ManagementObjectSearcher("SELECT Capacity,ConfiguredClockSpeed,Manufacturer FROM Win32_PhysicalMemory");
            using var ram=mq.Get();
            foreach(ManagementObject m in ram)using(m)memory.Add(new{gb=Convert.ToInt64(m["Capacity"])>>30,mhz=m["ConfiguredClockSpeed"],brand=m["Manufacturer"]});
            return true;
        });
        return new {model,board,bios=key?.GetValue("BIOSVersion"),target=board=="MS-17K2" && model=="GP76 Leopard 10UG",
            os=Safe(()=>First(@"root\cimv2","Win32_OperatingSystem",o=>o["Caption"]?.ToString()))??"Windows",
            build=Environment.OSVersion.Version.Build,cpu=cpu?.GetValue("ProcessorNameString")?.ToString()?.Trim(),
            threads=Environment.ProcessorCount,disks,memory,keyboard=Lighting.Available(),driver=File.Exists(@"C:\Program Files\PawnIO\PawnIOLib.dll")};
    }
}

internal sealed class CpuMonitor : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Memory { public uint Size,Load;public ulong Total,Free,TotalFile,FreeFile,TotalVirtual,FreeVirtual,FreeEx; }
    [StructLayout(LayoutKind.Sequential)] struct Fmt { public uint Code;public double Value; }
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Memory info);
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhOpenQuery(string? source,nint user,out nint query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhAddEnglishCounter(nint query,string path,nint user,out nint counter);
    [DllImport("pdh.dll")]static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")]static extern uint PdhGetFormattedCounterValue(nint counter,uint flags,out uint type,out Fmt val);
    [DllImport("pdh.dll")]static extern uint PdhCloseQuery(nint query);
    ulong idle,total;
    nint query,perf,utility;
    public CpuMonitor()
    {
        if(PdhOpenQuery(null,0,out query)==0)
        {
            PdhAddEnglishCounter(query,@"\Processor Information(_Total)\% Processor Performance",0,out perf);
            PdhAddEnglishCounter(query,@"\Processor Information(_Total)\% Processor Utility",0,out utility);
            PdhCollectQueryData(query);
        }
        GetSystemTimes(out idle,out var k,out var u);total=k+u;
    }
    static double? Counter(nint h)=>h!=0 && PdhGetFormattedCounterValue(h,0x8200,out _,out var f)==0 && f.Code<=1 && double.IsFinite(f.Value) ? f.Value : null;
    public object Read()
    {
        if(query!=0)PdhCollectQueryData(query);
        var speed=Counter(perf);
        double? util=Counter(utility);
        if(GetSystemTimes(out var i,out var k,out var u) && k+u>total)
        {
            util??=100*(1-(i-idle)/(double)(k+u-total));idle=i;total=k+u;
        }
        var ram=new Memory {Size=(uint)Marshal.SizeOf<Memory>()};
        bool ok=GlobalMemoryStatusEx(ref ram);
        return new {load=util.HasValue?(int?)Math.Clamp((int)Math.Round(util.Value),0,100):null,
            ghz=speed is >0 and <240 ? (double?)Math.Round(speed.Value*0.022,2):null,
            used=ok?(double?)Math.Round((ram.Total-ram.Free)/1073741824d,2):null,
            total=ok?(double?)Math.Round(ram.Total/1073741824d,2):null,
            mem=ok?(int?)ram.Load:null,uptime=(int)(Environment.TickCount64/1000)};
    }
    public void Dispose()
    {
        if(query!=0)PdhCloseQuery(query);
        query=perf=utility=0;
    }
}

internal sealed class Nvidia : IDisposable
{
    const string Lib=@"C:\Windows\System32\nvml.dll";
    [StructLayout(LayoutKind.Sequential)]struct GpuUse {public uint Core,Memory;}
    [StructLayout(LayoutKind.Sequential)]struct Mem {public ulong Total,Free,Used;}
    [DllImport(Lib)]static extern int nvmlInit_v2();
    [DllImport(Lib)]static extern int nvmlShutdown();
    [DllImport(Lib)]static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Lib)]static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out nint dev);
    [DllImport(Lib)]static extern int nvmlDeviceGetName(nint dev,StringBuilder sb,int length);
    [DllImport(Lib)]static extern int nvmlSystemGetDriverVersion(StringBuilder sb,int length);
    [DllImport(Lib)]static extern int nvmlDeviceGetTemperature(nint dev,int type,out int value);
    [DllImport(Lib)]static extern int nvmlDeviceGetUtilizationRates(nint dev,out GpuUse util);
    [DllImport(Lib)]static extern int nvmlDeviceGetMemoryInfo(nint dev,out Mem mem);
    [DllImport(Lib)]static extern int nvmlDeviceGetPowerUsage(nint dev,out uint value);
    [DllImport(Lib)]static extern int nvmlDeviceGetPowerManagementLimit(nint dev,out uint value);
    [DllImport(Lib)]static extern int nvmlDeviceGetEnforcedPowerLimit(nint dev,out uint value);
    [DllImport(Lib)]static extern int nvmlDeviceGetClockInfo(nint dev,int type,out uint value);
    [DllImport(Lib)]static extern int nvmlDeviceGetPerformanceState(nint dev,out int state);
    [DllImport(Lib)]static extern int nvmlDeviceGetDisplayActive(nint dev,out int value);
    nint device;
    bool ready;
    string? name,driver;
    long nextInit;
    void Init()
    {
        if(ready || Environment.TickCount64<nextInit)return;
        nextInit=Environment.TickCount64+30000;
        if(nvmlInit_v2()!=0)return;
        ready=true;
        if(nvmlDeviceGetCount_v2(out uint count)!=0)return;
        var b=new StringBuilder(128);
        if(nvmlSystemGetDriverVersion(b,128)==0) driver=b.ToString();
        for(uint x=0;x<count;x++)
        {
            if(nvmlDeviceGetHandleByIndex_v2(x,out var h)!=0 || nvmlDeviceGetName(h,b,128)!=0)continue;
            if(device==0 || b.ToString().Contains("RTX 3070 Laptop")){device=h;name=b.ToString();}
            if(name?.Contains("RTX 3070 Laptop")==true)break;
        }
    }
    public object? Read()
    {
        try
        {
            Init();
            if(device==0){Dispose();return null;}
            var d=device;
            bool hasMem=nvmlDeviceGetMemoryInfo(d,out var m)==0;
            int? temp=nvmlDeviceGetTemperature(d,0,out int t)==0?t:null;
            int? util=nvmlDeviceGetUtilizationRates(d,out var u)==0?(int)u.Core:null;
            if(!hasMem && temp==null && util==null){Dispose();return null;}
            return new{name,driver,load=util,temp,
                watts=nvmlDeviceGetPowerUsage(d,out var w)==0?(double?)Math.Round(w/1000d,1):null,
                maxWatts=(nvmlDeviceGetEnforcedPowerLimit(d,out var p)==0 || nvmlDeviceGetPowerManagementLimit(d,out p)==0)?(double?)Math.Round(p/1000d,1):null,
                clock=nvmlDeviceGetClockInfo(d,0,out var c)==0?(int?)c:null,memClock=nvmlDeviceGetClockInfo(d,2,out var v)==0?(int?)v:null,
                state=nvmlDeviceGetPerformanceState(d,out int state)==0?"P"+state:null,
                active=nvmlDeviceGetDisplayActive(d,out var a)==0?(bool?)(a==1):null,
                used=hasMem?(long?)(m.Used/1048576):null,total=hasMem?(long?)(m.Total/1048576):null};
        }
        catch {Dispose();return null;}
    }
    public void Dispose(){if(ready)nvmlShutdown();ready=false;device=0;}
}

internal sealed class NetSpeed
{
    long at,rx,tx;
    public object? Read()
    {
        try
        {
            long r=0,t=0;
            foreach(var link in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if(link.OperationalStatus!=System.Net.NetworkInformation.OperationalStatus.Up || link.NetworkInterfaceType is not
                    (System.Net.NetworkInformation.NetworkInterfaceType.Ethernet or System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211))continue;
                var s=link.GetIPStatistics();r+=s.BytesReceived;t+=s.BytesSent;
            }
            long now=Stopwatch.GetTimestamp(); var elapsed=Stopwatch.GetElapsedTime(at,now).TotalSeconds;
            object? value=at>0 && elapsed>0 && r>=rx && t>=tx?new {down=Math.Round((r-rx)/elapsed),up=Math.Round((t-tx)/elapsed)}:null;
            rx=r;tx=t;at=now;return value;
        }catch{return null;}
    }
}
