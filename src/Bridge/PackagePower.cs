using Microsoft.Win32;
namespace Leopard;

// PL1/PL2 only. Enable, clamp, time windows, reserved bits and the lock bit are never changed.
internal sealed class PackagePower(Func<ulong> read,Action<ulong,ulong> replace,ulong units)
{
    const ulong Fields=0x00007fff00007fffUL;
    private ulong? original,applied;
    public int? Cap {get;private set;}
    public bool Overridden {get;private set;}
    internal static bool Processor()
    {
        using var key=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return Probe.IsTarget() &&
            key?.GetValue("VendorIdentifier")?.ToString()=="GenuineIntel" &&
            key.GetValue("ProcessorNameString")?.ToString()?.Contains("i7-10870H",StringComparison.Ordinal)==true &&
            key.GetValue("Identifier")?.ToString()?.StartsWith("Intel64 Family 6 Model 165 ",StringComparison.Ordinal)==true;
    }
    public static bool Eligible(ulong before,ulong units)
    {
        var (a,b,locked)=Pawn.PackageLimits(before,units);
        return !locked && (units&15)==3 && a is >=45 and <=200 && b is >=60 and <=200 && b>=a;
    }
    public static ulong Lower(ulong before,ulong units,int level)
    {
        if(!Eligible(before,units) || level is not (35 or 45))throw new InvalidOperationException("CPU 功耗限制不满足本机降功耗条件。");
        uint spike=level==35?45u:60u;
        return (before&~Fields)|((ulong)level<<3)|((ulong)spike<<35);
    }
    public bool Observe(ulong now)
    {
        if(applied is ulong last && now!=last)
        {
            // A firmware or third-party update wins. Never replay an obsolete baseline over it.
            original=applied=null;Cap=null;Overridden=true;
        }
        return !Overridden && Eligible(original??now,units);
    }
    public void Change(int? level)
    {
        var before=read();
        if(!Observe(before))throw new IOException("CPU 上限已锁定、被其他程序修改或超出支持范围。请重新连接助手。");
        if(level==null && original==null)throw new InvalidOperationException("当前没有需要还原的 CPU 功耗限制。");
        ulong start=original??before;
        ulong next=level.HasValue?Lower(start,units,level.Value):start;
        if(next!=before)
        {
            if(read()!=before)throw new IOException("CPU 上限发生变化，已取消。");
            try
            {
                replace(before,next);
                Thread.Sleep(120);
                if(read()!=next)throw new IOException("CPU 未保留新的功耗限制。");
                Thread.Sleep(180);
                if(read()!=next)throw new IOException("CPU 功耗限制被固件调整。");
            }
            catch(Exception e)
            {
                ulong current=read();
                if(current==next)replace(next,before);
                if(!Observe(read()) || read()!=before)
                    throw new IOException("功耗限制读回异常，未覆盖其他程序的设置。请检查当前读数。",e);
                throw new IOException("CPU 功耗限制未应用，已核对原值。"+e.Message,e);
            }
        }
        if(level==null || next==start){original=applied=null;Cap=null;return;}
        original=start;applied=next;Cap=level;
    }
}
