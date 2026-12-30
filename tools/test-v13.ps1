# oCS v1.3 综合验证：
#   T1 单呼叫强制显示（time=15）→ 回写 show=1 + 旧条目清理 + 倒计时结束后卡片保留（窗口仍打开）
#   T2 双通知并发（time=12 ×2）→ 呼叫墙两卡片 + 双双回写（信号量串行）+ 到期后卡片保留
#   T3 time=0 仅展示 → 回写 show=1 + 卡片不自动消失（窗口保持打开）
# 用法：.\test-v13.ps1 [-ExeDir <接收端目录>]
param(
    [string]$ExeDir = 'C:\Users\Admin\ocs-verify'
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$server = 'https://tinywebdb.appinventor.space'
$twUser = 'share'; $twSecret = 'everyone'   # 官方公开共享测试账号
$exe = Join-Path $ExeDir 'OCSReceiver.exe'
$appdata = Join-Path $env:APPDATA 'oCS'
$logFile = Join-Path $appdata 'ocs-receiver.log'
$script:pass = 0; $script:fail = 0

function Check($name, $cond, $detail) {
    if ($cond) { $script:pass++; Write-Host "  [PASS] $name" }
    else { $script:fail++; Write-Host "  [FAIL] $name  <<$detail>>" }
}

function Post-Form($url, $pairs) {
    $body = ($pairs | ForEach-Object { "$($_.Key)=$([System.Uri]::EscapeDataString($_.Value))" }) -join '&'
    $r = Invoke-WebRequest -Uri $url -Method POST -Body $body -ContentType 'application/x-www-form-urlencoded' -UseBasicParsing -TimeoutSec 30
    return [string]$r.Content
}

# 枚举指定进程的可见顶层窗口数（验证呼叫墙的"自动关闭/持续显示"）
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WinEnum {
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);
}
"@
function Get-VisibleWindowCount([int]$procId) {
    $count = 0
    $cb = [WinEnum+EnumProc]{
        param($hWnd, $lParam)
        $p = 0
        [void][WinEnum]::GetWindowThreadProcessId($hWnd, [ref]$p)
        if ($p -eq $procId -and [WinEnum]::IsWindowVisible($hWnd)) { $script:count++ }
        return $true
    }
    $script:count = 0
    [void][WinEnum]::EnumWindows($cb, [IntPtr]::Zero)
    return $script:count
}

function Get-Show($tag, $id) {
    $back = Post-Form "$server/webdb-$twUser-$twSecret/getvalue" @(@{Key='tag';Value=$tag})
    $outer = $back | ConvertFrom-Json
    $obj = $outer[2] | ConvertFrom-Json
    if ($obj.notice.PSObject.Properties.Name -notcontains $id) { return 'MISSING' }
    return $obj.notice.$id.show
}

function Start-Receiver($tag) {
    New-Item -ItemType Directory -Force -Path $appdata | Out-Null
    $cfg = @{
        ServerUrl = $server; User = $twUser; Secret = $twSecret; Tag = $tag
        PollSeconds = 2; AutoStart = $false; PasswordHash = ''
        KeepHours = 24; KeepMax = 100; DisclaimerAccepted = $true
    } | ConvertTo-Json -Depth 3
    [System.IO.File]::WriteAllText((Join-Path $appdata 'config.json'), $cfg)
    Remove-Item $logFile -ErrorAction SilentlyContinue
    Get-Process OCSReceiver -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 1
    return Start-Process -FilePath $exe -PassThru
}

function Stop-Receiver {
    Get-Process OCSReceiver -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 1
}

if (-not (Test-Path $exe)) { throw "找不到 $exe" }
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

# ============ T1 单呼叫强制显示 ============
Write-Host '=== T1：单呼叫（time=15 强制显示）+ 旧条目清理 ==='
$tag1 = "ocsmvp-t1-$(Get-Random -Maximum 999999)"
$id1 = "$now-111111"
$idOld = "$($now - 172800)-222222"
$seed1 = @{
    notice = @{
        $id1    = @{ mess = 'T1 强制显示测试'; time = 15; show = 0; ts = $now }
        $idOld  = @{ mess = 'T1 旧条目（应被清理）'; time = 60; show = 1; ts = $now - 172800 }
    }
} | ConvertTo-Json -Depth 5 -Compress
$null = Post-Form "$server/webdb-$twUser-$twSecret/storeavalue" @(@{Key='tag';Value=$tag1}, @{Key='value';Value=$seed1})
$p = Start-Receiver $tag1
Write-Host "  已启动 PID=$($p.Id)，等待 42 秒（15 秒强制显示结束后卡片保留、转为可关闭；第 10 轮约 28 秒触发清理）…"
Start-Sleep -Seconds 42
$log1 = @(Get-Content $logFile -Encoding UTF8 -ErrorAction SilentlyContinue)
Check 'T1 加入展示队列 ×1' (@($log1 | Where-Object { $_ -match '加入展示队列' }).Count -eq 1) '数量不符'
Check 'T1 已回写 show=1' (@($log1 | Where-Object { $_ -match '已回写 show=1' }).Count -ge 1) '未回写'
Check 'T1 条目 show=1' ((Get-Show $tag1 $id1) -eq 1) "实际=$(Get-Show $tag1 $id1)"
Check 'T1 旧条目已清理' ((Get-Show $tag1 $idOld) -eq 'MISSING') '仍存在'
Check 'T1 倒计时结束后卡片保留（窗口仍打开，可关闭）' ((Get-VisibleWindowCount $p.Id) -ge 1) "可见窗口数=$(Get-VisibleWindowCount $p.Id)"
Stop-Receiver

# ============ T2 双通知并发 ============
Write-Host '=== T2：双通知并发（time=12 ×2，呼叫墙两卡片）==='
$tag2 = "ocsmvp-t2-$(Get-Random -Maximum 999999)"
$idA = "$now-333333"; $idB = "$($now - 3)-444444"
$seed2 = @{
    notice = @{
        $idA = @{ mess = 'T2 并发测试A'; time = 12; show = 0; ts = $now }
        $idB = @{ mess = 'T2 并发测试B'; time = 12; show = 0; ts = $now - 3 }
    }
} | ConvertTo-Json -Depth 5 -Compress
$null = Post-Form "$server/webdb-$twUser-$twSecret/storeavalue" @(@{Key='tag';Value=$tag2}, @{Key='value';Value=$seed2})
$p = Start-Receiver $tag2
Write-Host "  已启动 PID=$($p.Id)，等待 28 秒…"
Start-Sleep -Seconds 28
$log2 = @(Get-Content $logFile -Encoding UTF8 -ErrorAction SilentlyContinue)
Check 'T2 加入展示队列 ×2' (@($log2 | Where-Object { $_ -match '加入展示队列' }).Count -eq 2) '数量不符'
Check 'T2 已回写 ×2' (@($log2 | Where-Object { $_ -match '已回写 show=1' }).Count -eq 2) '数量不符'
Check 'T2 A show=1' ((Get-Show $tag2 $idA) -eq 1) "实际=$(Get-Show $tag2 $idA)"
Check 'T2 B show=1' ((Get-Show $tag2 $idB) -eq 1) "实际=$(Get-Show $tag2 $idB)"
Check 'T2 倒计时结束后卡片保留（窗口仍打开）' ((Get-VisibleWindowCount $p.Id) -ge 1) "可见窗口数=$(Get-VisibleWindowCount $p.Id)"
Stop-Receiver

# ============ T3 time=0 仅展示 ============
Write-Host '=== T3：time=0 仅展示（可手动关闭、不自动消失）==='
$tag3 = "ocsmvp-t3-$(Get-Random -Maximum 999999)"
$id3 = "$now-555555"
$seed3 = @{
    notice = @{ $id3 = @{ mess = 'T3 仅展示测试'; time = 0; show = 0; ts = $now } }
} | ConvertTo-Json -Depth 5 -Compress
$null = Post-Form "$server/webdb-$twUser-$twSecret/storeavalue" @(@{Key='tag';Value=$tag3}, @{Key='value';Value=$seed3})
$p = Start-Receiver $tag3
Write-Host "  已启动 PID=$($p.Id)，等待 28 秒（仅展示卡片不应自动消失）…"
Start-Sleep -Seconds 28
$p.Refresh()
$log3 = @(Get-Content $logFile -Encoding UTF8 -ErrorAction SilentlyContinue)
Check 'T3 加入展示队列 ×1' (@($log3 | Where-Object { $_ -match '加入展示队列' }).Count -eq 1) '数量不符'
Check 'T3 已回写 show=1' (@($log3 | Where-Object { $_ -match '已回写 show=1' }).Count -ge 1) '未回写'
Check 'T3 条目 show=1' ((Get-Show $tag3 $id3) -eq 1) "实际=$(Get-Show $tag3 $id3)"
Check 'T3 进程存活' (-not $p.HasExited) '进程已退出'
Check 'T3 仅展示→呼叫墙窗口仍打开（不自动消失）' ((Get-VisibleWindowCount $p.Id) -ge 1) "可见窗口数=$(Get-VisibleWindowCount $p.Id)"
Stop-Receiver

# ============ 清理 ============
Write-Host '=== 清理测试数据 ==='
foreach ($t in @($tag1, $tag2, $tag3)) {
    $null = Post-Form "$server/api" @(@{Key='user';Value=$twUser}, @{Key='secret';Value=$twSecret}, @{Key='action';Value='delete'}, @{Key='tag';Value=$t})
}
Remove-Item $appdata -Recurse -Force -ErrorAction SilentlyContinue
Write-Host '测试 tag 与本地配置已清理'

Write-Host ''
Write-Host "★★★ 通过 $script:pass 项，失败 $script:fail 项 ★★★"
if ($script:fail -gt 0) { exit 1 }