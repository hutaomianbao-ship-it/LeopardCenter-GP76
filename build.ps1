[CmdletBinding()]
param([switch]$TestLocal,[switch]$Desktop)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location -LiteralPath $PSScriptRoot
$release = Join-Path $PSScriptRoot 'out\LeopardCenter-GP76'
$stage = Join-Path $PSScriptRoot 'build\publish'
$files = 'LeopardCenter.exe','Leopard.Hardware.exe'
$licenseDirectory = Join-Path $release 'licenses'
New-Item -ItemType Directory -Path $release,$stage,$licenseDirectory -Force | Out-Null
function Remove-PreviousLeopardIcon([string]$directory){
    $oldIcon=Join-Path $directory 'msi-shield.ico'
    if((Test-Path -LiteralPath $oldIcon -PathType Leaf) -and
        (Get-FileHash -LiteralPath $oldIcon).Hash -eq 'C29512A7620264D40788BCB3719F0C5C8036488BE132258C64B5D2C48C17CA8F'){
        Remove-Item -LiteralPath $oldIcon
    }
}
function Invoke-CheckedDotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) {throw "dotnet exited with $LASTEXITCODE"}
}
Invoke-CheckedDotnet build 'LeopardCenter.slnx' -c Release
if ($TestLocal) {Invoke-CheckedDotnet run --project tests --no-build -c Release -- --local}
else {Invoke-CheckedDotnet run --project tests --no-build -c Release}
foreach($project in 'src\Panel','src\Bridge'){
    Invoke-CheckedDotnet publish $project -c Release -o $stage '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true'
}
foreach($file in $files){Copy-Item -LiteralPath (Join-Path $stage $file) -Destination $release -Force}
Remove-PreviousLeopardIcon $release
Copy-Item -LiteralPath '使用说明.txt','内存优化报告.md' -Destination $release -Force
Copy-Item -LiteralPath '验证记录.md','实机采样.json','assets\msi-dragon-blue.ico' -Destination $release -Force
Get-ChildItem -LiteralPath 'assets\licenses' -File |Copy-Item -Destination $licenseDirectory -Force
$hashes = foreach($file in ($files+'msi-dragon-blue.ico')){
    $digest=(Get-FileHash -LiteralPath (Join-Path $release $file) -Algorithm SHA256).Hash
    "$digest  $file"
}
$hashes|Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding ascii
Compress-Archive -LiteralPath $release -DestinationPath (Join-Path $PSScriptRoot 'out\LeopardCenter-GP76-win-x64.zip') -Force
# Keep project inputs separate from machine-specific captures, OEM installers and generated binaries.
$sourceZip=Join-Path $PSScriptRoot 'out\LeopardCenter-GP76-Source.zip'
$inputs=@(Get-Item -LiteralPath '.gitignore','build.ps1','Directory.Build.props','LeopardCenter.slnx','README.md','使用说明.txt','内存优化报告.md','验证记录.md','实机采样.json')
$inputs+=Get-ChildItem -LiteralPath 'src','tests' -File -Recurse | Where-Object {
    $_.FullName -notmatch '[\\/](bin|obj|node_modules)[\\/]' -and
    $_.Extension -in '.cs','.csproj','.svg','.html','.js','.css'
}
$inputs+=Get-ChildItem -LiteralPath 'assets' -File -Recurse | Where-Object {
    $_.FullName -notmatch '[\\/](bin|obj|node_modules)[\\/]' -and
    ($_.Extension -in '.txt','.svg','.bin','.ps1','.cjs' -or $_.Name -in 'msi-dragon-blue.ico','PawnIO.Modules-0.2.12-src.zip')
}
$inputs+=Get-ChildItem -LiteralPath '验证截图' -File -Filter '*.png'
$archive=[IO.Compression.ZipArchive]::new([IO.File]::Open($sourceZip+'.tmp','Create','Write'),[IO.Compression.ZipArchiveMode]::Create)
try{
    foreach($item in ($inputs|Sort-Object -Property FullName)){
        $entry='LeopardCenter/'+[IO.Path]::GetRelativePath($PSScriptRoot,$item.FullName).Replace('\','/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$item.FullName,$entry)|Out-Null
    }
}finally{$archive.Dispose()}
Move-Item -LiteralPath ($sourceZip+'.tmp') -Destination $sourceZip -Force
Write-Host "Source: $sourceZip"
if($Desktop){
    $target=Join-Path $env:LOCALAPPDATA 'Programs\LeopardCenter'
    $destination=Join-Path $target 'LeopardCenter.exe'
    if(Get-Process -Name 'LeopardCenter','Leopard.Hardware' -ErrorAction SilentlyContinue){throw 'Exit Leopard Center from the tray before updating.'}
    New-Item -Path $target -ItemType Directory -Force|Out-Null
    Get-ChildItem -LiteralPath $release | Copy-Item -Destination $target -Recurse -Force
    foreach($file in ($files+'msi-dragon-blue.ico')){
        if((Get-FileHash -LiteralPath (Join-Path $target $file)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $release $file)).Hash){throw "Copy mismatch: $file"}
    }
    $shell=New-Object -ComObject WScript.Shell
    foreach($location in [Environment]::GetFolderPath('DesktopDirectory'),[Environment]::GetFolderPath('Programs')){
        $path=Join-Path $location 'Leopard Center.lnk'
        $link=$shell.CreateShortcut($path)
        if($link.TargetPath -and $link.TargetPath -ne $destination){throw "A different shortcut exists at $path"}
        $link.TargetPath=$destination
        $link.WorkingDirectory=$target
        $link.Description='MSI GP76 Leopard 10UG'
        $link.IconLocation="$(Join-Path $target 'msi-dragon-blue.ico'),0"
        $link.Save()
    }
    Remove-PreviousLeopardIcon $target
    if(-not ('LeopardShortcutNotice' -as [type])) {
        Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
public static class LeopardShortcutNotice {
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    public static extern void SHChangeNotify(int what,uint flags,string file,System.IntPtr other);
}
'@
    }
    foreach($location in [Environment]::GetFolderPath('DesktopDirectory'),[Environment]::GetFolderPath('Programs')){
        [LeopardShortcutNotice]::SHChangeNotify(0x2000,5,(Join-Path $location 'Leopard Center.lnk'),[IntPtr]::Zero)
    }
    $setup=Join-Path $PSScriptRoot 'assets\ConfigureLeopardCenter.ps1'
    if(Test-Path -LiteralPath $setup){
        $pwsh=(Get-Command pwsh -ErrorAction SilentlyContinue).Source
        if(-not $pwsh){$pwsh=(Get-Command powershell).Source}
        $setupArgs=@('-NoProfile','-ExecutionPolicy','Bypass','-File',$setup,'-InstallPath',$target)
        $admin=[Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
        if($admin.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){
            & $pwsh @setupArgs
            if($LASTEXITCODE -ne 0){throw "管理员启动和电源计划配置失败。"}
        }else{
            $setupProcess=Start-Process -FilePath $pwsh -ArgumentList $setupArgs -Verb RunAs -WindowStyle Normal -Wait -PassThru
            if($setupProcess.ExitCode -ne 0){throw "管理员启动和电源计划配置失败，请允许 UAC 后重试。"}
        }
    }
    Write-Host "Installed: $destination"
}
Write-Host "Built: $release"
$hashes
