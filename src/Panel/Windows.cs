using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Leopard;

internal static class Power
{
    [DllImport("powrprof.dll")]static extern uint PowerGetActiveScheme(nint key,out nint active);
    [DllImport("powrprof.dll")]static extern uint PowerSetActiveScheme(nint key,ref Guid active);
    [DllImport("powrprof.dll")]static extern uint PowerEnumerate(nint key,nint scheme,nint group,int access,uint index,out Guid guid,ref uint len);
    [DllImport("powrprof.dll")]static extern uint PowerReadFriendlyName(nint key,ref Guid scheme,nint group,nint setting,[Out]byte[] buf,ref uint len);
    [DllImport("kernel32.dll")]static extern nint LocalFree(nint ptr);
    [DllImport("kernel32.dll")]static extern uint SetThreadExecutionState(uint flags);

    public record Plan(string Id,string Name);
    public static string? Active()
    {
        if(PowerGetActiveScheme(0,out var ptr)!=0)return null;
        try{return Marshal.PtrToStructure<Guid>(ptr).ToString();}finally{LocalFree(ptr);}
    }
    public static List<Plan> List()
    {
        var list=new List<Plan>();
        void Include(Guid guid)
        {
            string id=guid.ToString();
            if(list.Any(x=>x.Id==id))return;
            byte[] name=new byte[1024];uint size=(uint)name.Length;
            if(PowerReadFriendlyName(0,ref guid,0,0,name,ref size)==0 && size is >2 and <=1024)
                list.Add(new(id,Encoding.Unicode.GetString(name,0,(int)size).TrimEnd('\0')));
        }
        for(uint i=0;i<64;i++)
        {
            uint size=16;
            if(PowerEnumerate(0,0,0,16,i,out var guid,ref size)!=0)break;
            Include(guid);
        }
        // On this notebook PowerEnumerate hides the built-in high performance scheme as soon
        // as Balanced becomes active. Only include an installed, readable standard plan.
        Include(new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"));
        Include(new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"));
        if(Guid.TryParse(Active(),out var active))Include(active);
        return list;
    }
    public static void Set(string id)
    {
        if(!List().Any(p=>p.Id==id) || !Guid.TryParse(id,out var guid))throw new IOException("找不到此电源计划，请刷新。");
        uint status=PowerSetActiveScheme(0,ref guid);
        if(status==0)
            for(int attempt=0;attempt<6;attempt++)
            {
                if(Active()==id)return;
                Thread.Sleep(100);
            }
        throw new IOException($"系统未确认切换，代码 {status}。");
    }
    // This flag is thread-local and must always be changed on the UI thread.
    public static void KeepAwake(bool on)
    {
        if(SetThreadExecutionState(on?0x80000003u:0x80000000u)==0)throw new IOException("屏幕唤醒请求失败。");
    }
}

internal static class ScreenInfo
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Label;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }
    [StructLayout(LayoutKind.Explicit,CharSet=CharSet.Unicode,Size=220)]
    struct Mode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(72)] public uint Fields;
        [FieldOffset(84)] public int Orientation;
        [FieldOffset(168)] public int Bpp;
        [FieldOffset(172)] public int Width;
        [FieldOffset(176)] public int Height;
        [FieldOffset(180)] public int Flags;
        [FieldOffset(184)] public int Hz;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool EnumDisplayDevices(string? device,int index,ref Device info,int flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool EnumDisplaySettings(string device,int index,ref Mode mode);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int ChangeDisplaySettingsEx(string device,ref Mode mode,nint hwnd,uint flags,nint param);
    public record Panel(string Name,string Model,int Width,int Height,int Hz,int[] Rates,string Adapter,string Route);
    static Device NewDevice()=>new(){Size=Marshal.SizeOf<Device>()};
    public static Panel? Get()
    {
        for(int i=0;i<24;i++)
        {
            var d=NewDevice();
            if(!EnumDisplayDevices(null,i,ref d,0))break;
            if((d.Flags&1)==0 || d.Label.Contains("Zako",StringComparison.OrdinalIgnoreCase))continue;
            for(int j=0;j<12;j++)
            {
                var m=NewDevice();
                if(!EnumDisplayDevices(d.Name,j,ref m,0))break;
                if(!m.Id.Contains("CMN176E",StringComparison.OrdinalIgnoreCase) || (m.Flags&1)==0)continue;
                var current=new Mode{Size=220};
                if(!EnumDisplaySettings(d.Name,-1,ref current))continue;
                var rates=new SortedSet<int>();
                for(int k=0;k<1500;k++)
                {
                    var mode=new Mode{Size=220};
                    if(!EnumDisplaySettings(d.Name,k,ref mode))break;
                    if(mode.Width==current.Width && mode.Height==current.Height && mode.Bpp==current.Bpp &&
                       mode.Orientation==current.Orientation && mode.Hz>=48 && mode.Hz<=240 && (mode.Flags&2)==0)rates.Add(mode.Hz);
                }
                string route=d.Id.StartsWith(@"PCI\VEN_10DE&DEV_249D",StringComparison.OrdinalIgnoreCase)?"direct":
                    d.Id.StartsWith(@"PCI\VEN_8086&",StringComparison.OrdinalIgnoreCase)?"hybrid":"unknown";
                return new(d.Name,"CMN176E",current.Width,current.Height,current.Hz,rates.ToArray(),d.Label,route);
            }
        }
        return null;
    }
    public static bool TestRate(int hz)
    {
        var panel=Get();
        if(panel==null || !panel.Rates.Contains(hz))return false;
        var mode=new Mode{Size=220};
        if(!EnumDisplaySettings(panel.Name,-1,ref mode))return false;
        mode.Fields=0x00400000;mode.Hz=hz;
        return ChangeDisplaySettingsEx(panel.Name,ref mode,0,2,0)==0;
    }
    public static void SetRate(int hz)
    {
        var panel=Get()??throw new IOException("未找到 GP76 内置屏幕。");
        if(!panel.Rates.Contains(hz))throw new IOException("当前屏幕不支持此刷新率。");
        var mode=new Mode{Size=220};
        if(!EnumDisplaySettings(panel.Name,-1,ref mode))throw new IOException("无法确认当前分辨率。");
        mode.Fields=0x00400000;mode.Hz=hz;
        if(ChangeDisplaySettingsEx(panel.Name,ref mode,0,2,0)!=0 || ChangeDisplaySettingsEx(panel.Name,ref mode,0,0,0)!=0)
            throw new IOException("驱动拒绝该刷新率。");
        Thread.Sleep(250);
        if(Get()?.Hz!=hz)throw new IOException("驱动未确认新的刷新率。");
    }
    static bool IsPanel(ManagementObject o)=>o["Active"] is true &&
        o["InstanceName"]?.ToString()?.StartsWith(@"DISPLAY\CMN176E\",StringComparison.OrdinalIgnoreCase)==true;
    public static int? Brightness()=>Queries.Safe<int?>(()=>
    {
        using var q=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightness");
        using var displays=q.Get();
        foreach(ManagementObject o in displays)using(o)if(IsPanel(o))return Convert.ToInt32(o["CurrentBrightness"]);
        return null;
    });
    public static void SetBrightness(int level)
    {
        if(level<5||level>100)throw new IOException("亮度范围为 5% 至 100%。");
        using var q=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessMethods");
        using var displays=q.Get();
        foreach(ManagementObject o in displays)using(o)if(IsPanel(o))
        {
            using var args=o.GetMethodParameters("WmiSetBrightness");
            args["Timeout"]=0u;args["Brightness"]=(byte)level;
            // Some GP76 firmware exposes WmiSetBrightness as a void WMI method.
            // In that case InvokeMethod returns null even though the write has
            // succeeded. Only inspect ReturnValue when the provider returned it,
            // then use the brightness read-back below as the confirmation.
            using var result=o.InvokeMethod("WmiSetBrightness",args,null);
            if(result is not null && result["ReturnValue"] is not null &&
               Convert.ToInt32(result["ReturnValue"])!=0)break;
            for(int i=0;i<4;i++){Thread.Sleep(90);if(Brightness() is int value && Math.Abs(value-level)<=1)return;}
            throw new IOException("未能确认新亮度。");
        }
        throw new IOException("未找到可调节的内置屏幕。");
    }
}

internal static class Battery
{
    [StructLayout(LayoutKind.Sequential)]struct DeviceInterface{public int Size; public Guid Interface;public int Flags;public nint Reserved;}
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)]static extern nint SetupDiGetClassDevs(ref Guid cls,string? enumerator,nint parent,uint flags);
    [DllImport("setupapi.dll")]static extern bool SetupDiEnumDeviceInterfaces(nint set,nint device,ref Guid id,uint index,ref DeviceInterface info);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)]static extern bool SetupDiGetDeviceInterfaceDetail(nint set,ref DeviceInterface info,nint detail,uint bytes,out uint need,nint device);
    [DllImport("setupapi.dll")]static extern bool SetupDiDestroyDeviceInfoList(nint set);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern SafeFileHandle CreateFile(string file,uint access,int share,nint sa,int mode,int flags,nint template);
    [DllImport("kernel32.dll")]static extern bool DeviceIoControl(SafeFileHandle file,uint code,byte[] input,int len,[Out]byte[] result,int size,out int returned,nint ov);
    public record Health(int? Design,int? Full,int? Cycles);
    static int? Valid(uint capacity)=>capacity is >=1000 and <=200000?(int)capacity:null;
    public static Health? Info()
    {
        var id=new Guid("72631e54-78a4-11d0-bcf7-00aa00b7b32a");
        nint set=SetupDiGetClassDevs(ref id,null,0,0x12);
        if(set==-1)return null;
        try
        {
            for(uint i=0;i<12;i++)
            {
                var info=new DeviceInterface{Size=Marshal.SizeOf<DeviceInterface>()};
                if(!SetupDiEnumDeviceInterfaces(set,0,ref id,i,ref info))break;
                SetupDiGetDeviceInterfaceDetail(set,ref info,0,0,out var need,0);
                if(need<8||need>8192)continue;
                nint buf=Marshal.AllocHGlobal((int)need);
                try
                {
                    Marshal.WriteInt32(buf,8);
                    if(!SetupDiGetDeviceInterfaceDetail(set,ref info,buf,need,out _,0))continue;
                    string? path=Marshal.PtrToStringUni(buf+4);
                    if(path==null||!path.Contains("PNP0C0A",StringComparison.OrdinalIgnoreCase))continue;
                    using var h=CreateFile(path,0x80000000,3,0,3,0,0);
                    var tag=new byte[4];var data=new byte[36];var query=new byte[12];
                    if(h.IsInvalid || !DeviceIoControl(h,0x294040,new byte[4],4,tag,4,out int tagSize,0)||tagSize!=4)continue;
                    tag.CopyTo(query,0);
                    if(!DeviceIoControl(h,0x294044,query,12,data,36,out int n,0) || n<36 || (BitConverter.ToUInt32(data)&0x40000000)!=0)continue;
                    int cycles=BitConverter.ToInt32(data,32);
                    return new(Valid(BitConverter.ToUInt32(data,12)),Valid(BitConverter.ToUInt32(data,16)),cycles is >0 and <30000?cycles:null);
                }
                finally{Marshal.FreeHGlobal(buf);}
            }
        }
        finally{SetupDiDestroyDeviceInfoList(set);}
        return null;
    }
    public static object Read(Health? info)
    {
        var power=SystemInformation.PowerStatus;
        int? pc=power.BatteryLifePercent is >=0 and <=1 ? (int)Math.Round(power.BatteryLifePercent*100) : null;
        int? full=info?.Full??Queries.Safe<int?>(()=>Queries.First(@"root\wmi","BatteryFullChargedCapacity",o=>(int?)Convert.ToUInt32(o["FullChargedCapacity"])));
        var values=Queries.Safe(()=>Queries.First(@"root\wmi","BatteryStatus",o=>new{remaining=Convert.ToInt32(o["RemainingCapacity"]),
             voltage=Convert.ToDouble(o["Voltage"])/1000,charging=Convert.ToBoolean(o["Charging"]),discharging=Convert.ToBoolean(o["Discharging"]),
             charge=Convert.ToDouble(o["ChargeRate"]),discharge=Convert.ToDouble(o["DischargeRate"])}));
        double? watts=values==null?null:values.charging?values.charge/1000:values.discharging?-values.discharge/1000:0;
        return new {pc,online=power.PowerLineStatus==PowerLineStatus.Online,charging=values?.charging??power.BatteryChargeStatus.HasFlag(BatteryChargeStatus.Charging),
           remaining=values?.remaining,volts=values?.voltage,full,design=info?.Design,cycles=info?.Cycles,
           watts=watts is >-500 and <500?watts:null,seconds=power.BatteryLifeRemaining>0?(int?)power.BatteryLifeRemaining:null};
    }
}
