using Windows.Storage.Streams;

namespace TFDeck.WinSystem;

internal static class Streams
{
    /// <summary>WinRT 스트림의 처음부터 끝까지</summary>
    public static async Task<byte[]> ReadAll(IRandomAccessStream stream)
    {
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size).AsTask().ConfigureAwait(false);
        var bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);
        return bytes;
    }
}
