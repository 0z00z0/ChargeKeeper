using System.Reflection;
using ChargeKeeper.Services;
using Xunit;

namespace ChargeKeeper.Tests;

/// <summary>The decisions that can leave a screen dark or a power setting changed.</summary>
public class ScreenCameraTests
{
    private static readonly DateTime Start = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double seconds) => Start.AddSeconds(seconds);

    private static ScreenCameraInputs Inputs(bool off = false, CameraPause pause = CameraPause.None) =>
        new(true, pause, off, TimeSpan.FromSeconds(60));

    [Fact]
    public void TheScreenGoesOffAfterTheDelay_WithTheCameraAlreadyOpen()
    {
        var policy = new ScreenCameraPolicy(Start);
        Assert.False(policy.Tick(At(49), Inputs()).CameraWanted);
        Assert.True(policy.Tick(At(50), Inputs()).CameraWanted);
        policy.CameraOpened(At(50));
        Assert.False(policy.Tick(At(59), Inputs()).TurnOff);
        policy.Frame(At(59));
        Assert.True(policy.Tick(At(60), Inputs()).TurnOff);
    }

    [Fact]
    public void ACameraThatNeverOpensIsGivenUp_AndTheScreenComesOn()
    {
        var policy = new ScreenCameraPolicy(Start);
        policy.CameraOpening(Start);
        Assert.False(policy.OpenOverdue(At(19)));
        Assert.True(policy.OpenOverdue(At(21)));
        policy.CameraFailed(At(21));
        Assert.True(policy.Tick(At(21), Inputs(off: true)).TurnOn);
    }

    [Fact]
    public void ALateCameraWatchesBeforeTheScreenGoesOff()
    {
        var policy = new ScreenCameraPolicy(Start);
        policy.CameraOpened(At(58));
        policy.Frame(At(65));
        Assert.False(policy.Tick(At(65), Inputs()).TurnOff);
        Assert.True(policy.Tick(At(66), Inputs()).TurnOff);
    }

    [Fact]
    public void MovementNeedsTwoHits()
    {
        var policy = new ScreenCameraPolicy(Start);
        policy.CameraOpened(Start);
        Assert.False(policy.Motion(At(5), 3, 1));
        Assert.False(policy.Motion(At(8), 3, 1));   // outside the window of the first
        Assert.True(policy.Motion(At(9), 3, 1));
    }

    [Theory]
    [InlineData((int)CameraPause.RestartPending)]
    [InlineData((int)CameraPause.LidShut)]
    [InlineData((int)CameraPause.KeepAwake)]
    [InlineData((int)CameraPause.Battery)]
    public void APauseTurnsTheScreenBackOn(int pause)
    {
        var step = new ScreenCameraPolicy(Start).Tick(At(100), Inputs(off: true, (CameraPause)pause));
        Assert.Equal(new ScreenCameraStep(false, false, true), step);
    }

    [Fact]
    public void ACameraThatStopsDeliveringTurnsTheScreenOn()
    {
        var policy = new ScreenCameraPolicy(Start);
        policy.CameraOpened(Start);
        var step = policy.Tick(At(16), Inputs(off: true));
        Assert.True(step.TurnOn);
        Assert.False(step.TurnOff);
    }

    [Fact]
    public void AfterAFailedWakeUp_MovementWaitsForUnlockingAndThirtySeconds()
    {
        var policy = new ScreenCameraPolicy(Start);
        Assert.True(policy.MayWake(At(0), locked: false));

        policy.WakeFailed(At(0));
        Assert.False(policy.MayWake(At(600), locked: true));
        Assert.False(policy.MayWake(At(29), locked: false));
        Assert.True(policy.MayWake(At(30), locked: false));

        policy.ScreenReportedOn();
        Assert.True(policy.MayWake(At(1), locked: false));
    }

    private sealed class Store : IStandbyOverrideStore
    {
        public int? Override { get; set; }
        public StandbyOverrideRecord? Record { get; set; }
    }

    private static ModernStandbySwitch Switch(Store store) =>
        new(store, () => new StandbyCapability(true, false), () => Start, () => At(-60));

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void SwitchingOffPutsTheEarlierOverrideBack(int? earlier)
    {
        var store = new Store { Override = earlier };
        var standby = Switch(store);

        standby.Set(true);
        Assert.Equal(0, store.Override);
        Assert.Equal(RunScreenOffState.PendingOn, standby.State);

        standby.Set(false);
        Assert.Equal(earlier, store.Override);
    }

    [Fact]
    public void TheStatusTextClearsAfterAMinute()
    {
        var now = Start;
        var status = new AppStatusText(() => now);
        status.Set("Screen turned off");
        now = At(59);
        Assert.Equal("Screen turned off", status.Current);
        now = At(60);
        Assert.Null(status.Current);
    }

    /// <summary>The MQTT surface reads these while holding the settings lock, which the camera loop
    /// takes inside its own lock: waiting here stops the whole application.</summary>
    [Fact]
    public void PresenceAndStatusAreRead_WhileTheCameraLoopHoldsItsLock()
    {
        var gate = (Lock)typeof(ScreenCameraService)
            .GetField("_gate", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var reader = new Thread(() => { _ = ScreenCameraService.Presence; _ = ScreenCameraService.Status; })
            { IsBackground = true };
        lock (gate)
        {
            reader.Start();
            Assert.True(reader.Join(TimeSpan.FromSeconds(5)));
        }
    }
}
