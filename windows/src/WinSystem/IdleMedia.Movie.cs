using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static TFDeck.WinSystem.MediaFoundation;

namespace TFDeck.WinSystem;

// 동영상과 움직이는 GIF. WPF 로 그리므로 Sta.Alone 의 스레드에서 부른다.
public static partial class IdleMedia
{
    private const long TicksPerSecond = 10_000_000;

    // MARK: - 동영상

    /// <summary>영상 트랙만 RGB 로 풀어 장면마다 돌리고 줄여 다시 압축한다. 소리 트랙은 읽지 않으므로 결과에 소리가 없다.</summary>
    private static byte[] Movie(string path, CancellationToken cancel)
    {
        var started = false;
        IMFSourceReader? reader = null;
        try
        {
            // Media Foundation 이 없는 Windows(N 에디션)면 여기서 실패한다
            MFStartup(MfVersion);
            started = true;
            reader = Reader(path);
            reader.GetNativeMediaType(FirstVideoStream, 0, out var native);
            int turn;
            double fps;
            try
            {
                var attributes = (IMFAttributes)native;
                // 돌려 찍은 영상은 보이는 방향으로 돌린다. 값은 장면이 반시계 방향으로 누워 있는 각도라 그만큼 시계 방향으로 돌린다.
                turn = attributes.GetUINT32(MF_MT_VIDEO_ROTATION, out var rotation) == 0 && rotation is 90 or 180 or 270 ? (int)rotation : 0;
                fps = attributes.GetUINT64(MF_MT_FRAME_RATE, out var rate) == 0 && rate >> 32 != 0 && (uint)rate != 0
                    ? Math.Min(30, (double)(rate >> 32) / (uint)rate)
                    : 30;
            }
            finally
            {
                Marshal.ReleaseComObject(native);
            }
            var decoded = Decoded.Of(reader);
            var size = turn % 180 == 0 ? Fitted(decoded.Shown.Width, decoded.Shown.Height) : Fitted(decoded.Shown.Height, decoded.Shown.Width);
            var painter = new Painter(size.Width, size.Height);
            return Mp4.Make(size.Width, size.Height, fps, mp4 =>
            {
                // 30 장면을 넘으면 사이 장면을 버린다. 시각이 조금씩 어긋나도 버리지 않게 한 칸의 3/4 만 띄운다.
                const long gap = TicksPerSecond / 30 * 3 / 4;
                long? first = null;
                long end = 0;
                long next = 0;
                // 장면의 길이는 다음 장면의 시각을 알아야 정해지므로 하나를 잡아 둔다
                IMFSample? held = null;
                long heldAt = 0;
                while (true)
                {
                    cancel.ThrowIfCancellationRequested();
                    reader.ReadSample(FirstVideoStream, 0, out _, out var flags, out var time, out var sample);
                    if ((flags & ReaderError) != 0) throw new IdleMediaException(IdleMediaFailure.Unreadable, "영상을 끝까지 읽지 못했다");
                    if ((flags & ReaderTypeChanged) != 0) decoded = Decoded.Of(reader);
                    if (sample is not null)
                    {
                        try
                        {
                            first ??= time;
                            var at = time - first.Value;
                            end = Math.Max(end, at + (sample.GetSampleDuration(out var length) == 0 && length > 0 ? length : TicksPerSecond / 30));
                            if (at >= next)
                            {
                                var frame = mp4.Frame(painter.Paint(decoded.Pixels(sample), decoded.Shown.Width, decoded.Shown.Height, PixelFormats.Bgr32, turn), at);
                                if (held is not null) mp4.Write(held, at - heldAt);
                                (held, heldAt, next) = (frame, at, at + gap);
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(sample);
                        }
                    }
                    if ((flags & ReaderEndOfStream) != 0) break;
                }
                if (held is null) throw new IdleMediaException(IdleMediaFailure.Unreadable, "영상에 장면이 없다");
                // 마지막 장면도 제 시간만큼 보이게 끝을 정한다
                mp4.Write(held, Math.Max(1, end - heldAt));
            });
        }
        catch (Exception e) when (e is not (IdleMediaException or OperationCanceledException))
        {
            throw new IdleMediaException(IdleMediaFailure.Unreadable, $"영상을 바꾸지 못했다: {e.Message}", e);
        }
        finally
        {
            if (reader is not null) Marshal.ReleaseComObject(reader);
            if (started) MFShutdown();
        }
    }

    /// <summary>영상 트랙 하나만 골라 장면을 RGB32 로 풀어 주는 리더</summary>
    private static IMFSourceReader Reader(string path)
    {
        MFCreateAttributes(out var attributes, 1);
        try
        {
            attributes.SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, 1);
            MFCreateSourceReaderFromURL(path, attributes, out var reader);
            reader.SetStreamSelection(AllStreams, false);
            reader.SetStreamSelection(FirstVideoStream, true);
            MFCreateMediaType(out var type);
            try
            {
                var wanted = (IMFAttributes)type;
                wanted.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
                wanted.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32);
                reader.SetCurrentMediaType(FirstVideoStream, IntPtr.Zero, type);
            }
            finally
            {
                Marshal.ReleaseComObject(type);
            }
            return reader;
        }
        finally
        {
            Marshal.ReleaseComObject(attributes);
        }
    }

    /// <summary>풀어낸 장면의 모양. Shown 은 그중 보이는 영역이다 (1080p H.264 는 1088 줄로 풀리기도 한다).</summary>
    private readonly record struct Decoded(int Height, int Stride, Int32Rect Shown)
    {
        public static Decoded Of(IMFSourceReader reader)
        {
            reader.GetCurrentMediaType(FirstVideoStream, out var type);
            try
            {
                var attributes = (IMFAttributes)type;
                Marshal.ThrowExceptionForHR(attributes.GetUINT64(MF_MT_FRAME_SIZE, out var packed));
                var (width, height) = ((int)(packed >> 32), (int)(uint)packed);
                var stride = attributes.GetUINT32(MF_MT_DEFAULT_STRIDE, out var given) == 0 ? (int)given : width * 4;
                var shown = new Int32Rect(0, 0, width, height);
                var area = new byte[16];
                if (attributes.GetBlob(MF_MT_MINIMUM_DISPLAY_APERTURE, area, area.Length, out _) == 0)
                {
                    // MFVideoArea: 16.16 고정 소수점 x·y 의 정수 부분, 그 뒤 너비·높이
                    var aperture = new Int32Rect(BitConverter.ToInt16(area, 2), BitConverter.ToInt16(area, 6), BitConverter.ToInt32(area, 8), BitConverter.ToInt32(area, 12));
                    if (aperture is { X: >= 0, Y: >= 0, Width: > 0, Height: > 0 } && aperture.X + aperture.Width <= width && aperture.Y + aperture.Height <= height)
                    {
                        shown = aperture;
                    }
                }
                return new Decoded(height, stride, shown);
            }
            finally
            {
                Marshal.ReleaseComObject(type);
            }
        }

        /// <summary>장면의 보이는 영역을 위에서 아래로 놓인 BGRX 로 꺼낸다</summary>
        public byte[] Pixels(IMFSample sample)
        {
            sample.ConvertToContiguousBuffer(out var buffer);
            try
            {
                var pixels = new byte[Shown.Width * Shown.Height * 4];
                var (shown, row) = (Shown, Shown.Width * 4);
                void Copy(IntPtr top, int pitch)
                {
                    for (var y = 0; y < shown.Height; y++) Marshal.Copy(top + (shown.Y + y) * pitch + shown.X * 4, pixels, y * row, row);
                }
                // 2D 버퍼는 줄 간격의 부호까지 알려 준다. 아니면 형식의 줄 간격을 따른다 (음수면 아래에서 위로 놓였다).
                if (buffer is IMF2DBuffer lines)
                {
                    lines.Lock2D(out var top, out var pitch);
                    try
                    {
                        Copy(top, pitch);
                    }
                    finally
                    {
                        lines.Unlock2D();
                    }
                }
                else
                {
                    buffer.Lock(out var data, out _, out var length);
                    try
                    {
                        // 형식보다 짧은 버퍼를 그대로 읽으면 프로세스가 죽는다
                        if (length < (long)Math.Abs(Stride) * Height) throw new InvalidDataException("장면 버퍼가 형식보다 짧다");
                        Copy(Stride < 0 ? data - Stride * (Height - 1) : data, Stride);
                    }
                    finally
                    {
                        buffer.Unlock();
                    }
                }
                return pixels;
            }
            finally
            {
                Marshal.ReleaseComObject(buffer);
            }
        }
    }

    // MARK: - GIF

    /// <summary>장면마다 정해진 시간을 지켜 MP4 로 바꾼다. 장면은 화면의 일부만 담기도 해서 앞 장면 위에 겹쳐 그린다.</summary>
    private static byte[] GifMovie(string path, CancellationToken cancel)
    {
        try
        {
            using var file = File.OpenRead(path);
            var decoder = new GifBitmapDecoder(file, BitmapCreateOptions.None, BitmapCacheOption.Default);
            var frames = decoder.Frames;
            var screen = Global(decoder);
            var width = Number(screen, "/logscrdesc/Width") ?? frames[0].PixelWidth;
            var height = Number(screen, "/logscrdesc/Height") ?? frames[0].PixelHeight;
            var size = Fitted(width, height);
            var delays = frames.Select(frame => Delay(frame.Metadata as BitmapMetadata)).ToArray();
            var painter = new Painter(size.Width, size.Height);
            return Mp4.Make(size.Width, size.Height, Math.Min(30, frames.Count / delays.Sum()), mp4 =>
            {
                var canvas = new byte[width * height * 4];
                long time = 0;
                for (var i = 0; i < frames.Count; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var metadata = frames[i].Metadata as BitmapMetadata;
                    var disposal = Number(metadata, "/grctlext/Disposal") ?? 0;
                    var before = disposal == 3 ? (byte[])canvas.Clone() : null;
                    var drawn = Overlay(canvas, width, height, frames[i], Number(metadata, "/imgdesc/Left") ?? 0, Number(metadata, "/imgdesc/Top") ?? 0);
                    var duration = (long)Math.Round(delays[i] * TicksPerSecond);
                    mp4.Write(mp4.Frame(painter.Paint(canvas, width, height, PixelFormats.Pbgra32, 0), time), duration);
                    time += duration;
                    // 다음 장면 전에 이 장면을 치운다: 2 는 투명하게, 3 은 그리기 전으로
                    if (disposal == 2) Clear(canvas, width, height, drawn);
                    else if (before is not null) canvas = before;
                }
            });
        }
        catch (Exception e) when (e is not (IdleMediaException or OperationCanceledException))
        {
            throw new IdleMediaException(IdleMediaFailure.Unreadable, $"GIF 를 바꾸지 못했다: {e.Message}", e);
        }
    }

    /// <summary>장면 하나의 시간(초). 너무 짧게 적힌 GIF 는 브라우저처럼 0.1초로 본다.</summary>
    private static double Delay(BitmapMetadata? metadata) =>
        Number(metadata, "/grctlext/Delay") is { } hundredths && hundredths >= 2 ? hundredths / 100.0 : 0.1;

    /// <summary>장면을 [canvas] 의 제자리에 겹친다. 투명한 곳은 앞 장면을 둔다. 그린 영역을 돌려준다.</summary>
    private static Int32Rect Overlay(byte[] canvas, int width, int height, BitmapSource frame, int left, int top)
    {
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
        var (w, h) = (converted.PixelWidth, converted.PixelHeight);
        var pixels = new uint[w * h];
        converted.CopyPixels(pixels, w * 4, 0);
        var target = MemoryMarshal.Cast<byte, uint>(canvas.AsSpan());
        for (var y = 0; y < h; y++)
        {
            var row = top + y;
            if (row < 0 || row >= height) continue;
            for (var x = 0; x < w; x++)
            {
                var column = left + x;
                var pixel = pixels[y * w + x];
                // 맨 위 바이트가 알파다. GIF 의 투명은 0 아니면 255 다
                if (column >= 0 && column < width && pixel >> 24 != 0) target[row * width + column] = pixel;
            }
        }
        return new Int32Rect(left, top, w, h);
    }

    private static void Clear(byte[] canvas, int width, int height, Int32Rect area)
    {
        var target = MemoryMarshal.Cast<byte, uint>(canvas.AsSpan());
        var (from, to) = (Math.Clamp(area.X, 0, width), Math.Clamp(area.X + area.Width, 0, width));
        for (var y = Math.Max(0, area.Y); y < Math.Min(height, area.Y + area.Height); y++) target.Slice(y * width + from, to - from).Clear();
    }

    /// <summary>GIF 전체(논리 화면)의 정보</summary>
    private static BitmapMetadata? Global(BitmapDecoder decoder)
    {
        try
        {
            return decoder.Metadata;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static int? Number(BitmapMetadata? metadata, string query)
    {
        try
        {
            return metadata?.GetQuery(query) is { } value ? Convert.ToInt32(value) : null;
        }
        catch (Exception)
        {
            // 읽을 수 없는 값은 없는 것으로 본다
            return null;
        }
    }

    // MARK: - 공통

    /// <summary>원본 장면을 돌리고 줄여 검은 바탕 위에 그린다. 만든 스레드에서만 쓴다.</summary>
    private sealed class Painter(int width, int height)
    {
        private readonly RenderTargetBitmap target = new(width, height, 96, 96, PixelFormats.Pbgra32);
        private readonly byte[] pixels = new byte[width * height * 4];

        /// <summary>위에서 아래로 놓인 BGRA 장면을 [turn] 도 시계 방향으로 돌려 그린다. 돌려주는 배열은 다음에 부를 때 덮어쓴다.</summary>
        public byte[] Paint(byte[] frame, int frameWidth, int frameHeight, PixelFormat format, int turn)
        {
            // WriteableBitmap 은 Dispatcher 가 돌아야 바뀐 내용이 그리기에 반영되므로 장면마다 새로 만든다
            var source = BitmapSource.Create(frameWidth, frameHeight, 96, 96, format, null, frame, frameWidth * 4);
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var context = visual.RenderOpen())
            {
                // 투명한 곳은 덱의 대기 화면 바탕처럼 검게 둔다
                context.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
                // 돌리기 전 방향의 크기로 가운데에 그린 뒤 가운데를 축으로 돌린다
                var (w, h) = turn % 180 == 0 ? (width, height) : (height, width);
                context.PushTransform(new RotateTransform(turn, width / 2.0, height / 2.0));
                context.DrawImage(source, new Rect((width - w) / 2.0, (height - h) / 2.0, w, h));
                context.Pop();
            }
            target.Clear();
            target.Render(visual);
            target.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }
    }

    /// <summary>소리 없는 H.264(Main) MP4 를 쓴다. 장면은 위에서 아래로 놓인 BGRX 다.</summary>
    private sealed class Mp4
    {
        private readonly IMFSinkWriter writer;
        private readonly uint stream;
        private readonly int width;
        private readonly byte[] nv12;

        /// <summary>[frames] 가 장면을 넣는다. [fps] 는 비트레이트를 정하는 데만 쓴다. 장면의 시각과 길이는 각자 정한다.</summary>
        public static byte[] Make(int width, int height, double fps, Action<Mp4> frames)
        {
            var path = Path.Combine(Path.GetTempPath(), $"tfdeck-idle-{Guid.NewGuid()}.mp4");
            MFStartup(MfVersion);
            try
            {
                var mp4 = new Mp4(path, width, height, fps);
                try
                {
                    frames(mp4);
                    mp4.writer.Finish();
                }
                finally
                {
                    Marshal.ReleaseComObject(mp4.writer);
                }
                return Faststart(File.ReadAllBytes(path));
            }
            finally
            {
                MFShutdown();
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                    // 임시 폴더에 남아도 된다
                }
            }
        }

        private Mp4(string path, int width, int height, double fps)
        {
            this.width = width;
            nv12 = new byte[width * height * 3 / 2];
            MFCreateAttributes(out var attributes, 1);
            // 실시간이 아니므로 기다리지 않고 넣는다
            attributes.SetUINT32(MF_SINK_WRITER_DISABLE_THROTTLING, 1);
            MFCreateSinkWriterFromURL(path, IntPtr.Zero, attributes, out writer);
            Marshal.ReleaseComObject(attributes);

            var output = Type(MFVideoFormat_H264, width, height, fps);
            // 화소 수에 맞춘 비트레이트. 1280×720·30fps 에서 약 3.3 Mbps
            ((IMFAttributes)output).SetUINT32(MF_MT_AVG_BITRATE, (uint)(width * height * fps * 0.12));
            ((IMFAttributes)output).SetUINT32(MF_MT_MPEG2_PROFILE, H264ProfileMain);
            writer.AddStream(output, out stream);
            var input = Type(MFVideoFormat_NV12, width, height, fps);
            ((IMFAttributes)input).SetUINT32(MF_MT_DEFAULT_STRIDE, (uint)width);
            writer.SetInputMediaType(stream, input, null);
            Marshal.ReleaseComObject(output);
            Marshal.ReleaseComObject(input);
            writer.BeginWriting();
        }

        /// <summary>[time](100ns 단위)에 보일 장면. 길이는 Write 에서 정한다.</summary>
        public IMFSample Frame(byte[] pixels, long time)
        {
            Nv12(pixels);
            MFCreateMemoryBuffer((uint)nv12.Length, out var buffer);
            try
            {
                buffer.Lock(out var data, out _, out _);
                Marshal.Copy(nv12, 0, data, nv12.Length);
                buffer.Unlock();
                buffer.SetCurrentLength((uint)nv12.Length);
                MFCreateSample(out var sample);
                sample.AddBuffer(buffer);
                sample.SetSampleTime(time);
                return sample;
            }
            finally
            {
                Marshal.ReleaseComObject(buffer);
            }
        }

        /// <summary>
        /// BGRX 를 BT.709 제한 범위 NV12 로 바꾼다. 색차는 2×2 화소의 평균이다.
        /// MF 가 RGB 를 바꾸게 두면 크기에 따라 BT.601·709 를 골라 색 표시와 어긋난다.
        /// </summary>
        private void Nv12(byte[] bgrx)
        {
            var pixels = nv12.Length * 2 / 3;
            for (var i = 0; i < pixels; i++)
                nv12[i] = (byte)(((187 * bgrx[i * 4 + 2] + 629 * bgrx[i * 4 + 1] + 63 * bgrx[i * 4] + 512) >> 10) + 16);
            var uv = pixels;
            for (var top = 0; top < pixels; top += width * 2)
            {
                for (var x = top; x < top + width; x += 2)
                {
                    int b = 0, g = 0, r = 0;
                    foreach (var at in (ReadOnlySpan<int>)[x, x + 1, x + width, x + width + 1])
                    {
                        b += bgrx[at * 4];
                        g += bgrx[at * 4 + 1];
                        r += bgrx[at * 4 + 2];
                    }
                    // 네 화소의 합이므로 4096 으로 나눈다
                    nv12[uv++] = (byte)(((-103 * r - 347 * g + 450 * b + 2048) >> 12) + 128);
                    nv12[uv++] = (byte)(((450 * r - 409 * g - 41 * b + 2048) >> 12) + 128);
                }
            }
        }

        public void Write(IMFSample sample, long duration)
        {
            try
            {
                sample.SetSampleDuration(duration);
                writer.WriteSample(stream, sample);
            }
            finally
            {
                Marshal.ReleaseComObject(sample);
            }
        }

        /// <summary>
        /// moov 를 mdat 앞으로 옮기고 장면 위치(stco·co64)를 그만큼 민다 (Mac 의 shouldOptimizeForNetworkUse, qt-faststart 와 같은 일).
        /// MF 의 MF_MPEG4SINK_MOOV_BEFORE_MDAT 은 싱크 라이터로 쓰면 mdat 을 깨뜨려 쓰지 않는다.
        /// </summary>
        private static byte[] Faststart(byte[] file)
        {
            var top = Boxes(file, 0, file.Length);
            var mdat = top.FindIndex(box => box.Kind == "mdat");
            var moov = top.FindIndex(box => box.Kind == "moov");
            if (mdat < 0 || moov < mdat) return file;
            var (at, size, from) = (top[moov].Start, top[moov].Size, top[mdat].Start);
            var moved = file.AsSpan(at, size).ToArray();
            ShiftChunks(moved, 8, size, size);
            var result = new byte[file.Length];
            file.AsSpan(0, from).CopyTo(result);
            moved.CopyTo(result.AsSpan(from));
            file.AsSpan(from, at - from).CopyTo(result.AsSpan(from + size));
            file.AsSpan(at + size).CopyTo(result.AsSpan(at + size));
            return result;
        }

        /// <summary>[start, end) 안의 상자들</summary>
        private static List<(string Kind, int Start, int Size)> Boxes(byte[] data, int start, int end)
        {
            var boxes = new List<(string, int, int)>();
            for (var at = start; at + 8 <= end;)
            {
                long size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));
                if (size == 1 && at + 16 <= end) size = (long)BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(at + 8));
                else if (size == 0) size = end - at;
                if (size < 8 || at + size > end) break;
                boxes.Add((Encoding.ASCII.GetString(data, at + 4, 4), at, (int)size));
                at += (int)size;
            }
            return boxes;
        }

        private static void ShiftChunks(byte[] moov, int start, int end, int delta)
        {
            foreach (var (kind, at, size) in Boxes(moov, start, end))
            {
                if (kind is "trak" or "mdia" or "minf" or "stbl")
                {
                    ShiftChunks(moov, at + 8, at + size, delta);
                    continue;
                }
                if (kind is not ("stco" or "co64")) continue;
                var width = kind == "stco" ? 4 : 8;
                var count = BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(at + 12));
                for (var i = 0; i < count; i++)
                {
                    var entry = moov.AsSpan(at + 16 + i * width, width);
                    if (width == 4) BinaryPrimitives.WriteUInt32BigEndian(entry, BinaryPrimitives.ReadUInt32BigEndian(entry) + (uint)delta);
                    else BinaryPrimitives.WriteUInt64BigEndian(entry, BinaryPrimitives.ReadUInt64BigEndian(entry) + (ulong)delta);
                }
            }
        }

        private static IMFMediaType Type(Guid subtype, int width, int height, double fps)
        {
            MFCreateMediaType(out var type);
            var attributes = (IMFAttributes)type;
            attributes.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
            attributes.SetGUID(MF_MT_SUBTYPE, subtype);
            attributes.SetUINT64(MF_MT_FRAME_SIZE, Pack((uint)width, (uint)height));
            attributes.SetUINT64(MF_MT_FRAME_RATE, Pack((uint)Math.Round(fps * 1000), 1000));
            attributes.SetUINT64(MF_MT_PIXEL_ASPECT_RATIO, Pack(1, 1));
            attributes.SetUINT32(MF_MT_INTERLACE_MODE, Progressive);
            // 색 규격을 적지 않으면 재생기마다 짐작이 달라 색이 바뀐다
            attributes.SetUINT32(MF_MT_YUV_MATRIX, MatrixBt709);
            attributes.SetUINT32(MF_MT_VIDEO_PRIMARIES, PrimariesBt709);
            attributes.SetUINT32(MF_MT_TRANSFER_FUNCTION, Transfer709);
            attributes.SetUINT32(MF_MT_VIDEO_NOMINAL_RANGE, RangeLimited);
            return type;
        }
    }
}
