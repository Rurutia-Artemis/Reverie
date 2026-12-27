using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReverieWin.Services;

/// <summary>
/// 桥接输入里的原始封面/背景素材（对应原版 RemoteStateBridge 的 m.artwork / m.backdrop）。
/// 由 MainWindow 在每次构造 RemoteBridgeState 时提供；图像对象保持同一引用时桥会跳过重新编码。
/// </summary>
public sealed class RemoteArtworkSource
{
    /// <summary>当前封面（任意尺寸；桥按长边 ≤640 缩放后编码为 JPEG q85 base64）。null 表示当前无封面。</summary>
    public BitmapSource? Cover { get; set; }

    /// <summary>当前背景带（原版 backdrop.image；Windows 版取 BuildBackdrop(cover) 返回的 band），编码为 PNG base64。null 表示无背景。</summary>
    public BitmapSource? Backdrop { get; set; }

    /// <summary>背景亮度（原版 backdrop.luminance；Windows 版即 _hasBackdrop ? _backdropLum : null）。</summary>
    public double? BackdropLuminance { get; set; }
}

/// <summary>
/// 远程协议的媒体编码（原版 RemoteStateBridge 的 jpeg()/hex()）：
/// 封面 JPEG（长边 ≤640、质量 85）与背景 PNG 的 base64；均不含 data: 前缀，base64 为无换行标准编码。
/// 所有方法失败（解码/编码异常）时返回 null，不抛异常（与原版 flatMap 语义一致：该字段省略）。
/// </summary>
public static class RemoteMedia
{
    /// <summary>封面缩放后的最大边长（原版 640）。</summary>
    public const int CoverMaxSide = 640;

    /// <summary>封面 JPEG 质量（原版 0.85 → 85）。</summary>
    public const int CoverJpegQuality = 85;

    /// <summary>
    /// 封面 → base64(JPEG)。长边超过 640 时等比缩到 640×N / N×640，保持宽高比；
    /// 透明像素按 JPEG 规则丢弃 alpha（与原版 CGContext noneSkipLast 一致）。
    /// </summary>
    public static string? EncodeCoverJpeg(BitmapSource? cover)
    {
        if (cover is null) return null;
        try
        {
            var source = Normalize(cover);
            if (source is null) return null;
            var max = Math.Max(source.PixelWidth, source.PixelHeight);
            if (max > CoverMaxSide)
            {
                var scale = (double)CoverMaxSide / max;
                var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                scaled.Freeze();
                source = scaled;
            }
            var encoder = new JpegBitmapEncoder { QualityLevel = CoverJpegQuality };
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>背景带 → base64(PNG)（原版 backdrop.image → PNG；尺寸不缩放）。失败返回 null。</summary>
    public static string? EncodeBackdropPng(BitmapSource? backdrop)
    {
        if (backdrop is null) return null;
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(backdrop));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>颜色 → "#RRGGBBAA"（原版 RemoteStateBridge.hex；大写十六进制，含 alpha）。</summary>
    public static string ToHex(Color color) =>
        $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";

    /// <summary>把封面统一成编码器稳定支持的 Bgra32（sRGB 语义不变），避免索引色/CMYK 等格式让编码器失败。</summary>
    private static BitmapSource? Normalize(BitmapSource source)
    {
        if (source.PixelWidth <= 0 || source.PixelHeight <= 0) return null;
        BitmapSource result = source;
        if (result.Format != PixelFormats.Bgra32)
        {
            var converted = new FormatConvertedBitmap(result, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            result = converted;
        }
        return result;
    }
}
