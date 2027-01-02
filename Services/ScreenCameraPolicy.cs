namespace ChargeKeeper.Services;

/// <summary>Why camera control leaves the screen on.</summary>
internal enum CameraPause { None, RestartPending, LidShut, KeepAwake, Battery }

internal readonly record struct ScreenCameraInputs(bool Enabled, CameraPause Pause, bool ScreenOffByUs, TimeSpan Delay);

internal readonly record struct ScreenCameraStep(bool CameraWanted, bool TurnOff, bool TurnOn);

/// <summary>When the camera is open and when the screen goes off and on. Pure: the clock is passed in.</summary>
internal sealed class ScreenCameraPolicy
{
    public static readonly TimeSpan Lead            = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan IgnoreAfterOpen = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan IgnoreAfterOff  = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan HitWindow       = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan FrameTimeout    = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan Retry           = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan OpenLimit       = TimeSpan.FromSeconds(20);
    // The screen goes off only after an open camera has watched this long.
    public static readonly TimeSpan Watching        = TimeSpan.FromSeconds(8);
    // After the screen failed to come on, movement waits this long before the next attempt.
    public static readonly TimeSpan WakeRetry       = TimeSpan.FromSeconds(30);

    /// <summary>The share of changed pixels that counts as movement, in percent.</summary>
    public const double MinSensitivity = 0.5, MaxSensitivity = 30, DefaultSensitivity = 1;

    private DateTime _lastActivity;
    private DateTime? _openingAt, _openedAt, _offAt, _lastFrame, _lastHit, _retryAt, _wakeFailedAt;

    public ScreenCameraPolicy(DateTime now) => _lastActivity = now;

    public bool Failed => _retryAt is not null;

    public void Activity(DateTime now) => _lastActivity = now;

    public void CameraOpening(DateTime now) => _openingAt = now;

    public bool OpenOverdue(DateTime now) => _openingAt is { } at && now - at > OpenLimit;

    public void CameraOpened(DateTime now)
    {
        _openingAt = null;
        _openedAt = now;
        _lastFrame = now;
        _lastHit = null;
    }

    public void CameraClosed() => _openedAt = _lastFrame = _lastHit = null;

    public void CameraFailed(DateTime now)
    {
        CameraClosed();
        _openingAt = null;
        _retryAt = now + Retry;
    }

    public void ScreenTurnedOff(DateTime now) => _offAt = now;
    public void ScreenTurnedOn() => _offAt = null;

    public bool HasWakeFailed => _wakeFailedAt is not null;

    public void WakeFailed(DateTime now) => _wakeFailedAt = now;

    /// <summary>Windows reports the screen on, which ends a failed wake-up.</summary>
    public void ScreenReportedOn() => _wakeFailedAt = null;

    /// <summary>Whether movement may turn the screen on. A locked computer takes no simulated input.</summary>
    public bool MayWake(DateTime now, bool locked) =>
        _wakeFailedAt is not { } at || (!locked && now - at >= WakeRetry);

    /// <summary>A frame arrived, which ends a failure and restarts the delay.</summary>
    public void Frame(DateTime now)
    {
        _lastFrame = now;
        if (_retryAt is null) return;
        _retryAt = null;
        _lastActivity = now;
    }

    /// <summary>True where this frame confirms movement: a second hit within the window.</summary>
    public bool Motion(DateTime now, double percent, double threshold)
    {
        if (percent < threshold) return false;
        if (_openedAt is not { } opened || now - opened < IgnoreAfterOpen) return false;
        if (_offAt is { } off && now - off < IgnoreAfterOff) return false;

        bool confirmed = _lastHit is { } hit && now - hit <= HitWindow;
        _lastHit = now;
        if (confirmed) _lastActivity = now;
        return confirmed;
    }

    public ScreenCameraStep Tick(DateTime now, ScreenCameraInputs i)
    {
        if (!i.Enabled || i.Pause != CameraPause.None)
        {
            // The delay starts afresh when control resumes.
            _lastActivity = now;
            _retryAt = null;
            return new(false, false, i.Enabled && i.ScreenOffByUs);
        }

        if (_openedAt is not null && _lastFrame is { } last && now - last > FrameTimeout) CameraFailed(now);

        // Without a camera nothing can wake the screen, so it stays on.
        if (_retryAt is { } retry)
            return new(now >= retry, false, i.ScreenOffByUs);

        if (i.ScreenOffByUs) return new(true, false, false);

        var idle = now - _lastActivity;
        bool wanted = idle >= i.Delay - Lead;
        bool off = idle >= i.Delay && _openedAt is { } o && now - o >= Watching;
        return new(wanted, off, false);
    }

    /// <summary>Whether somebody is there, or null while nothing can be said.</summary>
    public bool? Presence(DateTime now, ScreenCameraInputs i) =>
        !i.Enabled || i.Pause != CameraPause.None || Failed ? null : now - _lastActivity < i.Delay;
}
