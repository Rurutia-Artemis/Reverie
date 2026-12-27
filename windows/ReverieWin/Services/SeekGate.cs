namespace ReverieWin.Services;

internal sealed class SeekGate
{
    int generation;
    internal int Next() => Interlocked.Increment(ref generation);
    internal void Cancel() => Next();
    internal bool Current(int ticket) => Volatile.Read(ref generation) == ticket;
    // A slow window capture or a suspended PC must never deliver an old click.
    // This deadline uses the Windows clock that includes sleep, like the receipt.
    internal bool CanSend(int ticket, long started, long now) =>
        Current(ticket) && now - started is >= 0 and < 2400;
    // A click already sent to CEF always needs a matching release. A skip
    // first invalidates future clicks, then waits only for this short pair,
    // never for a slow window capture or metadata read.
    private readonly SemaphoreSlim _press = new(1,1);
    internal bool BeginPress(int ticket)
    {
        if (!_press.Wait(0)) return false;
        if (Current(ticket)) return true;
        _press.Release();
        return false;
    }
    internal void EndPress() => _press.Release();
    internal async Task<bool> WaitForReleaseAsync()
    {
        if (!await _press.WaitAsync(500).ConfigureAwait(false)) return false;
        _press.Release();
        return true;
    }
    internal static TimeSpan Clamp(TimeSpan target, TimeSpan duration)
    {
        // Leave the last second to the player. Sending the exact end can skip a track.
        long margin = Math.Min(TimeSpan.TicksPerSecond, duration.Ticks / 10);
        return TimeSpan.FromTicks(Math.Clamp(target.Ticks, 0, duration.Ticks - margin));
    }
}
