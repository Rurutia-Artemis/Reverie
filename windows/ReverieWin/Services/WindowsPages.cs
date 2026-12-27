using System.Collections.Generic;
using System.Linq;

namespace ReverieWin.Services;

// Expand legacy layouts on a clone. The editor always sees both sets, even when
// the display is filtered. An explicit source also marks migrated custom pages.
internal static class WindowsPages
{
    internal static readonly IReadOnlyList<BoardPage> Classic =
        Legacy(BoardLayout.Official(BoardPreset.auto, BoardProfile.ultrawide), BoardProfile.ultrawide).Pages;
    public const string MeterId = "dsh-meter";

    public const string CooId = "coo-ledger";

    internal static bool DetectedGemini {get;set;}
    internal static bool DetectedDragon {get;set;}
    private static bool HasDragon => AppSettings.DragonLedger==null ? DetectedDragon :
        !string.IsNullOrWhiteSpace(AppSettings.DragonLedger);
    private static bool HasGemini => AppSettings.GeminiLedger==null ? DetectedGemini :
        !string.IsNullOrWhiteSpace(AppSettings.GeminiLedger);
    internal static BoardPage Pets(BoardProfile profile) => Pets(profile,HasDragon,HasGemini);

    // A cosmetic change alone shouldn't lock a one-pet layout to one pet.
    private static void CopyPetTransparency(BoardPage source, BoardPage target)
    {
        foreach (var widget in target.Widgets)
        {
            var saved = source.Widgets.FirstOrDefault(w => w.Kind == widget.Kind)?.Config;
            if (saved == null) continue;
            widget.Config.Transparency = saved.Transparency;
            widget.Config.CardTransparency = saved.CardTransparency;
        }
    }

    private static bool AdaptivePets(BoardPage page, BoardProfile profile)
    {
        var reference = Pets(profile, page.Widgets.Any(w=>w.Kind==WidgetKind.cooDragon),
            page.Widgets.Any(w=>w.Kind==WidgetKind.cooGemini));
        CopyPetTransparency(page, reference);
        return page.Same(reference);
    }

    // A saved path alone is not a pet. Filter the live page only, leaving the
    // editor and saved widget positions intact if the ledger returns later.
    internal static BoardPage VisiblePets(BoardPage page, BoardProfile profile, MagneticGrid grid, UsageSnapshot data)
    {
        bool Present(WidgetKind kind) => kind switch
        {
            WidgetKind.cooWhale => (data.Whale ?? data.Coo).Available,
            WidgetKind.cooDragon => data.Dragon.Available,
            WidgetKind.cooGemini => data.GeminiPet.Available,
            _ => true
        };
        if (!page.Widgets.Any(w=>!Present(w.Kind))) return page;
        if (page.Id==CooId && grid.Same(MagneticGrid.Standard(profile)) &&
            AdaptivePets(page,profile))
        {
            var active=page.Widgets.Where(w=>w.Kind is WidgetKind.cooWhale or WidgetKind.cooDragon or WidgetKind.cooGemini)
                .Select(w=>w.Kind).Where(Present).ToArray();
            var live=Pets(profile,active.Length==2,false);
            for(int i=0;i<active.Length;i++)
            {
                var slot=live.Widgets[i+2].Slot;
                live.Widgets[i+2]=BoardLayout.Widget(active[i],slot.Col,slot.Row,slot.ColSpan,slot.RowSpan,"coo");
            }
            if(active.Length==0)
            {
                var first=live.Widgets[2].Slot;
                var last=live.Widgets[^1].Slot;
                live.Widgets.RemoveAt(2);
                live.Widgets[^1]=BoardLayout.Widget(WidgetKind.cooHistory,first.Col,first.Row,
                    last.Col+last.ColSpan-first.Col,last.Row+last.RowSpan-first.Row,"coo");
            }
            CopyPetTransparency(page, live);
            return live;
        }
        var custom=page.Clone();
        custom.Widgets.RemoveAll(w=>!Present(w.Kind));
        return custom;
    }

    internal static BoardPage Pets(BoardProfile profile, bool dragon, bool gemini)
    {
        bool trio=dragon && gemini, solo=!dragon && !gemini;
        var slots = solo ? profile switch
        {
            BoardProfile.ultrawide => new[] { (0,0,2,1), (0,1,2,1), (2,0,7,2), (9,0,8,2) },
            BoardProfile.landscape => new[] { (0,0,3,1), (3,0,3,1), (0,1,3,3), (3,1,3,3) },
            BoardProfile.square => new[] { (0,0,2,1), (2,0,2,1), (0,1,2,3), (2,1,2,3) },
            _ => new[] { (0,0,1,1), (1,0,1,1), (0,1,2,2), (0,3,2,2) }
        } : trio ? profile switch
        {
            BoardProfile.ultrawide => new[] { (0,0,2,1), (0,1,2,1), (2,0,4,2), (6,0,4,2), (10,0,4,2), (14,0,3,2) },
            BoardProfile.landscape => new[] { (0,0,1,2), (0,2,1,2), (1,0,2,2), (3,0,3,2), (1,2,2,2), (3,2,3,2) },
            BoardProfile.square => new[] { (0,0,2,1), (2,0,2,1), (0,1,2,2), (2,1,2,2), (0,3,2,1), (2,3,2,1) },
            _ => new[] { (0,0,1,1), (1,0,1,1), (0,1,1,2), (1,1,1,2), (0,3,1,2), (1,3,1,2) }
        } : profile switch
        {
            BoardProfile.ultrawide => new[] { (0,0,2,1), (0,1,2,1), (2,0,5,2), (7,0,5,2), (12,0,5,2) },
            BoardProfile.landscape => new[] { (0,0,3,1), (3,0,3,1), (0,1,2,3), (2,1,2,3), (4,1,2,3) },
            BoardProfile.square => new[] { (0,0,2,1), (0,1,2,1), (2,0,2,2), (0,2,2,2), (2,2,2,2) },
            _ => new[] { (0,0,1,1), (1,0,1,1), (0,1,1,2), (1,1,1,2), (0,3,2,2) }
        };
        WidgetKind[] kinds = solo
            ? [WidgetKind.cooToday, WidgetKind.clock, WidgetKind.cooWhale, WidgetKind.cooHistory]
            : trio
            ? [WidgetKind.cooToday, WidgetKind.clock, WidgetKind.cooWhale, WidgetKind.cooDragon, WidgetKind.cooGemini, WidgetKind.cooHistory]
            : [WidgetKind.cooToday, WidgetKind.clock, WidgetKind.cooWhale, dragon ? WidgetKind.cooDragon : WidgetKind.cooGemini, WidgetKind.cooHistory];
        var page = new BoardPage { Id=CooId, Source="coo", Role=BoardPageRole.cost,
            Widgets=slots.Select((s,i)=>BoardLayout.Widget(kinds[i],s.Item1,s.Item2,s.Item3,s.Item4,"coo")).ToList() };
        page.Widgets[0].Surface=WidgetSurface.transparent;
        return page;
    }

    internal static BoardPage Meter(BoardProfile profile)
    {
        var page=OldMeter(profile);
        var models=page.Widgets.Single(w=>w.Kind==WidgetKind.dshModels);
        models.Kind=WidgetKind.dshAccount;
        models.Id=models.Id.Replace("dshModels","dshAccount");
        return page;
    }

    private static BoardPage OldMeter(BoardProfile profile)
    {
        if (profile != BoardProfile.ultrawide) return PreviousMeter(profile);
        // Keep the five DSH tiles independently selectable on the same 2+5+5+5
        // tracks as QuotaPage. The last two share one surface while stacked.
        var page = new BoardPage { Id = MeterId, Source = "dsh", Role = BoardPageRole.quota };
        void Add(WidgetKind kind, int col, int row, int width, int height) =>
            page.Widgets.Add(BoardLayout.Widget(kind,col,row,width,height,"dsh"));
        Add(WidgetKind.dshToday,0,0,2,1);
        page.Widgets[0].Surface = WidgetSurface.transparent;
        Add(WidgetKind.clock,0,1,2,1);
        Add(WidgetKind.dshBalance,2,0,5,2);
        Add(WidgetKind.dshBudget,7,0,5,2);
        Add(WidgetKind.dshModels,12,0,5,1);
        Add(WidgetKind.dshTrend,12,1,5,1);
        return page;
    }

    internal static BoardPage PreviousMeter(BoardProfile profile)
    {
        var slots = profile switch
        {
            BoardProfile.ultrawide => new[] { (0,0,4,1), (0,1,4,1), (4,0,5,2), (9,0,4,2), (13,0,4,2) },
            BoardProfile.landscape => new[] { (0,0,3,1), (3,0,3,1), (0,1,2,3), (2,1,2,3), (4,1,2,3) },
            BoardProfile.square => new[] { (0,0,2,1), (0,1,2,1), (2,0,2,2), (0,2,2,2), (2,2,2,2) },
            _ => new[] { (0,0,1,1), (1,0,1,1), (0,1,2,2), (0,3,1,2), (1,3,1,2) }
        };
        WidgetKind[] kinds = [WidgetKind.dshToday, WidgetKind.dshBalance, WidgetKind.dshTrend, WidgetKind.dshBudget, WidgetKind.dshModels];
        return new BoardPage { Id = MeterId, Source = "dsh", Role = BoardPageRole.quota,
            Widgets = slots.Select((s,i) => BoardLayout.Widget(kinds[i],s.Item1,s.Item2,s.Item3,s.Item4,"dsh")).ToList() };
    }

    internal static BoardLayout DefaultLayout(BoardPreset preset, BoardProfile profile) =>
        Expand(BoardLayout.Official(preset, profile), profile);

    internal static BoardLayout EditLayout(this BoardSettings settings, BoardProfile profile) =>
        Expand(settings.LayoutFor(profile), profile);

    private static BoardLayout Expand(BoardLayout layout, BoardProfile profile)
    {
        layout = Legacy(layout,profile);
        if (profile == BoardProfile.ultrawide)
        {
            int meter = layout.Pages.FindIndex(pg => pg.Id == MeterId);
            if (meter >= 0 && layout.Pages[meter].Same(PreviousMeter(profile)))
                layout.Pages[meter] = OldMeter(profile);
        }
        // Replace the former pair only as a unit, preserving edited and deleted pages.
        var old = Legacy(BoardLayout.Official(BoardPreset.auto,profile),profile);
        int i = layout.Pages.FindIndex(p => p.Same(old.Pages[1]));
        int j = layout.Pages.FindIndex(p => p.Same(old.Pages[3]));
        if (i >= 0 && j >= 0 && !layout.Pages.Any(p => p.Id == MeterId))
        {
            layout.Pages[i] = OldMeter(profile);
            layout.Pages.RemoveAt(j);
        }
        // Upgrade only a stock meter. The new account widget marks migration,
        // so explicitly removing Coo in Studio stays permanent.
        int stock=layout.Pages.FindIndex(pg=>pg.Same(OldMeter(profile)));
        if (stock>=0)
        {
            layout.Pages[stock]=Meter(profile);
            if (layout.Pages.Count<BoardDocument.MaxPages && layout.Pages.All(p=>p.Id!=CooId))
                layout.Pages.Insert(stock+1,Pets(profile));
        }
        // Only adapt an untouched Coo page. Custom tiles, deleted pages and shared
        // layouts without the standard grid must not be overwritten by a new link.
        if (layout.Grid.Same(MagneticGrid.Standard(profile)))
        {
            int pets=layout.Pages.FindIndex(pg=>pg.Id==CooId);
            if(pets>=0)
            {
                var current=layout.Pages[pets];
                bool dragon=current.Widgets.Any(w=>w.Kind==WidgetKind.cooDragon);
                bool gemini=current.Widgets.Any(w=>w.Kind==WidgetKind.cooGemini);
                if ((dragon!=HasDragon || gemini!=HasGemini) && AdaptivePets(current,profile))
                {
                    var adapted = Pets(profile);
                    CopyPetTransparency(current, adapted);
                    layout.Pages[pets]=adapted;
                }
            }
        }
        return layout;
    }

    internal static BoardLayout Legacy(BoardLayout layout, BoardProfile profile)
    {
        if (layout.Pages.Any(p => p.Source != null)) return layout;
        var templates = BoardLayout.Official(BoardPreset.auto, profile).Pages;
        var pages = new List<BoardPage>();
        int room = BoardDocument.MaxPages - layout.Pages.Count;
        foreach (var page in layout.Pages)
        {
            pages.Add(page);
            bool standard = (page.Id == "quota" && page.Role == BoardPageRole.quota)
                || (page.Id == "cost" && page.Role == BoardPageRole.cost);
            page.Source = standard ? "dsh" : "shared";
            if (standard || page.Id == "mixed")
                foreach (var w in page.Widgets.Where(w => w.Kind == WidgetKind.quotaProvider))
                    w.Config.Provider = w.Config.Provider switch
                    {
                        "claude" => "dsh", "codex" => "coo", "antigravity" => "dshThird",
                        _ => w.Config.Provider
                    };
            if (!standard || room <= 0 || layout.Pages.Any(p => p.Id == "original-" + page.Id)) continue;
            var original = templates.First(p => p.Role == page.Role).Clone();
            original.Id = "original-" + page.Id;
            original.Source = "original";
            pages.Add(original);
            room--;
        }
        layout.Pages = pages;
        return layout;
    }

    internal static BoardLayout DisplayLayout(this BoardSettings settings, BoardProfile profile)
    {
        var layout = settings.EditLayout(profile);
        if (AppSettings.Ambient.Enabled)
        {
            layout.Pages=AppSettings.Ambient.Resolve(layout,profile);
            return layout;
        }
        if (AppSettings.PageMode is "dsh" or "original")
        {
            var visible = layout.Pages.Where(p => p.Source is not ("original" or "dsh" or "coo") || p.Source=="coo" && AppSettings.PageMode=="dsh"
                || p.Source == AppSettings.PageMode).ToList();
            if (visible.Count > 0) layout.Pages = visible;
        }
        return layout;
    }
}
