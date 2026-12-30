# oCS 接收端集成测试脚本（使用 TinyWebDB 官方共享测试账号 share/everyone，测试后自动清理）
# 流程：种子数据（1条未展示+1条2天前的已展示旧条目）→ 启动接收端 → 等待轮询/弹窗/回写/清理 → 校验 → 清理现场
# 用法：.\ocs-integration-test.ps1 [-ExePath <接收端exe路径>]
param(
    [string]$ExePath = ""
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$server = 'https://tinywebdb.appinventor.space'
$user = 'share'
$secret = 'everyone'   # 官方公开共享测试账号，非私人密钥
$tag = "ocsmvp-test-$(Get-Random -Maximum 999999)"
$svc = "$server/webdb-$user-$secret"
$exe = if ($ExePath) { $ExePath } else { Join-Path $PSScriptRoot '..\oCS接收端\publish\OCSReceiver.exe' }
$appdata = Join-Path $env:APPDATA 'oCS'

function Post-Form($url, $pairs) {
    $body = ($pairs | ForEach-Object { "$($_.Key)=$([System.Uri]::EscapeDataString($_.Value))" }) -join '&'
    $r = Invoke-WebRequest -Uri $url -Method POST -Body $body -ContentType 'application/x-www-form-urlencoded' -UseBasicParsing -TimeoutSec 30
    return $r.Content
}

Write-Host "=== 1. 种子数据（tag=$tag）==="
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$idA = "$now-111111"                      # 未展示，15 秒倒计时 → 应弹窗并回写 show=1
$idB = "$($now - 172800)-222222"          # 已展示，2 天前 → 应被清理
$seed = @{
    notice = @{
        $idA = @{ mess = '集成测试呼叫：请忽略我（15秒后自动关闭）'; time = 15; show = 0; ts = $now }
        $idB = @{ mess = '旧条目（应被清理）'; time = 60; show = 1; ts = $now - 172800 }
    }
} | ConvertTo-Json -Depth 5 -Compress
$null = Post-Form "$svc/storeavalue" @(@{Key='tag';Value=$tag}, @{Key='value';Value=$seed})
Write-Host "种子写入完成：$idA（show=0）、$idB（show=1，2天前）"

Write-Host "=== 2. 写入接收端配置并启动 ==="
New-Item -ItemType Directory -Force -Path $appdata | Out-Null
$cfg = @{
    ServerUrl = $server; User = $user; Secret = $secret; Tag = $tag
    PollSeconds = 2; AutoStart = $false; PasswordHash = ''
    KeepHours = 24; KeepMax = 100; DisclaimerAccepted = $true
} | ConvertTo-Json -Depth 3
[System.IO.File]::WriteAllText((Join-Path $appdata 'config.json'), $cfg)
Remove-Item (Join-Path $appdata 'ocs-receiver.log') -ErrorAction SilentlyContinue

if (-not (Test-Path $exe)) { throw "找不到 $exe，请先运行 build.ps1" }
Get-Process OCSReceiver -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Process -FilePath $exe
Write-Host "接收端已启动，等待 45 秒（轮询2秒/次，第10轮约20秒后触发清理）…"
Start-Sleep -Seconds 45

Write-Host "=== 3. 检查日志 ==="
$logPath = Join-Path $appdata 'ocs-receiver.log'
if (Test-Path $logPath) { Get-Content $logPath } else { Write-Host '（无日志文件！）' }

Write-Host "=== 4. 校验服务器数据 ==="
$back = Post-Form "$svc/getvalue" @(@{Key='tag';Value=$tag})
Write-Host "当前数据：$back"
$outer = $back | ConvertFrom-Json          # ["VALUE", tag, 值字符串]
if ($outer.Count -lt 3) { throw "getvalue 返回格式异常：$back" }
$obj = $outer[2] | ConvertFrom-Json        # {"notice":{...}}
$okA = $false; $okB = $true
if ($null -ne $obj.notice) {
    $names = $obj.notice.PSObject.Properties.Name
    if ($names -contains $idA) {
        if ($obj.notice.$idA.show -eq 1) { $okA = $true; Write-Host "✓ 条目 $idA 已回写 show=1" }
        else { Write-Host "✗ 条目 $idA 的 show 仍为 $($obj.notice.$idA.show)" }
    } else { Write-Host "✗ 条目 $idA 丢失！" }
    if ($names -contains $idB) { Write-Host "✗ 旧条目 $idB 未被清理" } else { Write-Host "✓ 旧条目 $idB 已被清理" }
} else {
    Write-Host "✗ notice 对象不存在！"
    $okB = $false
}

Write-Host "=== 5. 清理现场 ==="
Get-Process OCSReceiver -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
$null = Post-Form "$server/api" @(@{Key='user';Value=$user}, @{Key='secret';Value=$secret}, @{Key='action';Value='delete'}, @{Key='tag';Value=$tag})
Write-Host "测试 tag 已删除"
Remove-Item $appdata -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "本地配置/日志已清除"

if ($okA -and $okB) { Write-Host "`n★★★ 集成测试通过 ★★★" } else { Write-Host "`n!!! 集成测试未完全通过 !!!" }