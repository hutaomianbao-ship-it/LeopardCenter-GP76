using System.Management;
using System.Runtime.InteropServices;

namespace Leopard;

internal interface IMuxBoard
{
    MuxRegisters ReadSwitch();
    void RequestToggle();
    void EnableWake(MuxRegisters expected);
}

internal sealed record MuxRegisters(bool Supported,string Current,int Request,int Wake)
{
    private bool Known=>Supported && Current is "direct" or "hybrid";
    public bool Idle=>Known && Request==0 && Wake==0;
    // MSI_System[4] bit 1 acknowledges a toggle. Bit 2 was set on the return leg
    // of the GP76 (0x06). Unknown high bits are never treated as permission to write.
    private bool Confirmed=>Known && Request is >=0 and <=7 && (Request&2)==2;
    public bool Acknowledged=>Confirmed && Wake==0;
    public bool Armed=>Confirmed && Wake==2;
    public bool ReturnPending=>Supported && Current=="hybrid" && Request==6 && Wake is 0 or 2;
}

// The local GP76 firmware implements a *toggle*, not separate select-Intel and select-NVIDIA
// commands. The EC and the OS must agree on the source. No retries of a toggle are allowed.
internal sealed class GraphicsSwitch(IMuxBoard board,Func<bool> connected,Action<int> wait)
{
    [StructLayout(LayoutKind.Sequential)]struct PowerStatus
    {
        public byte Online,Flags,Percent,Reserved;
        public int FullSeconds,Remaining;
    }
    [DllImport("kernel32.dll")]static extern bool GetSystemPowerStatus(out PowerStatus status);
    public static bool ReadyPower()=>GetSystemPowerStatus(out var s) && s.Online==1 && s.Percent is >=20 and <=100 && (s.Flags&128)==0;
    public static bool? SystemEncrypted()
    {
        try
        {
            string? drive=Path.GetPathRoot(Environment.SystemDirectory)?[..2];
            if(drive?.Length!=2 || drive[1]!=':'||!char.IsAsciiLetter(drive[0]))return null;
            using var q=new ManagementObjectSearcher(@"root\cimv2\security\MicrosoftVolumeEncryption",
                $"SELECT ProtectionStatus,ConversionStatus FROM Win32_EncryptableVolume WHERE DriveLetter='{drive}'");
            q.Options.Timeout=TimeSpan.FromSeconds(3);
            using var list=q.Get();
            foreach(ManagementObject item in list)using(item)
                if(item["ProtectionStatus"]!=null && item["ConversionStatus"]!=null)
                    return Convert.ToInt32(item["ProtectionStatus"])!=0 || Convert.ToInt32(item["ConversionStatus"])!=0;
        }
        catch{}
        return null;
    }

    public string? Pending {get;private set;}
    public bool Requested {get;private set;}
    public MuxRegisters Transition(string? source,string? destination)
    {
        if(Requested)throw new InvalidOperationException("已向固件发送过请求。请完成冷启动并核对内屏输出。");
        if((source,destination) is not (("direct","hybrid") or ("hybrid","direct")))
            throw new InvalidOperationException("只支持在已识别的独显直连和混合输出之间切换。");
        if(!connected())throw new IOException("显卡切换需要连接交流电源且电量至少 20%。");
        var initial=board.ReadSwitch();
        if(!initial.Idle || source!=initial.Current)
            throw new IOException("内屏与固件状态不一致或存在待处理请求。请勿重复切换。");
        wait(250);
        if(board.ReadSwitch()!=initial || !connected())throw new IOException("状态已改变，请重新检查。");
        Requested=true;
        board.RequestToggle();
        wait(2000);
        var reply=board.ReadSwitch();
        if(!reply.Acknowledged || reply.Current!=source)throw new IOException("固件未确认显卡切换。未启动关机，请勿重复发送请求。");
        return FinishWake(reply,destination!);
    }

    // Complete only an already acknowledged hybrid -> direct request. This entry
    // point cannot start a new toggle, even if the firmware resets in the meantime.
    public MuxRegisters ResumeWake(string? destination)
    {
        if(Requested || destination!="direct" || !connected())
            throw new IOException("请检查电源和待完成的独显直连请求。");
        var before=board.ReadSwitch();
        if(!before.ReturnPending)throw new IOException("未找到待完成的独显直连请求。");
        wait(250);
        if(board.ReadSwitch()!=before || !connected())throw new IOException("回程状态已改变，已暂停操作。");
        Requested=true;
        return FinishWake(before,destination);
    }
    private MuxRegisters FinishWake(MuxRegisters reply,string destination)
    {
        if(!connected())throw new IOException("电源状态已改变，已暂停上电设置。请勿重复切换。");
        if(reply.Acknowledged)board.EnableWake(reply);
        var armed=board.ReadSwitch();
        if(!armed.Armed || armed!=(reply with {Wake=2}) || !connected())
            throw new IOException("固件已响应，未能确认自动上电设置。请勿重复切换，请手动完整关机再开机。");
        Pending=destination;
        return armed;
    }
}
