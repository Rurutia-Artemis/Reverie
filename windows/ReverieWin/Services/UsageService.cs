using System.IO;
using System.Text;
using System.Text.Json;

namespace ReverieWin.Services;

/// <summary>One accounted bucket (a provider/account pair) shown on the usage page.</summary>
public sealed class UsageBucket
{
    internal const string TokenUnit = "tokens";
    internal bool CountsTokens => Currency == TokenUnit;
    public string Label = "";
    public string Model = "";
    public DateTimeOffset? ModelAt;
    public string Accent = "#5B8CFF";
    public string Currency = "CNY";
    public bool Available;
    public Dictionary<DateTime,decimal>? AccountDebits;
    public DateTime? AccountAsOf;
    public decimal CalendarWeek(DateTime today)
    {
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        return DayCosts.Where(d => d.Key >= monday && d.Key <= today).Sum(d => d.Value);
    }

    // Only the daily account ledger contributes to the total. Model events,
    // the API balance and the pets' itemized charges stay independent.
    internal UsageBucket AccountLedger(DateTime today)
    {
        var b = new UsageBucket { Label="DeepSeek", HasBalance=HasBalance, Balance=Balance,
            ReadAt=AccountAsOf ?? ReadAt, Stale=Stale };
        if (AccountDebits is null) return b;
        foreach (var (day,cost) in AccountDebits)
        {
            int age=(today-day).Days;
            if (age<0) continue;
            b.DayCosts[day]=cost;
            if (age==0) b.TodayCost=cost;
            if (age<7) { b.WeekCost+=cost; b.Last7[6-age]=(double)cost; }
            else if (age<14) b.PrevWeekCost+=cost;
        }
        b.Available=b.DayCosts.Count>0;
        return b;
    }

    public int UnpricedWeek, UnpricedMonth;
    public UsageBucket? OtherUsd;
    public bool IsEstimate;
    public decimal? ConversionRate;

    // Project a snapshot for display. Native ledgers and remote USD exports stay unchanged.
    internal UsageBucket Display(decimal rate)
    {
        if (CountsTokens || rate <= 0 || ConversionRate != null) return this;
        bool usd = Currency == "USD";
        var dollars = usd ? this : OtherUsd;
        if (dollars is null) return this;
        var copy = (UsageBucket)MemberwiseClone();
        copy.ConversionRate = rate;
        copy.IsEstimate = true;
        copy.Currency = "CNY";
        copy.OtherUsd = null;
        copy.Available |= dollars.Available;
        copy.TodayCost = (usd ? 0 : TodayCost) + dollars.TodayCost * rate;
        copy.WeekCost = (usd ? 0 : WeekCost) + dollars.WeekCost * rate;
        copy.PrevWeekCost = (usd ? 0 : PrevWeekCost) + dollars.PrevWeekCost * rate;
        if (usd) copy.Balance *= rate;
        copy.Last7 = dollars.Last7.Select((v,i) => (usd ? 0 : Last7[i]) + v * (double)rate).ToArray();
        Dictionary<K,decimal> Merge<K>(Dictionary<K,decimal> local, Dictionary<K,decimal> foreign) where K:notnull
        {
            var dest = usd ? new Dictionary<K,decimal>() : new(local);
            foreach (var (key,value) in foreign) dest[key] = dest.GetValueOrDefault(key) + rate * value;
            return dest;
        }
        copy.DayCosts = Merge(DayCosts, dollars.GeminiDayCosts);
        copy.Models = Merge(Models, dollars.Models);
        copy.MonthModels = Merge(MonthModels, dollars.MonthModels);
        return copy;
    }
    public decimal TodayCost;
    public decimal WeekCost;
    public decimal Balance;
    public bool HasBalance;
    public long TodayTokens;
    public int TodayCalls;
    public double[] Last7 = new double[7];
    public decimal PrevWeekCost;
    public Dictionary<string, decimal> Models = new();
    public Dictionary<string, decimal> MonthModels = new();

    public IEnumerable<KeyValuePair<string, decimal>> ModelBreakdown(bool month, decimal total)
    {
        var rows = (month ? MonthModels : Models).Where(x => x.Value > 0).ToList();
        var missing = total - rows.Sum(x => x.Value);
        // Conflicting event totals must not make the breakdown exceed the ledger.
        if (missing < -0.005m) return [new(Sk.Tr("明细待核对", "Check breakdown"), total)];
        if (missing >= 0.005m) rows.Add(new(Sk.Tr("未分类", "Unclassified"), missing));
        return rows.OrderByDescending(x => x.Value);
    }
    public DateTime? ReadAt;
    public bool Stale;
    internal UsageBucket StaleCopy()
    {
        var copy = (UsageBucket)MemberwiseClone();
        copy.Stale = true;
        return copy;
    }
    public Dictionary<DateTime, decimal> DayCosts = new();
    public Dictionary<DateTime, decimal> GeminiDayCosts = new();
}

public sealed class UsageSnapshot
{
    public UsageBucket Dsh = new() { Label = QuotaProviders.DisplayName("dsh"), Model = "deepseek-flash" };
    public UsageBucket Coo = new() { Label = "Coopanion" };
    public UsageBucket? Whale;
    public UsageBucket Dragon = new();
    public UsageBucket GeminiPet = new();
    public bool DragonLinked, GeminiPetLinked, DragonOverlap, GeminiPetOverlap, OverlappingLedgers;
    public UsageBucket Claude = new() { Label = QuotaProviders.DisplayName("claude"), Model = "claude", Currency = "USD" };
    public UsageBucket Antigravity = new() { Label = QuotaProviders.DisplayName("antigravity"), Model = "gemini", Currency = "USD" };
    // Legacy USD channel shared by all pets. It does not identify a Gemini pet.
    public UsageBucket Gemini = new() { Label = "Coopanion USD", Currency = "USD" };
    public UsageBucket Codex = new() { Label = QuotaProviders.DisplayName("codex"), Model = "", Currency = "USD" };
    // Standalone display series for the three session families. The cost ledgers above
    // remain in their native units for the legacy mixed page and remote consumers.
    internal readonly UsageBucket ClaudeTokens = new() { Label = "Claude", Currency = UsageBucket.TokenUnit };
    internal readonly UsageBucket GptTokens = new() { Label = "GPT", Currency = UsageBucket.TokenUnit };
    internal readonly UsageBucket GeminiTokens = new() { Label = "Gemini", Currency = UsageBucket.TokenUnit };
    public CodexReading? CodexQuota;
    public DateTime At = DateTime.MinValue;

    internal UsageSnapshot WithoutLinkedPets()
    {
        var copy=(UsageSnapshot)MemberwiseClone();
        copy.Dragon=new();
        copy.GeminiPet=new();
        copy.DragonLinked=copy.GeminiPetLinked=false;
        copy.DragonOverlap=copy.GeminiPetOverlap=copy.OverlappingLedgers=false;
        copy.Coo=Whale ?? (DragonLinked || GeminiPetLinked ? new UsageBucket { Label="Coopanion" } : Coo);
        copy.Gemini=copy.Coo.OtherUsd ?? new UsageBucket { Label="Coopanion USD", Currency="USD" };
        return copy;
    }
}

/// <summary>
/// Reads the two local bill ledgers:
///  - DSH side:      %USERPROFILE%\.dsh\.dshw-usage.json  (written by dsh-whale-widget)
///  - Coopanion side: ...\Coopanion\data\home\companion\data\usage.jsonl  (per-attempt charges)
///                    plus deepseek-usage-state.json for the live balance.
/// The Coo ledger is 100+ MB, so it is indexed incrementally into a small file in LocalAppData.
/// </summary>
public sealed class UsageService
{
    private readonly object _gate = new();
    private readonly string _dshFile;
    private readonly string _cooUsageFile;
    private readonly string _cooStateFile;
    private readonly string _indexFile;
    private readonly string _fallbackIndex;
    private readonly Lazy<CostScanner> _cost = new();

    private UsageSnapshot _last = new();
    private CostScanResult? _lastScan;

    public UsageService()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _dshFile = Path.Combine(profile, ".dsh", ".dshw-usage.json");
        _cooUsageFile = DefaultCooPath;
        _cooStateFile = Path.Combine(Path.GetDirectoryName(_cooUsageFile)!, "deepseek-usage-state.json");
        _indexFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ReverieWin", "coo-usage-index.json");
        // sandboxed launches can create files next to the exe but not inside AppData,
        // so keep a second home for the cache there.
        _fallbackIndex = Path.Combine(AppContext.BaseDirectory, "coo-usage-index.json");
    }

    internal UsageService(string cooFile, string cache) : this()
    {
        _cooUsageFile=cooFile;
        _cooStateFile=Path.Combine(Path.GetDirectoryName(cooFile)!,"deepseek-usage-state.json");
        _indexFile=_fallbackIndex=cache;
    }

    public UsageSnapshot Last
    {
        get { lock (_gate) return _last; }
    }

    public CostScanResult? LastScan
    {
        get { lock (_gate) return _lastScan; }
    }

    /// <summary>Blocking refresh; call from a background thread.</summary>
    public UsageSnapshot Refresh()
    {
        var snapshot = new UsageSnapshot { At = DateTime.Now };
        var previous = Last;
        snapshot.Dsh = ReadLocal(d => ReadDsh(d), snapshot.Dsh, previous.Dsh, snapshot.At);
        // Null enables discovery, an explicit empty string keeps this pet disconnected.
        var dragon=AppSettings.DragonLedger;
        var gemini=AppSettings.GeminiLedger;
        var dragonPath=dragon ?? PetDiscovery.Find(false);
        var geminiPath=gemini ?? PetDiscovery.Find(true);
        if (SameLedger(dragonPath,geminiPath))
        {
            if (dragon is null) dragonPath=null;
            if (gemini is null) geminiPath=null;
        }
        ReadPets(snapshot, previous, dragonPath, geminiPath);
        try { ReadSessionCosts(snapshot); } catch { }
        lock (_gate) _last = snapshot;
        return snapshot;
    }

    // A ledger can be locked or only half written during an update. Reuse an
    // immutable copy only within the same local day, so yesterday never becomes today.
    internal static UsageBucket ReadLocal(Action<UsageBucket> read, UsageBucket fresh, UsageBucket previous, DateTime now)
    {
        try
        {
            read(fresh);
            if (fresh.Available || fresh.AccountDebits?.Count > 0) fresh.ReadAt = now;
            return fresh;
        }
        catch
        {
            if ((previous.Available || previous.AccountDebits?.Count > 0) && previous.ReadAt?.Date == now.Date)
                return previous.StaleCopy();
            return new UsageBucket { Label = fresh.Label, Currency = fresh.Currency, Stale = true };
        }
    }

    // ------------------------------------------------- session cost ledgers (Antigravity etc.)

    /// <summary>
    /// Preserve source attribution for the cache and remote export. Group local Spend separately.</summary>
    private void ReadSessionCosts(UsageSnapshot snapshot)
    {
        var scan = _cost.Value.Scan();
        lock (_gate) _lastScan = scan;
        AccumulateSessions(snapshot, scan, DateTime.Today);
    }

    internal static void AccumulateSessions(UsageSnapshot snapshot, CostScanResult scan, DateTime today)
    {
        snapshot.CodexQuota = scan.LatestCodex;
        if (scan.HasAntigravitySource) snapshot.Antigravity.Available = true;
        foreach (var row in scan.Rows.Concat(scan.UnpricedTokens))
        {
            var family = row.Provider switch
            {
                // Group known model families across tools without rewriting cached source IDs.
                // A shared quota alone says nothing about which model was used.
                _ when row.Model.StartsWith("claude-", StringComparison.OrdinalIgnoreCase) => CostProvider.Claude,
                _ when row.Model.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase) => CostProvider.Codex,
                _ when row.Model.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase) => CostProvider.Antigravity,
                _ => row.Provider,
            };
            if (!DateTime.TryParseExact(row.Day.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)) continue;
            int ago = (today - date).Days;
            if (ago < 0 || ago > 34) continue;
            var model = Pricing.DisplayName(row.Model);
            var (cost, tokens) = family switch {
                CostProvider.Claude => (snapshot.Claude, snapshot.ClaudeTokens),
                CostProvider.Codex => (snapshot.Codex, snapshot.GptTokens),
                CostProvider.Antigravity => (snapshot.Antigravity, snapshot.GeminiTokens),
                _ => (null, null)
            };
            if (cost is null || tokens is null) continue;
            if (row.Tokens > 0) Add(tokens, row.Tokens);
            if (row.Usd > 0) Add(cost, (decimal)Math.Round(row.Usd, 6));

            void Add(UsageBucket bucket, decimal value)
            {
                bucket.Available = true;
                bucket.IsEstimate = !bucket.CountsTokens;
                var days = bucket.CountsTokens ? bucket.DayCosts : bucket.GeminiDayCosts;
                days[date] = days.GetValueOrDefault(date) + value;
                if (ago == 0)
                {
                    bucket.TodayCost += value;
                    bucket.TodayTokens += row.Tokens;
                    bucket.TodayCalls += row.Requests;
                }
                if (date.Month == today.Month && date.Year == today.Year)
                    bucket.MonthModels[model] = bucket.MonthModels.GetValueOrDefault(model) + value;
                if (ago <= 6)
                {
                    bucket.Last7[6 - ago] += (double)value;
                    bucket.WeekCost += value;
                    bucket.Models[model] = bucket.Models.GetValueOrDefault(model) + value;
                }
                else if (ago <= 13) bucket.PrevWeekCost += value;
            }
        }
    }

    // ---------------------------------------------------------------- DSH

    private void ReadDsh(UsageBucket dsh)
    {
        using var stream = new FileStream(_dshFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        ParseDsh(stream, dsh, DateTime.Today);
    }

    internal static void ParseDsh(Stream stream, UsageBucket dsh, DateTime todayDate)
    {
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        if (!root.TryGetProperty("todayUsage", out _) && !root.TryGetProperty("history", out _) &&
            !root.TryGetProperty("lastBalance", out _)) throw new InvalidDataException("Incomplete DSH ledger");
        dsh.Available = true;
        bool hasToday = root.TryGetProperty("todayUsage", out var counter) && counter.ValueKind == JsonValueKind.Number;
        if (hasToday) dsh.TodayCost = counter.GetDecimal();
        if (root.TryGetProperty("lastBalance", out var bal) && bal.ValueKind == JsonValueKind.Number)
        {
            dsh.Balance = bal.GetDecimal();
            dsh.HasBalance = true;
        }

        // 7-day strip (today first -> oldest last in the file, we want oldest..today)
        var history = new Dictionary<string, decimal>();
        if (root.TryGetProperty("history", out var hist) && hist.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in hist.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.Number) history[p.Name] = p.Value.GetDecimal();
            }
        }

        // Today's live counter may arrive before the history entry, or vice versa.
        var todayKey = todayDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        // Do not carry yesterday's counter into today if the writer is asleep at midnight.
        var ledgerKey = root.TryGetProperty("date", out var date) && date.ValueKind == JsonValueKind.String
            ? date.GetString() ?? todayKey : todayKey;
        if (DateTime.TryParseExact(ledgerKey, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var ledgerDate) && ledgerDate <= todayDate && hasToday &&
            history.GetValueOrDefault(ledgerKey) == 0)
            history[ledgerKey] = dsh.TodayCost;
        // DSH accounting.books tracks *account* balance movements. A second app
        // using that account may already be included in the debit. For these
        // ledgers aggregate only DSH events and keep the debit for comparison.
        bool hasBook = root.TryGetProperty("accounting", out var accounting)
            && accounting.ValueKind == JsonValueKind.Object
            && accounting.TryGetProperty("books", out var books) && books.ValueKind == JsonValueKind.Object;
        if (hasBook)
        {
            dsh.AccountDebits = new();
            foreach (var (key, cost) in history)
                if (DateTime.TryParseExact(key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var day)) dsh.AccountDebits[day] = cost;
            if (accounting.TryGetProperty("active",out var active) && active.ValueKind == JsonValueKind.String &&
                accounting.GetProperty("books").TryGetProperty(active.GetString()!,out var book) && book.ValueKind == JsonValueKind.Object)
            {
                if (book.TryGetProperty("currency", out var cur) && cur.GetString() != "CNY") dsh.AccountDebits.Clear();
                if (book.TryGetProperty("lastAt",out var t) && t.ValueKind==JsonValueKind.Number &&
                    t.TryGetInt64(out long stamp) && stamp is > 0 and <= 253402300799999)
                    dsh.AccountAsOf = DateTimeOffset.FromUnixTimeMilliseconds(stamp).LocalDateTime;
            }
            history.Clear();
        }
        var unique = new HashSet<(long Ts,string Model,long Tokens,decimal Cost)>();
        bool anyPriced = false;
        if (root.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in events.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("day",out var day) ||
                    day.ValueKind != JsonValueKind.String || !DateTime.TryParseExact(day.GetString(), "yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None,
                        out var local) || local > todayDate) continue;
                string dayKey = day.GetString()!;
                string model = e.TryGetProperty("model",out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? "" : "";
                long tokens = e.TryGetProperty("tokens",out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt64(out var tokenCount) ? tokenCount : 0;
                if (!e.TryGetProperty("cost",out var price) || price.ValueKind != JsonValueKind.Number || !price.TryGetDecimal(out var cost)) continue;
                if (e.TryGetProperty("ts",out var time) && time.ValueKind == JsonValueKind.Number &&
                    time.TryGetInt64(out long stamp) && stamp > 0 && !unique.Add((stamp,model,tokens,cost))) continue;
                anyPriced = true;
                if (hasBook) history[dayKey] = history.GetValueOrDefault(dayKey) + cost;
                if (local == todayDate) { dsh.TodayCalls++; dsh.TodayTokens += tokens; }
                if (model.Length == 0) continue;
                if (local >= todayDate.AddDays(-6)) dsh.Models[model] = dsh.Models.GetValueOrDefault(model) + cost;
                if (local.Month == todayDate.Month && local.Year == todayDate.Year)
                    dsh.MonthModels[model] = dsh.MonthModels.GetValueOrDefault(model) + cost;
            }
        }
        if (hasBook && !anyPriced) dsh.Available = false;
        dsh.TodayCost = history.GetValueOrDefault(todayKey);
        foreach (var (key, cost) in history)
            if (DateTime.TryParseExact(key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var dayDate)) dsh.DayCosts[dayDate.Date] = cost;
        for (int i = 0; i < 7; i++)
        {
            var day = todayDate.AddDays(i - 6).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (history.TryGetValue(day, out var cost))
            {
                dsh.Last7[i] = (double)cost;
                dsh.WeekCost += cost;
            }
        }
        for (int i = 7; i < 14; i++)
        {
            var day = todayDate.AddDays(-i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (history.TryGetValue(day, out var cost)) dsh.PrevWeekCost += cost;
        }

    }

    // ---------------------------------------------------------------- Coo

    internal sealed class DayAgg
    {
        public DateTimeOffset? ModelAt;
        public string LatestModel = "";
        public decimal Cny;
        public long Tokens;
        public int Calls;
        public int Unpriced;
        public HashSet<string> Paid = new();
        public decimal GeminiUsd;
        public long GeminiTokens;
        public int GeminiCalls;
        public Dictionary<string, decimal> Models = new();
        public Dictionary<string, decimal> GeminiModels = new();
    }

    private CooIndex? _cooIndex;
    private sealed class CooIndex
    {
        public long Offset;
        public long ModifiedTicks;
        public string? Boundary;
        public string? Source;
        public Dictionary<string, DayAgg> Days = new();
    }

    // Track byte offsets, including when a UTF-8 character crosses a read
    // boundary. Leave the final unterminated record for the next refresh.
    internal static long ReadCompleteLines(Stream stream, long pending, Action<string> accept)
    {
        var bytes = new byte[65536];
        using var line = new MemoryStream();
        long read = 0, committed = 0;
        while (read < pending)
        {
            int count = stream.Read(bytes, 0, (int)Math.Min(bytes.Length, pending-read));
            if (count == 0) break;
            int start = 0;
            while (start < count)
            {
                int end = Array.IndexOf(bytes, (byte)'\n', start, count-start);
                if (end < 0) { line.Write(bytes,start,count-start); break; }
                line.Write(bytes,start,end-start);
                if (line.Length > 0) accept(Encoding.UTF8.GetString(line.GetBuffer(),0,(int)line.Length));
                line.SetLength(0);
                start = end+1;
                committed = read+start;
            }
            read += count;
        }
        return committed;
    }

    private CooIndex? _dragonIndex;
    private CooIndex? _geminiPetIndex;
    internal static string DefaultCooPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs","Coopanion","data","home","companion","data","usage.jsonl");

    internal static bool SameLedger(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return false;
        try { return string.Equals(Path.GetFullPath(first),Path.GetFullPath(second),StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return false; }
    }

    internal static bool IsSeparateLedger(string path) =>
        Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") && !path.StartsWith("//") &&
        Path.GetFileName(path).Equals("usage.jsonl", StringComparison.OrdinalIgnoreCase) &&
        !SameLedger(path,DefaultCooPath);

    internal static bool Overlap(Dictionary<string,DayAgg> first, Dictionary<string,DayAgg> second) =>
        second.Any(p => first.TryGetValue(p.Key,out var a) && a.Paid.Overlaps(p.Value.Paid));

    internal void ReadPets(UsageSnapshot s, UsageSnapshot previous, string? path, string? geminiPath = null)
    {
        s.Whale = ReadLocal(b=>_cooIndex=ReadCoo(b,s.Gemini,_cooUsageFile,true,_cooIndex),
            s.Coo,previous.Whale ?? previous.Coo,s.At);
        s.Coo = s.Whale;
        // Only accepted ledgers participate in overlap checks. A rejected copy
        // cannot cause the next otherwise independent pet to be dropped.
        var accepted = new List<CooIndex>();
        if (s.Whale.Available && _cooIndex != null) accepted.Add(_cooIndex);
        UsageBucket AddPet(string? file, ref CooIndex? cached, out bool linked, out bool overlap)
        {
            linked=!string.IsNullOrWhiteSpace(file);
            overlap=false;
            if (!SameLedger(file,cached?.Source)) cached=null;
            if (string.IsNullOrWhiteSpace(file)) return new();
            if (!IsSeparateLedger(file) || SameLedger(file,_cooUsageFile) ||
                accepted.Any(index=>SameLedger(index.Source,file)))
            {
                overlap=true;
                return new() { Stale=true };
            }
            var index=cached;
            // Never reuse another pet's snapshot after switching files or a read failure.
            var pet=ReadLocal(b=>index=ReadCoo(b,new UsageBucket { Currency="USD" },file,false,index),
                new(),new(),s.At);
            cached=index;
            if (!pet.Available || index==null) return pet;
            if (accepted.Any(other=>Overlap(other.Days,index.Days)))
            {
                overlap=true;
                return new() { Stale=true };
            }
            accepted.Add(index);
            s.Coo=CombinePets(s.Coo,pet);
            return pet;
        }
        s.Dragon=AddPet(path,ref _dragonIndex,out s.DragonLinked,out s.DragonOverlap);
        s.GeminiPet=AddPet(geminiPath,ref _geminiPetIndex,out s.GeminiPetLinked,out s.GeminiPetOverlap);
        s.OverlappingLedgers=s.DragonOverlap || s.GeminiPetOverlap;
        if (s.Coo.OtherUsd != null) s.Gemini=s.Coo.OtherUsd;
    }

    internal static UsageBucket CombinePets(UsageBucket a,UsageBucket b)
    {
        var latest=a.ModelAt==null || b.ModelAt>a.ModelAt ? b : a;
        var sum = new UsageBucket { Label=a.Label, Model=latest.Model, ModelAt=latest.ModelAt, Currency=a.Currency,
            Available=a.Available || b.Available, ReadAt=a.ReadAt ?? b.ReadAt, Stale=a.Stale || b.Stale,
            Balance=a.Balance, HasBalance=a.HasBalance, TodayCalls=a.TodayCalls+b.TodayCalls,
            TodayTokens=a.TodayTokens+b.TodayTokens, TodayCost=a.TodayCost+b.TodayCost,
            WeekCost=a.WeekCost+b.WeekCost, PrevWeekCost=a.PrevWeekCost+b.PrevWeekCost,
            UnpricedWeek=a.UnpricedWeek+b.UnpricedWeek, UnpricedMonth=a.UnpricedMonth+b.UnpricedMonth,
            Last7=a.Last7.Zip(b.Last7,(x,y)=>x+y).ToArray() };
        static Dictionary<K,decimal> Merge<K>(Dictionary<K,decimal> x,Dictionary<K,decimal> y) where K:notnull
        {
            var result=new Dictionary<K,decimal>(x);
            foreach (var (key,value) in y) result[key]=result.GetValueOrDefault(key)+value;
            return result;
        }
        sum.DayCosts=Merge(a.DayCosts,b.DayCosts);
        sum.GeminiDayCosts=Merge(a.GeminiDayCosts,b.GeminiDayCosts);
        sum.Models=Merge(a.Models,b.Models);
        sum.MonthModels=Merge(a.MonthModels,b.MonthModels);
        sum.OtherUsd=a.OtherUsd == null ? b.OtherUsd : b.OtherUsd == null ? a.OtherUsd : CombinePets(a.OtherUsd,b.OtherUsd);
        return sum;
    }

    // A ledger can be replaced in place or copied from another account at the same path.
    // Check both ends of the committed prefix before continuing from a saved offset.
    private static string Boundary(FileStream stream,long offset)
    {
        var size=(int)Math.Min(512,offset);
        Span<byte> sample=stackalloc byte[2*size];
        stream.Position=0;
        stream.ReadExactly(sample[..size]);
        stream.Position=offset-size;
        stream.ReadExactly(sample[size..]);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(sample));
    }

    private CooIndex ReadCoo(UsageBucket coo, UsageBucket gemini, string path, bool main, CooIndex? previous)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var index = previous ?? (main ? LoadIndex() : null);
        var fileSize = fs.Length;
        long modified=File.GetLastWriteTimeUtc(fs.SafeFileHandle).Ticks;
        if (index is null || index.Offset<0 || fileSize<index.Offset ||
            (index.Offset==fileSize && index.ModifiedTicks!=modified) ||
            (index.Offset>0 && index.Boundary!=Boundary(fs,index.Offset))) index = new CooIndex();
        index.Source=path;
        index.ModifiedTicks=modified;

        var pending = fileSize - index.Offset;
        if (pending > 0)
        {
            fs.Seek(index.Offset, SeekOrigin.Begin);
            try
            {
                long added=ReadCompleteLines(fs, pending, line =>
                {
                    try { AccumulateCooLine(line, index.Days); } catch (JsonException) { }
                });
                index.Offset+=added;
                if (added>0) index.Boundary=Boundary(fs,index.Offset);
                pending=added;
            }
            catch
            {
                // Discard partial aggregates on retry rather than re-counting a partially read tail.
                index.Offset=-1;
                throw;
            }
        }

        // keep the index small
        if (index.Days.Count > 60)
        {
            var keep = index.Days.Keys.OrderByDescending(k => k).Take(45).ToHashSet();
            foreach (var key in index.Days.Keys.Where(k => !keep.Contains(k)).ToList()) index.Days.Remove(key);
        }

        if (!AppSettings.Simulation && main && pending > 0) SaveIndex(index);
        var date=DateTime.Today;
        var todayKey = date.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (key, agg) in index.Days)
        {
            if (!DateTime.TryParseExact(key,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,out var dayDate) || dayDate>date) continue;
            coo.Available = true;
            if (agg.ModelAt != null && (coo.ModelAt==null || agg.ModelAt>coo.ModelAt))
            {
                coo.Model = agg.LatestModel;
                coo.ModelAt = agg.ModelAt;
            }
            coo.DayCosts[dayDate.Date] = agg.Cny;
            gemini.GeminiDayCosts[dayDate.Date] = agg.GeminiUsd;
            if (dayDate.Year==date.Year && dayDate.Month==date.Month)
            {
                coo.UnpricedMonth += agg.Unpriced;
                foreach (var (model, cost) in agg.Models)
                    coo.MonthModels[model] = coo.MonthModels.GetValueOrDefault(model) + cost;
                foreach (var (model, cost) in agg.GeminiModels)
                    gemini.MonthModels[model] = gemini.MonthModels.GetValueOrDefault(model) + cost;
            }
        }

        for (int i = 0; i < 7; i++)
        {
            var key = date.AddDays(i - 6).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            if (index.Days.TryGetValue(key, out var agg))
            {
                coo.Last7[i] = (double)agg.Cny;
                coo.WeekCost += agg.Cny;
                coo.UnpricedWeek += agg.Unpriced;
                foreach (var (model, cost) in agg.Models)
                    coo.Models[model] = coo.Models.GetValueOrDefault(model) + cost;
            }
        }
        for (int i = 7; i < 14; i++)
        {
            var key = date.AddDays(-i).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            if (index.Days.TryGetValue(key, out var agg)) coo.PrevWeekCost += agg.Cny;
        }

        if (index.Days.TryGetValue(todayKey, out var today))
        {
            coo.TodayCost = today.Cny;
            coo.TodayTokens = today.Tokens;
            coo.TodayCalls = today.Calls;

            gemini.Available = true;
            gemini.TodayCost = today.GeminiUsd;
            gemini.TodayTokens = today.GeminiTokens;
            gemini.TodayCalls = today.GeminiCalls;
        }

        for (int i = 0; i < 7; i++)
        {
            var key = date.AddDays(i - 6).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            if (index.Days.TryGetValue(key, out var agg))
            {
                gemini.Last7[i] = (double)agg.GeminiUsd;
                gemini.WeekCost += agg.GeminiUsd;
                foreach (var (model, cost) in agg.GeminiModels)
                    gemini.Models[model] = gemini.Models.GetValueOrDefault(model) + cost;
            }
        }
        for (int i = 7; i < 14; i++)
        {
            var key = date.AddDays(-i).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            if (index.Days.TryGetValue(key, out var agg)) gemini.PrevWeekCost += agg.GeminiUsd;
        }

        if (gemini.GeminiDayCosts.Any(x => x.Value != 0))
        {
            gemini.Available = true;
            coo.OtherUsd = gemini;
        }

        if (!main || !coo.Available) return index;
        // live balance written by Coo's deepseek-usage world
        try
        {
            if (File.Exists(_cooStateFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(_cooStateFile));
                if (doc.RootElement.TryGetProperty("snapshots", out var snaps) &&
                    snaps.TryGetProperty("main", out var primaryAccount))
                {
                    if (primaryAccount.TryGetProperty("primary", out var primary) &&
                        primary.TryGetProperty("value", out var value) &&
                        value.ValueKind == JsonValueKind.Number)
                    {
                        coo.Balance = value.GetDecimal();
                        coo.HasBalance = true;
                    }
                }
            }
        }
        catch { }
        return index;
    }

    internal static void AccumulateCooLine(string line, Dictionary<string, DayAgg> days)
    {
        using var doc = JsonDocument.Parse(line.TrimStart('\uFEFF'));
        var root = doc.RootElement;

        var ts = J.Str(J.Get(root,"ts"));
        if (string.IsNullOrEmpty(ts) || ts.Length < 10) return;
        if (!DateTimeOffset.TryParse(ts,System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeLocal,out var at)) return;
        var day = at.LocalDateTime.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);

        if (!root.TryGetProperty("attempt", out var attempt) || attempt.ValueKind != JsonValueKind.Object) return;
        var model = J.Str(J.Get(root,"model"))?.Trim();
        if (string.IsNullOrEmpty(model)) model = J.Str(J.Get(J.Get(attempt,"origin"),"model"))?.Trim();
        if (string.IsNullOrEmpty(model)) model = J.Str(J.Get(attempt,"model"))?.Trim() ?? "";
        bool hasCharges=attempt.TryGetProperty("charges",out var charges) && charges.ValueKind==JsonValueKind.Array;
        if (!hasCharges && model.Length==0) return;
        if (!days.TryGetValue(day, out var agg)) days[day] = agg = new DayAgg();
        // A new model can appear before pricing exists. Event time takes priority over append order.
        if (model.Length>0 && (agg.ModelAt==null || at>=agg.ModelAt))
        {
            agg.LatestModel=model;
            agg.ModelAt=at;
        }
        if (!hasCharges) { agg.Unpriced++; return; }
        decimal cny = 0, usd = 0;
        bool priced = false, missing = charges.GetArrayLength()==0;
        foreach (var c in charges.EnumerateArray())
        {
            var currency = J.Str(J.Get(J.Get(c,"quote"),"currency"));
            if (c.ValueKind!=JsonValueKind.Object || !c.TryGetProperty("amount",out var amount) || amount.ValueKind != JsonValueKind.Number ||
                !amount.TryGetDecimal(out var value)) { missing = true; continue; }
            value = Math.Round(value, 12);
            if (currency == "USD") usd += value;
            else if (currency == "CNY") cny += value;
            else { missing = true; continue; }
            priced = true;
        }
        if (missing) agg.Unpriced++;
        if (!priced) return;
        // Only deduplicate priced responses. A retried generation may have
        // several attempts, including an unpriced failure before a paid result.
        string? id = J.Str(J.Get(attempt,"responseId"));
        if (string.IsNullOrWhiteSpace(id)) id = J.Str(J.Get(attempt,"id"));
        if (string.IsNullOrWhiteSpace(id)) id = J.Str(J.Get(root,"recordId"));
        if (!string.IsNullOrWhiteSpace(id))
        {
            var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(id));
            if (!agg.Paid.Add(Convert.ToBase64String(hash,0,16))) return;
        }
        long tokens = 0;
        if (J.Get(J.Get(attempt,"meters"),"total") is { ValueKind: JsonValueKind.Number } total)
            total.TryGetInt64(out tokens);
        if (usd != 0)
        {
            agg.GeminiUsd += usd;
            agg.GeminiTokens += tokens;
            agg.GeminiCalls++;
            agg.GeminiModels[model] = agg.GeminiModels.GetValueOrDefault(model) + usd;
        }
        if (cny != 0)
        {
            agg.Cny += cny;
            agg.Tokens += tokens;
            agg.Calls++;
            agg.Models[model] = agg.Models.GetValueOrDefault(model) + cny;
        }
    }

    // ---------------------------------------------------------------- index i/o

    private const int IndexVersion=4;

    private CooIndex? LoadIndex()
    {
        var bytes = ReadIndexBytes();
        if (bytes is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32()!=IndexVersion ||
                root.GetProperty("timeZone").GetString()!=TimeZoneInfo.Local.Id) return null;
            var index = new CooIndex
            {
                Offset=root.GetProperty("offset").GetInt64(),
                ModifiedTicks=root.GetProperty("modifiedTicks").GetInt64(),
                Boundary=root.GetProperty("boundary").GetString()
            };
            if (index.Offset<=0) return null;
            var daysEl=root.GetProperty("days");
            if (daysEl.ValueKind!=JsonValueKind.Object) return null;
            foreach (var p in daysEl.EnumerateObject())
            {
                var v = p.Value;
                var agg = new DayAgg();
                if (v.TryGetProperty("modelAt",out var at))
                {
                    agg.ModelAt=at.GetDateTimeOffset();
                    agg.LatestModel=v.GetProperty("latestModel").GetString() ?? "";
                }
                if (v.TryGetProperty("unpriced",out var missing)) agg.Unpriced = missing.GetInt32();
                if (v.TryGetProperty("paid",out var ids))
                    foreach (var id in ids.EnumerateArray()) if (id.GetString() is string key) agg.Paid.Add(key);
                if (v.TryGetProperty("cny", out var cny)) agg.Cny = cny.GetDecimal();
                if (v.TryGetProperty("tokens", out var tok)) agg.Tokens = tok.GetInt64();
                if (v.TryGetProperty("calls", out var calls)) agg.Calls = calls.GetInt32();
                if (v.TryGetProperty("geminiUsd", out var gu)) agg.GeminiUsd = gu.GetDecimal();
                if (v.TryGetProperty("geminiTokens", out var gt)) agg.GeminiTokens = gt.GetInt64();
                if (v.TryGetProperty("geminiCalls", out var gc)) agg.GeminiCalls = gc.GetInt32();
                if (v.TryGetProperty("m", out var mm) && mm.ValueKind == JsonValueKind.Object)
                    foreach (var mp in mm.EnumerateObject())
                        if (mp.Value.ValueKind == JsonValueKind.Number) agg.Models[mp.Name] = mp.Value.GetDecimal();
                if (v.TryGetProperty("gm", out var gmm) && gmm.ValueKind == JsonValueKind.Object)
                    foreach (var mp in gmm.EnumerateObject())
                        if (mp.Value.ValueKind == JsonValueKind.Number) agg.GeminiModels[mp.Name] = mp.Value.GetDecimal();
                index.Days[p.Name] = agg;
            }
            return index;
        }
        catch
        {
            return null;
        }
    }

    private byte[]? ReadIndexBytes()
    {
        foreach (var path in new[] { _indexFile, _fallbackIndex }.OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try
            {
                if (File.Exists(path)) return File.ReadAllBytes(path);
            }
            catch { }
        }
        return null;
    }

    private void SaveIndex(CooIndex index)
    {
        try { WriteIndex(_indexFile, index); return; }
        catch { }
        try { WriteIndex(_fallbackIndex, index); } catch { }
    }

    private static void WriteIndex(string path, CooIndex index)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
            writer.WriteStartObject();
            writer.WriteNumber("version",IndexVersion);
            writer.WriteString("timeZone",TimeZoneInfo.Local.Id);
            writer.WriteString("boundary",index.Boundary);
            writer.WriteNumber("offset", index.Offset);
            writer.WriteNumber("modifiedTicks", index.ModifiedTicks);
            writer.WriteStartObject("days");
            foreach (var (day, agg) in index.Days)
            {
                writer.WriteStartObject(day);
                if (agg.ModelAt is {} modelAt)
                {
                    writer.WriteString("modelAt",modelAt);
                    writer.WriteString("latestModel",agg.LatestModel);
                }
                writer.WriteNumber("unpriced",agg.Unpriced);
                writer.WriteStartArray("paid");
                foreach (var id in agg.Paid) writer.WriteStringValue(id);
                writer.WriteEndArray();
                writer.WriteNumber("cny", agg.Cny);
                writer.WriteNumber("tokens", agg.Tokens);
                writer.WriteNumber("calls", agg.Calls);
                writer.WriteNumber("geminiUsd", agg.GeminiUsd);
                writer.WriteNumber("geminiTokens", agg.GeminiTokens);
                writer.WriteNumber("geminiCalls", agg.GeminiCalls);
                writer.WriteStartObject("m");
                foreach (var (model, cost) in agg.Models) writer.WriteNumber(model, cost);
                writer.WriteEndObject();
                writer.WriteStartObject("gm");
                foreach (var (model, cost) in agg.GeminiModels) writer.WriteNumber(model, cost);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
    }
}
