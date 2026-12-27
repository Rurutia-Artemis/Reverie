#if CALIBRATION
using ReverieWin.Services;

namespace ReverieWin;

internal static class SharedQuotaChecks
{
    internal static void Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            checks++;
        }
        const string gemini = """
            {"name":"Gemini Models","buckets":[
              {"id":"gemini-weekly","window":"weekly","remaining_fraction":0.68,"reset_time":1800000000},
              {"id":"gemini-5h","window":"5h","remaining_fraction":0.81,"reset_time":1799900000000}]}
            """;
        const string shared = """
            {"name":"Claude and GPT models","buckets":[
              {"id":"3p-weekly","window":"weekly","remaining_fraction":0.69748,"reset_time":"2026-12-24T12:34:56Z"},
              {"id":"3p-5h","window":"5h","remaining_fraction":"0.89033","reset_time":"2026-12-21T05:00:00+08:00"},
              {"id":"3p-5h","window":"5h","remaining_fraction":0.01}]}
            """;
        static QuotaFetchResult Parse(string groups) => QuotaParse.Antigravity(
            J.Root("{\"status\":\"SUCCESS\",\"data\":{\"groups\":[" + groups + "]}}"));
        var both = QuotaParse.Antigravity(J.Root("{\"status\":\"SUCCESS\",\"command\":{\"data\":{" +
            "\"plan_tier\":{\"name\":\"Pro\"},\"groups\":[" + shared + "," + gemini + "]}}}"));
        var store = new QuotaStore();
        const string ag = "antigravity";
        var offline = new QuotaStore();
        offline.RecordProbe("claude", 0, QuotaFetchResult.Fail(QuotaProblem.CliMissing()));
        offline.RecordProbe(ag, 0, Parse(""));
        Check(offline.MissingStatus("claude").Problem?.Kind == "failed", "An empty AG response should not require installing Claude");
        offline.RecordProbe(ag, 0, both);
        offline.RecordProbe(ag, 0, Parse(""));
        Check(offline.SharedClaude()?.Items.Count == 2 && offline.Items(ag)?.Count == 2,
            "Empty success cannot wipe the last valid reading");
        int calls = 0;
        var recovered = UsageProbe.RetryAntigravityAsync(
            () => Task.FromResult(++calls==1 ? Parse("") : both), default, 0).GetAwaiter().GetResult();
        Check(calls==2 && recovered.SharedClaudeItems?.Count==2 && recovered.Items?.Count==2, "Transient error recovers both pools");
        calls=0;
        recovered = UsageProbe.RetryAntigravityAsync(
            () => Task.FromResult(++calls<3 ? QuotaFetchResult.Fail(QuotaProblem.Failed("timeout")) : both),
            default, 0, 0).GetAwaiter().GetResult();
        Check(calls==3 && recovered.SharedClaudeItems?.Count==2 && recovered.Items?.Count==2,"Recovery after two timeouts");
        foreach (var p in new[]{QuotaProblem.NotLoggedIn(), QuotaProblem.RegionUnavailable(), QuotaProblem.CliMissing(), QuotaProblem.Failed("timeout")})
        {
            calls=0;
            UsageProbe.RetryAntigravityAsync(() => { calls++; return Task.FromResult(QuotaFetchResult.Fail(p)); },
                default, 0).GetAwaiter().GetResult();
            Check(calls == (p.Kind=="failed" ? 2 : 1), "Bound retry count for " + p.Kind);
        }
        Check(store.SharedClaude() is null, "No invented shared quota before the first refresh");
        store.RecordProbe(ag, 0, both);
        var g = store.Items(ag) ?? throw new InvalidOperationException("Missing Gemini");
        Check(g.Select(i => i.Id).SequenceEqual(["antigravity.fiveHour","antigravity.weekly"]) &&
            g.All(i => i.Provider == ag) && store.RawPlan(ag) == "Pro", "Gemini identity and plan");
        Check(Math.Abs(g[0].UsedPercent - 19) < 1e-7 && Math.Abs(g[1].UsedPercent - 32) < 1e-7 &&
            g[0].ResetsAt == DateTimeOffset.FromUnixTimeSeconds(1799900000).LocalDateTime &&
            g[1].ResetsAt == DateTimeOffset.FromUnixTimeSeconds(1800000000).LocalDateTime, "Gemini fractions and resets");
        var snapshot = store.SharedClaude() ?? throw new InvalidOperationException("Missing shared pool");
        var sample = new DateTimeOffset(2026,12,21,0,0,0,TimeSpan.FromHours(8)).LocalDateTime;
        var local = store.ForPanel("claude", sample);
        Check(local.Shared && local.Title("claude") == "Claude" && local.Items?.Count == 2 &&
            store.ForPanel("codex", sample).Items is null, "Local fallback is identified and isolated from Codex");
        Check(store.ForPanel("claude", sample.AddHours(6)).Items is [{ Id: "claude.weekly" }] &&
            !store.ForPanel("claude", sample.AddDays(7)).Shared, "Expired shared windows are hidden");
        store.RecordProbe("claude", 0, QuotaFetchResult.Ok(
            [QuotaItem.PercentItem("claude.weekly", "claude", "Weekly", 10, 10080, null)], "Max"));
        Check(store.ForPanel("claude", sample) is { Shared:false, Items:[{ UsedPercent:10 }] }
            && store.SharedClaude()?.Items.Count == 2, "Native Claude takes precedence without mixing pools");
        store.Invalidate("claude");
        Check(store.ForPanel("claude", sample).Shared, "Independent shared pool survives native logout");
        var s = snapshot.Items;
        Check(snapshot.UpdatedAt == store.UpdatedAt(ag) && snapshot.Problem is null, "One fetch timestamp");
        Check(s.Select(i => i.Id).SequenceEqual(["claude.fiveHour","claude.weekly"]) &&
            s.All(i => i.Provider == "claude") && store.Items("claude") is null, "Separate deduplicated shared windows");
        Check(s[0].WindowMinutes == 300 && Math.Abs(s[0].UsedPercent - 10.967) < 1e-7 &&
            s[0].ResetsAt == new DateTimeOffset(2026,12,21,5,0,0,TimeSpan.FromHours(8)).LocalDateTime, "Shared five-hour reset");
        Check(s[1].WindowMinutes == 10080 && Math.Abs(s[1].UsedPercent - 30.252) < 1e-7 &&
            s[1].ResetsAt == new DateTimeOffset(2026,12,24,12,34,56,TimeSpan.Zero).LocalDateTime, "Shared weekly reset");
        s[0].UsedPercent = 99;
        s.Clear();
        Check(store.SharedClaude() is { } copy && copy.Items.Count == 2 &&
            Math.Abs(copy.Items[0].UsedPercent - 10.967) < 1e-7, "Mutating a snapshot cannot change the next read");
        store.RecordProbe("claude", 1, QuotaFetchResult.Ok(
            [QuotaItem.PercentItem("claude.weekly","claude","Weekly",83,10080,null)], "Max"));
        store.RecordProbe(ag, 0, QuotaFetchResult.Fail(QuotaProblem.Failed("timeout")));
        Check(store.SharedClaude() is { } failed && failed.Items.Count == 2 && failed.UpdatedAt == snapshot.UpdatedAt &&
            failed.Problem?.Message == "timeout", "Failure retains last known shared quota and its timestamp");
        Check(store.Items("claude") is [{ UsedPercent: 83 }] && store.RawPlan("claude") == "Max" &&
            store.Problem("claude") is null, "Native Claude is independent");
        store.RecordProbe(ag, 0, Parse(gemini));
        Check(store.SharedClaude() is null && store.Items(ag)?.Count == 2, "A successful Gemini-only response clears shared quota");
        store.RecordProbe(ag, 0, Parse(shared));
        Check(store.SharedClaude() is { } only && only.Items.Count == 2 && only.Problem is null &&
            store.Items(ag)?.Count == 0, "Shared-only account without invented Gemini items");
        store.Invalidate(ag);
        store.RecordProbe(ag, 0, both);
        Check(store.SharedClaude() is null && store.Items(ag) is null, "Invalidation rejects late responses");
        var filtered = Parse("""
            {"name":"Other","buckets":[{"id":"3p-weekly","window":"weekly","remaining_fraction":0.91}]},
            {"name":"Gemini Models","buckets":[{"id":"3p-5h","window":"5h","remaining_fraction":0.2}]},
            {"name":"Claude and GPT models","buckets":[
              {"id":"gemini-weekly","window":"weekly","remaining_fraction":0.2},
              {"window":"monthly","remaining_fraction":0.5},{"window":"weekly"},{"window":"5h","remaining_fraction":1.4},
              {"window":"weekly","remaining_fraction":"NaN"},{"window":"5h","remaining_fraction":0,"reset_time":0}]}
            """);
        Check(filtered.Items is { Count: 0 } &&
            filtered.SharedClaudeItems is [{ Id: "claude.fiveHour", UsedPercent: 100, ResetsAt: null }],
            "Reject ambiguous pools and invalid fractions, keep zero remaining");
        Check(QuotaParse.Antigravity(J.Root("""{"status":"SUCCESS","data":{}}""")).Problem != null &&
            QuotaParse.Antigravity(J.Root("""{"status":"ERROR","data":{"groups":[]}}""")).Problem != null,
            "Missing groups and unsuccessful responses are failures");
        Console.WriteLine($"Antigravity shared quota checks passed: {checks}");
    }
}
#endif
