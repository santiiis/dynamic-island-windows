namespace DynamicIsland.Services;

public enum TimerKind { Timer, Pomodoro, Stopwatch }

/// <summary>Countdown timer, Pomodoro (25/5 ×4, then 15) and stopwatch - one at a time, like a Live Activity.</summary>
public sealed class TimerService
{
    public TimerKind Kind { get; private set; } = TimerKind.Timer;
    public bool Running { get; private set; }
    public bool Active => Running || _accumulated > TimeSpan.Zero || _remainingWhenPaused.HasValue;

    // countdown
    private TimeSpan _duration = TimeSpan.FromMinutes(5);
    private DateTime _endsAt;
    private TimeSpan? _remainingWhenPaused;

    // stopwatch
    private DateTime _startedAt;
    private TimeSpan _accumulated;

    // pomodoro
    public bool PomodoroWork { get; private set; } = true;
    public int PomodoroRound { get; private set; } = 1;
    /// <summary>Phase lengths (the clock widget lets the user change them; 25 / 5 / 15 by default).</summary>
    public static TimeSpan Work { get; set; } = TimeSpan.FromMinutes(25);
    public static TimeSpan ShortBreak { get; set; } = TimeSpan.FromMinutes(5);
    public static TimeSpan LongBreak { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>A work session of the pomodoro was finished (for the count of the day).</summary>
    public event Action? WorkDone;

    /// <summary>Raised when a countdown reaches zero: (title, text).</summary>
    public event Action<string, string>? Finished;

    public TimeSpan Duration => _duration;

    public void SetKind(TimerKind kind)
    {
        Reset();
        Kind = kind;
        if (kind == TimerKind.Pomodoro) { PomodoroWork = true; PomodoroRound = 1; _duration = Work; }
    }

    public void SetDuration(TimeSpan d)
    {
        if (Running) return;
        _duration = d;
        _remainingWhenPaused = null;
    }

    public void Start()
    {
        if (Running) return;
        Running = true;
        if (Kind == TimerKind.Stopwatch) _startedAt = Clock;
        else _endsAt = Clock + (_remainingWhenPaused ?? _duration);
        _remainingWhenPaused = null;
    }

    public void Pause()
    {
        if (!Running) return;
        // what is left is read while it still runs: stopped, Remaining is the time it was paused at (or all of it)
        var left = Remaining;
        Running = false;
        if (Kind == TimerKind.Stopwatch) _accumulated += Clock - _startedAt;
        else _remainingWhenPaused = left;
    }

    public void Reset()
    {
        Running = false;
        _accumulated = TimeSpan.Zero;
        _remainingWhenPaused = null;
        if (Kind == TimerKind.Pomodoro) { PomodoroWork = true; PomodoroRound = 1; _duration = Work; }
    }

    public TimeSpan Remaining =>
        Running ? Max0(_endsAt - Clock) : _remainingWhenPaused ?? _duration;

    public TimeSpan Elapsed => _accumulated + (Running ? Clock - _startedAt : TimeSpan.Zero);

    /// <summary>0..1 for the ring.</summary>
    public double Progress => Kind == TimerKind.Stopwatch
        ? Elapsed.TotalSeconds % 60 / 60
        : _duration.TotalSeconds <= 0 ? 0 : 1 - Remaining.TotalSeconds / _duration.TotalSeconds;

    public string Display
    {
        get
        {
            var t = Kind == TimerKind.Stopwatch ? Elapsed : Remaining;
            if (Kind != TimerKind.Stopwatch) t = TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds));
            // all the hours, not those of the day: 25 h is 25:01:01, not 1:01:01
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : t.ToString(@"mm\:ss");
        }
    }

    public string Phase => Kind switch
    {
        TimerKind.Pomodoro => PomodoroWork ? L.F("Работа · {0}/4", PomodoroRound) : PomodoroRound > 4 ? L.T("Длинный перерыв") : L.T("Перерыв"),
        TimerKind.Stopwatch => Running ? L.T("идёт") : "",
        _ => Running ? L.T("идёт") : _remainingWhenPaused.HasValue ? L.T("пауза") : "",
    };

    /// <summary>Call a few times per second.</summary>
    public void Tick()
    {
        if (!Running || Kind == TimerKind.Stopwatch || Remaining > TimeSpan.Zero) return;

        if (Kind == TimerKind.Timer)
        {
            Running = false;
            Finished?.Invoke(L.T("Таймер закончился"), Spent(_duration));
            return;
        }

        // pomodoro: switch phase and keep going
        if (PomodoroWork)
        {
            bool longBreak = PomodoroRound >= 4;
            PomodoroWork = false;
            _duration = longBreak ? LongBreak : ShortBreak;
            if (longBreak) PomodoroRound = 5;
            WorkDone?.Invoke();
            Finished?.Invoke(L.T("Время отдохнуть"), longBreak ? L.F("Длинный перерыв · {0} мин", (int)LongBreak.TotalMinutes) : L.F("Перерыв · {0} мин", (int)ShortBreak.TotalMinutes));
        }
        else
        {
            PomodoroRound = PomodoroRound >= 4 ? 1 : PomodoroRound + 1;
            PomodoroWork = true;
            _duration = Work;
            Finished?.Invoke(L.T("За работу"), L.F("Помодоро {0}/4 · {1} мин", PomodoroRound, (int)Work.TotalMinutes));
        }
        _endsAt = Clock + _duration;
    }

    /// <summary>
    /// The clock timers count by: UTC, so moving the clocks for summer time (or to another zone) doesn't add or take
    /// an hour; it still runs on while the PC sleeps, as a timer should.
    /// </summary>
    private static DateTime Clock => DateTime.UtcNow;

    /// <summary>"5 мин прошло", "30 с прошло", "1 мин 30 с прошло".</summary>
    public static string Spent(TimeSpan d)
    {
        int secs = (int)Math.Round(d.TotalSeconds);
        if (secs < 60) return L.F("{0} с прошло", secs);
        return secs % 60 == 0 ? L.F("{0} мин прошло", secs / 60) : L.F("{0} мин {1} с прошло", secs / 60, secs % 60);
    }

    private static TimeSpan Max0(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;
}
