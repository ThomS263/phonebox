# Roadmap

What is planned or waiting, in one place. Issues are closed once they have an answer, so this file is where the
open work lives; each item links the issue or pull request it came from. Closed issues stay readable, and the
people who proposed or prototyped something are credited in the [changelog](../CHANGELOG.md) when it ships.

## Being built in-house

- **Change one widget option without a rebuild** ([#1931](https://github.com/ersinkoc/phonebox/issues/1931)), with the panel refactor: a loopback-only `PUT /api/widget/{pageId}/{widgetId}/option` with `{ key, value, version }`, an allowlist of option keys per widget type in `widgets.json`, the value checked against the option's type and limits, 409 on a stale version and 4xx (nothing written) on an unknown page, widget or key; on the panel the layout key leaves out option values of widgets that can repaint themselves, which get an options-changed call instead of a full rebuild.
- **Integration guide and consolidation of split families** ([docs/INTEGRATION-GUIDE.md](INTEGRATION-GUIDE.md)): the guide
  says where a new feature goes; its section 3 lists the families that are split today (quotas and AI sessions, Now
  playing and its queue and playlist widgets per vendor, the 25 Control Deck lists that are one list with a kind, OBS
  and Discord across categories, metrics and batteries, printers, code hosts, clocks and timers) with a target for
  each. Consolidate one family at a time, with a migration of saved layouts, after the Settings redesign stages that
  carry the catalog `needs` and `group` fields.
- **Camera tap to enlarge, review notes** ([#1631](https://github.com/ersinkoc/phonebox/pull/1631)): keep the page-switch
  countdown above the enlarged camera (or hold queued switches until it closes); restore it when a config change
  doesn't rebuild the layout (an FPS change leaves the other cameras paused); Enter/Space to enlarge with focus
  returned; GUIDE.md: the PC stops pulling about ten seconds after the last request from any device.
- **Phone queue, review notes** ([#1640](https://github.com/ersinkoc/phonebox/pull/1640)): keep keyboard focus on a
  track when the queue is redrawn; scroll to the playing track once the widget has layout; read only while its page is
  really shown (not on ticks for another page, nor while idle or at night); publish the song and its queue as one
  snapshot; and tie a tap to the session that drew the row, so a switch between apps can't play the wrong track.
- **Safe graphics mode, review notes** ([#1674](https://github.com/ersinkoc/phonebox/pull/1674)): keep keyboard focus after a graphics choice in the overview; keep the mode-change notice within the Toast length limit; handle a choice cutoff that lies ahead of the phone's clock. Not yet confirmed on the phone that crashed: whether the software layer keeps the WebView's GPU thread off the failing `glCopyTexSubImage2D` path (2D canvas widgets may still reach it).
- **Choosing the phone, review notes** ([#1675](https://github.com/ersinkoc/phonebox/pull/1675)): reject name results that belong to an earlier connection; keep the hardware serial separate from display-text cleanup; do not use a queued reconnect's old state as current presence; keep the full alias list for the Ignore action; wait for Settings initialization before `loadInfo` in the spec; invalidate cached names when the adb transport changes; refresh the displayed app version when phone data changes.
- **Plugins, stage 2 (Settings screen), more review notes** ([#1669](https://github.com/ersinkoc/phonebox/pull/1669)): report a failed follow-up scan without hiding a committed install or removal; Remove must not delete a different plugin version installed under the same id; the startup list must not replace a newer Rescan result; run catalog refreshes requested during startup; show which read permissions an update removes; capture the widget cleanup choice when Remove is confirmed; Save must not restore widgets that Remove just cleaned up; re-read `scope.Versions` after the competing save in the test; report the config write that can follow a failed removal; keep a plugin off after a failed automatic switch-off; a plugin change made during startup can make the next Save fail; do not replace another dialog when an upload completes; do not offer a retry that cannot finish the update.
- **Plugins, stage 2 (Settings screen), review notes** ([#1669](https://github.com/ersinkoc/phonebox/pull/1669)): refresh the widget catalog even when the plugin inventory reload fails; a separate key namespace for folders that are not valid plugin ids; an older catalog response must not restore widgets of a plugin that was just switched off; keep pending plugin actions bound to the dialog that started them; count and remove plugin cards inside legacy Stack values too; keep the selection by identity when widgets are removed; refresh the plugin state after a partly failed removal; and check locale entries in the plugins spec before the translator's fallback applies.
- **Plugin system, stage 1, review notes** ([#1651](https://github.com/ersinkoc/phonebox/pull/1651),
  [#1655](https://github.com/ersinkoc/phonebox/pull/1655)): design: say whether `push` callbacks get the full snapshot
  or one message at a time, and include text selections in the exfiltration warning; store: charge the expanded output,
  not the whole source text, against the size cap; keep a plugin's disabled state when saving its approval fails; count
  repaired invalid folders as new plugin slots; refuse an unreadable stored config before preserving approvals.
- **Chrome artwork on a Mac, review notes** ([#1660](https://github.com/ersinkoc/phonebox/pull/1660)): two Chrome videos
  with the same title, artist and album and no timestamp are taken for one item (the position and cover carry over);
  keep the cover when the artist or album is briefly missing.
- **Browser panel, review notes** ([#1656](https://github.com/ersinkoc/phonebox/pull/1656)): persist a new pairing before reporting success; a revoke reports success only after a durable removal; declare both browser settings in the three platform defaults; keep valid query-token webhooks working when a browser cookie is present; two quick Add browser clicks can show a pairing code the agent no longer accepts; run the displaced dialog's cleanup before replacing it; keep pairing keystrokes out of the AOD handler; normalize malformed host-list JSON before loading the config; keep browser streams out of phone-presence updates; reject stale browser-list responses before rendering; restore Revoke after a failed request; and a test for a missing Origin on a write. Left out on purpose for now: approval prompts in a browser stay phone-only, listening to the computer's sound is blocked for browsers, the 24 translated READMEs are not updated, and the device volume commands (`POST /api/controls/command/device`, the same access the phone has) are not yet behind a widget permission for browsers.
- **Browser panel, later review notes** ([#1656](https://github.com/ersinkoc/phonebox/pull/1656)): gate browser playback
  commands (`POST /api/media/playpause`) by a widget permission, as the device volume note above; signal open streams when
  a 33rd pairing evicts the least recently seen browser and when the **Browser panel** switch is turned off; in the
  pairing dialog check the expiry apart from the list request, stop polling at expiry and never overlap list requests.
- **Windows lock and sleep, review notes** ([#1657](https://github.com/ersinkoc/phonebox/pull/1657)): the
  keyguard-refusal fixture should make argument five the one under test; return whether the connecting phone was
  actually handled; phones that already slept stay asleep after unlock; initialize the current Windows lock state
  before accepting phone connections; send the initial lock value after each WebView load; refresh the lock flag from
  native standby probes.
- **Minor review notes left from the 2026-12-11 batches:** USB: no writes after the device map fails to load, and
  the phone-side `/api/mail` exposure checked again ([#1615](https://github.com/ersinkoc/phonebox/pull/1615)); Linux notifications: the five-second stop limit while
  the queue is being processed; Custom HTML swipe with a non-scrollable `pan-x` element; Mail: refused passwords stay
  blocked when the interval changes; Cline: the plan retry deadline per account and no reading kept across an
  account change ([#1614](https://github.com/ersinkoc/phonebox/pull/1614)); adb: a failed `adb devices` check doesn't count as fresh, and an NVIDIA adapter that
  appears while the panel is idle ends the wait ([#1625](https://github.com/ersinkoc/phonebox/pull/1625)); the plane radar row names the fallback Overpass servers
  ([#1626](https://github.com/ersinkoc/phonebox/pull/1626)); the Bambu camera's certificate is not pinned for the RTSP stream ([#1619](https://github.com/ersinkoc/phonebox/pull/1619)).
- **Small follow-ups from the 2026-12-14 reviews:** the rule sentence (#1680) must substitute placeholders in one pass so user text such as `{then}` is never re-substituted, keep a rule's configured wait for an *always* rule, describe the engine's effective hold (at least 4 s for battery rules) and apply its punctuation cleanup only at generated clause boundaries; the widget list (#1681) renders the ranked list without category regrouping while a query is active, `spotAt` tries every origin that still covers the dropped cell and the drop highlight uses `plan.spot`; for the first-run guide the `#resume=pair` handoff must restore `#pages` and call `route()` after clearing the fragment, and undo must call `changed()` after restoring a snapshot; the flaky `ClaudeQuotaScheduleTests.ARetryAfterCountsFromTheAnswer`.
- **More small follow-ups from the 2026-12-14 reviews (first-run guide, #1699):** keep the requested page fixed across the awaits and do not treat a saved page as a completed show request; keep city-search results across guide renders and ignore a response a newer search superseded; restore focus for every guide button after a rebuild; raise the contrast of the guide's status text in the light theme; let the background phone poll recover the guide's eligibility and do not latch it from an older phone-list response; do not report a failed restart as a scheduled handoff; count upright widget edits as layout changes; enforce the pairing deadline independently of `loadInfo()`; do not resume pairing against the retiring Wi-Fi listener; keep the saved look marker until the next look saves; show the USB install result in the guide; disable the look buttons while the guide saves. Editor layout (#1725): keep the page-tab scroll when another settings section is open.
- **AI accounts and quotas, one architecture ([docs/QUOTA-ARCHITECTURE.md](QUOTA-ARCHITECTURE.md)):** the quota series ([#1711](https://github.com/ersinkoc/phonebox/pull/1711), #1712, #1716, #1717, #1718, #1744) lands on one shared reader and registry (`QuotaRegistry`, `KeyedQuotaReader`), one "AI accounts & quotas" Settings table, one `ShowsQuota` / `QuotaMatch` for rules, and a `layout: cards | list` option on `quotas` and `codexbar` instead of a new widget. Order: #1711, the registry, the Settings table, #1712, #1718, #1717, #1716, #1744.
- **New issues of 2026-12-15, where each goes:** OBS program preview ([#1728](https://github.com/ersinkoc/phonebox/issues/1728)) as a Camera source under the existing screen switches (`GetSourceScreenshot` of the program scene, 2 fps by default and 5 at most, 640 px, one request in flight, a size cap on OBS replies); multi-select and multi-question Claude Code questions on the phone ([#1743](https://github.com/ersinkoc/phonebox/issues/1743)) as a Multi flag on the question card under the existing two switches, the answer format confirmed in a live run; Spotify (desktop) and Warframe in the Community add-ons table ([#1739](https://github.com/ersinkoc/phonebox/issues/1739)) once their READMEs carry removal steps; Linux volume and media without 1 s polling ([#1749](https://github.com/ersinkoc/phonebox/issues/1749)): `pactl subscribe` (#1774) and `playerctl --follow` (#1787) share one `ChangeWatch` (shipped); Wi-Fi ADB re-sends the reverse rule when the transport id changes ([#1753](https://github.com/ersinkoc/phonebox/issues/1753)); the Sensor source status says why LibreHardwareMonitor failed and which source is active, LHM or MSI Afterburner ([#1731](https://github.com/ersinkoc/phonebox/issues/1731), #1735); the Metric tile option *Show the model and more sensors* ([#1736](https://github.com/ersinkoc/phonebox/issues/1736)); friendly monitor names and a *Show the monitor name* option on Display brightness ([#1729](https://github.com/ersinkoc/phonebox/issues/1729)); *Show end time for ongoing events* on the Agenda, beside the countdown option ([#1754](https://github.com/ersinkoc/phonebox/issues/1754)); Linux PipeWire exclusive output as a mode of Listen to PC audio, not a separate output switch ([#1726](https://github.com/ersinkoc/phonebox/issues/1726), #879).
- **New issues of 2026-12-16, where each goes:** rules that run on chosen phones only ([#1800](https://github.com/ersinkoc/phonebox/issues/1800)): a rule option *Run on* with the paired phones as choices (nothing ticked = all phones, so saved rules do not change) that filters the page switch, notification, pushed value and night screen per device, using the device list Settings already has; Linux Device batteries ([#1803](https://github.com/ersinkoc/phonebox/issues/1803)): when UPower only has a coarse level for a Bluetooth device, read `org.bluez.Battery1.Percentage` through BlueZ (same reader and widget, a test with a coarse UPower reply plus a BlueZ percentage); GitHub widget ([#1804](https://github.com/ersinkoc/phonebox/issues/1804), [#1805](https://github.com/ersinkoc/phonebox/issues/1805), [#1808](https://github.com/ersinkoc/phonebox/issues/1808)): one widget, one reader per account: a per-widget *Account* option (default the active `gh` account, the other account's token handed only to that `gh` call and never stored, the account named in the header), opt-in *Opened by me* and *Assigned to me* sections (titles can be private), and the review-inbox counters of #1808 (claimed by its reporter), all off by default; OpenClaw ([#1810](https://github.com/ersinkoc/phonebox/issues/1810)) as one more provider of the AI sessions widget, read-only status first from the loopback Gateway (`127.0.0.1:18789`) or the local state, off by default with a titles switch, approval prompts later. Antigravity quota with the newer sign-in name ([#1799](https://github.com/ersinkoc/phonebox/issues/1799)): [#1812](https://github.com/ersinkoc/phonebox/pull/1812); still to confirm on a machine that only has `gemini:antigravity-unified`. Rules: a trigger `discord-joined` ([#1817](https://github.com/ersinkoc/phonebox/issues/1817), claimed by its reporter): active for a short hold after a new participant ID appears in the voice channel you are in (not on first connect or a channel switch), used with the existing `goto` action; it is an event trigger and does not replace the separate *Discord voice state while connected* condition listed under *Rules: more conditions*. Settings › Pages ([#1818](https://github.com/ersinkoc/phonebox/issues/1818), claimed by its reporter): one foldable *Sub pages* group in the page list, the open state remembered in the browser, the key that opens each sub page shown (a warning when none does).
- **Windows key hold and shutdown guard (#1700) follow-ups:** a cancelled shutdown must not stop the adb tracker loop (re-read `SessionEnding` where the refusal is recognised); a non-boolean `gameMode` in `config.json` must not fail the whole settings load (use the opt-in boolean converter); serialise Windows keyboard sending across each combo's hold. Boot check (#1701): account for visibility changes between watchdog checks. Sub pages (#1687): a rule that targets a disabled page whose id is `"2"` must not open the second enabled page.
- **Hidden pages and the device wallpaper:** a page option that keeps a page enabled and loaded but takes it off the swipe path, the dots and the rotation, reachable only through Page buttons, a rule or the page list (a Stream Deck style folder, [#1710](https://github.com/ersinkoc/phonebox/issues/1710); the button titles shipped in 0.11.4). A photo background that follows the device wallpaper ([#1722](https://github.com/ersinkoc/phonebox/issues/1722)): a phone-side option, off by default, with one storage permission asked when it is turned on; the picture stays on the phone and is re-read when the panel returns to the front; Android versions or live wallpapers that refuse say why it is unavailable.
- **macOS: Shift and Option on number keys in Press keys ([#1662](https://github.com/ersinkoc/phonebox/issues/1662)):** claimed by a contributor; on macOS the number row needs `key code` with a modifier, not a typed character. **Waiting on reporters:** the agent that restarts every 5 to 15 minutes in the log of [#1719](https://github.com/ersinkoc/phonebox/issues/1719) (only one restart shows a Discord error, fixed in 0.11.4); whether the boot check of 0.11.4 is enough on slow phones ([#1652](https://github.com/ersinkoc/phonebox/issues/1652)). **Held:** `Microsoft.Data.Sqlite` 11 (a new native SQLite bundle, used only by the Hermes reader) until it can be checked on every platform.
- **Small follow-ups from the plugin delivery review (0.11.5):** a visible plugin should not open its frame unless the recovery marker was really written (if local storage is full the write fails silently and a hang goes uncounted: make the marker write report success and keep the frame stopped with a reason, keeping the preview exception and the rule against recording hidden panels); the 256 KiB limit measured on the whole data message; gesture reports ignored from inactive Smart Stack cards, and a swipe counted as activity when there is only one page; attention-only plugin cards kept when their plugin is off; a probe timeout in `MainActivity.kt` kept distinct from "recovery unsupported"; superseded inventory failures ignored in Settings; `docs/GUIDE.md` explaining the way out of safe mode; the bundle test in `docs/PLUGINS-DESIGN.md` using the requesting phone's pages, the self-test sequence there, and the Settings preview excluded from marker recovery; and tests that prove each sandbox probe ran, that the message size limit is tested apart from destination validation, same-page `goto` outside the muted burst, and the drag classifier apart from the tap cooldown. Also from the 2026-12-15 documentation reviews: `docs/INTEGRATION-GUIDE.md` (exclude `layout` from the card areas, tell new kinds from existing ones, list the required template updates, correct the device battery platform support) and `docs/QUOTA-ARCHITECTURE.md` (how the table detects stale readings, the behaviour changes of step 2, Codex folder support before its account rows, Linux systems without `pactl`).
- **Small follow-ups from the 2026-12-10/11 reviews:** a manual Wi-Fi Connect clears the address's bad mark, so
  automatic reconnect doesn't skip it after the next drop ([#1429](https://github.com/ersinkoc/phonebox/pull/1429)); Grok's account matched by the CLI's own
  scope if a report shows the newest entry isn't the one it uses ([#1562](https://github.com/ersinkoc/phonebox/pull/1562)); the minor review notes on the
  Command Code quota ([#1514](https://github.com/ersinkoc/phonebox/pull/1514)) and Cline sessions ([#1545](https://github.com/ersinkoc/phonebox/pull/1545)) that were left for later.

- **Panel for older browsers:** the browser panel ([#41](https://github.com/ersinkoc/phonebox/issues/41)) needs a
  current browser (modules, `?.`, container queries). A lite build for older ones, such as Android 4.4.4
  ([#1487](https://github.com/ersinkoc/phonebox/issues/1487)) and old iPads
  ([#222](https://github.com/ersinkoc/phonebox/issues/222)), is still open (reference: the kiosk-lite build in
  [#43](https://github.com/ersinkoc/phonebox/pull/43)). The native Android app keeps its Android 5.0 minimum.
- **Plugin system:** community widgets ([#40](https://github.com/ersinkoc/phonebox/issues/40); reference
  [#46](https://github.com/ersinkoc/phonebox/pull/46)). The first stage is declarative, with no `exec` or `http`; data
  from a script the plugin ships ([#974](https://github.com/ersinkoc/phonebox/issues/974)) is judged after it ships.
  Progress, by the pull requests in `docs/PLUGINS-DESIGN.md` section 11: 1 (the agent's store and routes) is in 0.11.2;
  2 (Settings › Plugins and the layout editor's catalog) is in 0.11.3; 3 (delivery to the phone, the panel widget and its
  sandbox) is in 0.11.5; 4 (the author guide and an example) is next. Left from 3 (kept out to keep that pull request
  under the size limit): a plugin's own translations in Settings (section 8: the card, the dialogs, the widget list and
  the option editor) and the agent's layout checks using a plugin widget's own minimum size. Also left: a
  heartbeat in the Android app that ends a frozen panel nobody touches (the system's unresponsive callback, used now on
  Android 10 and later, needs an input to notice), plugins on older Android and on iOS (no recovery from a freeze there, so
  they are off), a run of the sandbox self-test and the recovery on a real phone, an Android 5/6 WebView and an iPhone (only
  Chromium 158 was tried), closing WebRTC from a frame a plugin adds, a panel window that does not count another live browser window's marker as a crash (the markers are shared by windows of one origin; it needs a per-window heartbeat), and a way to remove a folder whose name is not a
  plugin id without leaving Settings. Asked for in [#2254](https://github.com/ersinkoc/phonebox/issues/2254), not planned in this stage: plugins that run shortcuts, hold credentials or make requests of their own.

- **Settings redesign** (analysis and plan: [SETTINGS-REDESIGN.md](SETTINGS-REDESIGN.md)): a searchable widget
  catalog, an easier layout editor and a first-run guide, without a rewrite. Next steps, in order, each its own pull
  request: (1) the widget list (done: word search, category chips, recent, size chips, drop onto the canvas); (2) the
  first-run guide (done, in the next release: connect the phone, pick a look from the existing templates, see it on the
  phone); (3) the editor
  layout (done: a one-row page head with the rest under **Page settings**, the canvas and the widget search on the first screen, the page tabs in their own scroll box); (4) `needs` / `setup` / `keywords` / `group`
  in `widgets.json` with badges ("needs a key", "needs the internet", "Windows only"); (5) keyboard operation of the
  canvas; (6) undo and redo for the layout. Five open questions for the owner are at the end of the document.

- **DeepSeek Harness on the phone** ([#1685](https://github.com/ersinkoc/phonebox/issues/1685)): the approval bridge ([#1896](https://github.com/ersinkoc/phonebox/pull/1896)) and the sessions ([#2309](https://github.com/ersinkoc/phonebox/pull/2309)) are in. Next: the conversation view (its own decision, opt-in), with three leftovers: a row without a title should show the project and four characters, title and model from the first frames of a log over 8 MB, and `DshZstd.ReadLast` has no caller. Everything off by default with its own switches.
- **Sub pages from a shortcut key** ([#1668](https://github.com/ersinkoc/phonebox/issues/1668), [#1687](https://github.com/ersinkoc/phonebox/pull/1687)): step 1 (a page that opens only from a key, with Back) is in review; the ready-made sub pages (Browser, VS Code, Files, Terminal, Music, Discord, AI coding, Meeting deck) come later, one or two per pull request, using only existing widgets and keys.
- **WorkBuddy session history and per-task usage** ([#1691](https://github.com/ersinkoc/phonebox/pull/1691) to [#1696](https://github.com/ersinkoc/phonebox/pull/1696)): the read-only `workbuddy.db` base, `GET /api/work/history`, the history fold-out in the sessions widget, status and heartbeat changes and per-task usage. Changes were requested on all but the heartbeat one; the status semantics ("not recorded as ended" versus "running now") are settled together with the history endpoint first.
- **AI quotas: active hours for the pace** ([#2365](https://github.com/ersinkoc/phonebox/issues/2365), accepted 2026-12-24, claimed by its reporter @Uguls): one optional schedule (weekdays, start and end) that the pace marker and the forecast of weekly and monthly limits count instead of nights and weekends. Off by default.
- **Choosing the phone, made clearer** ([#951](https://github.com/ersinkoc/phonebox/issues/951)): what is left is a
  decision on whether app updates should reach the other phones that have the app, not only the chosen one. Device
  names, one entry per phone, the app version per phone and the missing-phone warning are in.

- **Pairing without a camera, what is left** ([#988](https://github.com/ersinkoc/phonebox/issues/988)): "Paste a
  pairing link" is in the app's Wi-Fi screen and in SETUP.md. Still to do: say so in the panel's "PC not connected"
  hint and in the "not paired yet" message (they only mention scanning; panel and app strings in 25 languages). No
  short typed code: it can't carry the certificate fingerprint.
- **Follow the computer lock: panels on the Wi-Fi port** ([#997](https://github.com/ersinkoc/phonebox/issues/997)):
  Power standby only acts on the phone chosen in **Phone to use** (USB or Wi-Fi ADB), so a panel that connects only
  over the agent's Wi-Fi port keeps its screen on while Windows is locked. Letting standby reach such a panel, with the
  lock as one more reason to release the screen hold, needs its own gating and is not part of the lock option shipped.

- **The panel follows the computer's clock: what starts again every day** ([#2029](https://github.com/ersinkoc/phonebox/issues/2029)): the checklist, counter, water and Focus history still change days by the phone's clock. Before the first state the computer's time isn't known, and a phone whose clock is days off would then reset them; they have to wait for it first. World clock, prayer times and the phone's own alarm stay on the phone.
- **Follow-ups of the 2026-12-18 merges:**
  - Application mixer output ([#2009](https://github.com/ersinkoc/phonebox/pull/2009)): route exactly the row's streams: every process of the app on Windows (the mixer sends one process id, the shortcut the process name), and by process on Linux, so two apps that share a process name (`python3`) don't move together.
  - Plain settings reads ([#2002](https://github.com/ersinkoc/phonebox/pull/2002)): website, calendar and feed addresses (a private calendar address is a secret in itself) are still returned to callers other than the settings page. Give those rows stable ids first, then redact the addresses and keep them on a save like camera addresses. Not covered by that audit yet: shortcut arguments, the other `*Config.cs` sections and `lan.token` in `ToPublic()`.
  - WorkBuddy Global edition ([#2027](https://github.com/ersinkoc/phonebox/pull/2027)): `WorkBuddyElicitation.cs` (~76) and `ClaudeHook.cs` (~130) look up `'workbuddy:' + id`, so questions and approvals of a Global chat (`workbuddy-ai:`) don't match.
  - Approval card text size ([#2018](https://github.com/ersinkoc/phonebox/pull/2018)): the slider's step of 10 rounds a stored odd value; a one-line question is counted as clipped; a long unbroken title overflows at 200 %.
  - Linux receiver batteries ([#2025](https://github.com/ersinkoc/phonebox/pull/2025)): duplicate rows with UPower. (The other points shipped in [#2295](https://github.com/ersinkoc/phonebox/pull/2295).)
  - USB reconnect ([#2034](https://github.com/ersinkoc/phonebox/pull/2034)): a swap-pending marker, so a replacing or next script asks for the port's role back; check the wake-lock list before taking the shared `PARTIAL_WAKE_LOCK`.
- **Galaxy S9 crash after 0.11.7** ([#1961](https://github.com/ersinkoc/phonebox/issues/1961)): waiting for the crash log; possibly the Mali driver crash that [#1960](https://github.com/ersinkoc/phonebox/pull/1960) handles.

## Contributions in progress

- **Windows: DDC/CI stays off after it stopped the computer** ([#2250](https://github.com/ersinkoc/phonebox/pull/2250)): to confirm on a computer that crashes: Windows' `ShutdownTime` stays as it was after a blue screen, and changes after a shutdown with Fast Startup.
- **Synology in the NAS widget, to try** ([#2253](https://github.com/ersinkoc/phonebox/pull/2253), merged): signing in with an administrator account that has every application denied. The author tried it on a DS218+ with DSM 7.4.1, but with other rights and before the login's `session` field was removed.
- **E-ink: a High contrast choice** ([#2273](https://github.com/ersinkoc/phonebox/issues/2273), accepted 2026-12-23): below **E-ink screen**, off by default: solid black outlines, no tints, darker tracks, stronger chart lines and a clear approval card on the White theme. Written for Chromium 80. The reporter was asked to open the pull request.
- **Task board: tick a GitHub task from the phone** ([#2404](https://github.com/ersinkoc/phonebox/issues/2404), open to @vualdirr1): the lists themselves are in ([#2405](https://github.com/ersinkoc/phonebox/pull/2405)). Behind its own switch, off by default; the issue is read again right before the write, only that one line changes, and nothing is written if the line isn't found exactly once.
- **Task board: change a Microsoft To Do task from the phone** ([#2283](https://github.com/ersinkoc/phonebox/issues/2283)): the tasks themselves are in ([#2334](https://github.com/ersinkoc/phonebox/pull/2334)). Behind its own switch, off by default, with a second permission asked for only then.
- **Trackpad gestures and scrolling on Linux, other desktops** ([#2294](https://github.com/ersinkoc/phonebox/pull/2294), [#2315](https://github.com/ersinkoc/phonebox/pull/2315)): merged and tried on Hyprland; reports from KDE Plasma, GNOME and X11 are welcome.
- **Clock an hour off with old time zone rules in the web view** ([#2272](https://github.com/ersinkoc/phonebox/issues/2272), waiting on the reporter): British Columbia stays on UTC−7 since 2026 (and Alberta on UTC−6), and an older Android WebView doesn't know. [#2341](https://github.com/ersinkoc/phonebox/pull/2341) adds a switch for the computer's time zone; whether it helps is for the reporter to say.
- **The panel doesn't start on WebView 80** ([#2344](https://github.com/ersinkoc/phonebox/issues/2344), waiting on the reporter): an OPPO A1k with Android 9 and 0.13.0. A search of the panel's code found nothing that Chromium 80 can't run; the text of the message on the phone was asked for.
- **Checklist: daily streaks** ([#2318](https://github.com/ersinkoc/phonebox/issues/2318), accepted 2026-12-23, claimed by its reporter @santoshtanugula): an optional count of days in a row for habits, off by default.
- **Wi-Fi ADB: pair with a QR code** ([#2317](https://github.com/ersinkoc/phonebox/issues/2317), open for a contributor, accepted 2026-12-23): Settings shows the QR code of Android's *Pair device with QR code* with a random name and password; the agent finds the phone with `adb mdns services` while the code is on screen, pairs and connects. The fields for typing stay for networks without mDNS.
- **Before the next release, on real devices**: DSH's approval bridge ([#1896](https://github.com/ersinkoc/phonebox/pull/1896)) with a refusal and with the phone disconnected (Allow was tried with DSH 0.3.0-rc.4), and spoken notifications ([#2292](https://github.com/ersinkoc/phonebox/pull/2292)): one `speak` with the screen on, one clip, and a second notification that interrupts the first; two-finger scrolling on Linux with the phone app ([#2315](https://github.com/ersinkoc/phonebox/pull/2315)); Apple Music in Chrome with Synced lyrics ([#2312](https://github.com/ersinkoc/phonebox/pull/2312)); the panel's clocks with the phone set 20 minutes back ([#2341](https://github.com/ersinkoc/phonebox/pull/2341)); the Internet box widget in the phone app ([#2329](https://github.com/ersinkoc/phonebox/pull/2329)). The Android changes of 25 December: Power standby with another app in front ([#2407](https://github.com/ersinkoc/phonebox/pull/2407), best on Android 9 or older), the trackpad after leaving the panel and coming back ([#2408](https://github.com/ersinkoc/phonebox/pull/2408)), a Bluetooth headset as the phone mic with a mute and an unmute while the panel is in the background ([#2409](https://github.com/ersinkoc/phonebox/pull/2409)), the return from the player after a pick and after a plain track change ([#2412](https://github.com/ersinkoc/phonebox/pull/2412)), and the battery's time left over an hour of charging and an hour without ([#2411](https://github.com/ersinkoc/phonebox/pull/2411)). A Microsoft To Do sign-in with a real account ([#2334](https://github.com/ersinkoc/phonebox/pull/2334)). On Windows: an update that starts from a build with the new updater (the version before still runs its old one), with a file held open ([#2421](https://github.com/ersinkoc/phonebox/pull/2421)), and Battery care with a real plug, quit while the power is off ([#2422](https://github.com/ersinkoc/phonebox/pull/2422)). Also there: Listen to PC audio while headphones are unplugged and while the default output is switched ([#2433](https://github.com/ersinkoc/phonebox/pull/2433)). On Android: weather by the phone's place: allow, refuse, turn off, come back to the panel ([#2431](https://github.com/ersinkoc/phonebox/pull/2431)).
- **Windows locks a minute after PhoneBox starts** ([#2289](https://github.com/ersinkoc/phonebox/issues/2289), waiting on the reporter): the likely cause is Battery care with *Lock* as the phone's power switch, which [#2330](https://github.com/ersinkoc/phonebox/pull/2330) no longer allows. Still to confirm.
- **One folder per widget family** ([#2261](https://github.com/ersinkoc/phonebox/issues/2261)): the Numpad is the pilot ([#2279](https://github.com/ersinkoc/phonebox/pull/2279)). After a release with it, decide on its numbers (load time, requests, also over Wi-Fi) whether other widgets follow; TrueNAS would be the second one. Until then nothing else moves.
- **Pet in a Smart Stack, review note** ([#2208](https://github.com/ersinkoc/phonebox/pull/2208)): while a stack's pet fills the screen on another page, `pageOf` counts the needs of the whole stack, so its hidden cards (Processes, media) keep being read; count only the pinned child's needs.
- **Browser panel: pages that scroll on a small screen** ([#2225](https://github.com/ersinkoc/phonebox/issues/2225), claimed by its reporter, accepted 2026-12-22): grid rows get a minimum height and a page scrolls when they no longer fit, in both orientations. Browser panel only, off by default; the 12×6 grid stays, a sideways swipe still turns the page, and the page bar stays in place.
- **OBS in the Custom HTML sandbox** ([#2177](https://github.com/ersinkoc/phonebox/issues/2177), open for a contributor, accepted 2026-12-21): `phonebox.on('obs', fn)` behind a widget option **Receive OBS state** (off by default), the same snapshot the OBS widgets get, only while on an enabled page and on screen, for HTML in the widget only; `phonebox.obs.act(action, args)` behind a second option **Control OBS** (off by default, offered only with the first), limited to the OBS widgets' own actions through `ObsMonitor`, with the agent checking the option and the enabled page. No raw WebSocket proxy to OBS. GUIDE, PRIVACY.md, agent tests for the check and a panel spec.
- **Join a meeting from the Agenda** ([#2099](https://github.com/ersinkoc/phonebox/issues/2099), claimed by its reporter): a *Join* button on an event with a meeting link. The phone sends only the event's id; the agent finds the link in its own copy of the event, opens only `https` links on a list of known meeting hosts, and opens them with the computer's default handler.
- **Answer approvals from the browser panel** ([#2101](https://github.com/ersinkoc/phonebox/issues/2101), claimed by its reporter): an opt-in per browser, off by default. A browser counts as a place to answer only while its panel is visible and its stream is open; typed answers stay phone-only. Then **Web Push for the browser panel** ([#2102](https://github.com/ersinkoc/phonebox/issues/2102)): tested against the RFC 8291 and RFC 8292 vectors, with no tool, chat or session names in the payload.
- **Recorders (NVR/DVR) in the Camera widget** ([#2126](https://github.com/ersinkoc/phonebox/issues/2126), claimed by its reporter, two pull requests): a recorder as a camera source type in Settings › General › Cameras, with host, port and login once and channels ticked from a list. The agent builds each channel's RTSP address from a few presets or a custom path with `{channel}` and `{stream}`, with main or sub-stream per channel. Then a *Grid* layout (2 or 4 cells from one recorder, sub-stream by default) in the Camera widget, *Tap to enlarge* per cell. The login stays write-only on the computer; each visible cell counts against the limit of 4 running cameras.
- **Page templates that bring their own shortcut keys** ([#2049](https://github.com/ersinkoc/phonebox/issues/2049), claimed by its reporter, one pull request per step): a template may list the keys it needs, and picking it adds only the missing ids (an existing id is never changed), shown in the dialog before **Save**. Then an *Apps* template of about 12 keys that open through a registered link, a Store app id or a website (no paths, no logos) and a *System controls* template (Windows only); a Play / Pause key whose icon follows Now playing; an optional `iconOn` for every own-state key; and Microphone (sharing the *Mics off, camera off* code), Camera (the per-user privacy setting, worded "blocked for apps") and Bluetooth keys. No elevation prompt from the phone.
- **Control this computer from the Camera widget, follow-ups** ([#1957](https://github.com/ersinkoc/phonebox/pull/1957), shipped): CodeRabbit's last round, mostly with several computers or a display change mid-gesture. First a paste and a USB button release bound to the computer they were meant for (`AgentLink.kt` ~554, `MainActivity.kt` ~1601); then per-phone failed-location state and a release only from the holding phone's socket (`TrackpadHandler`), taps rejected without a layout record, the idle deadline on response writes, a bounded browser video queue, long keyboard input not cut silently, and parallel two-finger motion read as a scroll.
- **Synced lyrics: lyric styles** ([#1945](https://github.com/ersinkoc/phonebox/issues/1945)): the engine and four looks (Thread, Sing, Neon, Scroll) shipped in [#1971](https://github.com/ersinkoc/phonebox/pull/1971). Next, once those have been seen on real phones: more looks ([#1974](https://github.com/ersinkoc/phonebox/pull/1974), a draft until then), an edge light and a mini player. System fonts only ([#1988](https://github.com/ersinkoc/phonebox/issues/1988): bundled lyric fonts only if phones show the system stacks fall short, then at most three faces, OFL or Apache, Latin WOFF2 under 120 KB in all, loaded on demand, in a pull request of their own after the looks); the LRCLIB credit stays visible; the list is shown without hardware acceleration, with reduced motion, the e-ink theme or *Graphics: Safe*. An audio-reactive edge light is a separate issue later.
- **More AI tools on the sessions and quota widgets:** Cline sessions and balance ([#1544](https://github.com/ersinkoc/phonebox/issues/1544) [#1545](https://github.com/ersinkoc/phonebox/pull/1545),
  [#1546](https://github.com/ersinkoc/phonebox/issues/1546) [#1547](https://github.com/ersinkoc/phonebox/pull/1547)), Command Code sessions and quota ([#1538](https://github.com/ersinkoc/phonebox/issues/1538) [#1539](https://github.com/ersinkoc/phonebox/pull/1539), [#1513](https://github.com/ersinkoc/phonebox/issues/1513) [#1514](https://github.com/ersinkoc/phonebox/pull/1514)), zcode and
  MiniMax Code sessions ([#1522](https://github.com/ersinkoc/phonebox/issues/1522) [#1523](https://github.com/ersinkoc/phonebox/pull/1523)) and the MiniMax Token Plan ([#1518](https://github.com/ersinkoc/phonebox/issues/1518) [#1519](https://github.com/ersinkoc/phonebox/pull/1519)); the Z.ai coding plan
  ([#1516](https://github.com/ersinkoc/phonebox/issues/1516)) has landed. Read-only, keys write-only and never on the phone, and a session title only where the tool
  wrote one (no first-prompt fallback). They touch the same lists, so they merge one at a time.
- **Bambu Lab printer camera** ([#1553](https://github.com/ersinkoc/phonebox/issues/1553), [#1554](https://github.com/ersinkoc/phonebox/pull/1554)): snapshot or live picture only while the widget is shown, the
  access code sent only to a printer address checked as local.
- **Gitea widget** ([#1528](https://github.com/ersinkoc/phonebox/issues/1528), [#1529](https://github.com/ersinkoc/phonebox/pull/1529)): review requests, your pull requests and notifications from your own server,
  https or a private address only, the token cleared when the server address changes.

- **Hermes Office** ([#1482](https://github.com/ersinkoc/phonebox/issues/1482)): an opt-in, read-only view of agent status
  and kanban counts. Task titles require a separate opt-in. The widget is in [#1483](https://github.com/ersinkoc/phonebox/pull/1483)
  and depends on the Hermes sessions reader in [#1373](https://github.com/ersinkoc/phonebox/pull/1373).

- **Spotify browser widget** ([#1283](https://github.com/ersinkoc/phonebox/issues/1283)): first a fix for an idle
  Spotify reading as disconnected and for `play-queued` losing the playlist context on a slow start; then playlists,
  their tracks and Liked songs in their own widget. The new read scopes are asked only when that widget is used, reads
  are paged and capped, play takes only URIs the agent handed out, and search comes later.
- **Lyrics translation through a LibreTranslate server you configure** ([#1206](https://github.com/ersinkoc/phonebox/issues/1206)):
  the Synced lyrics widget translates the current song on a tap, through a LibreTranslate URL (and optional key) set
  in the agent's settings. Off while no URL is set; only the lyric lines and the target language are sent, https or
  a private address only; the key never reaches the phone. Follows #1195, which used Google's keyless web endpoint.
- **Several Claude Code accounts** ([#538](https://github.com/ersinkoc/phonebox/issues/538)): an opt-in list of extra
  Claude Code folders (`claude.extraCredentialDirs`, `{ label, dir }`), each with its own quota card as
  `claude@<label>`, read-only tokens and no fallback to another account. In three pull requests: the setting and the
  quota cards, then sessions from those folders, then the permission-prompt hook for them.
- **Discord login through the desktop app** ([#338](https://github.com/ersinkoc/phonebox/issues/338)): Discord refuses
  `AUTHORIZE` over IPC both without `redirect_uri` (0.9.24) and with it (0.9.25); the working combination is being
  tested against a real Discord client.
- **Feeding PhoneBox from MQTT**: a bridge script and a guide example for pushed values and notifications
  ([#241](https://github.com/ersinkoc/phonebox/issues/241)).
- **T3 Code threads in the AI sessions widget** ([#819](https://github.com/ersinkoc/phonebox/issues/819)): read-only
  and off by default, through the `t3` command T3 Code installs (run from its install path, a time limit, about every
  15 s and only while a T3 Code server runs and a sessions widget is shown); titles only with a second switch.
- **Claude logo as text on every phone** ([#887](https://github.com/ersinkoc/phonebox/issues/887)): `✳` followed by
  U+FE0E (text presentation) in the AI quota card and the AI sessions list, so Samsung's emoji font doesn't draw it as
  a green emoji and the logo keeps its orange; the other provider glyphs checked the same way.
- **Phone as a PC speaker** ([#879](https://github.com/ersinkoc/phonebox/issues/879)): first, choosing which Windows
  output Listen to PC audio captures, so a virtual cable can feed only the phone (PR
  [#884](https://github.com/ersinkoc/phonebox/pull/884), shipped in 0.10.4). Next, open for a contributor: playing on
  while another page is shown, as a widget option off by default with a visible sign on the panel while it plays
  ([#1364](https://github.com/ersinkoc/phonebox/issues/1364)). A lighter audio transport is judged after that.
- **Minimum size for Custom HTML widgets** ([#916](https://github.com/ersinkoc/phonebox/issues/916)): "Minimum width"
  and "Minimum height" options (grid cells, default the type's 1×1) that the layout editor and the config
  normalization use like a built-in widget's own minimum.
- **Numpad widget** ([#909](https://github.com/ersinkoc/phonebox/issues/909)): the 17 keys of a PC keypad through the
  existing key sender; the phone sends only fixed key ids, and the agent presses one only while that device's enabled
  page holds the widget with Control on (off by default). One tap, one press.
- **Discord soundboard from the phone** ([#922](https://github.com/ersinkoc/phonebox/issues/922)): a Soundboard tab
  in the Side by side layout, through Discord's local RPC with the scopes mute and deafen already have; the list read
  only while the tab is shown, a sound played only with Control on and only from the list the agent read itself.
- **Grafana values** ([#863](https://github.com/ersinkoc/phonebox/issues/863)): a "Grafana value" widget showing a
  chosen dashboard panel's current value with its unit and threshold colours, read by the agent with a Viewer token
  that never leaves the computer; off until set up, polled only while shown. Firing alerts later, read-only.
- **Livelier Control Deck level meters** ([#793](https://github.com/ersinkoc/phonebox/issues/793)), each its own pull
  request: a dB scale on the phone (−60 to 0 dBFS); a read-only `/api/controls/levels` the panel polls about ten times a
  second only while a deck meter is on screen (not with the night screen or "E-ink screen"), answering the same ids and
  levels as the controls state from one shared, briefly cached reading however many phones ask; and, behind a widget
  option, a vertical meter beside each fader with peak hold. On Linux the levels come from the meters of
  [#792](https://github.com/ersinkoc/phonebox/pull/792).
- **A bigger Microphone tile** ([#766](https://github.com/ersinkoc/phonebox/issues/766)): an opt-in layout of the
  Microphone widget with a large mute button and a vertical gain slider; the current look stays the default.
- **Widgets for one orientation only** ([#897](https://github.com/ersinkoc/phonebox/issues/897)): on top of the
  upright layout of [#755](https://github.com/ersinkoc/phonebox/issues/755), a widget can be shown in landscape, upright
  or both (the default), and the open page stays open across a rotation. Older phone apps show such a widget in both.
- **Voice commands**: say what you want and a language model of your choice (local through Ollama, or a hosted one)
  picks from the shortcuts you allowed; opt-in, off by default ([#257](https://github.com/ersinkoc/phonebox/issues/257)).

- **Steam library widget** ([#344](https://github.com/ersinkoc/phonebox/issues/344)): installed games, most recently
  played first, covers and update progress, read from Steam's own files with no API key or sign-in. Starting a game
  from the phone is a separate per-widget option, off by default and asking first, and the agent starts only an
  installed game's app id through Steam's URL handler.

- **Named quota accounts through ai-usagebar** ([#371](https://github.com/ersinkoc/phonebox/issues/371)), after #351:
  an opt-in quota source, off by default, that runs `ai-usagebar usage --json` as a fixed command without a shell,
  with a timeout and an output cap, and shows accounts such as `claude@personal` and `claude@work` as separate cards.
  When it fails, the card says so; it never falls back to the built-in readers.
- **Plex playlists** ([#379](https://github.com/ersinkoc/phonebox/issues/379)), the second of the two pull requests:
  a playlist action, a playlist picker and a Plex playlists widget, on top of the Plex queue widget (#409). The token
  goes only to the Plex server, and the phone sends ids only.
- **The phone as a computer camera** ([#661](https://github.com/ersinkoc/phonebox/issues/661)), Windows, off by
  default: the phone's camera over USB through the scrcpy-server the phone microphone already uses (#472), decoded
  with Windows' own H.264 decoder and delivered as an OBS source or a Windows 11 virtual camera (not by writing into
  OBS's virtual camera); no new downloads, and start, stop and state visible on the phone. A small prototype and a
  design note first, on the issue. Open point: phones below Android 12 (the reference phone runs Android 11), asked
  in [#1324](https://github.com/ersinkoc/phonebox/issues/1324). [#1467](https://github.com/ersinkoc/phonebox/pull/1467) was closed for delivering through a window captured by hand.
- **The playing app's volume in Now playing** ([#673](https://github.com/ersinkoc/phonebox/issues/673)), Windows, the
  first of two pull requests: a widget option that makes the slider control the Core Audio session of the app behind
  the media session (a browser's own session; a WebView2 app through its parent process), with the master volume as a
  second slider below it. The source icon may show a known site taken from the browser's window title; the title
  itself stays on the computer. No mixer column inside Now playing: the Application mixer widget already does that.
- **A preview of the computer's own cameras** ([#673](https://github.com/ersinkoc/phonebox/issues/673)), Windows, the
  second pull request: webcams through `MediaCapture` in shared read-only mode (never taking the camera from another
  app), and DirectShow-only virtual cameras through ffmpeg's `dshow` input, as about 5 JPEG frames a second at 640 px
  in the Camera widget. Off by default behind a switch in Settings on the computer (the phone cannot turn it on),
  only while the widget is on screen, and PhoneBox lets go of the camera a few seconds after the last request (its
  light stays on only if another app is using it). Frames are not stored or logged.
- **Popup pages** ([#941](https://github.com/ersinkoc/phonebox/issues/941), with
  [#942](https://github.com/ersinkoc/phonebox/issues/942)): a page shown over the current one, opened by a tap on a
  widget (a per-widget option, off by default, only on widgets without a tap action) or by a rule's existing `goto`
  with *While active*; out of the dots, the page bar and the overview. Layout only: nothing new is sent to the agent.
- **Rules: screen off while the computer is idle** ([#944](https://github.com/ersinkoc/phonebox/issues/944)): an
  option on the `night` action, off by default, over adb on the phone chosen in **Phone to use** only; it wakes only a
  phone it put to sleep itself and never touches a secure lock screen.
- **Now Playing: skip buttons** ([#945](https://github.com/ersinkoc/phonebox/issues/945)): −30 / −10 / +10 / +30
  through the existing seek, an option off by default, after
  [#939](https://github.com/ersinkoc/phonebox/pull/939).
- **Discord: per-person volume and voice settings** ([#946](https://github.com/ersinkoc/phonebox/issues/946)): behind
  the widget's Control option, only ids the agent read itself, read only while shown; builds on the soundboard
  ([#930](https://github.com/ersinkoc/phonebox/pull/930)).
- **All apps on Windows, favourites and a screen to open on** ([#947](https://github.com/ersinkoc/phonebox/issues/947)):
  three pull requests: All apps on Windows (opened by the agent's own id), a star that edits the widget's `pinned`
  list, then a per-widget option to move the started app's window to a chosen screen.

- **Phone notifications on the panel** ([#1011](https://github.com/ersinkoc/phonebox/issues/1011)): the phone's own
  notifications in the panel's Notifications widget on the same phone, for any computer. Off by default, its own switch
  apart from the Mac bridge, only the apps on the existing allow list ("All apps" doesn't widen it), never sent to the
  agent or logged, kept only in the widget's existing list of 30 with its Clear button. A browser test and strings in
  all 24 languages.
- **Next alarm widget** ([#1003](https://github.com/ersinkoc/phonebox/issues/1003)): the phone's next alarm
  (`AlarmManager.nextAlarmClock`: usually the Clock app's, but any app can set one) with day and an optional countdown, a tap opens the Clock app's alarms, a **+** its
  new-alarm screen. Phone app only ("Only in the phone app" elsewhere), re-read every 15 s and when the panel shows
  again; the alarm never leaves the phone. The one new permission is the normal `SET_ALARM`.
- **Page change animations** ([#1044](https://github.com/ersinkoc/phonebox/issues/1044)): Slide (today's behaviour,
  the default), Fade or Zoom for page changes no finger drags (dots, overview, keys, rules, idle return,
  `/api/goto`), off with `prefers-reduced-motion`; built on #1029, so an animated change never counts as a touch. The
  swipe dimming waits for a follow-up.
- **An author guide for add-ons** ([#1057](https://github.com/ersinkoc/phonebox/issues/1057)): `docs/ADDONS.md` on
  what an add-on can use today (push API, Pushed value and Custom HTML widgets, `PUT /api/settings`, MQTT), one checked
  example, and what a README listing needs (license, platforms, what leaves the PC, settings it changes, removal
  steps). A list of add-ons inside Settings waits for the plugin work in #40.
- **OpenCode Go plan quota** ([#1066](https://github.com/ersinkoc/phonebox/issues/1066)): a card with the paid Go plan's
  5-hour, weekly and monthly windows from OpenCode's usage endpoint, on the Grok card's rails: off by default, asked
  only while shown (at most every 5 minutes), the key read only from `OPENCODE_API_KEY`, `opencode.json` or `auth.json`
  (no SQLite), never logged or sent to the phone. Zen, a balance with no limit, stays out.
- **Fire TV / Android TV remote** ([#1321](https://github.com/ersinkoc/phonebox/issues/1321)): four slices, each its own pull request: D-pad focus into page
  widgets, leaving AOD with D-pad centre / Enter and Back (draft [#1370](https://github.com/ersinkoc/phonebox/pull/1370)), focus into the overview header and a
  page bar that follows the active page, and a Leanback launcher entry with a TV banner.
- **Zoom meeting keys, docs only** ([#1331](https://github.com/ersinkoc/phonebox/issues/1331)): `docs/ZOOM.md`, a PowerShell bridge on 127.0.0.1 and a Custom HTML
  widget, plus a Community add-ons row. No agent code, no Zoom account, no participant names, meeting titles, IDs or
  chat on the phone; the English-only matching and the leave dialog documented.
- **Teams call keys, the Zoom way** ([#1413](https://github.com/ersinkoc/phonebox/issues/1413)): `docs/TEAMS.md` and the watcher in the author's repository with a
  Community add-ons row, no agent code. The caller's name only behind an option in the script, off by default.
- **Claude Code on another machine** ([#1366](https://github.com/ersinkoc/phonebox/issues/1366)): `claude.remoteHooks`, off by default. One named hook key per
  machine, each revocable, opens only the three `/api/hooks/claude/*` POST endpoints on the TLS Wi-Fi port (Bearer
  only); the card names the machine from its key and marks it remote; a PRIVACY.md row.
- **One theme registry and role tokens** ([#1372](https://github.com/ersinkoc/phonebox/issues/1372)): one registry instead of the hand-kept theme lists, then CSS
  role tokens for control surfaces with screenshot checks, then Neumorphism moved onto them. The Depth theme
  ([#1453](https://github.com/ersinkoc/phonebox/pull/1453), merged) is migrated with the rest. No user-supplied themes.
- **Optional single tap for high-risk Allow** ([#1379](https://github.com/ersinkoc/phonebox/issues/1379)): "Confirm high-risk Allow with a second tap", on by
  default; turning it off removes only the second tap, the banner and countdown stay. No per-agent switches.
- **Computer notifications on Linux** ([#1384](https://github.com/ersinkoc/phonebox/issues/1384)): on the terms of Windows notifications on the phone (#975): off by
  default, an empty allow-list, memory only, never logged, a title-only mode, through the notification store. macOS
  only once a supported source is named.
- **Copilot Chat in VS Code and Devin sessions** ([#1390](https://github.com/ersinkoc/phonebox/issues/1390), [#1398](https://github.com/ersinkoc/phonebox/issues/1398)): read-only session readers, off by default,
  titles only behind their own switch, no conversation text. Both read SQLite, which needs `Microsoft.Data.Sqlite`
  packaged cleanly for the single-file agent and the Windows installer once, shared with the Hermes reader
  ([#1373](https://github.com/ersinkoc/phonebox/pull/1373)).
- **A font from your own file** ([#1405](https://github.com/ersinkoc/phonebox/issues/1405)): TTF, OTF or WOFF2 with a size cap, stored next to config.json under a fixed
  id, served on one allow-listed path; no CSS text from the user.
- **Jellyfin widget** ([#1434](https://github.com/ersinkoc/phonebox/issues/1434)): now playing, continue watching and latest additions, read only while shown; the
  API key stays on the computer; https, or http to a private address; a PRIVACY.md row. Playback control later.
- **Pet widget: reacting to the AI, and your own characters** ([#1462](https://github.com/ersinkoc/phonebox/issues/1462)): fixed activity states only (reading,
  testing, tests failed, …), from Claude Code hooks behind their own opt-in switch ([#1463](https://github.com/ersinkoc/phonebox/pull/1463)); characters from PNG
  frames in the config folder ([#1464](https://github.com/ersinkoc/phonebox/pull/1464)). Built-in AI-generated characters stay out; character packs get a
  Community add-ons row.
- **The AI-finished vibration, your way** ([#1425](https://github.com/ersinkoc/phonebox/issues/1425)): a strength
  setting and a few preset patterns for the vibration when an AI session finishes, amplitude only where the phone
  supports it; today's vibration stays the default.
- **A browser tab as a Camera source** ([#1424](https://github.com/ersinkoc/phonebox/issues/1424), after #1131): picked in the browser's own prompt, sent only while a
  Camera widget asks, local port only, nothing stored ([#1411](https://github.com/ersinkoc/phonebox/pull/1411)). No browser extension ([#1412](https://github.com/ersinkoc/phonebox/pull/1412) declined).
- **Fixes and small features in review**, each closing its issue when merged:
  shortcut pictures restored after a reconnect ([#1442](https://github.com/ersinkoc/phonebox/issues/1442), [#1461](https://github.com/ersinkoc/phonebox/pull/1461)); uptime that counts sleep on macOS and Linux
  ([#1450](https://github.com/ersinkoc/phonebox/issues/1450), [#1451](https://github.com/ersinkoc/phonebox/pull/1451)); large Mute and Deafen buttons on the Discord bar ([#1438](https://github.com/ersinkoc/phonebox/issues/1438), [#1445](https://github.com/ersinkoc/phonebox/pull/1445));
  and the rest of the macOS idle CPU series ([#1428](https://github.com/ersinkoc/phonebox/issues/1428)): [#1437](https://github.com/ersinkoc/phonebox/pull/1437), [#1440](https://github.com/ersinkoc/phonebox/pull/1440), [#1441](https://github.com/ersinkoc/phonebox/pull/1441).
- **NOX9GO panels in Community add-ons** ([#1460](https://github.com/ersinkoc/phonebox/issues/1460)): a pull request
  with its row in [COMMUNITY-ADDONS.md](COMMUNITY-ADDONS.md), checked against the add-on's repository when it arrives.

## Open for a contributor

- **Bluetooth widget** ([#2124](https://github.com/ersinkoc/phonebox/issues/2124)): one Control Deck widget with the computer's Bluetooth switch and its paired devices, each with its state and connect / disconnect on a tap, through the Windows radio and Bluetooth APIs (Windows first). It acts only with its *Control* option on (off by default). Scanning and pairing new devices stay in Windows. Wi-Fi control is not planned: it would cut the link the panel itself uses, and choosing a network means a password on the phone.
- **Unraid: myunraid.net addresses** ([#2089](https://github.com/ersinkoc/phonebox/issues/2089)): the *Strict* TLS mode for Unraid servers reached through a myunraid.net address, which Settings › Test refuses today.
- **Linux packages** ([#1935](https://github.com/ersinkoc/phonebox/issues/1935), claimed by its reporter): the package marker (#1946) and the tarballs (#1950) shipped. Left: `.deb` and `.rpm` with nfpm in the Linux legs of `release.yml`, nfpm pinned to an exact version and checked against its SHA-256, wrapping the already smoke-tested binary (`/usr/lib/phonebox/`, `/usr/bin/phonebox-agent`, the systemd user unit, a `.desktop` file, the `packaged` marker), plus a GUIDE section. The marker should accept a name only when the read reached the line end, and a packaged agent should skip the install folder's `.old` clean-up too (keeping the Downloads one). The AUR `phonebox-bin` package ([#1937](https://github.com/ersinkoc/phonebox/issues/1937)) is kept outside the repo by its maintainer; the README links it as a community package once it is up.
- **Device batteries: a one-device layout** ([#2037](https://github.com/ersinkoc/phonebox/issues/2037), open for its reporter): a gauge layout of the Device batteries widget that shows one device, picked in the widget's options, with an optional uploaded picture. Battery Hub only through a documented local interface.
- **Answer an MCP client's question on the phone (Codex)** ([#1684](https://github.com/ersinkoc/phonebox/issues/1684)): an optional local `ask_on_phone` MCP tool on the agent's loopback port that shows the existing question card (up to six choices; typed answers behind their own second switch), for Codex and any other local MCP client. Both switches off by default, the card labelled "Local MCP" and never a permission, nothing logged or kept, loopback only with a Host/Origin check and a per-install secret, and "ask in the chat" on timeout or with no phone. Registering it with `codex mcp add` is a follow-up pull request. Follows #874.
- **Now playing: choose which apps count and size the buttons** ([#1826](https://github.com/ersinkoc/phonebox/issues/1826)): options on the existing Now playing widget, not a new widget: a list of apps to follow or ignore next to *Source*, and a *Button size* next to *Skip buttons* (the Media remote widget already is the standalone previous / play-pause / next control, and the Volume widget the standalone volume).
- **Widgets that give their space back when they have nothing to show** ([#1830](https://github.com/ersinkoc/phonebox/issues/1830)): an option on the widgets that can say they are empty (Synced lyrics with no lyrics, Notifications with none, Agenda with no events, AI sessions with none running): *When there is nothing to show* = keep / hide, off by default so saved pages look as before. Hidden is decided on the panel at draw time and never written to the saved config. Letting a neighbour grow into the freed space (the player taking the lyrics' place) is a second step on the same option, not a layout editor.
- **Resize a card on the phone** ([#1831](https://github.com/ersinkoc/phonebox/issues/1831)): after the item above. A switch in Settings › Display, off by default; long-press a card and drag its corner (landscape, resize only first). The phone sends only the widget id and the new place; the agent checks it against the page's grid and the widget's minimum size with the same code as the settings page, and the route accepts it only from a trusted phone (USB or paired), never from the LAN panel without the pairing key.
- **Follow-ups of merged pull requests** (small, agent or panel only; each can be a pull request on its own):
  - *Listen: silence the computer speakers on Linux* ([#1727](https://github.com/ersinkoc/phonebox/pull/1727)): persist the stream-move intentions before routing is changed, so a `SIGKILL` of the agent right after the move cannot leave the speakers on the silence sink; restore the default sink by name, not by the numeric id saved earlier (it can point to another sink after a sound-server restart); restore focus when `/api/info` rebuilds the inspector in Settings; the native PipeWire path behind the same availability check; one monitor lookup per start instead of several `pactl` calls.
- **Notification sounds: a switch for a key or rule, and a sound per webhook** ([#1835](https://github.com/ersinkoc/phonebox/issues/1835)): (1) the existing *Notification sound* option of Settings › Display as an action a shortcut key or a rule can run (on / off / toggle), not a second setting; (2) the webhook's existing `sound` field keeps its meaning (`true` plays the chime, `false` keeps that notification silent) and also takes the name of one of the tones the Display list already offers, which plays that tone; absent or an unknown name falls back to the global setting (never a URL or a file path). Visual-only and vibration-only modes are a separate small step on the same option.
- **Plex queue: player buttons** ([#1840](https://github.com/ersinkoc/phonebox/issues/1840)): previous, play/pause and next in the Now playing card of the existing Plex queue widget, the way the Spotify queue widget has them (an *Player buttons* option, on by default), sent to the Companion player the widget already uses; the state comes from the timeline the widget already polls. The phone sends only an action id; the Plex token is still not sent to the player.
- **More follow-ups of merged pull requests** (small; each can be a pull request on its own):
  - *Discord voice rules* ([#1895](https://github.com/ersinkoc/phonebox/pull/1895)): match a rule's held toggle shortcut after a settings save by its id and keep the command it was turned on with (not the object reference, and not a command edited during the hold), so a save during a Discord hold cannot leave the toggle on after the rule ends.
  - *Album art tint, Now playing, widgets that hide when empty, Linux notification pictures*: see the notes on their pull requests (#1834, #1829).
- **Power standby for a directly paired Android panel** ([#1690](https://github.com/ersinkoc/phonebox/issues/1690)): the existing *Sleep when the agent stops answering* for a panel that connects only over Wi-Fi: opt-in, with the same reachability checks and grace period, releasing the app's own screen hold so Android's display timeout takes over. Waking the device without adb stays out of scope.
- **Notifications: remove one, read one in full** ([#1901](https://github.com/ersinkoc/phonebox/issues/1901), claimed by its reporter): a dismiss control on each row (focusable, so it works with a mouse and a keyboard) and, as the touch shortcut, a sideways swipe that claims the gesture the way the pager's *Swipe to turn the page* expects (#1879), so it never turns the page; a tap expands a row that has text. A removed one leaves the same list and storage that *Clear* writes; nothing is sent to the agent. Under reduced motion the row leaves without sliding.
- **Home template with the widgets that hide** ([#1894](https://github.com/ersinkoc/phonebox/issues/1894), claimed by its reporter; the Weather template of #1899 shipped in #1907): Home gains Synced lyrics beside Now playing and Notifications in the bottom row, both hiding when empty. Home stays free of widgets that need an account or a provider (no AI quotas: Notifications gives its space to a widget every computer has). Only new pages change.
- **GitLab as a source of the Gitea widget** ([#1903](https://github.com/ersinkoc/phonebox/issues/1903)): a read-only GitLab reader (API v4, a `read_api` token stored write-only, GitLab.com and self-hosted including subfolder installs, the Gitea cadence and backoff, read only while a widget shows it, stopping after a refused token until the token or address changes). No new widget: the Gitea widget gets a *Source* option (Gitea / GitLab, default Gitea), the same rows with the to-do count in place of unread notifications; GitLab gets its own connection card in Connections. A PRIVACY.md row, tests with recorded answers; the `review-requested` / `ci-failed` rule conditions in a second pull request.
- **Settings and panel look, in small steps** ([#1897](https://github.com/ersinkoc/phonebox/issues/1897), claimed by its reporter): one pull request each, nothing a setting does changes. Shipped: the design tokens (#1908), three quiet themes and a font choice (E, #1910), the labelled header (C, #1917). Next: navigation groups that remember their open state; the widget icons (B), whose mock-up ([#1921](https://github.com/ersinkoc/phonebox/issues/1921)) is accepted: Lucide names only for the 20 emoji-only widgets and Game library (`gamepad-2`), brand widgets keep their emoji, both icon maps change together, and the shared-icon clean-up comes as a separate proposal. The Pages editor (D), the previews (F) and an overview that Settings opens on for a new visitor ([#1914](https://github.com/ersinkoc/phonebox/issues/1914)) wait until the settings page split planned in-house, so the two do not collide.
- **CI: flaky tests** ([#1653](https://github.com/ersinkoc/phonebox/issues/1653)): the browser-test shards and the quieter web demo logs shipped; `ClaudeQuotaScheduleTests` no longer depends on the wall clock (#1766); the computer-notifications test waits for the worker's round, and the chatty MQTT topic, slow Discord pass and WorkBuddy store stamp tests wait for what they check (#1983); test ports come from a fixed range instead of the OS's ephemeral pick ([#2048](https://github.com/ersinkoc/phonebox/pull/2048)). Left: the other timing-bound tests as they fail (a Home Assistant voice-deadline test failed once on macOS; `UpdateBundleTests.ADiskImageWithoutTheAppIsRefused` once on osx-arm64; `BrowserPanelTests.AClaimFromAnotherOriginIsRefusedAndKeepsTheCode` with a socket error once on win-x64 in the 0.11.6 release run; `ConfigStoreCacheTests.ConcurrentPostSaveGetsObserveThePublishedConfig` once on osx-arm64, 5 s waits for 16 readers on a slow runner; `LlamaSwapMonitorTests` "An address with a path keeps the path under the api endpoints" once on win-x64 on 2026-12-17, in a docs-only pull request; `ScreenControlTests.ACaptureThatStopsWritingIsEnded` once on win-x64 (40 s, from #1957); `LinuxListenTests.TheCaptureStopsWhenThePhoneLeavesEvenWhileAReadBlocks` once on win-arm64 (2 s, *parec was not stopped*, from #1938); `BambuCameraTests.APrinterWithoutFfmpegIsToldSo` once on win-x64 (2 s), all on 2026-12-18; `SpectrumLinuxTests.ASlowPactlDoesNotHoldTheStreams` once on linux-x64 and the `LinuxListenTests` capture test again on win-x64 on 2026-12-20; `BambuCameraTests.APrinterWithoutFfmpegIsToldSo` again on win-x64 and the page swipe in `notification-gestures.spec.js:110` once in CI on 2026-12-21, the latter failing every time on one Windows machine locally, at v0.11.8 as well; `lyric-styles.spec.js:223` (a small seek while paused) twice in one run on two branches, also on 2026-12-21, was a real bug, fixed in [#2239](https://github.com/ersinkoc/phonebox/pull/2239); `HaStreamTests.TheConnectionClosesWhenThePanelStopsAsking` once on macOS on 2026-12-23, one REST read too many, cause unknown), and external rate limits (a 429 from a public API fails any test that asserts no console errors).
- **Lazy-load the language packs** (from [#1652](https://github.com/ersinkoc/phonebox/issues/1652)): the panel parses about 8.7 MB of JavaScript and 70 locale scripts at every cold start; loading only the active language would shorten a slow phone's boot.
- **Disk temperature and read/write speed as metrics** ([#1630](https://github.com/ersinkoc/phonebox/issues/1630)): from
  LibreHardwareMonitor on Windows and `/proc/diskstats` plus hwmon (`nvme`, `drivetemp`) on Linux, offered to the
  Metric tile, Gauge and Chart like the other metrics, with the *Drive* option the Disk used metric already has (#1891).
- **Output Selection: an icon per output** ([#1622](https://github.com/ersinkoc/phonebox/issues/1622)): an optional icon for each output, from the built-in icon set
  or an uploaded picture (the key pictures' upload, limits and storage), set in the widget's options, with today's
  text as the fallback; strings in every language and a browser test.
- **AI sessions: a Summary layout** ([#1580](https://github.com/ersinkoc/phonebox/issues/1580)): a third Layout value next to Grid and List, for every source:
  counts of running, finished and needs-input sessions, then only the rows that need action by name (needs input
  first, then finished, newest first, capped to what fits), names only under the existing title switches, counts
  only at the smallest size. T3 Code counts `completed`, not `settled`, as finished. After #819.
- **Camera: a browser extension you list may send a tab** ([#1570](https://github.com/ersinkoc/phonebox/issues/1570)): an empty list of extension IDs by default
  (32 letters a–p, stored as `chrome-extension://<id>`); accepted only on the local port and only for
  `POST /api/camera/tab` and `GET /api/camera/tabs`, through the existing same-origin check; the `/cast` rules for
  pictures; clearing the list or turning the camera off stops it at once; a Settings row, every language, a PRIVACY.md
  line and tests. The author builds it; the add-on row ([#1503](https://github.com/ersinkoc/phonebox/pull/1503)) follows the release.

- **SteelSeries GG wireless battery** ([#1521](https://github.com/ersinkoc/phonebox/issues/1521)): SteelSeries GG's local API from `coreProps.json`, 127.0.0.1 only
  (its self-signed certificate accepted for loopback only), GET only with a 2 s timeout and a size cap, devices listed
  rather than hard-coded, read only while the Device batteries widget is shown; low battery through the existing
  rule; a PRIVACY.md row and tests with recorded replies.
- **Custom HTML: wake the computer and know when it's offline** ([#1511](https://github.com/ersinkoc/phonebox/issues/1511)): an `online` value for every Custom HTML
  widget, and `phonebox.wake()` behind a per-widget "Can wake the computer" option, off by default; the Wake button's
  own code with its cooldown, accepted only right after a tap inside that widget, never in the editor preview.

- **Smart Stack: show a card when it needs attention** ([#1491](https://github.com/ersinkoc/phonebox/issues/1491),
  [#1490](https://github.com/ersinkoc/phonebox/issues/1490)): start with a token-checked, frame-local Custom HTML signal
  and an opt-in per-card setting to skip idle cards. If multiple cards request attention, use stack order. Keep manual
  swipes and dot selection usable, and resume the previous card and rotation when attention clears. Automatic selection
  of Now playing while media plays can follow after the shared behavior is tested.
- **Spectrum bars on macOS 14.2+** ([#1489](https://github.com/ersinkoc/phonebox/issues/1489)): review an opt-in Core Audio
  process tap that runs only while Spectrum bars need it. Keep raw audio in memory, document the system permission and
  helper packaging, and check startup and shutdown on a Mac. Reuse the existing spectrum display.
- **Music page with visualizer and lyrics** ([#1488](https://github.com/ersinkoc/phonebox/issues/1488)): offer a preset
  that combines Now playing, Spectrum bars and Synced lyrics. Keep saved pages and the existing lyrics lookup opt-in.
  The two widgets can already be added individually on supported computers.
- **Swap widgets by dragging in the layout editor** ([#1485](https://github.com/ersinkoc/phonebox/issues/1485)): swap
  equal-size tiles first, then consider unequal tiles that share a row height or column width. Require a valid layout
  for both widgets, including upright and tablet modes, and preserve the existing resize behavior.
- **Direct virtual desktop selection** ([#1480](https://github.com/ersinkoc/phonebox/issues/1480)): consider a button per
  desktop once there is a supported way to list and select desktops on Windows. The Shortcut widget can launch a
  desktop-switching script that the user configures on the PC.

- **Swipe lock fallback on wake** ([#1472](https://github.com/ersinkoc/phonebox/issues/1472)): when `wm dismiss-keyguard` leaves a swipe-only keyguard showing (Huawei
  EMUI), send `input keyevent 82` once. Never past a PIN, pattern or password.
- **Any LibreHardwareMonitor sensor as a metric** ([#1345](https://github.com/ersinkoc/phonebox/issues/1345)), Windows: a picker with search, grouped by hardware,
  for Metric tiles, gauges and charts, read only while a widget shows it.
- **The USB phone stays with the active Windows session** ([#1361](https://github.com/ersinkoc/phonebox/issues/1361)): with two accounts signed in, an agent whose
  session isn't the console session doesn't take over `adb reverse` while the phone has a rule. Default behaviour,
  no setting; after the local port work ([#1357](https://github.com/ersinkoc/phonebox/pull/1357), [#1358](https://github.com/ersinkoc/phonebox/pull/1358)) and [#1441](https://github.com/ersinkoc/phonebox/pull/1441).
- **Kodi in Now playing** ([#1278](https://github.com/ersinkoc/phonebox/issues/1278)): Kodi's JSON-RPC API as a Now
  playing source, since Kodi on Windows doesn't publish to the system media session. Off by default; address, port,
  optional username and a write-only password in Settings; local addresses only; read-only, polled only while a media
  widget is on screen; a PRIVACY row and tests against recorded answers.
- **qBittorrent widget** ([#1243](https://github.com/ersinkoc/phonebox/issues/1243)): speeds, counts and a short
  torrent list through the Web API, read only while shown; pause and resume behind a switch, remove with a second tap
  and never deleting files unless that is switched on too. Address, user and password stay on the computer.
- **Tap the finished toast to bring the session's window forward** ([#1164](https://github.com/ersinkoc/phonebox/issues/1164)):
  tapping "Session finished" brings the window that holds that session to the front on the computer: the VS Code
  window for an extension session, the terminal for a CLI session, falling back to the editor or terminal app when
  the exact window cannot be found. Needs a window lookup per OS (Windows, macOS, Linux); the panel sends only the
  session id, and the agent picks the window. (How long the toast stays shipped separately.)
- **Open a YouTube video on the phone** ([#1130](https://github.com/ersinkoc/phonebox/issues/1130)): a bridge call
  `openYouTubeVideo(key, videoId)` in the Android app on the pattern of #825: an 11-character id checked against a
  fixed pattern, the address built by the app, `ACTION_VIEW` only on a tap; plain text in desktop panels, the
  editor preview and iOS.
- **The PC's screen in the Camera widget** ([#1131](https://github.com/ersinkoc/phonebox/issues/1131)): a camera
  source that captures this computer's desktop (Windows, ffmpeg `gdigrab`, no RTSP server or network) through the
  existing camera path, kept alive by `CameraFeeds`. Off by default behind its own switch, a visible sign on the
  panel while the screen is shown, not over Wi-Fi unless that is allowed separately, and a PRIVACY row: everything
  on the screen reaches the phone.
- **Claude quota card when the sign-in has ended** ([#1121](https://github.com/ersinkoc/phonebox/issues/1121)):
  past the sign-in's own end (`loginExpiresAt`), the card says to sign in to Claude Code again instead of waiting
  for Claude Code to run, and a tap on the card reads the usage again without waiting for the next poll. PhoneBox
  still never renews the token, nor asks Claude Code to.
- **Media remote follow-ups** ([#1086](https://github.com/ersinkoc/phonebox/issues/1086)): after the source picker
  (#1043), each judged on its own: application icons resolved once in the background and sent by reference, artwork
  of the chosen session (opt-in where Windows thumbnail providers go online), a position display and seeking with
  capability checks (hiding the title shipped in #1575).
- **Audio devices card** ([#1037](https://github.com/ersinkoc/phonebox/issues/1037)): one panel-only widget with an
  Output and a Microphone section from the devices the agent already reports, reusing the rows and the default-device
  switching of the existing audio widgets (switching stays Windows-only), with their existing options. The separate
  widgets stay. A browser test and strings in all 24 languages.

- **TSX symbols in Stocks** ([#1061](https://github.com/ersinkoc/phonebox/issues/1061)): Tencent's feed has no
  Toronto quotes, so a second, keyless source whose terms allow this use, asked only for `tsx:` symbols on the
  watchlist, with the same 15 s cache and limits, a PRIVACY.md row, and parsing tests from a saved response.

- **CPU details** ([#1013](https://github.com/ersinkoc/phonebox/issues/1013)): a widget like GPU details for the
  processor: load and per-core load, temperature, package power and the current clock, from the readers PhoneBox
  already has (LibreHardwareMonitor on Windows, RAPL and sysfs on Linux, what macOS gives without root). Voltage only
  where LibreHardwareMonitor reports it; a missing value is left out, not shown as 0. Read only while the widget is
  shown, with tests for each reader and strings in all 24 languages.

- **Pages with the mouse wheel** ([#966](https://github.com/ersinkoc/phonebox/issues/966)): a wheel step over the panel
  turns one page like the arrow keys (one per gesture, about 300 ms of quiet before the next); never over a widget that
  scrolls or uses the wheel itself, not even at the end of its scroll. Panel only, with a browser test.
- **Website status** ([#979](https://github.com/ersinkoc/phonebox/issues/979)): HTTP checks of URLs set on the computer
  (names and results to the phone, never the URLs), only while a widget or rule uses them, at least 30 s apart,
  certificates validated (a pinned fingerprint for self-signed sites), and a "website is down" rule condition. Uptime
  Kuma users can use its webhook into `/api/push` instead.
- **Mail: unread counts** ([#981](https://github.com/ersinkoc/phonebox/issues/981)): IMAP accounts set on the computer
  (password write-only, TLS validated), folders opened read-only and nothing marked read, counts only; then latest
  senders and subjects behind a widget option, off by default and never logged; an "unread mail from…" rule matched on
  the computer. Read only while shown or used by a rule. OAuth providers later, if asked. The counts and an
  account rule are in review as [#1459](https://github.com/ersinkoc/phonebox/pull/1459); senders, subjects and the "unread mail from…" rule follow.
- **Claude Code subagents in AI sessions** ([#928](https://github.com/ersinkoc/phonebox/issues/928)): under their
  session, from the subagent transcripts Claude Code writes next to it: type, elapsed time and state (running, just
  finished, or unknown after a long time); the task description only while session titles are shown. A widget option.
- **Rates for currencies the ECB does not publish** ([#767](https://github.com/ersinkoc/phonebox/issues/767)): the
  Exchange rates widget uses Frankfurter (ECB reference rates), which has had no ruble since March 2022. A second,
  optional source, such as the Central Bank of Russia's daily rates, behind its own switch (off by default) and with
  a PRIVACY.md row.
- **Typing from the phone's keyboard**: a text field and a row of keys (Enter, Backspace, Esc, Tab, arrows, optionally
  Ctrl / Alt / Shift) on the Dictation widget, behind its **Type the text on the computer** switch and through
  `/api/dictate`; nothing logged or stored ([#320](https://github.com/ersinkoc/phonebox/issues/320)).
- **Android screen saver (DreamService)** ([#287](https://github.com/ersinkoc/phonebox/issues/287)): show the panel as
  the phone's screen saver while it charges or docks, with the lock screen left in place. With Keep awake on, the
  agent turns the phone's screen saver off over adb, so that has to follow the new setting.
- **Headless Linux server and container image** ([#281](https://github.com/ersinkoc/phonebox/issues/281)): a documented
  way to run the Linux agent without a desktop session, an address to advertise for Wi-Fi pairing from behind
  container networking (also for a LAN outside the private address ranges, which the agent does not offer by itself:
  [#614](https://github.com/ersinkoc/phonebox/issues/614)), and persistent data. Remote access to the settings page needs its own sign-in first; until
  then an SSH tunnel to the loopback port is the safe way.
- **Pushed values without refetching the whole list** ([#329](https://github.com/ersinkoc/phonebox/issues/329)): the
  change event carries the key and its new value, and the phone fetches all of `/api/push` again only when it missed a
  version. A value pushed every second, such as a game's FPS, then costs one small event instead of the full list.

- **Synced lyrics** ([#339](https://github.com/ersinkoc/phonebox/issues/339)): a widget next to Now playing that shows
  the timed lyric of the current track and follows the playback position. The agent looks the track up on LRCLIB
  (title, artist, album, duration) only when the user turns the lookup on and only while such a widget is on an enabled
  page; results stay in memory, and the phone never contacts LRCLIB.
- **Several Codex profiles** ([#633](https://github.com/ersinkoc/phonebox/issues/633)): like the Claude Code
  accounts in #538, an opt-in list of extra Codex homes (`{ label, dir }`, each a `CODEX_HOME`), each with its own
  quota card as `codex@<label>`, sessions marked with their profile, and the live quota lookup run with that profile's
  `CODEX_HOME`. Paths and tokens stay on the computer, with no fallback to another profile.
- **Synced lyrics from files on the computer** ([#669](https://github.com/ersinkoc/phonebox/issues/669)): `.lrc`
  files from a folder chosen in Settings on the computer, matched by artist and title, as a source before or instead
  of LRCLIB in the Synced lyrics widget. Off until a folder is set; the agent reads only `.lrc` files inside that
  folder (no path patterns from the phone), and the folder's path never goes to the phone. Beside it, an opt-in
  LRCLIB-compatible `https` address of the user's own instead of lrclib.net ([#2111](https://github.com/ersinkoc/phonebox/issues/2111)).
- **A larger device switcher** ([#340](https://github.com/ersinkoc/phonebox/issues/340)): bigger touch targets for the
  computers in the all-pages overview, each with an icon (emoji or uploaded picture) and a colour set per computer.
- **macOS: Now playing without a helper start per reading** ([#695](https://github.com/ersinkoc/phonebox/issues/695)):
  read Now Playing from one long-running helper that reports changes (or in-process) instead of starting
  `nowplaying-cli` every few seconds. Each start adds to WindowServer's Mach ports, which macOS does not give back, until the user is logged
  out after days.
- **Say why the agent can't start when its port is taken** ([#710](https://github.com/ersinkoc/phonebox/issues/710)):
  before the host starts, check the local port the agent is about to listen on (8765, or `--port`) the way
  `Lan.PortProblem` checks the Wi-Fi port. When it is taken,
  log one `crit` line naming the port and, where it can be found, the program holding it, and show it (Windows: a
  message box in the tray's language, macOS/Linux: stderr and a notification) instead of exiting silently; the
  background services' cancellations during that shutdown stay out of the log.

- **Panel standby over Wi-Fi, loose ends** ([#1690](https://github.com/ersinkoc/phonebox/issues/1690)): the comment on
  `markHostAnswer` in `MainActivity.kt` still describes the USB-only behaviour, and the guide should say in one line that
  a panel whose last answer came over USB keeps its hold until Wi-Fi answers.
- **Local MCP question: no cooldown when the client gives up** ([#1684](https://github.com/ersinkoc/phonebox/issues/1684)):
  when the MCP client aborts after the question is posted, the 10-second quiet period after a skip or timeout does not
  start. Decide whether it should, and let Settings recover from a changed port or a hand-edited `phonebox` entry (the Codex section shows a conflict with no way out).
- **Sensor tiles after MSI Afterburner** ([#1735](https://github.com/ersinkoc/phonebox/issues/1735)): the CPU temperature
  and power tiles still say they need LibreHardwareMonitor. The text should name Afterburner as the other source (a new
  string in all 25 languages), and the 30-second wait before LibreHardwareMonitor is asked again in `CpuSensorSchedule`
  could be capped.
- **Linux volume without polling, loose ends** ([#1774](https://github.com/ersinkoc/phonebox/pull/1774)): this applies
  once the `pactl subscribe` watcher of that pull request is merged. It should keep Remember from overwriting a newer
  change, read the volume once `pactl` is subscribed so no event is lost at start, and not answer 400 when mute fails
  after a toggle.

- **FPS meter for the gameplay you choose** ([#1779](https://github.com/ersinkoc/phonebox/issues/1779)): a Windows
  source of the Games widget ([#1790](https://github.com/ersinkoc/phonebox/pull/1790), the one FPS/Games widget; the source choice appears when this lands, the collector push stays the default) that reads RivaTuner Statistics Server's shared memory (only while the widget is on a shown page, read only,
  nothing started in RTSS) and shows the live FPS, the average, 1% low and 0.1% low of the measured stretches only, a
  60-second chart and Measure / Pause / New buttons. The session lives in the agent's memory. The reader sits next to
  `AfterburnerSensors.cs` (parser tested on recorded samples, source named on `/api/info`), the widget says what is
  missing (RTSS not installed, not running, no game, game not detected) and Settings shows the same state.
- **Custom HTML widgets: cached assets** ([#1777](https://github.com/ersinkoc/phonebox/issues/1777)): images uploaded once from Settings and served from a
  per-widget route with `immutable` cache headers, readable from the sandboxed frame like the existing image routes, so
  a cold start does not download them again through `/api/push`. No persistent origin storage for the frame.
- **Phone mic from the Control Deck** ([#1780](https://github.com/ersinkoc/phonebox/issues/1780)): a *Phone mic on / off / toggle* action for Audio Profiles and
  Shortcuts that sets `phoneMic.enabled` like the Settings switch, so Android's microphone indicator goes off. (The
  Listen widget's volume slider shipped in [#2304](https://github.com/ersinkoc/phonebox/pull/2304).)
- **HyperX headset battery** ([#1963](https://github.com/ersinkoc/phonebox/issues/1963)): a read-only Device Batteries reader per model, like `BatteryMonitor.Sonix.cs`, from a capture by someone with the dongle.
- **A second phone's battery and controller batteries** ([#1965](https://github.com/ersinkoc/phonebox/issues/1965)): the phone bridge sending its battery (opt-in), and a GameSir G7 Pro 8K vendor-HID reader from a real capture; one pull request each.

## Waiting on someone else

- **Antigravity IDE quota from 2.39 on** ([#1535](https://github.com/ersinkoc/phonebox/issues/1535)): the IDE now hands its CSRF token over stdin, which PhoneBox
  won't read from another process. Waits for a supported way to read the IDE's quota; the CLI route keeps working.

- **A browser as a panel client** ([#1242](https://github.com/ersinkoc/phonebox/issues/1242)): a Steam Deck, laptop
  or tablet browser against a real agent. Needs a design first: today the app's proxy pins the agent's certificate and
  holds the paired key out of the page's reach, and a browser has neither (a pairing step, short-lived per-browser
  credentials, certificates on LAN or Tailscale addresses, revocation).
- **Windows notifications on the phone** ([#975](https://github.com/ersinkoc/phonebox/issues/975)): the reverse of the
  phone bridge. Toasts from apps on an allow-list (empty by default, off by default) go to the paired phones like
  `/api/notify`, in memory only, never logged and not stored on the phone. Windows grants the notification listener to
  packaged apps, so this likely needs the agent signed (#56) and a package with external location; a prototype comes
  first.

- **Signed Windows agent** ([#56](https://github.com/ersinkoc/phonebox/issues/56),
  [#69](https://github.com/ersinkoc/phonebox/issues/69)): SignPath Foundation approved the project and the release
  pipeline already signs `PhoneBoxAgent.exe`. The release certificate, which SignPath Foundation issues in its own
  name, is still pending on their side. The first release after it is issued ships a signed agent.

## Waiting on a report

- **Which read hung the live stream** ([#2139](https://github.com/ersinkoc/phonebox/issues/2139)): after about four hours on Wi-Fi, one read inside the phone's state never returned on a Windows 11 computer. Since #2142 that no longer stops the streams, and `agent.log` names the read (`state: the … read has not returned`). That line, or a `dotnet-stack report` (text stacks, never a memory dump), and whether an audio device changed at the time, tell what to fix.
- **Now playing follows a "Loading" session** ([#2125](https://github.com/ersinkoc/phonebox/issues/2125)): NetEase CloudMusic publishes two media sessions and Now playing shows the empty one. The report was cut off after its title; the system, what Now playing shows and the log tell whether preferring the playing session of the same app is the fix.
- **Night screen over USB with the computer off** ([#2130](https://github.com/ersinkoc/phonebox/issues/2130)): on the Android 9 tablet of #2097, connected by USB only, the night screen does not come and the app keeps restarting while the computer is off; over Wi-Fi it works. *Power standby*, *Show the night screen when the computer is unreachable*, what restarts, and whether the port keeps power tell where it comes from.
- **No music on a HarmonyOS tablet** ([#2108](https://github.com/ersinkoc/phonebox/issues/2108)): Now playing stays empty for the phone's own music on a Huawei MatePad. Whether PhoneBox has notification access, and whether HarmonyOS's *App launch* setting lets it run in the background, tell where it stops.
- **Radio: Save stops working after adding one station** (reported privately, not a security issue): on Android 6 with
  WebView 106 over USB (agent 0.11.0 on Windows 10), after adding the station *Luxury Lounge Late Night* the radio
  settings' Save did nothing and stations failed with *The user aborted a request*. Needs a way to reproduce: the
  station's address from Settings › Radio, and the agent log around the save.
- **USB drops with the cable plugged in on a Mi A2** ([#1616](https://github.com/ersinkoc/phonebox/issues/1616)): what Settings › Phone connection says after a
  drop, the agent log around it, and whether the phone leaves Device Manager tell a link drop from PhoneBox.
- **Grok plan and percent wrong** ([#1558](https://github.com/ersinkoc/phonebox/issues/1558)): if the newest sign-in ([#1562](https://github.com/ersinkoc/phonebox/pull/1562)) doesn't fix it, the names of the
  entries in the `auth.json` PhoneBox reads (`$GROK_HOME/auth.json` when `GROK_HOME` is set, else `~/.grok/auth.json`; never the values) and the card's text tell what is read.
- **Panel boot on a slow phone** ([#1652](https://github.com/ersinkoc/phonebox/issues/1652)): whether the red "did not start" box clears by itself a few seconds later or the panel stays black; for the latter `adb logcat -d -s PhoneBox PhoneBoxWeb` right after the failed start.
- **Device volume meter glitch on a Galaxy Tab S2** ([#1649](https://github.com/ersinkoc/phonebox/issues/1649)): whether *Graphics: Safe* (0.11.3) makes the rectangle go away; if not, the meter's `clip-path` fill moves to plain width segments.
- **Network totals too high on Windows** ([#1536](https://github.com/ersinkoc/phonebox/issues/1536)): `/api/network/adapters`, the ticked adapters and Task Manager at
  the same moment tell which adapter is counted.
- **Icon layout with Chinese app names** ([#1530](https://github.com/ersinkoc/phonebox/issues/1530)): a screenshot and where it shows.

- **Panel renderer memory growing overnight** ([#1335](https://github.com/ersinkoc/phonebox/issues/1335)): about 6 MB/h in the WebView renderer's anonymous memory on
  a OnePlus 7T Pro (WebView 157) while the agent was unreachable, not reproduced elsewhere. Since 0.10.14 the app
  recovers when the renderer is killed; a night's `dumpsys meminfo` on 0.10.14 or later tells whether it still grows.
- **The phone app stops after hours without the agent** ([#1035](https://github.com/ersinkoc/phonebox/issues/1035)):
  Android killed it for too many open file descriptors. The panel now asks an unreachable agent less often, and it logs
  its open descriptors by kind as the count climbs, and the last count after a restart. That log line tells which
  kind leaks.

- **Claude quota on an Enterprise plan** ([#1028](https://github.com/ersinkoc/phonebox/issues/1028)): Anthropic's
  usage reply for an Enterprise sign-in has neither the `limits` list nor `five_hour` / `seven_day`, so the card says
  the reply isn't recognized. The reply's key names and value types (no values) decide whether there are limits to
  show or the card should say that the plan reports none.


- **Screen blackouts with an NVIDIA card while the agent runs** ([#902](https://github.com/ersinkoc/phonebox/issues/902),
  [#924](https://github.com/ersinkoc/phonebox/issues/924), after [#716](https://github.com/ersinkoc/phonebox/issues/716)): rarer with nvidia-smi off, gone with the agent closed.
  Left are the GPU readings through Windows (`D3DKMT` and the GPU counters, every 2 s, even with LibreHardwareMonitor)
  and monitor brightness over DDC/CI (at most every 30 s, whenever the controls' state is asked for: any Control
  Deck widget on screen, such as a volume or mixer, or the settings page). Whether such a widget is on a page, and
  whether Task Manager's GPU tab left open does the same, tell which needs a switch.
- **Linux: the whole computer hard-freezes while the agent runs** ([#1633](https://github.com/ersinkoc/phonebox/issues/1633),
  RTX 3070 Ti, Linux Mint 22.2 on X11): it still freezes with nvidia-smi off and `/sys/class/drm` hidden, so neither
  is the cause. Left are the X11 calls (`xprintidle`, `xdotool`), `pactl`/`playerctl`, `upower` and the hwmon reads.
  Whether it freezes with the agent running and no phone connected, the NVIDIA driver version, and whether it
  freezes with a page that shows only a clock tell which one.
- **Windows CPU usage lower than Task Manager** ([#891](https://github.com/ersinkoc/phonebox/issues/891)): the agent
  measures CPU time (like Resource Monitor), Task Manager shows "% Processor Utility", which is scaled by the clock
  speed; that explains about 1.3x on a boosting Ryzen, not the 2x total and 8x per process reported. The two
  counters and Resource Monitor's figures while the game runs are needed to tell which.
- **Razer BlackShark V2 Pro missing from Device batteries after 0.9.24**
  ([#326](https://github.com/ersinkoc/phonebox/issues/326)): dongle or Bluetooth, Synapse, and what Windows reports are
  needed to tell whether the new filter for disconnected Bluetooth devices hides it.
- **Intel GPU load on Linux** ([#224](https://github.com/ersinkoc/phonebox/issues/224)): in 0.9.20, to be confirmed
  on real hardware.
- **Claude Code prompts not reaching the phone** ([#497](https://github.com/ersinkoc/phonebox/issues/497)): the hook
  gets an empty answer in a few milliseconds while the panel looks connected. Since 0.9.30 `agent.log` says why a
  prompt was left to the computer; that line, the `live stream opened (…)` lines, and whether two `PhoneBoxAgent.exe`
  run (a sandboxed copy has its own instance lock) are needed.
- **Home Assistant tiles not vibrating on one phone** ([#464](https://github.com/ersinkoc/phonebox/issues/464)): the
  panel calls the same 14 ms haptic for every widget, and `dumpsys vibrator` showed no vibration from the app at all,
  so whether the phone drops short vibrations needs `adb shell dumpsys vibrator` right after a shortcut tap and an HA
  tap, and MIUI's touch-vibration setting.
- **Spotify queue: a tapped track still replaces what is playing in 0.9.31**
  ([#668](https://github.com/ersinkoc/phonebox/issues/668)): since 0.9.30 a tapped track starts inside the playing
  playlist or album, but the Web API takes a starting track only there, so Liked Songs, an artist, a radio or mix and
  hand-queued tracks still play it on its own. Where the music was playing from, and `agent.log` right after a tap,
  are needed.

## How to help

Comment on the linked issue (a closed issue can be reopened) or open a draft pull request. For a larger feature,
please say so before building it, so two people don't build the same thing. See [CONTRIBUTING.md](../CONTRIBUTING.md).
