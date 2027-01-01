using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace ChargeKeeper.Services;

internal static class ToastService
{
    private static bool _registered;

    /// <summary>False until Windows accepts the registration. Every warning raised while it is
    /// false is a warning nobody will see, and the log has to be able to say so.</summary>
    public static bool IsAvailable => _registered;

    public static void Register()
    {
        if (_registered)
            return;

        try
        {
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex)
        {
            // Not swallowed: a refused registration makes every later warning vanish, and nothing
            // else would say why. The readable line first, the detail behind it.
            AppLog.Info(NotificationMessages.Unavailable);
            AppLog.Error("ToastService.Register", ex);
        }
    }

    // Every notification is fire-and-forget and must never crash the app, so the build+show+report
    // scaffold lives here once. The cause is the reading that raised it, so the log says why.
    private static void TryShow(NotificationKind kind, int? atPercent, ActionCause cause, string title, string body)
    {
        // The status entity carries every title, shown or not.
        AppStatus.Set(title);

        var (switchedOn, sound) =
            SettingsService.Read(s => (NotificationSwitches.IsOn(s, kind), s.NotificationSound));

        // Said in the log, so a notification switched off is not mistaken for one Windows refused.
        if (!switchedOn)
        {
            AppLog.Info(NotificationMessages.SwitchedOff(kind, atPercent, cause));
            return;
        }

        try
        {
            var builder = new AppNotificationBuilder()
                .AddText(title)
                .AddText(body);

            if (NotificationSounds.SilencesWindowsAudio(sound))
                builder.MuteAudio();

            AppNotificationManager.Default.Show(builder.BuildNotification());
            AppLog.Info(NotificationMessages.Shown(kind, atPercent, cause));

            // After the show, so a refused notification plays nothing.
            NotificationSoundPlayer.PlayFor(kind, sound);
        }
        catch (Exception ex)
        {
            AppLog.Info(NotificationMessages.CouldNotBeShown(kind, atPercent, cause, ex.Message));
            AppLog.Error("ToastService.Show", ex);
        }
    }

    public static void NotifyChargeComplete(int stopPct, int pct) =>
        TryShow(NotificationKind.ChargeComplete, stopPct,
                $"the battery ending its charge at {pct} % with the stop level at {stopPct} %",
                "Battery charged", stopPct == 100
            ? "Fully charged"
            : $"Charging stopped at the {stopPct}% limit.");

    public static void NotifyChargingStarted(int pct) =>
        TryShow(NotificationKind.ChargingStarted, null, $"the battery starting to charge at {pct} %",
                "Charging", "AC power connected");

    public static void NotifyLowBattery(int pct, int warnAtPct) =>
        TryShow(NotificationKind.LowBattery, pct,
                $"the battery falling to {pct} %, past the {warnAtPct} % warning level",
                "Low battery", $"Battery at {pct}%. Connect the charger.");

    public static void NotifyHighBattery(int pct, int warnAtPct) =>
        TryShow(NotificationKind.HighBattery, pct,
                $"the battery rising to {pct} %, past the {warnAtPct} % warning level",
                "High battery", $"Battery at {pct}%, above the {warnAtPct}% warning level.");

    /// <summary><paramref name="dropPercent"/> is always positive — the caller filters rises and flats.</summary>
    public static void NotifyDrainAnomaly(int dropPercent, TimeSpan duration)
    {
        string span = duration.TotalHours >= 1 ? $"{duration.TotalHours:0.#}h" : $"{duration.Minutes}m";
        TryShow(NotificationKind.DrainAnomaly, null,
                $"the battery losing {dropPercent} % over {SleepWatch.Duration(duration)} asleep",
                "Unusual battery drain",
                $"Lost {dropPercent}% in {span} while asleep.");
    }

    /// <summary>
    /// Said as it happens, because the setting on screen and the setting on disk have parted and
    /// nothing else shows it: the page keeps the new value, the next start comes back with the old
    /// one. The store returns a refused write rather than raising it, so without this the change
    /// simply disappears.
    /// </summary>
    public static void NotifySettingsNotSaved() =>
        TryShow(NotificationKind.SettingsNotSaved, null, "the settings file refusing a write", "Settings not saved",
                "The settings file cannot be written. The last change is lost at the next start.");

    /// <summary>
    /// Said the first time a script fails and not again until one of its runs succeeds. The latch is
    /// on the runner, which owns the failure; without the latch a script bound to the charger would
    /// warn on every plug and unplug for as long as it stayed broken.
    /// </summary>
    public static void NotifyScriptFailed(string script, string reason) =>
        TryShow(NotificationKind.ScriptFailed, null, $"the script '{script}' failing: {reason.ReplaceLineEndings(" ")}", "Script failed",
                ScriptMessages.FailureNotice(script, reason));

    /// <summary>Raised only by a switch a person flipped on the Settings page or the dashboard, and only while the
    /// temperature ceiling is on.</summary>
    public static void NotifyLidDelayOn(int ceilingCelsius, double? currentCelsius)
    {
        string? now = currentCelsius is { } c ? $"{c:0} °C" : null;
        TryShow(NotificationKind.LidDelayOn, null,
                $"Lid delay switched on with the temperature ceiling at {ceilingCelsius} °C and " +
                (now is null ? "no temperature reading yet" : $"the temperature at {now}"),
                "Lid delay on",
                $"Sleeps at {ceilingCelsius} °C. " +
                (now is null ? "Temperature not available yet." : $"Temperature now {now}."));
    }

    /// <summary>The one gate for both switch-on routes: raises the notice only for a switch-on that
    /// succeeded and only while the temperature ceiling is on.</summary>
    public static void NotifyLidDelayOnIfCeilingOn(bool switchedOn)
    {
        if (switchedOn && SettingsService.Current is { LidThermalCeilingEnabled: true } s)
            NotifyLidDelayOn(LidThermalWatch.Clamp(s.LidThermalCeilingCelsius), ThermalStatusService.PublishableCelsius);
    }

    public static void Cleanup()
    {
        try
        {
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception ex)
        {
            // Teardown, so nothing user-visible turns on it — but the detail is kept rather than
            // dropped on the floor.
            AppLog.Error("ToastService.Cleanup", ex);
        }
    }
}
