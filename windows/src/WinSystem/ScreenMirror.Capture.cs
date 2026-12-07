using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;
using static TFDeck.WinSystem.Direct3D;
using static TFDeck.WinSystem.MediaFoundation;

namespace TFDeck.WinSystem;

public sealed partial class ScreenMirror
{
    /// <summary>
    /// Windows.Graphics.Capture 로 화면 하나를 기록하고, 장면을 CPU 로 읽어 줄인 뒤 NV12 로 바꾼다.
    /// 이벤트 처리기 말고는 일하는 스레드에서만 쓴다.
    /// </summary>
    private sealed class Capture : IDisposable
    {
        private const int Buffers = 2;
        private const DirectXPixelFormat Format = DirectXPixelFormat.B8G8R8A8UIntNormalized;

        /// <summary>창을 기록하면 그 핸들, 화면 전체면 0</summary>
        private readonly IntPtr window;
        private ID3D11Device? device;
        private ID3D11DeviceContext? context;
        private IDirect3DDevice? direct3D;
        private GraphicsCaptureItem? item;
        private Direct3D11CaptureFramePool? pool;
        private GraphicsCaptureSession? session;
        private TypedEventHandler<Direct3D11CaptureFramePool, object>? arrived;
        private TypedEventHandler<GraphicsCaptureItem, object>? closed;
        private SizeInt32 poolSize;
        /// <summary>장면을 CPU 로 읽으려고 옮겨 두는 텍스처</summary>
        private IntPtr staging;
        private (int Width, int Height) stagingSize;
        private byte[] source = [];
        private byte[] bgrx = [];
        private Shrinker? shrinker;

        /// <summary>[sourceId] 를 기록할 준비를 한다. 그런 화면이나 창이 없거나 이 Windows 가 화면 기록을 못 하면 null</summary>
        public static Capture? Open(string sourceId, Action<Direct3D11CaptureFramePool> arrived, Action closed)
        {
            var parts = sourceId.Split(':');
            if (parts.Length != 2 || !long.TryParse(parts[1], out var number) || !GraphicsCaptureSession.IsSupported()) return null;
            IntPtr monitor = 0, window = 0;
            if (parts[0] == "display" && ScreenSources.Monitor((int)number) is { } found) monitor = found;
            else if (parts[0] == "window" && IsWindow((IntPtr)number)) window = (IntPtr)number;
            else return null;
            var capture = new Capture(window);
            try
            {
                capture.Prepare(monitor, arrived, closed);
                return capture;
            }
            catch
            {
                capture.Dispose();
                throw;
            }
        }

        private Capture(IntPtr window)
        {
            this.window = window;
        }

        private void Prepare(IntPtr monitor, Action<Direct3D11CaptureFramePool> onArrived, Action onClosed)
        {
            try
            {
                D3D11CreateDevice(IntPtr.Zero, DriverHardware, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, SdkVersion, out device, out _, out context);
            }
            catch (COMException)
            {
                // 그래픽 드라이버가 없는 PC(가상 머신 등)
                D3D11CreateDevice(IntPtr.Zero, DriverWarp, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, SdkVersion, out device, out _, out context);
            }
            direct3D = WinRTDevice(device);
            item = Item(monitor, window);
            poolSize = item.Size;
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(direct3D, Format, Buffers, poolSize);
            arrived = (sender, _) => onArrived(sender);
            pool.FrameArrived += arrived;
            closed = (_, _) => onClosed();
            item.Closed += closed;
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = true;
            HideBorder(session);
        }

        /// <summary>받는 장면의 크기(px). 시작할 때는 고른 화면이나 창의 크기다.</summary>
        public int Width => poolSize.Width;
        public int Height => poolSize.Height;

        /// <summary>창을 기록하면 그 창이 아직 있는지</summary>
        public bool Alive => window == IntPtr.Zero || IsWindow(window);

        public void Start() => session!.StartCapture();

        /// <summary>장면에서 그림이 든 영역의 크기. 창이 커진 직후에는 장면보다 클 수 있어 장면 크기로 자른다.</summary>
        public static (int Width, int Height) Content(Direct3D11CaptureFrame frame)
        {
            var content = frame.ContentSize;
            // Surface 는 장면이 가진 것이라 따로 닫지 않는다 (닫으면 장면의 텍스처가 닫힌다)
            var size = frame.Surface.Description;
            return (Math.Min(content.Width, size.Width), Math.Min(content.Height, size.Height));
        }

        /// <summary>
        /// 장면 왼쪽 위의 [width]×[height] 를 [toWidth]×[toHeight] 로 줄여 [nv12] 에 넣는다.
        /// 창 크기가 바뀌었으면 다음 장면부터 새 크기로 받게 한다.
        /// </summary>
        public void Read(Direct3D11CaptureFrame frame, int width, int height, int toWidth, int toHeight, byte[] nv12)
        {
            var surface = frame.Surface;
            var size = surface.Description;
            Staging(size.Width, size.Height);
            var texture = Texture(surface);
            try
            {
                context!.CopyResource(staging, texture);
            }
            finally
            {
                Marshal.Release(texture);
            }
            // 홀수 줄 하나를 짝수로 맞추는 것이면 줄이지 않고 자른다
            var crop = width - toWidth <= 1 && height - toHeight <= 1;
            if (bgrx.Length != toWidth * toHeight * 4) bgrx = new byte[toWidth * toHeight * 4];
            if (!crop && source.Length != width * height * 4) source = new byte[width * height * 4];
            var (target, rowWidth, rows) = crop ? (bgrx, toWidth, toHeight) : (source, width, height);
            context!.Map(staging, 0, MapRead, 0, out var mapped);
            try
            {
                for (var y = 0; y < rows; y++) Marshal.Copy(mapped.Data + y * (int)mapped.RowPitch, target, y * rowWidth * 4, rowWidth * 4);
            }
            finally
            {
                context.Unmap(staging, 0);
            }
            if (!crop)
            {
                if (shrinker?.Fits(width, height, toWidth, toHeight) != true) shrinker = new Shrinker(width, height, toWidth, toHeight);
                shrinker.Run(source, width * 4, bgrx);
            }
            Nv12(bgrx, toWidth, toHeight, nv12);

            var content = frame.ContentSize;
            if (content.Width > 0 && content.Height > 0 && (content.Width != poolSize.Width || content.Height != poolSize.Height))
            {
                poolSize = content;
                pool!.Recreate(direct3D, Format, Buffers, content);
            }
        }

        private void Staging(int width, int height)
        {
            if (staging != IntPtr.Zero && stagingSize == (width, height)) return;
            if (staging != IntPtr.Zero) Marshal.Release(staging);
            staging = IntPtr.Zero;
            var description = new TextureDescription
            {
                Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = FormatBgra,
                SampleCount = 1, Usage = UsageStaging, CpuAccessFlags = CpuRead,
            };
            device!.CreateTexture2D(ref description, IntPtr.Zero, out staging);
            stagingSize = (width, height);
        }

        public void Dispose()
        {
            if (pool is not null && arrived is not null) pool.FrameArrived -= arrived;
            if (item is not null && closed is not null) item.Closed -= closed;
            session?.Dispose();
            pool?.Dispose();
            if (staging != IntPtr.Zero) Marshal.Release(staging);
            staging = IntPtr.Zero;
            direct3D?.Dispose();
            if (context is not null) Marshal.ReleaseComObject(context);
            if (device is not null) Marshal.ReleaseComObject(device);
            (session, pool, item, direct3D, context, device) = (null, null, null, null, null, null);
        }

        /// <summary>D3D11 장치를 WinRT 의 IDirect3DDevice 로 감싼다</summary>
        private static IDirect3DDevice WinRTDevice(ID3D11Device device)
        {
            var unknown = Marshal.GetIUnknownForObject(device);
            try
            {
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, IID_IDXGIDevice, out var dxgi));
                try
                {
                    CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable);
                    try
                    {
                        return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
                    }
                    finally
                    {
                        Marshal.Release(inspectable);
                    }
                }
                finally
                {
                    Marshal.Release(dxgi);
                }
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }

        private static GraphicsCaptureItem Item(IntPtr monitor, IntPtr window)
        {
            using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
            var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory.ThisPtr);
            try
            {
                var raw = window != IntPtr.Zero ? interop.CreateForWindow(window, IID_IGraphicsCaptureItem) : interop.CreateForMonitor(monitor, IID_IGraphicsCaptureItem);
                try
                {
                    return GraphicsCaptureItem.FromAbi(raw);
                }
                finally
                {
                    Marshal.Release(raw);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(interop);
            }
        }

        /// <summary>장면 뒤의 D3D11 텍스처. 부른 쪽이 Release 한다.</summary>
        private static IntPtr Texture(IDirect3DSurface surface)
        {
            var access = Marshal.GetObjectForIUnknown(((IWinRTObject)surface).NativeObject.ThisPtr);
            try
            {
                return ((IDirect3DDxgiInterfaceAccess)access).GetInterface(IID_ID3D11Texture2D);
            }
            finally
            {
                Marshal.ReleaseComObject(access);
            }
        }

        /// <summary>기록 중이라는 노란 테두리를 끈다. Windows 10 에는 이 설정이 없어 늘 보인다.</summary>
        private static void HideBorder(GraphicsCaptureSession session)
        {
            var rcw = Marshal.GetObjectForIUnknown(((IWinRTObject)session).NativeObject.ThisPtr);
            try
            {
                if (rcw is IGraphicsCaptureSession3 border) border.SetIsBorderRequired(0);
            }
            finally
            {
                Marshal.ReleaseComObject(rcw);
            }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr window);
    }

    /// <summary>
    /// 넓이 평균으로 줄인다: 결과 한 칸에 원본 칸이 겹치는 넓이만큼 섞는다. 세로로 먼저 섞고(한 줄씩 벡터로) 가로로 섞는다.
    /// 원본과 결과는 위에서 아래로 놓인 BGRX 다. 만든 스레드에서만 쓴다.
    /// </summary>
    private sealed class Shrinker
    {
        /// <summary>섞는 비율의 고정 소수점 1</summary>
        private const int One = 1 << 12;
        private readonly int width, height, toWidth, toHeight;
        private readonly Taps across, down;
        /// <summary>세로로 섞는 한 줄의 합과, 그것을 바이트로 되돌린 것</summary>
        private readonly uint[] sums;
        private readonly byte[] tall;

        public Shrinker(int width, int height, int toWidth, int toHeight)
        {
            (this.width, this.height, this.toWidth, this.toHeight) = (width, height, toWidth, toHeight);
            across = new Taps(width, toWidth);
            down = new Taps(height, toHeight);
            sums = new uint[width * 4];
            tall = new byte[width * 4];
        }

        public bool Fits(int width, int height, int toWidth, int toHeight) =>
            (this.width, this.height, this.toWidth, this.toHeight) == (width, height, toWidth, toHeight);

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Run(ReadOnlySpan<byte> source, int stride, Span<byte> target)
        {
            var line = width * 4;
            for (var y = 0; y < toHeight; y++)
            {
                Array.Fill(sums, (uint)One / 2);
                for (var k = 0; k < down.Count[y]; k++) Add(source.Slice((down.Start[y] + k) * stride, line), (uint)down.Weight[y * down.Most + k]);
                Narrow();
                Across(target.Slice(y * toWidth * 4, toWidth * 4));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Add(ReadOnlySpan<byte> row, uint weight)
        {
            var sum = sums.AsSpan();
            var w = new System.Numerics.Vector<uint>(weight);
            var (step, quarter) = (System.Numerics.Vector<byte>.Count, System.Numerics.Vector<uint>.Count);
            var i = 0;
            for (; i <= row.Length - step; i += step)
            {
                System.Numerics.Vector.Widen(new System.Numerics.Vector<byte>(row[i..]), out var low, out var high);
                System.Numerics.Vector.Widen(low, out var a, out var b);
                System.Numerics.Vector.Widen(high, out var c, out var d);
                (new System.Numerics.Vector<uint>(sum[i..]) + a * w).CopyTo(sum[i..]);
                (new System.Numerics.Vector<uint>(sum[(i + quarter)..]) + b * w).CopyTo(sum[(i + quarter)..]);
                (new System.Numerics.Vector<uint>(sum[(i + quarter * 2)..]) + c * w).CopyTo(sum[(i + quarter * 2)..]);
                (new System.Numerics.Vector<uint>(sum[(i + quarter * 3)..]) + d * w).CopyTo(sum[(i + quarter * 3)..]);
            }
            for (; i < row.Length; i++) sum[i] += row[i] * weight;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Narrow()
        {
            var sum = sums.AsSpan();
            var (step, quarter) = (System.Numerics.Vector<byte>.Count, System.Numerics.Vector<uint>.Count);
            var i = 0;
            for (; i <= tall.Length - step; i += step)
            {
                var a = System.Numerics.Vector.ShiftRightLogical(new System.Numerics.Vector<uint>(sum[i..]), 12);
                var b = System.Numerics.Vector.ShiftRightLogical(new System.Numerics.Vector<uint>(sum[(i + quarter)..]), 12);
                var c = System.Numerics.Vector.ShiftRightLogical(new System.Numerics.Vector<uint>(sum[(i + quarter * 2)..]), 12);
                var d = System.Numerics.Vector.ShiftRightLogical(new System.Numerics.Vector<uint>(sum[(i + quarter * 3)..]), 12);
                System.Numerics.Vector.Narrow(System.Numerics.Vector.Narrow(a, b), System.Numerics.Vector.Narrow(c, d)).CopyTo(tall.AsSpan(i));
            }
            for (; i < tall.Length; i++) tall[i] = (byte)(sum[i] >> 12);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Across(Span<byte> output)
        {
            var o = 0;
            for (var x = 0; x < toWidth; x++)
            {
                var (p, count, w) = (across.Start[x] * 4, across.Count[x], x * across.Most);
                int b = One / 2, g = One / 2, r = One / 2;
                for (var k = 0; k < count; k++, p += 4)
                {
                    var weight = across.Weight[w + k];
                    b += tall[p] * weight;
                    g += tall[p + 1] * weight;
                    r += tall[p + 2] * weight;
                }
                output[o++] = (byte)(b >> 12);
                output[o++] = (byte)(g >> 12);
                output[o++] = (byte)(r >> 12);
                output[o++] = 255;
            }
        }

        /// <summary>결과 칸마다 섞을 원본 칸(첫 칸, 개수)과 비율. 비율의 합은 One 이다.</summary>
        private sealed class Taps
        {
            public readonly int[] Start, Count, Weight;
            /// <summary>결과 칸 하나에 섞이는 원본 칸의 최대 개수 (Weight 의 칸 간격)</summary>
            public readonly int Most;

            public Taps(int from, int to)
            {
                var scale = (double)from / to;
                Most = (int)Math.Ceiling(scale) + 1;
                (Start, Count, Weight) = (new int[to], new int[to], new int[to * Most]);
                for (var i = 0; i < to; i++)
                {
                    var (left, right) = (i * scale, Math.Min(from, (i + 1) * scale));
                    var first = (int)left;
                    var last = Math.Min(from - 1, (int)Math.Ceiling(right) - 1);
                    Start[i] = first;
                    Count[i] = last - first + 1;
                    var (total, biggest) = (0, 0);
                    for (var j = first; j <= last; j++)
                    {
                        var weight = (int)Math.Round((Math.Min(j + 1, right) - Math.Max(j, left)) / (right - left) * One);
                        Weight[i * Most + j - first] = weight;
                        total += weight;
                        if (weight > Weight[i * Most + biggest]) biggest = j - first;
                    }
                    // 반올림으로 생긴 차이는 가장 많이 섞이는 칸이 맡는다
                    Weight[i * Most + biggest] += One - total;
                }
            }
        }
    }
}
