namespace ReverieWin.Services;

// One object per NetEase drag. The player worker publishes the boundary before
// mouse-down, so a fast reply can be observed even before mouse-up returns.
internal sealed class SeekDispatch
{
    internal bool AccessDenied { get; set; }
    internal bool Unreadable { get; set; }
    private long sentAt = long.MaxValue;
    internal void MarkSent(long uptime) => Volatile.Write(ref sentAt, uptime);
    internal bool Accepts(long? eventUptime) =>
        eventUptime is long tick && tick >= Volatile.Read(ref sentAt);
}

// A pending position belongs to the track, not a particular instance of a progress bar.
// Only player observations can confirm it. Never write preview values into playback logs.
internal enum SeekResult { None, Confirmed, TimedOut, Rejected }
internal sealed class SeekPreview
{
    internal SeekResult LastResult { get; private set; }
    internal long ResponseMs { get; private set; }
    internal TimeSpan Duration { get; private set; }
    internal bool Active => Duration > TimeSpan.Zero;
    internal bool Dragging { get; private set; }
    internal TimeSpan Position { get; private set; }
    private long releasedAt;
    private SeekDispatch? dispatch;
    private int version;
    private const long TimeoutMs = 5000;

    internal void Begin(TimeSpan duration)
    {
        version++;
        dispatch = null;
        LastResult = SeekResult.None;
        Duration = duration;
        Dragging = true;
    }

    internal void Move(double x, double width)
    {
        if (Dragging && width>0)
            Position = Duration * Math.Clamp(x/width,0,1);
    }

    // Freeze the thumb on release, even while the old track position is advancing.
    internal int Release(long now, SeekDispatch? pending = null)
    {
        Position = SeekGate.Clamp(Position,Duration);
        Dragging = false;
        releasedAt = now;
        dispatch = pending;
        return version;
    }

    internal void Observe(TimeSpan? reportedPosition, long now, long? eventUptime = null)
    {
        if (!Active || Dragging) return;
        // Some NetEase timelines reserve the last second of a track. Check
        // both mappings, but only for a real seek event after this release.
        var tolerance = dispatch is null ? 1.25 : Math.Clamp(Duration.TotalSeconds * 1.5 / 800, .45, 1.25);
        bool confirmed = (dispatch is null || dispatch.Accepts(eventUptime))
            && reportedPosition is { } pos && (pos > TimeSpan.Zero || Position == TimeSpan.Zero)
            && (Math.Abs((pos-Position).TotalSeconds) <= tolerance ||
                (dispatch != null && Duration.TotalSeconds>=10 &&
                 Math.Abs((pos-Position).TotalSeconds+Position/Duration)<=.35));
        if (confirmed || now - releasedAt >= TimeoutMs)
        {
            Reset();
            ResponseMs = Math.Max(0, now-releasedAt);
            LastResult = confirmed ? SeekResult.Confirmed : SeekResult.TimedOut;
        }
    }

    internal void Failed(int request)
    {
        if (request!=version)return;
        Reset();
        LastResult=SeekResult.Rejected;
    }

    internal void Reset()
    {
        version++;
        dispatch = null;
        Dragging = false;
        Duration = Position = TimeSpan.Zero;
        LastResult=SeekResult.None;
        ResponseMs=0;
    }
}
