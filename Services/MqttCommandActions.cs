namespace ChargeKeeper.Services;

/// <summary>The charge-control actions an inbound MQTT command can trigger, behind an interface so
/// the entity table's command seam can be tested with a spy instead of the live vendor RPC.</summary>
/// <remarks>Every acting method takes the entity id the command arrived on, which is the only thing
/// that tells one Home Assistant command from another: the trigger is otherwise recorded as the
/// receiver alone, which is what left a threshold write with no way back to what asked for it.</remarks>
internal interface IChargeControlActions
{
    /// <summary>Current start/stop to combine a single-bound number-set against; falls back to a valid
    /// default pair when Smart Charge is off or unset.</summary>
    (int Start, int Stop) CurrentThresholds();

    /// <summary>Writes explicit thresholds, enabling Smart Charge and superseding any override.</summary>
    void ApplyThresholds(int start, int stop, string entityId);

    /// <summary>Turns Smart Charge on/off; on while a "charge to 100 %" override runs cancels it.</summary>
    void SetSmartChargeEnabled(bool enable, string entityId);

    void ChargeToFullOnce(string entityId);

    /// <summary>Applies the named preset; an unconfigured name is a no-op.</summary>
    void ApplyPreset(string name, string entityId);
}

/// <summary>The settings an inbound MQTT command can write — the same writes the Settings window
/// makes. Behind an interface for the same reason as <see cref="IChargeControlActions"/>: the command
/// seam is testable without touching settings.json, the power scheme or a vendor service.</summary>
/// <remarks>A method whose write reaches a service that records a cause takes the entity id the
/// command arrived on, so the trail names the entity rather than the receiver. A plain settings
/// write records nothing and needs none.</remarks>
internal interface ISettingsActions
{
    /// <summary>The configured preset names, which are the two preset-backed selects' options. Read on
    /// every announcement pass, because the list changes while the app runs.</summary>
    IReadOnlyList<string> PresetNames();

    void SetKeepAwake(bool on, string entityId);
    void StartKeepAwake(KeepAwakeRequest request, string entityId);
    void SetKeepAwakeDisplayOn(bool on);
    void SetLidDelay(bool on, string entityId);
    void SetLidDelayTime(bool on, string entityId);
    void SetLidDelayMinutes(int minutes, string entityId);
    void SetLidDischarge(bool on, string entityId);
    void SetLidDischargePercent(int percent);
    void SetLidDelayLock(bool on);
    void SetLidDelayOffAfterSleep(bool on);
    void SetSmartStandby(bool on, string entityId);

    /// <summary>Sets the display brightness, remembering what it was on the first change.</summary>
    void SetScreenBrightness(int percent, string entityId);

    /// <summary>Puts back the brightness remembered before the first change.</summary>
    void RestoreScreenBrightness(string entityId);

    /// <summary>Why the screen or camera control cannot be switched to this, or null.</summary>
    string? ScreenPowerRefusal(bool on);
    string? ScreenCameraRefusal(bool on);
    void SetScreenPower(bool on, string entityId);
    void SetScreenCamera(bool on, string entityId);

    void SetLowBatteryWarning(bool on);
    void SetLowBatteryLevel(int percent);
    void SetHighBatteryWarning(bool on);
    void SetHighBatteryLevel(int percent);
    void SetDrainWarning(bool on);
    void SetDrainRate(int percentPerHour);
    void SetNetworkProfiles(bool on, string entityId);
    void SetUnknownNetworkPreset(string? name);
    void SetStartupDelay(int seconds);
    void SetIconMode(TrayIconMode mode);
    void SetDowntimeGap(int minutes);

    /// <summary>Restarts the computer, unless the press is too close to a resume.</summary>
    Task RestartComputer(string entityId, long receivedAt, CancellationToken ct);

    /// <summary>Starts a check for a newer release and its install, and returns at once.</summary>
    void UpdateNow(string entityId);
}

/// <summary>The one rule a charge threshold arriving on its own has to obey: its companion stays put,
/// and the pair stays <see cref="PresetEditValidator.MinGap"/> apart. Pure, because it is the only
/// part of the charge-control seam that decides rather than acts.</summary>
/// <remarks>This clamps where a refusal would be worse. The two thresholds are one control split over
/// two entities, so a receiver's slider can legitimately be dragged to a value that is only invalid
/// against the other half — refusing it would leave the slider showing a value the device never took,
/// with nothing on screen to say why. Every bound the entity itself declares is still enforced by
/// refusal, before this is reached.</remarks>
internal static class ChargeThresholdCommands
{
    /// <summary>A new start against the stop in force. Stop is kept; start is held far enough below it.</summary>
    public static (int Start, int Stop) WithStart(int wanted, int stop)
    {
        int upper = Math.Max(PresetEditValidator.MinThreshold, stop - PresetEditValidator.MinGap);
        return (Math.Clamp(wanted, PresetEditValidator.MinThreshold, upper), stop);
    }

    /// <summary>A new stop against the start in force. Start is kept; stop is held far enough above it.</summary>
    public static (int Start, int Stop) WithStop(int wanted, int start)
    {
        int lower = Math.Min(PresetEditValidator.MaxThreshold, start + PresetEditValidator.MinGap);
        return (start, Math.Clamp(wanted, lower, PresetEditValidator.MaxThreshold));
    }
}

/// <summary>The live <see cref="IChargeControlActions"/>, routing each command onto the shared
/// <see cref="ChargeControlService"/> the tray menu also drives. Every method runs synchronously and
/// the vendor RPC blocks for seconds, so it belongs on the command worker rather than on the receive
/// callback — which is where the module runs the work a verdict carries.</summary>
internal sealed class ChargeControlActions : IChargeControlActions
{
    // A fresh device read: a cached snapshot refreshes only on a battery tick, so two queued commands
    // would both see the pre-write pair.
    public (int Start, int Stop) CurrentThresholds()
    {
        var s = ChargeThresholdService.Read();
        if (s is not null && IsValidPair(s.Start, s.Stop))
            return (s.Start, s.Stop);
        return DefaultThresholds();
    }

    // A valid Smart Charge pair: both thresholds in range and at least MinGap apart.
    private static bool IsValidPair(int start, int stop) =>
        start >= PresetEditValidator.MinThreshold &&
        stop  <= PresetEditValidator.MaxThreshold &&
        stop - start >= PresetEditValidator.MinGap;

    // Default pair when Smart Charge is off or unset (firmware may read back 0/0): the built-in
    // Daily preset's.
    private static (int Start, int Stop) DefaultThresholds() => (60, 80);

    public void ApplyThresholds(int start, int stop, string entityId) =>
        ChargeControlService.SetExplicitThresholds(start, stop, ActionCause.HomeAssistant(entityId));

    public void SetSmartChargeEnabled(bool enable, string entityId) =>
        ChargeControlService.SetSmartChargeEnabled(enable, ActionCause.HomeAssistant(entityId));

    // Activate() owns its background work and revert timer, raising StateChanged once it settles.
    public void ChargeToFullOnce(string entityId) =>
        TravelOverrideService.Activate(ActionCause.HomeAssistant(entityId));

    // The select publishes names, so a command arrives as one and resolves to the first preset carrying it.
    public void ApplyPreset(string name, string entityId) =>
        ChargeControlService.ApplyPreset(SettingsService.Read(s => s.Presets.FirstOrDefault(p => p.Name == name)?.Id) ?? "",
                                         ActionCause.HomeAssistant(entityId));
}

/// <summary>The live <see cref="ISettingsActions"/>. Each write goes through the same service the
/// Settings window calls, never straight at settings.json, so the side effects — the power-scheme
/// override, the OS keep-awake hold, the vendor service control — happen exactly as they do from the
/// UI. Runs on the command worker, where a blocking write is expected.</summary>
internal sealed class SettingsActions(Func<ActionCause, Task> updateNow) : ISettingsActions
{
    /// <summary>Raised after a write lands, so the publisher reflects the new value without waiting
    /// for a battery tick.</summary>
    public event Action? Changed;

    public IReadOnlyList<string> PresetNames() => SettingsService.Read(s => s.Presets.Select(p => p.Name).ToList());

    public void SetKeepAwake(bool on, string entityId)
    {
        if (on)
            KeepAwakeService.Activate(
                KeepAwakePolicy.DefaultRequest(SettingsService.Read(s => s.KeepAwakePresets.ToList())),
                ActionCause.HomeAssistant(entityId));
        else
            KeepAwakeService.Deactivate(ActionCause.HomeAssistant(entityId));
        Raise();
    }

    public void StartKeepAwake(KeepAwakeRequest request, string entityId)
    {
        KeepAwakeService.Activate(request, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    public void SetKeepAwakeDisplayOn(bool on) => Write(s => s.KeepAwakeDisplayOn = on);

    // SetEnabled owns the power-scheme capture and restore, and refuses rather than promising a delay
    // the machine will not honour.
    public void SetLidDelay(bool on, string entityId)
    {
        LidDelayService.SetEnabled(on, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    // Through the service, which pairs each condition with its runtime effect: a plain settings write
    // would leave a wait in flight holding the machine awake for a condition no longer configured.
    public void SetLidDelayTime(bool on, string entityId)
    {
        LidDelayService.SetTimeEnabled(on, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    public void SetLidDischarge(bool on, string entityId)
    {
        LidDelayService.SetDischargeEnabled(on, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    // Through the service rather than a plain write: this surface changes the armed wait with
    // nothing local to observe, which is exactly the case the trail entry exists for.
    public void SetLidDelayMinutes(int minutes, string entityId)
    {
        LidDelayService.SetDelayMinutes(minutes, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    public void SetLidDischargePercent(int percent) => Write(s => s.LidDischargeTargetPercent = percent);
    public void SetLidDelayLock(bool on)            => Write(s => s.LidDelayLockOnClose = on);

    // A plain settings write: it changes what the end of the next lid close does, and nothing about
    // the power scheme or a hold in flight.
    public void SetLidDelayOffAfterSleep(bool on) => Write(s => s.LidDelayOffAfterSleep = on);

    public void SetSmartStandby(bool on, string entityId)
    {
        StandbyService.SetEnabled(on, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    // Through the service, like SetSmartStandby above: the display is what changes, and the record
    // of what to put back is written inside it. A plain settings write would reach neither.
    public void SetScreenBrightness(int percent, string entityId)
    {
        ScreenBrightnessService.Set(percent, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    public void RestoreScreenBrightness(string entityId)
    {
        ScreenBrightnessService.Restore(ActionCause.HomeAssistant(entityId));
        Raise();
    }

    public string? ScreenPowerRefusal(bool on) => ScreenCameraService.ScreenRefusal(on);
    public string? ScreenCameraRefusal(bool on) => ScreenCameraService.CameraRefusal(on);

    public void SetScreenPower(bool on, string entityId)
    {
        ScreenCameraService.SetScreen(on, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    public void SetScreenCamera(bool on, string entityId)
    {
        var cause = ActionCause.HomeAssistant(entityId);
        // No question is asked over MQTT, so the lock is only said.
        if (ScreenCameraService.SetEnabled(on, acceptBattery: false, cause) && on
            && WindowsLockSetting.Live.Read() != WindowsLock.None)
            PowerLog.Event("Camera wake: Windows is set to lock after the screen goes off", cause);
        Raise();
    }

    public void SetLowBatteryWarning(bool on)   => Write(s => s.LowBatteryWarningEnabled = on);
    public void SetLowBatteryLevel(int percent) => Write(s => s.LowBatteryWarningPct = percent);
    public void SetHighBatteryWarning(bool on)  => Write(s => s.HighBatteryWarningEnabled = on);
    public void SetHighBatteryLevel(int percent)=> Write(s => s.HighBatteryWarningPct = percent);
    public void SetDrainWarning(bool on)        => Write(s => s.DrainAnomalyWarningEnabled = on);
    public void SetDrainRate(int percentPerHour)=> Write(s => s.DrainAnomalyPercentPerHour = percentPerHour);

    // Through the service, like SetSmartStandby above: switching the feature on applies the profile
    // that wins here and switching it off releases the hold one took, which a plain settings write
    // leaves behind on either side.
    public void SetNetworkProfiles(bool on, string entityId)
    {
        NetworkProfiles.SetEnabled(on, ActionCause.HomeAssistant(entityId));
        Raise();
    }

    public void SetUnknownNetworkPreset(string? name) =>
        Write(s => s.UnknownNetworkPresetId = s.Presets.FirstOrDefault(p => p.Name == name)?.Id);
    public void SetStartupDelay(int seconds)    => Write(s => s.StartupDelaySeconds = seconds);
    public void SetIconMode(TrayIconMode mode)  => Write(s => s.IconMode = mode);
    public void SetDowntimeGap(int minutes)     => Write(s => s.DowntimeGapMinutes = minutes);

    public async Task RestartComputer(string entityId, long receivedAt, CancellationToken ct)
    {
        var cause = ActionCause.HomeAssistant(entityId);
        // A press buffered around sleep can arrive before the resume notification does.
        await Task.Delay(TimeSpan.FromSeconds(5), ct);
        if (RestartCommandGate.JustSlept || RestartCommandGate.IsStale(receivedAt, RestartCommandGate.ResumedAt))
            PowerLog.Event("Restart command ignored: the computer has just resumed", cause);
        else
            ScreenCameraService.Restart(cause);
    }

    // Off the command worker: a download would hold up every command behind it.
    public void UpdateNow(string entityId) => _ = Task.Run(() => updateNow(ActionCause.HomeAssistant(entityId)));

    private void Write(Action<AppSettings> mutate)
    {
        SettingsService.Update(mutate);
        Raise();
    }

    private void Raise() => Changed?.Invoke();
}
