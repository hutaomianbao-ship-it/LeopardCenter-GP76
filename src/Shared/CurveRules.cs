namespace Leopard;
internal static class CurveRules
{
    public static readonly int[] CpuT=[0,50,56,62,70,75,80];
    public static readonly int[] CpuT85=[0,50,57,64,71,78,85];
    private static readonly int[] Factory85=[0,40,48,56,64,72,80];
    public static readonly int[] GpuT=[0,55,60,65,70,75,80];
    public static bool Recognized(int[]? temps)=>temps!=null &&
        (temps.SequenceEqual(CpuT)||temps.SequenceEqual(CpuT85));
    public static void ValidateCpu(int[]? row,int[]? temps)
    {
        if(!Recognized(temps))throw new InvalidOperationException("当前 CPU 温区未适配。");
        if(temps!.SequenceEqual(CpuT85))
        {
            // The 85°C table was measured on this GP76 after a full power cycle.
            // Preserve its exact factory profile, require custom curves to meet both floors.
            if(row!=null && row.SequenceEqual(Factory85))return;
            if(row==null || row.Zip(Factory85).Any(x=>x.First<x.Second))
                throw new InvalidOperationException("85°C 温区的 CPU 曲线不能低于本机原始曲线。");
        }
        Validate(row);
    }
    public static void Validate(int[]? row)
    {
        if(row==null || row.Length!=7 || row[0]!=0 && row[0]<30 || row[1]<35 || row[2]<40 || row[3]<48 ||
           row[4]<60 || row[5]<75 || row[6]<85 || row.Any(n=>n is <0 or >100) ||
           row.Zip(row.Skip(1)).Any(pair=>pair.First>pair.Second)) throw new InvalidOperationException("风扇曲线须逐段不下降，并满足各温区散热下限。");
    }
}
