# ChargeKeeper

Battery care from the system tray — charge limits, a live battery gauge, and smart standby
control. Runs on ThinkPad laptops today; built to support more hardware over time.

## Features

| Feature | Mechanism | Admin required |
|---------|-----------|----------------|
| **Smart Charge** | Lenovo Power Manager RPC via `LenPower.dll` bridge | ✓ |
| **Smart Standby** | `LenovoSmartStandby` service and its setting | ✓ |
| **Camera wake** | Camera frames compared in memory; none stored or sent | ✓ |

## Running

The app manifest declares `requireAdministrator`.  A UAC prompt appears on the
first launch; auto-start via Task Scheduler is prompt-free on subsequent boots.

```powershell
# From an elevated terminal
dotnet run
# or right-click the compiled .exe → "Run as administrator"
```

### Command-line switches

`ChargeKeeper.exe /debug camera 30` writes to `app.log` which cameras there are, which one is used
and how much of its picture changes, for 30 seconds. It changes nothing and stores no image.

| Switch | Purpose |
|--------|---------|
| `/debug [on\|off]` | **Command, not a launch mode.** Turns **crash-dump capture** on or off (WER LocalDumps → `%AppData%\ChargeKeeper\Logs\dumps`), then exits — it never starts the tray. Off by default on release builds so a shipped app never quietly writes minidumps of itself into your profile; debug builds arm it regardless. |
| `/remove-automatic-logon` | Internal. The uninstaller's command: removes an automatic logon ChargeKeeper set up, then exits. |
| `--watchdog-relaunch` | Internal. Used by the `ChargeKeeper Watchdog` scheduled task's 5-minute probe — not meant to be typed by hand. |
| `--auto-relaunch` | Internal. Set when the app restarts itself after a GPU-reset teardown. |

`/debug` **persists** your choice as a marker file — `%AppData%\ChargeKeeper\crash-dumps-armed.marker`,
whose mere presence means "capture is on" — and applies it to the registry immediately, then the
process exits. It does not matter whether the tray app is already running: dump capture is governed
by a machine-wide key, so the change takes effect at once and nothing needs restarting.

The choice is a marker file rather than a setting in `settings.json` for a specific reason. The
running tray app keeps its settings in memory and rewrites the **whole** file whenever it saves, so a
flag stored there would be clobbered by a stale in-memory copy: arm capture with `/debug`, toggle any
preset in the tray, and the flag would be silently reset — leaving the next boot disarmed, which is
exactly the reboot-to-reproduce case the switch exists for. A marker file has no other writers, so
nothing the tray does can reach it. (It is the same pattern as the watchdog's own
`watchdog-hold.marker` next to it.)

```powershell
ChargeKeeper.exe /debug       # arm capture — survives reboots, sign-in autostart, and app restarts
ChargeKeeper.exe /debug off   # disarm again
```

Each invocation shows a UAC prompt (the app is `requireAdministrator`, and the registration lives in
**HKLM**) and reports what it did to `%AppData%\ChargeKeeper\Logs\app.log` — there is no console output,
because the exe is a windowed app.

Because the choice is stored rather than read from the command line, **every** way the app can start
— your own launch, the `ChargeKeeper AutoStart` logon task (which passes no arguments), a watchdog
probe, a self-heal relaunch — reads the same answer and re-asserts it. So dumps armed with `/debug`
stay armed across the reboot you need to reproduce the crash, and are not disarmed behind your back
by a probe five minutes later.

The HKLM key outlives the process, so "off" is not merely "don't arm": a run with capture disabled
actively **removes** the registration. One `/debug` session therefore cannot leave a machine dumping
forever.

> Disarming also removes the shared `...\Windows Error Reporting\LocalDumps` key when nothing else
> is registered under it. That key's mere presence turns dump collection on **machine-wide**, for
> every application — arming ours creates it as a side effect, so leaving it behind would have
> every other crashing app on the machine writing minidumps into your profile. It is left alone
> whenever another app is still registered there.

## Tray interactions

| Input | Action |
|-------|--------|
| Left-click | Toggle the battery dashboard popup |
| Right-click | Context menu with live-state toggles |
| Click away from popup | Auto-dismisses the dashboard |

### Context menu items
- **Update available**, naming the version — shown only while a newer version is out; selecting it
  starts a check and opens the update window  
- **Charge to 100 % once** — travel override, started from the dashboard button or from Home
  Assistant. It parks the current thresholds, lifts the cap so the battery charges fully, and puts
  the parked pair back as soon as that charge is over: when the battery reads 100 %, when charging
  stops, or the moment the charger is taken out, whichever comes first. Switching Smart Charge off
  meanwhile ends the lift with nothing put back. While it is in force the tray menu carries a line saying so and saying
  that the limit comes back, and the dashboard button reads **✕ Revert to charge threshold**. The
  whole record is on disk, so a restart or a crash resumes the same single charge; a lift armed
  while unplugged waits for its charger rather than ending at once. Smart Charge is never switched
  off as a setting — the cap is lifted at the firmware, which is all a mode-based vendor offers, and
  the parked thresholds are what the dashboard and the published entities show meanwhile  
- **Full by a chosen time** — the arrow on the dashboard's charge-to-100 % button opens a list of
  every quarter hour that also takes a typed clock time; the line beneath says whether the next
  occurrence is today or tomorrow, and Set or Enter starts it. A charger must be connected and a
  charge limit in force. The cap is lifted for 10 minutes to measure the charge rate, then the limit
  returns until the start: the chosen time less the estimate and 15 minutes. While it is measuring
  or waiting the tray menu and the dashboard say so, and the button reads **✕ Cancel full by …**,
  which cancels and leaves the limit in force. A threshold, preset, mode or network profile chosen
  meanwhile cancels it, as it cancels a lift; switching Smart Charge off cancels it and leaves the
  limit off. Nothing wakes the machine: a start missed asleep runs
  at the next wake. During the measurement the dashboard reads **Measuring charge speed** in place
  of the time to full  
- **Settings…** — opens the Settings window  
- **Icon style** — submenu: **Arc gauge**, **Numeric %** or **Battery fill**  
- **Digit style** — submenu naming the percentage digit style; shown while something is drawing
  digits: Icon style is Numeric %, or **Show percentage icon** below is on  
- **Show percentage icon** — checkbox; adds the second, display-only tray icon carrying the charge
  level as a number. Disabled while Icon style is Numeric %, which already shows it  
- **Launch at startup** — add/remove the Task Scheduler auto-start entry  
- **Check for updates**  
- **About…**  
- **Exit**

## Dashboard popup
Appears bottom-right above the taskbar.  Closes on focus loss.  Refreshes every 5 s.

- Circular arc gauge: charge %, coloured on a continuous scale that depends on the power state —
  on battery it runs ember → terracotta → sage → lavender, while charging it runs steel blue →
  lavender, and connected but not charging it runs steel blue → orchid, so a pack held high on
  mains reads differently from one still filling
- Amber tick marks on the arc at the Smart Charge start% and stop% positions (visible when Smart
  Charge is enabled with valid thresholds)
- Power source (AC / Battery) and charge/drain rate in watts
- **TIME stat** — time-to-full when charging, time-remaining when discharging; shows **—** when the
  charge rate is negligible
- **Battery % history graph** — a graph of battery level over a selectable time span, one fixed
  accent per series rather than the gauge's level-dependent colour, persisted across restarts
- **Smart Charge badge** — shows current thresholds; expands to reveal Start/Stop sliders when
  Smart Charge is enabled. Sliders are constrained (≥ 5% gap); **Apply** writes the new thresholds
  immediately via `LenSetChargeThreshold`
- **Smart Standby badge** — on while the computer hibernates by learned active hours; unavailable
  while Modern Standby is off
- **Camera wake row** — switch and status line; on battery it asks first. Shown only where there is
  a camera
- **When the screen goes off** — **Sleep** or **Keep running**, with **Restart now** while the change
  waits for a restart. Hidden while Camera wake is on, unless a restart is pending or the computer
  did not accept the change
- **Keep Awake badge** — with no session it reads *normal sleep settings*; with one running it shows
  how much of the session is left, then a tappable phrase reading *screen stays on* or *screen
  sleeps*. Tapping the phrase switches the screen hold and re-applies it to the session already
  running, so the change takes effect without ending and restarting it. Holding the screen on while
  discharging is allowed rather than refused: the badge and the phrase turn amber and the line ends
  *, on battery*, so the cost is shown instead of blocked. The tray tooltip carries the same line
  while a session runs
- **Settings expander** — a collapsible section for app options (see [Settings](#settings))

The tray icon is a live battery-level arc (same colour scheme as the gauge), updated on every
`Battery.ReportUpdated` event. It can be switched to a **numeric percentage** instead of the arc
via the **Numeric % icon** tray toggle or the dashboard Settings.

A **custom low-battery warning** raises a toast when the battery drops to a configurable % while
discharging. It has 5 % hysteresis so it won't repeat-fire as the level hovers around the threshold.
Configured in Settings (on/off toggle + threshold).

## Settings

Settings persist to `%AppData%\ChargeKeeper\settings.json` — a roaming, human-readable JSON file.
The MQTT broker block is the one exception: it lives beside it in `mqtt.json`, together with
`mqtt-discovery.json`, which records what has actually been put on the broker.

The rest of that folder is split in two. **`Logs`** holds `app.log`, the one log, with its daily
archives, the installer's `update-install.log` and the `dumps` folder; **`History`** holds
`battery-level-history.csv`, `battery-capacity-history.csv` and `performance-history.csv`. The small
state files — the relaunch history, the update handover and refusal notes, and the marker files — stay
at the top beside `settings.json`. A version that finds any of the logs or histories still at the top,
where earlier versions wrote them, moves them into their subfolder as it starts; a file it cannot
move, because another program holds it or a file of that name is already in the subfolder, stays
where it is and the reason goes to `app.log`.

The dashboard's collapsible **Settings** expander exposes:

| Setting | Effect |
|---------|--------|
| **Low-battery warning** | On/off toggle + threshold % for the discharge toast (5 % hysteresis) |
| **Startup delay** | Seconds to wait before the app initialises at sign-in — keeps it off the critical path when many elevated apps start at once |
| **Tray icon style** | Arc gauge, Numeric % or Battery fill |
| **Percentage icon** | A second, display-only tray icon carrying the charge level as a number. Unavailable while Numeric % is the style, which already shows it. Windows files a new tray icon behind the overflow chevron, so drag it out once to keep it on the taskbar |
| **Camera wake** | Settings → Camera. Turns the screen off after the chosen time without movement or input and on at movement. Delay and sensitivity (0.5–30 %, 1 % by default) are chosen there, with a live reading of the movement the camera sees. It pauses while the lid is shut, while Keep Awake holds the screen, and on battery unless accepted. A camera that fails leaves the screen on. A missing camera is looked for again until it is found. No image is stored or sent |
| **When the screen goes off** | Settings → Camera. **Keep running** writes `PlatformAoAcOverride` = 0, which switches off Modern Standby at the next restart; choosing **Sleep**, or uninstalling, puts the earlier value back. Locked on Keep running while Camera wake is on |
| **Windows lock and Camera wake** | Where Windows is set to ask for a code after the screen goes off, the dashboard and Settings → Camera say so and offer to switch the lock off, after a confirmation. A lock set by a policy is reported and left alone. Over MQTT nothing is asked or changed |
| **Automatic logon** | Settings → General. Asks for the account password (not the PIN) and signs in by itself when the computer starts. Anyone who starts the computer gets in without a code; Windows stores the password encrypted, but administrators can extract it. Uninstalling removes a logon ChargeKeeper set up |
| **App update now** | MQTT only. A button that installs a newer release with nothing asked on the computer, whether or not automatic installing is on and without waiting for the computer to be free. A lid-close wait or a Keep Awake session holds it; **App status** and `app.log` say what happened |
| **Screen computer restart** | MQTT only, in the Screen group. A button that restarts the computer; an application with unsaved work can stop it. A press just before or after sleep is ignored |
| **Network wake ready** | MQTT only. On when Windows lists a wired adapter that can wake the computer and it is on mains; Home Assistant sends the wake packet itself. A woken Modern Standby computer keeps its screen off |
| **Lid delay** | Keeps the computer awake for a set time, or until the battery reaches a target, after the lid closes, then sleeps it. While it is on, the Windows lid-close action is set to "Do nothing". While a lid-close wait runs, the Windows battery sleep timeout is set to Never and the previous value is put back when the wait ends, or at the next start if the app was killed first — on battery Windows would otherwise sleep the computer five minutes after that timeout, however long the wait. Each change and each restore is written to `app.log` with its cause |
| **Use the temperature ceiling** | Ends a lid-close wait early and sleeps the computer once it reaches the chosen temperature, ahead of the delay and the battery target. Off by default, and offered only where a temperature reading is available on this computer. Sleep, never shutdown; what happened is said at the next wake |
| **Icons in the main tray (experimental)** | Asks Windows to keep both icons on the taskbar rather than behind the overflow chevron. Off by default. Experimental because Windows offers no supported way to do it: on a version that stores the setting differently it does nothing at all, and switching it off puts back whatever was there before |

It also offers:

- **Export… / Import…** — back up or load the settings file. These use classic Win32 file dialogs
  because the app runs elevated, where the WinRT pickers are unreliable
- **Open file** — reveals `settings.json` in Explorer

The file is portable by copy across machines. Automatic cloud sync is not yet implemented (a planned
future option).

### App diagnostics

The **App diagnostics** page in the Settings window carries the self-measurement graph: what
ChargeKeeper itself is costing, plotted live.

- **Off by default, and off means nothing is scheduled.** No timer runs and no processor time goes
  to measuring while the switch is off.
- **Sampling rate**, 10 Hz down to 0.1 Hz, governs the processor line only. Memory, handles and I/O
  are read once a second whatever the rate says, because that is also when the file is written and a
  write per sample would be ten file opens a second at the fast end. At the slowest rate the memory
  line is therefore the denser of the two; the legend names each line's own rate. Thread count is the
  one reading with no cheap route — every way to it enumerates every process on the machine — so it
  is re-read once a minute and the last value stands in between.
- **The processor mean**, the dashed line in the processor line's colour, is that series averaged
  across the two-minute window. Windows accounts processor time in steps of 15.625 ms, so at 10, 5
  and 2 Hz a single sample is either nothing or a spike many times what ChargeKeeper actually costs.
  The mean divides that step across every sample behind it and is the line to read for the real
  figure; the raw line's spikes are accounting ticks, not work.
- **The log** is `%AppData%\ChargeKeeper\History\performance-history.csv`, separate from `app.log` and from
  the battery histories, and on the same retention mechanism as the battery level history: rows past
  the retention age are dropped, and because the rate is adjustable this file also carries a row cap.

## Building

```powershell
dotnet build -c Release
```

Output: `bin\Release\net11.0-windows10.0.26100.0\win-x64\`

## Installing & updating

End users install by running `ChargeKeeper-Setup.exe` from the GitHub releases. The installer is a
**per-user Inno Setup** package — it installs to `%LocalAppData%` with **no admin prompt**, adds a
Start-menu shortcut, and offers one checkbox: **"Run at startup"**.

Updates come from GitHub Releases. **Check for updates** starts the same check from three places —
the tray menu, the About window, and the About page in Settings, where it sits under the About card
whose row holds **What's new**. On the About window and the Settings page the button says what it
found: *Up to date* for a few seconds, or *Update to* the version available, which opens the update
dialog when selected; a check that fails still explains itself in a dialog. Both run a check by
themselves each time they open, showing the result on the button only, and two open at once share
one check. The app also asks by itself 30 seconds after start and then at whatever cadence the
General page in Settings names — **every hour**, **every day** (the default, and what every
installation had before the choice existed), or **only at startup**, which is the run 30 seconds in
and nothing after it. A downloaded
installer is refused unless its digest is intact, a signature is present and the signer is
`CN=ZeroZero Software`.

An accepted update installs **unattended** — no wizard, no page to advance. The
app closes, the installer runs showing a progress window only, and the app starts again on the new
version and reports what changed. It does not wait on the installer: waiting would hold the very
files the installer replaces. An update that does not complete is stated the next time the app
starts, alongside the installer's own log at `%AppData%\ChargeKeeper\Logs\update-install.log`.

**Install updates automatically** on the General page installs a newer version with no question
asked. It waits for the computer to be free rather than interrupting: the screen is locked or nobody
has touched it for ten minutes, and no lid-close wait is running — a
computer on its way to sleep is a bad moment to start Setup. The moment is tested again every ten
minutes, so an update found while somebody is working goes in once they stop, whatever the check
cadence is. Each reason an install is held back is written to `app.log` once, by name. An automatic
install shows nothing at all on screen: no question, no progress, no report, and the app starts
again on the new version and shows what changed as usual. The switch is off unless it is switched
on. With it off, the background check still runs on its cadence and still puts **Update available**
in the tray menu. Changing the cadence restarts the background check, which runs 30 seconds later.

An installer carrying the older `ChargeKeeper AutoUpdate` logon task removes it on install: that task
ran `winget upgrade`, and the package is not in a winget source.

The app stays `requireAdministrator`, so it elevates only at runtime. The single place the installer
elevates is when "Run at startup" is ticked, to register a `RunLevel=Highest` logon task
(`ChargeKeeper AutoStart`) — the same task the in-app "Launch at startup" toggle manages.

Building and releasing the installer (needs `winget install JRSoftware.InnoSetup`) is documented in
**[installer/README.md](installer/README.md)**:

```powershell
cd installer
.\build-installer.ps1              # auto-bumps patch (e.g. 1.2.0 → 1.2.1)
.\build-installer.ps1 -Version 1.3.0   # explicit override
```

## Code signing

The app is Authenticode-signed so the UAC elevation prompt shows a verified
publisher (`ZeroZero Software`) instead of *"Unknown Publisher"*.

**One-time setup** — create and trust a self-signed code-signing certificate:

```powershell
.\scripts\sign.ps1 -Setup
```

This creates a 5-year cert in `Cert:\CurrentUser\My` and registers it as a trusted
root + trusted publisher for the current user (no admin required).

**Signing happens automatically** on every `Release` build via the `SignOutput`
MSBuild target, which calls `scripts\sign.ps1`. To sign manually:

```powershell
.\scripts\sign.ps1                                   # signs the latest Release exe
.\scripts\sign.ps1 -Path path\to\ChargeKeeper.exe    # sign a specific file
```

Verify a signature:

```powershell
Get-AuthenticodeSignature .\bin\Release\net11.0-windows10.0.26100.0\win-x64\ChargeKeeper.exe
```

**Notes**
- The certificate's private key lives only in the Windows cert store — no `.pfx`
  is written to the project folder, so nothing secret is committed.
- To use a real CA-issued certificate, import it into `Cert:\CurrentUser\My` with
  subject `CN=ZeroZero Software` (or pass `-Subject` to `scripts\sign.ps1`); signing picks it up
  by subject automatically — no other change needed.
- A self-signed cert is trusted only on machines where `-Setup` has been run.
  Other machines will still show "Unknown Publisher" unless the public cert is
  imported into their trusted stores.

## Auto-start

`HKCU\Run` entries for elevated apps trigger a UAC prompt on every boot.
`TaskSchedulerHelper` instead creates a Task Scheduler logon-trigger task with
`RunLevel = Highest` — elevated, prompt-free.

## Smart Charge (battery charge threshold)

### Prerequisite: Lenovo Power Management Driver

Smart Charge requires the **Lenovo Power Management Driver** (Windows service `PWMGR`,
"Lenovo Power and Battery"). It ships with the ThinkPad hardware driver package and is
almost certainly already present if the laptop has ever had a full driver installation.

To verify (elevated PowerShell): `Get-Service -Name PWMGR -ErrorAction SilentlyContinue`

If the service is missing, download **"Power Management Driver for Windows 10 and 11
(64-bit)"** from [Lenovo Support](https://support.lenovo.com/) for your model. Without
it, Smart Charge shows as **Unavailable** — the rest of the app works fine.

### How Smart Charge works

ThinkPad firmware does **not** expose the battery charge threshold through the
Lenovo BIOS WMI provider (`Lenovo_BiosSetting`) — that class has no charge-threshold
key on these machines. The threshold is owned by the **Lenovo Power Manager**, which
Lenovo Vantage drives over a local-RPC (`ncalrpc`) interface.

`ChargeThresholdService` reaches it through a small native bridge, **`LenPower.dll`**
(sources in `native/`), which marshals the Power Manager's RPC calls via a
MIDL-generated client stub. The managed side P/Invokes two flat exports:

- `LenGetChargeThreshold(battery, out capable, out enabled, out start, out stop)`
- `LenSetChargeThreshold(battery, start, stop)`  (start = stop = 0 disables, i.e. charges to 100 %)

### Building the native bridge

`LenPower.dll` is **not** built by `dotnet build`; build it once with the VC++
toolset (any edition with "Desktop development with C++"):

```powershell
cd native
.\build.cmd        # runs MIDL + cl, emits LenPower.dll
```

The csproj copies `native\LenPower.dll` next to the app on build. To verify the
RPC path against your hardware, run (from an **elevated** shell):

```powershell
cd native
.\test-read.ps1    # prints the live capable/enabled/start/stop values
```

If the dashboard shows *"Unavailable"*, the bridge couldn't reach the Power Manager
(DLL missing, driver not installed, or not running elevated); *"Not supported"* means
the firmware reported the battery as not threshold-capable.

## Project structure

```
ChargeKeeper/
├── App.xaml / .cs                   — Tray icon lifetime, coordinates dashboard
├── MainWindow.xaml / .cs            — Invisible 1×1 host window (keeps WinUI 3 alive)
│
├── Services/                        — App services + static facades over the active vendor module
│   ├── VendorCatalog.cs             — Selects the active vendor power module (Lenovo today)
│   ├── ChargeThresholdService.cs    — Facade → IChargeThresholdProvider of the active vendor
│   ├── StandbyService.cs            — Facade → IStandbyProvider of the active vendor
│   ├── ToastService.cs              — Windows toast notifications (charge complete, AC connected)
│   └── UpdateCheckService.cs        — GitHub releases API check; notifies if a newer version exists
│
├── Vendors/                         — Vendor-specific power management, one project per vendor
│   ├── Abstractions/                — ChargeKeeper.Vendors.Abstractions: the vendor-neutral contract
│   │                                  (IVendorPowerModule, IChargeThresholdProvider, IStandbyProvider)
│   └── Lenovo/                      — ChargeKeeper.Vendors.Lenovo: LenPower.dll P/Invoke (Power
│                                      Manager RPC) + LenovoSmartStandby service control
│
├── native/                          — Native bridge (built separately via build.cmd)
│   ├── pwrmgr.idl                   — RPC interface definition (MIDL input)
│   ├── lenpower.c                   — Flat C exports wrapping the RPC client stub
│   ├── build.cmd                    — MIDL + cl build → LenPower.dll
│   └── test-read.ps1                — Elevated manual read check
│
├── installer/                       — Per-user Inno Setup installer + winget manifests
│   ├── ChargeKeeper.iss             — Inno script (per-user, optional Run-at-startup task)
│   ├── build-installer.ps1          — publish + compile → Output\ChargeKeeper-Setup.exe
│   └── winget/                      — winget manifests (0z00z0.ChargeKeeper)
│
├── brand/                           — Brand assets
│   └── chargekeeper-icon.svg        — Authoritative vector of the "Guarded Battery" app icon
│
├── Features/                        — Toggleable capabilities behind one interface
│   ├── IToggleFeature.cs            — Name / IsEnabled / SetEnabled abstraction
│   └── PowerFeatures.cs             — SmartCharge / SmartStandby / AutoStart implementations
│
├── UI/                              — Visual layer
│   ├── DashboardWindow.xaml / .cs   — Battery popup, arc gauge, status badges
│   └── TrayMenu.cs                  — Builds the right-click menu from the feature list
│
├── Helpers/                         — Infrastructure utilities
│   ├── AppColors.cs                 — Shared colour constants and pre-allocated brushes
│   ├── IconGenerator.cs             — Static brand-mark tray icon (file-based) + live battery arc icon
│   ├── NativeMethods.cs             — Win32 P/Invoke: per-monitor work area + DPI, monitor clamping, native dialogs
│   ├── RelayCommand.cs              — Minimal ICommand for tray click binding
│   └── TaskSchedulerHelper.cs       — Auto-start management via Task Scheduler
│
└── scripts/
    ├── make-appicon.ps1             — Regenerates Assets\AppIcon.ico from the brand geometry
    │                                  (-HighContrast → Assets\SetupIcon.ico, dense tones for the
    │                                   installer's light title bar)
    └── sign.ps1                     — Authenticode signing (Release builds + one-time cert setup)
```

## Design notes

- **No public API surface** — in the app project all service/feature types are
  `internal`; the only `public` class is `App`, required by the WinUI framework.
  The `Vendors/*` projects expose only their contract types (interfaces + the
  module class) as `public` — implementations stay `internal`.
- **Feature abstraction** — the three menu toggles implement `IToggleFeature`
  (`Name` / `IsAvailable` / `IsEnabled` / `SetEnabled`). `IsAvailable` distinguishes
  "hardware not capable" from "feature off", so `TrayMenu` can grey out incapable items
  rather than showing them as unchecked. `SetEnabled` returns `bool` to propagate write
  failures. `TrayMenu` builds and refreshes all items in a single loop.
- **UI thread safety** — toggle writes and dashboard badge reads all run on background
  threads via `Task.Run` (RPC and service calls can block for seconds); results are
  marshalled back to the UI thread with `DispatcherQueue.TryEnqueue`.
- **Vendor split** — everything Lenovo-specific lives in its own project
  (`Vendors/Lenovo`) behind the vendor-neutral interfaces in `Vendors/Abstractions`,
  so another vendor (e.g. HP) is a new project plus one line in `VendorCatalog`.
  The app keeps thin static facades (`ChargeThresholdService`, `StandbyService`)
  so call sites are unchanged from before the split.
- **Native interop** — Smart Charge is the one feature that can't be done from
  managed code or WMI; it goes through `LenPower.dll` (see `native/`). The managed
  provider fails soft (`Read()` → `null`) if the bridge or driver is absent, so
  the rest of the app works on non-Lenovo hardware.
- **DPI** — the app is declared `PerMonitorV2`-aware. `AppWindow.Resize/Move` work
  in physical pixels while XAML lays out in DIPs, so the popup is sized and placed
  using the work area **and** DPI scale of the monitor under the cursor
  (`NativeMethods.GetCursorMonitorMetrics`) — correct on mixed-DPI multi-monitor setups.
