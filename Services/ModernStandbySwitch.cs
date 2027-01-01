using Microsoft.Win32;

namespace ChargeKeeper.Services;

/// <summary>What the Run with screen off row reports.</summary>
internal enum RunScreenOffState { On, OnWithoutS3, Off, PendingOn, PendingOff, NotAccepted, NoModernStandby, Unreadable }

/// <summary>What the override displaced and when it changed.</summary>
internal sealed record StandbyOverrideRecord(int? Earlier, DateTime WrittenUtc);

internal interface IStandbyOverrideStore
{
    /// <summary>The platform override. Setting null deletes the value.</summary>
    int? Override { get; set; }

    StandbyOverrideRecord? Record { get; set; }
}

// Windows reads the override at boot. The record stays out of settings.json, which can roam.
internal sealed class ModernStandbySwitch(
    IStandbyOverrideStore store,
    Func<StandbyCapability?> capability,
    Func<DateTime> utcNow,
    Func<DateTime> bootUtc)
{
    /// <summary>The switch position as chosen, whether or not a restart has applied it.</summary>
    public bool IsChosen => store.Override == 0;

    public RunScreenOffState State
    {
        get
        {
            if (capability() is not { } cap) return RunScreenOffState.Unreadable;
            bool recent = store.Record is { } r && r.WrittenUtc > bootUtc();

            if (IsChosen)
            {
                if (!cap.ModernStandby) return cap.SupportsS3 ? RunScreenOffState.On : RunScreenOffState.OnWithoutS3;
                return recent ? RunScreenOffState.PendingOn : RunScreenOffState.NotAccepted;
            }

            if (cap.ModernStandby) return RunScreenOffState.Off;
            return recent ? RunScreenOffState.PendingOff : RunScreenOffState.NoModernStandby;
        }
    }

    public void Set(bool on)
    {
        var record = store.Record;
        if (on)
        {
            if (IsChosen) return;
            // The record first: a write with nothing recorded could not be undone.
            store.Record = new StandbyOverrideRecord(store.Override, utcNow());
            store.Override = 0;
            return;
        }

        if (!IsChosen) return;
        // An earlier 0 would leave the switch on, so it is deleted like a missing value.
        int? earlier = record?.Earlier is 0 ? null : record?.Earlier;
        store.Record = new StandbyOverrideRecord(null, utcNow());
        store.Override = earlier;
    }

    /// <summary>The row's detail line.</summary>
    public static string Describe(RunScreenOffState state, bool chosen) => state switch
    {
        RunScreenOffState.On              => "On — programs keep running",
        RunScreenOffState.OnWithoutS3     => "On — sleep is replaced by hibernation",
        RunScreenOffState.Off             => "Off — sleeps when the screen goes off",
        RunScreenOffState.PendingOn       => "On after a restart",
        RunScreenOffState.PendingOff      => "Off after a restart",
        RunScreenOffState.NotAccepted     => "This computer did not accept the change",
        RunScreenOffState.NoModernStandby => "On — this computer has no Modern Standby",
        _ => "Sleep type could not be read",
    };

    public const string SleepText = "Modern Standby. Most programs pause.";

    public static string KeepRunningText(bool supportsS3) =>
        supportsS3 ? "Programs keep working. Sleep becomes classic sleep."
                   : "Programs keep working. Sleep becomes hibernation.";

    public static bool IsPending(RunScreenOffState state) =>
        state is RunScreenOffState.PendingOn or RunScreenOffState.PendingOff;

    /// <summary>The switch position shown for a state.</summary>
    public static bool ShowsOn(RunScreenOffState state, bool chosen) => state switch
    {
        RunScreenOffState.Unreadable      => false,
        RunScreenOffState.NoModernStandby => true,
        _ => chosen,
    };

    public static bool CanChange(RunScreenOffState state) =>
        state is not (RunScreenOffState.NoModernStandby or RunScreenOffState.Unreadable);
}

/// <summary>The live store: the platform value and ChargeKeeper's own machine-wide record.</summary>
internal sealed class RegistryStandbyOverrideStore : IStandbyOverrideStore
{
    private const string PowerKey  = @"SYSTEM\CurrentControlSet\Control\Power";
    private const string Override_ = "PlatformAoAcOverride";
    // Read by the uninstaller (ChargeKeeper.iss); the names are a contract with it.
    private const string RecordKey    = @"SOFTWARE\ChargeKeeper";
    private const string Earlier      = "StandbyEarlier";
    private const string WrittenUtc   = "StandbyWrittenUtc";

    private static RegistryKey Machine() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    public int? Override
    {
        get
        {
            using var root = Machine();
            using var key = root.OpenSubKey(PowerKey);
            return key?.GetValue(Override_) as int?;
        }
        set
        {
            using var root = Machine();
            using var key = root.OpenSubKey(PowerKey, writable: true)
                            ?? throw new InvalidOperationException("The power key cannot be opened.");
            if (value is { } v) key.SetValue(Override_, v, RegistryValueKind.DWord);
            else key.DeleteValue(Override_, throwOnMissingValue: false);
        }
    }

    public StandbyOverrideRecord? Record
    {
        get
        {
            using var root = Machine();
            using var key = root.OpenSubKey(RecordKey);
            if (key?.GetValue(WrittenUtc) is not long ticks) return null;
            return new StandbyOverrideRecord(
                key.GetValue(Earlier) as int?,
                new DateTime(ticks, DateTimeKind.Utc));
        }
        set
        {
            using var root = Machine();
            if (value is null) { root.DeleteSubKeyTree(RecordKey, throwOnMissingSubKey: false); return; }
            using var key = root.CreateSubKey(RecordKey, writable: true);
            key.SetValue(WrittenUtc, value.WrittenUtc.Ticks, RegistryValueKind.QWord);
            if (value.Earlier is { } e) key.SetValue(Earlier, e, RegistryValueKind.DWord);
            else key.DeleteValue(Earlier, throwOnMissingValue: false);
        }
    }
}
