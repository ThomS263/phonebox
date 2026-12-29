# Where does a new feature go?

For contributors who are about to add something, and for reviewers who have to decide whether it belongs where it was
put. PhoneBox is one product with a few building blocks, not a shelf of features: a change should extend the block
that already owns its subject, not add a menu, a card or a widget next to it. This guide says what the blocks are,
how to choose between them, which block owns which subject today, and where the product is currently fragmented.

It describes the code as of 0.11.4 (163 widgets, 34 templates, 54 Settings cards in 6 areas). File names are real;
anything marked *check* was not confirmed in code and should be verified before you rely on it. The measured state of
the Settings page and the staged plan for it are in [SETTINGS-REDESIGN.md](SETTINGS-REDESIGN.md); the plugin system
is in [PLUGINS-DESIGN.md](PLUGINS-DESIGN.md); the rules for security and privacy are in
[CONTRIBUTING.md](../CONTRIBUTING.md).

## 1. The building blocks

A feature is a path through these, left to right. Most features touch two or three; if yours touches all of them it is
probably several features.

| Block | What it is | Where it lives |
|---|---|---|
| Reader / monitor | Code that reads the computer or a service and keeps a snapshot in memory. Started once as a hosted service, polled only while something shows it. | `agent/PhoneBox.Agent/*Monitor*.cs`, `*Quota*.cs`, `Gpus.cs`, `AudioControl.cs`, `ControlDeck*.cs`, `Unix/` (Linux and macOS), `*.Windows.cs`. Registered by `AddMonitor<T>` in `Program.cs`. |
| Config model | The one `config.json`: a section class per subject, with a default, normalization of bad values, and an entry in all three default files. | `Config.cs` (`AgentConfig`, `ConfigStore`), `config.default.json`, `config.default.linux.json`, `config.default.macos.json`. Per-subject classes sit beside it (`MailConfig.cs`, `KlipperConfig.cs`, `ControlDeck.Models.cs` ...). |
| Phone-facing config | What the phone may see of the config. Secrets never. | `AgentConfig.ToPublic()` in `Config.cs`. `StackWidgets.PublicOptions` strips command text from widget options. |
| `/api` surface | Endpoints. Settings, tests and pairing are local-only; the phone gets a fixed allow-list. | `Program.cs` (`app.MapGet/MapPost`). The state frame every widget reads is `State()` in `Program.cs`, sent by `/api/state` and the `/api/stream` event stream. |
| Phone allow-list | The paths the phone, the USB link and a paired browser may call. Adding one is a security decision. | `Lan.AllowedOverLan` in `Lan.cs` (also used by `UsbLink.cs` and `BrowserPanel.cs`); webhooks in `Lan.IsWebhook`. |
| Per-widget permission | How an action on the computer is gated: an option on the widget, read with `Widgets(enabledPagesOnly: true)`, so removing the widget turns it off. | `AgentConfig.Widgets`, `PanelWidgets.Find`, e.g. `AllowKill`, `control` options. |
| Catalog entry | The widget's type, category, name, icon, description, size and options. The Settings editor and the option form are drawn from it. | `agent/PhoneBox.Agent/widgets.json` (`Catalog.cs` reads sizes only). |
| Panel widget | The code that draws a widget on the phone: `W[type] = { needs: [...], create(box, ctx) }`. `needs` names the data kinds that wake it (`tick`, `fast`, `state`, `push`, ...). | `android/app/src/main/assets/www/widgets/*.js` (`registry.js` holds `W`; `main.js` mounts them and holds `WIDGET_ICONS`). |
| Widget options | The settings of one placed widget, stored in the page, edited in the layout editor from the catalog. Types in use: `bool` 137, `text` 127, `select` 52, `number` 43, `lines` 17, `control-target` 12, `color` 8, `textarea` 6, `multi` 4, and agent-data pickers (`shortcut`, `shortcuts`, `device-list`, `drive` (one of `pc.disks`, empty = the system drive), `camera`, `ha-items`, `ha-dashboard`, `steam-games`, `plex-playlists`, `pages`, `stack-widgets`). Also `section`, `group`, `showWhen`, `labelWhen`. | Schema in `widgets.json`; editors in `settings.html` (`optionField` and its `switch` on the option type). |
| Settings area / card | A card on the computer-side page, in one of 6 areas (`layout`, `data`, `connections`, `device`, `ai`, `system`). Every card must declare `data-area`; the slug comes from its id or heading. `data-status` puts On/Off in the index. | `agent/PhoneBox.Agent/settings.html` (`AREAS`, `generalCards`, `slugOf`); `tools/ui-tests/settings-index.spec.js` pins it. Not a card: the Pages, Shortcuts and Rules editors. |
| Rule condition / action | A trigger on state the agent already holds, and one of five actions. | `RuleConfig.Triggers` and `Actions` in `Config.cs`; `RuleEngine.Check` and `Do`; the table `TRIGGERS` in `settings.html`; strings in `locale-zz-rule-conditions.js`. Actions today: `goto`, `notify`, `push`, `shortcut`, `night`. |
| Pushed values | Data that arrives from outside (scripts, CI, Home Assistant, MQTT) under a key. Rules, the Pushed value widget, Custom HTML and plugins can read it. | `PushStore.cs`, `/api/push/{key}`, `MqttFeed.cs`. |
| Template | A ready page made of existing widgets. | `templates.json`; `tools/check-release.py` fails when the README count or the demo's `PAGES` list in `tools/pages/demo.js` disagree. |
| Plugin | A folder that adds widgets to the catalog; declarative, reads only declared state and push keys, runs nothing on the computer. | `PluginStore.cs`, `PluginManifest.cs`, `PluginCatalog.cs`, `PluginApi.cs`; design in `docs/PLUGINS-DESIGN.md`. |
| Escape hatches | A widget the user programs: Custom HTML (`html`), Command (`command`), Pushed value (`push`). | `widgets.json`, `widgets/pc.js` (`HTML_KINDS`). |
| Strings | `t()` for interface keys, `tc()` for catalog and editor captions, `tp()` for panel labels. New strings go in a new `locale-zz-<name>.js` in all 25 languages, added to the list `TEXTS` in `index.html` and as a script tag in `settings.html`. | `android/app/src/main/assets/www/`, `docs/DEVELOPMENT.md` (Translations), `tools/ui-tests/i18n*.spec.js`. |
| Privacy and docs | Every new outbound connection has a row; user-visible behaviour has a line in the guide. | `PRIVACY.md` ("Connections made only when you use a feature"), `docs/GUIDE.md`, `docs/ROADMAP.md`. |

Two facts that shape most decisions:

- **The catalog is not the code.** Many catalog entries already share one implementation. `W.codexbar = W.quotas`
  (`widgets/basic.js`) is the same widget under two names; `meeting-status` is `W.onair`; 25 Control Deck entries are
  one `actionsView` with a kind filter (`groups` in `widgets/controls.js`) and 7 OBS entries are one
  `integrationWidget` factory. The catalog grew by adding names, not behaviour.
- **Platform gating is prose.** `widgets.json` has no platform field; "Windows only" is a sentence in `desc` (for
  example `computer-time`, `app-console`, `equalizer`). The Settings page hides cards per system in `loadInfo`
  (`osName`). The planned `needs` field (SETTINGS-REDESIGN section 6) is where this becomes data.

## 2. Decision tree

Ask the questions in order and stop at the first yes. Each answer names the block, so a reviewer can point at the
step that was skipped.

**Step 0. Is it already there?** Search `widgets.json` (name, desc, option labels), the Settings index and
`docs/ROADMAP.md` first. A request that an existing widget or card covers with a different choice is a docs fix, not
a feature.

**Step 1. Does it need new data from the computer or a service?**

- No, it shows data an existing reader already has: go to step 3. Do not add a reader to change a presentation.
- The data comes from the user's own script, CI, Home Assistant or MQTT: it is a **pushed value** (`/api/push/{key}`),
  shown by the Pushed value widget, Custom HTML or a plugin. It is not a new reader.
- Yes, new source: add a **reader** (or extend the reader of the same subject: a new provider is a new file named
  `<Reader>.<Provider>.cs` next to the family, as `QuotaMonitor.Zai.cs` is). Then continue with step 2 for how it is
  switched on and 3 for how it is shown.

**Step 2. Where is it configured?** Choose the narrowest place that works.

1. A per-widget **option**, when it only changes what one placed widget shows or does. This is also the place for
   anything that controls the computer, because the agent checks it per widget on enabled pages.
2. A **row inside the existing card** of that subject, when the setting is shared by several widgets (an address, a
   key, a provider switch) and a card for the subject already exists.
3. A **new card**, only when there is no card for the subject, the setting needs the computer (credentials, an
   address, a switch the phone must not change, a connection test), and it fits an existing area. At least two
   fields or a test button; a single switch is a row in a related card or a widget option.
4. A **new area or top-level section**: not a contribution. The six areas and the three editors are fixed by the
   redesign; changing them is an owner decision in SETTINGS-REDESIGN, not a side effect of a feature.

**Step 3. How is it shown on the phone?** Apply in order:

1. **An option on an existing widget** when it is the same data with another presentation, a different density or an
   extra part. Presentation changes use a `layout`, `mode`, `view` or `style` select (9 widgets have `layout`, for
   example `discord`, `sessions`, `audio-mixer`); extra parts use a `bool`.
2. **One widget with a choice** when it is per provider, per device, per service or per vendor: a `provider`,
   `device`, `source` or `providers` (`multi`) option, not one widget per value. `quotaring` has `provider`,
   `media` has `source`, the Control Deck widgets have `device` as `control-target`. A second Spotify/Plex/Klipper-style
   widget for the next vendor is a review comment, not an addition.
3. **A kind of an existing list widget** when the user defines the items on the computer (shortcuts, actions, tasks,
   sounds) and the widget only lists them: add a kind to `groups` in `controls.js`, not a catalog entry.
4. **A new widget** only if all of these hold:
   - it is a distinct thing to look at on the panel, with its own size and minimum size (`w`, `h`, `minW`, `minH`);
   - no existing widget can express it as a layout or option (check the options of every widget in the same
     subject, section 4 below lists them);
   - it is not the same data as an existing widget, not a vendor variant and not a filtered list of an existing one;
   - it will have its own options, not a copy of another widget's. If its options are a subset of another widget's
     with one value fixed, it is a preset of that widget.
5. **A template** when the need is "these existing widgets on one page": `templates.json`, no code.
6. **A plugin** when it is a personal or niche presentation of data PhoneBox already has (`pc`, `audio`, `ping`,
   `media` state, or pushed keys), needs no new reader, no secret, no network access and no action on the computer.
   A plugin cannot run, fetch or hold a key (plugin API 1). If it needs any of those, it is core code or it waits for
   a later plugin stage (see #974 in `docs/PLUGINS-DESIGN.md`).

**Step 4. Should a rule see it?** Add a **rule condition** only when the state already exists in a snapshot the
`RuleEngine` holds, a yes/no or a threshold is meaningful ("is above", "is in use", "is down"), and the existing five
actions are enough. A condition is: an entry in `RuleConfig.Triggers`, a `case` in `RuleEngine.Check`, a row in
`TRIGGERS` (`settings.html`), a string in `locale-zz-rule-conditions.js`, and a test beside `RuleConditionTests.cs`.
Its detail text carries a count or a name, never a title, sender, address or message (see `mail-unread`,
`website-down`, `trello-due` in `RuleEngine.cs`). A new **action** is a design change (each one needs an undo and a
phone-side effect): open an issue first.

**Step 5. Does the phone call a new path?** Only paths the panel needs: add to `Lan.AllowedOverLan`, say why in the
PR, send ids not commands, keep secrets out of `ToPublic()`. Settings-only helpers (tests, pickers) stay local.

### Thresholds, in one place

| Situation | Decision |
|---|---|
| Same data, other look | Option or `layout` on the existing widget |
| One more provider, device, vendor or server | Value of the existing `provider`/`device`/`source` option; reader file in the same family |
| One more item the user defines on the computer | A kind in the existing list widget (`groups` in `controls.js`) |
| An option that only makes sense for one value of another option | Use `showWhen`; if more than half of a widget's options are hidden by one choice, that choice is probably two widgets (and then a real split is fine) |
| A new widget with 1 or 2 options that mirrors another widget | Preset or option of that widget |
| A setting shared by several widgets | One card per subject, never one per widget |
| A setting for one widget | The widget's option, not a card |
| A switch that starts programs, records or sends data | Off by default; a widget option checked with `enabledPagesOnly` |
| A new network host | `PRIVACY.md` row and an off switch |
| Data from the user's own scripts | Push key, not a reader |

## 3. Target homes by subject

"Home" is the one widget, card and reader that own a subject; everything else is a mode of it or a feature to fold
into it. Names are from `widgets.json` (type ids), `settings.html` (card headings) and the agent files. This section
proposes targets; it does not consolidate anything.

### Media

- **Home:** the **Now playing** widget (`media`; reader `MediaMonitor.cs`, `Unix/MediaMonitor.cs`, `Unix/MacMedia.m`;
  `MediaArtworkCache.cs`; provider controls in `SpotifyControl*.cs` and `PlexControl.cs`). Its option `source`
  already chooses auto / phone / PC. Settings: the Control Deck card (Spotify and Plex connection live there today,
  in the System area) and **Now playing artwork** (Linux only).
- **Audio output and microphone:** home is the Control Deck audio group, backed by `AudioControl.cs`,
  `Unix/AudioControl.cs`, `ControlDeck.MediaVolume.cs`. Hardware or app volume is a `control-target` option, not a
  widget per target.
- **Fragmented:** the player controls are spread over `media` (volume, listen, keep-playing), `media-remote`,
  `media-seek`, `media-modes`, `media-sleep`, `media-sources`, `volume`, `lyrics` and `spectrum`. The queue and
  library widgets are one family per vendor: `media-queue` (Spotify queue), `spotify-library`, `media-favorites`
  (Spotify), `playlists` (Spotify), `plex-queue`, `plex-playlists`, `phone-queue`, plus `radio` and `jellyfin`. Audio
  has `audio-mixer`, `app-volume`, `device-volume`, `audio-balance`, `audio-meter`, `microphone`, `audio-inputs`,
  `audio-outputs`, `push-to-talk`, `audio-profiles`, `audio-ducking`, `panic-mute`, `mics-camera-off`.
- **Targets:** Now playing with a layout (full, compact, controls only) and parts (seek, modes, sleep timer, sources)
  as options; one **Play queue** widget with a `provider` (Spotify, Plex, phone); one **Playlists** widget with a
  `provider`; one **Audio** widget family keyed by `control-target` (application, device, input, output) with `layout`.
  Spotify and Plex move to a Connections card next to Jellyfin (today they sit in the System-area Control Deck card).
  A new player (Kodi, a browser) is a source of `media`, never a widget.

### Quotas and AI accounts

- **Home:** the **AI quotas** widget (`quotas`; readers `QuotaMonitor.cs` plus one file per provider:
  `QuotaMonitor.Zai.cs`, `.Grok.cs`, `.Ollama.cs`, ...; settings: the **AI quotas & CodexBar** card with one switch
  per provider in the **AI agents** area; rule condition `quota-above`).
- **Fragmented:** four widgets and four provider lists. `quotas` and `codexbar` are one implementation
  (`W.codexbar = W.quotas`) and differ by one option (`showOverview`). `quotaring` shows one limit as a ring and has
  a `provider` select. The `clock` widget's status line has its own `providers` list. The lists differ: `quotas` and
  `codexbar` offer 11 (with `cline`, without `cursor`), `quotaring` 11 (with `cursor`, without `cline`), `clock` 10
  (neither `cline` nor `cursor`). Sessions are the same shape: `sessions` is one widget, but Settings has nine
  per-tool cards (Cursor, Pi, Gentle Shell, Antigravity, Vibe, AI sessions, Command Code, Hermes, Cline) of one or two
  switches each, plus a 14 KB permission-prompt card, plus `llama-swap` and `hermes-office` as separate widgets.
- **Targets:** one **AI usage** widget with `layout` (list, ring, overview); `codexbar` kept only as an alias for old
  layouts. One provider list constant shared by the widget options, the Settings card, the reader and the rules, so a
  provider is added in one place. One **AI accounts** card in the AI agents area, with a row per tool (quota switch,
  sessions switch, hook), replacing the per-tool cards. Rule conditions stay `quota-above`, `session-waiting`,
  `session-busy`; a provider is a `match` value, not a condition.

### Device and system sensors, batteries

- **Home:** the **Metric tile** (`stat`, with `gauge` and `chart` on the same metric ids), fed by `SystemMonitor.cs`,
  `Gpus.cs` (nvidia-smi, LibreHardwareMonitor, the OS), `NvidiaDemand.cs`, `Unix/UnixSystem.cs`, `Unix/AppleSmc.cs`.
  Device batteries: `BatteryMonitor*.cs` (Corsair, Razer, Sonix, Vgn, SteelSeries) behind `batteries`.
- **Fragmented:** `stat` offers 13 metrics and `chart` 13 series with different ids (`net` against `down`/`up`);
  `gauge` is `stat` as a ring; `meters`, `gpu` and `topprocs` overlap with them. Battery: `battery` (phone),
  `chargecare` (phone, with a band), `batteries` (devices), in two categories (Personal and Computer), with a Device
  batteries card and a Battery care card, and rule conditions `phone-battery-*` and `battery-low`. The sensor sources
  (LibreHardwareMonitor port and the nvidia-smi switch, `Config.cs`) have no card: their `#lhmHelp` block sits in the
  Pages editor (`settings.html`).
- **Targets:** **Metric** is one widget with `style` (tile, ring, chart) and one metric list defined once. New sensor
  sources (LibreHardwareMonitor sensors, MSI Afterburner, HWiNFO) are **sensor sources** feeding metric ids in
  `SystemMonitor`, configured in one **Sensor sources** card in the Device area, never a widget per source. The
  planned LibreHardwareMonitor metric picker (ROADMAP, #1345) is the model: a metric id, not a widget. One
  **Batteries** widget with a `scope` (phone, devices) and a band option; the Battery care card and Device batteries
  card sit under one Device batteries heading.

### Computer control

- **Home:** the **Shortcuts** editor (Layout area) and the Control Deck actions (`DeckAction`, bindings in the
  Control Deck card) behind the widgets `shortcuts`, `button` and the Control Deck lists. Per-widget `control` options
  gate everything. Agent: `Shortcuts.cs`, `KeySender.cs`, `ControlDeck*.cs`, `AppConsole.cs`, `TrackpadHandler.cs`.
- **Fragmented:** two ways to define "an action on the computer" (a Shortcut and a Control Deck action; `app-dock` and
  `script-pad` read both). 25 catalog entries are one list with a kind filter: `app-dock`, `hotkeys`, `macro-pad`,
  `window-layouts`, `project-launcher`, `snippets`, `presentation`, `display-profiles`, `focus-profile`,
  `meeting-controls`, `discord-controls`, `meeting-profile`, `task-runner`, `dev-servers`, `services`,
  `workflow-runner`, `script-pad`, `soundboard`, `radio`, `playlists`, `plex-playlists`, `audio-routing`,
  `external-mixer`, `midi-pad`, `osc-pad`. Beside them stand `shortcuts`, `button`, `command`, `apps`, `app-console`,
  `power-controls`, `power-plans`, `system-keys`, `desktops`, `brightness`. Discord and OBS are split across
  categories: `discord`, `discord-bar`, `discord-chat`, `discord-pings` (Computer) against `discord-controls`
  (Control Deck); `obs` (Computer) against `obs-mixer`, `-scenes`, `-sources`, `-recording`, `-replay`,
  `-transition`, `-camera` (Control Deck); `meeting-timer` (Control Deck) against `timer`, `pomodoro` (Time).
- **Targets:** one **Control pad** widget with a `kind` select (and the existing `ids` option) replaces the 25
  filtered lists; one `shortcuts` model that Control Deck actions reference rather than duplicate; `discord` with
  `layout` (list, focus, bar, chat, pings); `obs` with `parts` (scenes, mixer, recording, replay, camera). Control Deck
  stops being a category (it is 64 of 163 widgets, 39 percent, by origin and not by subject): regroup by subject in
  the redesign's `group` field.

### Platform parity (Windows, Linux, macOS)

- **Rule:** a reader states which systems it supports and degrades to an empty state on the others; the phone never
  throws. Platform code lives in `*.Windows.cs`, `*.Linux.cs` and `Unix/`; checks use `OperatingSystem.IsWindows()`
  and friends. The Linux and macOS default pages are in `config.default.linux.json` and `config.default.macos.json`.
- **Today:** Windows only: `computer-time`, `app-console`, `clipboard`, device batteries, the screen
  camera source. Linux only: `equalizer` (PipeWire), the artwork card, computer notifications, parec level meters.
  macOS only: the phone bridge (clipboard, notifications). `spectrum` and the phone mic are Windows and Linux; `apps` is Windows, macOS and Linux.
- **Gap:** this is in `desc` text and in `osName` branches of `loadInfo` in `settings.html` (hidden cards), not in
  data, so a Linux user can place a Windows-only widget and find an empty state. Target: the `needs` field with a
  `windows`/`linux`/`macos` value in `widgets.json` (SETTINGS-REDESIGN, PR 4) and one hidden-by-system list for cards.
  New features state their platforms in `desc`, the card and `GUIDE.md` until then.

### CI and developer tooling

- **Home:** review and CI state live in the **GitHub** widget (`github`; `GitHubMonitor.cs`; rules `review-requested`,
  `ci-failed`); running things lives in the Control Deck kinds (`task-runner`, `workflow-runner`, `dev-servers`,
  `services`, `script-pad`). Service status is `websites` and `docker`.
- **Fragmented:** `github`, `gitea` and `github-stars` are three widgets for one idea (a code host's pull requests
  and activity), configured in two different ways (GitHub is read through the `gh` CLI and has no Settings card;
  Gitea has an address and token card in Connections); `workflow-runner` (GitHub Actions) sits in Control Deck apart
  from `github`; `command` overlaps `script-pad`. AI session activity (`sessions`) is in AI & code, while the permission prompts are a Settings
  card of their own.
- **Targets:** one **Code review** widget with a `host` choice (GitHub, Gitea) and the star counts as an option;
  `workflow-runner` stays a Control pad kind. A new forge or CI service is a host, with its reader next to
  `GitHubMonitor.cs`.

### Other families that repeat the pattern

| Family | Today | Target |
|---|---|---|
| 3D printers | `klipper`, `bambu`, `octoprint`: three widgets, three monitors, three cards | one **Printers** widget with a per-printer provider; one Printers card; monitors stay separate |
| Clocks | `clock`, `analog`, `wordclock` (and `worldclock`) | one Clock with a `face` option |
| Timers | `timer`, `stopwatch`, `countdown`, `pomodoro`, `focushistory`, `meeting-timer` | a Timer with `mode`; history stays |
| Calendar | `calendar`, `agenda`, `nextup` (the last two in different categories) | one Calendar with `layout` |
| Steam | `steam`, `steam-activity`, `steam-library` | friends widget with a `layout`; library stays |
| Home Assistant | `ha`, `ha-voice`, `hadash` | `ha` with `layout`; voice is a different interaction and can stay |
| Weather | `weather`, `forecast`, `sun`, `moon`, `air`, plus the `clock` weather line | `weather` with `layout`; sky stays |

## 4. Rules every change follows

1. **One concept, one place.** A setting has exactly one home (an option, a row in the subject's card, or a rule). If
   the same switch would appear in a second card or a second widget, point to the first instead.
2. **No new top-level Settings card without an area.** A card declares `data-area` from the six areas (the index test
   fails otherwise) and joins the family of its subject; a card for a family that has one is a row in that card.
   New sections, areas and editors are decided in SETTINGS-REDESIGN, not in a feature PR.
3. **New widgets state their needs.** Entry in `widgets.json`, `WIDGET_ICONS` in `main.js`, a panel widget, a mock in
   `tools/pages/demo.js`, and an empty state outside the app. State the platform and the account or key it needs in
   `desc` (and, when it exists, in `needs`). Update the README count; `tools/check-release.py` checks it.
4. **Strings.** English in the code, translations in a new `locale-zz-<name>.js` for all 25 languages (listed in
   `index.html` and `settings.html`). No literal UI text in Settings or panel code without `t()`, `tc()` or `tp()`.
5. **Defaults keep behaviour.** A new option defaults to what the widget did before; a renamed or removed choice
   needs a migration in `Config.cs` and a line in the PR. A new switch that starts programs, records or sends data
   is off.
6. **Privacy.** Anything that newly leaves the computer gets a row in `PRIVACY.md` (host, what is sent, how to turn it
   off); sending the user's content is opt-in and says so where it is switched on. Anything stored on the computer
   that the phone must not see stays out of `ToPublic()`, logs and rule detail text.
7. **Platform gating is stated.** Say which systems the feature supports, hide or explain it elsewhere, and give the
   other systems an empty state, not an exception. Changing a default means changing all three default files.
8. **The phone sends ids.** A new `/api` path for the phone is on the allow-list with a reason; the phone asks for an
   action by id; control goes through a per-widget option.
9. **Tests and docs.** `dotnet test agent/PhoneBox.Agent.Tests`, Playwright in `tools/ui-tests`,
   `python tools/check-release.py`; a line in `docs/GUIDE.md` for a user-visible feature. `CHANGELOG.md` and version
   numbers are the maintainer's.
10. **Consolidate by default.** If the PR touches a family in section 3, move it toward its target (a shared list, an
    alias, an option) rather than away from it; if it cannot, say why in the PR.

## 5. Review checklist

Paste into a PR review and answer each line; "n/a" is fine, silence is not.

```
- [ ] Subject: which existing widget, card and reader own this? (INTEGRATION-GUIDE section 3)
- [ ] Not a new widget: same data/another look, a provider/device variant, or a filtered list could be an option or kind
- [ ] If a new widget: distinct thing to look at, own size and options, not a preset of another one
- [ ] Settings: option first, then a row in the subject's card; a new card has a data-area and a subject with no card yet
- [ ] No second place for a setting that already exists; no per-widget or per-provider copy of a card
- [ ] Rule condition only for state the engine already holds; no titles, senders or addresses in its detail text
- [ ] Phone path: allow-list entry justified; ids not commands; secrets out of ToPublic(), logs and rules
- [ ] Defaults keep existing behaviour (all three default files); risky switches off; migration if a choice changed
- [ ] New outbound host: PRIVACY.md row and an off switch; user content opt-in; platforms stated, empty state elsewhere
- [ ] Strings in locale-zz-*.js (25 languages); widgets.json, WIDGET_ICONS, demo mock, README count; tests listed
```

## 6. Keeping this guide true

Counts and lists above come from the files named next to them (`widgets.json` option types and categories, `groups` in
`widgets/controls.js`, `AREAS` in `settings.html`, `RuleConfig.Triggers` in `Config.cs`). When a PR consolidates one
of the families in section 3, it updates this file in the same PR. Items marked *check* were not confirmed in code:
the data-kind vocabulary behind `needs` in `registry.js`, and whether `chargecare` and `battery` share their reader.
