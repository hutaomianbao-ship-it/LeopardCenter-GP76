# Leopard Center 1.3.0 · GP76

为 MSI GP76 Leopard 10UG 单独开发的 Windows 桌面控制中心。界面使用中文，支持深色、浅色、托盘、窗口缩放以及按需授权的硬件助手。功能范围参考 [M-Control v1.4.8](https://github.com/Sakura-Lhy0409/M-Control-Releases/releases/tag/v1.4.8)，本项目未修改或分发其程序。

## 使用

打开桌面的 **Leopard Center**，或解压便携版后运行 `LeopardCenter.exe`。左下角“连接硬件助手”会触发 Windows UAC。请确认提示中的 `Leopard.Hardware.exe` 与主程序位于同一个目录。主程序和助手皆为本地编译，未做商业代码签名。

完整使用方法、功能限制和移除步骤见 [使用说明](使用说明.txt)。[适配与验证记录](验证记录.md) 说明哪些设置经过了本机写入、回读和恢复，可配合 [实机采样](实机采样.json) 核对。

## 1.3.0 更新

- 关闭到托盘后停止传感器采样并释放 WebView2，硬件助手和性能会话继续保留。再次打开只重建界面，不重复授权或执行硬件写入。普通最小化保留 30 秒再释放。
- 已通过 12 轮隐藏、释放、恢复和 30 秒最小化生命周期测试。编辑中的曲线、键盘灯光预览、页面滚动、主题和窗口状态会恢复。
- 1.3.0 未连接硬件助手时，托盘启动专用工作集实测约 13.7 MiB。旧版连接助手并保留 6 个 WebView2 时为 235.4 MiB。详细数值见验证记录。
- 完整采样口径和生命周期数据见 [内存优化报告](内存优化报告.md)。
- 安装版会创建“Leopard Center (高权限)”登录任务，登录后在托盘启动并自动连接硬件助手。创建任务和整理电源计划需要一次 UAC 确认。
- 概览、电源页和托盘菜单显示当前固件档位，包含“BIOS 默认”。实色蓝底和勾选代表已读到的状态。Windows 电源计划单独显示。助手未连接时，在权限允许的情况下只读获取实际档位。
- 显卡回程按本机固件确认位识别 0x06。只有本次启动出现过完整的去程复核和回程中断记录，且实机请求仍匹配，才提供“完成直连切换”。确认后只补齐自动上电并完整关机，保留原始请求记录。等待复核期间会标明性能档位锁定原因。
- 本机已完成独显直连 → 混合输出 → 独显直连两次冷启动。最后一次复核为 RTX 3070 Laptop 直连内屏，1920 × 1080、144 Hz。高性能档位与自动风扇均已读回。

## 1.2 更新

- 桌面、开始菜单、应用左上角、窗口和托盘使用同一枚蓝底白龙图标。[微星龙形矢量图](https://github.com/simple-icons/simple-icons/blob/develop/icons/msi.svg) 放置在项目原有的蓝色渐变圆角底上。微星标识归微星所有。
- 托盘右键菜单跟随应用深浅色，可直接切换主题。标题栏使用真实的 Windows 窗口状态。最大化时按钮变成双框还原图标，最小化后保留上次窗口状态。
- 实测支持两种 CPU 七段温区，切换显卡或冷启动后以固件读数为准。不同温区的曲线禁止交叉写入。
- 切换后程序可以从 Windows 的应用重启登记中恢复。如果普通权限无法读取固件，连接硬件助手后会继续核对，结果保存在“显卡切换结果.txt”中。
- 电源页新增 CPU 长期与短时功率上限，提供 35 / 45 W 和 45 / 60 W。修复切到平衡计划后高性能计划消失的问题，以及写入充电阈值后偶发的控制器忙。
- 显卡页单独列出内屏实际连接的显卡，并与 GP76 固件比对。显卡切换可能中断其他程序，请先阅读关机和恢复说明。切换的实机结果以冷启动后的复核记录为准。

[高性能选中状态](验证截图/普通模式-home.png) · [独显直连复核结果](验证截图/普通模式-display.png) · [最大化](验证截图/普通模式-maximized.png) · [切换期间的锁定提示](验证截图/待复核-home.png) · [CPU 功率限制](验证截图/powerLimits.png) · [深色菜单](验证截图/trayDark.png) · [浅色菜单](验证截图/trayLight.png)

## 工程

- `src/Panel` 是普通权限的 WinForms 主程序。WebView2 直接加载内嵌本地资源。没有监听任何 HTTP 或调试端口。界面托管在内部虚拟域名下，外部导航和下载默认禁止。
- `src/Bridge` 是独立硬件助手。在本机当前用户授权后通过单会话命名管道通信。硬件读写限于匹配的主板、BIOS、固件与数据布局。面板接口不接收任意地址、WMI 查询、命令行或文件路径。
- `src/Shared` 保存曲线温度点与校验规则。导入曲线只解析机型、温度和转速。
- `tests` 包含内存模拟器、故障注入、曲线与灯光封包校验和可选的本机只读测试。单独的 DeviceTrial 入口仅供有人值守的实机测试。构建和常规验证均不会调用该入口。
- `assets` 包含自主绘制的笔记本矢量图生成脚本、应用图标、签名硬件模块和第三方许可。前端资源已随源代码提供，构建无需 Node.js。
- `assets/licenses/SOURCES.txt` 列出第三方依赖、许可与互操作参考。

## 构建与检查

在 Windows x64 上使用 PowerShell 7、.NET SDK 10 或以上版本。程序运行需要 .NET 10 Desktop Runtime 和 Edge WebView2 Runtime。本次构建使用本机已有的 .NET 11 SDK。主要依赖已固定版本。首次还原需要访问 NuGet。

```powershell
# 默认构建并执行内存测试，生成 out 下的便携目录、便携 ZIP 和源码 ZIP
./build.ps1

# 另加 GP76 本机只读检查
./build.ps1 -TestLocal

# 退出已有实例后，将本次构建复制到当前用户目录并创建两个快捷方式
./build.ps1 -TestLocal -Desktop
```

普通运行无需启用自启动、修改系统安全配置或新增服务。若要在已授权的测试机上只读检查图形界面，可运行 `LeopardCenter.exe --review`。测试会将截图和页面结果写入本机 `%LOCALAPPDATA%\LeopardCenter\Screens`。添加 `--hardware` 时会提示 UAC 并读取硬件状态。充电控制器仅在额外指定 `--check-limit` 时读取。评审模式禁用硬件写入。运行硬件评审前应断开其他会话中的硬件助手。

图标源文件是 `assets/mark.svg`。构建直接使用已生成的 ICO 和内嵌 SVG。如要重新生成图标，请用 Node.js 执行 `npm install --prefix build/blue --ignore-scripts @resvg/resvg-js@2.6.2`，再运行 `./assets/PackIcon.ps1`。脚本会更新 16 种分辨率的 ICO 和应用侧栏标识。

支持本机已有的 PawnIO 2.2.0。库校验失败时 CPU 封装遥测、功率限制和充电访问不可用，MSI 数据块可继续独立工作。更换固件后请重新验证布局。源码包不包含用户备份、固件表、微星安装器、设备实例路径或运行缓存。

## 技术参考

- [M-Control 兼容说明](https://github.com/Sakura-Lhy0409/M-Control-Releases/blob/main/docs/COMPATIBILITY.md)
- [MSI GP76 Leopard 10UG 规格](https://www.msi.com/Laptop/GP76-Leopard-10UX/Specification)
- [微星 Dragon Center 笔记本版本](https://www.msi.com/Landing/dragon-center-download/nb) 的旧机型接口，以及本机固件描述表
- [Windows 应用程序重启登记](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-registerapplicationrestart) 和 [完整关机选项](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/shutdown)
- [MSI EC 固件族定义](https://github.com/BeardOverflow/msi-ec/blob/main/msi-ec.c) 以及 [GhostDeck 数据块互操作说明](https://github.com/wygodad/ghostdeck/blob/main/docs/TECHNICAL.md)
- [NVIDIA Management Library](https://docs.nvidia.com/deploy/nvml-api/group__nvmlDeviceQueries.html)
- [Windows 电池设备接口](https://learn.microsoft.com/en-us/windows/win32/power/enumerating-battery-devices) 以及 [Core Audio 音量接口](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume)
- [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12) 以及 [SteelSeries KLC 静态灯光协议](https://github.com/Askannz/msi-perkeyrgb)
