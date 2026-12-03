# 把 ReleaseBuilder 產出的 Builds/RollingBall_v<版本>_Windows.zip 包成單一 exe。
# 用法：powershell -File Tools\SingleExeLauncher\build.ps1 -Version 1.2.1
param([Parameter(Mandatory = $true)][string]$Version)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$proj = Resolve-Path "$here\..\.."
$zip = "$proj\Builds\RollingBall_v${Version}_Windows.zip"
$gameExe = "$proj\Builds\RollingBall_v$Version\ThiefGameUnity.exe"
$out = "$proj\Builds\RollingBall_v${Version}.exe"
if (-not (Test-Path $zip)) { throw "找不到 $zip，請先用 ReleaseBuilder 打包" }

$work = Join-Path $env:TEMP "rollingball_launcher"
New-Item -ItemType Directory -Force $work | Out-Null
Copy-Item $zip "$work\game.zip" -Force

# 沿用遊戲本體的圖示
$icon = "$work\game.ico"
Add-Type -AssemblyName System.Drawing
if (Test-Path $gameExe) {
    $ico = [System.Drawing.Icon]::ExtractAssociatedIcon($gameExe)
    $fs = [IO.File]::Create($icon); $ico.Save($fs); $fs.Close()
}

# 版本號寫進組件，啟動器用它決定解壓資料夾
"[assembly: System.Reflection.AssemblyVersion(`"$Version.0`")]`n[assembly: System.Reflection.AssemblyTitle(`"極速躍動 3D`")]" |
    Set-Content "$work\AssemblyInfo.cs" -Encoding UTF8

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$cscArgs = @("/nologo", "/target:winexe", "/optimize+", "/codepage:65001", "/out:$out",
    "/resource:$work\game.zip,game.zip",
    "/r:System.IO.Compression.dll", "/r:System.IO.Compression.FileSystem.dll",
    "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll")
if (Test-Path $icon) { $cscArgs += "/win32icon:$icon" }
& $csc @cscArgs "$here\Launcher.cs" "$work\AssemblyInfo.cs"
if ($LASTEXITCODE -ne 0) { throw "csc 編譯失敗" }
Get-Item $out | Select-Object Name, Length
