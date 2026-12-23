namespace DynamicIsland.Services;

/// <summary>
/// The sleep timer: after so many minutes, or when the track playing now ends, the music pauses (or the PC sleeps,
/// or shuts down). Pure: the caller gives the time and what plays.
/// </summary>
public sealed class SleepTimer
{
    public enum Step { None, Warn, Act, Missed }

    /// <summary>By the clock: when.</summary>
    public DateTime? Until { get; private set; }
    /// <summary>"Till the end of the track": the track it waits for to end.</summary>
    public string? Track { get; private set; }
    public DateTime StartedAt { get; private set; }
    public bool Active => Until != null || Track != null;

    private bool _warned;
    private int _otherTicks;   // ticks with the same player on another track
    private int _goneTicks;    // ticks with nothing at all to see
    private TimeSpan? _lastLeft;   // what was left of the track when it was last seen

    public void Start(TimeSpan span, DateTime now)
    {
        Cancel();
        Until = now + span;
        StartedAt = now;
    }

    public void StartTrack(string track, DateTime now)
    {
        Cancel();
        Track = track;
        StartedAt = now;
    }

    /// <summary>More time: from the time set, or from the end of the track waited for (then it is by the clock).</summary>
    public void More(TimeSpan more, DateTime now, TimeSpan? trackLeft)
    {
        if (!Active) return;
        var from = Until ?? now + (trackLeft ?? TimeSpan.Zero);
        if (from < now) from = now;
        Until = from + more;
        Track = null;
        _warned = false;
        _otherTicks = 0;
    }

    public void Cancel()
    {
        Until = null;
        Track = null;
        _warned = false;
        _otherTicks = 0;
        _goneTicks = 0;
        _lastLeft = null;
    }

    /// <summary>What is left: by the clock, or of the track (null when the player doesn't say).</summary>
    public TimeSpan? Left(DateTime now, string? track, TimeSpan? trackLeft)
    {
        if (Until is { } u) return u > now ? u - now : TimeSpan.Zero;
        return Track != null && track == Track ? trackLeft : null;
    }

    /// <summary>How much of the wait has passed, 0..1; -1 when it can't be told.</summary>
    public double Progress(DateTime now, string? track, TimeSpan? trackLeft, TimeSpan trackLength)
    {
        if (Until is { } u)
        {
            double all = (u - StartedAt).TotalSeconds;
            return all <= 0 ? 1 : Math.Clamp((now - StartedAt).TotalSeconds / all, 0, 1);
        }
        if (Track == null || track != Track || trackLeft is not { } left || trackLength <= TimeSpan.Zero) return -1;
        return Math.Clamp(1 - left.TotalSeconds / trackLength.TotalSeconds, 0, 1);
    }

    /// <summary>
    /// Once a second: a warning a minute before, the action at the end. The track ends at its last second, or when
    /// the same player has gone on to another track for two ticks running (a player that doesn't tell the time), or
    /// when the player went away just as the track was ending. Paused, out of sight, or another player's track: it
    /// waits — a long pause must never pass for the end and put the PC to sleep or shut it down.
    /// <paramref name="asleep"/>: how long the PC slept since the tick before (its time passed then: nothing is done).
    /// </summary>
    public Step Tick(DateTime now, string? track, TimeSpan? trackLeft, TimeSpan asleep = default)
    {
        if (!Active) return Step.None;
        if (Until is { } u)
        {
            // the PC slept past the time (the lid closed): waking up mustn't put it straight back to sleep
            if (now >= u && (asleep >= TimeSpan.FromSeconds(5) || now - u > TimeSpan.FromMinutes(2))) { Cancel(); return Step.Missed; }
            if (now >= u) { Cancel(); return Step.Act; }
        }
        else
        {
            bool same = track == Track;
            if (same) _lastLeft = trackLeft;
            _otherTicks = track != null && !same && App(track) == App(Track!) ? _otherTicks + 1 : 0;
            _goneTicks = track == null ? _goneTicks + 1 : 0;
            bool goneAtItsEnd = _goneTicks >= 2 && _lastLeft is { } last && last <= TimeSpan.FromSeconds(10);
            if (_otherTicks >= 2 || goneAtItsEnd || same && trackLeft is { } l && l <= TimeSpan.FromSeconds(1.5)) { Cancel(); return Step.Act; }
        }
        if (!_warned && Left(now, track, trackLeft) is { } left && left <= TimeSpan.FromSeconds(60))
        {
            _warned = true;
            return Step.Warn;
        }
        return Step.None;
    }

    /// <summary>The player a track is from ("app\ntitle\nartist").</summary>
    private static string App(string track) => track[..Math.Max(0, track.IndexOf('\n'))];
}
