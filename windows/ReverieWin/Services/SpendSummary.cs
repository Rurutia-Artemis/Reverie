namespace ReverieWin.Services;

// Keep native amounts separate. A comparison or chart always has a single unit.
internal readonly record struct SpendSummary(decimal Yuan, decimal Dollars, bool UsdOnly = false, decimal? TokenCount = null)
{
    public bool CountsTokens => TokenCount.HasValue;
    public bool Mixed => Yuan != 0 && Dollars != 0;
    public string Currency => CountsTokens ? UsageBucket.TokenUnit : Yuan == 0 && (Dollars != 0 || UsdOnly) ? "USD" : "CNY";
    public decimal Primary => TokenCount ?? (Currency == "USD" ? Dollars : Yuan);
    public string Symbol => CountsTokens ? "" : Currency == "USD" ? "$" : "¥";

    public static SpendSummary Sum(IEnumerable<UsageBucket> sources, Func<UsageBucket, decimal> amount)
    {
        decimal cny = 0, usd = 0;
        decimal? tokens = null;
        bool hasYuan = false, hasUsd = false;
        foreach (var b in sources)
        {
            if (b.CountsTokens) { tokens = (tokens ?? 0) + amount(b); continue; }
            if (b.Currency == "CNY") { cny += amount(b); hasYuan = true; }
            if (b.Currency == "USD") { usd += amount(b); hasUsd = true; }
            if (b.OtherUsd is { } extra) { usd += amount(extra); hasUsd = true; }
        }
        if (tokens.HasValue && (hasYuan || hasUsd))
            throw new InvalidOperationException("Token counts and account balances require separate charts.");
        return new(cny, usd, hasUsd && !hasYuan, tokens);
    }

    public static double? WeekChange(UsageBucket[] sources)
    {
        var current = Sum(sources, b => b.WeekCost);
        var previous = Sum(sources, b => b.PrevWeekCost);
        if (previous.Primary <= 0 || current.Mixed || previous.Mixed ||
            (current.Primary != 0 && current.Currency != previous.Currency)) return null;
        return (double)(current.Primary / previous.Primary - 1);
    }
}
