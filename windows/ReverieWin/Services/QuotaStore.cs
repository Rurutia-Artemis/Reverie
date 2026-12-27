namespace ReverieWin.Services;

/// <summary>Polls local CLIs and enabled extra providers for quota, keeping last-known values across failures.</summary>
public sealed class QuotaStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, List<QuotaItem>> _items = new();
    private List<QuotaItem>? _sharedClaude;
    private readonly Dictionary<string, DateTime> _updatedAt = new();
    private readonly Dictionary<string, QuotaProblem> _problems = new();
    private readonly Dictionary<string, string?> _plans = new();
    private readonly HashSet<string> _inFlight = new();
    private readonly Dictionary<string,int> _versions = new();

    public void Invalidate(string provider)
    {
        lock (_gate)
        {
            _versions[provider] = _versions.GetValueOrDefault(provider) + 1;
            _inFlight.Remove(provider);
            _items.Remove(provider);
            if (provider == "antigravity") _sharedClaude = null;
            _plans.Remove(provider);
            _updatedAt.Remove(provider);
            _problems.Remove(provider);
        }
    }

    private DateTime _lastAttempt = DateTime.MinValue;

    public event Action? Changed;

    public int IntervalMinutes
    {
        get { var v = AppSettings.QuotaRefreshMinutes; return v is 2 or 5 or 10 or 15 ? v : 5; }
    }

    public TimeSpan StaleAfter => TimeSpan.FromMinutes(Math.Max(15, IntervalMinutes * 3));

    public List<QuotaItem>? Items(string provider)
    {
        lock (_gate) return _items.TryGetValue(provider, out var v) ? v.ToList() : null;
    }

    /// <summary>Antigravity's Claude/GPT pool, separate from native Claude Code and the Gemini items.</summary>
    public (List<QuotaItem> Items, DateTime UpdatedAt, QuotaProblem? Problem)? SharedClaude()
    {
        lock (_gate)
        {
            if (_sharedClaude is not { Count: > 0 } || !_updatedAt.TryGetValue("antigravity", out var at)) return null;
            return (_sharedClaude.Select(item => item.Copy()).ToList(), at, _problems.GetValueOrDefault("antigravity")?.Copy());
        }
    }

    public QuotaProblem? Problem(string provider)
    {
        lock (_gate) return _problems.TryGetValue(provider, out var p) ? p : null;
    }

    // A missing native Claude CLI is expected when this PC uses the shared
    // Claude/GPT pool. Keep the two sources distinct until agy has answered.
    internal (bool Reading, QuotaProblem? Problem) MissingStatus(string provider)
    {
        lock (_gate)
        {
            var problem = _problems.GetValueOrDefault(provider);
            if (_inFlight.Contains(provider)) return (true, null);
            if (provider == "claude" && problem?.Kind == "cliMissing")
            {
                if (_inFlight.Contains("antigravity")) return (true, null);
                if (_problems.GetValueOrDefault("antigravity") is { Kind: not "cliMissing" } ag)
                    return (false, ag);
            }
            return (false, problem);
        }
    }

    // A presentation choice for this PC only. Keep CLI state, cost records and
    // the remote Claude Code protocol independent of the shared pool.
    internal sealed record PanelReading(List<QuotaItem>? Items, bool Shared, QuotaProblem? Problem, int? Stale)
    {
        internal string Title(string provider) => QuotaProviders.DisplayName(provider);
    }

    internal PanelReading ForPanel(string provider, DateTime now)
    {
        lock (_gate)
        {
            var items = Items(provider);
            if (provider == "claude" && items is not { Count: > 0 } && SharedClaude() is { } shared)
            {
                var current = shared.Items.Where(i => i.ResetsAt is null || i.ResetsAt > now).ToList();
                if (current.Count > 0)
                {
                    var age = now - shared.UpdatedAt;
                    return new(current, true, shared.Problem, age > StaleAfter ? (int)age.TotalMinutes : null);
                }
            }
            return new(items, false, Problem(provider), StaleMinutes(provider, now));
        }
    }

    public string? RawPlan(string provider)
    {
        lock (_gate) return _plans.TryGetValue(provider, out var p) ? p : null;
    }

    public DateTime? UpdatedAt(string provider)
    {
        lock (_gate) return _updatedAt.TryGetValue(provider, out var at) ? at : null;
    }

    public string? PlanBadge(string provider)
    {
        string raw = provider switch
        {
            "claude" => AppSettings.ClaudePlanLabel,
            "codex" => AppSettings.CodexPlanLabel,
            "antigravity" => AppSettings.AntigravityPlanLabel,
            _ => AppSettings.ExtraPlanLabels.TryGetValue(provider, out var v) ? v : "",
        };
        raw = (raw ?? "").Trim();
        if (raw == "-") return null;
        if (raw.Length > 0) return raw;
        return RawPlan(provider);
    }

    public int? StaleMinutes(string provider, DateTime now)
    {
        lock (_gate)
        {
            if (_updatedAt.TryGetValue(provider, out var at))
            {
                var age = now - at;
                return age > StaleAfter ? (int)Math.Max(0, Math.Floor(age.TotalMinutes)) : null;
            }
            return null;
        }
    }

    public List<string> ActiveProviders()
    {
        var list = new List<string>(QuotaProviders.Cli);
        List<string> extras;
        try { extras = AppSettings.EnabledExtraProviders.ToList(); } catch { extras = new(); }
        foreach (var e in ExtraCatalog.All)
            if (extras.Contains(e.Id)) list.Add(e.Id);
        return list;
    }

    /// <summary>Refresh when the last attempt is older than the configured interval (or when forced).</summary>
    public async Task RefreshIfOldAsync(bool force = false)
    {
        if (!force && _lastAttempt != DateTime.MinValue && DateTime.UtcNow - _lastAttempt < TimeSpan.FromMinutes(IntervalMinutes)) return;
        await RefreshAsync().ConfigureAwait(false);
    }

    public async Task RefreshAsync()
    {
        if (!AppSettings.UsageEnabled) return;
        _lastAttempt = DateTime.UtcNow;
        var tasks = new List<Task>();
        Task? antigravity = null;
        foreach (var provider in ActiveProviders())
        {
            int version;
            lock (_gate)
            {
                if (!_inFlight.Add(provider)) continue;
                version = _versions.GetValueOrDefault(provider);
            }
            var task = RunOne(provider, version);
            if (provider == "antigravity") antigravity = task;
            else tasks.Add(task);
        }
        var complete = Task.WhenAll(tasks);
        if (antigravity != null)
        {
            await Task.WhenAny(complete, antigravity).ConfigureAwait(false);
            if (tasks.Count > 0 && (!complete.IsCompleted || !antigravity.IsCompleted)) Changed?.Invoke();
            await antigravity.ConfigureAwait(false);
        }
        await complete.ConfigureAwait(false);
        Changed?.Invoke();
    }

    private async Task RunOne(string provider, int version)
    {
        QuotaFetchResult result;
        try { result = await ProbeAsync(provider).ConfigureAwait(false); }
        catch (Exception e) { result = QuotaFetchResult.Fail(QuotaProblem.Failed(e.GetType().Name)); }
        RecordProbe(provider, version, result);
    }

    internal void RecordProbe(string provider, int version, QuotaFetchResult result)
    {
        lock (_gate)
        {
            if (_versions.GetValueOrDefault(provider) != version) return;
            if (result.Problem is not null) _problems[provider] = result.Problem;
            else if (result.Items is not null)
            {
                _problems.Remove(provider);
                _items[provider] = result.Items;
                if (provider == "antigravity") _sharedClaude = result.SharedClaudeItems;
                _updatedAt[provider] = DateTime.Now;
                if (result.PlanKnown) _plans[provider] = result.Plan;
            }
            _inFlight.Remove(provider);
        }
    }

    private static async Task<QuotaFetchResult> ProbeAsync(string provider)
    {
        switch (provider)
        {
            case "claude": return await UsageProbe.ClaudeAsync().ConfigureAwait(false);
            case "codex": return await UsageProbe.CodexAsync().ConfigureAwait(false);
            case "antigravity": return await UsageProbe.AntigravityAsync().ConfigureAwait(false);
            default:
                ExtraCredential? cred = null;
                if (AppSettings.ExtraCredentials.TryGetValue(provider, out var c) && c.HasAny) cred = c;
                return await ExtraFetcher.FetchAsync(provider, cred).ConfigureAwait(false);
        }
    }

    public static List<QuotaItem> PickSelected(string provider, List<QuotaItem> items)
    {
        var explicitIds = new List<string>();
        try { explicitIds = AppSettings.QuotaSelected.Where(s => s.StartsWith(provider + ".", StringComparison.Ordinal)).ToList(); }
        catch { }
        var picked = new List<QuotaItem>();
        if (explicitIds.Count > 0)
        {
            foreach (var id in explicitIds)
            {
                var item = items.FirstOrDefault(i => i.Id == id);
                if (item is not null && !picked.Contains(item)) picked.Add(item);
            }
            if (picked.Count > 0) return picked.Take(4).ToList();
        }
        foreach (var id in QuotaSelectionDefaults(provider))
        {
            var item = items.FirstOrDefault(i => i.Id == id);
            if (item is not null && !picked.Contains(item)) picked.Add(item);
        }
        if (picked.Count > 0) return picked.Take(4).ToList();
        // New provider never seen in the selection: take its items, skipping balance for CLI providers unless nothing else exists.
        var isCli = QuotaProviders.Cli.Contains(provider);
        var candidates = isCli ? items.Where(i => !i.IsBalance).ToList() : items.ToList();
        if (candidates.Count == 0) candidates = items.ToList();
        return candidates.Take(4).ToList();
    }

    private static IEnumerable<string> QuotaSelectionDefaults(string provider) => provider switch
    {
        "claude" => new[] { "claude.fiveHour", "claude.weekly" },
        "codex" => new[] { "codex.fiveHour", "codex.weekly", "codex.credits" },
        "antigravity" => new[] { "antigravity.fiveHour", "antigravity.weekly" },
        _ => Array.Empty<string>(),
    };
}
