using Microsoft.Win32;
namespace Leopard;

internal static class Probe
{
    public static bool IsTarget()
    {
        using var key=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        return (string?)key?.GetValue("BaseBoardProduct")=="MS-17K2"
            && (string?)key.GetValue("SystemProductName")=="GP76 Leopard 10UG"
            && (string?)key.GetValue("BIOSVersion")=="E17K2IMS.30F";
    }
}
