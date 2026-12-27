using System.Diagnostics;
using System.Management;
using System.Text;

namespace Leopard;

internal record Snapshot(string Firmware, int CpuTemp, int GpuTemp, int CpuRpm, int GpuRpm, int CpuDuty, int GpuDuty,
    int Shift, int Fan, int[] CpuT, int[] GpuT, int[] Cpu, int[] Gpu)
{
    public static int Rpm(int raw)
    {
        if (raw==0) return 0;
        int rpm=(int)Math.Round(480000d/raw);
        return rpm is >=150 and <=8500 ? rpm : -1;
    }
    public string Profile=>PerformanceProfile.Decode(Shift,Fan);
    public bool Layout => Firmware=="17K2EMS1.104" && Shift is 0x80 or 0xc0 or 0xc1 or 0xc2 or 0xc4
        && Fan is 13 or 29 or 141 && CpuTemp is >0 and <115 && GpuTemp is >=0 and <115
        && CurveRules.Recognized(CpuT) && GpuT.SequenceEqual(CurveRules.GpuT)
        && Cpu.Length==7 && Gpu.Length==7 && Cpu.Concat(Gpu).All(x=>x is >=0 and <=150);
}

internal interface IBoard
{
    Snapshot Read();
    void Set(string block,int index,int value);
}
internal sealed class Board : IBoard, IMuxBoard
{
    static Dictionary<int,int> Get(string name)
    {
        using var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM MSI_"+name);
        query.Options.Timeout=TimeSpan.FromSeconds(4);
        using var list=query.Get();
        var table=new Dictionary<int,int>();
        foreach(ManagementObject o in list) using(o)
        {
            if(o["Active"] is false || !int.TryParse(o["InstanceName"]?.ToString()?.Split('_').Last(),out int index)) continue;
            table.Add(index,Convert.ToInt32(o[name]));
        }
        return table;
    }
    static int[] Row(string name,int size)
    {
        var data=Get(name);
        if(data.Count!=size)throw new IOException($"MSI_{name} 数据长度不匹配，已暂停控制。");
        return Enumerable.Range(0,size).Select(x=>data[x]).ToArray();
    }
    public string Firmware {get;}
    public int? Design {get;}
    public Board()
    {
        if(!Probe.IsTarget()) throw new InvalidOperationException("仅适配 GP76 Leopard 10UG / MS-17K2。");
        Firmware=Encoding.ASCII.GetString(Row("Software",34)[6..18].Select(x=>(byte)x).ToArray());
        try { int design=Get("Master_Battery")[1]&0xffff; if(design is >15000 and <65535) Design=design; }catch{}
    }
    public Snapshot Read()
    {
        var cpu=Row("CPU",19); var gpu=Row("VGA",18);
        var sys=Row("System",21); var ap=Row("AP",8);
        if(cpu[0]!=13 || sys[1]!=2 || sys[19]!=226 || ap[1]!=20) throw new IOException("固件数据格式变化。");
        return new(Firmware,cpu[1],gpu[1],Snapshot.Rpm(ap[2]+256*ap[3]),Snapshot.Rpm(ap[4]+256*ap[5]),
          cpu[2],gpu[2],sys[7],sys[9],cpu[4..11],gpu[4..11],cpu[11..18],gpu[11..18]);
    }
    public void Set(string block,int index,int value)
    {
        if(Firmware!="17K2EMS1.104" || !((block=="System" && ((index==7 && value is 0x80 or 0xc0 or 0xc1 or 0xc2 or 0xc4)
            ||(index==9 && value is 13 or 29 or 141))) || (block is "CPU" or "VGA" && index is >=11 and <=17 && value is >=0 and <=150)))
            throw new InvalidOperationException("操作超出本机控制范围。");
        Put(block,index,value);
    }
    public MuxRegisters ReadSwitch()
    {
        var device=Row("Device",4);var sys=Row("System",21);
        if(device[0] is <0 or >255 || device[1] is <0 or >255 || sys[4] is <0 or >255 || sys[2] is <0 or >255)
            throw new IOException("显卡切换数据无效。");
        return new((device[1]&64)!=0,(device[0]&64)!=0?"direct":"hybrid",sys[4],sys[2]);
    }
    public void RequestToggle()
    {
        if(Firmware!="17K2EMS1.104" || !ReadSwitch().Idle)throw new IOException("显卡切换请求已改变。");
        Put("System",4,1);
    }
    public void EnableWake(MuxRegisters expected)
    {
        if(Firmware!="17K2EMS1.104" || !expected.Acknowledged || ReadSwitch()!=expected)
            throw new IOException("没有相符的显卡切换确认，未设置开机请求。");
        Put("System",2,2);
    }
    private static void Put(string block,int index,int value)
    {
        using var q=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM MSI_"+block);
        q.Options.Timeout=TimeSpan.FromSeconds(4);
        using var list=q.Get();
        foreach(ManagementObject o in list) using(o)
        {
            if(o["Active"] is false || o["InstanceName"]?.ToString()?.Split('_').Last()!=index.ToString())continue;
            o[block]=checked((byte)value);
            o.Put(new PutOptions {Type=PutType.UpdateOnly,Timeout=TimeSpan.FromSeconds(3)});
            return;
        }
        throw new IOException("此控制项不可用。");
    }
}

// Only the verified WMI data slots are writable. Changes are staged in automatic fan mode.
// A fresh snapshot verifies both channels before selecting advanced mode.
internal sealed class Controller(IBoard board)
{
    public Snapshot? Undo {get;private set;}
    public Snapshot? BeforeBoost {get;private set;}
    public static (int Shift,int Fan) Modes(string p)=>p switch
    {
        "bios" => (0x80,13), "eco" => (0xc2,13), "quiet"=>(0xc1,29), "balanced"=>(0xc1,13), "turbo"=>(0xc4,13),
        _=>throw new InvalidOperationException("未识别的性能模式")
    };
    public static void Validate(int[]? row)=>CurveRules.Validate(row);
    static bool SameCurve(Snapshot a, Snapshot b)=>a.Cpu.SequenceEqual(b.Cpu) && a.Gpu.SequenceEqual(b.Gpu);
    static bool SameGrid(Snapshot a,Snapshot b)=>a.CpuT.SequenceEqual(b.CpuT)&&a.GpuT.SequenceEqual(b.GpuT);
    public static bool Same(Snapshot a, Snapshot b)=>SameGrid(a,b)&&SameCurve(a,b) && a.Fan==b.Fan && a.Shift==b.Shift;
    void Stage(Snapshot from, Snapshot to, bool curve)
    {
        if(!from.Layout || !SameGrid(from,to))throw new IOException("温区变化，已停止应用原曲线。");
        bool changed=curve && !SameCurve(from,to);
        if(changed && from.Fan!=13)
        {
            board.Set("System",9,13);
            if(board.Read().Fan!=13)throw new IOException("自动模式未通过读回校验。");
        }
        if(from.Shift!=to.Shift)board.Set("System",7,to.Shift);
        if(changed)
        {
            var cur=board.Read();
            if(cur.Fan!=13||!cur.Layout||!SameGrid(cur,to))throw new IOException("风扇模式或温区发生了变化。");
            foreach(var (name,actual,target) in new[]{("CPU",cur.Cpu,to.Cpu),("VGA",cur.Gpu,to.Gpu)})
                for(int i=6;i>=0;i--)
                    if(actual[i]!=target[i])board.Set(name,11+i,target[i]);
            if(!SameCurve(board.Read(),to))throw new IOException("风扇曲线读回不一致。");
        }
        if((changed?13:from.Fan)!=to.Fan || from.Shift!=to.Shift)board.Set("System",9,to.Fan);
        Thread.Sleep(150);
        var read=board.Read();
        if(!SameGrid(read,to)||read.Shift!=to.Shift || read.Fan!=to.Fan || (curve && !SameCurve(read,to)))
            throw new IOException("固件未保留所选参数。");
    }
    public Snapshot Change(string action,string? value=null,int[]? cpu=null,int[]? gpu=null,int[]? cpuT=null)
    {
        var original=board.Read();
        if(!original.Layout)throw new IOException("机型、固件或曲线布局与实测值不一致，已锁定写入。");
        if(BeforeBoost!=null && action!="stop" && action!="auto")throw new InvalidOperationException("请先结束强冷。");
        Snapshot to;
        bool curve=false;
        switch(action)
        {
            case "profile":
                var mode=Modes(value??"");
                to=original with {Shift=mode.Shift,Fan=mode.Fan};break;
            case "auto":
                to=BeforeBoost is {} prior? prior with { Fan=13 }:original with {Fan=13};curve=BeforeBoost!=null;break;
            case "custom":
                if(!(cpuT??CurveRules.CpuT).SequenceEqual(original.CpuT))
                    throw new IOException("曲线温区与当前固件不同，请重新读取。");
                CurveRules.ValidateCpu(cpu,original.CpuT);Validate(gpu);
                to=original with {Cpu=cpu!,Gpu=gpu!,Fan=141};curve=true;break;
            case "boost":
                to=original with {Cpu=Enumerable.Repeat(100,7).ToArray(),Gpu=Enumerable.Repeat(100,7).ToArray(),Fan=141};curve=true;break;
            case "stop":
                to=BeforeBoost??throw new InvalidOperationException("当前未启用强冷。");curve=true;break;
            case "undo":
                to=Undo??throw new InvalidOperationException("当前会话没有待还原的配置。");curve=true;break;
            default:throw new InvalidOperationException("未知操作");
        }
        try
        {
            Stage(original,to,curve);
            var final=board.Read();
            if(!SameGrid(final,to)||final.Fan!=to.Fan || final.Shift!=to.Shift || (curve && !SameCurve(to,final)))throw new IOException("状态再次核对失败。");
            if(action=="boost")BeforeBoost=original;
            else if(BeforeBoost!=null)BeforeBoost=null;
            else Undo=action=="undo"?null:original;
            return final;
        }
        catch(Exception e)
        {
            try { Stage(board.Read(),original,true); }
            catch
            {
                try {board.Set("System",9,13);if(board.Read().Fan!=13)throw new IOException();}
                catch {throw new IOException("还原失败，请检查转速并立即在厂商工具中恢复自动散热。");}
                throw new IOException("未能完全还原配置，已确认切回自动散热。");
            }
            throw new IOException("操作失败，原配置已恢复。"+e.Message);
        }
    }
}
