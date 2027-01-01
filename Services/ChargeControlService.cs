namespace ChargeKeeper.Services;

/// <summary>The single composition point for a charge-control change, whatever the trigger, so every
/// view reconciles through <see cref="StateChanged"/> no matter which drove it. Runs synchronously on
/// the caller's thread — the vendor RPC blocks, so call sites wrap it in a <c>Task.Run</c>.</summary>
internal static class ChargeControlService
{
    /// <summary>Fired on the caller's background thread once an operation settles, so handlers marshal
    /// their own UI work. An override revert settles elsewhere — subscribers that must reflect one also
    /// take <see cref="TravelOverrideService.StateChanged"/>.</summary>
    public static event Action? StateChanged;

    /// <summary>Settable seam so the branches are unit-tested against a fake, not the vendor RPC.</summary>
    internal static IChargeControlPrimitives Primitives { get; set; } = new LiveChargeControlPrimitives();

    /// <summary>Re-enabling during a travel override goes through the override's cancel path, not a bare
    /// <c>SetEnabled(true)</c> — that would apply firmware's 0/0 defaults and leave the auto-revert armed
    /// to clobber them. The cancel restores nothing when the override saved nothing, hence the fall-through.
    /// Switching off drops any lift or timed charge, so nothing puts a limit back later.</summary>
    public static void SetSmartChargeEnabled(bool enable, ActionCause cause)
    {
        if (!enable) Primitives.SwitchOff(cause);
        else if (Primitives.IsOverrideActive)
        {
            bool restoresThresholds = Primitives.HasSavedRevertThresholds;
            Primitives.CancelOverride(cause);
            if (!restoresThresholds) Primitives.SetEnabled(true);
        }
        else Primitives.SetEnabled(true);

        AppLog.Info($"ChargeControl: Smart Charge switched {(enable ? "on" : "off")}" + cause.Clause);
        AppStatus.Set($"Smart Charge switched {(enable ? "on" : "off")}");
        StateChanged?.Invoke();
    }

    /// <summary>Every threshold write that is not a named preset. Writing valid non-zero thresholds is
    /// itself how Smart Charge is (re)enabled, so this activates it as a side effect, by design.
    /// Nothing records that the range is "custom": every surface derives that from the thresholds.</summary>
    public static bool SetExplicitThresholds(int start, int stop, ActionCause cause)
    {
        bool ok = Primitives.ApplyExplicitThresholds(start, stop, cause);
        AppLog.Info((ok
            ? $"ChargeControl: thresholds set to {start}/{stop}"
            : $"ChargeControl: thresholds {start}/{stop} were not accepted") + cause.Clause);
        AppStatus.Set(ok ? $"Charge limit set to {start}/{stop}" : $"Charge limit {start}/{stop} was not accepted");
        StateChanged?.Invoke();
        return ok;
    }

    /// <summary>Writes a firmware charge mode, on a vendor that offers modes rather than numbers. Like
    /// a threshold write it supersedes a "charge to 100 % once" lift, whose revert would otherwise put
    /// the parked pair back over the chosen mode.</summary>
    public static bool SetMode(string id, ActionCause cause)
    {
        bool ok = Primitives.ApplyMode(id);
        AppLog.Info((ok
            ? $"ChargeControl: charge mode set to {id}"
            : $"ChargeControl: charge mode {id} was not accepted") + cause.Clause);
        AppStatus.Set(ok ? $"Charge mode set to {id}" : $"Charge mode {id} was not accepted");
        StateChanged?.Invoke();
        return ok;
    }

    /// <summary>Writes a preset's thresholds. Anything but <see cref="PresetActivation.Applied"/> or
    /// <see cref="PresetActivation.DeviceRefused"/> leaves the state alone and raises no event.</summary>
    public static PresetActivation ApplyPreset(string id, ActionCause cause)
    {
        if (string.IsNullOrWhiteSpace(id)) return PresetActivation.NoneChosen;
        var preset = Primitives.FindPreset(id);
        if (preset is null) return PresetActivation.Missing;

        // Presets also arrive from settings.json, the MQTT select and a network rule, none of which
        // pass the Settings editor. A hand-edited file yields 0/0, which reaches the device as a
        // failing write after the travel override's saved thresholds have already been cleared.
        if (PresetEditValidator.Validate(preset.Name, preset.Start, preset.Stop, []) is { } reason)
        {
            AppLog.Info($"ChargeControl: preset \"{preset.Name}\" not applied, {reason}" + cause.Clause);
            return PresetActivation.Invalid;
        }

        bool ok = Primitives.ApplyExplicitThresholds(preset.Start, preset.Stop, cause);
        AppLog.Info((ok
            ? $"ChargeControl: preset \"{preset.Name}\" applied ({preset.Start}/{preset.Stop})"
            : $"ChargeControl: preset \"{preset.Name}\" write rejected by the device ({preset.Start}/{preset.Stop})")
            + cause.Clause);
        AppStatus.Set(ok ? $"Preset {preset.Name} applied ({preset.Start}/{preset.Stop})"
                         : $"Preset {preset.Name} was not accepted");
        StateChanged?.Invoke();
        return ok ? PresetActivation.Applied : PresetActivation.DeviceRefused;
    }
}

/// <summary>How a preset activation ended.</summary>
internal enum PresetActivation { Applied, NoneChosen, Missing, Invalid, DeviceRefused }

internal static class PresetActivations
{
    /// <summary>The one wording per refusal, so every surface names the same cause.</summary>
    public static string Describe(PresetActivation outcome) => outcome switch
    {
        PresetActivation.NoneChosen    => "No preset was chosen.",
        PresetActivation.Missing       => "This preset does not exist.",
        PresetActivation.Invalid       => "This preset is not valid, so nothing was written.",
        PresetActivation.DeviceRefused => "The device did not accept this preset's thresholds.",
        _                              => "",
    };
}

/// <summary>The static-service primitives <see cref="ChargeControlService"/> composes, behind an
/// interface so its branches are unit-testable with a fake.</summary>
internal interface IChargeControlPrimitives
{
    bool IsOverrideActive { get; }

    /// <summary>False when Smart Charge was already off at activation, so cancelling writes nothing.</summary>
    bool HasSavedRevertThresholds { get; }

    void CancelOverride(ActionCause cause);
    void SetEnabled(bool enable);

    /// <summary>Disables the limit and drops any override with nothing owed back.</summary>
    void SwitchOff(ActionCause cause);

    /// <summary>Supersedes any override; returns the write's success flag.</summary>
    bool ApplyExplicitThresholds(int start, int stop, ActionCause cause);

    /// <summary>Supersedes any override; returns the write's success flag.</summary>
    bool ApplyMode(string id);

    ThresholdPreset? FindPreset(string id);
}

internal sealed class LiveChargeControlPrimitives : IChargeControlPrimitives
{
    public bool IsOverrideActive => TravelOverrideService.IsActive;
    public bool HasSavedRevertThresholds => TravelOverrideService.HasSavedRevertThresholds;
    public void CancelOverride(ActionCause cause) => TravelOverrideService.Cancel(cause);
    public void SetEnabled(bool enable) => ChargeThresholdService.SetEnabled(enable);
    public void SwitchOff(ActionCause cause) => TravelOverrideService.SwitchOff(cause);
    public bool ApplyExplicitThresholds(int start, int stop, ActionCause cause) =>
        TravelOverrideService.ApplyExplicitThresholds(start, stop, cause);
    public bool ApplyMode(string id) => TravelOverrideService.ApplyMode(id);
    public ThresholdPreset? FindPreset(string id) => SettingsService.Read(s => s.PresetById(id));
}
