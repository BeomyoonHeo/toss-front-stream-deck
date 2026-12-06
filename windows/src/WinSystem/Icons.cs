using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TFDeck.Deck;

namespace TFDeck.WinSystem;

/// <summary>키 아이콘을 PNG 로 그린다. 규격이 권장하는 256×256 이다.</summary>
public static class Icons
{
    public const int Size = 256;

    /// <summary>앱이 없거나 기호 이름이 틀리면 null</summary>
    public static byte[]? Png(IconSource source) => Sta.Run(() =>
    {
        if (source.AppPath is { } path)
        {
            // shell:AppsFolder\… 가 아닌 경로는 파일이 있어야 한다
            if (!path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && !File.Exists(path)) return null;
            return Shell.Icon(path, Size) is { } icon ? Render(icon, 1) : null;
        }
        // 단색으로 그린다. 덱은 tint 아이콘의 불투명도만 쓴다.
        if (source.Symbol is { } name && Symbols.Path(name) is { } outline)
        {
            var symbol = new DrawingImage(new GeometryDrawing(Brushes.Black, null, Geometry.Parse("F0 " + outline)));
            return Render(symbol, 0.75);
        }
        return null;
    });

    /// <summary>앨범 아트처럼 받은 이미지를 같은 크기로 줄인다. 덱의 한도(512 KiB)를 넘지 않게 한다.</summary>
    public static byte[]? Png(byte[] image) => Sta.Run(() =>
    {
        try
        {
            using var stream = new MemoryStream(image);
            return Render(BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], 1);
        }
        catch (Exception)
        {
            // 읽을 수 없는 그림이다
            return null;
        }
    });

    /// <summary>가운데에 비율을 지켜 [fill] 만큼 채운다.</summary>
    private static byte[] Render(ImageSource image, double fill)
    {
        var scale = Size * fill / Math.Max(image.Width, image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(image, new Rect((Size - width) / 2, (Size - height) / 2, width, height));
        }
        var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}
