using NAudio.CoreAudioApi;

namespace Leopard;

internal static class Audio
{
    internal record State(string Label,int Level,bool Muted);
    private static State Endpoint(bool input,int? level=null,bool? mute=null,string? expected=null)
    {
        using var enumeration=new MMDeviceEnumerator();
        using var device=enumeration.GetDefaultAudioEndpoint(input?DataFlow.Capture:DataFlow.Render,Role.Multimedia);
        string label=device.FriendlyName;
        if(expected!=null && expected!=label)throw new IOException("系统默认音频设备已更换，请刷新后重试。");
        var controls=device.AudioEndpointVolume;
        if(level.HasValue)
        {
            if(level.Value is <0 or >100)throw new ArgumentOutOfRangeException(nameof(level));
            controls.MasterVolumeLevelScalar=level.Value/100f;
        }
        if(mute.HasValue)controls.Mute=mute.Value;
        if(level.HasValue || mute.HasValue)Thread.Sleep(75);
        int read=(int)Math.Round(100*controls.MasterVolumeLevelScalar);
        bool muted=controls.Mute;
        if(level.HasValue && Math.Abs(level.Value-read)>2 || mute.HasValue && muted!=mute)
            throw new IOException("设备未确认新的音频设置。");
        return new State(label,read,muted);
    }
    public static object Read()=>new {speaker=Queries.Safe(()=>Endpoint(false)),mic=Queries.Safe(()=>Endpoint(true))};
    public static void Set(bool input,int? level,bool? mute,string expected)=>Endpoint(input,level,mute,expected);
}
