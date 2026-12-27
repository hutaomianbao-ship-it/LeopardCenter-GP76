namespace Leopard;

// Hardware and read-only views must use the same interpretation of the EC.
internal static class PerformanceProfile
{
    internal static string Decode(int shift,int fan)=>shift switch
    {
        0x80=>"bios",0xc2=>"eco",0xc4=>"turbo",0xc1 when fan==0x1d=>"quiet",
        0xc1=>"balanced",0xc0=>"sport",_=>"unknown"
    };
}
