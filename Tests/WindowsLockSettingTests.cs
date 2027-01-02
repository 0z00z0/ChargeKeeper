using ChargeKeeper.Services;
using Xunit;

namespace ChargeKeeper.Tests;

/// <summary>What counts as Windows set to lock, against a fake: never the real registry.</summary>
public class WindowsLockSettingTests
{
    private static readonly LockReadings SecureSaver =
        new(DelayLockInterval: WindowsLockSetting.Never, ScreenSaveActive: true,
            ScreenSaver: "ribbons.scr", ScreenSaverIsSecure: true);

    [Fact]
    public void TheDecision()
    {
        var after15   = new LockReadings(DelayLockInterval: 900);
        var atOnce    = new LockReadings(DelayLockInterval: 0);
        var missing   = new LockReadings();
        var never     = new LockReadings(DelayLockInterval: WindowsLockSetting.Never);
        var unreadable = new LockReadings(DelayLockUnreadable: true);

        (LockReadings Readings, bool Override, WindowsLock Expected)[] table =
        [
            (after15, false, WindowsLock.Locks),
            (after15, true,  WindowsLock.Locks),
            (atOnce,  false, WindowsLock.None),
            (atOnce,  true,  WindowsLock.Locks),
            (missing, false, WindowsLock.None),
            (missing, true,  WindowsLock.Locks),
            (never,   true,  WindowsLock.None),
            (unreadable, true, WindowsLock.None),
            (SecureSaver, false, WindowsLock.Locks),
            (SecureSaver with { ScreenSaver = "" }, false, WindowsLock.None),
            (SecureSaver with { ScreenSaveActive = false }, false, WindowsLock.None),
            (never with { InactivityTimeoutSecs = 600 }, false, WindowsLock.Managed),
            (after15 with { AllowDomainDelayLock = 0 }, false, WindowsLock.Managed),
            (never with { AllowDomainDelayLock = 0 }, false, WindowsLock.None),
            (never with { DevicePasswordEnabled = 0, MaxInactivityTimeDeviceLock = 5 }, false, WindowsLock.Managed),
            (never with { DevicePasswordEnabled = 1, MaxInactivityTimeDeviceLock = 5 }, false, WindowsLock.None),
            (SecureSaver with { PolicyScreenSaverIsSecure = "1" }, false, WindowsLock.Managed),
            (never with { PolicyScreenSaverIsSecure = "1" }, false, WindowsLock.None),
        ];

        foreach (var (readings, chosen, expected) in table)
            Assert.True(WindowsLockSetting.Decide(readings, chosen) == expected, $"{readings}, override {chosen}");
    }

    private sealed class Store(LockReadings readings) : IWindowsLockStore
    {
        public int Writes { get; private set; }
        public LockReadings Read() => readings;
        public void SetDelayLockNever() => Writes++;
        public void ClearScreenSaverSignIn() => Writes++;
    }

    [Fact]
    public void AManagedLockIsNeverWritten()
    {
        var store = new Store(SecureSaver with { DelayLockInterval = 900, InactivityTimeoutSecs = 600 });

        Assert.False(new WindowsLockSetting(store, () => true).SwitchOff("a test"));
        Assert.Equal(0, store.Writes);
    }
}
