# ChargeKeeper release notes

The one source for what a release changed. The release workflow publishes the section for the tag it
is building as that release's body, and the application ships this same file and shows the running
version's section as its "What's new" report — so the two cannot say different things.

**One sentence per issue**, naming the issue number and what is better for someone using the
application, not what moved in the code. A change carrying no issue collapses into a single closing
line, or is left out. Newest version first; the heading is the version alone, exactly as it appears
in `ChargeKeeper.csproj`.

## 2.23.0

- Home Assistant has a button, App update now, that installs a newer release with nothing asked on the
  computer, also where automatic installing is off; a lid-close wait or a Keep Awake session still
  holds it, and App status shows the outcome (#274).
- The MQTT device name and ID can be edited in place, and a changed name asks whether the ID is to
  change too (#275).
- The Home Assistant button that restarts the computer is now Screen computer restart, in the Screen
  group; its entity ID is unchanged (#273).

## 2.22.0

- Camera wake warns when Windows is set to ask for a code after the screen goes off and can switch
  that lock off, new movement tries again after a failed attempt to turn the screen on, and the default
  sensitivity is 1 %; a stored value is kept, so set 10 % to 1 % once on the Camera page (#269).
- Automatic logon can be switched on under Settings > General; administrators on the computer can
  extract the password (#270).
- Camera wake finds a camera connected or reconnected after the start, without a restart (#271).
- Home Assistant has a button that restarts the computer (#272).

## 2.21.0

- Camera screen control is now Camera wake, with its own dashboard row and Camera page, a sensitivity
  in percent that has to be set again, and a screen that goes off and comes back more reliably (#268).
- Home Assistant can see whether the computer is ready to be woken over the network (#239).

## 2.20.1

- ChargeKeeper no longer stops responding, and Exit closes it again (#267).

## 2.20.0

- Camera screen control turns the screen off when nobody is there and on again at movement in front
  of the camera, with no image stored or sent; Run with screen off keeps programs running meanwhile
  and needs a restart (#265).
- The Smart Standby switch changes the Lenovo setting the service obeys, so it takes effect (#266).
- The axis labels on the App diagnostics graph no longer overlap or lose their units (#264).

## 2.19.2

- Switching Lid delay on from the dashboard, by its switch or a quick pick, shows the same
  notification as in Settings while the temperature ceiling is on.

## 2.19.1

- Switching Lid delay on in Settings with the temperature ceiling on shows a notification with the
  ceiling and the current temperature; it has its own switch on the Notifications page.
- The temperature graph moves to the history window's System display, in its own orange colour on a
  scale of its own, shown or hidden from its legend entry; the battery graph shows power again.

## 2.19.0

- The battery history graph can draw the temperature on its right scale in place of power, and does
  so by itself while Lid delay has a temperature ceiling.

## 2.18.7

- The tray tooltip no longer shows the pre-sleep reading after the computer wakes.

## 2.18.6

- The log records each network reading that matches no profile, with the adapter, MAC address,
  address, subnet and gateway seen, and whether the fallback preset applies.

## 2.18.5

- While a full-by-time charge measures the charge speed, the dashboard says so in place of the time
  to full.

## 2.18.4

- The full-by time list opens at once, directly beneath the field.

## 2.18.3

- A charge to 100 % ends, and the limit returns, as soon as the battery reads 100 %, even where the
  firmware still reports charging; such a charge also refines the full-by-time estimate.
- Switching Smart Charge off during a charge to 100 % or a full-by-time charge leaves it off: the
  limit no longer comes back afterwards.

## 2.18.2

- While the cap is lifted for a charge to 100 %, the dashboard's Smart Charge switch reads on, and
  the preset that comes back afterwards is marked on the dashboard and the Settings page.

## 2.18.1

- The full-by time is a drop-down of every quarter hour that also takes a typed time, and shows
  whether that time falls today or tomorrow.

## 2.18.0

- The dashboard's charge-to-100 % button has an arrow for a time by which the battery is to be full;
  a 10-minute measurement sets when charging starts, and each full charge refines the estimate.

## 2.17.1

- The installer's wizard images use the studio typeface Cascadia Code.

## 2.17.0

- The interface text is drawn in Cascadia Code instead of Cascadia Mono; the letters keep the same
  width, and a few character pairs join into one symbol.
- A package-only release otherwise: the application runs on .NET 11 and the Windows App SDK 2.7.0,
  both carried in the install folder, and the shared studio components move to their latest releases.

## 2.16.9

- The short interface texts read as plain sentences again, with one word for each thing across every
  page; several Settings titles are clearer, such as Keep the computer awake and Use the delay.

## 2.16.8

- Every text in the interface is now a short fragment: Settings titles and descriptions, hover texts,
  dashboard lines and notification texts state the effect in a few words.

## 2.16.7

- No notification appears any more after a wake or a start to say the computer slept early to cool
  down, and the Notifications page no longer has the switch for that cool-down notice; the log still
  records the early sleep.

## 2.16.6

- No notification appears any more when another program keeps the computer awake, and the
  Notifications page no longer has that switch or its hour limit; the dashboard's Power activity
  section still lists what is holding the machine awake.

## 2.16.5

- Expanding a collapsed row on the dashboard shows its quick buttons at once, instead of several
  seconds later.

## 2.16.4

- The dashboard resizes as soon as a row is expanded or collapsed, instead of several seconds later
  with its bottom row cut off.

## 2.16.3

- The machine-held-awake warning no longer repeats after every restart for a hold it has already
  reported, and the log now says what raised each notification and records every sound it played.

## 2.16.2

- Smart Standby on a Lenovo machine can be switched on again when it was off at the last restart,
  instead of being refused until the next one.

## 2.16.1

- With "One line until it matters" on, a dashboard row whose feature is off now takes a single line
  with no frame, instead of keeping its full height.
- The MQTT settings page is now called Remote control and, like the panel it holds, says server
  rather than broker.

## 2.16.0

- Renaming a Smart Charge preset no longer touches the network profiles and the network fallback that
  use it: each preset carries an identifier of its own, given once as the settings are first read.
- A preset that cannot be applied says why — none chosen, deleted, not valid or refused by the
  device — instead of always blaming the device, and the message no longer names a Lenovo driver.
- The last Smart Charge preset can no longer be deleted, and a settings file without the preset list
  gives the two built-in presets instead of none.
- Editing or deleting a preset no longer pauses the Settings window while the battery is read, and
  picking a battery target on the dashboard is recorded in the log with what caused it.

## 2.15.3

- The MQTT settings page no longer closes the application when one of its texts cannot be filled in.

## 2.15.2

- Opening Settings no longer closes the application on a machine that once ran 1.47 or earlier:
  Setup removes the outdated text files those versions left behind.

## 2.15.1

- While connected, the Broker line on the MQTT settings page shows the port, transport and
  encryption in use rather than Automatic, with a small magnifier behind each value that was
  detected rather than set.

## 2.15.0

- An update no longer installs while a Keep Awake session or a lid-close wait is running, whether it
  installs by itself or from the update window, which then says which of the two is in the way.
- With installing automatically switched off, a new release is announced in the tray menu without
  being downloaded in the background.
- The Presets list on the Smart Charge page marks the preset a network profile has just applied,
  rather than the one in use before it.

## 2.14.0

- Every entity published to Home Assistant carries a one-sentence help text, readable as its
  description attribute in the entity's detail dialog; the discovery document is republished once
  with the texts.

## 2.13.1

- Started at sign-in before the taskbar is ready, the application now waits for it and places its
  tray icon; a start that still cannot place the icon ends, and the watchdog task starts it again,
  rather than running on with no icon and no battery watch.

## 2.13.0

- The dashboard graph switch now reads "Show graph in dashboard"; a graph hidden before shows again
  until the switch is turned off once.
- The Power activity section is hidden until it is switched on in Settings, under Appearance.

## 2.12.0

- The dashboard's Power activity section can be hidden from Settings, under Appearance.

## 2.11.0

- Arriving at a network one of the network profiles matches now writes one line to the log, above
  everything the arrival sets off, naming the profile and listing its Smart Charge preset, its
  keep-awake and each script bound to joining it — or saying that nothing is configured for it.

## 2.10.1

- Corrects two test counts the focus-session removal left stale; no behaviour change.

## 2.10.0

- The focus session has moved to its own application, FocusDesk, and is no longer part of
  ChargeKeeper: its Settings page, its dashboard row, its tray menu line and badge, and its eight
  Home Assistant entities are gone.

## 2.9.3

- A harmless error that could appear in the log on exit is fixed.

## 2.9.2

- Upgrade code kept only for versions from before mid-September 2026 was removed (#216).

## 2.9.1

- The studio library's MQTT, brand, settings, diagnostics, tray and update components were raised
  to their latest releases; a stalled MQTT connect is now bounded and the reconnect loop keeps
  running through a settings change.

## 2.9.0

- Pressing "Charge to 100 % once" again while a lift is already running changes nothing, instead of
  losing the charge limits the lift was due to put back.
- A script's body is written where only an elevated process can change it before it runs, and a
  script that starts a program which keeps running no longer holds its own run open.
- Several timing edge cases in script triggers, keep-awake, network detection, the Smart Charge
  mode buttons and the preset sliders were fixed, and code kept only for upgrading from the product's
  pre-rename version was removed.

## 2.8.0

- When the MQTT connection fails after the broker's certificate was accepted, for example because a
  proxy refused the connection, the log now names that failure instead of reporting an untrusted
  certificate.
- An update found in the background no longer stops later checks: a newer release that appears
  before the first is installed takes its place in the tray menu. The studio library's Home
  Assistant and update components were raised to their latest releases.

## 2.7.0

- ChargeKeeper now decides for itself when an automatic update may go in, and says why when it
  will not: never during a focus session, never while it is waiting to put the machine to sleep
  after the lid closes, and never while "Install updates automatically" is off. Each refusal is one
  line in the log naming the reason. A locked screen now counts as the computer being free, as well
  as ten minutes with nobody touching it. The background check, the "Update available" line in the
  tray menu and the automatic install now all come from the studio library's own update component
  rather than a copy of it kept here (#224).
- Changing how often ChargeKeeper checks for updates restarts the background check, which then
  runs 30 seconds later (#224).
- The About card on the Settings page draws its own rounded frame, and loses the grey fill behind
  it. The studio library components were raised to their latest releases: the About card, tray,
  Home Assistant and update components (#224).

## 2.6.1

- The battery gauge no longer washes out to a dull khaki around 45-55 % on battery, or to a near-grey
  around 80-85 % — both were the colour blend cutting through a low-saturation patch between two
  anchor colours that sit far apart in hue. It now sweeps around the hue circle instead, so the
  colour stays as rich as its neighbours the whole way across.

## 2.6.0

- The tray menu's right-click groups are reordered, and a new "Show percentage icon" checkbox turns
  the second, display-only tray icon on or off directly from the menu, without opening Settings.

## 2.5.1

- Keep Awake's own log now says when its expiry timer arms and when it fires, closing a blind spot
  that could leave a hold outlasting its own length with no line explaining why.

## 2.5.0

- Every line in the log that records something being changed now says what caused it, naming the
  thing rather than its kind: which network profile was joined, which Home Assistant entity a
  command arrived on, which Settings page or dashboard control was used. A charge threshold being
  written and a preset being applied used to be two accurate lines that left no way of telling a
  network rule had matched (#253).
- Scripts no longer run on every edge while a charger flaps on and off. The first event runs, the
  ones arriving inside a settling window are ignored, and once things are quiet the state the
  machine is actually in is what runs — so the charger ending up out no longer leaves the script
  for it being in as the last thing that ran. The window is on the Scripts page, ten seconds by
  default, and each step of it is one short line in the log (#254).

## 2.4.2

- The Check for updates button no longer crashes the application when a background check finishes
  while an About window or the Settings window is open. The button now always paints itself from
  the thread that owns it.

## 2.4.1

- The focus session's screen cover no longer closes. Alt+F4, the task view's close and an ordinary
  End task all leave it standing, and a cover that does go is put back within a second. Exiting
  ChargeKeeper from the tray still takes it down while the session keeps running (#251).
- A focus session can now block the mouse and keyboard as well, as a fourth lever that is off unless
  it is switched on. While it holds the machine answers nothing, and Ctrl+Alt+Delete is the way out;
  the block lifts by itself if ChargeKeeper stops answering (#252).

## 2.4.0

- Allowing a program through a focus session no longer means hunting through folders: the Focus
  page opens a list of what is open right now and what the Start menu holds, narrowed by typing,
  with what is open at the top and marked. Choosing a file by hand is still there for a program in
  neither. Store apps are left out of the list and the window says why, because a firewall rule
  cannot name one by its file (#250).

## 2.3.2

- The installer's title-bar and file icon no longer shows a dark square in a light window, and the
  small battery image on each wizard page reads clearly instead of faintly.

## 2.3.1

- "Charge to 100 % once" now means once: the charge limit comes back as soon as that charge is
  over — at full, or the moment the charger is taken out — instead of staying off until some later
  charge happens to finish while plugged in. The lift survives a restart and a crash, and one armed
  while unplugged still waits for its charger (#249).
- While the lift is in force the dashboard and the tray menu now say so and say that the limit
  comes back, and Home Assistant shows Smart Charge as still on with its own thresholds rather than
  as switched off (#249).

## 2.3.0

- A focus session that blocks the network can now keep chosen programs reachable: the Settings
  Focus page has a list of programs, each picked as a file, and everything not on it is still
  blocked. An empty list blocks everything but Home Assistant, exactly as before (#247).
- The Settings Focus page now shows the last few finished sessions — when each ran, how long for,
  which levers it used and whether it ran to time or was ended early (#248).

## 2.2.2

- Every hover text and every description in the Settings window and on the dashboard is now short
  enough to read at a glance — the focus row's two-paragraph bubble most of all — and a test keeps
  them that way (#246).
- The focus row no longer claims the three levers a session uses are chosen in Home Assistant; the
  Settings Focus page has carried a switch for each of them since 2.1.1 (#246).

## 2.2.1

- Help text throughout the Settings window and the dashboard is shorter and more direct, and the
  Focus page's "If you are stuck" section is now a short list of the four ways to get a session's
  levers back to normal.

## 2.2.0

- The General page in Settings now decides how often ChargeKeeper looks for a new version — every
  hour, every day, or only when it starts — and can install one without asking. An automatic
  install waits until nobody has touched the computer for ten minutes and neither a focus session
  nor a lid-close wait is running, then downloads and runs Setup with nothing on screen.

## 2.1.1

- The focus start box now opens sized to what it shows, instead of stretching most of the way down
  the screen with empty space below the buttons. The Focus page in Settings can now switch each of
  the three levers directly — blocking the network, dimming the screen, covering it — the same
  switches Home Assistant already had, and each is locked while a session is running.

## 2.1.0

The update now has a window of its own, in the application's own style, instead of the grey Windows
message boxes.

- #245 Checking for an update, reading what a release changed, downloading it and being told why one
  was refused all happen in a single window drawn in ChargeKeeper's own style, with the release
  notes in a panel that scrolls and a download that shows a bar, a byte count and a button that
  stops it — a stopped download leaves nothing behind. Popup windows that close themselves when
  clicked away no longer close under it, so the About window stays put while its own update runs.

## 2.0.1

A focus session can now take the screen away outright, and one can be started from the dashboard
without reaching for Home Assistant.

- #244 A focus session has a third lever: covering every attached display with a black window that
  cannot be clicked or keyed away. Dimming to the panel's floor still left enough glow to read by;
  this does not. The keyboard and mouse keep working throughout, and touching the machine shows
  for a few seconds that a session is running, with the battery ring counting the time down. The
  dashboard gains a focus row showing what a session is doing and how long it has left, with a
  Start button — switched on from the Settings focus page — that opens a box setting the length.
  Nothing on the machine ends a session: that is still Home Assistant's, after the five-minute
  wait and the second request.

## 2.0.0

ChargeKeeper now reaches beyond the battery: a focus session can block the network and dim the
screen for a chosen stretch of time, armed and timed from Home Assistant, and the screen's own
brightness can be read and set from there too.

- #241 A focus session can now be armed from Home Assistant for a chosen number of minutes, with
  two independent levers: blocking every network connection but the MQTT broker, and dimming the
  screen to nothing. Nothing on the machine itself can end one early — only Home Assistant's
  staged cancel, or the timer running out, can — and the tray icon and menu show that one is
  running.
- #242 The screen's brightness can now be read and set from Home Assistant, with a button that
  puts it back to what it was. A machine whose display does not support this says so on its
  Settings page instead of showing controls that would do nothing.
- #243 A network profile no longer offers a Windows power plan to switch to. The setting gave
  nothing on a machine exposing only one plan, so it and its restore-on-exit are gone; the battery
  sleep park it shared none of its code with is untouched.

## 1.61.0

- #237 A network profile can now switch the Windows power plan as well as the charge preset: pick a
  plan on the profile's row, and it is applied when that network is the one in use and the previous
  plan put back once no profile asks for one — including after a run that ended without getting the
  chance. The list offered is whatever plans Windows exposes on the machine, which on many Windows 11
  installations is Balanced alone.
- #233 The dashboard now lists what is asking Windows to stay awake, with ChargeKeeper's own holds
  named as its own, and a new notification says so once another program has held the machine awake
  without a break for longer than a chosen number of hours — four by default. The list is taken every
  few minutes rather than live, and says when it was read.
- #235 Why the machine woke is now written to the log at every resume and shown on the dashboard, in
  Windows' own words. No administrator rights are involved.
- #236 The battery history window now shows what each of the last few sleeps cost: how long the
  machine was in standby, how much battery it used, how much of the time it spent running rather
  than in low power, and why it woke. Which programs kept it up is not among the figures.
- #231 The tray can now draw the hours left instead of the percentage, as a fourth choice beside the
  three digit styles. A machine with no usable estimate draws "?", and ten hours or more draws "9+".
- #240 Accepting an update again shows a small window while the installer downloads, with the file
  being fetched and a bar — a moving one where the size is not stated — and it says when the file is
  being checked rather than leaving a finished bar standing still.

## 1.60.0

- #226 The What's new window now opens tall enough to show the whole report, with no scroll bar;
  before, it opened at its smallest height with the text cut off.
- #232 Checking for and installing an update now runs on the studio's shared update components.
  Nothing changes in use: the same button, the same wording on it, the same offer to install, and
  the same rule about which check may interrupt with a dialog and which may not.

## 1.59.1

- #225 The About window now opens tall enough to show the whole card and Check for updates under
  it, with no scroll bar; before, it opened at its smallest height with the button cut off.

## 1.59.0

- #223 ChargeKeeper now takes its generic building blocks — the Settings info bubbles and section
  headers, the network-name prompt, the title bar, message boxes, crash logging, the tray icon's
  size and file format, and the MQTT module — from the studio's shared library; nothing changes in
  use, and an error in background work that nothing waited for is now written to the log instead of
  passing unrecorded.

## 1.58.4

- #212 A script bound to the lid now runs on every lid change, whether or not Lid delay is
  switched on.
- #214 The battery temperature reading appears as soon as it is available, rather than only
  after the first 20-second history update.
- #170 On battery, a lid-close wait now runs its full length: while it runs, ChargeKeeper sets the
  Windows battery sleep timeout to Never and puts the previous value back when the wait ends, or at
  the next start if the app was stopped first. Before, Windows slept the computer about fifteen
  minutes after the lid closed, whatever the delay said.
- #217 There is one log, app.log: the power, lid and sleep lines sit in it in time order with
  everything else, and power.log is no longer written.
- #218 With no network, MQTT no longer fills the log with an error for every entity: losing the
  broker and getting it back are one line each, and the current state is sent again on reconnect.
- #219 A script that fails with a PowerShell error is now said to have failed, with the error in
  plain words, and raises the script-failed notification; a run that worked says so.
- #220 The log records how long the dashboard took to open after a tray click, and whether its
  window was newly built or reused.
- #221 Settings help text is shorter throughout, stating what a setting does rather than why.
- #222 Run now on the Scripts page now always runs the script as currently typed, rather than
  sometimes running the last saved version of an edit made just before the click.

## 1.58.3

- #208 The dashboard's Lid delay status line, with both the delay and battery-level conditions on,
  no longer wraps raggedly or gets cut short — each part of the sentence has its own line.
- #209 The About window opens tall enough to show Check for updates under the card without
  scrolling, and the Check for updates button on the Settings About page now sits centred under the
  card instead of flush left.
- #210 The battery temperature reading on the Settings sleep card and the lid-close ceiling no
  longer waits for the reading to vary before trusting it, so a genuinely steady reading is no
  longer withheld for minutes at a time.
- #211 The About card's text is larger — the whole card is about a fifth bigger — and the frameless
  About window is wider to show it without scrolling (brand component 0.9.2).

## 1.58.2

- #206 Clicking anywhere inside a dashboard feature box — its title, its description or its
  collapsed row — no longer switches it on or off. Only the switch does that, and only the chevron
  expands or collapses the box.
- #207 The Smart Charge preset buttons and "Charge to 100 % once" now match the look of the rest of
  the dashboard's buttons, and mark the preset in use the same way the Lid delay chips mark a
  selected one.

## 1.58.1

- #205 The "Sleep if the computer reaches a temperature" card, and the temperature ceiling on a lid
  close, now go by whether a trustworthy reading has ever arrived since ChargeKeeper started, rather
  than the reading of the moment. Under steady load the card no longer disables itself, with the
  wrong explanation, for minutes at a time, and a lid closed during such a stretch still gets its
  temperature ceiling.

## 1.58.0

- #204 The About window and the Settings About page share one layout: Check for updates sits on its
  own under the About card on both, and says what it found on the button itself — Checking, then Up
  to date, or Update to the version available, which opens the update dialog when selected — while a
  failed check still explains itself in a dialog. It also checks by itself each time the About window
  is shown or the Settings window is opened, showing the result on the button only, and two windows
  open at once share one check.
- #192 What's new is a button inside the About card, beside Website and Donate, on both the About
  window and the Settings About page, and opens ChargeKeeper's own report; the separate button below
  the card is gone, and the card's buttons now take their natural widths and wrap when there is not
  room for them in one row (brand component 0.9.1).
- #180 The studio typeface now reaches an installed copy. The 1.52.0 entry for #180 said the About box
  shows its text in the studio typeface; that held only for a copy built from source, and an installed
  copy fell back to a system font until this release, which also refuses to build an installer that
  lacks the font file.
- #194 The Percentage digit style setting is available whenever the tray draws digits: with the
  Numeric % icon style, or with the second percentage icon switched on.
- #195 The Clock cells digit style is now called Staggered.
- #196 The digit style can be chosen from the tray's right-click menu: from the main icon while it
  draws Numeric %, and from the second percentage icon's own menu.
- #197 What's new is no longer in the tray's right-click menu; it stays on the About window and the
  Settings About page.
- #198 A dashboard graph that is hidden is no longer built or drawn, and the pop-out graph draws only
  the graph on display.
- #199 Hovering the dashboard, the pop-out graph or the About window no longer shows a tooltip reading
  Esc.
- #200 The About window opens without a title bar and closes when it loses focus or Escape is pressed,
  as the pop-out graph does.
- #201 The dashboard's REMAINING line no longer starts with a tilde, and is hidden while there is
  nothing to estimate instead of showing a dash.
- #202 The battery graph legend says Level rather than SoC, Level, Limit and Power each explain their
  line on hover, and the dashboard's other hover texts are reworded.
- #203 The Notifications page has a switch for each of the eight notifications and one sound for all
  of them: silent by default, the Windows sound, or one of three sounds that ship with ChargeKeeper and
  stay quiet while Windows is holding notifications back.

## 1.57.0

- #193 The Numeric % tray icon can be drawn in three digit styles, chosen on the Appearance page
  beside the tray icon style: the one it has always had, a heavier face that runs past all four
  edges, and one after a smart clock's display, where each digit is cut by its own cell with a seam
  between them and the cells sit at slightly different heights. All three now draw 100 as tall as
  any other reading, in a condensed face, instead of shrinking it to fit.
- This release also carries everything listed under 1.54.0 (#168, #169), 1.55.0 (#144, #143, #167,
  #191) and 1.56.0 (#165, #166) below, since those versions were never published.

## 1.56.0

- #165 Measuring itself now costs ChargeKeeper almost nothing: the once-a-second reading of memory
  and handles no longer takes a snapshot of every process on the computer, which on this machine had
  grown to 12.5 ms and a large share of what the application itself was using, and is now under four
  microseconds. Thread count is the one figure with no cheap route, so it is re-read once a minute
  and the last count stands in between, and the history file gains how much the application has read
  from and written to disk.
- #166 The performance graph draws the processor line's two-minute average as a dashed line beside
  it. Windows accounts processor time in steps of 15.625 ms, so at the faster sampling rates a single
  sample is either nothing or a spike many times what ChargeKeeper costs; the average is the line to
  read for the real figure.

## 1.55.0

- #144 Every saved list on the Settings pages now works the same way: network profiles gain the
  Activate button and the in-use marking the other lists had, the profile matching the network this
  computer is on is the one marked, and a list stops marking anything once its own feature is
  switched off while keeping the choice for when it is switched back on.
- #143 Switching network profiles off releases the keep-awake hold a profile was keeping, whichever
  way it was switched — the Settings page or Home Assistant — and a "keep awake here" tick that
  cannot act while profiles are off now says so on its row, with the switch that decides it repeated
  on the Keep Awake page.
- #167 Switching network profiles on applies the profile for the network this computer is already on
  straight away, instead of leaving it until the next dock, roam or restart.
- #191 A script can run when this computer joins or leaves a named network profile: the script stays
  with its profile through a rename, a brief drop in the network while docking runs nothing, and
  starting the application runs nothing at all.

## 1.54.0

- #168 Connecting a charger while the lid is shut and a battery target is waiting no longer puts the
  computer to sleep: the target pauses, the computer stays awake while it charges, and the countdown
  towards the target carries on once the charger is removed, whether or not a keep-awake session is
  running.
- #169 Closing the lid on a computer that is already charging, with a battery target set, holds it
  awake while it charges instead of sleeping it at once, and the countdown starts when the charger is
  removed; the "Switch off when a charger is connected" setting and its Home Assistant switch are gone,
  since a charger no longer ends a wait.

## 1.53.0

- #187 Logs and history files sit in their own Logs and History folders inside the data folder, so
  settings are what is found at the top; files an earlier version left there move into place by
  themselves at the next start, and one that cannot be moved stays where it is rather than being lost.
- #188 The Settings window no longer grows towards the full height of the display: the first time it
  opens it fits the tallest page, up to four fifths of the screen, and after that it opens at the size
  it was left at.
- #189 The App diagnostics page drops the performance log's own Show in Explorer button, since the Logs
  card already opens that file and now says how long it is kept, and the settings-file text sits above
  its buttons instead of being squeezed beside them.
- #190 The Settings pages run General, Appearance, Smart Charge, Keep Awake, Lid delay, Notifications,
  Scripts, MQTT, App diagnostics, About, and Appearance gathers the tray icon style, the main-tray
  option and the downtime gap threshold from General under Tray, Dashboard and Graph headings.
- #185 The Off word beside a folded dashboard card's title sits on the title's line rather than above
  it.
- #77 A build made on a developer's own machine is signed without asking a timestamp server, so it no
  longer fails when that server cannot be reached; published installers are still signed with a
  timestamp.

## 1.52.0

- #186 A script of more than one line opens with all of its lines in the box instead of only the
  first, so reopening the Settings window no longer hides the rest of a script — or loses them the
  next time that script is edited.
- #180 The About box shows its text in the studio typeface rather than falling back to a system
  font, closes on its own when it loses focus, and opens tall enough to reach the list of libraries
  without scrolling.

## 1.51.0

- #183 The duration buttons on Keep Awake, and the delay and battery rows on Lid delay, are drawn
  again and stay drawn: once "One line until it matters" had folded a card away, those rows stayed
  missing for the rest of the session even after the feature was switched back on and after the
  setting itself was turned off again — and they now carry the same look as the range buttons above
  the history graph, as every row of quick buttons in the application does.
- #184 The screen-hold chip in the Keep Awake line sits on the line rather than riding above it, and
  takes an outline and a pointer-over highlight so it reads as something to press instead of as a
  label.
- #181 A new Appearance setting leaves the history graph out of the dashboard popup and puts a single
  button in its place that opens the larger graph window; the feature cards below keep the spacing
  they already have.
- #182 The Scripts page shows a script as plain text only: the coloured reading beneath the editing
  box is gone, and the component that drew it leaves the installation with it.

## 1.50.0

- #178 A Scripts page runs a named PowerShell script when the charger goes in or comes out, or when
  the lid closes or opens — one script per event and direction, typed into a plain box with a
  coloured reading of it beneath, tried straight away with Run now, held to one run at a time and a
  60-second limit so a stuck script cannot pile up, with everything it prints kept in the application
  log and one notification the first time it fails rather than one every time; the page states that a
  lid script only runs while Lid delay is switched on, and that a script — and any program it starts
  — runs with administrator rights.

## 1.49.0

- The Windows interface components carried inside the installation move up two releases, so the
  application's windows, controls and text rendering take the fixes made across that span, and
  nothing has to be added to the machine for it.

## 1.48.0

- #176 Settings are held in the shared library's sectioned settings store. A change that cannot be
  written to disk says so, rather than looking saved and being gone at the next start; an existing
  settings file is read and kept exactly as it stands, with every value carried across; and a file
  that will not parse, or that a build reading more than this one wrote, is refused rather than
  quietly replaced by defaults.

## 1.47.1

- Building the installer here now stops when the application or the installer cannot be signed with
  a timestamp, rather than packing a file whose signature stops verifying the day the certificate
  expires.

## 1.47.0

- The shared components move to their current release: a fault that could end the application while
  a setting was being changed, or as it exits, is closed, and a build made here can no longer sign
  the application or its installer without a timestamp, which would otherwise leave the signature
  unverifiable the day the certificate expires.

## 1.46.0

- #172 The Keep Awake page now says, in the same words as the Lid delay page, that a running session
  stops a lid close from sleeping the computer.
- #174 The Keep Awake page now also says when Windows will sleep the computer once a session ends and
  nothing else is holding it awake: after a stated period of no use, on mains or on battery, given as
  a floor rather than a countdown, since another application's own hold can push the moment out.
- #173 A lid-close sleep held back by a running keep-awake session is no longer lost. It is served the
  moment the session ends, if the lid is still shut, instead of leaving the computer awake with the
  lid closed until Windows' own idle timeout — five hours on mains, measured on one machine.
- #170 On a computer that sleeps by Modern Standby, the Lid delay page now says that Windows can enter
  standby on its own idle rules while a wait runs. This states the gap rather than closing it: such a
  machine can still fall asleep mid-wait, and the issue stays open.
- #175 The log now records what the lid switch actually reported and how long since the keyboard or
  mouse was last touched, so a lid close logged while someone is plainly still typing can be told
  apart from a real one. Two new Home Assistant readings show the last such event and when it arrived,
  joining five more that report what the application itself is doing: what last changed and when,
  what the lid-close wait is currently on, and countdowns for the lid sleep and the keep-awake hold,
  the two countdowns sorted into the main Sensors section alongside the battery readings. Battery
  state, battery health and battery power state are now closed lists of words rather than free text,
  and the network-profile reading says "No profile matched" instead of a word that also meant no
  reading had arrived.

## 1.45.0

- #170 The power log now says what a lid-close wait actually did. It records whether the computer
  slept while the wait was running and for how long, so a wait that was interrupted can no longer
  look like one that held; what kind of sleep the computer does at all; whether Windows accepted the
  request to stay awake, for both the lid delay and Keep Awake; and which conditions the wait armed
  with, saying an unset condition as plainly as a set one. Nothing behaves differently — this is
  what the log says, so the fault it exposes can be measured rather than guessed at.

## 1.44.0

- #168 A lid-close wait armed only on a battery target no longer suspends the computer the moment
  a charger is connected. A new "Switch off when a charger is connected" setting, on by default,
  ends the wait instead, and a notification confirms the computer stayed awake because the target
  can no longer be reached.

## 1.43.0

- #140 The Lid delay badge on the dashboard now names the lock-at-close setting, and its
  explanation covers the battery target as well as the timer.
- #134 The tray menu's Settings submenu now picks the icon style directly, with the active style
  marked, instead of requiring a trip to the Settings window.
- #139 The installer's "still running" page now offers Retry alongside Cancel, so closing the
  application from its notification-area icon does not mean starting the install over.
- #149 Choosing Update from the tray menu now installs without the setup wizard appearing, and a
  failed update is reported at the next start instead of passing silently.
- #159 A Smart Charge threshold write now records its outcome in the log, so a preset that does
  not take effect can be diagnosed.
- #152 The first strings move to a translatable resource file, a pilot covering one window.
- #161 "Check for updates" is now on the About page as well as the tray menu.

## 1.42.1

- #163 Appearance now holds every visual setting — the tray percentage icon and the three history-
  graph controls join it from General. App diagnostics gains "Open settings file" and an "Open log"
  menu (app.log, power.log, performance-history.csv) alongside the settings-folder actions moved
  there from General, so a config or log file is one click away instead of a trip to the file
  system.

## 1.41.0

- #160 The settings file now spells its section names the same way as everything inside them, so
  reading it means one convention instead of two. A settings file written by 1.28.0 or later is
  not carried across: the first start on this version comes up on defaults and keeps the previous
  file beside it as `settings.json.pre-grouping-backup-<date>`, to copy values back from by hand.

## 1.40.0

- #153 The power log now records every change to the lid-close delay length, from whichever surface
  made it, so the wait that is armed can be checked against the one that was configured.
- #154 A computer started with its lid already shut hands the lid-close action back to Windows until
  the lid next opens, instead of leaving the lid parked on "do nothing" with nothing serving it.
- #155 The lid-close battery target now says in the power log whether it armed and, where it did
  not, why — including the case where no battery reading has reached it at all.
- #157 A new "Sleep if the computer reaches a temperature" setting ends a lid-close wait early and
  sleeps the computer when it gets hot with the lid shut, which is what a laptop carried in a bag
  needs; the temperature is recorded alongside the battery history, and what happened is said at the
  next wake. Off by default, and unavailable on a computer that exposes no trustworthy reading.
- #158 The dashboard opens immediately rather than waiting on a reading from the vendor interface.

## 1.39.0

- #132 The third tray icon style is now called "Battery fill", which says what appears in the
  notification area rather than where the drawing came from.
- #133 The start and stop marks on the arc gauge reach past the ring, so the charge limit can be
  read at a glance in the notification area instead of disappearing into the ring at tray size.
- #135 Each tray icon now has an identity of its own, so the position chosen for it on the taskbar
  survives the application moving to another folder.
- #136 A new "Also show percentage" setting adds a second tray icon carrying the charge level as a
  number, and the number now fills the icon instead of sitting inside a margin.
- #137 A new "Show icons in main tray (experimental)" setting asks Windows to keep the icons on the
  taskbar rather than behind the overflow chevron, and puts things back as they were when switched
  off.
- #138 A "What's new" report shows after an update and stays reachable from the tray menu and the
  About page.

## 1.38.0

- The shared studio library moves to 0.7.0: the build now pins every package version in one place,
  and three tray colours plus the full/idle status glyph take their values from the studio palette
  rather than from hand-typed copies. The idle glyph changes colour slightly as a result.

## 1.37.1

- Earlier releases are described in their own entries on the releases page.
