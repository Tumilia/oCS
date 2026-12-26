# oCS 接收端构建脚本
# 用法：在终端执行 .\build.ps1
# 产物：publish\OCSReceiver.exe（自包含文件夹：目标电脑无需安装 .NET 运行时，
#       部署时把整个 publish 文件夹拷走即可）
#
# 说明 1：本项目所在路径若包含撇号（'）等特殊字符，MSBuild 发布会因路径引号
#         配对问题失败（MSB3094/MSB3021）。因此本脚本先把源码复制到无特殊
#         字符的临时目录构建，再把产物复制回来，保证在任意路径下都能构建。
# 说明 2：不使用 PublishSingleFile 单文件模式——131MB 的巨型 exe 会被杀毒
#         引擎实时深度扫描，实测 CreateProcess 可能无限期挂起。文件夹模式下
#         主程序只有 140KB，启动可靠。
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$work = Join-Path $env:TEMP 'ocs-build'
$out = Join-Path $src 'publish'

Write-Host "① 复制源码到干净目录：$work"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path $work | Out-Null
robocopy $src $work /MIR /XD bin obj publish /NFL /NDL /NJH /NJS | Out-Null
if ($LASTEXITCODE -ge 8) { throw "复制源码失败（robocopy 退出码 $LASTEXITCODE）" }

Write-Host "② 在干净目录中发布（自包含文件夹 win-x64）…"
Push-Location $work
try {
    dotnet publish -c Release -r win-x64 --self-contained true `
        -p:DebugType=none `
        -o publish
    if ($LASTEXITCODE -ne 0) { throw "发布失败" }
} finally { Pop-Location }

Write-Host "③ 复制产物回项目目录：$out"
# 如有正在运行的旧实例，先停止它，否则旧文件被锁定会导致覆盖失败
Get-Process OCSReceiver -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
robocopy (Join-Path $work 'publish') $out /MIR /NFL /NDL /NJH /NJS | Out-Null
if ($LASTEXITCODE -ge 8) { throw "复制产物失败（robocopy 退出码 $LASTEXITCODE）" }

# 生成「打开设置.cmd」：独立设置入口（双击 → 启动程序并打开 WPF 设置窗口）
$cmdLines = @(
    '@echo off',
    'start "" "%~dp0OCSReceiver.exe" --settings'
)
$cmdContent = ($cmdLines -join "`r`n") + "`r`n"
[System.IO.File]::WriteAllText((Join-Path $out '打开设置.cmd'), $cmdContent, [System.Text.Encoding]::ASCII)
Write-Host "已生成：打开设置.cmd"

Write-Host ""
Write-Host "完成：$out\OCSReceiver.exe"