using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReverieWin.Services;

// An allow-list format, never a copy of the user profile. The only optional
// payload is the active layout, with local labels and provider badges removed.
internal sealed class ThemePackage
{
    public required int Version {get;init;}
    public required string Theme {get;init;}
    public required string Finish {get;init;}
    public required double Glow {get;init;}
    public required string Text {get;init;}
    public required int Gallery {get;init;}
    public required double Weight {get;init;}
    public required double Roundness {get;init;}
    public required string Tint {get;init;}
    public required string Cover {get;init;}
    public int TextPercent {get;init;}=100;
    public int Radius {get;init;}=32;
    public int Shadow {get;init;}=100;
    public string? Layout {get;init;}
    internal const int Limit=2*1024*1024;
    private static readonly JsonSerializerOptions Options=new()
    {
        WriteIndented=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };

    internal static ThemePackage Capture(bool layout,bool share=false)
    {
        string? code=null;
        if(layout)
        {
            code=AppSettings.BoardLayout??new BoardSettings().Code();
            if(share)
            {
                var raw=BoardDocument.Restore()??new BoardSettings();
                var clean=new BoardSettings{Preset=raw.Preset};
                foreach(var profile in Enum.GetValues<BoardProfile>())
                {
                    var saved=raw.LayoutFor(profile);
                    foreach(var page in saved.Pages)
                    foreach(var widget in page.Widgets)
                    {
                        var c=widget.Config;
                        c.CustomTitle=c.PlanBadge=c.PlanBadgeProvider=null;
                        c.SelectedItems=c.SpendSources=null;
                    }
                    clean.Save(saved,profile);
                }
                code=clean.Code();
            }
        }
        return new ThemePackage{
            Version=1,Theme=AppSettings.Theme,Finish=AppSettings.GlowFinish,Glow=AppSettings.GlowStrength,
            Text=AppSettings.TextColor,Gallery=AppSettings.WidgetBoxTransparency,Weight=AppSettings.FontWeightAdjust,
            Roundness=AppSettings.FontBevel,Tint=AppSettings.CoverTint,Cover=AppSettings.CoverStyle,
            TextPercent=AppSettings.TileTextPercent,Radius=AppSettings.CardRadius,Shadow=AppSettings.CardShadowPercent,Layout=code
        };
    }

    // Imported layouts can only contain structural IDs from the editor and
    // built-in providers. Never re-export arbitrary metadata from an old layout.
    private static bool Portable(BoardPage page)
    {
        if(page.Id is not ("music" or "quota" or "cost" or "mixed" or "original-quota" or "original-cost" or WindowsPages.CooId or WindowsPages.MeterId)
            && !Guid.TryParse(page.Id,out _))return false;
        if(!Enum.IsDefined(page.Role) || !Enum.IsDefined(page.TrackMode) ||
           page.Source is not (null or "coo" or "original" or "dsh" or "shared"))return false;
        foreach(var w in page.Widgets)
        {
            var c=w.Config;
            if(c==null || !Enum.IsDefined(w.Kind) || !Enum.IsDefined(w.Surface) ||
                !Enum.IsDefined(c.Align) || !Enum.IsDefined(c.DisplayMode) ||
                c.Style.HasValue && !Enum.IsDefined(c.Style.Value) ||
                c.Cover.HasValue && !Enum.IsDefined(c.Cover.Value) ||
                c.PeriodOverride.HasValue && !Enum.IsDefined(c.PeriodOverride.Value) ||
                c.Provider is not ("claude" or "codex" or "antigravity" or "dsh" or "dshThird" or "deepseek" or "coo") ||
                c.CustomTitle!=null || c.PlanBadge!=null || c.PlanBadgeProvider!=null || c.SelectedItems!=null || c.SpendSources!=null)
                return false;
            if(!Guid.TryParse(w.Id,out _) && (!Enum.TryParse<WidgetKind>(w.Id.Split('-')[0],out _) || !System.Text.RegularExpressions.Regex.IsMatch(w.Id,
               @"^[A-Za-z]{1,32}-[0-9]{1,2}-[0-9]{1,2}(?:-[A-Fa-f0-9]{6})?\z",System.Text.RegularExpressions.RegexOptions.CultureInvariant)))return false;
        }
        return true;
    }
    internal static ThemePackage? Decode(byte[] input)
    {
        if(input.Length>Limit)return null;
        try
        {
            var p=JsonSerializer.Deserialize<ThemePackage>(input,Options);
            if(p==null || p.Version!=1 || p.Theme is not ("night" or "light" or "pink" or "butter" or "system")
                || p.Finish is not ("classic" or "frost" or "velvet" or "aurora")
                || p.Text is not {Length:7} || p.Text[0]!='#' || !p.Text[1..].All(char.IsAsciiHexDigit)
                || p.Tint is not ("none" or "light" or "normal" or "strong")
                || p.Cover is not ("fullBleed" or "framed") || p.Glow is <0 or >1
                || p.Weight is < -3 or >3 || p.Roundness is <1 or >100 || p.Gallery is <0 or >100
                || p.TextPercent is not (90 or 100 or 110) || p.Radius is <0 or >56 || p.Shadow is <0 or >100)return null;
            if(p.Layout!=null)
            {
                var board=BoardDocument.ParseShareCode(p.Layout);
                // Refuse silently dropped pages or unknown widget types rather than
                // applying the fallback layout generated for a damaged file.
                if(board==null || board.Code()!=p.Layout || !BoardDocument.ValidateAll(board) ||
                    board.Shelved!=null || board.SavedLayouts().Any(l=>l.Pages.Any(pg=>!Portable(pg))))return null;
            }
            return p;
        }
        catch(Exception ex) when(ex is JsonException or ArgumentException or InvalidOperationException or NullReferenceException or OverflowException){return null;}
    }
    internal byte[] Encode()=>JsonSerializer.SerializeToUtf8Bytes(this,Options);
    internal bool Commit()
    {
        var old=Capture(Layout!=null);
        var oldBoard=AppSettings.BoardLayout;
        Apply();
        if(AppSettings.TrySave())return true;
        old.Apply();AppSettings.BoardLayout=oldBoard;
        return false;
    }
    private void Apply()
    {
        AppSettings.Theme=Theme;
        AppSettings.GlowFinish=Finish;
        AppSettings.GlowStrength=Glow;
        AppSettings.TextColor=Text;
        AppSettings.WidgetBoxTransparency=Gallery;
        AppSettings.FontWeightAdjust=Weight;
        AppSettings.FontBevel=Roundness;
        AppSettings.CoverTint=Tint;
        AppSettings.CoverStyle=Cover;
        AppSettings.TileTextPercent=TextPercent;
        AppSettings.CardRadius=Radius;
        AppSettings.CardShadowPercent=Shadow;
        if(Layout!=null)AppSettings.BoardLayout=Layout;
    }
}
