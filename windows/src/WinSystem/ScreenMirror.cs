using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using static TFDeck.WinSystem.MediaFoundation;

namespace TFDeck.WinSystem;

/// <summary>
/// 고른 화면 하나를 기록해 H.264 프레임으로 내보낸다. 한 번 쓰고 버린다.
/// 기록, 줄이기, 압축은 이 일만 하는 스레드에서 하고, 이벤트도 그 스레드에서 부른다.
///
/// 흐름 조절: 덱이 받았다고 하지 않은 프레임이 셋이면 새 프레임을 만들지 않는다.
/// 그동안 들어온 화면은 가장 새 것 하나만 남겨 두었다가, 답이 오면 그것으로 다음 프레임을 만든다.
/// </summary>
public sealed partial class ScreenMirror : IDisposable
{
    public abstract record Event
    {
        public sealed record Playing(int Width, int Height) : Event;
        /// <summary>화면 기록 권한이 없다. Windows 에는 데스크톱 앱이 받는 화면 기록 권한이 없어 지금은 내지 않는다.</summary>
        public sealed record Denied : Event;
        public sealed record Ended : Event;
        /// <summary>H.264 Annex B 접근 단위 하나. 키 프레임은 앞에 SPS 와 PPS 를 붙인다.</summary>
        public sealed record Frame(int Seq, bool Key, byte[] Data) : Event;
    }

    /// <summary>덱이 받았다고 하지 않은 프레임이 이만큼이면 기다린다 (규격)</summary>
    private const int Window = 3;
    /// <summary>프레임 하나의 한도 (규격)</summary>
    private const int MaxFrame = 512 * 1024;
    /// <summary>프레임 사이의 최소 간격: 초당 30개 (규격)</summary>
    private static readonly long Interval = Stopwatch.Frequency / 30;

    private readonly Action<Event> onEvent;
    /// <summary>아래 값을 지키고, 일하는 스레드를 깨우는 데(Monitor.Pulse) 쓴다</summary>
    private readonly object gate = new();
    private Direct3D11CaptureFrame? pending;
    private int lastAck = -1;
    private bool closed;
    private bool started;
    private bool stopped;

    /// <param name="onEvent">일하는 스레드에서 부른다</param>
    public ScreenMirror(Action<Event> onEvent)
    {
        this.onEvent = onEvent;
    }

    /// <summary>[sourceId] 를 긴 변이 [maxPx] 이하인 영상으로 기록하기 시작한다. 곧바로 돌아오고, 실패는 Ended 로 알린다.</summary>
    public void Start(string sourceId, int maxPx)
    {
        lock (gate)
        {
            if (started || stopped) return;
            started = true;
        }
        var thread = new Thread(() => Run(sourceId, maxPx)) { IsBackground = true, Name = "TFDeck mirror" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    /// <summary>덱이 [seq] 까지 디코더에 넣었다.</summary>
    public void Ack(int seq)
    {
        lock (gate)
        {
            if (seq <= lastAck) return;
            lastAck = seq;
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>
    /// 기록을 멈춘다. 여러 번 불러도 된다. 돌아온 뒤로는 새 이벤트를 부르지 않는다.
    /// 다만 일하는 스레드가 이미 부르고 있던 이벤트는 끝까지 간다 (그것을 기다리지 않는다).
    /// </summary>
    public void Stop()
    {
        Direct3D11CaptureFrame? frame;
        lock (gate)
        {
            if (stopped) return;
            stopped = true;
            (frame, pending) = (pending, null);
            Monitor.PulseAll(gate);
        }
        frame?.Dispose();
    }

    public void Dispose() => Stop();

    // MARK: 일하는 스레드

    private void Run(string sourceId, int maxPx)
    {
        var foundation = false;
        Capture? capture = null;
        Encoder? encoder = null;
        // 프레임 간격(33 ms)을 기다리는 동안 타이머가 15.6 ms 단위로 늦게 깨지 않게 한다. Windows 10 2004 부터는 이 프로세스에만 듣는다.
        timeBeginPeriod(1);
        try
        {
            // Media Foundation 이 없는 Windows(N 에디션)면 여기서 실패한다
            MFStartup(MfVersion);
            foundation = true;
            capture = Capture.Open(sourceId, Arrived, Closed);
            if (capture is null) return;
            var bitRate = 6_000_000;
            var video = VideoSize(capture.Width, capture.Height, maxPx);
            encoder = new Encoder(video.Width, video.Height, bitRate);
            // 덱은 playing 을 받은 뒤의 첫 프레임을 키 프레임으로 기다린다
            if (!Emit(new Event.Playing(video.Width, video.Height))) return;
            capture.Start();

            var key = true;
            var sent = 0;
            var next = 0L;
            byte[] nv12 = [];
            while (Next(capture, sent, next) is { } frame)
            {
                next = Stopwatch.GetTimestamp() + Interval;
                using (frame)
                {
                    var (width, height) = Capture.Content(frame);
                    if (width < 2 || height < 2) continue;
                    var size = VideoSize(width, height, maxPx);
                    if (size != video)
                    {
                        // 창 크기가 바뀌었다. 같은 stream 으로 playing 을 다시 보내고 키 프레임부터 보낸다.
                        video = size;
                        encoder.Dispose();
                        encoder = null;
                        encoder = new Encoder(video.Width, video.Height, bitRate);
                        if (!Emit(new Event.Playing(video.Width, video.Height))) return;
                        key = true;
                    }
                    if (nv12.Length != video.Width * video.Height * 3 / 2) nv12 = new byte[video.Width * video.Height * 3 / 2];
                    capture.Read(frame, width, height, video.Width, video.Height, nv12);
                }
                while (encoder.Encode(nv12, key) is (var data, var isKey))
                {
                    if (data.Length <= MaxFrame)
                    {
                        key = false;
                        if (!Emit(new Event.Frame(sent++, isKey, data))) return;
                        break;
                    }
                    // 덱이 받을 수 없는 크기다. 질을 낮추고 같은 화면을 키 프레임으로 다시 만든다.
                    // 화면이 바뀔 때만 보내므로 버리기만 하면 이 화면이 덱에 오지 않는다.
                    key = true;
                    if (bitRate <= 1_000_000) break;
                    bitRate = Math.Max(1_000_000, bitRate / 2);
                    encoder.SetBitRate(bitRate);
                }
            }
        }
        catch (Exception)
        {
            // 기록하거나 압축하지 못했다 (보호된 창, 그래픽 장치가 바뀌었거나 Media Foundation 이 없다). 이 스레드에서 새면 프로세스가 죽는다.
        }
        finally
        {
            capture?.Dispose();
            encoder?.Dispose();
            if (foundation) MFShutdown();
            timeEndPeriod(1);
            Finish();
        }
    }

    /// <summary>
    /// 다음에 압축할 화면. 답이 오지 않은 프레임이 셋이거나 앞 프레임과 너무 가까우면 기다린다.
    /// 멈췄거나 고른 화면이 없어졌으면 null
    /// </summary>
    private Direct3D11CaptureFrame? Next(Capture capture, int sent, long next)
    {
        lock (gate)
        {
            while (true)
            {
                if (stopped || closed) return null;
                // 창이 닫히면 알림이 오지 않을 수도 있어 1초마다 본다
                var wait = 1000;
                if (pending is not null && sent - 1 - lastAck < Window)
                {
                    var left = next - Stopwatch.GetTimestamp();
                    if (left <= 0)
                    {
                        var frame = pending;
                        pending = null;
                        return frame;
                    }
                    wait = (int)Math.Ceiling(left * 1000.0 / Stopwatch.Frequency);
                }
                if (!Monitor.Wait(gate, wait) && !capture.Alive) return null;
            }
        }
    }

    /// <summary>멈췄으면 부르지 않고 false</summary>
    private bool Emit(Event e)
    {
        lock (gate)
        {
            if (stopped) return false;
        }
        onEvent(e);
        return true;
    }

    /// <summary>일하는 스레드가 끝날 때. 멈추라고 해서 끝난 것이 아니면 Ended 를 알린다.</summary>
    private void Finish()
    {
        Direct3D11CaptureFrame? frame;
        lock (gate)
        {
            if (stopped) return;
            stopped = true;
            (frame, pending) = (pending, null);
        }
        frame?.Dispose();
        onEvent(new Event.Ended());
    }

    // MARK: 기록 스레드 (스레드 풀)

    /// <summary>바뀐 화면이 왔다. 가장 새 것 하나만 남긴다.</summary>
    private void Arrived(Direct3D11CaptureFramePool pool)
    {
        while (pool.TryGetNextFrame() is { } frame)
        {
            Direct3D11CaptureFrame? old;
            lock (gate)
            {
                if (stopped)
                {
                    old = frame;
                }
                else
                {
                    (old, pending) = (pending, frame);
                    Monitor.PulseAll(gate);
                }
            }
            old?.Dispose();
        }
    }

    private void Closed()
    {
        lock (gate)
        {
            closed = true;
            Monitor.PulseAll(gate);
        }
    }

    // MARK: -

    /// <summary>원본 비율을 지키고 긴 변이 [maxPx] 이하인 짝수 크기. 원본보다 크게 만들지 않는다.</summary>
    internal static (int Width, int Height) VideoSize(int width, int height, int maxPx)
    {
        var fit = Math.Min(1, Math.Max(2, maxPx) / (double)Math.Max(Math.Max(width, height), 1));
        int Even(int v) => Math.Clamp((int)Math.Round(v * fit / 2, MidpointRounding.AwayFromZero) * 2, 2, Math.Max(2, Math.Min(v, maxPx) / 2 * 2));
        return (Even(width), Even(height));
    }

    /// <summary>
    /// 인코더가 낸 Annex B 를 규격의 모양으로 맞춘다: NAL 단위마다 4바이트 시작 코드, 키 프레임(IDR)은 SPS 와 PPS 를 맨 앞에.
    /// 키 프레임에 SPS, PPS 가 없으면 [sets] (앞 키 프레임의 것)를 붙이고, 있으면 [sets] 를 그것으로 바꾼다. 접근 단위 구분자(AUD)는 뺀다.
    /// NAL 이 없으면 null
    /// </summary>
    internal static (byte[] Data, bool Key)? AnnexB(ReadOnlySpan<byte> data, ref (byte[] Sps, byte[] Pps)? sets)
    {
        var units = NalUnits(data);
        if (units.Count == 0) return null;
        var key = units.Exists(u => (u[0] & 0x1f) == 5);
        var sps = units.Find(u => (u[0] & 0x1f) == 7);
        var pps = units.Find(u => (u[0] & 0x1f) == 8);
        if (sps is not null && pps is not null) sets = (sps, pps);
        var output = new List<byte[]>();
        if (key && sets is { } known) output.AddRange([known.Sps, known.Pps]);
        output.AddRange(units.Where(u => (u[0] & 0x1f) is not (7 or 8 or 9)));
        var bytes = new byte[output.Sum(u => 4 + u.Length)];
        var at = 0;
        foreach (var unit in output)
        {
            bytes[at + 3] = 1;
            unit.CopyTo(bytes, at + 4);
            at += 4 + unit.Length;
        }
        return (bytes, key);
    }

    /// <summary>시작 코드(00 00 01, 00 00 00 01)로 나눈 NAL 단위. 끝에 붙은 0 은 뺀다.</summary>
    internal static List<byte[]> NalUnits(ReadOnlySpan<byte> data)
    {
        var units = new List<byte[]>();
        var start = -1;
        for (var i = 0; i + 3 <= data.Length; i++)
        {
            if (data[i] != 0 || data[i + 1] != 0 || data[i + 2] != 1) continue;
            if (start >= 0) Add(data[start..i]);
            start = i + 3;
            i += 2;
        }
        if (start >= 0) Add(data[start..]);
        return units;

        void Add(ReadOnlySpan<byte> unit)
        {
            var end = unit.Length;
            while (end > 0 && unit[end - 1] == 0) end--;
            if (end > 0) units.Add(unit[..end].ToArray());
        }
    }

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint milliseconds);
}
