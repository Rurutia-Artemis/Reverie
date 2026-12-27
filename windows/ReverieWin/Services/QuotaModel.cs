using System.Globalization;

namespace ReverieWin.Services;

/// <summary>Port of the Swift view-model shape <c>QuotaCard.Value</c>.</summary>
public enum QuotaValueKind
{
    Percent,
    Balance,
    Missing,
}

public sealed class QuotaCard
{
    public string Id = "";
    public string ProviderKey = "";
    public string Title = "";
    public QuotaValueKind Kind = QuotaValueKind.Missing;

    // percent
    public double Used;
    public double? WindowMinutes;
    public DateTime? ResetsAt;

    // balance
    public double Amount;
    public string Unit = "";

    /// <summary>Force a non-ring variable (e.g. a missing "余额" line) to show in the legend.</summary>
    public bool ForceRow;
    public bool IsRing => !ForceRow && Kind != QuotaValueKind.Balance;
    public double Remaining => Math.Clamp(100.0 - Math.Clamp(Used, 0, 100), 0, 100);

    /// <summary>Upstream QuotaCard.pace(now:): running fast when more is spent than the clock implies.</summary>
    public bool? Fast(DateTime now)
    {
        if (Kind != QuotaValueKind.Percent) return null;
        if (WindowMinutes is not { } window) return null;
        if (window < 1 || window > 525600) return null;
        if (ResetsAt is not { } resetsAt) return null;
        var minutes = (resetsAt - now).TotalMinutes;
        if (!(minutes > 0)) return null;
        var expectedRemaining = Math.Clamp(minutes / window, 0, 1) * 100.0;
        return expectedRemaining - (100.0 - Math.Clamp(Used, 0, 100)) > 5.0;
    }
}

public static class QuotaNumbers
{
    public static string Percent(double value)
        => ((int)Math.Round(Math.Clamp(value, 0, 100), MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);

    /// <summary>Upstream balance text: integer if whole or &gt;= 100, else one decimal, no currency symbol.</summary>
    public static string Balance(double amount)
    {
        var rounded = Math.Round(amount);
        if (Math.Abs(amount - rounded) < 1e-9 || Math.Abs(amount) >= 100)
            return ((long)rounded).ToString(CultureInfo.InvariantCulture);
        return amount.ToString("0.0", CultureInfo.InvariantCulture);
    }
}

/// <summary>Upstream TimeText helpers (reset / left / ago).</summary>
public static class QuotaTime
{
    private static readonly string[] Weekdays = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };

    public static string Reset(DateTime? at, DateTime now, bool sh)
    {
        if (at is not { } resetsAt) return "";
        if (resetsAt <= now) return Sk.Tr("已过重置时间","Reset due");
        var minutes = Math.Floor((resetsAt - now).TotalMinutes);
        if (minutes < 1) return Sk.Tr("快重置了","Reset soon");
        if (minutes < 720)
        {
            var h = (int)(minutes / 60);
            var m = (int)(minutes % 60);
            return sh ? $"{h}:{m:00}" : Sk.Tr($"{h}:{m:00} 后重置",$"Reset in {h}:{m:00}");
        }
        return Sk.Tr($"{Weekdays[(int)resetsAt.DayOfWeek]} {resetsAt:HH:mm}",resetsAt.ToString("ddd HH:mm", CultureInfo.InvariantCulture));
    }

    public static string Left(DateTime until, DateTime now)
    {
        var minutes = Math.Max(0, (int)Math.Floor((until - now).TotalMinutes));
        if (minutes >= 1440) return Sk.Tr($"{minutes / 1440} 天 {minutes % 1440 / 60} 小时",$"{minutes / 1440}d {minutes % 1440 / 60}h");
        if (minutes >= 60) return Sk.Tr($"{minutes / 60} 小时 {minutes % 60} 分",$"{minutes / 60}h {minutes % 60}m");
        return Sk.Tr($"{minutes} 分钟",$"{minutes}m");
    }

    public static string Ago(int minutes)
    {
        if (minutes < 0) return Sk.Tr("未知时间","Unknown");
        return minutes < 1 ? AgoBare(minutes) : AgoBare(minutes) + Sk.Tr("前"," ago");
    }

    /// <summary>Same as Ago without the trailing 前 (used after 已过期 / 数据停在).</summary>
    public static string AgoBare(int minutes)
    {
        if (minutes < 1) return Sk.Tr("刚刚","just now");
        if (minutes < 60) return Sk.Tr($"{minutes} 分钟",$"{minutes}m");
        if (minutes < 2880) return Sk.Tr($"{minutes / 60} 小时",$"{minutes / 60}h");
        return Sk.Tr($"{minutes / 1440} 天",$"{minutes / 1440}d");
    }

    /// <summary>Local next Monday 00:00 (our weekly budget window).</summary>
    public static DateTime NextMonday(DateTime now)
    {
        int daysFromMonday = ((int)now.DayOfWeek + 6) % 7;
        return now.Date.AddDays(7 - daysFromMonday);
    }
}

/// <summary>Upstream QuotaLayout.widths / rings.</summary>
public static class QuotaLayout
{
    public static (double[] Widths, double LeadingInset) Widths(IReadOnlyList<int> itemCounts, double available, double gap)
    {
        int count = itemCounts.Count;
        if (count <= 0) return (Array.Empty<double>(), 0);
        var basis = itemCounts.Select(n => n <= 1 ? 520.0 : 720.0).ToArray();
        var room = Math.Max(0, available - gap * (count - 1));
        double total = basis.Sum();
        bool capped = total * 1.6 <= room;
        var widths = basis.Select(w => Math.Floor(capped ? w * 1.6 : w / total * room)).ToArray();
        if (!capped) widths[^1] += room - widths.Sum();
        var sum = widths.Sum() + gap * (count - 1);
        var inset = Math.Max(0, Math.Floor((available - sum) / 2));
        return (widths, inset);
    }

    public static (double Outer, double Line, double Step) Rings(int count) => MacUI.Rings(count);

    // Reference Codex tile (quota.zh.png): a 262 centreline plus a 56 stroke at
    // 70% on a 480-high card. Keep that footprint even when Credits is absent.
    // Concentric rings still reserve the original legend space and scale with width.
    internal static (double Center, double Line, double Step, double Frame, double Inner)
        TileRings(int count, double width, bool hasBalance = false)
    {
        var m = Rings(count);
        double room = width - 56 - 28 - 300 - (hasBalance ? 60 : 0);
        double k = count <= 1 ? .7 : Math.Clamp(room / (m.Outer + m.Line), .7, 1);
        return (m.Outer * k, m.Line * k, m.Step * k, (m.Outer + m.Line) * k,
            (m.Outer - Math.Max(0, count - 1) * m.Step - m.Line) * k);
    }
}
