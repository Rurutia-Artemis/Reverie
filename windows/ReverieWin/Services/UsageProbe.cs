using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace ReverieWin.Services;

/// <summary>Asks the local CLIs for quota (ported from UsageProbe.swift / LineJSONSession.swift).</summary>
public static class UsageProbe
{
    private static string Tr(string zh, string en) => AppSettings.Language == "en" ? en : zh;

    private static string ProbeDirectory()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin", "probe");
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }

    public static string? Find(string name)
    {
        try
        {
            var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
            var exts = new[] { ".exe", ".cmd", ".bat", ".ps1", "" };
            foreach (var rawDir in paths)
            {
                var dir = rawDir.Trim().Trim('"');
                if (dir.Length == 0) continue;
                foreach (var ext in exts)
                {
                    try
                    {
                        var candidate = Path.Combine(dir, name + ext);
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch { }
                }
            }
        }
        catch { }
        try
        {
            if (name == "agy")
            {
                var agy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
                if (File.Exists(agy)) return agy;
            }
            // Microsoft Store 版 Codex 桌面应用自带 CLI：C:\Program Files\WindowsApps\OpenAI.Codex_<版本>\app\resources\codex.exe
            // （不在 PATH 上；装了命令行别名时也可能出现在 %LOCALAPPDATA%\Microsoft\WindowsApps\codex.exe）
            if (string.Equals(name, "codex", StringComparison.OrdinalIgnoreCase))
            {
                var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "codex.exe");
                if (File.Exists(alias)) return alias;
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
                if (Directory.Exists(root))
                {
                    foreach (var dir in Directory.GetDirectories(root, "OpenAI.Codex_*").OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                    {
                        var cand = Path.Combine(dir, "app", "resources", "codex.exe");
                        if (File.Exists(cand)) return cand;
                    }
                }
            }
        }
        catch { }
        return null;
    }

    private static string QuoteArg(string arg)
    {
        if (arg.Length > 0 && arg.All(ch => !char.IsWhiteSpace(ch) && ch != '"' && ch != '\\')) return arg;
        var sb = new StringBuilder("\"");
        int backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\') { backslashes++; continue; }
            if (ch == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
            }
            else
            {
                sb.Append('\\', backslashes);
                sb.Append(ch);
            }
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    private static Process? Start(string exe, IEnumerable<string> args, Dictionary<string, string>? env = null, bool stdin = false)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = stdin,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                StandardInputEncoding = stdin ? new UTF8Encoding(false) : null,
                WorkingDirectory = ProbeDirectory(),
            };
            var argList = args.ToList();
            var lower = exe.ToLowerInvariant();
            if (lower.EndsWith(".cmd") || lower.EndsWith(".bat"))
            {
                psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                psi.Arguments = "/d /s /c \"" + QuoteArg(exe) + " " + string.Join(" ", argList.Select(QuoteArg)) + "\"";
            }
            else if (lower.EndsWith(".ps1"))
            {
                psi.FileName = "powershell.exe";
                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-ExecutionPolicy");
                psi.ArgumentList.Add("Bypass");
                psi.ArgumentList.Add("-File");
                psi.ArgumentList.Add(exe);
                foreach (var a in argList) psi.ArgumentList.Add(a);
            }
            else
            {
                psi.FileName = exe;
                foreach (var a in argList) psi.ArgumentList.Add(a);
            }
            if (env is not null)
                foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
            var p = new Process { StartInfo = psi };
            if (!p.Start()) return null;
            return p;
        }
        catch { return null; }
    }

    private static void Kill(Process? p)
    {
        try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); } catch { }
        try { p?.Dispose(); } catch { }
    }

    private static async Task PumpLines(StreamReader reader, ChannelWriter<string> writer)
    {
        try
        {
            string? line;
            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) is not null)
                await writer.WriteAsync(line).ConfigureAwait(false);
        }
        catch { }
        finally { writer.TryComplete(); }
    }

    private static async Task<JsonElement?> WaitForJson(ChannelReader<string> reader, DateTime deadline, CancellationToken ct, Func<JsonElement, bool> match)
    {
        while (true)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) return null;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(remaining);
            try
            {
                if (!await reader.WaitToReadAsync(cts.Token).ConfigureAwait(false)) return null;
            }
            catch (OperationCanceledException) { return null; }
            while (reader.TryRead(out var line))
            {
                var root = J.Root(line);
                if (root is { ValueKind: JsonValueKind.Object } obj && match(obj)) return obj;
            }
        }
    }

    private static string ErrorText(JsonElement? resp)
    {
        var err = J.Get(resp, "error");
        if (err is null) return Tr("失败", "failed");
        if (err.Value.ValueKind == JsonValueKind.String) return err.Value.GetString() ?? "";
        return err.Value.GetRawText();
    }

    public static async Task<QuotaFetchResult> ClaudeAsync(CancellationToken ct = default)
    {
        var exe = Find("claude");
        if (exe is null) return QuotaFetchResult.Fail(QuotaProblem.CliMissing());
        var args = new[]
        {
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--strict-mcp-config", "--no-session-persistence", "--settings", "{\"remoteControlAtStartup\":false}",
        };
        var p = Start(exe, args, new Dictionary<string, string> { ["DISABLE_AUTOUPDATER"] = "1" }, stdin: true);
        if (p is null) return QuotaFetchResult.Fail(QuotaProblem.Failed("claude 启动失败"));
        try
        {
            var channel = Channel.CreateUnbounded<string>();
            _ = PumpLines(p.StandardOutput, channel.Writer);
            _ = p.StandardError.ReadToEndAsync();
            var deadline = DateTime.UtcNow.AddSeconds(20);

            async Task<JsonElement?> Control(string id, string requestJson)
            {
                try
                {
                    await p.StandardInput.WriteLineAsync($"{{\"type\":\"control_request\",\"request_id\":\"{id}\",\"request\":{requestJson}}}").ConfigureAwait(false);
                    await p.StandardInput.FlushAsync().ConfigureAwait(false);
                }
                catch { return null; }
                return await WaitForJson(channel.Reader, deadline, ct, j =>
                    J.Str(J.Get(j, "type")) == "control_response" && J.Str(J.Path(j, "response", "request_id")) == id).ConfigureAwait(false);
            }

            var ini = await Control("reverie-init", "{\"subtype\":\"initialize\"}").ConfigureAwait(false);
            if (ini is null) return QuotaFetchResult.Fail(QuotaProblem.Failed("claude 没有响应"));
            var iniResp = J.Get(ini, "response");
            if (J.Str(J.Get(iniResp, "subtype")) != "success") return QuotaFetchResult.Fail(QuotaProblem.Failed("initialize: " + ErrorText(iniResp)));

            var usage = await Control("reverie-usage", "{\"subtype\":\"get_usage\",\"skip_behaviors\":true}").ConfigureAwait(false);
            if (usage is null) return QuotaFetchResult.Fail(QuotaProblem.Failed("get_usage 没有响应"));
            var r = J.Get(usage, "response");
            if (J.Str(J.Get(r, "subtype")) != "success" || J.Get(r, "response") is not { ValueKind: JsonValueKind.Object } body)
                return QuotaFetchResult.Fail(QuotaProblem.Failed("get_usage: " + ErrorText(r)));
            return QuotaParse.Claude(body);
        }
        finally { Kill(p); }
    }

    public static async Task<QuotaFetchResult> CodexAsync(CancellationToken ct = default)
    {
        var exe = Find("codex");
        if (exe is null) return QuotaFetchResult.Fail(QuotaProblem.CliMissing());
        var p = Start(exe, new[] { "-s", "read-only", "-a", "never", "app-server" }, stdin: true);
        if (p is null) return QuotaFetchResult.Fail(QuotaProblem.Failed("codex 启动失败"));
        try
        {
            var channel = Channel.CreateUnbounded<string>();
            _ = PumpLines(p.StandardOutput, channel.Writer);
            _ = p.StandardError.ReadToEndAsync();
            var deadline = DateTime.UtcNow.AddSeconds(15);

            async Task<JsonElement?> Rpc(int id, string method, string? paramsJson = null)
            {
                try
                {
                    var msg = paramsJson is null
                        ? $"{{\"id\":{id},\"method\":\"{method}\"}}"
                        : $"{{\"id\":{id},\"method\":\"{method}\",\"params\":{paramsJson}}}";
                    await p.StandardInput.WriteLineAsync(msg).ConfigureAwait(false);
                    await p.StandardInput.FlushAsync().ConfigureAwait(false);
                }
                catch { return null; }
                return await WaitForJson(channel.Reader, deadline, ct, j => J.Num(J.Get(j, "id")) == id).ConfigureAwait(false);
            }

            var ini = await Rpc(1, "initialize", "{\"clientInfo\":{\"name\":\"reverie\",\"version\":\"1.0\"}}").ConfigureAwait(false);
            if (ini is null) return QuotaFetchResult.Fail(QuotaProblem.Failed("codex 没有响应"));
            if (J.Get(ini, "error") is { } initErr) return QuotaFetchResult.Fail(QuotaProblem.Failed("initialize: " + (initErr.ValueKind == JsonValueKind.String ? initErr.GetString() : initErr.GetRawText())));
            try
            {
                await p.StandardInput.WriteLineAsync("{\"method\":\"initialized\"}").ConfigureAwait(false);
                await p.StandardInput.FlushAsync().ConfigureAwait(false);
            }
            catch { }

            var m = await Rpc(2, "account/rateLimits/read").ConfigureAwait(false);
            if (m is null) return QuotaFetchResult.Fail(QuotaProblem.Failed("rateLimits 没有响应"));
            if (J.Get(m, "error") is { ValueKind: JsonValueKind.Object } err)
            {
                var text = J.Str(J.Get(err, "message")) ?? err.GetRawText();
                var lower = text.ToLowerInvariant();
                if (new[] { "login", "log in", "sign in", "auth", "unauthorized" }.Any(lower.Contains))
                    return QuotaFetchResult.Fail(QuotaProblem.NotLoggedIn());
                return QuotaFetchResult.Fail(QuotaProblem.Failed(text));
            }
            if (J.Get(m, "result") is not { ValueKind: JsonValueKind.Object } result)
                return QuotaFetchResult.Fail(QuotaProblem.Failed("rateLimits 返回为空"));
            return QuotaParse.Codex(result);
        }
        finally { Kill(p); }
    }

    public static async Task<QuotaFetchResult> AntigravityAsync(CancellationToken ct = default)
    {
        var exe = Find("agy");
        if (exe is null) return QuotaFetchResult.Fail(QuotaProblem.CliMissing());
        return await RetryAntigravityAsync(() => ReadAntigravityAsync(exe, ct), ct, 1800, 15000).ConfigureAwait(false);
    }

    internal static async Task<QuotaFetchResult> RetryAntigravityAsync(
        Func<Task<QuotaFetchResult>> read, CancellationToken ct, params int[] delays)
    {
        var result = await read().ConfigureAwait(false);
        // A startup/network failure should not leave both tiles empty for an
        // entire refresh interval. Never retry an account or region restriction.
        foreach (var delay in delays)
        {
            if (result.Problem?.Kind != "failed" || ct.IsCancellationRequested) break;
            await Task.Delay(delay, ct).ConfigureAwait(false);
            result = await read().ConfigureAwait(false);
        }
        return result;
    }

    private static async Task<QuotaFetchResult> ReadAntigravityAsync(string exe, CancellationToken ct)
    {
        var p = Start(exe, new[] { "usage", "--json" });
        if (p is null) return QuotaFetchResult.Fail(QuotaProblem.Failed("agy 启动失败"));
        var output = p.StandardOutput.ReadToEndAsync();
        var errors = p.StandardError.ReadToEndAsync();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                await Task.WhenAll(output, errors).WaitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Kill(p);
                return QuotaFetchResult.Fail(QuotaProblem.Failed("agy usage 超时"));
            }
            var text = await output.ConfigureAwait(false);
            int exitCode;
            try { exitCode = p.ExitCode; } catch { exitCode = -1; }
            if (exitCode != 0)
            {
                var error = (await errors.ConfigureAwait(false)) + text;
                if (error.Contains("403") && error.Contains("location", StringComparison.OrdinalIgnoreCase))
                    return QuotaFetchResult.Fail(QuotaProblem.RegionUnavailable());
                if (error.Contains("login", StringComparison.OrdinalIgnoreCase) || error.Contains("not logged", StringComparison.OrdinalIgnoreCase)
                    || error.Contains("unauthenticated",StringComparison.OrdinalIgnoreCase))
                    return QuotaFetchResult.Fail(QuotaProblem.NotLoggedIn());
                return QuotaFetchResult.Fail(QuotaProblem.Failed($"agy usage (exit {exitCode})"));
            }
            if (J.Root(text) is { ValueKind: JsonValueKind.Object } whole) return QuotaParse.Antigravity(whole);
            var lines = text.Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                var root = J.Root(lines[i]);
                if (root is not { ValueKind: JsonValueKind.Object } obj) continue;
                var r = QuotaParse.Antigravity(obj);
                if (r.Problem is not null && exitCode != 0) return QuotaFetchResult.Fail(QuotaProblem.NotLoggedIn());
                return r;
            }
            return QuotaFetchResult.Fail(exitCode != 0 ? QuotaProblem.NotLoggedIn() : QuotaProblem.Failed("agy usage 没有输出 JSON"));
        }
        finally { Kill(p); }
    }
}
