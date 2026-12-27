#requires -Version 5.1
[CmdletBinding()] param([Parameter(Mandatory)][string]$InstallPath)
$ErrorActionPreference="Stop"
if(-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw "请以管理员身份运行此脚本。"}
$exe=(Resolve-Path -LiteralPath (Join-Path $InstallPath "LeopardCenter.exe")).Path
$user=[Security.Principal.WindowsIdentity]::GetCurrent().Name
$taskName="Leopard Center (高权限)"
$backup=Join-Path $env:LOCALAPPDATA "LeopardCenter\power-plans-backup"
New-Item -ItemType Directory -Path $backup -Force | Out-Null
$plans=@("381b4222-f694-41f0-9685-ff5bb260df2e","8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c","3913e9b7-8019-4cc3-8dd9-b27219056ab8","8b41b32b-8532-40b5-9bb3-208385420375","d060493c-7eac-4317-aec9-5cf4dcb07eb4")
$root="HKLM:\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes"
foreach($guid in $plans){$file=Join-Path $backup "$guid.pow";if((Test-Path (Join-Path $root $guid)) -and -not (Test-Path $file)){powercfg.exe /export $file $guid | Out-Null}}
powercfg.exe /changename 381b4222-f694-41f0-9685-ff5bb260df2e "低档节能" "低档节能，优先降低待机和电池消耗。" | Out-Null
powercfg.exe /changename 3913e9b7-8019-4cc3-8dd9-b27219056ab8 "中档日常" "中档日常，保留较高响应并允许屏幕按计划休眠。" | Out-Null
powercfg.exe /changename 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c "高档性能" "高档性能，保持当前高性能计划设置。" | Out-Null
foreach($guid in @("8b41b32b-8532-40b5-9bb3-208385420375","d060493c-7eac-4317-aec9-5cf4dcb07eb4")){powercfg.exe /delete $guid | Out-Null}
$triggerArgs='"' + $exe + '" --tray --hardware'
schtasks.exe /create /tn $taskName /sc ONLOGON /delay 0000:15 /tr $triggerArgs /rl HIGHEST /f | Out-Null
if($LASTEXITCODE -ne 0){throw "无法创建高权限登录任务。"}
New-Item -Path "HKCU:\Software\LeopardCenter" -Force | Out-Null
New-ItemProperty -Path "HKCU:\Software\LeopardCenter" -Name ElevatedStartup -PropertyType DWord -Value 1 -Force | Out-Null
$prefs=Join-Path $env:LOCALAPPDATA "LeopardCenter\preferences.json"
if(Test-Path $prefs){$obj=Get-Content $prefs -Raw -Encoding UTF8 | ConvertFrom-Json;$obj.autoHardware=$true;$obj | ConvertTo-Json -Depth 8 | Set-Content $prefs -Encoding UTF8}
Write-Host "已配置高权限登录启动和三档电源计划。"
powercfg.exe /list
Get-ScheduledTask -TaskName $taskName | Format-List TaskName,State
