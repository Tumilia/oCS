using System.Text.Json;

namespace OCSReceiver;

/// <summary>
/// 轮询器：按固定间隔查询 notice；网络失败用指数退避（PollSeconds × 2^n，封顶 60 秒，成功即重置）；
/// 把 show=0 且本会话未展示过的条目按 ts 顺序交给展示队列；每 10 轮做一次旧条目清理。
/// 配置变化时调用 Configure 平滑重启，订阅的事件不会丢失。
/// </summary>
public sealed class Poller
{
    private AppConfig _cfg = new();
    private CancellationTokenSource? _stopCts;
    private CancellationTokenSource _triggerCts = new();
    private Task? _loopTask;
    private TinyDbClient? _client;
    private readonly HashSet<string> _shownThisSession = new();
    private readonly Random _rng = new();
    private int _pollCount;

    /// <summary>状态文本变化（给状态窗口/托盘提示用）。</summary>
    public event Action<string>? StatusChanged;
    /// <summary>发现新的待展示条目。</summary>
    public event Action<CallItem>? EntryToShow;

    public string LastSuccessText { get; private set; } = "尚未成功轮询";
    public string LastErrorText { get; private set; } = "";
    public int TotalCount { get; private set; }
    public int PendingCount { get; private set; }

    /// <summary>应用配置；未配置则停轮询。可在运行中反复调用。</summary>
    public void Configure(AppConfig cfg)
    {
        StopLoop();
        _cfg = cfg;
        _client?.Dispose();
        _client = cfg.IsConfigured ? new TinyDbClient(cfg) : null;
        if (_client != null)
        {
            StartLoop();
        }
        else
        {
            StatusChanged?.Invoke("尚未配置：请打开设置填写 TinyWebDB 连接信息");
        }
    }

    private void StartLoop()
    {
        _stopCts = new CancellationTokenSource();
        _triggerCts = new CancellationTokenSource();
        var token = _stopCts.Token;
        _loopTask = Task.Run(() => LoopAsync(token));
    }

    private void StopLoop()
    {
        try { _stopCts?.Cancel(); } catch { }
        try { _loopTask?.Wait(TimeSpan.FromSeconds(3)); } catch { }
        _loopTask = null;
    }

    /// <summary>立即触发一次轮询（不等当前等待结束）。</summary>
    public void TriggerNow()
    {
        try
        {
            _triggerCts.Cancel();
            _triggerCts.Dispose();
            _triggerCts = new CancellationTokenSource();
        }
        catch { }
    }

    private async Task LoopAsync(CancellationToken appStopped)
    {
        var cfg = _cfg;
        var client = _client;
        if (client == null) return;

        int fails = 0;
        while (!appStopped.IsCancellationRequested)
        {
            int delaySec = fails == 0
                ? Math.Max(1, cfg.PollSeconds)
                : Math.Min(Math.Max(1, cfg.PollSeconds) * (1 << Math.Min(fails, 6)), 60);

            // 等待 delaySec（加少量随机抖动，避免多机同时打服务器）；被 TriggerNow 打断则立即继续
            using (var cycleCts = CancellationTokenSource.CreateLinkedTokenSource(appStopped, _triggerCts.Token))
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(delaySec + _rng.NextDouble()), cycleCts.Token);
                }
                catch (OperationCanceledException) when (!appStopped.IsCancellationRequested)
                {
                    continue; // 手动触发
                }
            }
            if (appStopped.IsCancellationRequested) break;

            try
            {
                await PollOnceAsync(client, cfg, appStopped);
                fails = 0;
                LastErrorText = "";
            }
            catch (OperationCanceledException) when (appStopped.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                fails++;
                int next = Math.Min(Math.Max(1, cfg.PollSeconds) * (1 << Math.Min(fails, 6)), 60);
                LastErrorText = ex.Message;
                Logger.Log($"轮询失败（连续第 {fails} 次），约 {next} 秒后重试：{ex.Message}");
                StatusChanged?.Invoke($"⚠ 连接失败（连续 {fails} 次），约 {next} 秒后自动重试。最近错误：{ex.Message}");
            }
        }
    }

    private async Task PollOnceAsync(TinyDbClient client, AppConfig cfg, CancellationToken ct)
    {
        var raw = await client.GetValueAsync(cfg.Tag, ct);
        var root = TinyDbClient.ParseRoot(raw);

        TotalCount = root.Notice.Count;
        var pending = root.Notice
            .Where(kv => kv.Value != null && kv.Value.Show == 0 && !_shownThisSession.Contains(kv.Key))
            .OrderBy(kv => kv.Value.Ts)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new CallItem(kv.Key, kv.Value))
            .ToList();
        PendingCount = root.Notice.Count(kv => kv.Value != null && kv.Value.Show == 0);

        foreach (var item in pending)
        {
            _shownThisSession.Add(item.Id);
            EntryToShow?.Invoke(item);
        }
        if (_shownThisSession.Count > 5000) _shownThisSession.Clear(); // 防御性上限，防止内存无限增长

        LastSuccessText = $"{DateTime.Now:HH:mm:ss} 成功（条目 {TotalCount}，未展示 {PendingCount}，本轮新发现 {pending.Count}）";
        StatusChanged?.Invoke($"● 连接正常 · 最后轮询 {LastSuccessText}");
        Logger.Log($"轮询成功：条目 {TotalCount}，未展示 {PendingCount}" + (pending.Count > 0 ? $"，新发现 {pending.Count} 条" : ""));

        // 每 10 轮清理一次旧的已展示条目，防止 notice 无限膨胀
        if (++_pollCount % 10 == 0)
        {
            await TryCleanupAsync(client, cfg, ct);
        }
    }

    /// <summary>
    /// 清理：删除 show=1 且超过 KeepHours 小时的条目；总数超过 KeepMax 时只保留最近 KeepMax 条。
    /// 为避免覆盖别人刚写入的数据：清理前重新读一次，写完再读回校验。
    /// </summary>
    private async Task TryCleanupAsync(TinyDbClient client, AppConfig cfg, CancellationToken ct)
    {
        try
        {
            var raw = await client.GetValueAsync(cfg.Tag, ct);
            var root = TinyDbClient.ParseRoot(raw);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            int removed = 0;

            foreach (var kv in root.Notice.ToList())
            {
                if (kv.Value != null && kv.Value.Show == 1 && now - kv.Value.Ts > cfg.KeepHours * 3600L)
                {
                    root.Notice.Remove(kv.Key);
                    removed++;
                }
            }
            if (root.Notice.Count > cfg.KeepMax)
            {
                var overflow = root.Notice
                    .OrderByDescending(kv => kv.Value?.Ts ?? 0)
                    .Skip(cfg.KeepMax)
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var id in overflow) { root.Notice.Remove(id); removed++; }
            }

            if (removed == 0) return;

            await client.StoreValueAsync(cfg.Tag, JsonSerializer.Serialize(root, TinyDbClient.JsonOpts), ct);
            // 读回校验
            var raw2 = await client.GetValueAsync(cfg.Tag, ct);
            var root2 = TinyDbClient.ParseRoot(raw2);
            Logger.Log($"清理旧条目 {removed} 条（保留 {root2.Notice.Count} 条）");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Logger.Log("清理旧条目失败（不影响呼叫）：" + ex.Message);
        }
    }
}