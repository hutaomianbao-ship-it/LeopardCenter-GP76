using System.Text.Json;
namespace Leopard;

internal sealed record Curves(int[] Cpu,int[] Gpu,int[]? CpuT=null)
{
    public Curves Verified(int[]? active=null)
    {
        var grid=CpuT??CurveRules.CpuT;
        if(active!=null && !active.SequenceEqual(grid))throw new IOException("此文件的 CPU 温区与当前固件不匹配，请使用对应温区的曲线。");
        CurveRules.ValidateCpu(Cpu,grid);CurveRules.Validate(Gpu);return this;
    }
    public string Format()
    {
        Verified();
        return JsonSerializer.Serialize(new {Version=1,HardwareModelKey="MS-17K2",
            Cpu=new{Temps=CpuT??CurveRules.CpuT,Speeds=Cpu},Gpu=new{Temps=CurveRules.GpuT,Speeds=Gpu}},
            new JsonSerializerOptions{WriteIndented=true});
    }
    // Only read two static arrays. Ignore restore flags, offsets and metadata in legacy exports.
    public static Curves Load(string raw,int[]? active=null)
    {
        if(raw.Length>65536)throw new IOException("曲线文件超出 64 KB。");
        using var file=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=8});
        var root=file.RootElement;
        if(root.GetProperty("HardwareModelKey").GetString()!="MS-17K2"||root.GetProperty("Version").GetInt32()!=1)
            throw new IOException("仅支持 MS-17K2 的第 1 版曲线文件。");
        int[] Points(string name,int[] reference)
        {
            var vals=root.GetProperty(name);
            if(vals.GetProperty("Temps").Deserialize<int[]>()?.SequenceEqual(reference)!=true)
                throw new IOException("温度节点不匹配，未导入。");
            return vals.GetProperty("Speeds").Deserialize<int[]>()??[];
        }
        var grid=root.GetProperty("Cpu").GetProperty("Temps").Deserialize<int[]>();
        if(!CurveRules.Recognized(grid))throw new IOException("CPU 温度节点不匹配，未导入。");
        return new Curves(Points("Cpu",grid!),Points("Gpu",CurveRules.GpuT),grid).Verified(active);
    }
}
