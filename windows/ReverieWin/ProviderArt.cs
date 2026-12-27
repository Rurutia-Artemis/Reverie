using System.Windows;
using System.Windows.Media;

namespace ReverieWin;

// Shared by the panel, studio previews and settings. The dashboard theme controls
// readability, while the provider (independent of which page hosts it) owns its hue.
internal static class ProviderArt
{
    public const string DshA="34353A", DshB="66686F";
    public const string CooA="455775", CooB="8495B1";
    public const string CodexA="685B9E", CodexB="A49BC6";
    public static (Color C1,Color C2) Dsh(bool light, bool secondary=false) =>
        (light,secondary) switch
        {
            (true,false) => (Sk.Hex(DshA),Sk.Hex(DshB)),
            (true,true) => (Sk.Hex("72747A"),Sk.Hex("A5A7AF")),
            (false,false) => (Sk.Hex("777981"),Sk.Hex("D1D2D8")),
            _ => (Sk.Hex("55575F"),Sk.Hex("A0A2AB"))
        };
    public static (Color C1,Color C2) Codex(bool light,string id) =>
        (light,id.EndsWith(".fiveHour",StringComparison.Ordinal) ? "fiveHour" :
            id.EndsWith(".credits",StringComparison.Ordinal) ? "credits" : "weekly") switch
        {
            (true,"fiveHour") => (Sk.Hex("8277A5"),Sk.Hex("C6C4D5")),
            (true,"credits") => (Sk.Hex("736C88"),Sk.Hex("B3B2C7")),
            (true,_) => (Sk.Hex(CodexA),Sk.Hex(CodexB)),
            (false,"fiveHour") => (Sk.Hex("9C98B8"),Sk.Hex("EBEAF4")),
            (false,"credits") => (Sk.Hex("AAA6C5"),Sk.Hex("E3E1ED")),
            _ => (Sk.Hex("A399D6"),Sk.Hex("E1DBF4"))
        };

    public static (Color C1,Color C2) Antigravity(bool light) =>
        light ? (Sk.Hex("6A4BF0"),Sk.Hex("A08CFF")) : (Sk.Hex("7B5CFF"),Sk.Hex("B7A3FF"));

    public static (Color C1,Color C2) Pet(bool light,string? model)
    {
        var id=(model??"").Trim().ToLowerInvariant();
        if (id.Contains("deepseek") || id.StartsWith("ds-"))
            return light ? (Sk.Hex("2050C6"),Sk.Hex("488CFF")) : (Sk.Hex("5897FF"),Sk.Hex("99CCFF"));
        if (id.Contains("gemini") || id.Contains("antigravity")) return Antigravity(light);
        if (id.Contains("gpt") || id.Contains("codex") || id.Contains("openai") ||
            id.Split('/').Last().Split('-')[0] is "o1" or "o3" or "o4")
            return Codex(light,"weekly");
        if (id.Contains("claude"))
            return light ? (Sk.Hex("AA4D30"),Sk.Hex("DA815A")) : (Sk.Hex("EC8664"),Sk.Hex("FFBD99"));
        return Coo(light);
    }

    public static (Color C1,Color C2) Coo(bool light) =>
        light ? (Sk.Hex(CooA),Sk.Hex(CooB)) : (Sk.Hex("93A6C5"),Sk.Hex("CDD7E6"));

    public static LinearGradientBrush Brush(Color a,Color b,Point start,Point end) =>
        new(a,b,start,end);
}
