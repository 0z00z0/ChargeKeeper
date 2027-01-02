using ZeroZero.Update;
using ZeroZero.Update.Win32;

namespace ChargeKeeper.Services;

/// <summary>The update flow's surface for a run asked for from Home Assistant: accepts the install,
/// draws nothing, and hands each outcome to <paramref name="report"/> as one line.</summary>
internal sealed class UpdateNowPrompts(Action<string> report) : IUpdatePrompts
{
    // Pinned to English with the rest of the component's texts.
    private readonly UpdateMessages _messages = new();

    public Task<InstallChoice> AskToInstallAsync(ReleaseInfo release, Version runningVersion) =>
        Task.FromResult(InstallChoice.Install);

    /// <summary>Said before the download: the application closes straight after the installer starts,
    /// which is too late for a status to be sure of reaching the broker.</summary>
    public DownloadSurface BeginDownload(ReleaseInfo release)
    {
        report($"Installing update {release.VersionText}");
        return default;
    }

    public Task SayUpToDateAsync(Version runningVersion) =>
        Say($"Up to date at version {runningVersion.ToString(3)}");

    public Task SayNothingReleasedAsync() => Say("No update is released");

    public Task SayCheckFailedAsync(UpdateCheckResult result) =>
        Say($"Update check failed: {_messages.CheckFailedText(result)}");

    public Task SayCannotInstallAsync(PreparedUpdate update) =>
        // The reason alone; the advice after the blank line is for a person at the computer.
        Say($"Update {update.Release.VersionText} failed: {_messages.CannotInstallText(update).Split('\n')[0].TrimEnd()}");

    public Task SayLaunchFailedAsync(PreparedUpdate update, LaunchResult result) =>
        Say($"Update {update.Release.VersionText} failed: {_messages.LaunchFailedText(result).Split('\n')[0].TrimEnd()}");

    public Task SayHeldAsync(ReleaseInfo release, string reason) =>
        Say($"Update {release.VersionText} held: {reason}");

    /// <summary>The installer is running and the application is about to close for it.</summary>
    public void Dismiss() => report("Update installer started");

    private Task Say(string text)
    {
        report(text);
        return Task.CompletedTask;
    }
}
