namespace ShutdownTimer;

public enum TriggerKind { Countdown, ClockTime, ProgramCloses, DownloadDone, PcQuiet }
public enum ActionKind { ShutDown, Sleep, Restart }
public enum LoadKind { Both, Cpu, Gpu }
public enum Phase { Idle, Watching, Warning }

/// <summary>What the user asked for: when to act, and what to do.</summary>
public sealed record Plan
{
    public TriggerKind Trigger { get; init; }
    public ActionKind Action { get; init; }
    /// <summary>Moment of the action, for the two time triggers.</summary>
    public DateTime DueUtc { get; init; }
    public string ProgramName { get; init; } = "";
    public string ProgramLabel { get; init; } = "";
    public long LimitBytesPerSecond { get; init; }
    public LoadKind Load { get; init; }
    public int LimitPercent { get; init; }
    public TimeSpan QuietTime { get; init; }
    public TimeSpan Warning { get; init; }
    public bool ForceClose { get; init; }
    public bool TestMode { get; init; }

    public bool IsTimed => Trigger is TriggerKind.Countdown or TriggerKind.ClockTime;
}

/// <summary>
/// The brain of the app. It knows nothing about windows or buttons, and gets the time, the network speed, the CPU and GPU usage
/// and the program check handed to it. That way the tests can fake all of them.
/// The app calls Tick() four times per second.
/// </summary>
public sealed class PlanEngine
{
    /// <summary>A program must stay closed this long, so a quick restart does not count.</summary>
    public static readonly TimeSpan ClosedGrace = TimeSpan.FromSeconds(10);
    /// <summary>Later than this means the PC was asleep at the planned moment. Then we do nothing.</summary>
    public static readonly TimeSpan MissedAfter = TimeSpan.FromSeconds(60);

    readonly Func<DateTime> _utcNow;
    readonly Func<long?> _bytesPerSecond;
    readonly Func<string, bool> _isRunning;
    readonly Func<LoadKind, double?> _usage;
    DateTime _startedUtc, _lastCheckUtc, _actionAtUtc;
    DateTime? _quietSinceUtc, _closedSinceUtc;

    public PlanEngine(Func<DateTime> utcNow, Func<long?> bytesPerSecond, Func<string, bool> isRunning, Func<LoadKind, double?> usage)
        => (_utcNow, _bytesPerSecond, _isRunning, _usage) = (utcNow, bytesPerSecond, isRunning, usage);

    public Phase Phase { get; private set; }
    public Plan? Plan { get; private set; }
    /// <summary>Why the action happens, for the warning and the history.</summary>
    public string Reason { get; private set; } = "";

    /// <summary>The phase or the plan changed.</summary>
    public event Action? Changed;
    /// <summary>Time to act.</summary>
    public event Action<Plan, string>? Fire;
    /// <summary>The PC was asleep at the planned moment; the plan is dropped.</summary>
    public event Action<Plan>? Missed;

    public void Start(Plan plan)
    {
        Plan = plan;
        _startedUtc = _lastCheckUtc = _utcNow();
        _quietSinceUtc = _closedSinceUtc = null;
        Reason = "";
        Phase = Phase.Watching;
        Changed?.Invoke();
        Tick();
    }

    public void Cancel()
    {
        if (Phase == Phase.Idle) return;
        Stop();
    }

    /// <summary>"+30 minutes". A plan that waited for an event becomes a plain countdown once its warning is showing.</summary>
    public void Postpone(TimeSpan extra)
    {
        if (Plan is null || (Phase == Phase.Watching && !Plan.IsTimed)) return;
        var now = _utcNow();
        var due = Phase == Phase.Warning ? now + extra : Plan.DueUtc + extra;
        if (Phase == Phase.Warning) _startedUtc = now;
        Plan = Plan with { Trigger = Plan.IsTimed ? Plan.Trigger : TriggerKind.Countdown, DueUtc = due };
        Phase = Phase.Watching;
        Changed?.Invoke();
    }

    public void FireNow()
    {
        if (Plan is not { } plan) return;
        var reason = Reason.Length > 0 ? Reason : "You chose to do it now";
        Stop();
        Fire?.Invoke(plan, reason);
    }

    public void Tick()
    {
        if (Plan is not { } plan) return;
        var now = _utcNow();

        if (Phase == Phase.Warning || plan.IsTimed)
        {
            var due = Phase == Phase.Warning ? _actionAtUtc : plan.DueUtc;
            if (now > due + MissedAfter) { Stop(); Missed?.Invoke(plan); return; }
            if (Phase == Phase.Warning)
            {
                if (now >= due) FireNow();
            }
            else if (now >= due - plan.Warning)
            {
                // Timed plans warn before the chosen moment, so the action itself is on time.
                BeginWarning(due, plan.Trigger == TriggerKind.Countdown ? "The timer ran out" : "It is the time you set");
            }
            return;
        }

        // A long gap means the PC slept. Start measuring again.
        if (now - _lastCheckUtc > TimeSpan.FromSeconds(30) || now < _lastCheckUtc)
            _quietSinceUtc = _closedSinceUtc = null;
        _lastCheckUtc = now;

        if (plan.Trigger == TriggerKind.ProgramCloses)
        {
            if (_isRunning(plan.ProgramName)) _closedSinceUtc = null;
            else if (now - (_closedSinceUtc ??= now) >= ClosedGrace)
                BeginWarning(now + plan.Warning, $"{plan.ProgramLabel} closed");
        }
        else if (plan.Trigger == TriggerKind.PcQuiet)
            // No reading is not a quiet PC, so then it keeps waiting.
            WaitForQuiet(plan, now, _usage(plan.Load) < plan.LimitPercent, "The PC was quiet");
        else
            // No reading means no network: an interrupted download is not a finished one.
            WaitForQuiet(plan, now, _bytesPerSecond() < plan.LimitBytesPerSecond, "The download traffic stopped");
    }

    void WaitForQuiet(Plan plan, DateTime now, bool quiet, string reason)
    {
        if (!quiet) _quietSinceUtc = null;
        else if (now - (_quietSinceUtc ??= now) >= plan.QuietTime) BeginWarning(now + plan.Warning, reason);
    }

    /// <summary>Time until the action; null while waiting for an event that has no known moment.</summary>
    public TimeSpan? Remaining
    {
        get
        {
            if (Plan is not { } p) return null;
            var now = _utcNow();
            var left = Phase == Phase.Warning ? _actionAtUtc - now
                : p.IsTimed ? p.DueUtc - now
                : _quietSinceUtc is { } q ? q + p.QuietTime - now
                : (TimeSpan?)null;
            return left < TimeSpan.Zero ? TimeSpan.Zero : left;
        }
    }

    /// <summary>1 = just started, 0 = now.</summary>
    public double RemainingShare
    {
        get
        {
            if (Plan is not { } p || Remaining is not { } left) return 1;
            var total = Phase == Phase.Warning ? p.Warning : p.IsTimed ? p.DueUtc - _startedUtc : p.QuietTime;
            return total <= TimeSpan.Zero ? 0 : Math.Clamp(left / total, 0, 1);
        }
    }

    void BeginWarning(DateTime actionAtUtc, string reason)
    {
        _actionAtUtc = actionAtUtc;
        Reason = reason;
        Phase = Phase.Warning;
        Changed?.Invoke();
    }

    void Stop()
    {
        Phase = Phase.Idle;
        Plan = null;
        Changed?.Invoke();
    }
}
