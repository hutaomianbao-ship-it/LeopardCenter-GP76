using System.Globalization;
using HidSharp;

namespace Leopard;

internal static class Lighting
{
    // Static SteelSeries KLC reports. Packet structure and group IDs from msi-perkeyrgb (MIT).
    static readonly int[][] Groups=[
        [..Enumerable.Range(4,36),..Enumerable.Range(58,6)],
        [40,49,50,100,135,136,137,138,139,144,145],
        [..Enumerable.Range(41,8),..Enumerable.Range(51,7),101,..Enumerable.Range(224,7),240],
        [..Enumerable.Range(64,36)]];
    public static IReadOnlyList<int> Keys {get;}=Array.AsReadOnly(Groups.SelectMany(g=>g).ToArray());

    static HidDevice? Match()
    {
        foreach(var d in DeviceList.Local.GetHidDevices(0x1038,0x1122))
        {
            if(!d.DevicePath.Contains("mi_00",StringComparison.OrdinalIgnoreCase)||d.GetMaxOutputReportLength()!=65||d.GetMaxFeatureReportLength()!=525)continue;
            if(d.GetReportDescriptor().DeviceItems.Any(i=>i.Usages.GetAllValues().Contains(0xffc00001u)))return d;
        }
        return null;
    }
    public static bool Available()=>Queries.Safe(()=>Match()!=null);
    public static List<byte[]> Pack(string color,int brightness,Dictionary<int,string>? overrides)
    {
        static int Parse(string html)
        {
            if(html.Length!=7||html[0]!='#'||!int.TryParse(html.AsSpan(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out int value))
                throw new ArgumentException("请选择有效的 RGB 颜色。");
            return value;
        }
        if(brightness is <0 or >100 || overrides?.Keys.Any(k=>!Keys.Contains(k))==true)throw new ArgumentException("无效的灯光参数。");
        var rgb=Parse(color);
        var packets=new List<byte[]>();
        foreach(var keys in Groups)
        {
            byte[] packet=new byte[525];
            packet[1]=0x0e;packet[3]=(byte)keys.Length;
            for(int i=0;i<keys.Length;i++)
            {
                int c=overrides!=null && overrides.TryGetValue(keys[i],out string? val)?Parse(val):rgb;
                int offset=5+12*i;
                for(int channel=0;channel<3;channel++)
                    packet[offset+channel]=(byte)Math.Round(((c>>(16-8*channel))&255)*brightness/100d);
                packet[offset+9]=1;packet[offset+11]=(byte)keys[i];
            }
            packet[^2]=8;packet[^1]=0x39;packets.Add(packet);
        }
        return packets;
    }
    public static void Apply(string color,int brightness,Dictionary<int,string>? overrides)
    {
        var packets=Pack(color,brightness,overrides);
        var d=Match()??throw new IOException("没有找到兼容的 SteelSeries KLC 键盘。");
        var engines=System.Diagnostics.Process.GetProcessesByName("SteelSeriesEngine");
        foreach(var engine in engines)engine.Dispose();
        if(engines.Length>0)throw new IOException("请先退出 SteelSeries Engine，避免覆盖灯光。");
        using var s=d.Open();
        s.WriteTimeout=1500;
        foreach(var packet in packets) {s.SetFeature(packet); Thread.Sleep(18);}
        byte[] show=new byte[65];show[1]=9;
        s.Write(show);
    }
}
