using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ChargeKeeper.Services;
using Xunit;
using ZeroZero.Update;
using ZeroZero.Update.Win32;

namespace ChargeKeeper.Tests;

/// <summary>The update asked for from Home Assistant, over the shared flow: nobody sits at the
/// computer, so a hold that failed to stop it or an outcome that reached no one shows nowhere else.</summary>
public class UpdateNowTests
{
    private static readonly ReleaseInfo _release =
        new("v9.9.9", new Version(9, 9, 9, 0), "9.9.9", null, "", null, null, []);

    private static async Task<(List<string> Said, FakeService Service, int Shutdowns)> Run(
        UpdateCheckOutcome outcome, string? hold = null)
    {
        List<string> said = [];
        var service = new FakeService(outcome);
        var holds = new InstallHolds();
        if (hold is not null) holds.Hold(hold);
        int shutdowns = 0;

        await new UpdateFlow(service, new UpdateNowPrompts(said.Add),
                             new UpdateFlowOptions { Shutdown = () => shutdowns++, Holds = holds })
            .RunAsync(UpdateTrigger.Manual);
        return (said, service, shutdowns);
    }

    [Fact]
    public async Task ANewerRelease_IsInstalledWithNothingAsked()
    {
        var (said, service, shutdowns) = await Run(UpdateCheckOutcome.UpdateAvailable);
        Assert.Equal(["Installing update 9.9.9", "Update installer started"], said);
        Assert.Equal((1, 1), (service.Launches, shutdowns));
    }

    [Fact]
    public async Task AHold_StopsItAndIsNamed()
    {
        var (said, service, shutdowns) =
            await Run(UpdateCheckOutcome.UpdateAvailable, UpdateSchedulePolicy.KeepAwakeRunning);
        Assert.Equal(["Update 9.9.9 held: a Keep Awake session is running"], said);
        Assert.Equal((0, 0), (service.Launches, shutdowns));
    }

    [Theory]
    [InlineData(UpdateCheckOutcome.UpToDate, "Up to date at version 1.2.3")]
    [InlineData(UpdateCheckOutcome.TimedOut, "Update check failed: ")]
    public async Task NothingToInstall_IsSaid(UpdateCheckOutcome outcome, string expected)
    {
        var (said, service, _) = await Run(outcome);
        Assert.StartsWith(expected, Assert.Single(said), StringComparison.Ordinal);
        Assert.Equal(0, service.Launches);
    }

    private sealed class FakeService(UpdateCheckOutcome outcome) : IUpdateService
    {
        public int Launches { get; private set; }

        public Version RunningVersion { get; } = new(1, 2, 3, 0);

        public Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new UpdateCheckResult(outcome, RunningVersion,
                outcome == UpdateCheckOutcome.UpdateAvailable ? _release : null, Detail: "no answer"));

        public Task<PreparedUpdate> PrepareAsync(ReleaseInfo release, IProgress<DownloadProgress>? progress = null,
                                                 CancellationToken cancellationToken = default) =>
            Task.FromResult(new PreparedUpdate(PrepareOutcome.Ready, release, "Setup.exe", "Setup.exe", "",
                new VerificationResult(VerificationVerdict.Verified, ""), ""));

        public LaunchResult Launch(PreparedUpdate update)
        {
            Launches++;
            return new LaunchResult(true, "");
        }

        public int SweepStaleDownloads(TimeSpan olderThan) => 0;

        public void Discard(PreparedUpdate update) { }
    }
}
