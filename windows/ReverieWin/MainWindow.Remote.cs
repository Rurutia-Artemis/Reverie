using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReverieWin.Services;

namespace ReverieWin;

/// <summary>
/// Port of the upstream remote bridge wiring (RemoteStateBridge.swift):
/// the main window owns the bridge and turns its UI state into a <see cref="RemoteBridgeState"/>.
/// </summary>
public partial class MainWindow
{
    // Offline calibration and screenshots must never open the user's pairing store.
    private readonly Lazy<RemoteSettingsStore> _remoteSettings = new(() => new RemoteSettingsStore());
    private RemoteStateBridge? _remote;

    public RemoteSettingsStore RemoteSettings => _remoteSettings.Value;
    public RemoteStateBridge? RemoteBridge => _remote;

    private void StartRemoteBridge()
    {
        if (_remote is not null) return;
        try
        {
            _remote = new RemoteStateBridge(RemoteSettings, BuildRemoteState)
            {
                SyncContext = SynchronizationContext.Current,
            };
            _remote.Server.Log = m => System.Diagnostics.Debug.WriteLine("[remote] " + m);
            _remote.PlaybackRequested += OnRemotePlayback;
            _remote.CostPeriodRequested += OnRemoteCostPeriod;
            _remote.Start();
        }
        catch
        {
            _remote = null;
        }
    }

    private void StopRemoteBridge()
    {
        try { _remote?.Dispose(); } catch { }
        _remote = null;
    }

    private void PublishRemote()
    {
        try { _remote?.PublishNow(); } catch { }
    }

    private async void OnRemotePlayback(RemoteCommandAction action)
    {
        try
        {
            switch (action)
            {
                case RemoteCommandAction.PlayPause: await _smtc.ToggleAsync(); break;
                case RemoteCommandAction.Next: await _smtc.NextAsync(); break;
                case RemoteCommandAction.Prev: await _smtc.PreviousAsync(); break;
            }
        }
        catch { }
        await Task.Delay(450);
        PublishRemote();
    }

    private void OnRemoteCostPeriod(RemoteCostPeriod period)
    {
        ApplySpendPeriodLive(period == RemoteCostPeriod.Month);
        PublishRemote();
    }

    // ------------------------------------------------------------ state mapping

    private static double UnixUtc(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static double UnixLocal(DateTime local) =>
        new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)).ToUnixTimeSeconds();

    private static string Hex(Color c) => RemoteMedia.ToHex(c);

    private static Color WithAlpha(Color c, double alpha) =>
        Color.FromArgb((byte)Math.Clamp(Math.Round(alpha * 255), 0, 255), c.R, c.G, c.B);

    private RemoteBridgeState BuildRemoteState()
    {
        var nowLocal = DateTime.Now;
        var nowUnix = Math.Floor(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60.0) * 60.0;
        var hasTrack = !_forceIdle && !string.IsNullOrWhiteSpace(_smtc.Title);
        var otherApp = !hasTrack && !string.IsNullOrWhiteSpace(_smtc.OtherAppName);

        var music = new RemoteMusic
        {
            Phase = hasTrack ? "track" : otherApp ? "otherApp" : "idle",
            OtherAppName = otherApp ? _smtc.OtherAppName : null,
            Liked = null,
            Palette = MusicPaletteMap(hasTrack ? _album : null),
            SourceDot = "#E83A3AFF",
        };

        RemoteTrackIdentity? identity = null;
        if (hasTrack)
        {
            identity = new RemoteTrackIdentity("smtc", $"{_smtc.AppId}|{_smtc.Title}|{_smtc.Artist}");
            music.Title = _smtc.Title ?? "";
            music.Artist = _smtc.Artist ?? "";
            music.Album = _smtc.Album ?? "";
            music.SourceName = RemoteSourceName(_smtc.AppId);
            music.SourceDot = RemoteSourceDot(_smtc.AppId);
            music.PlaybackRate = 1.0;
            if (_duration > TimeSpan.Zero)
            {
                music.Playing = _playing;
                music.Elapsed = _anchorPos.TotalSeconds;
                music.ElapsedAt = UnixUtc(_anchorUtc);
                music.Duration = _duration.TotalSeconds;
            }
            else
            {
                // SMTC timeline 0/0 (netease): use the local fallback clock.
                music.Playing = _estRunning;
                music.Elapsed = _estAnchor.TotalSeconds;
                music.ElapsedAt = UnixUtc(_estUtc);
                music.Duration = 0;
            }
        }

        var lyrics = new RemoteLyrics();
        if (hasTrack && _lyrics is { Count: > 0 })
        {
            lyrics.Lines = _lyrics.Select(l => new RemoteLyricLine
            {
                T = l.Time,
                Text = l.Text ?? "",
                Tr = string.IsNullOrEmpty(l.Tr) ? null : l.Tr,
            }).ToList();
        }

        var backdrop = CurrentTint.Enabled && _hasBackdrop ? MusicBg.Source as BitmapSource : null;
        var artwork = new RemoteArtworkSource
        {
            Cover = _hdCover ?? _coverSource ?? _smtc.Cover,
            Backdrop = backdrop,
            BackdropLuminance = backdrop is null ? null : _backdropLum,
        };

        return new RemoteBridgeState
        {
            Appearance = BuildRemoteAppearance(),
            Music = music,
            Lyrics = lyrics,
            Quota = BuildRemoteQuota(nowLocal, nowUnix),
            Cost = BuildRemoteCost(nowLocal, nowUnix),
            Track = identity,
            Artwork = artwork,
        };
    }

    private RemoteAppearance BuildRemoteAppearance()
    {
        var p = Palette.For(_theme);
        var colors = new Dictionary<string, string>
        {
            ["bg"] = Hex(p.Bg),
            ["text"] = Hex(p.Text),
            ["text2"] = Hex(p.Text2),
            ["text3"] = Hex(p.Text3),
            ["panelTop"] = Hex(p.PanelTop),
            ["panelBottom"] = Hex(p.PanelBottom),
            ["capsuleTop"] = Hex(p.CapsuleTop),
            ["capsuleBottom"] = Hex(p.CapsuleBottom),
            ["ink"] = Hex(p.Ink),
            ["warn"] = Hex(p.Warn),
            ["playFill"] = Hex(p.PlayFill),
            ["playIcon"] = Hex(p.PlayIcon),
            ["bottomShade"] = Hex(p.BottomShade),
            ["like"] = Hex(p.Like),
            ["textOnCover"] = Hex(WithAlpha(p.Text, p.IsLight ? 0.62 : 0.68)),
        };
        return new RemoteAppearance
        {
            Palette = new RemotePalette
            {
                Name = p.Id,
                IsLight = p.IsLight,
                Colors = colors,
                InkScale = p.InkScale,
                GlowWarm = p.IsLight ? 0.13 : 0.14,
                GlowCool = p.IsLight ? 0.11 : 0.14,
                AlbumGlow = AlbumGlowStrength(p),
                Shadow = p.IsLight ? 0.3 : 1.0,
                PanelShadow = p.PanelShadow,
            },
            CoverTint = AppSettings.CoverTint,
            MusicMiddle = (AppSettings.MusicRight == "spectrum" || AppSettings.MusicRight == "visualizer") ? "beat" : "lyrics",
            LyricsTranslation = _showTranslation,
            LyricsMode = false,
            IdleShowsQuota = AppSettings.IdleShowsQuota,
            FontScheme = AppSettings.FontScheme,
            FontWeightAdjust = AppSettings.FontWeightAdjust,
            FontBevel = AppSettings.FontBevel,
            JapaneseFont = AppSettings.JapaneseFont,
        };
    }

    private static Dictionary<string, string> MusicPaletteMap(ColorSampler.AlbumPalette? a)
    {
        var glow = a?.Glow ?? Color.FromRgb(0x7A, 0x7A, 0x86);
        var glow2 = a?.Glow2 ?? Color.FromRgb(0x33, 0x40, 0x4A);
        var ps = a?.ProgressStart ?? Color.FromRgb(0xF5, 0xF5, 0xF7);
        var pe = a?.ProgressEnd ?? Color.FromRgb(0xC7, 0xC7, 0xCC);
        var d = new Dictionary<string, string>
        {
            ["glow"] = Hex(glow),
            ["glow2"] = Hex(glow2),
            ["progressStart"] = Hex(ps),
            ["progressEnd"] = Hex(pe),
        };
        if (a?.Accent2 is Color a2) d["accent2"] = Hex(a2);
        return d;
    }

    private static string RemoteSourceName(string appId)
    {
        var id = (appId ?? "").ToLowerInvariant();
        if (id.Length == 0) return "";
        if (id.Contains("cloudmusic") || id.Contains("netease")) return "网易云音乐";
        if (id.Contains("qqmusic")) return "QQ音乐";
        if (id.Contains("spotify")) return "Spotify";
        if (id.Contains("itunes") || id.Contains("applemusic") || id.Contains("music.ui")) return "Apple Music";
        if (id.Contains("egolite")) return "ego Lite 浏览器";
        if (id.Contains("msedge") || id.Contains("microsoftedge")) return "Edge";
        if (id.Contains("chrome")) return "Chrome";
        if (id.Contains("firefox")) return "Firefox";
        if (id.Contains("bilibili")) return "哔哩哔哩";
        var name = appId ?? "";
        int slash = name.LastIndexOf('\\');
        if (slash >= 0) name = name[(slash + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name;
    }

    private static string RemoteSourceDot(string appId)
    {
        var id = (appId ?? "").ToLowerInvariant();
        if (id.Contains("itunes") || id.Contains("applemusic") || id.Contains("music.ui")) return "#FA2D48FF";
        if (id.Contains("cloudmusic") || id.Contains("netease")) return "#E83A3AFF";
        return "#8E8E93FF";
    }

    // ------------------------------------------------------------ quota

    private RemoteQuota BuildRemoteQuota(DateTime nowLocal, double nowUnix)
    {
        var p = Palette.For(_theme);
        var q = new RemoteQuota
        {
            Now = nowUnix,
            ShowUsed = AppSettings.QuotaShowUsed,
            StaleAfter = _quotaStore.StaleAfter.TotalSeconds,
        };
        if(!AppSettings.UsageEnabled)
        {
            q.Status="unavailable";
            q.Reason=Sk.L("已关闭用量","Usage disabled");
            return q;
        }
        if (_lastUsage.At == DateTime.MinValue && _usageGroups.Count == 0)
        {
            q.Status = "unavailable";
            q.Reason = Sk.L("正在读取额度…", "Reading limits…");
            return q;
        }
        q.Status = "ok";

        // Android only accepts the Claude / Codex provider names.
        // Only send actual quota data for these two services.
        var claude = _allGroups.FirstOrDefault(g => g.Key == "claude" && !g.SharedPool);
        var codex = _allGroups.FirstOrDefault(g => g.Key == "codex");
        AddQuotaCards(q, claude, "Claude", p.IsLight);
        AddQuotaCards(q, codex, "Codex", p.IsLight);
        if (q.Cards.Count > 6) q.Cards = q.Cards.Take(6).ToList();

        DateTime? newest = null;
        foreach (var (key, name) in new[] { ("claude", "Claude"), ("codex", "Codex") })
        {
            if (_quotaStore.UpdatedAt(key) is { } ua)
            {
                q.ProviderUpdatedAt[name] = UnixLocal(ua);
                if (newest is null || ua > newest) newest = ua;
            }
            var stale = _quotaStore.StaleMinutes(key, nowLocal);
            if (stale is { } sm) q.Stale[name] = sm;
            var problem = _quotaStore.Problem(key);
            if (problem is not null && (problem.NeedsUser || stale is not null))
                q.Problems[name] = problem.ShortText();
            var plan = _quotaStore.PlanBadge(key);
            if (!string.IsNullOrWhiteSpace(plan)) q.Plans[name] = plan;
        }
        if (newest is null && _lastUsage.At > DateTime.MinValue) newest = _lastUsage.At;
        if (newest is { } updated)
        {
            q.UpdatedAt = UnixLocal(updated);
            q.UpdatedMinutes = (int)Math.Max(0, Math.Floor((nowLocal - updated).TotalMinutes));
        }
        return q;
    }

    private void AddQuotaCards(RemoteQuota q, UsageGroup? g, string provider, bool isLight)
    {
        if (g is null) return;
        foreach (var card in g.Cards.Take(4))
        {
            var rc = new RemoteQuotaCard
            {
                Id = card.Id,
                Provider = provider,
                Title = card.Title,
                Kind = RemoteQuotaKinds.Missing,
            };
            var (c1, c2) = QuotaColorsOf(card, isLight);
            rc.Colors = new List<string> { Hex(c1), Hex(c2) };
            switch (card.Kind)
            {
                case QuotaValueKind.Percent:
                    rc.Kind = RemoteQuotaKinds.Percent;
                    rc.Used = card.Used;
                    rc.WindowMinutes = card.WindowMinutes;
                    rc.ResetsAt = card.ResetsAt is { } r ? UnixLocal(r) : null;
                    break;
                case QuotaValueKind.Balance:
                    rc.Kind = RemoteQuotaKinds.Balance;
                    rc.Amount = card.Amount;
                    rc.Unit = card.Unit;
                    break;
            }
            q.Cards.Add(rc);
        }
    }

    // ------------------------------------------------------------ cost

    private static readonly (Color C1, Color C2)[] ClaudeCostPalette =
    {
        (Color.FromRgb(0xFF, 0x5A, 0x36), Color.FromRgb(0xFF, 0x9A, 0x6E)),
        (Color.FromRgb(0xFF, 0x95, 0x00), Color.FromRgb(0xFF, 0xC8, 0x62)),
        (Color.FromRgb(0xFF, 0x2D, 0x6F), Color.FromRgb(0xFF, 0x7A, 0xA2)),
        (Color.FromRgb(0xE0, 0x78, 0x5A), Color.FromRgb(0xF4, 0xB2, 0x99)),
    };

    private static readonly (Color C1, Color C2)[] CodexCostPalette =
    {
        (Color.FromRgb(0x2F, 0x7B, 0xFF), Color.FromRgb(0x64, 0xD2, 0xFF)),
        (Color.FromRgb(0x5E, 0x5C, 0xE6), Color.FromRgb(0xA5, 0xA3, 0xFF)),
        (Color.FromRgb(0x1F, 0xCF, 0x94), Color.FromRgb(0x7C, 0xF2, 0xC8)),
        (Color.FromRgb(0x14, 0xB8, 0xC8), Color.FromRgb(0x7E, 0xE8, 0xF0)),
    };

    private static readonly string[] WeekdayShortEn = { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };

    private RemoteCost BuildRemoteCost(DateTime nowLocal, double nowUnix)
    {
        var today = DateTime.Today;
        var first = _spendMonth ? new DateTime(today.Year, today.Month, 1) : today.AddDays(-6);
        var days = new List<int>();
        for (var d = first; d <= today; d = d.AddDays(1))
            days.Add(d.Year * 10000 + d.Month * 100 + d.Day);
        var labels = new List<string>();
        for (int i = 0; i < days.Count; i++)
        {
            int left = days.Count - 1 - i;
            if (left == 0)
            {
                labels.Add(Sk.L("今天", "Today"));
                continue;
            }
            var day = first.AddDays(i);
            if (_spendMonth)
                labels.Add((day.Day == 1 || day.Day % 5 == 0) && left >= 3 ? day.Day.ToString(CultureInfo.InvariantCulture) : "");
            else
                labels.Add(Sk.L(_dayNames[(int)day.DayOfWeek], WeekdayShortEn[(int)day.DayOfWeek]));
        }

        var c = new RemoteCost
        {
            Period = _spendMonth ? "month" : "week",
            Days = days,
            DayLabels = labels,
            Scanning = AppSettings.CostScanning,
            Now = nowUnix,
        };
        if(!AppSettings.UsageEnabled){c.Scanning=false;return c;}
        var scan = _usage.LastScan;
        c.Providers.Add(BuildRemoteCostProvider(CostProvider.Claude, "Claude", scan, days, ClaudeCostPalette));
        c.Providers.Add(BuildRemoteCostProvider(CostProvider.Codex, "Codex", scan, days, CodexCostPalette));
        if (AppSettings.CostScanAt is { } at)
        {
            c.UpdatedAt = UnixLocal(at);
            c.UpdatedMinutes = (int)Math.Max(0, Math.Floor((nowLocal - at).TotalMinutes));
        }
        return c;
    }

    private static RemoteCostProvider BuildRemoteCostProvider(
        CostProvider prov, string name, CostScanResult? scan, List<int> days, (Color C1, Color C2)[] palette)
    {
        var index = new Dictionary<int, int>();
        for (int i = 0; i < days.Count; i++) index[days[i]] = i;
        var daily = new double[days.Count];
        var byModel = new Dictionary<string, (double Usd, long Tokens)>(StringComparer.Ordinal);
        if (scan is not null)
        {
            foreach (var row in scan.Rows)
            {
                if (row.Provider != prov) continue;
                if (!index.TryGetValue(row.Day, out var i)) continue;
                daily[i] += row.Usd;
                var cur = byModel.TryGetValue(row.Model, out var v) ? v : (0.0, 0L);
                byModel[row.Model] = (cur.Item1 + row.Usd, cur.Item2 + row.Tokens);
            }
        }
        var models = byModel.Select(kv => (Model: kv.Key, kv.Value.Usd, kv.Value.Tokens))
            .OrderByDescending(x => x.Usd).ThenBy(x => x.Model, StringComparer.Ordinal).ToList();
        var result = new RemoteCostProvider { Name = name, Daily = daily.ToList() };
        int top = models.Count > 4 ? 3 : models.Count;
        for (int i = 0; i < top; i++)
        {
            var m = models[i];
            result.Models.Add(new RemoteCostModel
            {
                Id = m.Model,
                Name = Pricing.DisplayName(m.Model),
                Usd = m.Usd,
                Tokens = m.Tokens,
                Colors = new List<string> { Hex(palette[i].C1), Hex(palette[i].C2) },
            });
        }
        if (models.Count > 4)
        {
            var rest = models.Skip(3).ToList();
            result.Models.Add(new RemoteCostModel
            {
                Id = "other",
                Name = Sk.L($"其他 {rest.Count} 个", $"{rest.Count} others"),
                Usd = rest.Sum(x => x.Usd),
                Tokens = rest.Sum(x => x.Tokens),
                Colors = new List<string> { Hex(palette[3].C1), Hex(palette[3].C2) },
            });
        }
        result.Total = models.Sum(x => x.Usd);
        return result;
    }
}
