using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Leopard;

internal sealed class Pawn : IDisposable
{
    private const string Lib = @"C:\Program Files\PawnIO\PawnIOLib.dll";
    [DllImport(Lib)] static extern int pawnio_open(out IntPtr handle);
    [DllImport(Lib)] static extern int pawnio_load(IntPtr handle, byte[] module, nuint size);
    [DllImport(Lib)] static extern int pawnio_execute(IntPtr handle, [MarshalAs(UnmanagedType.LPStr)]string action,
        ulong[] input, nuint size, [Out] ulong[] result, nuint count, out nuint written);
    [DllImport(Lib)] static extern int pawnio_close(IntPtr handle);
    private IntPtr handle;

    public Pawn(bool msr)
    {
        if(!File.Exists(Lib)) throw new IOException("未安装 PawnIO。");
        using var dll=File.OpenRead(Lib);
        if(Convert.ToHexString(SHA256.HashData(dll))!="D71F62627D66983BB9F5B1C269F27BCD8C1B8A46E794377A6330F84C198F4443")
            throw new IOException("PawnIO 版本已变化，需校验适配。");
        using var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream(msr?"IntelMSR.bin":"LpcACPIEC.bin")!;
        byte[] module=new byte[resource.Length]; resource.ReadExactly(module);
        Check(pawnio_open(out handle));
        try {Check(pawnio_load(handle,module,(nuint)module.Length));} catch {Dispose(); throw;}
    }
    static void Check(int hr)
    {
        if(hr<0) throw new IOException($"PawnIO 调用失败 (0x{hr:X8})");
    }
    private ulong Read(string action,uint field)
    {
        ulong[] buffer=new ulong[1];
        Check(pawnio_execute(handle,action,[field],1,buffer,1,out var count));
        if(count!=1) throw new IOException("传感器返回值缺失");
        return buffer[0];
    }
    public ulong Cpu(uint field) => field is 0x1a2 or 0x1b1 or 0x606 or 0x610 or 0x611 or 0x198 ? Read("ioctl_read_msr",field) : throw new InvalidOperationException();
    internal PackagePower? PowerSession(ulong units)
    {
        if(!PackagePower.Processor())return null;
        return new PackagePower(()=>Cpu(0x610),(expected,target)=>{
            if(Cpu(0x610)!=expected || (expected>>63)!=0 || ((expected^target)&~0x00007fff00007fffUL)!=0)
                throw new IOException("处理器功耗限制发生变化，已取消写入。");
            Check(pawnio_execute(handle,"ioctl_write_msr",[0x610,target],2,[],0,out _));
        },units);
    }
    internal static (double? Pl1,double? Pl2,bool Locked) PackageLimits(ulong value,ulong units)
    {
        double? Watts(ulong bits)
        {
            if((bits&0x8000)==0)return null;
            double limit=(bits&0x7fff)/(double)(1<<(int)(units&15));
            return limit is >=1 and <=250 ? Math.Round(limit,2) : null;
        }
        return (Watts(value),Watts(value>>32),(value>>63)!=0);
    }
    public byte In(byte port) => (byte)Read("ioctl_pio_read",port);
    public void Out(byte port,byte value)=>Check(pawnio_execute(handle,"ioctl_pio_write",[port,value],2,[],0,out _));
    public void Dispose() { if(handle!=IntPtr.Zero){pawnio_close(handle);handle=IntPtr.Zero;} }
}

internal sealed class Embedded : IDisposable
{
    readonly Mutex mutex=new(false,@"Global\Access_EC");
    readonly Pawn io=new(false);

    public T Locked<T>(Func<T> fn)
    {
        bool held;
        try {held=mutex.WaitOne(600);} catch(AbandonedMutexException){held=true;}
        if(!held) throw new TimeoutException("其他软件正在使用 EC，请稍后重试。");
        try{return fn();} finally{mutex.ReleaseMutex();}
    }

    // A pending kernel ACPI response is never drained by this client.
    void Wait(int bits,int target)
    {
        long t=Stopwatch.GetTimestamp();
        int n=0;
        while((io.In(0x66)&bits)!=target)
        {
            if(Stopwatch.GetElapsedTime(t).TotalMilliseconds>120) throw new TimeoutException($"EC 忙 ({bits}/{target})，未继续访问。");
            if(++n>18)Thread.Sleep(1);
        }
    }
    private byte Read(byte addr)
    {
        Wait(3,0); io.Out(0x66,0x80);
        Wait(3,0); io.Out(0x62,addr);
        Wait(1,1); return io.In(0x62);
    }
    public static int? DecodeLimit(int v)=>v is 188 or 208 or 228 ? v&127 : null;
    // Charge control is absent from the WMI blocks on this board. Never poll these ports.
    // Only an explicit request with two matching readings can reach the single-byte write.
    public int Charge(int? desired,int? expected=null)
    {
        bool sent=false;
        int Transaction()=>Locked(()=>{
            if(desired is not (null or 60 or 80 or 100)) throw new InvalidOperationException("充电阈值超出范围。");
            if(Read(0xa0)!='1' || Read(0xa1)!='7' || Read(0xa2)!='K' || Read(0xa3)!='2')
                throw new IOException("控制器校验失败。");
            int raw=Read(0xef);
            if(raw!=Read(0xef) || DecodeLimit(raw) is not int limit)
                throw new IOException("固件未返回可确认的充电档位，已锁定调节。");
            if(desired==null)return limit;
            if(expected!=limit)throw new IOException("充电档位已变化，请重新读取后再设置。");
            if(desired==limit)return limit;
            Wait(3,0); io.Out(0x66,0x81);
            Wait(3,0); io.Out(0x62,0xef);
            Wait(3,0); io.Out(0x62,(byte)(desired.Value|128));
            sent=true;
            Wait(3,0); Thread.Sleep(220);
            if(DecodeLimit(Read(0xef))!=desired || DecodeLimit(Read(0xef))!=desired)
                throw new IOException("未确认新的充电上限，请重新读取。");
            return desired.Value;
        });
        return Confirm(Transaction,()=>sent,()=>Charge(null),desired,()=>Thread.Sleep(1300));
    }
    // Some firmware acknowledges the limit, then briefly stalls the read that verifies it.
    // Release the EC mutex before the delay. Never repeat a write or consume a pending byte.
    internal static int Confirm(Func<int> change,Func<bool> sent,Func<int> recheck,int? desired,Action pause)
    {
        try{return change();}
        catch(Exception e) when (desired.HasValue && sent() && e is TimeoutException or IOException)
        {
            pause();
            int actual;
            try{actual=recheck();}
            catch(Exception fault) when (fault is IOException or TimeoutException)
            {throw new IOException("已发送充电设置，暂时无法确认。请稍后读取上限。",fault);}
            if(actual==desired)return actual;
            throw new IOException($"上限未改为 {desired}%，复核结果为 {actual}%。请重新读取。",e);
        }
    }
    public void Dispose(){io.Dispose();mutex.Dispose();}
}
