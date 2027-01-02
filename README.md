<div align="center">
<h1><picture><source media="(prefers-color-scheme: dark)" srcset="images/title-dark.png"><img src="images/title-light.png" width="640" alt="ChargeKeeper"></picture></h1>
<p><picture><source media="(prefers-color-scheme: dark)" srcset="images/slogan-dark.png"><img src="images/slogan-light.png" width="580" alt="Your battery, full control"></picture></p>
<p><sub><a href="https://0z0.xyz/chargekeeper/">More about ChargeKeeper on 0z0.xyz</a></sub></p>
</div>

Charge limits, a live battery gauge, and smart standby
control. ChargeKeeper runs on Lenovo ThinkPads (via the Lenovo Power Management Driver) and on
HP's commercial laptops (via HP's BIOS WMI interface), and is built to support more hardware
over time.

Two power features, without opening the slow Lenovo Vantage app:

- **Smart Charge** — battery charge threshold. On Lenovo, via the Lenovo Power Manager local-RPC
  interface (the same one Lenovo Vantage uses), through a small native bridge (`LenPower.dll`).
  On HP, via the `root\HP\InstrumentedBIOS` WMI namespace — no native component needed.
- **Smart Standby** — hibernates the computer once the hours it has learned as active are over, via
  the `LenovoSmartStandby` service and the same setting Lenovo Vantage changes. Off leaves the Windows
  settings in charge. Lenovo only, and without effect while Modern Standby is switched off.

Left-click the tray icon for a battery dashboard (arc gauge with live % and charge-rate, threshold
tick markers, adjustable start/stop sliders, and one button per saved preset); right-click for
quick toggles and **Settings…** (opens the full configuration window). The tray icon itself shows a live
battery-level arc, coloured on a continuous scale that follows both the level and the power state —
on battery, charging, or connected and holding — or, optionally, the battery percentage as a
number. An exclamation mark in place of a reading means start-up failed: the battery is not being
watched and no battery warnings will be given until the application is restarted. Hovering the icon
says the same in words, and `%AppData%\ChargeKeeper\Logs\app.log` carries the reason.

### Features

- **Threshold presets** — named charging profiles (**Daily** 60–80%, **Travel** 80–100%), added/
  renamed/deleted from the **Settings** window's Smart Charge section, quick-applied from a button
  on the battery dashboard or a row in that Settings section.
- **Charge to 100% once (travel override)** — lifts the charge threshold for one charge and puts it
  back as soon as that charge is over, at full or when the charger is removed, whichever comes
  first. Started from the dashboard or from Home Assistant; while it is in force the dashboard and
  the tray menu say so. The whole record is on disk, so a restart or a crash resumes the same single
  charge, and a lift armed while unplugged waits for its charger. Smart Charge keeps its own
  thresholds throughout — lifting the cap disables it at the firmware, which is the only lever a
  mode-based vendor has, so the parked pair is what is shown and published meanwhile.
- **Full by a chosen time** — the arrow on the same dashboard button takes a clock time, picked from a quarter-hour list or typed (`07:30`).
  The cap is lifted for 10 minutes to measure the charge rate with the charger in use, the limit
  comes back, and the ordinary lift starts at the chosen time less the estimate and 15 minutes. A
  time too close to reach starts charging at once and shows the level expected by then. Every
  charge to 100 % teaches the taper from 80 % to full, kept in `charge-taper.json` in the data
  folder. The machine is never woken: a start missed asleep runs at the next wake.
- **Network-aware presets** — automatically apply a preset when the detected network location
  (adapter MAC + IP subnet — never Wi-Fi network name) changes, e.g. a different preset at the
  office dock vs. on the road. Configured under **Network profiles** in the Settings window's
  Smart Charge section, next to the presets they select.
- **Custom low-battery warning** — a toast at a user-set battery % while discharging (Settings
  window → Notifications).
- **Time remaining / time to full** — the dashboard shows estimated time-to-full (charging) or
  time-remaining (discharging).
- **Battery % history graph** — a persistent graph of recent battery level in the dashboard,
  with selectable time scales.
- **Lid delay** — the computer stays awake for a set time, or until the battery reaches a target,
  after the lid closes, then sleeps (Settings window → Lid delay). While it is on, the Windows
  lid-close action is set to "Do nothing". While a lid-close wait runs, ChargeKeeper also sets the
  Windows battery sleep timeout to Never, because on battery Windows would otherwise sleep the
  computer five minutes after that timeout however long the wait; the previous value is put back
  when the wait ends, or at the next start if the app was killed first.
- **Camera wake** — turns the screen off after a chosen time without movement or input, and on again
  at movement in front of the camera (infrared where there is one). The picture is compared in
  memory; **no image is stored or sent**. Switched from the dashboard, Settings → Camera, or MQTT.
  Where Windows is set to ask for a code after the screen goes off, it says so and can switch that
  lock off after a confirmation. A camera connected after the start is found without a restart.
- **Automatic logon** — Windows signs in by itself when the computer starts (Settings window →
  General). Anyone who starts the computer then gets in without a code, and its administrators can
  extract the stored password. Uninstalling removes a logon ChargeKeeper set up.
- **When the screen goes off** — Sleep, or Keep running, which switches Modern Standby off
  (`PlatformAoAcOverride`). It needs a restart, and closing the lid or pressing the power button
  then sleeps or hibernates as the computer's other sleep states allow. Camera wake chooses Keep
  running; uninstalling puts the earlier value back.
- **Configurable startup delay** — wait N seconds before the app initialises at sign-in (Settings
  window → General).
- **Three tray icon styles** — the arc gauge, the reading as a number, or a battery whose interior
  fills to the level (Settings window → Appearance).
- **Percentage icon** — a second, display-only tray icon carrying the charge level as a number
  beside whichever style the main icon uses, turned on from the Settings window's Appearance section
  or the **Show percentage icon** line in the tray menu. Off by default, and unavailable while the
  main style is already the number.
- **Icons in the main tray (experimental)** — asks Windows to keep both tray icons on the taskbar
  rather than behind the overflow chevron. Off by default, reversible, and does nothing at all on a
  Windows that keeps the setting somewhere else.
- **Settings window** — a proper titled window (tray icon → **Settings…**) with a General/Smart
  Charge/Notifications/MQTT/About sidebar, replacing the old nested tray submenus. Settings are
  stored as human-readable JSON at `%AppData%\ChargeKeeper\settings.json`
  (tray icon → **Open settings folder**); an out-of-band edit to that file can be picked up without
  restarting via tray icon → **Reload settings from file**. Settings are portable across machines by
  copying this file; automatic cloud sync is not yet implemented.
  The file opens with a `ConfigVersion` key and then one section per Settings page, in the order the
  pages run and the rows appear, so a setting is found where it sits on screen. A file written before
  the grouping — a flat list of keys, no version key — is read as it stands and rewritten in sections
  the first time it is opened, with the original kept beside it as
  `settings.json.pre-grouping-backup-<timestamp>`. A file that cannot be read at all is copied aside
  as `settings.<timestamp>.bad.json` rather than replaced, and the application runs on defaults until
  it is put right. A change that cannot reach the file says so on screen rather than disappearing.

![WinUI 3](https://img.shields.io/badge/UI-WinUI%203-blue) ![.NET 11](https://img.shields.io/badge/.NET-11-512BD4) ![License: MIT](https://img.shields.io/badge/License-MIT-green)

## Install

Download the installer from the
[latest release](https://github.com/0z00z0/ChargeKeeper/releases/latest) and run it. The asset is
named `ChargeKeeper-Setup-<version>.exe` — `ChargeKeeper-Setup-1.28.0.exe` for release v1.28.0. The
installer is **per-user — no admin needed to install** — and offers one option:

- **Run at startup** — auto-starts the app at sign-in. Ticking it asks for elevation once, to
  register a prompt-free elevated logon task.

Updates come from GitHub Releases. The app checks 30 seconds after start and once a day after that,
and each time the About window or the Settings window opens. **Check for updates** in the tray menu,
the About window and the Settings About page asks on demand. A downloaded installer is verified before
it is launched: intact digest, a present signature, and the signer `CN=ZeroZero Software`.

The app itself shows a UAC prompt when it launches, since changing the charge threshold / standby
service requires administrator rights.

### Expect a SmartScreen warning on a first install

The installer is Authenticode-signed with a **self-issued certificate** — subject and issuer are
both `CN=ZeroZero Software` — rather than one chaining to a commercial certificate authority. A
machine that has never seen that certificate treats the publisher as untrusted, so a first install
shows two warnings, both expected:

- SmartScreen's **"Windows protected your PC"** block — **More info → Run anyway** to continue;
- an elevation prompt naming an **unknown publisher**.

Because the warning appears either way, it cannot distinguish a genuine download from a tampered
one. Two things can:

- **The signature.** Right-click the installer → **Properties** → **Digital Signatures**. A genuine
  build is signed by `CN=ZeroZero Software` and carries a timestamp. No signature, or a different
  signer, means the file is not the published build.
- **The hash.** Every release publishes the installer's SHA256. Compare it against the downloaded
  file before running it.

### Installing from the winget manifests

`winget install 0z00z0.ChargeKeeper` finds nothing: the package is not in `microsoft/winget-pkgs`.
Until it is accepted there (tracked as
[issue #15](https://github.com/0z00z0/ChargeKeeper/issues/15)), the interim route is a local
manifest install. Every release ships three manifest files as assets —
`0z00z0.ChargeKeeper.yaml`, `0z00z0.ChargeKeeper.installer.yaml` and
`0z00z0.ChargeKeeper.locale.en-GB.yaml`. Download all three into one folder, then:

```powershell
winget settings --enable LocalManifestFiles   # one-time
winget install --manifest <folder>
```

The manifests name the release's own installer asset and carry its SHA256, so winget verifies what
it downloads.

## Requirements

- Windows 10 (1809+) / Windows 11
- A supported laptop — the app picks its vendor module automatically at startup:

  | Vendor | Models | Charge limit | Smart Standby |
  |---|---|---|---|
  | **Lenovo** | ThinkPad (built and tested on an X1 Yoga Gen 7) | Adjustable start/stop % | Yes |
  | **HP** | Commercial lines — EliteBook, ProBook, ZBook (tested on an EliteBook 840 G8) | Fixed cap only, see below | No |

  HP's consumer models (Pavilion, Envy) do **not** ship the BIOS WMI interface and are not
  supported. Support for other vendors is planned.
- **Administrator rights** — both features require elevation (the app manifest declares
  `requireAdministrator`)

### HP: what works and what doesn't

HP's firmware has no numeric charge threshold. It exposes a single **Battery Health Manager**
setting with three coarse modes, so ChargeKeeper can turn limiting on or off but cannot set an
arbitrary percentage — the dashboard hides the range picker on HP and shows the fixed cap
(around 80%) instead.

**Windows will still show 100%, and that is correct.** HP's cap works by *lowering the battery's
reported full-charge capacity*, not by stopping the charge early — so a capped battery reads as
100% of a deliberately reduced maximum. Verified on an EliteBook 840 G8: full-charge capacity
42,377 mWh against a design capacity of 53,015 mWh, i.e. **79.93%** where the target is 80.00%.

To check whether the cap is active on your own machine, compare the two capacities rather than
looking at the percentage:

```powershell
powercfg /batteryreport /output "$env:TEMP\br.xml" /XML
([xml](Get-Content "$env:TEMP\br.xml")).BatteryReport.Batteries.Battery |
    ForEach-Object { "{0:N2}% of design" -f ($_.FullChargeCapacity / $_.DesignCapacity * 100) }
```

Two further caveats:

- **Changes apply after a restart.** HP does not action battery BIOS settings immediately.
- **HP's own adaptive logic may override the setting.** "Adaptive Battery Optimizer" is a
  separate, read-only BIOS setting that cannot be turned off through WMI. Where it is active,
  HP's firmware decides for itself when to cap.

Smart Standby is Lenovo-only — HP ships no equivalent, so the toggle is not shown.

### Smart Charge prerequisite — Lenovo Power Management Driver

Smart Charge talks directly to the **Lenovo Power Management Driver** (Windows service `PWMGR`,
"Lenovo Power and Battery") — the same service Lenovo Vantage uses under the hood.

**You do not need Lenovo Vantage.** You do need the driver.

It ships as part of the ThinkPad hardware driver package. If your laptop originally shipped with
Windows (or has had a full driver installation) it is almost certainly already present.

To check — run in an elevated PowerShell:

```powershell
Get-Service -Name PWMGR -ErrorAction SilentlyContinue
```

If the service appears (`Running` or `Stopped`), Smart Charge will work. If nothing is returned,
install the driver:

1. Go to your model's driver page on [Lenovo Support](https://support.lenovo.com/) (search your
   model name / serial number, or use
   [PC Support Auto-Detect](https://support.lenovo.com/us/en/solutions/ht003029)).
2. Select **Drivers & Software → category Power Management**.
3. Download and run **"Power Management Driver for Windows 10 and 11 (64-bit)"**.

If the driver is absent, Smart Charge shows as **Unavailable** in the tray and dashboard — the
rest of the app (Smart Standby, auto-start, battery gauge) works fine without it.

### Build prerequisites

- .NET 11 SDK
- A C++ toolset (Visual Studio / Build Tools with **"Desktop development with C++"**) to build the
  native Smart Charge bridge (`native/`) — only needed once
- A token that can read the [0z0-shared](https://github.com/0z00z0/0z0-shared) packages on GitHub
  Packages — see [Shared components](#shared-components) below

## Build from source

```powershell
# 0. Clone this repo, and give NuGet a credential for the shared library's feed. GitHub Packages
#    authenticates every read, so a restore without this stops at NU1301 with a 401. The variable
#    carries the credential so that no token is written into the repository, and the build kit is
#    resolved through it too.
git clone https://github.com/0z00z0/ChargeKeeper.git
cd ChargeKeeper
$env:NuGetPackageSourceCredentials_zerozero = "Username=$(gh api user --jq .login);Password=$(gh auth token)"

# 1. Build the native Smart Charge bridge (LenPower.dll). One-time, needs the C++ toolset.
#    build.cmd locates MSVC + MIDL automatically (incl. VS 2026 Insiders).
cd native
.\build.cmd
cd ..

# 2. Build the app (Release output is Authenticode-signed if a cert is set up — see USAGE.md).
#    The csproj copies native\LenPower.dll next to the executable.
dotnet build -c Release

# 3. Run elevated
dotnet run
# or right-click the compiled ChargeKeeper.exe → "Run as administrator"
```

> Smart Standby, the dashboard, and auto-start work without the native bridge. If `LenPower.dll`
> is missing, Smart Charge simply shows as **Unavailable** rather than breaking the app.

A UAC prompt appears on first launch. Enable **Launch at startup** from the right-click menu to
auto-start prompt-free on subsequent boots (via a Task Scheduler logon task).

See **[USAGE.md](USAGE.md)** for full usage, code-signing, troubleshooting, and architecture notes.

## Building the installer

The per-user installer is built with [Inno Setup](https://jrsoftware.org/isinfo.php) and published
as a GitHub release asset, alongside the winget manifests that describe it. See
**[installer/README.md](installer/README.md)** for the full release workflow:

```powershell
winget install JRSoftware.InnoSetup     # one-time
cd installer
.\build-installer.ps1              # auto-bumps patch (or pass -Version 1.2.0 explicitly)
```

## External libraries

The app targets the Microsoft stack (.NET, Windows App SDK / WinUI 3, `System.*` runtime
packages). The only **non-Microsoft** dependencies are:

| Library | Author | Purpose | Licence |
|---------|--------|---------|---------|
| [H.NotifyIcon.WinUI](https://github.com/HavenDV/H.NotifyIcon) | HavenDV | System-tray icon + native context menu for WinUI 3 | MIT |
| [TaskScheduler](https://github.com/dahall/TaskScheduler) | David Hall | Managed wrapper over the Windows Task Scheduler API (auto-start) | MIT |
| [CommunityToolkit.WinUI.Controls.RangeSelector](https://github.com/CommunityToolkit/Windows) | .NET Foundation | Dual-handle range slider (Smart Charge start/stop threshold) | MIT |
| [CommunityToolkit.WinUI.Controls.SettingsControls](https://github.com/CommunityToolkit/Windows) | .NET Foundation | SettingsCard/SettingsExpander rows (Settings window) | MIT |
| [WinUIEx](https://github.com/dotMorten/WinUIEx) | Morten Nielsen | WinUI 3 window helper extensions (Settings window placement) | MIT |
| [MQTTnet](https://github.com/dotnet/MQTTnet) | The MQTTnet Project | MQTT client for the broker integration | MIT |
| [MessageFormat](https://github.com/jeffijoe/messageformat.net) | Copyright © 2014 Jeff Hansen | Counted texts in the MQTT settings panel | MIT |
| [NLog](https://github.com/NLog/NLog) | Jarek Kowalski, Kim Christensen, Julian Verdurmen | Event log, rolled daily with a size cap (app.log) | BSD-3-Clause |

## MQTT

ChargeKeeper can publish its battery, charge and settings surface to an MQTT broker. When enabled it
connects to your broker and announces a single **ChargeKeeper** device with sixty-four entities — battery
level and state, charge power, on-AC, battery health and the raw capacities, the system temperature
and its recommended maximum where a reading is available, the Smart Charge limit
and preset, Keep Awake, lid handling with both of its sleep conditions, the screen brightness, the
screen itself and Camera wake, a button that restarts the computer, the warning thresholds, the
detected network, and the app's own diagnostics — including the latest status line, a button that installs
a newer release, what it last did, what the lid switch
last reported and when, and what its lid-close wait and keep-awake hold are doing now. An availability topic, with a Last-Will, marks the
device offline if the app stops.

Each entity has **its own bare topic carrying a plain value** — no JSON payload and no templates — so
a shell script or a flow engine reads one with no parsing. Thirty-three of them take commands, and a
value the app will not act on is refused with a reason rather than silently clamped.

The entities are announced with the **Home Assistant MQTT Discovery** convention — an openly
published spec that some MQTT consumers follow and others ignore. [Home Assistant](https://www.home-assistant.io/)
itself therefore picks the device up with no YAML, and so does any other consumer implementing the
same convention; one that does not can still subscribe to the state topics directly. Device-based
discovery sets the receiver floor at Home Assistant **2024.11.0**.

It is **off by default** and never touches the network until you both enable it and set a broker
host. Configure it from the tray icon → **Settings…** → **MQTT**: the master switch, the device name
and the publish-group toggles apply immediately, and the broker host, port, transport, encryption,
username, password and discovery prefix commit together behind an **Apply** button, taking effect
only when it is pressed rather than while typing. The password is never logged and never leaves the
machine except to the broker it authenticates to.

### Where the settings live

The broker block lives in **`%AppData%\ChargeKeeper\mqtt.json`**, beside `settings.json` rather than
inside it (tray icon → **Open settings folder**). An installation upgrading from an earlier version
has its broker block moved there automatically, keeping the device id — so every existing entity
carries over with its name, area, labels and automations intact.

```jsonc
{
  "Enabled": true,
  "Host": "homeassistant.local",   // or the broker IP
  "Port": 1883,                    // or null to find the port by trying the broker
  "Username": "your-mqtt-user",
  "Password": "your-mqtt-password", // stored locally, same as any MQTT client
  "TransportMode": "Auto",          // Auto | Tcp | WebSocket
  "EncryptionMode": "Auto",         // Auto (encrypted first, then plain) | On | Off
  "DeviceId": "",                   // empty = derived from the machine name
  "DeviceName": "",                 // empty = "ChargeKeeper (<machine name>)"
  "DiscoveryPrefix": "homeassistant", // the prefix your consumer discovers on
  "Groups": { "app_diagnostics": true } // per-group switches; an absent key takes its own default
}
```

`mqtt-discovery.json` sits beside it. That is a record of what was actually put on the broker, not a
setting: it is what lets an entity removed while the app was closed be cleaned up on the next
connect, and what stops a one-off retirement being replayed on every start.

## Shared components

The **About** window comes from [0z0-shared](https://github.com/0z00z0/0z0-shared)
(`ZeroZero.Brand.WinUI.BrandAboutWindow`, MIT) — the shared components library used across ZeroZero
Software apps, referenced as the package `ZeroZero.Brand.WinUI`. How the integration works:

- The app supplies data only (`BrandAboutOptions` → `AboutInfo`: name, version, description, repo
  URL, external-library credits); the library owns all chrome, layout, and the brand typeface.
- `OnCheckForUpdates` (`Func<Task<bool>>`) plugs the app's own update flow into the window's
  *Check for Updates* button. ChargeKeeper always returns `false` — it downloads the installer on a
  background task and exits itself when ready, so the window never needs to drive the exit
  (`OnBeforeExit` is therefore left unset).
The **MQTT module** comes from the same library — `ZeroZero.Mqtt` for the protocol,
`ZeroZero.Mqtt.Discovery` for the entity and document layer, and `ZeroZero.Mqtt.WinUI` for the
settings panel the MQTT page hosts. Only the last of those is referenced: it brings the other two,
the primitives, the controls, the Win32 numbers and the single-type settings store with it.
ChargeKeeper supplies the topic root, the fifty-seven entity
declarations, the eight publish groups and the copy saying what it publishes; everything else —
the endpoint sweep, the encryption model, the retained document, the eviction ledger and every
protocol sentence in the panel — belongs to the module.

The same library supplies the generic plumbing beneath the application: the Settings info bubbles,
section headers and the network-name prompt, the title-bar painting, message boxes and monitor
metrics, the log sink every shared component writes through, the single-instance lock and the data
folder, the crash handlers and crash-dump registration, the settings change classifier, and the tray
icon's slot size, taskbar theme and icon file writer. The lifecycle package's relaunch after an
unrequested exit is not used; the scheduled watchdog task is what brings a stopped app back.

The **build kit** comes from the same library and is not a `PackageReference` at all: it is an
MSBuild SDK. `global.json` names its version, and `Directory.Build.props`, `Directory.Build.targets`
and `Directory.Packages.props` at the repository root each import one of its files, as
`ChargeKeeper.csproj` imports the WinUI application block. It decides the language settings, the
studio identity, the signing step and every third-party package version, so **no `PackageReference`
in this repository carries a `Version` attribute** — a version there fails the build. A package the
family shares moves in the kit's own pin file; one only ChargeKeeper uses moves in
`Directory.Packages.props` here.

### Resolving the shared library

**Resolution:** packages from GitHub Packages at `https://nuget.pkg.github.com/0z00z0/index.json`,
one pinned version per component. `nuget.config` names the source and maps every `ZeroZero.*` name
to it alone, `global.json` pins the build kit, and `Directory.Packages.props` pins the seven
direct references — the brand component, the MQTT module, the sectioned settings store, the change
classifier, the crash diagnostics, the process lifecycle and the tray basics. Packages that arrive
through those are never declared.

Every version is explicit, so a build here and a build on a runner resolve the same assemblies, a
release rebuilds identically later, and a change published in the shared library cannot reach a
build here until a pin is raised. Raise the pin in the same change that adopts something new.

**The feed authenticates every read**, including of a package whose repository is public. NuGet
takes the credential from the environment variable `NuGetPackageSourceCredentials_zerozero`, whose
value is `Username=<account>;Password=<token>`; nothing carrying a token is written into the
repository. The MSBuild SDK resolver that fetches the build kit reads the same variable, so it has
to be set before the first build as well as before the first restore. Without it the restore stops
at `NU1301` with a 401.

**Notice before a structural change.** 0z0-shared gives notice before renaming or relocating
anything reachable from ChargeKeeper's reference. On notice, build against the proposed shape,
report back what breaks here, and expect the change to land only after that report. Two structural
changes stand proposed and undecided: moving the info bubble control out of `ZeroZero.Brand.WinUI`,
and introducing a layer beneath that assembly. The first reaches further into this repository — the
info bubble sits on several Settings pages, and the current release adds another instance of it — so
it is the one to check use site by use site when notice arrives.

## Credits & acknowledgements

Smart Charge is the hard part: ThinkPad firmware does **not** expose the battery charge threshold
through WMI, so it has to be driven over the Lenovo Power Manager's local-RPC interface — the same
one Lenovo Vantage uses.

- **[LenPwrCtl](https://github.com/alandau/LenPwrCtl)** by **alandau** (MIT) — the Power Manager RPC
  interface in [`native/pwrmgr.idl`](native/pwrmgr.idl) (endpoint, context handles, and the
  `LpcGetChargeThreshold` / `LpcSetChargeThreshold` procedure layout) was **reverse-engineered by
  this project** and is reused here under its MIT licence. This app would not be possible without it.
  Huge thanks. 🙏

The `native/` bridge (`lenpower.c`) is a thin wrapper that exposes two flat exports over that
interface for the managed app to P/Invoke; the interface definition itself is alandau's work.

**Tooling:** the installer is built with **[Inno Setup](https://jrsoftware.org/isinfo.php)** by
Jordan Russell & Martijn Laan (free, with attribution under its licence), and each release also
publishes manifests for **[winget](https://github.com/microsoft/winget-cli)** (Microsoft, MIT).

## Licence

[MIT](LICENSE) © ZeroZero Software ([0z0.xyz](https://0z0.xyz)) — you are free to use, modify,
fork, and redistribute, including commercially, **provided you keep the copyright and licence
notice**. See [LICENSE](LICENSE) for the full text.
