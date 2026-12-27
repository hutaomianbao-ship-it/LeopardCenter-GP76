using System.Diagnostics;
using System.Text.Json;

namespace Leopard;

internal sealed partial class MainWindow
{
    private async Task Run(string cmd,JsonElement arg,bool fromTray=false)
    {
        if(hub==null||disposed || (review && cmd is not ("connect" or "readLimit" or "refresh")))return;
        if(busy){Notify("上一项操作仍在进行。",false,fromTray);return;}
        busy=true;commandId++; Post(new{kind="busy",cmd});
        await gate.WaitAsync();
        try
        {
            if(disposed || exiting && cmd!="revertHz")return;
            var h=hub.Hardware;
            int[]? ActiveGrid()=>h.Last?.GetProperty("snapshot").GetProperty("cpuT").Deserialize<int[]>();
            string Str()=>arg.GetProperty("value").GetString()??"";
            int Num()=>arg.GetProperty("value").GetInt32();
            bool Bool()=>arg.GetProperty("value").GetBoolean();
            string? note=null;
            switch(cmd)
            {
                case "resumeMuxWake":
                    await SwitchDisplay("direct","resumeWake",Str());
                    note="已核对上电设置，等待关机并复核独显直连。";break;
                case "mux": case "muxCycle": case "muxReturn":
                    if(cmd=="muxReturn" && arg.ValueKind!=JsonValueKind.Undefined)throw new IOException("无有效复核请求。");
                    await SwitchDisplay(cmd=="muxReturn"?"direct":cmd=="muxCycle"?"hybrid":Str(),
                        cmd=="muxReturn"?"return":cmd=="muxCycle"?"outbound":"single");
                    note="已请求完整关机，开机后将核对实际输出。";break;
                case "refresh":
                    await Task.Run(hub.Inspect);
                    if(h.Connected)await Task.Run(()=>h.Query(new{cmd="checkMux"}));
                    note="已重新检测本机设备";break;
                case "connect":
                    await Task.Run(h.Connect); note="硬件助手已连接";break;
                case "disconnect":
                    if(h.Last?.GetProperty("boost").GetInt32()>0)await Task.Run(()=>h.Query(new{cmd="stop"}));
                    if(h.Last is {} before && before.GetProperty("cap").ValueKind==JsonValueKind.Number)
                    {
                        await Task.Delay(650);
                        await Task.Run(()=>h.Query(new{cmd="restoreCap"}));
                    }
                    h.Dispose();resumeProfile=null;note="硬件助手已断开";break;
                case "powerCap": case "restoreCap":
                    int? cap=cmd=="powerCap"?Num():null;
                    await Task.Run(()=>h.Query(new{cmd,limit=cap}));
                    note=cap.HasValue?"CPU 功率上限已写入并核对":"已恢复连接前的 CPU 功率上限";break;
                case "profile":case "auto":case "boost":case "stop":case "undo":case "custom":case "readLimit":case "charge":
                    if(!h.Connected)throw new IOException("请先连接硬件助手。");
                    var payload=arg.ValueKind==JsonValueKind.Object?arg:JsonSerializer.SerializeToElement(new{});
                    string? target=cmd=="profile"?Str():null;
                    int[]? cpu=cmd=="custom"?payload.GetProperty("cpu").Deserialize<int[]>():null;
                    int[]? gpu=cmd=="custom"?payload.GetProperty("gpu").Deserialize<int[]>():null;
                    int[]? cpuT=cmd=="custom"?payload.GetProperty("cpuT").Deserialize<int[]>():null;
                    int? limit=cmd=="charge"?Num():null;
                    await Task.Run(()=>h.Query(new{cmd,value=target,cpu,gpu,limit,cpuT}));
                    if(cmd=="custom")Post(new{kind="curveApplied",cpu,gpu,cpuT});
                    if(cmd is "profile" or "auto" or "undo" or "custom")resumeProfile=target;
                    note=cmd switch{
                        "profile"=>"已切换至"+Profiles.First(p=>p.Key==target).Label+"模式，固件已确认",
                        "auto"=>"已恢复自动散热","boost"=>"强冷已开启，5 分钟后恢复",
                        "stop"=>"已结束强冷并恢复原设置","undo"=>"已还原上一步硬件配置",
                        "custom"=>"双风扇曲线已应用并完成读回",
                        "readLimit"=>"已读取充电上限","charge"=>"已核对充电上限 "+limit+"%",_=>null};
                    break;
                case "saveCurve":
                case "exportCurve":
                    var points=arg.GetProperty("value").Deserialize<Curves>(Program.Json)?.Verified(ActiveGrid())??throw new IOException("曲线为空。");
                    if(cmd=="exportCurve")
                    {
                        using var save=new SaveFileDialog {FileName="GP76-风扇曲线.json",Filter="风扇曲线 (*.json)|*.json"};
                        if(save.ShowDialog(this)==DialogResult.OK)
                        {
                            File.WriteAllText(save.FileName,points.Format());note="已导出两路风扇曲线";
                        }
                    }
                    else {prefs.Curve=JsonSerializer.Serialize(points,Program.Json);prefs.Save();note="曲线已保存在本机，未写入硬件";}
                    break;
                case "importCurve":
                    using(var open=new OpenFileDialog{Filter="风扇曲线 (*.json)|*.json"})
                    {
                        if(open.ShowDialog(this)==DialogResult.OK)
                        {
                            if(new FileInfo(open.FileName).Length>65536)throw new IOException("文件大于 64 KB。");
                            try
                            {
                                var curves=Curves.Load(File.ReadAllText(open.FileName),ActiveGrid());
                                Post(new{kind="import",curves});note="已导入编辑器，尚未应用";
                            }
                            catch(Exception ex) when(ex is JsonException or KeyNotFoundException or FormatException)
                            {throw new IOException("文件缺少有效的 GP76 温度和转速数据。");}
                        }
                    }break;
                case "sound":
                    bool input=arg.GetProperty("input").GetBoolean();string label=arg.GetProperty("label").GetString()??"";
                    int? soundLevel=arg.GetProperty("value").ValueKind==JsonValueKind.Number?Num():null;
                    bool? muted=soundLevel==null?Bool():null;
                    await Task.Run(()=>Audio.Set(input,soundLevel,muted,label));note=(input?"麦克风":"扬声器")+(muted==true?"已静音":muted==false?"已取消静音":"音量已更新");break;
                case "plan":
                    string id=Str();await Task.Run(()=>Power.Set(id));resumePlan=id;note="已切换 Windows 电源计划";break;
                case "bright":
                    int level=Num();await Task.Run(()=>ScreenInfo.SetBrightness(level));hub.SetBrightness(level);note="内屏亮度已调至 "+level+"%";break;
                case "hz":
                    if(rollbackHz!=null)throw new IOException("请先确认当前刷新率。");
                    int hz=Num();rollbackHz=hub.Panel?.Hz??throw new IOException("内屏未连接。");
                    try
                    {
                        rateTimer.Start();
                        await Task.Run(()=>ScreenInfo.SetRate(hz));
                    }
                    catch
                    {
                        rateTimer.Stop();
                        int prior=rollbackHz.Value;rollbackHz=null;
                        if(ScreenInfo.Get()?.Hz!=prior)await Task.Run(()=>ScreenInfo.SetRate(prior));
                        throw;
                    }
                    break;
                case "keepHz":
                    rateTimer.Stop();rollbackHz=null;note="已保留当前刷新率";break;
                case "revertHz":
                    rateTimer.Stop();int? old=rollbackHz;rollbackHz=null;
                    if(old!=null){await Task.Run(()=>ScreenInfo.SetRate(old.Value));note="已恢复原刷新率";}break;
                case "light":
                    var light=arg.GetProperty("value");string color=light.GetProperty("base").GetString()!;
                    int scale=light.GetProperty("brightness").GetInt32();
                    var colors=light.GetProperty("keys").Deserialize<Dictionary<int,string>>();
                    await Task.Run(()=>Lighting.Apply(color,scale,colors));
                    if(scale>0){prefs.Light=light.GetRawText();prefs.Save();}
                    else Post(new{kind="lightOff"});
                    note="已向键盘发送灯光配置，设备不支持颜色读回";break;
                case "awake":
                    Power.KeepAwake(Bool());awake=Bool();note=awake?"本次运行期间保持屏幕常亮":"已恢复系统休眠策略";break;
                case "pref":
                    switch(arg.GetProperty("name").GetString())
                    {
                        case "seconds":int n=Num();if(n is not(1 or 2 or 3 or 5))throw new IOException("刷新间隔不正确。");prefs.Seconds=n;timer.Interval=n*1000;break;
                        case "tray":prefs.ToTray=Bool();break;
                        case "hardware":prefs.AutoHardware=Bool();break;
                        case "startup":StartupOption(Bool());break;
                        case "wake":prefs.RestoreOnWake=Bool();break;
                        case "theme":prefs.LightTheme=Bool();BackColor=PanelBackground;break;
                        case "hotkey":
                            if(Bool() && !prefs.Hotkey && !RegisterHotKey(Handle,17,0x4003,0x4c))throw new IOException("Ctrl + Alt + L 已被其他程序使用。");
                            if(!Bool())UnregisterHotKey(Handle,17);
                            prefs.Hotkey=Bool();break;
                        default:throw new IOException("设置项不存在。");
                    }
                    prefs.Save();break;
                case "open":
                    var path=Str() switch {
                        "gpu"=>"ms-settings:display-advancedgraphics", "screen"=>"ms-settings:display-advanced",
                        "battery"=>"ms-settings:powersleep","audio"=>"ms-settings:sound","mixer"=>"ms-settings:apps-volume","network"=>"ms-settings:network",
                        "nv"=>@"shell:AppsFolder\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel",
                        "support"=>"https://www.msi.com/Laptop/GP76-Leopard-10UX/support?sub_product=GP76-Leopard-10UG",
                        "steel"=>"https://steelseries.com/gg","files"=>Program.Root, "power"=>"powercfg.cpl",
                        "routeLog"=>File.Exists(RouteReceipt.ReportName)?RouteReceipt.ReportName:Program.Root,
                        _=>throw new IOException("没有对应的系统页面。")};
                    using(var opened=Process.Start(path.StartsWith("shell:",StringComparison.Ordinal)?
                        new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),path){UseShellExecute=true}:
                        new ProcessStartInfo(path){UseShellExecute=true})){}
                    break;
                case "export":
                    using(var dialog=new SaveFileDialog{FileName="GP76-诊断-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".json",Filter="JSON 文件|*.json"})
                    {
                        if(dialog.ShowDialog(this)==DialogResult.OK)
                        {
                            var doc=new{at=DateTime.Now,hub.Device,hub.Plans,data};
                            File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(doc,new JsonSerializerOptions(Program.Json){WriteIndented=true}));
                            note="已导出设备及传感器数据";
                        }
                    }
                    break;
                default:throw new IOException("无法识别该操作。");
            }
            if(note!=null)Notify(note,true,fromTray);
        }
        catch(Exception ex){Notify(ex.Message,false,fromTray);}
        finally
        {
            try
            {
                // Tray actions already return a checked hardware snapshot. Don't
                // load the whole telemetry stack solely to update a menu.
                if(!disposed && !exiting && PanelVisible && ready)
                    data=await Task.Run(()=>hub.Read(cmd=="bright"?false:true));
                if(!disposed)CaptureTrayState();
            }
            catch(Exception ex){Program.Log("读回 "+ex.Message);}
            finally{busy=false;gate.Release();}
            SendState();
        }
        if(disposed || exiting)return;
        if(cmd=="connect" && hub.Hardware.Connected && PanelVisible && arg.ValueKind==JsonValueKind.Object &&
           arg.TryGetProperty("value",out var chosen) && chosen.ValueKind==JsonValueKind.String &&
           Profiles.Any(p=>p.Key==chosen.GetString()))
            Post(new{kind="confirmProfile",value=chosen.GetString()});
        if(cmd is "refresh" or "connect" && receipt?.Waiting==true && hub.Hardware.Connected && !checkingRoute)
            await CheckDisplayOnStart(false);
    }
}
