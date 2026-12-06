using TFDeck.Deck;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace TFDeck.WinSystem;

public enum IdleMediaFailure
{
    /// <summary>사진이나 동영상이 아니다</summary>
    Unsupported,
    /// <summary>읽거나 바꾸지 못했다</summary>
    Unreadable,
    /// <summary>바꾼 뒤에도 64 MiB 를 넘는다</summary>
    TooLarge,
}

public sealed class IdleMediaException(IdleMediaFailure failure, string? detail = null, Exception? inner = null)
    : Exception(detail ?? failure.ToString(), inner)
{
    public IdleMediaFailure Failure { get; } = failure;
}

/// <summary>
/// 대기 화면 파일을 덱에 맞게 만든다 (규격의 '대기 화면').
/// 긴 변을 1280 px 이하로 줄이고, 사진은 JPEG, 동영상과 움직이는 GIF 는 소리 없는 H.264 MP4 로 바꾼다.
/// </summary>
public static partial class IdleMedia
{
    public const int LongSide = 1280;
    /// <summary>덱이 받는 최대 크기 (64 MiB)</summary>
    public const int MaxSize = 64 << 20;

    public static async Task<(byte[] Data, IdleKind Kind)> PrepareAsync(string path, CancellationToken cancel = default)
    {
        StorageFile file;
        try
        {
            file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new IdleMediaException(IdleMediaFailure.Unsupported, e.Message, e);
        }
        // 확장자에 등록된 형식으로 가린다 (Mac 의 UTType 처럼)
        (byte[] Data, IdleKind Kind) result;
        if (file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            result = await Picture(file, cancel).ConfigureAwait(false);
        }
        else if (file.ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
        {
            result = (await Sta.Alone(() => Movie(path, cancel)).ConfigureAwait(false), IdleKind.Video);
        }
        else
        {
            throw new IdleMediaException(IdleMediaFailure.Unsupported);
        }
        if (result.Data.Length > MaxSize) throw new IdleMediaException(IdleMediaFailure.TooLarge, $"{result.Data.Length} 바이트");
        return result;
    }

    // MARK: - 사진

    /// <summary>움직이는 GIF 는 동영상으로, 나머지는 JPEG 로</summary>
    private static async Task<(byte[], IdleKind)> Picture(StorageFile file, CancellationToken cancel)
    {
        try
        {
            using var stream = await file.OpenReadAsync().AsTask(cancel).ConfigureAwait(false);
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancel).ConfigureAwait(false);
            if (decoder.FrameCount <= 1 || decoder.DecoderInformation.CodecId != BitmapDecoder.GifDecoderId)
            {
                return (await Jpeg(decoder, cancel).ConfigureAwait(false), IdleKind.Image);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new IdleMediaException(IdleMediaFailure.Unreadable, $"사진을 읽지 못했다: {e.Message}", e);
        }
        return (await Sta.Alone(() => GifMovie(file.Path, cancel)).ConfigureAwait(false), IdleKind.Video);
    }

    /// <summary>사진의 방향 정보를 반영하고, 작은 사진은 키우지 않는다</summary>
    private static async Task<byte[]> Jpeg(BitmapDecoder decoder, CancellationToken cancel)
    {
        var scale = Math.Min(1, (double)LongSide / Math.Max(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight));
        // 줄이기는 방향을 돌리기 전에 하므로 원래 방향의 크기에 비율을 곱한다
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale)),
            ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        // 투명한 곳은 덱의 대기 화면 바탕처럼 검게 된다 (미리 곱한 알파를 버리므로)
        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(cancel).ConfigureAwait(false);
        using var output = new InMemoryRandomAccessStream();
        var options = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(0.85f, PropertyType.Single) };
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options).AsTask(cancel).ConfigureAwait(false);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync().AsTask(cancel).ConfigureAwait(false);
        return await Streams.ReadAll(output).ConfigureAwait(false);
    }

    // MARK: - 공통

    /// <summary>긴 변이 LongSide 이하이고, H.264 가 받는 짝수 크기</summary>
    private static (int Width, int Height) Fitted(int width, int height)
    {
        var scale = Math.Min(1, (double)LongSide / Math.Max(width, height));
        int Even(int v) => Math.Max(2, (int)Math.Floor(v * scale / 2) * 2);
        return (Even(width), Even(height));
    }
}
