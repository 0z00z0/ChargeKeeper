using ChargeKeeper.Helpers;
using Microsoft.Win32;

namespace ChargeKeeper.Services;

/// <summary>Whether Windows asks for a code after the screen goes off.</summary>
internal enum WindowsLock { None, Locks, Managed }

internal sealed record LockReadings(
    uint? DelayLockInterval = null,
    bool DelayLockUnreadable = false,
    bool ScreenSaveActive = false,
    string? ScreenSaver = null,
    bool ScreenSaverIsSecure = false,
    int? InactivityTimeoutSecs = null,
    int? AllowDomainDelayLock = null,
    int? DevicePasswordEnabled = null,
    int? MaxInactivityTimeDeviceLock = null,
    string? PolicyScreenSaverIsSecure = null);

internal interface IWindowsLockStore
{
    LockReadings Read();
    void SetDelayLockNever();
    void ClearScreenSaverSignIn();
}

// Neither CONSOLELOCK nor any policy key is written: only the two settings a person owns.
internal sealed class WindowsLockSetting(IWindowsLockStore store, Func<bool> overrideChosen)
{
    public const uint Never = 0xFFFFFFFF;

    public static WindowsLockSetting Live { get; } = new(
        new RegistryWindowsLockStore(),
        () => ScreenCameraService.Standby.IsChosen);

    // 0 and a missing value count only under Camera wake's own Modern Standby override.
    private static bool DelayLocks(LockReadings r, bool chosen) =>
        !r.DelayLockUnreadable && r.DelayLockInterval switch
        {
            null or 0 => chosen,
            Never     => false,
            _         => true,
        };

    private static bool SaverActive(LockReadings r) => r.ScreenSaveActive && !string.IsNullOrWhiteSpace(r.ScreenSaver);

    public static WindowsLock Decide(LockReadings r, bool overrideChosen)
    {
        bool delay  = DelayLocks(r, overrideChosen);
        bool active = SaverActive(r);

        if (r.InactivityTimeoutSecs > 0
            || (r.AllowDomainDelayLock == 0 && delay)
            || (r.DevicePasswordEnabled == 0 && r.MaxInactivityTimeDeviceLock > 0)
            || (r.PolicyScreenSaverIsSecure == "1" && active))
            return WindowsLock.Managed;

        return delay || (active && r.ScreenSaverIsSecure) ? WindowsLock.Locks : WindowsLock.None;
    }

    public WindowsLock Read()
    {
        try { return Decide(store.Read(), overrideChosen()); }
        catch (Exception ex)
        {
            AppLog.Error("WindowsLockSetting.Read", ex);
            return WindowsLock.None;
        }
    }

    /// <summary>Switches off what makes Windows lock. False where it still does.</summary>
    public bool SwitchOff(ActionCause cause)
    {
        try
        {
            var before = store.Read();
            bool chosen = overrideChosen();
            switch (Decide(before, chosen))
            {
                case WindowsLock.None: return true;
                case WindowsLock.Managed:
                    PowerLog.Event("The Windows lock was left as it is: a policy enforces it", cause);
                    return false;
            }

            List<string> earlier = [];
            if (DelayLocks(before, chosen))
            {
                store.SetDelayLockNever();
                earlier.Add($"DelayLockInterval was {before.DelayLockInterval?.ToString() ?? "missing"}");
            }
            if (SaverActive(before) && before.ScreenSaverIsSecure)
            {
                store.ClearScreenSaverSignIn();
                earlier.Add("screen saver sign-in was on");
            }

            if (Decide(store.Read(), chosen) != WindowsLock.None)
            {
                PowerLog.Event($"Windows is still set to lock: the change did not read back ({string.Join(", ", earlier)})", cause);
                return false;
            }

            PowerLog.Event($"The Windows lock was switched off ({string.Join(", ", earlier)})", cause);
            return true;
        }
        catch (Exception ex)
        {
            PowerLog.Event($"The Windows lock could not be switched off: {ex.Message}", cause);
            return false;
        }
    }
}

internal sealed class RegistryWindowsLockStore : IWindowsLockStore
{
    private const string DesktopKey       = @"Control Panel\Desktop";
    private const string PolicyDesktopKey = @"Software\Policies\Microsoft\Windows\Control Panel\Desktop";

    private readonly HashSet<string> _reported = [];

    public LockReadings Read()
    {
        using var user    = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

        bool delayUnreadable = false;
        uint? delay = null;
        var raw = Value(user, DesktopKey, "DelayLockInterval", ref delayUnreadable);
        if (raw is int d) delay = unchecked((uint)d);
        else if (raw is not null) delayUnreadable = Report("DelayLockInterval", "it is not a number");

        return new LockReadings(
            DelayLockInterval:   delay,
            DelayLockUnreadable: delayUnreadable,
            ScreenSaveActive:    Text(user, DesktopKey, "ScreenSaveActive") == "1",
            ScreenSaver:         Text(user, DesktopKey, "SCRNSAVE.EXE"),
            ScreenSaverIsSecure: Text(user, DesktopKey, "ScreenSaverIsSecure") == "1",
            InactivityTimeoutSecs: Number(machine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "InactivityTimeoutSecs"),
            AllowDomainDelayLock:  Number(machine, @"SOFTWARE\Policies\Microsoft\Windows\System", "AllowDomainDelayLock"),
            DevicePasswordEnabled: Number(machine, @"SOFTWARE\Microsoft\PolicyManager\current\device\DeviceLock", "DevicePasswordEnabled"),
            MaxInactivityTimeDeviceLock: Number(machine, @"SOFTWARE\Microsoft\PolicyManager\current\device\DeviceLock", "MaxInactivityTimeDeviceLock"),
            PolicyScreenSaverIsSecure: Text(user, PolicyDesktopKey, "ScreenSaverIsSecure"));
    }

    public void SetDelayLockNever()
    {
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var key = user.CreateSubKey(DesktopKey, writable: true);
        key.SetValue("DelayLockInterval", unchecked((int)WindowsLockSetting.Never), RegistryValueKind.DWord);
    }

    public void ClearScreenSaverSignIn()
    {
        if (!NativeMethods.SetScreenSaverSecure(false))
            throw new System.ComponentModel.Win32Exception();
    }

    private object? Value(RegistryKey root, string path, string name, ref bool unreadable)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            return key?.GetValue(name);
        }
        catch (Exception ex)
        {
            unreadable = Report(name, ex.Message);
            return null;
        }
    }

    private string? Text(RegistryKey root, string path, string name)
    {
        bool unreadable = false;
        return Value(root, path, name, ref unreadable) as string;
    }

    private int? Number(RegistryKey root, string path, string name)
    {
        bool unreadable = false;
        return Value(root, path, name, ref unreadable) as int?;
    }

    // One line per value, however often the surfaces are refreshed.
    private bool Report(string name, string why)
    {
        lock (_reported)
            if (_reported.Add(name))
                AppLog.Info($"Windows lock: {name} could not be read, so it counts as not set to lock: {why}");
        return true;
    }
}
