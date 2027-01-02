using System.Diagnostics;
using ChargeKeeper.Helpers;
using Microsoft.UI.Xaml;
using ZeroZero.Update;
using ZeroZero.Update.Win32;
using ZeroZero.Update.WinUI;

namespace ChargeKeeper.Services;

/// <summary>
/// The application's update service over the shared component: the check every surface joins, and
/// the install a found release starts. Reporting stays with the caller — every check runs under
/// <see cref="UpdateTrigger.Silent"/>, so nothing the component shows can contradict
/// <see cref="Helpers.UpdateButtonPolicy"/>, whose rule is that a window opening never raises a
/// dialog and the button's own success shows on the button.
/// </summary>
/// <remarks>The component draws a WinUI window and has no message-box fallback, so every member
/// that can put one on screen — <see cref="InstallAsync"/> and anything reached through
/// <see cref="Prompts"/> — is called from the thread that owns the application's windows.</remarks>
internal sealed class AppUpdates
{
    /// <summary>The release certificate's subject, exactly as signtool writes it.</summary>
    internal const string ExpectedPublisher = "CN=ZeroZero Software";

    private const string Owner = "0z00z0";
    private const string Repository = "ChargeKeeper";

    /// <summary>The release asset to download. <c>{version}</c> is the component's own placeholder,
    /// expanded to the release's version text; the asset match is exact and case-sensitive, so no
    /// other spelling and no wildcard finds the installer.</summary>
    internal const string InstallerAssetName = "ChargeKeeper-Setup-{version}.exe";

    /// <summary>Prefix of the per-run download directory. Each download goes to a fresh,
    /// unpredictable name under it, so nothing can plant a file at a guessable path.</summary>
    private const string DownloadDirectoryPrefix = "ChargeKeeper-Update-";

    /// <summary>How old a leftover download must be before a sweep may take it. A sweep carries on
    /// past an entry it cannot remove, so one running beside a live install could take that
    /// install's own file with it; an hour puts this run's directory out of reach.</summary>
    private static readonly TimeSpan StaleDownloadAge = TimeSpan.FromHours(1);

    private readonly UpdateService _service;
    private readonly UpdateHandoverLauncher _launcher = new();
    private readonly Action _shutdown;

    internal AppUpdates(Action shutdown)
    {
        _shutdown = shutdown;
        _service  = new UpdateService(Options(), source: null, launcher: _launcher);

        // Start-up only, while no install can be in flight — see StaleDownloadAge.
        try { _service.SweepStaleDownloads(StaleDownloadAge); }
        catch (Exception ex) { AppLog.Error("AppUpdates.SweepStaleDownloads", ex); }
    }

    /// <summary>The version the check compares a release against.</summary>
    internal Version RunningVersion => _service.RunningVersion;

    /// <summary>Every reason no installer may start now, asked on the offered install and the
    /// unattended one alike.</summary>
    internal InstallHolds Holds { get; } = new();

    /// <summary>
    /// One check, reported by nobody: the caller reads the run and decides what to show. Silent, so
    /// the component puts nothing on screen for any outcome and a check that finds nothing is
    /// invisible.
    /// </summary>
    internal Task<UpdateFlowRun> CheckAsync() =>
        new UpdateFlow(_service, Prompts(), FlowOptions()).RunAsync(UpdateTrigger.Silent);

    /// <summary>
    /// Offers and installs a release already found, with no second check. The question, the download
    /// and every refusal are the component's own window, which it opens and closes itself.
    /// </summary>
    internal Task<UpdateFlowRun> InstallAsync(ReleaseInfo release) =>
        new UpdateFlow(_service, Prompts(), FlowOptions()).InstallAsync(release);

    private int _updatingNow;

    /// <summary>
    /// Checks and installs at once, with nothing on screen and nobody asked: the same flow, service
    /// and holds as <see cref="InstallAsync"/>, whatever the automatic-install switch says. Each
    /// outcome goes to the app status and, with its cause, to the log. Never throws.
    /// </summary>
    internal async Task UpdateNowAsync(ActionCause cause)
    {
        void Report(string text)
        {
            AppLog.Info($"Update now: {text}{cause.Clause}");
            AppStatus.Set(text);
        }

        if (Interlocked.Exchange(ref _updatingNow, 1) != 0)
        {
            Report("An update is already under way");
            return;
        }

        try
        {
            // Manual, the trigger under which the flow reports every outcome to its prompts.
            await new UpdateFlow(_service, new UpdateNowPrompts(Report), FlowOptions())
                .RunAsync(UpdateTrigger.Manual);
        }
        catch (Exception ex)
        {
            AppLog.Error("AppUpdates.UpdateNowAsync", ex);
            Report("Update failed");
        }
        finally { Volatile.Write(ref _updatingNow, 0); }
    }

    /// <summary>
    /// The background update mechanism over the same service, holds and handover record as
    /// <see cref="InstallAsync"/>: the check on the chosen cadence, every tick reported, and the
    /// install nobody is asked about. Built stopped; the caller starts it.
    /// </summary>
    internal UnattendedUpdatePolicy Unattended(
        UpdateCheckCadence cadence, Func<bool> installAutomatically, Action<UnattendedTick> tickReported) =>
        new(_service, UpdateSchedulePolicy.Options(cadence, _shutdown, installAutomatically, Holds,
                                                   tickReported, new AppLogSink()));

    /// <summary>The component's own window and wording for every outcome a caller chooses to report.
    /// Built per use: the window is a field of the prompts, so one instance would hand a second
    /// caller the first one's window.</summary>
    internal IUpdatePrompts Prompts() => new UpdateWindowPrompts(new UpdateWindowOptions
    {
        ApplicationName = AppInfo.Name,
        // The component's window is its own element tree, outside this application's, so the theme
        // App.xaml pins is told to it rather than inherited.
        Theme           = ElementTheme.Dark,
        ReleaseNotes    = release => ReleaseNotesText.Strip(release.Body ?? ""),
    });

    private static UpdateOptions Options() => new()
    {
        RepositoryOwner = Owner,
        RepositoryName  = Repository,
        ProductName     = AppInfo.Name,
        // Named rather than left to the entry assembly, so the comparison uses the same number the
        // About window and the release tag do.
        RunningVersion  = Version.TryParse(AppInfo.Version, out var running) ? running : new Version(1, 0, 0),
        // Publisher name alone, no pinned thumbprint: the release certificate is self-signed, and a
        // pin would turn its next rotation into a silent update outage.
        ExpectedSigner  = new ExpectedSigner(ExpectedPublisher, certificateThumbprints: null,
                                             acceptSelfSignedSubject: true),
        DirectoryPrefix    = DownloadDirectoryPrefix,
        InstallerFileName  = InstallerAssetName,
        InstallerArguments = UnattendedUpdate.Arguments(UnattendedUpdate.InstallerLogPath),
        Log                = new AppLogSink(),
    };

    // No Progress: the component's window reports into itself through the download surface it hands
    // the flow, and a second reporter here would have nothing to draw with.
    private UpdateFlowOptions FlowOptions() => new()
    {
        Shutdown        = _shutdown,
        OpenReleasePage = OpenInBrowser,
        Holds           = Holds,
        Log             = new AppLogSink(),
    };

    private static void OpenInBrowser(Uri uri)
    {
        try { Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Error("AppUpdates.OpenReleasePage", ex); }
    }
}
