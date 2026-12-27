using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ReverieWin.Services;

namespace ReverieWin;

public partial class MainWindow
{
    // Account funds never feed the usage series, even when the API and DSH use the same key.
    private (string Value,string Source) DeepSeekFunds(UsageBucket local)
    {
        if (_studioFixture) return ("¥36.00",Sk.Tr("本地快照","Local snapshot"));
        const string id = "deepseek";
        bool enabled = AppSettings.EnabledExtraProviders.Contains(id);
        var api = enabled ? _quotaStore.Items(id)?.Where(i => i.IsBalance && i.Unit is "CNY" or "USD").ToList() : null;
        bool failed = enabled && _quotaStore.Problem(id) != null;
        if (api is { Count: > 0 })
        {
            string Amount(QuotaItem i) => i.Unit == "USD"
                ? "≈" + Money((decimal)i.Amount * AppSettings.YuanPerDollar,"CNY")
                : Money((decimal)i.Amount,"CNY");
            var at = _quotaStore.UpdatedAt(id);
            bool stale = failed || _quotaStore.StaleMinutes(id,DateTime.Now) != null;
            var source = stale ? Sk.Tr("官方上次成功", "Last API result") : Sk.Tr("官方余额","API balance");
            if (api.Any(i=>i.Unit == "USD")) source += Sk.Tr(" · 含美元折算"," · incl. USD");
            return (string.Join("  /  ", api.Select(Amount)), source + "  " + at?.ToString(at?.Date == DateTime.Today ? "HH:mm" : "MM-dd HH:mm"));
        }
        var state = failed ? Sk.Tr("查询失败","API failed") : enabled ? Sk.Tr("等待查询","Pending") : Sk.Tr("未接入 API","API off");
        return local.HasBalance ? (Money(local.Balance,"CNY"), Sk.Tr("本地快照 · ","Local snapshot · ") + state)
            : ("—", state + Sk.Tr(" · 设置 → 额度与消费"," · Settings → Usage"));
    }

    // Two independent widgets can share the original Spend column surface.
    private static BoardWidget? DshPair(BoardWidget w, BoardPage page)
    {
        if (w.Surface != WidgetSurface.card || w.Kind is not (WidgetKind.dshAccount or WidgetKind.dshTrend)) return null;
        bool upper = w.Kind == WidgetKind.dshAccount;
        return page.Widgets.FirstOrDefault(other =>
            other.Kind == (upper ? WidgetKind.dshTrend : WidgetKind.dshAccount) &&
            other.Surface == WidgetSurface.card && other.Slot.Col == w.Slot.Col &&
            other.Slot.ColSpan == w.Slot.ColSpan && (upper
                ? w.Slot.Row+w.Slot.RowSpan == other.Slot.Row
                : other.Slot.Row+other.Slot.RowSpan == w.Slot.Row));
    }

    // The two halves share a single rounded outline. Blend their alpha only
    // across the empty grid gap so the other half never changes as we drag.
    private sealed record SharedCard(BoardWidget Top, BoardWidget Bottom, double From, double To)
    {
        public void Paint(PanelSurface panel, string? editing=null, WidgetConfig? preview=null)
        {
            double Alpha(BoardWidget w)
            {
                var cfg = editing==w.Id ? preview! : w.Config;
                return cfg.TileOpacity * cfg.CardOpacity;
            }
            double top = Alpha(Top), bottom = Alpha(Bottom);
            panel.Opacity = top==bottom ? top : 1;
            if (top==bottom) { panel.OpacityMask=null; return; }
            var mask = new LinearGradientBrush { StartPoint=new Point(0,0), EndPoint=new Point(0,1) };
            mask.GradientStops.Add(new GradientStop(Sk.AlphaColor(Colors.White,top),From));
            mask.GradientStops.Add(new GradientStop(Sk.AlphaColor(Colors.White,bottom),To));
            mask.Freeze();
            panel.OpacityMask=mask;
        }
    }

    internal static void PreviewSharedCard(UIElement? backdrop, string id, WidgetConfig preview)
    {
        if (backdrop is not Grid grid) return;
        foreach (var panel in grid.Children.OfType<PanelSurface>())
            if (panel.Tag is SharedCard pair && (pair.Top.Id==id || pair.Bottom.Id==id))
                pair.Paint(panel,id,preview);
    }

    private void AddDshSurface(Grid layer,BoardPage page,BoardCanvas canvas)
    {
        var engine = new MagneticGridEngine(MagneticGrid.Standard(canvas.Profile),canvas.Width,canvas.Height);
        foreach (var w in page.Widgets.Where(w=>w.Kind == WidgetKind.dshAccount))
        {
            if (DshPair(w,page) is not { } chart) continue;
            var upper=engine.Frame(w.Slot);
            var lower=engine.Frame(chart.Slot);
            var bounds = Rect.Union(upper,lower);
            var shared=new SharedCard(w,chart,upper.Height/bounds.Height,(lower.Top-bounds.Top)/bounds.Height);
            var panel=new PanelSurface { Width=bounds.Width, Height=bounds.Height, Style=(Style)FindResource("Card"),
                Margin=new Thickness(bounds.Left,bounds.Top,0,0), HorizontalAlignment=HorizontalAlignment.Left,
                VerticalAlignment=VerticalAlignment.Top, Tag=shared };
            shared.Paint(panel);
            layer.Children.Add(panel);
        }
    }

    private UIElement DshWidget(BoardWidget widget,double width,double height,Palette p,bool joined)
    {
        var local = _lastUsage.Dsh;
        var today=DateTime.Today;
        var rate=AppSettings.YuanPerDollar;
        var whale=(_lastUsage.Whale ?? _lastUsage.Coo).Display(rate);
        var dragon=_lastUsage.Dragon.Display(rate);
        var gemini=_lastUsage.GeminiPet.Display(rate);
        var b = widget.Kind switch
        {
            WidgetKind.cooWhale => whale,
            WidgetKind.cooDragon => dragon,
            WidgetKind.cooGemini => gemini,
            WidgetKind.cooToday or WidgetKind.cooHistory => _lastUsage.Coo.Display(rate),
            WidgetKind.dshModels => local,
            _ => local.AccountLedger(today)
        };
        bool pets=widget.Kind.IsCoo();
        bool hasToday=pets ? b.Available : b.DayCosts.ContainsKey(today);
        var cfg = widget.Config;
        bool month = cfg.PeriodOverride == BoardCostPeriod.month;
        bool rail = (widget.Kind is WidgetKind.dshToday or WidgetKind.cooToday) && widget.Surface==WidgetSurface.transparent && width < 330;
        bool shortCard = height < 300 && width / height > 1.65;
        double H = rail || widget.Kind is WidgetKind.cooToday or WidgetKind.dshAccount or WidgetKind.dshToday or WidgetKind.dshModels or WidgetKind.dshTrend ? 232 : 480;
        double W = rail ? 236 : Math.Clamp(width / height * H, widget.Kind==WidgetKind.cooHistory ? 350:480, 710);
        double inset = rail ? 12 : 28;
        double inner = W-2*inset;
        var tile = new Canvas { Width=W, Height=H };
        var font = BdUsageFont;
        var ink = new SolidColorBrush(p.Text);
        var muted = new SolidColorBrush(p.Text2);
        var warning = new SolidColorBrush(p.Warn);
        bool petCard=widget.Kind is WidgetKind.cooWhale or WidgetKind.cooDragon or WidgetKind.cooGemini;
        var graphite = petCard ? ProviderArt.Pet(p.IsLight, !string.IsNullOrWhiteSpace(b.Model) ? b.Model :
            widget.Kind==WidgetKind.cooDragon ? "gpt" : widget.Kind==WidgetKind.cooGemini ? "gemini" : "deepseek") :
            pets ? ProviderArt.Coo(p.IsLight) : ProviderArt.Dsh(p.IsLight);
        var secondary = ProviderArt.Dsh(p.IsLight,true);
        var align = cfg.Align switch { WidgetAlignment.center=>TextAlignment.Center, WidgetAlignment.trailing=>TextAlignment.Right, _=>TextAlignment.Left };
        string L(string zh,string en) => Sk.Tr(zh,en);
        string Cash(decimal v) => b.Available ? Money(v,"CNY") : "—";
        string period = month ? L("本月","Month") : L("近 7 天","7 days");
        void Place(UIElement e,double x,double y)
        {
            Canvas.SetLeft(e,x); Canvas.SetTop(e,y); tile.Children.Add(e);
        }
        TextBlock Text(string value,double y,double size,Brush color,bool strong=false,double? x=null,double? span=null,TextAlignment? a=null)
        {
            var t = BdText(value,size,strong ? FontWeights.Bold : FontWeights.Normal,color,font);
            t.Width = span ?? inner;
            t.TextAlignment = a ?? align;
            BdShrinkToFit(t,t.Width,size*0.68);
            Place(t,x ?? inset,y);
            return t;
        }
        void Header(string title,double y=26,double? span=null)
        {
            if (!cfg.ShowTitle) return;
            Text(string.IsNullOrWhiteSpace(cfg.CustomTitle) ? title : cfg.CustomTitle!,y,rail ? 46 : 32,ink,true,span:span);
        }
        void Rule(double y) => Place(new Border { Width=inner,Height=1,Background=Bd2Ink(p,.10) },inset,y);
        void Key(double x,double y,double h,(Color C1,Color C2) c,double alpha=1) =>
            Place(new Border { Background=Gradient(c.C1,c.C2,new Point(0,0),new Point(0,1)), Width=h>30?6:8, Height=h,
                Opacity=alpha,CornerRadius=new CornerRadius(4) },x,y);
        void Amount(string value,double y,double size,(Color C1,Color C2) colors,double space,TextAlignment alignment)
        {
            var tb = BdText("",size,FontWeights.Bold,petCard ? Gradient(colors.C1,colors.C2,new Point(0,0),new Point(1,0)) :
                NumberBrush(colors.C1,colors.C2,p.IsLight),font,false);
            TextOptions.SetTextFormattingMode(tb,TextFormattingMode.Ideal);
            tb.UseLayoutRounding=false;
            int prefix = value.StartsWith("≈¥") ? 2 : value.StartsWith("¥") ? 1 : 0;
            if(prefix>0)tb.Inlines.Add(new System.Windows.Documents.Run(value[..prefix]){FontSize=size*.60});
            tb.Inlines.Add(new System.Windows.Documents.Run(value[prefix..]){FontSize=size});
            var wrap = new Viewbox { Width=space,Height=size*1.25,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,
                Child=tb };
            tb.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            wrap.Width=Math.Min(space,Math.Ceiling(tb.DesiredSize.Width)+4);
            Place(wrap,alignment==TextAlignment.Right ? W-inset-wrap.Width : alignment==TextAlignment.Center ? (W-wrap.Width)/2 : inset,y);
        }
        var total = month ? MonthTotal(b) : b.WeekCost;
        void Chart(double top,bool fullMonth)
        {
            var series=BdSeries(b,fullMonth);
            var data=new BdCostData {Month=fullMonth,Labels=series.Select(a=>a.Label).ToList()};
            var pv=new BdCostProvider {Total=fullMonth?MonthTotal(b):b.WeekCost,Daily=series.Select(s=>s.Value).ToList(),
                Currency="CNY",C1=graphite.C1,C2=graphite.C2};
            var col=new Grid{Width=inner,Height=158};
            for(int i=0;i<4;i++) col.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            AddCostBars(col,pv,data,inner,p,font);
            Place(col,inset,top);
        }
        string TodayCash() => hasToday ? Cash(b.TodayCost) : "—";
        string WeekCash() => b.DayCosts.Keys.Any(d=>d>=today.AddDays(-(((int)today.DayOfWeek+6)%7)) && d<=today) || pets
            ? Cash(b.CalendarWeek(today)) : "—";
        bool hasMonth=pets || b.DayCosts.Keys.Any(d=>d.Month==today.Month && d.Year==today.Year);
        switch (widget.Kind)
        {
            case WidgetKind.cooWhale:
            case WidgetKind.cooDragon:
            case WidgetKind.cooGemini:
            {
                string title=widget.Kind.PetName();
                if (cfg.ShowTitle)
                {
                    var caption=string.IsNullOrWhiteSpace(cfg.CustomTitle) ? title : cfg.CustomTitle!;
                    var label=Text(caption,22,32,b.Available ? ink : new SolidColorBrush(p.IsLight?graphite.C1:graphite.C2),true,span:inner*.70,a:TextAlignment.Left);
                    label.ToolTip=caption;
                }
                if (b.Available)
                {
                    Text(L("今天","Today"),26,25,muted,x:inset+inner*.70,span:inner*.30,a:TextAlignment.Right);
                    string model=string.IsNullOrWhiteSpace(b.Model) ? L("模型未知","Unknown model") : b.Model;
                    var modelLabel=Text(model,65,24,muted,a:align);
                    modelLabel.ToolTip=L("最近使用 · ","Last used · ")+model+
                        (b.ModelAt is {} at ? " · "+at.LocalDateTime.ToString("MM/dd HH:mm") : "");
                }
                if (!b.Available)
                {
                    // Live pages skip missing cards. The editor still needs a selectable tile.
                    Text(L("暂无消费记录","No usage records"),180,36,muted,true);
                    break;
                }
                Amount(TodayCash(),91,72,graphite,inner,align);
                for(int i=0;i<2;i++)
                {
                    double x0=inset+inner*i/2;
                    Key(x0,193,66,graphite,i==0?1:.64);
                    Text(i==0?L("本周","Week"):L("本月","Month"),185,25,muted,x:x0+18,span:inner/2-24);
                    Text(i==0?WeekCash():Cash(MonthTotal(b)),216,36,ink,true,x0+18,inner/2-24);
                }
                Rule(280);
                Chart(300,false);
                tile.ToolTip=LedgerHint(b);
                break;
            }
            case WidgetKind.cooHistory:
            {
                Header(L("每日开销","Daily spend"),22);
                decimal? Daily(UsageBucket pet, DateTime day) =>
                    !pet.Available || day < pet.DayCosts.Keys.DefaultIfEmpty(today).Min()
                        ? null : pet.DayCosts.GetValueOrDefault(day);
                var members=new[]{(Name:WidgetKind.cooWhale.PetName(),Data:whale),
                    (Name:WidgetKind.cooDragon.PetName(),Data:dragon),(Name:WidgetKind.cooGemini.PetName(),Data:gemini)}
                    .Where(m=>m.Data.Available).ToArray();
                var history=Enumerable.Range(0,7).Select(i=>{
                    var day=today.AddDays(-i);
                    var values=members.Select(m=>Daily(m.Data,day)).ToArray();
                    decimal? sum=values.Any(v=>v.HasValue) ? values.Sum() : null;
                    return (Day:day,Values:values,Total:sum);
                }).ToArray();
                var peak=history.Max(d=>d.Total??0);
                bool pair=members.Length==2;
                bool compact=members.Length==3;
                var fills=members.Select(m=>{
                    var c=ProviderArt.Pet(p.IsLight,m.Data.Model);
                    return Gradient(c.C1,c.C2,new Point(0,0),new Point(1,0));
                }).ToArray();
                double dateWidth=inner*(W<480?.23:.18),amountWidth=inner*(pair?(W<480?.23:.205):(W<480?.285:.255));
                double firstAmount=W-inset-amountWidth*(pair?2:1);
                double plotWidth=firstAmount-inset-dateWidth-12;
                if(!compact) Text(L("近七天","7 days"),80,23,muted,span:dateWidth+22,a:TextAlignment.Left);
                for(int petIndex=0;petIndex<members.Length;petIndex++)
                {
                    double span=compact ? inner/3 : amountWidth;
                    string name=members[petIndex].Name;
                    double labelSpan=Math.Min(span-22,76);
                    double labelLeft=compact ? inset+petIndex*span : firstAmount+(petIndex+1)*span-labelSpan-21;
                    Place(new Border {Width=13,Height=13,CornerRadius=new CornerRadius(6.5),Background=fills[petIndex]},labelLeft+2,89);
                    Text(name,80,24,muted,x:labelLeft+21,span:labelSpan,a:TextAlignment.Left);
                }
                string Value(decimal? v)=>v.HasValue?Money(v.Value,"CNY"):"—";
                for(int i=0;i<history.Length;i++)
                {
                    var d=history[i];
                    double y=124+i*42;
                    Text(i==0?L("今天","Today"):d.Day.ToString("MM/dd"),y,25,i==0?ink:muted,i==0,span:dateWidth,a:TextAlignment.Left);
                    var track=new Canvas {Width=plotWidth,Height=19,Background=Bd2Ink(p,.065)};
                    track.Clip=new RectangleGeometry(new Rect(0,0,plotWidth,19),9.5,9.5);
                    var fill=new Canvas {Height=19,Opacity=i==0?1:.82};
                    double filledWidth=0;
                    for(int petIndex=0;petIndex<members.Length;petIndex++)
                    {
                        double len=peak<=0 ? 0 : plotWidth*(double)(Math.Max(0,d.Values[petIndex]??0)/peak);
                        if(len<=0)continue;
                        var segment=new Border {Width=len,Height=19,Background=fills[petIndex]};
                        Canvas.SetLeft(segment,filledWidth);
                        fill.Children.Add(segment);
                        filledWidth+=len;
                    }
                    fill.Width=filledWidth;
                    double radius=Math.Min(9.5,filledWidth/2);
                    fill.Clip=new RectangleGeometry(new Rect(0,0,filledWidth,19),radius,radius);
                    track.Children.Add(fill);
                    track.ToolTip=d.Day.ToString("MM/dd")+"  ·  "+Value(d.Total)+string.Concat(
                        members.Select((m,petIndex)=>"\n"+m.Name+"  "+Value(d.Values[petIndex])));
                    Place(track,inset+dateWidth,y+7);
                    if(pair)
                    {
                        for(int petIndex=0;petIndex<2;petIndex++) Text(Value(d.Values[petIndex]),y,26,ink,i==0,firstAmount+amountWidth*petIndex,amountWidth,TextAlignment.Right);
                    }
                    else Text(Value(d.Total),y,26,ink,i==0,firstAmount,amountWidth,TextAlignment.Right);
                }
                Rule(422);
                string note=LedgerNote(b,true);
                Text(note.Length>0?L("本月 · ","Month · ")+note:L("本周从周一算起 · 仅统计已标价记录","Weeks start Monday · priced records"),431,22,muted);
                break;
            }
            case WidgetKind.dshAccount:
            {
                Header(L("本月扣减","Month"),35,inner*.48);
                Amount(hasMonth ? Cash(MonthTotal(b)) : "—",12,60,graphite,inner*.5,TextAlignment.Right);
                Text(L("本周扣减","Week"),109,28,muted,span:inner*.48,a:TextAlignment.Left);
                Text(WeekCash(),105,36,ink,true,inset+inner*.48,inner*.52,TextAlignment.Right);
                Rule(170);
                var stamp=(b.ReadAt ?? _lastUsage.At).ToString((b.ReadAt ?? _lastUsage.At).Date==today ? "HH:mm" : "MM-dd HH:mm");
                Text(!b.Available ? L("暂无账户扣减记录","No debit records") :
                    (b.Stale ? L("缓存 · ","Cached · ") : L("账本截至 ","Ledger as of "))+stamp,184,23,
                    b.Stale || !hasToday ? warning : muted);
                break;
            }
            case WidgetKind.cooToday:
            case WidgetKind.dshToday:
                if (rail)
                {
                    Header(pets ? "Coo" : L("总账","Ledger"),0);
                    var age = b.ReadAt ?? _lastUsage.At;
                    string updated = !b.Available ? L("暂无账本","No ledger") : b.Stale ? L("缓存 ","As of ") + age.ToString("HH:mm") :
                        !pets && age.Date!=today ? age.ToString("MM-dd HH:mm") : L("更新于 ","Updated ") + Bd2Ago((int)Math.Max(0,(DateTime.Now-age).TotalMinutes));
                    bool partial=pets && (_lastUsage.DragonLinked && !dragon.Available ||
                        _lastUsage.GeminiPetLinked && !gemini.Available || !whale.Available) && b.Available;
                    Text(partial ? L("部分账本","Partial") : updated,63,24,b.Stale || partial ? warning : muted);
                    Rule(113);
                    Text(pets ? L("今日合计","Today") : L("今天","Today"),132,26,muted);
                    Text(TodayCash(),165,44,ink,true);
                }
                else
                {
                    Header(pets ? L("Coo 今日","Coo today") : L("今日扣减","Debits today"));
                    Amount(TodayCash(),65,64,graphite,inner,align);
                    Text(pets ? L("桌宠合计 · 已标价","Priced pet charges") : L("DeepSeek 账户","DeepSeek account"),166,24,muted);
                }
                break;
            case WidgetKind.dshBalance:
                var funds = DeepSeekFunds(b);
                if (shortCard)
                {
                    tile.Height=H=232; W=tile.Width=Math.Clamp(width/height*H,420,710);inner=W-inset*2;
                    Header(L("DeepSeek 余额","DeepSeek balance"));
                    Amount(funds.Value,68,72,graphite,inner,align);
                    Text(funds.Source,170,24,muted);
                    break;
                }
                if (cfg.ShowTitle)
                {
                    var head = new StackPanel { Orientation=Orientation.Horizontal };
                    head.Children.Add(BdText(string.IsNullOrWhiteSpace(cfg.CustomTitle) ? QuotaProviders.DisplayName("dsh") : cfg.CustomTitle,32,FontWeights.Bold,ink,font));
                    if (cfg.ShowPlanBadge)
                        head.Children.Add(new Border { CornerRadius=new CornerRadius(12),Padding=new Thickness(12,3,12,3),
                            VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(12,0,0,0),
                            Background=Gradient(graphite.C2,graphite.C1,new Point(0,0),new Point(1,1)),
                            Child=BdText(string.IsNullOrWhiteSpace(cfg.PlanBadge) ? AppSettings.BillingLabel("dsh") : cfg.PlanBadge,24,FontWeights.Bold,new SolidColorBrush(Readable(graphite.C2)),font) });
                    head.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                    var fitted = Math.Min(inner,head.DesiredSize.Width+1);
                    Place(new Viewbox { Child=head,Width=fitted,Height=46,StretchDirection=StretchDirection.DownOnly },
                        align==TextAlignment.Right ? W-inset-fitted : align==TextAlignment.Center ? (W-fitted)/2 : inset,23);
                }
                Text(L("账户余额","Balance"),84,26,muted,span:inner*.4);
                Text(funds.Source,86,22,muted,false,inset+inner*.4,inner*.6,TextAlignment.Right);
                Amount(funds.Value,114,76,graphite,inner,align);
                Rule(218);
                Text(L("DeepSeek 模型 · ","DeepSeek models · ")+period,233,24,muted);
                var models = local.ModelBreakdown(month, month ? MonthTotal(local) : local.WeekCost).ToList();
                if (models.Count>3) models=[..models.Take(2),new(L("其他","Other"),models.Skip(2).Sum(r=>r.Value))];
                if (models.Count==0) Text(local.Available ? L("暂无已标价调用","No priced calls") : L("暂无本地明细","No local details"),284,26,muted);
                for (int i=0;i<models.Count;i++)
                {
                    var row = models[i];
                    double top = 270+i*36;
                    Key(inset,top+4,24,graphite,1-i*.28);
                    Text(row.Key,top,26,ink,false,inset+20,inner*.68-20,TextAlignment.Left);
                    Text(Money(row.Value,"CNY"),top,26,ink,true,inset+inner*.68,inner*.32,TextAlignment.Right);
                }
                if (local.Available) Text(L($"今日 {local.TodayCalls:N0} 次 · ",$"Today {local.TodayCalls:N0} calls · ")+Tokens(local.TodayTokens)+" Tokens",386,22,muted);
                var timer=Text("",425,23,muted);
                tile.ToolTip=L("DeepSeek 按量计费。模型明细来自本机，不重复计入账户扣减。","Metered DeepSeek calls. Local model costs are not added to account debits.");
                void Tick()
                {
                    var left=BdPeakCountdown(out var off);
                    timer.Text=left=="" ? "" : (off ? L("谷时参考  ·  距峰时 ","Off-peak  ·  Peak in ") : L("峰时参考  ·  距谷时 ","Peak  ·  Off-peak in "))+left;
                }
                Tick(); _boardTickers.Add(Tick);
                break;
            case WidgetKind.dshBudget:
                Header(L("账户预算","Account budget"));
                var daily=_studioFixture ? 30m : AppSettings.DshDailyBudget;
                var monthly=_studioFixture ? 120m : AppSettings.DshMonthlyBudget;
                var monthCost=MonthTotal(b);
                var limits = new[]{monthly,daily};
                var costs = new[]{monthCost,b.TodayCost};
                var colors = new[]{graphite,secondary};
                var active = Enumerable.Range(0,2).Where(i=>limits[i]>0 && b.Available && (i==0?hasMonth:hasToday)).ToArray();
                var rings=QuotaLayout.TileRings(Math.Max(1,active.Length),W);
                var group = new Grid {Width=rings.Frame,Height=rings.Frame};
                bool used=AppSettings.QuotaShowUsed;
                string center=L("未设置","Off");
                Brush centerBrush=muted;
                if(active.Length==0)
                {
                    group.Children.Add(BuildQuotaRingFrame(new QuotaCard{Kind=QuotaValueKind.Missing},rings.Center,rings.Line,p,graphite.C1,graphite.C2,used));
                    if (!b.Available) center="—";
                }
                for(int r=0;r<active.Length;r++)
                {
                    int i=active[r];
                    var card=new QuotaCard{Kind=QuotaValueKind.Percent, Used=(double)(100*costs[i]/limits[i])};
                    var color=colors[i];
                    group.Children.Add(BuildQuotaRingFrame(card,rings.Center-r*rings.Step,rings.Line,p,color.C1,color.C2,used));
                    if(r==0)
                    {
                        center=QuotaNumbers.Percent(used?card.Used:card.Remaining);
                        centerBrush=NumberBrush(color.C1,color.C2,p.IsLight);
                    }
                }
                var ct=active.Length==0 ? BdText(center,26,FontWeights.Bold,centerBrush,font)
                    : RingNumber(center,centerBrush,font,rings.Inner);
                ct.HorizontalAlignment=HorizontalAlignment.Center;ct.VerticalAlignment=VerticalAlignment.Center;
                group.Children.Add(ct);
                Place(group,inset,236-rings.Frame/2);
                double x=inset+rings.Frame+28, avail=W-inset-x;
                for(int i=0;i<2;i++)
                {
                    double y=124+i*124;
                    bool over=limits[i]>0 && costs[i]>limits[i];
                    Key(x,y+13,72,colors[i]);
                    string name=i==0 ? L("本月","Month") : L("今天","Today");
                    bool known=i==0?hasMonth:hasToday;
                    Text(name+"  "+(known?Cash(costs[i]):"—"),y,28,ink,true,x+18,avail-18);
                    string note=limits[i]==0 ? L("未设预算","No budget") : !b.Available || !known ? "—" :
                        (over?L("超额 ","Over "):L("剩余 ","Left "))+Cash(Math.Abs(limits[i]-costs[i]));
                    Text(note,y+38,24,over?warning:muted,over,x+18,avail-18);
                    if(limits[i]>0)Text(L("预算 ","Limit ")+Money(limits[i],"CNY"),y+68,22,muted,false,x+18,avail-18);
                }
                var now=DateTime.Now;
                double elapsed=(now.Day-1+now.TimeOfDay.TotalDays)/DateTime.DaysInMonth(now.Year,now.Month);
                Text(L("本月已过 ","Month elapsed ")+Math.Floor(100*elapsed)+"%",401,24,ink,true,span:inner*.55,a:TextAlignment.Left);
                Text(active.Length==0 ? L("预算仅提醒","Alerts only") : used ? L("环内为已用比例","Used %") : L("环内为剩余比例","Left %"),401,22,muted,false,inset+inner*.55,inner*.45,TextAlignment.Right);
                Place(new Border{Width=inner,Height=12,CornerRadius=new CornerRadius(6),Background=Bd2Ink(p,.10)},inset,440);
                Place(new Border{Width=Math.Max(1,inner*elapsed),Height=12,CornerRadius=new CornerRadius(6),Background=Gradient(graphite.C1,graphite.C2,new Point(0,0),new Point(1,0)),
                    Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=graphite.C1,Opacity=.42,BlurRadius=14,ShadowDepth=0}},inset,440);
                break;
            case WidgetKind.dshModels:
                Header(joined ? period+L("花费"," spend") : L("模型 · ","Models · ")+period,48,inner*.48);
                Amount(Cash(total),21,64,graphite,inner*.5,TextAlignment.Right);
                var rows=b.ModelBreakdown(month,total).ToList();
                if (rows.Count>3) rows=[..rows.Take(2),new(L("其他","Other"),rows.Skip(2).Sum(r=>r.Value))];
                if(rows.Count==0)Text(b.Available ? L("这段时间没用","No usage") : L("暂无账本","No ledger"),117,26,muted);
                for(int i=0;i<rows.Count;i++)
                {
                    double y=108+i*40;
                    Key(inset,y+3,26,graphite,i==0?1:i==1?.58:.32);
                    Text(rows[i].Key,y,26,muted,false,inset+22,inner*.68-22);
                    Text(Cash(rows[i].Value),y,26,ink,true,inset+inner*.68,inner*.32,TextAlignment.Right);
                }
                if (b.AccountDebits!=null)
                {
                    var note=LedgerNote(b,month);
                    if (rows.Count<3) Text(note,194,22,muted);
                    else tile.ToolTip=note;
                }
                break;
            case WidgetKind.dshTrend:
                Chart(49,month);
                if(!joined)
                {
                    Header(L("消费趋势 · ","Trend · ")+period,6,inner*.62);
                    Amount(Cash(total),2,35,graphite,inner*.38,TextAlignment.Right);
                }
                else Header(L("消费趋势 · ","Trend · ")+period,6);
                break;
        }
        return new Viewbox {Width=width,Height=height,Stretch=Stretch.Uniform,Child=tile};
    }
}
