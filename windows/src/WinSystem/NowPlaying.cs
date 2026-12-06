using TFDeck.Deck;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TFDeck.WinSystem;

/// <summary>재생 중인 곡</summary>
/// <param name="AppId">소리를 내는 앱의 AUMID (세션의 SourceAppUserModelId)</param>
/// <param name="Title">비어 있지 않다. 제목이 없으면 재생 중인 것이 없다고 본다 (Mac 과 같다).</param>
/// <param name="ElapsedMs">At 시각의 재생 위치</param>
public sealed record Track(
    string AppId,
    string? Title,
    string? Artist,
    byte[]? Artwork,
    bool Playing,
    int? DurationMs,
    int? ElapsedMs = null,
    DateTimeOffset? At = null,
    double Rate = 1)
{
    /// <summary>지금 재생 위치. 재생 중이면 At 뒤로 흐른 시간만큼 더한다.</summary>
    public int? PositionMs(DateTimeOffset? now = null)
    {
        if (ElapsedMs is not { } elapsed) return null;
        double position = elapsed;
        if (Playing && At is { } at) position += ((now ?? DateTimeOffset.Now) - at).TotalMilliseconds * Rate;
        if (DurationMs is { } duration) position = Math.Min(position, duration);
        return Math.Max(0, (int)position);
    }
}

/// <summary>
/// 지금 재생 중인 곡과 재생 조작. Windows 미디어 세션 중 지금 세션(볼륨 표시창에 뜨는 것)을 읽는다.
/// </summary>
public sealed class NowPlaying : IDisposable
{
    private readonly Lock gate = new();
    /// <summary>한 번에 하나만 읽는다</summary>
    private readonly SemaphoreSlim reading = new(1, 1);
    private readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, MediaPropertiesChangedEventArgs> propertiesChanged;
    private readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, PlaybackInfoChangedEventArgs> playbackChanged;
    private readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, TimelinePropertiesChangedEventArgs> timelineChanged;

    // 아래는 gate 안에서만 만진다
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private GlobalSystemMediaTransportControlsSession? session;
    private Action<Track?>? changed;
    /// <summary>곡 정보가 바뀌었다는 소식이 올 때마다 는다. 읽어 둔 곡 정보가 이것보다 오래되었으면 다시 읽는다.</summary>
    private int propertiesVersion;
    private CancellationTokenSource? soon;
    /// <summary>마지막으로 전한 곡</summary>
    private Track? shown;
    /// <summary>바로 전하지 않고 기다리는 소식. 시한이 되면 그대로 전한다.</summary>
    private (Track? Track, CancellationTokenSource Timer)? pending;
    private bool disposed;

    // 아래는 reading 안에서만 만진다
    private int readVersion = -1;
    private (string? Title, string? Artist, byte[]? Artwork) properties;

    public NowPlaying()
    {
        propertiesChanged = (_, _) => Schedule(properties: true);
        playbackChanged = (_, _) => Schedule(properties: false);
        timelineChanged = (_, _) => Schedule(properties: false);
    }

    /// <summary>곡이 바뀌거나 재생·멈춤·탐색할 때마다 부른다. 재생 중인 것이 없으면 null 이다. 스레드 풀에서 부른다.</summary>
    public void Start(Action<Track?> changed)
    {
        lock (gate) this.changed = changed;
        _ = Task.Run(Connect);
    }

    public async Task Perform(MediaCommand command)
    {
        GlobalSystemMediaTransportControlsSession? current;
        lock (gate) current = session;
        if (current is null) return;
        try
        {
            var done = command switch
            {
                MediaCommand.Toggle => current.TryTogglePlayPauseAsync(),
                MediaCommand.Next => current.TrySkipNextAsync(),
                _ => current.TrySkipPreviousAsync(),
            };
            await done.AsTask().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 앱이 세션을 닫는 중이다
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            changed = null;
            Unsubscribe();
            session = null;
            soon?.Cancel();
            pending?.Timer.Cancel();
            pending = null;
        }
    }

    private async Task Connect()
    {
        try
        {
            var made = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            lock (gate) manager = made;
            made.CurrentSessionChanged += (_, _) => Rebind();
            made.SessionsChanged += (_, _) => Rebind();
            Rebind();
        }
        catch (Exception)
        {
            // 미디어 기능이 없는 Windows(N 에디션 등)다. 음악 위젯은 비어 있다.
            lock (gate) Show(null);
        }
    }

    /// <summary>지금 세션의 소식을 받는다</summary>
    private void Rebind()
    {
        lock (gate)
        {
            if (disposed) return;
            Unsubscribe();
            session = manager?.GetCurrentSession();
            if (session is { } current)
            {
                current.MediaPropertiesChanged += propertiesChanged;
                current.PlaybackInfoChanged += playbackChanged;
                current.TimelinePropertiesChanged += timelineChanged;
            }
        }
        Schedule(properties: true);
    }

    private void Unsubscribe()
    {
        if (session is not { } old) return;
        try
        {
            old.MediaPropertiesChanged -= propertiesChanged;
            old.PlaybackInfoChanged -= playbackChanged;
            old.TimelinePropertiesChanged -= timelineChanged;
        }
        catch (Exception)
        {
            // 앱이 끝나 세션이 이미 없다
        }
    }

    /// <summary>곡·재생·위치 소식은 따로따로 잇달아 온다. 0.2초 동안 더 오지 않으면 한 번에 읽는다.</summary>
    private void Schedule(bool properties)
    {
        CancellationToken token;
        lock (gate)
        {
            if (disposed) return;
            if (properties) propertiesVersion++;
            soon?.Cancel();
            soon = new CancellationTokenSource();
            token = soon.Token;
        }
        _ = Refresh(token);
    }

    private async Task Refresh(CancellationToken token)
    {
        try
        {
            await Task.Delay(200, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await reading.WaitAsync().ConfigureAwait(false);
        try
        {
            var track = await Read().ConfigureAwait(false);
            lock (gate)
            {
                if (!disposed) Deliver(track);
            }
        }
        catch (Exception)
        {
            // 앱이 세션을 닫는 중이면 읽다가 실패한다. 곧 세션이 바뀌었다는 소식이 온다
        }
        finally
        {
            reading.Release();
        }
    }

    private async Task<Track?> Read()
    {
        GlobalSystemMediaTransportControlsSession? current;
        int version;
        lock (gate)
        {
            current = session;
            version = propertiesVersion;
        }
        if (current is null) return null;
        if (readVersion != version)
        {
            var media = await current.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            properties = (Text(media.Title), Text(media.Artist), await Artwork(media.Thumbnail).ConfigureAwait(false));
            readVersion = version;
        }
        if (properties.Title is null) return null;
        var playback = current.GetPlaybackInfo();
        var timeline = current.GetTimelineProperties();
        // 길이를 알리지 않는 앱은 시작·끝이 모두 0 이다
        var known = timeline.EndTime > timeline.StartTime;
        return new Track(
            current.SourceAppUserModelId,
            properties.Title,
            properties.Artist,
            properties.Artwork,
            playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            known ? (int)(timeline.EndTime - timeline.StartTime).TotalMilliseconds : null,
            known ? (int)(timeline.Position - timeline.StartTime).TotalMilliseconds : null,
            known && timeline.LastUpdatedTime.Year > 2000 ? timeline.LastUpdatedTime : null,
            playback.PlaybackRate ?? 1);
    }

    private static string? Text(string? text) => string.IsNullOrEmpty(text) ? null : text;

    /// <summary>앨범 그림. 없거나 읽지 못하면 null</summary>
    private static async Task<byte[]?> Artwork(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null) return null;
        try
        {
            using var stream = await thumbnail.OpenReadAsync().AsTask().ConfigureAwait(false);
            var bytes = await Streams.ReadAll(stream).ConfigureAwait(false);
            return bytes.Length > 0 ? bytes : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // MARK: gate 안에서만 부른다

    /// <summary>
    /// 곡이 바뀌는 사이 앱이 보내는 덜 된 정보는 바로 전하지 않는다. 덱의 음악 위젯이 비거나 이전 곡의 그림을 보이지 않게 하려는 것이다.
    /// - 재생 중인 것이 없다는 소식은 3초 동안 다른 곡이 오지 않을 때만 전한다.
    /// - 새 곡의 첫 정보는 제목만 새 곡이고 길이·위치·앨범 그림은 이전 곡 그대로이거나, 길이·그림이 아예 없기도 하다.
    ///   1초까지 기다린다. 그동안 덱에는 이전 곡이 남는다.
    /// 시한은 Mac 에서 잰 것을 그대로 쓴다.
    /// </summary>
    private void Deliver(Track? track)
    {
        if (track is not null && !Unsettled(track, shown))
        {
            pending?.Timer.Cancel();
            pending = null;
            Show(track);
            return;
        }
        // 같은 것을 기다리는 중이면 시한은 그대로 두고 전할 값만 바꾼다
        if (pending is { } waiting && (waiting.Track is null) == (track is null))
        {
            pending = (track, waiting.Timer);
            return;
        }
        pending?.Timer.Cancel();
        var timer = new CancellationTokenSource();
        pending = (track, timer);
        _ = ShowLater(timer.Token, track is null ? 3000 : 1000);
    }

    private async Task ShowLater(CancellationToken token, int milliseconds)
    {
        try
        {
            await Task.Delay(milliseconds, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        lock (gate)
        {
            if (token.IsCancellationRequested || disposed) return;
            var track = pending?.Track;
            pending = null;
            Show(track);
        }
    }

    /// <summary>
    /// 새 곡인데 정보가 덜 온 것: 길이나 앨범 그림이 없거나, 길이·위치·그림이 [shown] 과 같다.
    /// 그림이 없는 앱의 곡은 늘 덜 온 것으로 보여 1초 늦게 전해진다.
    /// </summary>
    internal static bool Unsettled(Track track, Track? shown)
    {
        if (track.Title == shown?.Title) return false;
        if (track.DurationMs is null || track.Artwork is null) return true;
        if (shown is null) return false;
        return track.DurationMs == shown.DurationMs && track.ElapsedMs == shown.ElapsedMs &&
            shown.Artwork is { } before && track.Artwork.AsSpan().SequenceEqual(before);
    }

    private void Show(Track? track)
    {
        shown = track;
        changed?.Invoke(track);
    }
}
