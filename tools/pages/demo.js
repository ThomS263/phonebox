// PhoneBox web demo: answers the panel's and the settings page's API calls in the browser with made-up data,
// so both run on a static site (GitHub Pages) without a phone or an agent. Load it before app.js / the settings script.
// The panel and the settings page talk through a BroadcastChannel: layout changes and test notifications show up live.
(() => {
  'use strict';
  const ROOT = new URL('.', document.currentScript.src).href;
  const VERSION = document.currentScript.dataset.version || 'demo'; // stamped by tools/pages/build.py from the agent's version
  const realFetch = window.fetch.bind(window);
  const bc = new BroadcastChannel('phonebox-demo');
  const START = Date.now();
  // made-up Steam games for the Steam library widget: [app id, name, played hours ago (null = never), state, progress, hue]
  const DEMO_GAMES = [['900010', 'Harbor Lights', 0, 'ready', null, 12], ['900020', 'Starfall Tactics', 26, 'ready', null, 42],
    ['900030', 'Moss Garden', 74, 'updating', 0.42, 120], ['900040', 'Deep Circuit', 300, 'ready', null, 210], ['900050', 'Paper Comet', 900, 'update', null, 190],
    ['900060', 'Lantern Keep', 1200, 'ready', null, 280], ['900070', 'Glass Orchard', 1500, 'paused', 0.7, 330], ['900080', 'Tidal Forge', 2000, 'ready', null, 160],
    ['900090', 'Quiet Summit', 2600, 'ready', null, 60], ['900100', 'Iron Meadow', null, 'ready', null, 95]];
  // made-up games found outside Steam (OtherGames): id, name, where they were found
  const DEMO_OTHERS = [['x:0a1b2c3d4e5f6071', 'Ember Road', 'epic'], ['x:1b2c3d4e5f607182', 'Old Fort', 'drive']];
  const now = () => Date.now();
  const rnd = (a, b) => a + Math.random() * (b - a);
  const wave = (period, lo, hi, phase = 0, noise = 0) =>
    lo + (hi - lo) * (0.5 + 0.5 * Math.sin((2 * Math.PI * (now() - START)) / 1000 / period + phase)) + rnd(-noise, noise);

  const SHORTCUTS = [
    ['terminal', 'Terminal', '⌨️', '#4b5563'], ['code', 'VS Code', '📝', '#2f80ed'], ['browser', 'Browser', '🌐', '#0ea5e9'],
    ['files', 'Files', '📁', '#e5b84b'], ['music', 'Spotify', '🎧', '#1db954'], ['chat', 'Discord', '💬', '#6366f1'],
    ['snip', 'Snip', '✂️', '#14b8a6'], ['taskmgr', 'Task Manager', '📊', '#22c55e'], ['mute', 'Mute', '🔇', '#f59e0b'],
    ['screenoff', 'Screen Off', '🌙', '#8b5cf6'], ['lock', 'Lock', '🔒', '#ef4444'], ['settings', 'Settings', '⚙️', '#94a3b8'],
  ].map(([id, label, icon, color]) => ({ id, label, icon, color, cmd: id === 'mute' ? 'builtin:mute' : 'demo', args: null, toggle: false }));
  const PAGES = ['home', 'dashboard', 'ai', 'work', 'system', 'procs', 'deck', 'music', 'status', 'ambient', 'world', 'daily', 'markets', 'feeds', 'focus', 'calm', 'clock', 'automation', 'planner', 'nightstand', 'weekend', 'focuswork',
    'codexbar', 'devops', 'audio-deck', 'stream-deck', 'meeting-deck', 'development-deck', 'music-deck', 'system-deck', 'desktop', 'music-visualizer', 'hermes', 'second-brain', 'weather', 'truenas'];

  let catalog = null;
  async function loadCatalog() {
    if (catalog) return catalog;
    const [widgets, templates] = await Promise.all([realFetch(ROOT + 'widgets.json').then((r) => r.json()), realFetch(ROOT + 'templates.json').then((r) => r.json())]);
    return (catalog = { cols: 12, rows: 6, maxRows: 18, widgets, templates });
  }

  const store = {
    get(k, d) { try { const v = localStorage.getItem(k); return v ? JSON.parse(v) : d; } catch (_) { return d; } },
    set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch (_) {} },
  };

  async function loadConfig() {
    let c = store.get('pb-demo-config', null);
    if (c) return c;
    const { templates, widgets } = await loadCatalog();
    // A tab can save a layout while the first catalog request is still pending.
    c = store.get('pb-demo-config', null);
    if (c) return c;
    const byId = Object.fromEntries(templates.map((t) => [t.id, t]));
    const rule = (r) => ({ enabled: true, match: null, value: null, page: null, text: null, level: null, key: null, pushValue: null, whileActive: true, shortcut: null,
      priority: 5, forSec: 0, cooldownMin: 0, days: null, during: null, countdownSec: null, op: null, arg: null, ...r });
    const action = (id, label, kind, target, value = 0) => ({ id, label, kind, target, argument: null, value, device: null });
    // every section the agent serves, with its defaults (Config.cs), so the settings page shows what a real one does
    c = {
      codexBar: { providers: ['claude', 'codex', 'antigravity', 'grok', 'vibe'], rotate: true, pageSize: 2, rotateInterval: 8,
        codexLiveQuota: false, grokCliQuota: false, cliIntervalMinutes: 3,
        activeHours: { enabled: false, days: ['mon', 'tue', 'wed', 'thu', 'fri'], start: '09:00', end: '18:00' } },
      controls: { allowListening: false, allowPower: false, actions: [
        action('build', 'Build', 'task', 'npm run build'), action('tests', 'Run tests', 'task', 'npm test'),
        action('web', 'Web dev server', 'server', 'npm run dev'), action('api', 'API dev server', 'server', 'dotnet watch'),
        action('meet-mic', 'Mute in meeting', 'meeting', 'Ctrl+D'), action('meet-cam', 'Camera', 'meeting', 'Ctrl+E'), action('meet-hand', 'Raise hand', 'meeting', 'Ctrl+Alt+H'),
        action('chime', 'Chime', 'sound', 'chime.wav', 75), action('applause', 'Applause', 'sound', 'applause.wav', 75),
        action('plex-chill', 'Chill', 'plex-playlist', '12'), action('plex-focus', 'Focus', 'plex-playlist', '13'),
      ], profiles: [{ id: 'meeting', label: 'Meeting', levels: [], actions: [], output: null, input: null, defaults: {} },
        { id: 'music', label: 'Music', levels: [], actions: [], output: null, input: null, defaults: {} }],
        spotifyToken: null, spotifyDevice: null, mixerExecutable: null, mixerLibrary: null, spotifyClientId: null, spotifyRefreshToken: null,
        plexUrl: null, plexToken: null, plexPlayerUrl: 'http://127.0.0.1:32500' },
      deviceSerial: null, adbPath: null,
      weather: { city: 'Tallinn', lat: 59.437, lon: 24.745, unit: 'celsius', model: '' },
      night: { enabled: false, start: '00:30', end: '07:30', brightness: 0.02 },
      display: { appearance: null, showSeconds: true, computerTimeZone: false, newYearShow: true, hour12: false, idleReturnSec: 0, vibrate: true, confirmHighRiskSecondTap: true, otherPcsAsking: false, volumeKeys: true, orientation: 'landscape', theme: 'default', eInk: false, eInkContrast: false, accent: '#2dd4bf',
        pixelShift: false, idleDimMin: 0,
        artTint: true, autoBrightness: false, nightWhenDark: false, nightWhenUnreachable: false, unreachableNightDelayMin: 5, proximityWake: true, pin: false, homeScreen: false, keepAwake: true, openOnConnect: true, followComputerLock: false,
        homePage: null, switchCountdownSec: 3, touchGraceSec: 20, minDwellSec: 15, holdMaxMin: 30 },
      lan: { enabled: true, port: 8766, token: 'demo', webhookToken: 'demo-webhook-key' },
      updates: { auto: true, repo: 'ersinkoc/phonebox' },
      claude: { phoneApprovals: true, timeoutSec: 90, onlyWhenAway: false },
      antigravity: { sessions: false, shareSessionTitles: false },
       hermes: { sessions: false, shareSessionTitles: false, office: true, shareTaskTitles: true },
      opencode: { phoneApprovals: false, sessions: false, timeoutSec: 90, onlyWhenAway: false, alwaysCountdownSec: 10, watchWsl: false, shareSessionTitles: false },
      dsh: { phoneApprovals: false, onlyWhenAway: false, timeoutSec: 90, sessions: false, shareSessionTitles: false, shareConversation: false, home: '' },
      pages: PAGES.filter((id) => byId[id]).map((id) => {
        const t = byId[id], seen = {};
        // like the editor's pick() (settings.html defaultOptions): a template lists only what differs from the
        // defaults, so fill them in here too or a widget that relies on one (a note's text) starts blank in the demo
        const defaultsFor = (type) => {
          const options = {};
          for (const o of widgets.find((x) => x.type === type)?.options || []) {
            if (o.key === 'providers' && ['clock', 'quotas', 'codexbar'].includes(type)) continue;
            options[o.key] = Array.isArray(o.default) ? [...o.default] : o.default;
          }
          return options;
        };
        return { appearance: null, id, title: t.title, icon: t.icon, enabled: true, idleSec: null, widgets: t.widgets.map((w) => {
          const n = (seen[w.type] = (seen[w.type] || 0) + 1);
          const control = w.type === 'docker' || /^obs(-|$)/.test(w.type) ? { control: true } : {};
          return { ...w, id: n === 1 ? w.type : `${w.type}-${n}`, options: { ...defaultsFor(w.type), ...(w.options || {}), ...control } };
        }) };
      }),
      shortcuts: SHORTCUTS,
      rules: [
        rule({ id: 'claude-needs-me', name: 'Claude needs me', when: 'session-waiting', then: 'goto', page: 'ai', priority: 8 }),
        rule({ id: 'music', name: 'Music', when: 'media-playing', match: 'Spotify', then: 'goto', page: 'music', priority: 2 }),
        rule({ id: 'in-a-meeting', name: 'In a meeting', when: 'calendar-event', then: 'push', key: 'onair', pushValue: '{detail}' }),
        rule({ id: 'review-requested', name: 'Review requested', when: 'review-requested', then: 'notify', text: '{detail}', whileActive: false, days: 'mon,tue,wed,thu,fri', during: '09:00-18:00' }),
        rule({ id: 'evenings', name: 'Evenings', when: 'time', match: '22:00-07:00', then: 'goto', page: 'calm', priority: 2 }),
      ],
      charge: { enabled: true, min: 50, max: 80, method: 'ha', entity: 'switch.phone_charger', onShortcut: null, offShortcut: null },
      phones: [], calendars: [],
      homeAssistant: { url: 'http://192.168.1.10:8123', token: 'demo' }, // battery care above switches its plug through it
      obs: { enabled: true, url: 'ws://127.0.0.1:4455', password: null },
      klipper: { enabled: true, printers: [{ name: 'Snapmaker U1', host: '192.168.1.50', port: 7125 }, { name: 'Voron', host: '192.168.1.51', port: 7125 }] },
      octoPrint: { enabled: true, printers: [{ name: 'Ender 3', host: '192.168.1.60', port: 80 }, { name: 'Prusa MK3S', host: '192.168.1.61', port: 80 }] },
      trueNas: { enabled: true, servers: [{ name: 'NAS', host: '192.168.1.70', port: 443, username: 'phonebox', apiKeySet: true, fingerprint: '3f9a0c71d2e84b5a96c3e1f07b2d48a5c6e9f1032b7d4a8e5c1f9b3d7a2e6c40' },
        { name: 'Unraid', type: 'unraid', host: '192.168.1.71', port: 443, apiKeySet: true, fingerprint: '9b1e47c03a5d28f6e4c7a91b0d3f58e2a6c4917b3e0d5f82c1a7e46b9d03f5a8' }] },
      gitea: { enabled: true, host: 'https://gitea.example.com' },
      lights: { enabled: true, elgato: [{ id: 'key-light', name: 'Key Light', host: '192.168.1.80', port: 9123 }, { id: 'fill-light', name: 'Fill Light', host: '192.168.1.81', port: 9123 }] },
    };
    c = JSON.parse(JSON.stringify(c, (_, v) => v === null ? undefined : v)); // the agent leaves unset (null) settings out
    store.set('pb-demo-config', c);
    return c;
  }
  async function config() {
    const c = await loadConfig();
    muteKeys = (c.shortcuts || []).filter((x) => x.cmd === 'builtin:mute').map((x) => x.id);
    cycleLists = Object.fromEntries((c.shortcuts || []).filter((x) => x.cmd === 'builtin:cycle').map((x) => [x.id, JSON.stringify(x.cycle || [])]));
    return c;
  }
  const cfgVersion = () => store.get('pb-demo-version', 1);
  // every widget of the layout, Smart Stack children included (AgentConfig.Widgets)
  const widgets = (c) => (c.pages || []).flatMap((p) => p.widgets || []).flatMap((w) => [w, ...(w.type === 'stack' ? (w.options?.widgets || []).filter((x) => x.enabled !== false) : [])]);
  const ruleUses = (cond, trigger) => cond?.when === trigger || (cond?.conditions || []).some((x) => ruleUses(x, trigger));
  // Mirrors GitHubMonitor.WantedBy for the demo's /api/settings response header.
  const githubWanted = (c) => widgets({ ...c, pages: (c.pages || []).filter((p) => p.enabled !== false) }).some((w) =>
      w.type === 'github' || w.type === 'html' || (w.type === 'pet' && w.options?.reactCi !== false))
    || (c.rules || []).some((r) => r.enabled !== false && (ruleUses(r, 'review-requested') || ruleUses(r, 'ci-failed')));
  const allows = (c, test) => widgets(c).some((w) => test(w.type) && w.options?.control === true);
  const isObs = (type) => type === 'obs' || type.startsWith('obs-');
  // like AgentConfig.Widgets(enabledPagesOnly: true): what may control the computer comes from enabled pages only
  const shownWidgets = (c) => widgets({ ...c, pages: (c.pages || []).filter((p) => p.enabled !== false) });
  // like PhotoFrame.Shown: a photos widget on an enabled page, or a page with a photo background from the Photo frame's
  // pictures turned on (a page's own picture needs no photos)
  const photosOn = (c) => shownWidgets(c).some((w) => w.type === 'photos') || (c.pages || []).some((p) => p.enabled !== false && p.photoBg?.enabled && p.photoBg.source !== 'image');
  // like AgentConfig's normalizer: dim 0-90 (45 when unset), blur 0-20 (0), an unknown source reads as "photos", and
  // off is dropped unless the source is the page's own picture (kept, so turning it on again brings it back)
  const clampInt = (v, def, max) => Number.isFinite(+v) && v !== null && v !== '' ? Math.min(max, Math.max(0, Math.trunc(+v))) : def;
  const cropNum = (v, def, min, max) => Number.isFinite(+v) && v !== null && v !== '' ? Math.min(max, Math.max(min, +v)) : def;
  const pbFit = (v) => typeof v === 'string' && v.trim().toLowerCase() === 'contain' ? 'contain' : 'cover';
  const pbPos = (v) => { const s = typeof v === 'string' ? v.trim().toLowerCase() : ''; return s === 'top' || s === 'bottom' ? s : 'center'; };
  const photoBgFor = (pb) => pb && (pb.enabled || pb.source === 'image') ? { enabled: !!pb.enabled, dim: clampInt(pb.dim, 45, 90),
    blur: clampInt(pb.blur, 0, 20), source: pb.source === 'image' ? 'image' : 'photos',
    fit: pbFit(pb.fit), position: pbPos(pb.position),
    cropX: cropNum(pb.cropX, 50, 0, 100), cropY: cropNum(pb.cropY, 50, 0, 100), cropZoom: cropNum(pb.cropZoom, 100, 100, 400) } : null;
  // a saved config without a Discord section keeps the simulated connection; an explicit enabled: false turns it off
  const dcOn = (c) => c.discord?.enabled !== false;
  // like ControlDeck.EqualizerShown: an Equalizer widget on an enabled page with its control option ticked
  const eqControl = (c) => shownWidgets(c).some((w) => w.type === 'equalizer' && w.options?.control === true);
  const dcControl = (c) => shownWidgets(c).some((w) => w.type === 'discord' && w.options?.control === true); // DiscordMonitor.WidgetControl
  const dcBar = (c) => shownWidgets(c).some((w) => w.type === 'discord-bar' && w.options?.control === true); // DiscordMonitor.BarControl
  const dcChatOpen = (c) => dcControl(c) || shownWidgets(c).some((w) => w.type === 'discord-chat' && w.options?.control === true); // DiscordMonitor.ChatOpenControl
  const dcNotes = (c) => shownWidgets(c).some((w) => (w.type === 'discord' && w.options?.notifications !== false) || w.type === 'discord-pings'); // DiscordMonitor.NotificationsWanted
  const dcNoteText = (c) => shownWidgets(c).some((w) => (w.type === 'discord' && w.options?.notifications !== false) || (w.type === 'discord-pings' && w.options?.text === true)); // DiscordMonitor.NotificationTextWanted
  // DiscordMonitor.ControlAllowed: the bar's own option allows only the actions it shows
  const dcVoice = (c, a) => c.discord?.allowControl === true || dcControl(c) || ((a == null || ['mute', 'deafen', 'leave'].includes(a)) && dcBar(c));
  const dcShare = (c) => dcOn(c) && c.discord?.screenShare === true && dcControl(c); // DiscordMonitor.ShareWanted
  const dcShareState = (c) => dcOn(c) && c.discord?.screenShare === true && (dcControl(c) || dcBar(c)); // DiscordMonitor.ShareStateWanted
  // made-up soundboard sounds: id, name, emoji, server (null: one of Discord's own)
  const DEMO_SOUNDS = [['1', 'quack', '🦆', null], ['2', 'airhorn', '📯', null], ['3', 'cricket', '🦗', null], ['11', 'gg', '🎉', 'g1'], ['12', 'bruh', null, 'g1']];
  const dcChat = (c) => dcOn(c) && c.discord?.chat === true && shownWidgets(c).some((w) => w.type === 'discord' || w.type === 'discord-chat'); // DiscordMonitor.ChatWanted
  const dcChatTab = (c) => dcChat(c) && shownWidgets(c).some((w) => w.type === 'discord'); // DiscordMonitor.ChatTabWanted
  const feedsCanOpen = (c) => shownWidgets(c).some((w) => w.type === 'feeds' && w.options?.open === true);

  // What the agent sends to a phone (AgentConfig.ToPublic): no commands, keys, tokens or what a rule matches on.
  const mqttListed = (w) => [...new Set(String(w.options?.actions || '').split(',').map((s) => s.trim()).filter(Boolean))];
  const mqttControls = (w) => w.type === 'mqtt' && w.options?.control === true;
  // a slider's range as the agent keeps it (ShortcutValues.Range): each bound within ±1e12 and at most 6 decimals, in
  // order, and a step that is a positive number (at least 0.000001) or 1
  const mqttBound = (x) => +Math.min(1e12, Math.max(-1e12, x)).toFixed(6);
  const mqttRange = (r) => {
    let min = Number.isFinite(+r?.min) ? mqttBound(+r.min) : 0, max = Number.isFinite(+r?.max) ? mqttBound(+r.max) : 100;
    if (max < min) [min, max] = [max, min];
    const step = Number.isFinite(+r?.step) && +r.step > 0 ? mqttBound(Math.max(+r.step, 1e-6)) : 1;
    return { min, max, step };
  };
  function mqttActionsFor(c) {
    const wanted = new Set(shownWidgets(c).filter(mqttControls).flatMap(mqttListed));
    const shown = (c.mqtt?.actions || []).filter((a) => a && wanted.has(a.id)).map((a) => ({ id: a.id, name: a.name || a.id, kind: a.kind || 'button',
      askFirst: a.askFirst !== false, stateKey: a.stateKey || null, range: a.range ? mqttRange(a.range) : null }));
    return shown.length ? shown : null;
  }
  // the catalog's minimum size of a widget type, as Catalog.MinSize: 1 × 1 for a type it does not list
  const catalogMin = (type) => { const e = catalog?.widgets?.find((x) => x.type === type); return [e?.minW ?? 1, e?.minH ?? 1]; };
  function publicConfig(c) {
    const options = (w) => w.type === 'command'
      ? Object.fromEntries(Object.entries(w.options || {}).filter(([k]) => k === 'title' || k === 'interval'))
      : w.type === 'ha-voice'
        ? Object.fromEntries(Object.entries(w.options || {}).filter(([k]) => ['control', 'language', 'offline', 'tts'].includes(k)))
        : w.options ?? null;
    return {
      // fontStyle: like AgentConfig's normalizer, an unknown value reads as "system"
      // translations: like TranslationOverrides.ForPhone, the text of each correction alone (the panel checks it again)
      translations: Object.fromEntries(Object.entries(c.translations || {}).map(([lang, map]) => [lang,
        Object.fromEntries(Object.entries(map || {}).map(([key, o]) => [key, typeof o === 'string' ? o : o?.text]).filter(([, text]) => typeof text === 'string'))])),
      weather: c.weather, lyrics: { files: !!c.lyrics?.folder }, codexBar: c.codexBar, night: c.night, display: c.display && { ...c.display, fontStyle: ['rounded', 'serif', 'mono'].includes(c.display.fontStyle) ? c.display.fontStyle : 'system' },
      // homePage: the agent sends a device's own home page (Settings › Phones); the demo has no devices, so a config
      // that sets it stands in for one (see device-panel.spec.js)
      homePage: c.homePage ?? null,
      // wallpaperRev: the agent sets it while a wallpaper is uploaded; the demo serves no picture, so a config that
      // sets it also needs /agent/api/wallpaper mocked (see wallpaper.spec.js)
      wallpaperRev: c.wallpaperRev ?? null,
      // customFont: the agent sets it while a custom font is uploaded; the demo serves no font, so a config that
      // sets it also needs /agent/api/font mocked (see custom-font.spec.js)
      customFont: c.customFont ?? null,
      // plugins / pluginApi: the agent announces the plugins a phone may fetch (id, rev, api, widgets); the demo has no plugin
      // store, so a config that sets them also needs /agent/api/plugin mocked (see plugin-widget.spec.js)
      plugins: Array.isArray(c.plugins) ? c.plugins.map(({ id, rev, api, widgets }) => ({ id, rev, api, widgets })) : [],
      pluginApi: [1],
      pages: (c.pages || []).map((p) => ({ id: p.id, title: p.title, icon: p.icon, enabled: p.enabled !== false, subPage: p.subPage === true ? true : undefined, idleSec: p.idleSec ?? null, appearance: p.appearance ?? null,
        // like AgentConfig.ToPublic: the page's photo background options, without the folder (that stays with the agent)
        photoBg: photoBgFor(p.photoBg),
        // pictureRev: the agent sets it while the page has its own uploaded picture and uses it; the demo serves no
        // picture, so a config that sets it also needs /agent/api/wallpaper?page= mocked (see page-picture.spec.js)
        pictureRev: photoBgFor(p.photoBg)?.enabled && p.photoBg.source === 'image' ? p.pictureRev ?? null : null,
        // like AgentConfig.ToPublic: a page's own upright layout, and each widget's place on it
        upright: p.upright === true ? true : undefined,
        widgets: (p.widgets || []).map((w) => ({ id: w.id, type: w.type, x: w.x, y: w.y, w: w.w, h: w.h, appearance: w.appearance ?? null,
          // like AgentConfig.ToPublic: the smallest size the agent accepts for the widget (1 x 1 until the catalog has loaded:
          // /api/config never waits for it, the /place mock below does and enforces the real minimum)
          minW: catalogMin(w.type)[0], minH: catalogMin(w.type)[1],
          landscapeHidden: w.landscapeHidden === true ? true : undefined,
          upright: p.upright === true && w.upright ? { ...w.upright } : undefined, options: options(w) })) })),
      // iconRev / iconUpload: the agent sets them when a shortcut has a picture (and when the user uploaded it). The demo
      // has no uploads and serves no /agent/api/shortcuts/icon, so a config that sets them also needs that image mocked
      // (see button-cover.spec.js); without one the key keeps its emoji.
      shortcuts: (c.shortcuts || []).map(({ id, label, icon, color, toggle, cmd, longPress, subPage, subPageHold, folder, folderKeepOpen, cycle, iconRev, iconUpload, iconSize, iconStyle }) => ({ id, label, icon, color, iconStyle: typeof iconStyle === 'string' && iconStyle.trim().toLowerCase() === 'tile' ? 'tile' : undefined, iconSize: typeof iconSize === 'string' && ['m', 'l', 'max'].includes(iconSize.trim().toLowerCase()) ? iconSize.trim().toLowerCase() : undefined, toggle: !!toggle || cmd === 'builtin:mute', cycle: cmd === 'builtin:cycle' && (cycle || []).length > 0, subPage: (c.pages || []).some((p) => p.id === subPage && p.enabled !== false) ? subPage : undefined, subPageHold: !!subPageHold,
        folder: Array.isArray(folder) ? [...new Set(folder.map((x) => String(x).trim()))].filter((x) => (c.shortcuts || []).some((s) => s.id === x && !Array.isArray(s.folder))).slice(0, 60) : undefined, folderKeepOpen: !!folderKeepOpen, hold: !!longPress && longPress !== id && (c.shortcuts || []).some((x) => x.id === longPress), iconRev: iconRev ?? null, iconUpload: iconUpload === true })),
      rules: (c.rules || []).map(({ id, name, enabled, when }) => ({ id, name, enabled: enabled !== false, when })),
      // like AgentConfig.ToPublic: each camera's rate, and whether it is this computer's screen or desktop; never its name or address
      cameras: (c.cameras?.sources || []).map((s) => ({ id: s.id, fps: s.fps || 5, screen: s.kind === 'desktop' || s.kind === 'tab', desktop: s.kind === 'desktop' })),
      charge: { enabled: !!c.charge?.enabled, min: c.charge?.min ?? 50, max: c.charge?.max ?? 80,
        reminders: c.charge?.reminders === true, reminderAutoDismiss: c.charge?.reminderAutoDismiss === true },
      // like MqttActions.ForPhone: the actions an MQTT widget on an enabled page lists with its control option on, without
      // their topics, payloads, QoS or retain flags
      mqttActions: mqttActionsFor(c),
      // Only a demo config that sets bridge capabilities advertises them (see bridge-overview.spec.js).
      ...(c.bridge ? { bridge: { clipboard: !!c.bridge.clipboard, supported: c.bridge.supported === true, battery: c.bridge.battery === true } } : {}),
      // like AgentConfig.ToPublic: the WorkBuddy switches as booleans, so the phone can follow them (the paths and
      // timeouts stay with the agent). showProgress is the switch the sessions widget's light sits behind.
      ...(c.workBuddy ? { workBuddy: { phoneApprovals: !!c.workBuddy.phoneApprovals, sessions: !!c.workBuddy.sessions,
        onlyWhenAway: !!c.workBuddy.onlyWhenAway, showProgress: !!c.workBuddy.showProgress, showUsage: !!c.workBuddy.showUsage,
        alwaysCountdownSec: c.workBuddy.alwaysCountdownSec ?? 10 } } : {}),
      // like the agent: the Home Assistant address (never the token), only while a page has a Home Assistant dashboard widget
      homeAssistant: (c.pages || []).some((p) => (p.widgets || []).some((w) => w.type === 'hadash' || (w.type === 'stack' && (w.options?.widgets || []).some((x) => x.type === 'hadash')))) ? // like the agent: also a Smart Stack card
        { url: c.homeAssistant?.url ?? null, alternatives: c.homeAssistant?.alternatives ?? [] } : null, // alternatives: what the agent finds for a .local name
    };
  }

  // ---- webhook-style events (notifications, page switches) shared between tabs
  const events = [];
  let seq = 0;
  function emit(kind, data, broadcast = true) {
    const e = { seq: ++seq, kind, data, at: now() };
    events.push(e);
    if (events.length > 50) events.shift();
    if (broadcast) bc.postMessage({ type: 'event', kind, data });
    return e;
  }
  // no prototype: "__proto__" is a valid key and must stay an ordinary entry, as in the agent's store
  const push = Object.assign(Object.create(null), {
    temperature: { data: 21.5, at: now() - 180e3, expiresAt: null },
    build: { data: { value: 'passed', sub: 'main · 3m 12s' }, at: now() - 240e3, expiresAt: null },
    deploy: { data: { value: 'running', sub: 'production' }, at: now() - 60e3, expiresAt: null },
    progress: { data: { value: 64 }, at: now() - 30e3, expiresAt: null },
    // what two MQTT subscriptions would have put here (an MQTT widget lists their keys)
    'hall-temp': { data: { value: 22.4, unit: '°C' }, at: now() - 40e3, expiresAt: null },
    'front-door': { data: 'closed', at: now() - 900e3, expiresAt: null },
    todo: { data: { items: [{ label: 'Try the layout editor', value: 'now', level: 'warn' }, { label: 'Widgets', value: 'done', level: 'ok' },
      { label: 'Webhooks', value: 'done', level: 'ok' }, 'Water the plants'] }, at: now() - 600e3, expiresAt: null },
  });
  let pushVersion = 1;
  let rulesPaused = 0;
  // the phone reports its battery through /api/phone/battery; /api/charge serves the last report
  let phoneBattery = { level: 72, plugged: true, temp: 29, at: now() - 20e3, source: 'usb', usb: 'configured' };
  let approvals = [];
  let demoClipboard = null; // the Clipboard history mock: filled on first use, emptied by Clear
  const SAMPLE_PROMPTS = [
    { tool: 'Run a command', detail: 'git push origin main --force-with-lease', description: 'Push the rebased branch', project: 'api-gateway', cwd: '/Users/me/work/api-gateway' },
    { tool: 'Edit a file', detail: 'src/routes/billing.ts\n\n  export const limit = rateLimit({ windowMs: 60_000, max: 120 })', description: '', project: 'docs-site' },
    { tool: 'Fetch a web page', detail: 'https://docs.github.com/en/rest/pulls', description: '', project: 'blog-engine' },
    { tool: 'Write a file', detail: 'src/config/quota.json\n\n{ "weeklyCap": 10_000 }', description: 'Rewrite the quota config', project: 'docs-site', highRisk: true },
    { tool: 'Use context7 › resolve-library-id', detail: 'library: react-router', description: 'Look up the library id', project: 'blog-engine', highRisk: true },
    // WorkBuddy's card for a read-only tool: Always allow (remembered for the workspace + tool on the agent) only while
    // Settings › General › WorkBuddy › Allow always is on, see wbAlways below
    { tool: 'Read a file', detail: 'src/config/quota.json', description: '', project: 'phonebox-dev', cwd: '/Users/me/work/phonebox-dev', source: 'WorkBuddy', always: true },
    // a WorkBuddy Elicitation form, answered on the phone (a question card with choices)
    { tool: 'WorkBuddy has a question', detail: 'Which environment should this deploy to?', source: 'WorkBuddy', project: 'WorkBuddy', cwd: '', kind: 'question', options: [{ value: 'Staging', label: 'Staging' }, { value: 'Production', label: 'Production' }] },
  ];
  // like ClaudeHook.DecideAsync: a WorkBuddy card offers Always allow only with the switch on, and never for a question
  // or a high-risk request; every other source keeps what the sample says (OpenCode's own cards)
  const wbAlways = (s) => /workbuddy/i.test(s.source || '')
    ? { always: s.always === true && store.get('pb-demo-config', null)?.workBuddy?.alwaysAllow === true && !s.highRisk && s.kind !== 'question' }
    : {};
  function ask(sample, broadcast = true) {
    const pick = sample || SAMPLE_PROMPTS[Math.floor(Math.random() * SAMPLE_PROMPTS.length)];
    const s = { ...pick, ...wbAlways(pick) };
    const a = { id: Math.random().toString(16).slice(2, 10), source: 'Claude Code', session: 'demo', createdAt: now(), expiresAt: now() + 90e3, ...s };
    approvals.push(a);
    if (broadcast) bc.postMessage({ type: 'ask', sample: s, id: a.id });
    emit('approval', { id: a.id }, false);
    return a;
  }
  bc.onmessage = (m) => {
    const d = m.data || {};
    if (d.type === 'ask') { const a = ask(d.sample, false); a.id = d.id; }
    if (d.type === 'decided') { approvals = approvals.filter((x) => x.id !== d.id); emit('approval-done', { id: d.id }, false); }
    if (d.type === 'event') emit(d.kind, d.data, false);
    if (d.type === 'push') setPush(d.key, d.value, d.ttl);
  };
  function setPush(key, value, ttl = null) {
    const baseVersion = pushVersion;
    const item = { data: value, at: now(), expiresAt: ttl > 0 ? now() + ttl * 1000 : null };
    push[key] = item;
    pushVersion++;
    emit('push', { baseVersion, version: pushVersion, key, item }, false);
  }
  const livePush = () => {
    const expired = Object.keys(push).filter((k) => push[k].expiresAt && push[k].expiresAt <= now());
    if (expired.length) {
      const baseVersion = pushVersion;
      for (const k of expired) delete push[k];
      pushVersion++;
      emit('push', { baseVersion, version: pushVersion, remove: expired }, false);
    }
    return push;
  };

  // ---- made-up computer
  const demoSensors = () => [
    { id: '/lpc/nct6798d/0/fan/1', name: 'CPU Fan', hardware: 'Nuvoton NCT6798D', value: Math.round(wave(33, 780, 1240, 0, 15)), unit: 'RPM' },
    { id: '/lpc/nct6798d/0/temperature/2', name: 'Motherboard', hardware: 'Nuvoton NCT6798D', value: Math.round(wave(80, 36, 41) * 10) / 10, unit: '°C' },
    { id: '/lpc/nct6798d/0/voltage/1', name: '+12V', hardware: 'Nuvoton NCT6798D', value: Math.round(wave(20, 12.02, 12.12) * 1000) / 1000, unit: 'V' },
    { id: '/nvme/0/temperature/0', name: 'Temperature', hardware: 'Demo SSD 1TB', value: Math.round(wave(70, 42, 49)), unit: '°C' },
  ];
  const audio = { volume: 42, muted: false, canControl: true };
  const TRACKS = [['Midnight Circuit', 'Neon Harbor', 'Low Tide Lights', 214000], ['Paper Lanterns', 'Neon Harbor', 'Low Tide Lights', 187000], ['Slow Orbit', 'Hollow Pines', 'Northern Rooms', 243000]];
  const player = { track: 0, playing: true, posMs: 61000, at: now() };
  const position = () => { const dur = TRACKS[player.track][3]; return player.playing ? (player.posMs + now() - player.at) % dur : Math.min(player.posMs, dur); };
  function mediaAction(action, ms) {
    const pos = position();
    if (action === 'playpause' || action === 'play' || action === 'pause') { player.posMs = pos; player.at = now(); player.playing = action === 'playpause' ? !player.playing : action === 'play'; }
    else if (action === 'next' || action === 'prev') { player.track = (player.track + (action === 'next' ? 1 : TRACKS.length - 1)) % TRACKS.length; player.posMs = 0; player.at = now(); }
    else if (action === 'seek' && ms != null && ms >= 0) { player.posMs = ms; player.at = now(); }
    else return false;
    return true;
  }
  const demoRtss = { state: 'idle', fps: 120, measuredSec: 0, samples: [], hist: Array.from({ length: 20 }, (_, i) => Math.round(112 + Math.sin(i / 2) * 14)) };
  function demoRtssStats() {
    const arr = demoRtss.samples.slice().sort((a, b) => a - b);
    if (!arr.length) return { avg: null, low1: null, low01: null, max: null };
    const avg = Math.round((arr.reduce((s, v) => s + v, 0) / arr.length) * 10) / 10;
    const max = Math.round(arr[arr.length - 1] * 10) / 10;
    const n1 = Math.max(1, Math.ceil(arr.length * 0.01));
    const n01 = Math.max(1, Math.ceil(arr.length * 0.001));
    const low1 = Math.round((arr.slice(0, n1).reduce((s, v) => s + v, 0) / n1) * 10) / 10;
    const low01 = Math.round((arr.slice(0, n01).reduce((s, v) => s + v, 0) / n01) * 10) / 10;
    return { avg, low1, low01, max };
  }
  function demoRtssSnapshot(tick) {
    const fps = Math.round(wave(19, 98, 138, 1, 5));
    demoRtss.fps = fps;
    if (tick && demoRtss.state !== 'paused') {
      demoRtss.hist.push(fps);
      if (demoRtss.hist.length > 60) demoRtss.hist.shift();
      if (demoRtss.state === 'measuring') { demoRtss.samples.push(fps); demoRtss.measuredSec += 1; }
    }
    const st = demoRtssStats();
    return { status: 'ok', message: 'OK', state: demoRtss.state, fps, frameTimeMs: Math.round(10000 / Math.max(1, fps)) / 10, avg: st.avg, low1: st.low1, low01: st.low01, max: st.max, app: 'demo-game.exe', processId: 5678, samples: demoRtss.samples.length, measuredSec: demoRtss.measuredSec, hist: demoRtss.hist.slice(), updatedAt: now() };
  }
  function state(since) {
    const [title, artist, album, dur] = TRACKS[player.track];
    const utcOffset = '__demoUtcOffset' in window ? window.__demoUtcOffset : -new Date(now()).getTimezoneOffset();
    return {
      update: window.__demoUpdate || null, ts: now() + (window.__demoClockSkew || 0), ...(utcOffset == null ? {} : { utcOffset, utcOffsetNext: window.__demoUtcOffsetNext || null }), host: 'DESK-PC', os: window.__demoOs || 'windows', ...('__demoGestures' in window ? { gestures: window.__demoGestures } : {}), ...('__demoTouchpadScroll' in window ? { touchpadScroll: window.__demoTouchpadScroll } : {}), phoneMic: window.__demoPhoneMic || null, cfgVersion: cfgVersion(), pushVersion, ...(window.__demoNoAgentVersion ? {} : { agentVersion: '__demoAgentVersion' in window ? window.__demoAgentVersion : VERSION }), evSeq: seq, rules: ['music'], rulesPaused: rulesPaused > now() ? rulesPaused : null,
      events: since == null ? [] : events.filter((e) => e.seq > since),
      rtss: window.__demoRtss || demoRtssSnapshot(true),
      pc: {
        cpu: Math.max(1, wave(37, 8, 46, 0, 6)), cpuName: 'AMD Ryzen 9 7950X 16-Core Processor', cpuTemp: wave(60, 52, 68), cpuPower: wave(41, 38, 96, 2, 4),
        cpuCores: Array.from({ length: 16 }, (_, i) => ({ number: i + 1, clockMhz: wave(30, 3200, 5400, i, 40), load: Math.max(0, wave(23, 2, 88, i, 12)) })),
        ramUsedGb: wave(120, 21, 24), ramTotalGb: 64, swapUsedGb: wave(90, 1.2, 2.4), swapTotalGb: 8, netDownBps: Math.max(0, wave(23, 0.2e6, 9e6, 0, 1e6)), netUpBps: Math.max(0, wave(17, 40e3, 600e3, 1, 50e3)),
        uptimeSec: 3 * 86400 + 5 * 3600 + Math.floor((now() - START) / 1000), seq: Math.floor(now() / 1000),
        battery: { percent: 72, status: 'battery', secondsRemaining: 8100 },
        // the agent sends only the sensors that widgets name (#1345); the demo has these few
        sensors: demoSensors(),
        // made-up read and write speeds (#1630): the agent sends them while a panel shows them, not on macOS
        disks: [{ name: 'C:', usedGb: 612, totalGb: 1000, isSystem: true, readBps: Math.max(0, wave(19, 2e6, 80e6, 0, 4e6)), writeBps: Math.max(0, wave(29, 1e6, 30e6, 1, 2e6)), tempC: Math.round(wave(53, 38, 46, 0, 0.6) * 10) / 10 },
          { name: 'D:', usedGb: 1450, totalGb: 2000, readBps: Math.max(0, wave(41, 0, 12e6, 2, 1e6)), writeBps: Math.max(0, wave(37, 0, 6e6, 3, 1e6)), tempC: Math.round(wave(61, 33, 36, 2, 0.4) * 10) / 10 }, { name: 'E:', usedGb: 310, totalGb: 4000 }],
        ...(() => {
          const gpus = [
            { name: 'NVIDIA GeForce RTX 4080', util: Math.max(0, wave(29, 4, 38, 2, 4)), temp: wave(50, 46, 61), power: wave(29, 38, 140, 2),
              powerLimit: 320, clock: 2520, fan: 34, vramUsed: 5.8, vramTotal: 16, vendor: 'nvidia', source: 'nvidia-smi+windows', integrated: false,
              memClock: 11201, sharedUsed: 0.3, sharedTotal: 31.9, powerPct: null, fanRpm: 1180, tempMax: 90, driver: '596.36', hotSpot: null, memTemp: null },
            { name: 'AMD Radeon(TM) Graphics', util: Math.max(0, wave(41, 0, 6, 0, 1)), temp: wave(60, 50, 58), power: null, powerLimit: null,
              vramUsed: 0.1, vramTotal: 0.5, fan: null, clock: null, vendor: 'amd', source: 'windows', integrated: true, memClock: 2400,
              sharedUsed: 0.2, sharedTotal: 31.9, powerPct: wave(37, 6, 14), fanRpm: null, tempMax: null, driver: '32.0.21045.11001', hotSpot: null, memTemp: null },
          ];
          return { gpu: gpus[0], gpus };
        })(),
      },
      media: { app: 'Spotify', title, artist, album, durMs: dur, posMs: position(), playing: player.playing, canSeek: true, artId: player.track + 1 },
      audio: { ...audio },
      ping: { host: '1.1.1.1', ms: wave(13, 9, 16), avgMs: 12, lossPct: 0 },
      // the microphone is "in use" for 20 s of every minute, to show the On air widget
      privacy: (() => { const on = (now() / 1000) % 60 < 20; return { mic: on, camera: false, micApps: on ? ['Zoom'] : [], cameraApps: [] }; })(),
      obs: { streaming: !!obs.streamingSince, recording: !!obs.recordingSince, recordPaused: obs.paused },
      toggles: { ...toggles, ...Object.fromEntries(muteKeys.map((id) => [id, audio.muted])) },
      // a face counts only for the list it was made for (an edited list starts over)
      cycles: Object.fromEntries(Object.entries(cycles).filter(([id, v]) => cycleLists[id] === v.list).map(([id, v]) => [id, v.target])),
    };
  }

  const toggles = {};
  let cycleLists = {}; // cycle key id -> its list now, as JSON
  // ShortcutValues.Check in the agent, for the demo: why a number sent with a run is refused, or null. As exact as the
  // agent's decimals: numbers are compared as whole counts of 10^-12.
  function valueRefusal(sc, v, hold) {
    const r = sc.value, cmd = String(sc.cmd || '').trim(), args = String(sc.args || '');
    if (hold) return 'A long press takes no value.';
    if (!r || sc.toggle || !cmd || /^builtin:/i.test(cmd)) return 'This shortcut takes no value.';
    // an address (a scheme of two letters or more) takes the number only in place of {value} in the address; the demo
    // has no files, so any other command counts as a program found on the computer
    if (/^file:/i.test(cmd)) return 'This shortcut takes a number only when it starts a program or opens an address.';
    const address = /^[A-Za-z][A-Za-z0-9+.\-]+:/.test(cmd);
    if (address) { if (!cmd.includes('{value}')) return 'This shortcut opens an address, which takes no arguments.'; }
    else if (cmd.includes('{value}')) return '{value} goes in the arguments of a program, not in its name.';
    // where {value} stands in the arguments matters only for a program: an address takes the number in the address
    let quoted = false, embedded = false;
    for (let i = 0; !address && i < args.length; i++) {
      if (args[i] === '"') { let n = 0; for (let j = i - 1; j >= 0 && args[j] === '\\'; j--) n++; if (n % 2 === 0) quoted = !quoted; }
      else if (args.startsWith('{value}', i)) {
        const end = i + 7;
        if (quoted || (i > 0 && !/[ \t]/.test(args[i - 1])) || (end < args.length && !/[ \t]/.test(args[end]))) embedded = true;
        i = end - 1;
      }
    }
    if (embedded || quoted) return '{value} must be an argument of its own.';
    if (!/^-?[0-9]{1,15}(\.[0-9]{1,12})?$/.test(v)) return 'The value must be a plain number.';
    const scaled = (x) => { const [w, f = ''] = x.replace('-', '').split('.'); const n = BigInt(w + (f + '000000000000').slice(0, 12)); return x.startsWith('-') ? -n : n; };
    // the range as the agent saves it (ShortcutValues.Normalize): finite, within ±1e12, ordered, step >= 0.000001, and
    // rounded like .NET's Math.Round((decimal)x, 6): the double read as 15 significant digits, a tie to the even digit.
    // (Bounds of 16 or more digits, which the agent's double then rounds once more, are not copied.)
    const bound = (x) => {
      const d = Number.isFinite(+x) ? Math.min(Math.max(+x, -1e12), 1e12) : 0;
      if (d === 0) return 0n;
      const [m, e] = d.toExponential(14).split('e'), digits = BigInt(m.replace(/[-.]/g, '')), p = +e - 14 + 20;
      const n = p >= 0 ? digits * 10n ** BigInt(p) : digits / 10n ** BigInt(-p); // in 10^-20
      const unit = 10n ** 14n, r = n % unit;
      let q = n / unit;                                                              // in 10^-6
      if (2n * r > unit || (2n * r === unit && q % 2n === 1n)) q += 1n;
      return (m.startsWith('-') ? -q : q) * 1000000n;                                // in 10^-12, like scaled()
    };
    let min = bound(r.min ?? 0), max = bound(r.max ?? 100);
    if (max < min) [min, max] = [max, min];
    const s0 = +(r.step ?? 1), step = Number.isFinite(s0) && s0 > 0 ? bound(Math.max(s0, 0.000001)) : bound(1), n = scaled(v);
    if (n < min || n > max) return 'The value is outside the range.';
    if ((n - min) % step !== 0n) return 'The value is not on a step.';
    return null;
  }
  const cycles = {}, cyclePos = {}; // cycle keys: { target id, list } of the key that ran last, and its position in the list
  let muteKeys = ['mute']; // ids of the shortcuts whose command is builtin:mute; their state is the computer's

  // made-up OBS: streaming for a while, buttons and scenes work
  const dc = { muted: false, deaf: false, in: 'c1', sharing: null, chatIn: null, chatSeen: false, noteAt: now() - 60000, watched: {} }; // a fixed time, as the agent's notifications have
  // servers a widget shows the channels of, until when (DiscordMonitor.Watch): their channels are "read" too, and
  // the phone gets only how many are in one unless it is a favourite (DiscordFavorites.Shown)
  const dcWatched = (c, gid) => (dc.watched[gid] || 0) > now() && shownWidgets(c).some((w) => w.type === 'discord' && w.options?.channels !== false);
  const obs = { streamingSince: now() - 754e3, recordingSince: 0, paused: false, scene: 'Desk', mic: false };
  function obsState() {
    return { enabled: true, control: true, snapshot: {
      connected: true, error: null, streaming: !!obs.streamingSince, streamMs: obs.streamingSince ? now() - obs.streamingSince : 0,
      recording: !!obs.recordingSince, recordPaused: obs.paused, recordMs: obs.recordingSince ? now() - obs.recordingSince : 0,
      scene: obs.scene, scenes: ['Desk', 'Camera', 'Screen share', 'BRB'], micMuted: obs.mic, micName: 'Mic/Aux' } };
  }

  // made-up Home Assistant entities; switching flips them
  const ha = {
    'light.desk': { name: 'Desk lamp', state: 'on' }, 'light.ceiling': { name: 'Ceiling', state: 'off' },
    'switch.coffee': { name: 'Coffee machine', state: 'off' }, 'sensor.office_temperature': { name: 'Office', state: '21.4', unit: '°C', deviceClass: 'temperature' },
    'sensor.office_humidity': { name: 'Humidity', state: '43', unit: '%', deviceClass: 'humidity' }, 'binary_sensor.front_door': { name: 'Front door', state: 'off', deviceClass: 'door' },
    'lock.front_door': { name: 'Door lock', state: 'locked' }, 'scene.movie': { name: 'Movie night', state: 'scening' },
  };
  function haStates(ids) {
    const list = (ids.length ? ids : Object.keys(ha)).filter((id) => ha[id]).map((id) => ({ id, unit: null, deviceClass: null, icon: null, changed: now() - 6e5, ...ha[id] }));
    return { configured: true, error: null, entities: list };
  }
  function haToggle(id) {
    const e = ha[id];
    if (!e) return;
    if (id.startsWith('lock.')) e.state = e.state === 'locked' ? 'unlocked' : 'locked';
    else if (/^(light|switch)\./.test(id)) e.state = e.state === 'on' ? 'off' : 'on';
  }

  // made-up containers; start / stop / restart change them
  const containers = [
    { id: 'a1b2c3d4e5f6', name: 'shop-web-1', image: 'nginx:1.27', project: 'shop', state: 'running', status: 'Up 3 hours', health: null, cpu: 0.4, mem: '12MiB' },
    { id: 'b2c3d4e5f6a1', name: 'shop-api-1', image: 'node:22-alpine', project: 'shop', state: 'running', status: 'Up 3 hours (healthy)', health: 'healthy', cpu: 6.2, mem: '148MiB' },
    { id: 'c3d4e5f6a1b2', name: 'shop-db-1', image: 'postgres:17', project: 'shop', state: 'running', status: 'Up 3 hours', health: null, cpu: 1.1, mem: '86MiB' },
    { id: 'd4e5f6a1b2c3', name: 'shop-worker-1', image: 'node:22-alpine', project: 'shop', state: 'running', status: 'Up 12 minutes (unhealthy)', health: 'unhealthy', cpu: 31.5, mem: '402MiB' },
    { id: 'e5f6a1b2c3d4', name: 'redis', image: 'redis:7', project: null, state: 'exited', status: 'Exited (0) 2 days ago', health: null, cpu: null, mem: null },
  ];
  function docker() {
    const live = containers.map((c) => c.state === 'running' && c.cpu != null ? { ...c, cpu: Math.max(0.1, c.cpu * (0.8 + Math.random() * 0.4)) } : c);
    return { snapshot: { available: true, error: null, containers: live, updated: now() } };
  }

  // made-up calendar around the current time: one meeting is on now
  function calendar() {
    const day = new Date(new Date().toDateString()).getTime(), H = 3600e3, M = 60e3, t = now();
    // an opaque id per event, so the open endpoint can refuse an unknown one; from the title alone, as some of these
    // events start relative to now
    const evId = (title) => { let hsh = 5381; for (const ch of title) hsh = ((hsh << 5) + hsh + ch.codePointAt(0)) >>> 0; return 'e' + hsh.toString(16); };
    // the work calendar is published, so its events carry their own page; a personal export has none
    const ev = (title, start, mins, cal, color, location, allDay = false, url = null) => ({ title, start, end: start + mins * M, allDay, location, calendar: cal, color, id: evId(title), url });
    const work = '#60a5fa', home = '#34d399';
    const utcDay = (n) => { const d = new Date(); return Date.UTC(d.getFullYear(), d.getMonth(), d.getDate() + n); };
    return { updated: t - 4 * M, errors: [], events: [
      ev('Design review', t - 20 * M, 45, 'Work', work, 'Room 4', false, 'https://work.example/events/design-review'),
      ev('1:1 with Sam', t + 90 * M, 30, 'Work', work, null, false, 'https://work.example/events/1-1-with-sam'),
      ev('Gym', day + 18.5 * H, 60, 'Personal', home, null),
      ev('Release day', utcDay(1), 24 * 60, 'Work', work, null, true, 'https://work.example/events/release-day'),
      ev('Sprint planning', day + 33.5 * H, 60, 'Work', work, 'Big room', false, 'https://work.example/events/sprint-planning'),
      ev('Lunch with Alex', day + 36 * H, 60, 'Personal', home, 'Noodle bar'),
      ev('Dentist', day + 2 * 24 * H + 10 * H, 45, 'Personal', home, null),
    ].sort((a, b) => a.start - b.start) };
  }

  function quotas() {
    const n = now();
    return { providers: [
      { id: 'claude', name: 'Claude', plan: 'Max 5x', updatedAt: n - 120e3, extra: '', error: null, codex: null, source: 'local', limits: [
        { label: '5-hour session', percent: 34, resetsAt: n + 2.6 * 3600e3, windowSec: 18000 },
        { label: 'Weekly', percent: 52, resetsAt: n + 3.2 * 86400e3, windowSec: 604800 },
        { label: 'Weekly · Fable', percent: 9, resetsAt: n + 3.2 * 86400e3, windowSec: 604800 }] },
      { id: 'codex', name: 'Codex', plan: 'Pro', updatedAt: n - 300e3, extra: 'Credits: 1,250', error: null, source: 'local',
        codex: { model: 'Demo coding model', effort: 'high', totalTokens: 187000, totalInput: 150000, totalOutput: 37000, totalCached: 90000, totalReasoning: 12000, lastInput: 42000, contextWindow: 256000 }, limits: [
        { label: '5-hour session', percent: 12, resetsAt: n + 4.1 * 3600e3, windowSec: 18000 },
        { label: 'Weekly', percent: 27, resetsAt: n + 5.5 * 86400e3, windowSec: 604800 }] },
      { id: 'grok', name: 'Grok', plan: 'SuperGrok', updatedAt: n - 90e3, extra: 'Grok Build 28% · Grok Chat 13%', error: null, codex: null, source: 'local', limits: [
        { label: 'Weekly', percent: 41, resetsAt: n + 4.2 * 86400e3, windowSec: 604800 }] },
      { id: 'vibe', name: 'Mistral Vibe', plan: 'Pro', updatedAt: n - 60e3, extra: null, error: null, codex: null, source: 'local', limits: [
        { label: 'Monthly budget', percent: 65.5, resetsAt: n + 25 * 86400e3, windowSec: 2592000 }] },
      // off by default, so it shows only where a widget or the shared list picks Ollama
      { id: 'ollama', name: 'Ollama', plan: '$14.50 left', updatedAt: n - 150e3, extra: 'Purchased $25.00', error: null, codex: null, source: 'local', limits: [
        { label: 'Monthly', percent: 27.5, resetsAt: n + 18 * 86400e3, windowSec: 2592000 }] },
      // off by default, so it shows only where a widget or the shared list picks Z.ai
      { id: 'zai', name: 'Z.ai', plan: 'pro', updatedAt: n - 120e3, extra: null, error: null, codex: null, source: 'local', limits: [
        { label: '5-hour', percent: 42.5, resetsAt: n + 3.4 * 3600e3, windowSec: 18000 },
        { label: 'Weekly', percent: 8.1, resetsAt: n + 2.1 * 86400e3, windowSec: 604800 }] },
      // off by default, so it shows only where a widget or the shared list picks MiniMax
      { id: 'minimax', name: 'MiniMax', plan: 'Max', updatedAt: n - 110e3, extra: 'M2.1', error: null, codex: null, source: 'local', limits: [
        { label: '5-hour', percent: 17.5, resetsAt: n + 3.4 * 3600e3, windowSec: 18000 },
        { label: 'Weekly', percent: 9, resetsAt: n + 2.1 * 86400e3, windowSec: 604800 }] },
      // off by default, so it shows only where a widget or the shared list picks Cline
      { id: 'cline', name: 'Cline', plan: '$12.40 left', updatedAt: n - 130e3, extra: 'Pro', error: null, codex: null, source: 'local', limits: [] },
      // off by default, so it shows only where a widget or the shared list picks OpenCode Go
      { id: 'opencodego', name: 'OpenCode Go', plan: 'Go', updatedAt: n - 100e3, extra: null, error: null, codex: null, source: 'local', limits: [
        { label: '5-hour', percent: 5, resetsAt: n + 1.2 * 3600e3, windowSec: 18000 },
        { label: 'Weekly', percent: 7, resetsAt: n + 2.4 * 86400e3, windowSec: 604800 },
        { label: 'Monthly', percent: 33, resetsAt: n + 9.5 * 86400e3, windowSec: 2592000 }] },
    ] };
  }

  function work() {
    const n = now();
    const s = (i, tool, name, status, mins, waitingFor = null) => ({ id: `${tool}:${i}`, tool, name, project: name, status, waitingFor, since: n - mins * 60e3, startedAt: n - 3 * 3600e3,
      pid: 4000 + i * 211, outcome: null, model: null, effort: null, totalTokens: null, inputTokens: null, outputTokens: null, cachedInputTokens: null, reasoningTokens: null,
      lastInputTokens: null, contextWindow: null, lastTool: null, turnStartedAt: null,
      ...(tool === 'codex' || tool === 'grok' ? { model: tool === 'grok' ? 'grok-demo' : 'Demo coding model', effort: 'high', totalTokens: 187000, inputTokens: 150000, outputTokens: 37000, cachedInputTokens: 90000, reasoningTokens: 12000, lastInputTokens: 42000, contextWindow: 256000, lastTool: 'read', turnStartedAt: n - 45000 } : {}) });
    const pr = (repo, number, title, ci = null, review = null, draft = false, author = null) => ({ repo, number, title, ci, review, draft, author, updated: n - (number % 9 + 1) * 3600e3 });
    // workbuddy rows carry the agent's own freshness (heartbeat and recent, judged on the
    // computer's clock): the lost-feed row shows the stale badge
    const wb = (i, name, status, mins, outcome = null, stale = false) => ({ ...s(i, 'workbuddy', name, status, mins),
      outcome, heartbeat: n - (stale ? 120e3 : 15e3), recent: !stale });
    return {
      sessions: [{ ...s(15, 'hermes', 'e-commerce', 'idle', 2), project: 'E-commerce Project', title: 'Chat Yahpos!', model: 'upstage/solar-mini-4-5:free', totalTokens: 21561653, inputTokens: 20683275, outputTokens: 878378, cachedInputTokens: 411855616, reasoningTokens: 514807 },
        s(1, 'claude', 'api-gateway', 'busy', 4), s(2, 'claude', 'docs-site', 'waiting', 2, 'approve a file edit'), s(3, 'codex', 'mobile-app', 'busy', 11),
        s(4, 'claude', 'infra', 'shell', 1), s(5, 'claude', 'blog-engine', 'idle', 38), s(6, 'codex', 'data-pipeline', 'idle', 74), s(7, 'claude', 'design-system', 'idle', 125),
        s(8, 'cursor', 'phonebox', 'busy', 3), s(9, 'cursor', 'fueltrack', 'idle', 1), s(10, 'antigravity', 'phonebox', 'busy', 2), s(11, 'grok', 'desk-widget', 'busy', 6),
        { ...s(16, 'dsh', 'phonebox', 'busy', 2), title: 'Fix the build', model: 'deepseek-flash', effort: 'high', totalTokens: 30800, inputTokens: 15400, outputTokens: 246, cachedInputTokens: 15100, reasoningTokens: 0, contextWindow: 256000, lastTool: 'pwsh' },
        wb(12, 'workbuddy-host', 'completed', 5, 'completed'), wb(13, 'night-build', 'failed', 22, 'failed'),
        wb(14, 'lost-feed', 'unknown', 4, null, true)],
      github: { user: 'octocat', notifications: 7, error: null, updatedAt: n - 90e3,
        reviewRequests: [pr('acme/api', 412, 'Rate limiter for public endpoints', null, null, false, 'hubot'), pr('acme/web', 1288, 'Dark mode for the dashboard', null, null, false, 'monalisa'),
          pr('acme/infra', 77, 'Move staging to a new region', null, null, false, 'hubot')],
        myPrs: [pr('acme/api', 409, 'Cache user sessions in Redis', 'SUCCESS', 'APPROVED'), pr('acme/web', 1281, 'Faster image uploads', 'PENDING'),
          pr('acme/cli', 53, 'New "deploy" command', 'FAILURE', 'CHANGES_REQUESTED'), pr('acme/docs', 210, 'Getting started rewrite', null, null, true)],
        // the newest unread notifications (GitHubMonitor.ParseNotifications); the bell counts all of them
        notificationItems: [
          { repo: 'acme/web', title: 'Dark mode for the dashboard', type: 'PullRequest', reason: 'review_requested', number: 1288, updated: n - 4 * 60e3 },
          { repo: 'acme/api', title: 'Deploy failed on main', type: 'CheckSuite', reason: 'ci_activity', number: 0, updated: n - 20 * 60e3 },
          { repo: 'acme/cli', title: 'Crash when the config file is empty', type: 'Issue', reason: 'mention', number: 61, updated: n - 3 * 3600e3 }],
        counters: {
          toReview: { me: 3, team: 2, available: true },
          myPrs: 4,
          needsMe: { changesRequested: 1, unansweredThreads: 1 },
          ciFailed: 1,
          mentions: 2
        } },
      // the same hook state and approval switch the settings page's demo shows (/api/workbuddy/hook, the defaults)
      // plus the usage aggregates the details panel draws (showUsage on: today, this month, the busiest models)
         hermes: { online: true, titles: true, agents: [
         { name: 'arquitecto', status: 'idle', tokens: 412000, cost: 1.24, sessions: 12, lastActive: now() - 3 * 3600e3, model: 'upstage/solar-mini-4-5:free' },
         { name: 'backend', status: 'busy', tokens: 187000, cost: 0.52, sessions: 5, lastActive: now() - 40e3, model: 'upstage/solar-mini-4-5:free' },
         { name: 'frontend', status: 'idle', tokens: 96000, cost: 0.28, sessions: 3, lastActive: now() - 12 * 3600e3, model: 'upstage/solar-mini-4-5:free' },
         { name: 'qa', status: 'offline', tokens: 12000, cost: 0.03, sessions: 1, lastActive: now() - 5 * 86400e3, model: null },
         { name: 'docs', status: 'idle', tokens: 54000, cost: 0.15, sessions: 2, lastActive: now() - 26 * 3600e3, model: 'upstage/solar-mini-4-5:free' },
       ], boards: [{ slug: 'yahpos', name: 'YAHPOS E-commerce', icon: '☿', color: '#a78bfa', counts: { todo: 25, blocked: 35, done: 188 }, tasks: [
         { id: 't1', status: 'blocked', title: 'Fix checkout race condition', assignee: 'backend', priority: 3 },
         { id: 't2', status: 'blocked', title: 'Update payment provider SDK', assignee: 'backend', priority: 2 },
         { id: 't3', status: 'todo', title: 'Add product search filters', assignee: 'frontend', priority: 2 },
         { id: 't4', status: 'todo', title: 'Write API documentation', assignee: 'docs', priority: 1 },
         { id: 't5', status: 'done', title: 'Set up CI pipeline', assignee: 'infra', priority: 2 },
         { id: 't6', status: 'done', title: 'Design system tokens', assignee: 'frontend', priority: 1 },
       ] }] },
       workbuddy: { installed: false, approvals: false, sessions: true, usage: {
        today: { calls: 876, tokens: 100371128, credit: 2.5 },
        month: { calls: 12854, tokens: 1204823119, credit: 28.4 },
        models: [
          { name: 'glm-5.3-flash', calls: 22793, tokens: 3555574468, credit: 1.67 },
          { name: 'claude-sonnet-4-5', calls: 6102, tokens: 402118773, credit: 12.4 },
          { name: 'gpt-5.2-codex', calls: 3811, tokens: 187330412, credit: 9.9 }] } },
    };
  }

  const PROCS = [['code', 'Visual Studio Code', 9, 6.2, 2100], ['chrome', 'Google Chrome', 14, 4.8, 3400], ['node', 'Node.js', 6, 3.9, 1200],
    ['claude', 'Claude', 7, 2.7, 1800], ['docker', 'Docker Desktop', 4, 2.1, 2600], ['spotify', 'Spotify', 5, 1.4, 420], ['discord', 'Discord', 6, 1.1, 610],
    ['explorer', 'Windows Explorer', 3, 0.9, 380], ['obs64', 'OBS Studio', 1, 0.8, 520], ['slack', 'Slack', 5, 0.6, 700], ['steam', 'Steam', 3, 0.4, 340],
    ['onedrive', 'Microsoft OneDrive', 1, 0.3, 120], ['python', 'Python', 2, 0.3, 160], ['figma', 'Figma', 3, 0.2, 640]];
  const DEMO_APPS = ['Calculator', 'Calendar', 'Figma', 'Finder', 'Mail', 'Maps', 'Music', 'Notes', 'OBS', 'Photos', 'Safari', 'Slack',
    'Spotify', 'System Settings', 'Terminal', 'Visual Studio Code', 'Xcode', 'Zoom']
    .map((name, i) => ({ id: 'demo-app-' + i, name, hue: (i * 47) % 360 }));
  // Group by app (the agent's ?group=app, #1659): helper processes (name, count, CPU, MB) that belong to an app of the list
  // above, and the app each program of the list belongs to; the rest stays one row per program
  const PROC_HELPERS = { chrome: [['Google Chrome Helper (Renderer)', 11, 3.1, 1500], ['Google Chrome Helper (GPU)', 1, 0.9, 410]],
    code: [['Code Helper (Renderer)', 6, 2.2, 900], ['Code Helper (Plugin)', 2, 0.4, 260]], slack: [['Slack Helper', 3, 0.3, 280]] };
  const PROC_APP = { chrome: 'Google Chrome', code: 'Visual Studio Code', slack: 'Slack', claude: 'Claude' };
  const appRows = () => {
    const rows = new Map();
    for (const [name, title, count, cpu, memMb] of PROCS) {
      const own = PROC_APP[name], key = own ? 'app:' + own : name, row = rows.get(key) || { name: key, title: own || title, count: 0, cpu: 0, memMb: 0, locked: name === 'explorer', hasIcon: false };
      row.count += count; row.cpu += cpu; row.memMb += memMb;
      for (const [, n, c, m] of PROC_HELPERS[name] || []) { row.count += n; row.cpu += c; row.memMb += m; }
      rows.set(key, row);
    }
    return [...rows.values()].map((r) => ({ ...r, cpu: Math.round(r.cpu * rnd(0.8, 1.2) * 10) / 10 })).sort((a, b) => b.cpu - a.cpu);
  };
  const procs = (byApp) => {
    const groups = byApp ? appRows() : PROCS.map(([name, title, count, cpu, memMb]) =>
      ({ name, title, count, cpu: Math.round(cpu * rnd(0.8, 1.2) * 10) / 10, memMb, locked: name === 'explorer', hasIcon: false }));
    return { total: 312, groupCount: byApp ? groups.length : 141, groups };
  };
  function procDetail(name, byApp) {
    const app = name.startsWith('app:') ? name.slice(4) : null;
    // an app's processes: its programs from the list and their helpers, each with its own name
    const members = app ? PROCS.filter((x) => PROC_APP[x[0]] === app).flatMap((x) => [[x[1], x[2], x[3], x[4], x[0]], ...(PROC_HELPERS[x[0]] || []).map(([n, c, u, m]) => [n, c, u, m, null])]) : [];
    if (app) {
      const instances = members.flatMap(([own, count, cpu, memMb]) => Array.from({ length: count }, (_, i) => ({
        pid: 5000 + i * 11 + own.length * 100, cpu: Math.round((cpu / count) * 10) / 10, memMb: Math.round(memMb / count), startedAt: now() - (i + 1) * 900e3,
        locked: false, session: null, window: null, args: i ? '--type=renderer' : null, name: own })));
      return { name, title: app, locked: false, instances };
    }
    const p = PROCS.find((x) => x[0] === name) || PROCS[0];
    return { name: p[0], title: p[1], locked: p[0] === 'explorer', instances: Array.from({ length: p[2] }, (_, i) => ({
      pid: 4100 + i * 37, cpu: Math.round((p[3] / p[2]) * 10) / 10, memMb: Math.round(p[4] / p[2]), startedAt: now() - (i + 1) * 1800e3,
      locked: p[0] === 'explorer', session: p[0] === 'claude' && i < 3 ? ['api-gateway', 'docs-site', 'infra'][i] : null, window: null, args: i ? '--type=renderer' : null,
      ...(byApp ? { name: p[0] } : {}) })) };
  }

  const ART = 'data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 300 300"><defs>' +
    '<linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ff5f6d"/><stop offset=".55" stop-color="#7b2ff7"/><stop offset="1" stop-color="#12c2e9"/></linearGradient>' +
    '<radialGradient id="s" cx=".5" cy=".42" r=".5"><stop offset="0" stop-color="#ffd86f"/><stop offset="1" stop-color="#ff6f61"/></radialGradient></defs>' +
    '<rect width="300" height="300" fill="url(#g)"/><circle cx="150" cy="130" r="70" fill="url(#s)"/><rect y="170" width="300" height="130" fill="#1b1037" opacity=".85"/>' +
    '<g stroke="#ff6fd8" stroke-width="3" opacity=".9">' + Array.from({ length: 9 }, (_, i) => `<line x1="0" y1="${180 + i * 14}" x2="300" y2="${180 + i * 14}"/>`).join('') +
    Array.from({ length: 13 }, (_, i) => `<line x1="150" y1="170" x2="${-300 + i * 75}" y2="300"/>`).join('') + '</g></svg>');

  // ---- router
  // id, two colours, and the file name the caption shows (like the agent: no folder, no extension)
  const DEMO_PHOTOS = [['ph1', '#f97316', '#7c3aed', 'IMG_2041'], ['ph2', '#0ea5e9', '#22c55e', 'Harbour walk 2024-06-14'], ['ph3', '#ec4899', '#facc15', 'DSC_0187'], ['ph4', '#14b8a6', '#1e3a8a', 'Lake at dusk']];
  // headlines as the agent sends them: no links, the phone opens one by its id
  const DEMO_FEEDS = () => [
    ['f1', 'A tiny e-ink weather station that runs for a year on one charge', 'Hackaday', 18],
    ['f2', 'Rust 2.0 roadmap: what changes for async code', 'Tech news', 47],
    ['f3', 'Why old phones make great desk dashboards', 'Blog', 95],
    ['f4', 'The James Webb telescope finds water in a young planetary system', 'Science', 160],
    ['f5', 'Ten keyboard shortcuts that save an hour a week', 'Tech news', 240],
    ['f6', 'Inside the factory that still makes film cameras', 'Hackaday', 420],
  ].map(([id, title, source, min]) => ({ id, title, source, published: now() - min * 60_000, openable: true }));
  // made-up words for the made-up first song, one line every few seconds (the Synced lyrics widget)
  const DEMO_LYRICS = [[0, ''], [8, 'Wires hum beneath the city glow'], [14, 'Every signal finds the way back home'], [21, 'Midnight circuit, keep me running'],
    [28, 'Static lights are slowly coming'], [36, ''], [44, 'Tracing streets in amber and in blue'], [51, 'Every window flickers into view'],
    [58, 'Midnight circuit, hold the current'], [65, 'Hearts in phase and nothing distant'], [73, 'Ooh, the line is open'], [80, 'Ooh, the night is spoken'],
    [88, ''], [96, 'Low tide lights across the harbour wall'], [103, 'Echoes answer every time I call'], [110, 'Midnight circuit, keep me running'],
    [117, 'Static lights are slowly coming'], [125, 'Midnight circuit'], [132, 'Keep me running'], [140, '']];
  // "pageId/widgetId", or "pageId/stackId:cardId" for a Smart Stack card (PanelWidgets.Find)
  const panelWidget = (c, key, type) => (c.pages || []).filter((p) => p.enabled !== false).flatMap((p) => (p.widgets || []).flatMap((w) =>
    // card-<i> counts every card, disabled ones too, like StackWidgets.Children and stack.js
    [[`${p.id}/${w.id}`, w], ...(w.type === 'stack' ? (w.options?.widgets || []).map((x, i) => [x, i]).filter(([x]) => x.enabled !== false)
      .map(([x, i]) => [`${p.id}/${w.id}:${x.id || `card-${i}`}`, x]) : [])]))
    .find(([k, w]) => w.type === type && k === key)?.[1];
  // like CameraFeeds.Controls: a Camera widget with "control" on this computer's desktop, while the screen switch is on
  const demoScreenControl = (c, key) => {
    const w = panelWidget(c, key, 'camera');
    return !!w && w.options?.control === true && c.cameras?.desktop === true
      && (c.cameras?.sources || []).some((s) => s.id === w.options?.camera && s.kind === 'desktop');
  };
  const consoleWidget = (c, key) => panelWidget(c, key, 'app-console');
  const DEMO_CONSOLE = { id: 'photoshop', label: 'Photoshop', keys: ['Brush', 'Eraser', 'Undo', 'Redo', 'Zoom in', 'Zoom out', 'Fit', 'Save'],
    dial: { left: true, right: true, press: true } };
  const json = (o, status = 200, headers = {}) => new Response(JSON.stringify(o), { status, headers: { 'Content-Type': 'application/json; charset=utf-8', ...headers } });
  const parse = (body) => { if (body == null || body === '') return null; try { return JSON.parse(body); } catch (_) { return String(body); } };

  // Control Deck preview data only. Native integrations live in the desktop agent.
  const deck = {
    platform: 'windows', hardwareLoading: false, mediaError: null, ducking: false, sleep: [],
    audio: { available: true, error: null, defaults:{'output:0':'speaker','output:1':'speaker','output:2':'speaker','input:0':'mic','input:1':'mic','input:2':'mic'}, devices: [
      { id: 'speaker', name: 'Desk speakers', direction: 'output', default: true, volume: 42, muted: false, peak: .45, channels: 2, canControl: true, channelVolumes:[42,42] },
      { id: 'headphones', name: 'Headphones', direction: 'output', default: false, volume: 60, muted: false, peak: .2, channels: 2, canControl: true, channelVolumes:[60,60] },
      { id: 'mic', name: 'Desk microphone', direction: 'input', default: true, volume: 75, muted: true, peak: .15, channels: 1, canControl: true, channelVolumes: null },
    ], sessions: [
      { id: 'spotify', name: 'Spotify', pid: 101, deviceId: 'speaker', volume: 65, muted: false, peak: .55 },
      { id: 'browser', name: 'Browser', pid: 102, deviceId: 'speaker', volume: 30, muted: false, peak: .25 },
    ] },
    media: [
      { id: 'spotify', name: 'Spotify', title: 'Midnight Circuit', artworkId: '11223344556677889900aabbccddeeff', playing: true, position: 61000, duration: 214000, canSeek: true, canShuffle: true, canRepeat: true, shuffle: false, repeat: 'None' },
      { id: 'browser', name: 'Browser', title: 'Engineering session', playing: false, position: 10000, duration: 600000, canSeek: true, canShuffle: false, canRepeat: false, shuffle: false, repeat: 'None' },
    ],
    monitors: [{ id: 'display', name: 'Desk display', brightness: 60, width: 2560, height: 1440, hz: 144 }],
    powerPlans: [{ id: 'balanced', name: 'Balanced', kind: 'power-plan', state: 'Active', available: true }, { id: 'performance', name: 'High performance', kind: 'power-plan', state: 'Available', available: true },
      { id: 'saver', name: 'Power saver', kind: 'power-plan', state: 'Available', available: true }], midi: [],
  };
  const actionState = {}; // what a configured control last did: "Running", "Finished", "Stopped"…
  // the agent's audio backend: Windows Core Audio, Core Audio on macOS (every device, no application streams, no
  // per-channel volume), or pactl on Linux (__demoPulse); otherwise the system output only
  const macDeckAudio = () => window.__demoOs === 'macos';
  // a monitor's speakers on macOS: listed, can be the default output, but with no volume the Mac can set
  const macDisplay = { id: 'display-audio', name: 'Desk display', direction: 'output', default: false, volume: 100, muted: false, peak: 0, channels: 1, canControl: false };
  // a conference microphone on macOS with a mute but no volume: its mute works, it has no volume to set
  const macMic = { id: 'conference-mic', name: 'Conference microphone', direction: 'input', default: false, volume: 100, muted: false, peak: 0, channels: 1, canControl: true, hasVolume: false };
  const basicDeckAudio = () => !['windows', 'macos'].includes(window.__demoOs || 'windows') && !window.__demoPulse;
  // every device the agent lists: on macOS also the display and the conference microphone, so state, the device and
  // default commands, push-to-talk, the bulk mutes and "Unmute microphones" all see the same ones
  const deckDevices = () => macDeckAudio() ? [...deck.audio.devices, macDisplay, macMic] : deck.audio.devices;
  // AudioEqualizer: a ten-band equalizer on the computer's PipeWire; elsewhere the agent only says it is unavailable
  const eq = { enabled: !!window.__demoEqOn, freqs: [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000], gains: new Array(10).fill(0) };
  const equalizerState = () => (window.__demoOs || 'windows') === 'linux'
    ? { available: true, enabled: eq.enabled, error: null, freqs: eq.freqs, gains: eq.gains, limit: 12 }
    : { available: false, enabled: false, error: 'The equalizer is available on Linux only', freqs: eq.freqs, gains: eq.gains, limit: 12 };
  async function deckState() {
    const c = await config(), controls = c.controls || {};
    // the output device follows the computer's volume, and the first player is the one in /api/state
    Object.assign(deck.audio.devices[0], { volume: audio.volume, muted: audio.muted });
    Object.assign(deck.media[0], { title: TRACKS[player.track][0], playing: player.playing, position: position(), duration: TRACKS[player.track][3] });
    // like PortableDeckNative without pactl (macOS, or Linux without it): only the system output, no app sessions, no
    // microphones. With pactl (__demoPulse) Linux reports every device and application stream, as Windows does; once
    // pactl has answered, a sound server that stops answering (__demoPulse = 'down') makes audio unavailable.
    const portable = basicDeckAudio();
    const deckAudio = window.__demoPulse === 'down' ? { available: false, error: 'The sound server did not answer (pactl)', devices: [], sessions: [] }
      : portable ? { ...deck.audio, sessions: [], devices: [{ id: 'default', name: 'System output', direction: 'output',
        default: true, volume: audio.volume, muted: audio.muted, peak: 0, channels: 1, canControl: true }] }
      : macDeckAudio() ? { ...deck.audio, sessions: [], devices: deckDevices().map(d => ({ ...d, peak: 0, channels: 1, channelVolumes: null })) }
      : deck.audio;
    const platform = window.__demoOs || deck.platform;
    const canRouteApplications = platform === 'windows' || (platform === 'linux' && !!window.__demoPulse && deckAudio.available);
    // ControlDeck.MarkHidden
    const hidden = Array.isArray(controls.hiddenOutputs) ? controls.hiddenOutputs : [];
    const shownAudio = { ...deckAudio, devices: deckAudio.devices.map(d => (d.direction === 'output' && hidden.includes(d.id) ? { ...d, hidden: true } : d)) };
    // Settings › Now playing (#1826): a player that doesn't count is marked, so a remote with no player chosen passes it by
    const apps = c.mediaApps?.mode === 'only' || c.mediaApps?.mode === 'except' ? (c.mediaApps.apps || []).map((a) => String(a).toLowerCase()) : [];
    // by the deck's id and name, and by the key the demo's /api/media/apps offers for the same player
    const offered = { spotify: 'spotify.exe', browser: 'chrome' };
    const counts = (p) => !apps.length || (c.mediaApps.mode === 'only') === [p.id, p.name, offered[p.id]].some((n) => n && apps.includes(n.toLowerCase()));
    const shownMedia = deck.media.map((p) => ({ ...p, counts: counts(p) }));
    return { ...deck, media: shownMedia, platform, audio: shownAudio, canRouteApplications, allowListening: !!controls.allowListening, allowPower: !!controls.allowPower,
      // ControlDeck.Describe / DescribeShortcut: ids, labels and kinds only
      actions: (controls.actions || []).filter((a) => a.enabled !== false).map((a) => ({ id: a.id, name: a.label, kind: a.kind, state: actionState[a.id] ?? (/^(app|project|shortcut|focus)$/.test(a.kind) ? (c.shortcuts.some((x) => x.id === a.target) ? 'Ready' : 'Shortcut is missing') : null),
        available: !/^(app|project|shortcut|focus)$/.test(a.kind) || c.shortcuts.some((x) => x.id === a.target) })),
      shortcuts: (c.shortcuts || []).map((x) => ({ id: x.id, name: x.label, kind: { 'builtin:keys': 'keys', 'builtin:text': 'text', 'builtin:macro': 'macro' }[x.cmd] || (String(x.cmd).startsWith('builtin:') ? 'shortcut' : 'app'), state: null, available: true })),
      profiles: (controls.profiles || []).map((x) => ({ id: x.id, name: x.label, kind: 'profile', state: null, available: true })),
      micsToUnmute: portable ? 0 : deckDevices().filter((d) => d.direction === 'input' && deckReopen.has(d.id)).length,
      equalizer: equalizerState() };
  }
  const deckLeases = new Map();
  // MicrophoneLeases: one original mute state per microphone, put back when its last hold ends, so overlapping holds
  // on the same microphone don't take each other's opening for the state to go back to
  const deckHeld = new Map();
  // ControlDeck._micsToReopen (#645): the microphones panic or "Mics off" closed while they were open; a held
  // push-to-talk key's own opening does not count, like MicrophoneLeases.AbandonAll's originals
  const deckReopen = new Set();
  const closeMics = () => {
    const held = new Map([...deckHeld].map(([id, h]) => [id, h.muted]));
    deckLeases.clear(); deckHeld.clear();
    deckDevices().filter((d) => d.direction === 'input' && d.canControl !== false).forEach((d) => {
      if (!(held.has(d.id) ? held.get(d.id) : d.muted)) deckReopen.add(d.id);
      d.muted = true;
    });
  };
  // one made-up OBS behind both the OBS widget (/api/obs) and the Control Deck's OBS widgets (/api/controls/obs)
  const deckObsExtra = { inputs: [{ id: 'Desktop Audio', name: 'Desktop Audio', volume: 70, muted: false }, { id: 'Mic/Aux', name: 'Mic/Aux', volume: 80, muted: false }],
    sources: { Desk: [{ id: 1, name: 'Webcam', enabled: true }, { id: 2, name: 'Screen capture', enabled: true }, { id: 3, name: 'Lower third', enabled: false }],
      Camera: [{ id: 4, name: 'Webcam', enabled: true }], 'Screen share': [{ id: 5, name: 'Screen capture', enabled: true }], BRB: [{ id: 6, name: 'Be right back card', enabled: true }] },
    transitions: [{ transitionName: 'Fade', transitionKind: 'fade_transition' }, { transitionName: 'Cut', transitionKind: 'cut_transition' }], transition: 'Fade', duration: 300, replayActive: false, cameraActive: false };
  function deckObsState() {
    const o = obsState().snapshot, x = deckObsExtra;
    x.inputs[1].muted = obs.mic; // the microphone the OBS widget mutes
    return { connected: true, scene: o.scene, scenes: o.scenes, inputs: x.inputs, sources: x.sources[o.scene] || [], streaming: o.streaming, recording: o.recording, recordPaused: o.recordPaused,
      streamMs: o.streamMs, recordMs: o.recordMs, transitions: x.transitions, transition: x.transition, duration: x.duration, replayAvailable: true, replayActive: x.replayActive, cameraAvailable: true, cameraActive: x.cameraActive };
  }
  function obsAct(action, scene) {
    if (action === 'stream') obs.streamingSince = obs.streamingSince ? 0 : now();
    else if (action === 'record') { obs.recordingSince = obs.recordingSince ? 0 : now(); obs.paused = false; }
    else if (action === 'pause') { if (obs.recordingSince) obs.paused = !obs.paused; }
    else if (action === 'mic') obs.mic = !obs.mic;
    else if (action === 'scene') { if (obsState().snapshot.scenes.includes(scene)) obs.scene = scene; }
    else return false;
    return true;
  }
  const spotifyId = (i) => 'spotify:track:' + String(i).padStart(22, '0');
  const spotifyTrack = (i) => ({ id: spotifyId(i), name: TRACKS[i][0], artist: TRACKS[i][1], image: 'https://i.scdn.co/image/demo' + i });
  // the queue widget's player buttons: shuffle, repeat (off, context, track) and the songs liked in this demo
  const spotifyModes = { shuffle: false, repeat: 'off', liked: new Set() };
  const deckSpotify = () => ({ connected: true, current: spotifyTrack(player.track), playing: player.playing,
    queue: TRACKS.map((_, i) => i).filter((i) => i !== player.track).map(spotifyTrack),
    shuffle: spotifyModes.shuffle, repeat: spotifyModes.repeat, liked: spotifyModes.liked.has(player.track) });
  // Jellyfin: made-up titles in the shape the agent sends them (JellyfinMonitor); ids are 32 hex digits
  const jfId = (n) => n.toString(16).padStart(32, '0');
  const JF_USERS = [{ id: jfId(0xa1), name: 'Ada' }, { id: jfId(0xa2), name: 'Linus' }];
  // the demo's containers with a picture, and its colour
  const UNRAID_ICONS = { database: '#3b6ea8', downloads: '#2f8f6b', streaming: '#c98a1b', web: '#7a55b8' };
  const jfMovie = (n, title, year, progress = null) => ({ id: jfId(n), title, name: null, season: null, episode: null, year, progress, poster: jfId(n), tag: 'p' + n });
  const jfEpisode = (n, series, title, name, season, episode, progress = null) => ({ id: jfId(n), title, name, season, episode, year: null, progress, poster: jfId(series), tag: 'p' + series });
  const jfSame = (a, b) => { const u = (x) => { try { const y = new URL(x); return y.origin + y.pathname.replace(/\/+$/, ''); } catch (_) { return ''; } }; return u(a) === u(b); };
  // what JellyfinConfig.ParseServer and UsableKey accept: https, or http to a local address or a name; letters and digits
  const jfServer = (text) => {
    const s = String(text ?? '').trim();
    let u;
    try { u = new URL(s); } catch (_) { return false; }
    if (!/^https?:\/\//i.test(s) || /[\s?#\\]/.test(s) || s.length > 2048 || u.username || u.password) return false;
    const ip = /^\[/.test(u.hostname) ? /^\[(::1\]|f[cd]|fe[89ab])/i.test(u.hostname)
      : !/^[\d.]+$/.test(u.hostname) || /^(127|10|192\.168|169\.254|172\.(1[6-9]|2\d|3[01]))\./.test(u.hostname);
    return u.protocol === 'https:' || ip;
  };
  const jfKey = (key) => /^[a-z0-9]{1,128}$/i.test(String(key).trim());
  const jfState = (c) => {
    const none = { errorKind: null, userError: null, playing: [], resume: [], latest: [] };
    const j = c.jellyfin || { enabled: true, url: 'http://192.168.1.10:8096', apiKey: 'demo', userId: JF_USERS[0].id };
    const on = shownWidgets(c).filter((w) => w.type === 'jellyfin');
    if (!j.enabled || !on.length) return { state: 'off', ...none };
    if (!j.url || !j.apiKey) return { state: 'setup', ...none };
    const wants = (k) => on.some((w) => w.options?.[k] !== false);
    const lists = wants('resume') || wants('latest');
    const userError = !lists ? null : !j.userId ? 'none' : JF_USERS.some((u) => u.id === j.userId) ? null : 'unknown';
    const position = 1800 + Math.floor(now() / 1000) % 600;
    return { state: 'ok', errorKind: null, userError,
      playing: !wants('playing') ? [] : [{ item: jfEpisode(21, 20, 'Harbour Lights', 'The Long Tide', 2, 5, position / 31.2), user: 'Linus', device: 'Living room TV', paused: false, position, duration: 3120 }],
      resume: !wants('resume') || userError ? [] : [jfMovie(31, 'The Paper Comet', 2023, 62), jfEpisode(42, 40, 'Northern Line', 'Signals', 1, 3, 18), jfEpisode(51, 50, 'Small Gardens', 'Frost', 4, 1)],
      latest: !wants('latest') || userError ? [] : [jfMovie(61, 'Glass Mountain', 2026), jfEpisode(72, 70, 'Night Ferry', 'Crossing', 1, 8), jfMovie(63, 'A Quiet Orbit', 2025),
        jfEpisode(22, 20, 'Harbour Lights', 'Low Water', 2, 6), jfMovie(65, 'Seven Lanterns', 2024), jfMovie(66, 'Copper Sky', 2026)] };
  };

  // Freebox: rates are bytes a second, the line's own speed bits a second, as the box gives them
  const freeboxHistory = (o) => ({ history: ['ports', 'temp'].includes(o?.history) ? o.history : 'net', period: ['hour', 'week'].includes(o?.period) ? o.period : 'day' });
  const freeboxDemo = (show, q, { ip, offline, near }, at) => {
    const wave = (s, base, swing) => Math.round(base + swing * (1 + Math.sin(at / 1000 / s)) / 2);
    const down = wave(9, 14e6, 46e6), up = wave(7, 1.2e6, 5e6);
    const line = { up: true, state: 'up', rateDown: down, rateUp: up, maxDown: 5e9, maxUp: 9e8 };
    const device = (name, type, link, d, u, signal = null, extra = {}) => ({ name, type, online: true, seen: at, link, down: d, up: u, bytesDown: (d || 0) * 5200, bytesUp: (u || 0) * 5200, signal, linkRate: link === 'wifi' ? 1200 : null, connected: 18_400, ...extra });
    if (show === 'connection') return { ...line, type: 'ethernet', media: 'ftth', bytesDown: 812.4e9, bytesUp: 96.1e9, ipv4: ip ? '203.0.113.42' : null, ipv6: ip ? '2001:db8:42::1' : null, fibre: { link: true, signal: true, rx: -17.4, tx: 2.1 } };
    if (show === 'devices') return { online: 7, total: 9, devices: [device('Living room TV', 'television', 'wifi', wave(9, 9e6, 30e6), 2e5, -52), device('Ada-PC', 'workstation', 'ethernet', wave(5, 2e6, 14e6), 9e5),
      device('Linus phone', 'smartphone', 'wifi', wave(4, 1e5, 2e6), 6e4, -61), device('Game console', 'vg_console', 'ethernet', 4e5, 3e4), device('Tablet', 'tablet', 'wifi', 0, 0, -70), device('Printer', 'printer', 'wifi', 0, 0, -66), device('NAS', 'nas', 'ethernet', 1200, 5e5),
      { ...device('Old laptop', 'laptop', null, null, null), online: false, seen: at - 9e6, bytesDown: null, bytesUp: null, linkRate: null, connected: null }, { ...device('Watch', 'watch', null, null, null), online: false, seen: at - 2e8, bytesDown: null, bytesUp: null, linkRate: null, connected: null }].filter((x) => x.online || offline) };
    if (show === 'ports') return { ports: [[1, 2500, 14e6, 9e5, 0, ['Ada-PC']], [2, 1000, 1200, 5e5, 3, ['NAS']], [3, 1000, 4e5, 3e4, 0, ['Game console']], [4, null, null, null, null, []]].map(([id, speed, d, u, errors, devices]) => ({ id, name: null, up: speed != null, speed, half: false, down: d, upload: u, errors, devices })) };
    if (show === 'wifi') return { enabled: true, bands: [['2d4g', 6, 20, 41, 13, 2, 1], ['5g', 44, 160, 12, 16, 3, 4]].map(([band, channel, width, busy, n, devices, step]) => ({ band, state: 'active', channel, width, busy, devices, networks: ['Home'], neighbors: 11,
      usage: Array.from({ length: n }, (_, i) => ({ channel: band === '5g' ? 36 + i * step : 1 + i, busy: (band === '5g' ? 36 + i * step : 1 + i) === channel ? busy : 8 + (i * 29) % 60 })), near: !near ? [] : [{ name: 'Neighbour', channel, signal: -71 }, { name: null, channel, signal: -83 }] })) };
    if (show === 'system') return { model: 'Freebox Pop', firmware: '4.9.6', uptime: 1_912_000, temps: [{ name: 'CPU', value: 58 }, { name: 'Switch', value: 49 }], fans: [{ name: 'Fan', value: 1620 }] };
    if (show === 'history') {
      const { history, period } = freeboxHistory(Object.fromEntries(q)), n = 120, span = { hour: 3600e3, day: 86400e3, week: 604800e3 }[period];
      const names = { net: ['rate_down', 'rate_up'], ports: ['rx_1', 'tx_1', 'rx_2', 'tx_2'], temp: ['cpum', 'sw'] }[history];
      return { history, period, times: Array.from({ length: n }, (_, i) => at - span + span * i / (n - 1)), series: names.map((name, k) => [name, Array.from({ length: n }, (_, i) => history === 'temp' ? 50 + k * -6 + 5 * Math.sin(i / 17) : Math.max(0, (k ? 4e6 : 4e7) * (1 + Math.sin(i / 9 + k)) * (1 + Math.sin(i / 23)) / 2))])
        .map(([name, values]) => ({ name, values, last: values[n - 1], peak: Math.max(...values) * (history === 'temp' ? 1 : 1.15) })) }; // a burst is higher than the mean the line shows
    }
    return { ...line, online: 7, uptime: 1_912_000, temp: 58, model: 'Freebox Pop' };
  };

  // Plex: queue item ids are digit strings, and a track carries no cover
  const plexId = (i) => String(9000 + i);
  const plexTrack = (i) => ({ id: plexId(i), name: TRACKS[i][0], artist: TRACKS[i][1] });
  const deckPlex = () => ({ connected: true, current: plexTrack(player.track), playing: player.playing, disallows: [],
    queue: TRACKS.map((_, i) => i).filter((i) => i !== player.track).map(plexTrack) });
  async function controlCommand(kind, q) {
    const id = q.get('id'), op = q.get('op'), value = q.has('value') ? +q.get('value') : null;
    const c = await config();
    if (kind === 'route-application') {
      const mixer = panelWidget(c, q.get('widget'), 'audio-mixer');
      if (mixer?.options?.routeOutput !== true) return { ok: false, error: 'Application output selection is off' };
      const state = await deckState(), output = q.get('output');
      const app = state.audio.sessions.find((s) => s.id === id && s.pid > 0);
      if (!state.canRouteApplications || !app || !state.audio.devices.some((d) => d.id === output && d.direction === 'output'))
        return { ok: false, error: 'Choose an application and an active output device' };
      app.deviceId = output;
      return { ok: true };
    }
    if (kind === 'action' && (c.controls?.actions || []).some((a) => a.id === id && a.kind === 'streamerbot')
        && !shownWidgets(c).some((w) => ['macro-pad', 'script-pad'].includes(w.type) && w.options?.streamerbot === true
          && (!w.options.ids?.length || w.options.ids.includes(id))))
      return { ok: false, error: "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings" };
    if (kind === 'device' || kind === 'session') {
      // the first output follows the computer's volume (/api/volume, the mute key): start from its current state, so a
      // mute-only command keeps the volume and a volume-only one keeps the mute
      Object.assign(deck.audio.devices[0], { volume: audio.volume, muted: audio.muted });
      // like PortableDeckNative without pactl: the only device is "default", the system output (deckState's first
      // device), with no sessions and no per-channel volume
      const portable = basicDeckAudio();
      const item = portable ? (kind === 'device' && id === 'default' && op !== 'left' && op !== 'right' ? deck.audio.devices[0] : null)
        // MacDeckAudio: devices only, and no channel volumes
        : macDeckAudio() ? (kind === 'device' && op !== 'left' && op !== 'right' ? deckDevices().find(x => x.id === id && x.canControl) : null)
        : (kind === 'device' ? deck.audio.devices : deck.audio.sessions).find(x => x.id === id);
      if (!item) return { ok: false, error: 'Device unavailable' };
      if (value != null && item.hasVolume === false) return { ok: false, error: 'Device unavailable' };
      if (value != null) {
        if(kind==='device' && (op==='left'||op==='right'))item.channelVolumes[op==='left'?0:1]=value;
        else item.volume = Math.max(0, Math.min(100, value));
      }
      if (q.has('muted')) { item.muted = q.get('muted') === 'true'; if (kind === 'device') deckReopen.delete(item.id); }
      if (item === deck.audio.devices[0]) Object.assign(audio, { volume: item.volume, muted: item.muted });
    } else if (kind === 'default') {
      const devices = deckDevices();
      const item = devices.find(d => d.id === id); if (!item) return { ok: false, error: 'Device unavailable' };
      const roles=op==='media'?[1]:op==='communications'?[2]:op==='console'?[0]:[0,1,2];
      for(const role of roles)deck.audio.defaults[item.direction+':'+role]=id;
      if(roles.includes(1))devices.filter(d => d.direction === item.direction).forEach(d => d.default = d.id === id);
    } else if (kind === 'media') {
      const item = deck.media.find(m => m.id === id); if (!item) return { ok: false, error: 'Player unavailable' };
      if (item === deck.media[0]) { if (['playpause', 'next', 'prev', 'seek'].includes(op)) mediaAction(op, value); }
      else if (op === 'playpause') item.playing = !item.playing;
      else if (op === 'seek') item.position = value;
      if (op === 'shuffle') item.shuffle = !!value;
      if (op === 'repeat') item.repeat = ['None', 'Track', 'List'][value];
    } else if (kind === 'ptt') {
      if (op === 'begin') {
        const mic = deckDevices().find(d => d.id === id && d.direction === 'input' && d.canControl !== false); if (!mic) return { ok: false, error: 'No microphone' };
        const lease = 'demo-' + Math.random(); deckLeases.set(lease, { mic });
        const held = deckHeld.get(mic.id); if (held) held.count++; else deckHeld.set(mic.id, { muted: mic.muted, count: 1 });
        mic.muted = false;
        return { ok: true, lease };
      }
      const lease = deckLeases.get(q.get('lease')); if (!lease) return { ok: false, error: 'Expired lease' };
      if (op === 'end') {
        deckLeases.delete(q.get('lease'));
        const held = deckHeld.get(lease.mic.id);
        if (held && --held.count === 0) { lease.mic.muted = held.muted; deckHeld.delete(lease.mic.id); }
      }
    } else if (kind === 'duck') deck.ducking = op !== 'off';
    else if (kind === 'brightness') deck.monitors[0].brightness = Math.max(0, Math.min(100, value));
    else if (kind === 'panic') { closeMics(); deckDevices().filter(d => d.canControl !== false).forEach(d => d.muted = true); audio.muted = true; }
    else if (kind === 'mics-on') {
      // ControlDeck.MicsOn: only the microphones panic or "Mics off" closed
      const mics = deckDevices().filter((d) => d.direction === 'input' && deckReopen.has(d.id));
      if (!mics.length || basicDeckAudio()) return { ok: false, error: 'No microphone muted by PhoneBox to unmute', mics: 'none' };
      mics.forEach((d) => { d.muted = false; deckReopen.delete(d.id); });
      return { ok: true, mics: 'unmuted' };
    }
    else if (kind === 'mics-camera-off') {
      // ControlDeck.MicsCameraOff: the microphones only, then the OBS virtual camera (not connected when OBS is off)
      // like the agent, held push-to-talk leases are dropped first, so ending one can't reopen a microphone
      closeMics();
      if (c.obs?.enabled === false) return { ok: false, error: 'Microphones muted · Camera not turned off: OBS is not connected', mics: 'muted', camera: 'not-connected' };
      const camera = deckObsExtra.cameraActive ? 'stopped' : 'off'; deckObsExtra.cameraActive = false;
      return { ok: true, mics: 'muted', camera };
    }
    else if (kind === 'sleep') deck.sleep = value ? [{ id, at: now() + value * 60000 }] : [];
    else if (kind === 'power-plan') {
      if (!deck.powerPlans.some(x => x.id === id)) return { ok: false, error: 'Power plan unavailable' };
      deck.powerPlans.forEach(x => x.state = x.id === id ? 'Active' : 'Available');
    } else if (kind === 'profile') {
      if (!(c.controls?.profiles || []).some(x => x.id === id)) return { ok: false, error: 'Profile unavailable' };
    } else if (kind === 'action') {
      // "shortcut:<id>" runs one of the settings' shortcuts; anything else is a configured control
      if (id?.startsWith('shortcut:')) return c.shortcuts.some(x => x.id === id.slice(9)) ? { ok: true } : { ok: false, error: 'Configured shortcut is missing' };
      const a = (c.controls?.actions || []).find(x => x.id === id); if (!a) return { ok: false, error: 'Control is not configured' };
      if (a.enabled === false && !(op === 'stop' && /^(task|server|sound|radio)$/.test(a.kind))) return { ok: false, error: 'Control is disabled' };
      if (a.kind === 'server') actionState[id] = op === 'stop' ? 'Stopped' : 'Running';
      else if (a.kind === 'task') { if (op === 'stop') actionState[id] = 'Stopped'; else { actionState[id] = 'Running'; setTimeout(() => { actionState[id] = 'Finished'; }, 4000); } }
      else if (a.kind === 'radio') {
        const stop = op === 'stop' || (op === 'toggle' && actionState[id] === 'Playing');
        for (const r of (c.controls?.actions || []).filter(x => x.kind === 'radio')) actionState[r.id] = 'Stopped';
        if (!stop) actionState[id] = 'Playing';
      }
      else if (a.kind === 'sound') { if (op === 'stop') delete actionState[id]; else actionState[id] = 'Playing'; }
    } else if (kind === 'sound-stop') { for (const a of c.controls?.actions || []) if ((!id || a.id === id) && actionState[a.id] === 'Playing') delete actionState[a.id]; }
    else if (kind === 'equalizer') {
      // value is the band's gain in tenths of a dB, like ControlDeck.Act
      if (!equalizerState().available) return { ok: false, error: equalizerState().error };
      // turning it off is always allowed; the rest needs the widget with its option, like the agent
      if (op !== 'off' && !eqControl(c)) return { ok: false, error: "Allow the phone to control the equalizer in the Equalizer widget's settings first" };
      // AudioEqualizer.Clamp: half-dB steps, a midpoint going to the even step like Math.Round
      const halfEven = (x) => { const r = Math.round(x); return Math.abs(x % 1) === 0.5 && r % 2 !== 0 ? r - 1 : r; };
      if (op === 'on') eq.enabled = true; else if (op === 'off') eq.enabled = false; else if (op === 'reset') eq.gains.fill(0);
      else if (op === 'band' && +id >= 0 && +id < eq.gains.length && value != null && Math.abs(value) <= 120) eq.gains[+id] = halfEven(value / 5) * 0.5;
      else return { ok: false, error: 'Unknown equalizer action' };
    }
    else if (kind === 'power-arm' || kind === 'power') return { ok: false, error: 'Power controls are disabled in desktop settings' };
    else if (!['desktop', 'lock', 'monitor-off'].includes(kind)) return { ok: false, error: 'Unknown control' };
    return { ok: true };
  }

  async function handle(method, path, q, body, headers) {
    if (path === '/api/controls/obs') return json(deckObsState());
    // Settings › Calendars › Add a calendar of this Mac: two made-up calendars on the macOS demo
    if (path === '/api/calendars/mac' && method === 'POST') return json((window.__demoOs || 'windows') === 'macos'
      ? { state: 'allowed', why: null, calendars: [{ id: 'demo-work', title: 'Work', account: 'iCloud', color: '#60a5fa' }, { id: 'demo-family', title: 'Family', account: 'iCloud', color: '#f472b6' }] }
      : { state: 'unavailable', why: 'only on macOS', calendars: [] });
    if (path.startsWith('/api/controls/obs/') && method === 'POST') {
      // ObsMonitor.DeckAct: only when a widget allows control, and only for inputs, sources and scenes OBS really has
      const c = await config();
      if (!allows(c, isObs) && !shownWidgets(c).some((w) => w.type === 'html' && w.options?.obs === true && w.options.obsControl === true && !String(w.options.url || '').trim()))
        return json({ ok: false, error: "Enable OBS control in the widget's desktop settings" });
      const action = path.split('/').pop(), id = q.get('id'), value = q.has('value') ? +q.get('value') : null, enabled = q.has('enabled') ? q.get('enabled') === 'true' : null;
      const x = deckObsExtra, input = x.inputs.find((i) => i.id === id), source = (x.sources[obs.scene] || []).find((i) => String(i.id) === id);
      const refused = json({ ok: false, error: 'OBS refused this control' });
      if (action === 'volume') { if (!input || !(value >= 0 && value <= 100)) return refused; input.volume = value; }
      else if (action === 'mute') { if (!input || enabled == null) return refused; input.muted = enabled; if (input === x.inputs[1]) obs.mic = enabled; }
      else if (action === 'scene') { if (!obsAct('scene', id) || obs.scene !== id) return refused; }
      else if (action === 'source') { if (!source || enabled == null) return refused; source.enabled = enabled; }
      else if (action === 'transition') { if (!x.transitions.some((t) => t.transitionName === id)) return refused; x.transition = id; }
      else if (action === 'duration') { if (!(value >= 50 && value <= 10000)) return refused; x.duration = value; }
      else if (action === 'record' || action === 'pause' || action === 'stream') obsAct(action);
      else if (action === 'replay') x.replayActive = !x.replayActive;
      else if (action === 'save-replay') { if (!x.replayActive) return refused; }
      else if (action === 'camera') x.cameraActive = !x.cameraActive;
      else return refused;
      return json({ ok: true });
    }
    // Streamer.bot: a made-up list on its own port; nothing answers on another one
    if (path === '/api/controls/streamerbot/actions') {
      const port = (q.get('port') || '').trim() || '7474';
      if (port !== '7474') return json({ actions: [], errorKind: /^\d{1,5}$/.test(port) && +port > 0 && +port <= 65535 ? 'unreachable' : 'port' });
      return json({ actions: [{ id: '4af4bdef-f396-421f-a1a5-02983ae638cb', name: 'Be right back' }, { id: '7c1d2e60-55aa-4c1e-9f0a-1d3b5c7e9f10', name: 'Play a sound' }], errorKind: null });
    }
    if (path === '/api/controls/plex/state') return json(deckPlex());
    if (path === '/api/controls/plex/check') return json(deckPlex());
    if (path === '/api/controls/plex/playlists') return json([{ id: '12', name: 'Chill' }, { id: '13', name: 'Focus' }]);
    if (path.startsWith('/api/controls/plex/action/') && method === 'POST') {
      const action = path.split('/').pop();
      if (action === 'play-queued') {
        const i = TRACKS.findIndex((_, n) => plexId(n) === q.get('id'));
        if (i < 0 || i === player.track) return json({ ok: false, error: 'That queue item is no longer available' });
        Object.assign(player, { track: i, posMs: 0, at: now(), playing: true });
      } else if (['play', 'pause', 'next', 'prev'].includes(action)) mediaAction(action);
      else if (action !== 'playlist') return json({ ok: false, error: 'Unknown Plex control' });
      return json({ ok: true });
    }
    if (path === '/api/controls/spotify/state') return json(deckSpotify());
    // Spotify library (#1283)
    if (path === '/api/controls/spotify/library') {
      const playlists = [['Desk focus', 'You'], ['Late night', 'You']].map(([name, artist], i) => ({ id: 'spotify:playlist:' + String(i).padStart(22, '0'), name, artist, image: null }));
      if (q.get('view') === 'playlists') return json({ connected: true, items: playlists, more: false });
      if (q.get('view') === 'liked' || playlists.some((p) => p.id === q.get('id'))) return json({ connected: true, items: TRACKS.map((_, i) => spotifyTrack(i)), more: false });
      return json({ connected: false, error: 'That item is no longer available; refresh the list' });
    }
    if (path.startsWith('/api/controls/spotify/action/') && method === 'POST') {
      const action = path.split('/').pop();
      if (action === 'play-queued') {
        const i = TRACKS.findIndex((_, n) => spotifyId(n) === q.get('id'));
        if (i < 0 || i === player.track) return json({ ok: false, error: 'That queue item is no longer available' });
        Object.assign(player, { track: i, posMs: 0, at: now(), playing: true });
      } else if (action === 'play-track') {
        const i = TRACKS.findIndex((_, n) => spotifyId(n) === q.get('id'));
        if (i < 0) return json({ ok: false, error: 'That item is no longer available; refresh the list' });
        Object.assign(player, { track: i, posMs: 0, at: now(), playing: true });
      } else if (['play', 'pause', 'next', 'prev'].includes(action)) mediaAction(action);
      else if (action === 'shuffle') spotifyModes.shuffle = q.get('id') === 'true';
      else if (action === 'repeat') {
        if (!['off', 'context', 'track'].includes(q.get('id'))) return json({ ok: false, error: 'Unknown Spotify control' });
        spotifyModes.repeat = q.get('id');
      } else if (action === 'favorite') spotifyModes.liked.add(player.track);
      else if (action === 'unfavorite') spotifyModes.liked.delete(player.track);
      else if (!['playlist', 'play-playlist'].includes(action)) return json({ ok: false, error: 'Unknown Spotify control' });
      return json({ ok: true });
    }
    if (path === '/api/controls/spotify/connect') return json({ error: 'Spotify sign-in needs the installed computer agent' }, 400);
    if (path === '/api/controls/spotify/disconnect') return json({ ok: true });
    if (path === '/api/controls/capture') return json({ id: 'profile-' + Date.now().toString(36), label: 'Captured preview profile',
      levels: [...deckDevices().filter((d) => d.canControl !== false).map((d) => ({ kind: 'device', id: d.id, volume: d.volume, muted: d.muted })), ...(basicDeckAudio() || macDeckAudio() ? [] : deck.audio.sessions).map((d) => ({ kind: 'session', id: d.id, volume: d.volume, muted: d.muted }))],
      actions: [], output: null, input: null, defaults: { ...deck.audio.defaults } });
    if (path.startsWith('/api/controls/task-output/')) return new Response(actionState[decodeURIComponent(path.split('/').pop())] ? '> made-up output: the demo runs no commands\n' : '', { headers: { 'Content-Type': 'text/plain; charset=utf-8' } });
    if (path === '/api/controls/state') return json(await deckState());
    // only ids and peaks, as the agent's /api/controls/levels (#793): the meters move between state requests
    if (path === '/api/controls/levels') {
      const audio = (await deckState()).audio || {};
      const wobble = (p) => Math.max(0, Math.min(1, (Number(p) || 0) * (0.8 + 0.4 * Math.random())));
      return json({ devices: (audio.devices || []).map((d) => ({ id: d.id, peak: wobble(d.peak) })),
        sessions: (audio.sessions || []).map((x) => ({ id: x.id, peak: wobble(x.peak) })) });
    }
    if (path.startsWith('/api/controls/command/') && method === 'POST') return json(await controlCommand(path.split('/').pop(), q));
    if (path === '/api/state') return json(state(q.has('ev') ? +q.get('ev') : null));
    // the agent always sends each widget's minimum size; the demo has it once the catalog is loaded, so with card editing on (the
    // only thing that reads it) the config waits for it. Specs that hold the catalog back never switch that on.
    if (path === '/api/config') { if ((await config()).display?.phoneCardEdit === true) await loadCatalog().catch(() => {}); return json({ version: cfgVersion(), config: publicConfig(await config()) }); }
    if (path.startsWith('/api/widget/') && path.endsWith('/note') && method === 'POST') {
      const parts = path.split('/');
      const pageId = decodeURIComponent(parts[3]);
      const widgetId = decodeURIComponent(parts[4]);
      const c = await config();
      const pg = (c.pages || []).find((p) => p.id === pageId);
      const w = pg && (pg.widgets || []).find((x) => x.id === widgetId);
      if (!w || w.type !== 'note') return json({ error: 'option not allowed' }, 400);
      w.options = { ...(w.options || {}), text: q.get('text') || '' };
      store.set('pb-demo-config', c);
      store.set('pb-demo-version', cfgVersion() + 1);
      return json({ version: cfgVersion() });
    }
    // a Checklist's items edited on the phone, one item at a time: the agent's rules (ChecklistEdit, #1252)
    if (path.startsWith('/api/widget/') && path.endsWith('/checklist') && method === 'POST') {
      const parts = path.split('/');
      const op = q.get('op'), text = (q.get('text') ?? '').trim();
      if (!['add', 'rename', 'remove'].includes(op)) return json({ error: 'op must be add, rename or remove' }, 400);
      if (op !== 'remove' && (!text || text.length > 120 || [...(q.get('text') || '')].some((c) => { const n = c.charCodeAt(0); return n < 32 || (n >= 127 && n < 160) || n === 0x2028 || n === 0x2029; })))
        return json({ error: 'text is empty, too long or has a line break' }, 400);
      if (op !== 'add' && (!/^\d+$/.test(q.get('index') || '') || !q.has('expect'))) return json({ error: 'index expected' }, 400);
      if (!/^\d+$/.test(q.get('version') || '')) return json({ error: 'version is missing' }, 400);
      const c = await config();
      const pg = (c.pages || []).find((p) => p.id === decodeURIComponent(parts[3]));
      const w = pg && (pg.widgets || []).find((x) => x.id === decodeURIComponent(parts[4]));
      if (!w) return json({ error: 'widget not found' }, 404);
      if (w.type !== 'checklist') return json({ error: 'option not allowed' }, 400);
      if (+q.get('version') !== cfgVersion()) return json({ error: 'changed' }, 409); // over newer settings, as in the agent
      // as the agent and the panel read them (ChecklistEdit.Read, clItems): only texts, numbers and true/false count
      const v = w.options?.items;
      const items = (Array.isArray(v) ? v.filter((x) => ['string', 'number', 'boolean'].includes(typeof x)) : typeof v === 'string' ? v.split('\n') : ['Water the plants', 'Stretch', 'Inbox zero'])
        .map((x) => String(x).trim()).filter(Boolean);
      const at = +q.get('index');
      if (op !== 'add' && (at >= items.length || items[at] !== q.get('expect').trim())) return json({ error: 'the list changed' }, 409);
      if (op === 'add' && items.length >= 50) return json({ error: 'too many items' }, 400);
      if (op === 'add') items.push(text); else if (op === 'rename') items[at] = text; else items.splice(at, 1);
      w.options = { ...(w.options || {}), items };
      store.set('pb-demo-config', c);
      store.set('pb-demo-version', cfgVersion() + 1);
      return json({ version: cfgVersion(), items });
    }
    // a card resized on the phone (x and y stay): the agent's rules (PlaceEdit, #1831). Off unless the Display switch is on
    if (path.startsWith('/api/widget/') && path.endsWith('/place') && method === 'POST') {
      const parts = path.split('/');
      const c = await config();
      if (c.display?.phoneCardEdit !== true) return json({ error: 'editing cards on the phone is off' }, 403);
      const n = {};
      for (const k of ['x', 'y', 'w', 'h']) { if (!/^\d{1,3}$/.test(q.get(k) || '')) return json({ error: 'x, y, w and h must be whole numbers' }, 400); n[k] = +q.get(k); }
      if (!/^\d+$/.test(q.get('version') || '')) return json({ error: 'version is missing' }, 400);
      const pg = (c.pages || []).find((p) => p.id === decodeURIComponent(parts[3]));
      const w = pg && (pg.widgets || []).find((x) => x.id === decodeURIComponent(parts[4]));
      if (!w) return json({ error: 'widget not found' }, 404);
      // the place the drag started from: the version alone is only the panel's last applied number, as in the agent
      const base = {};
      for (const k of ['x', 'y', 'w', 'h']) { if (!/^\d{1,3}$/.test(q.get('b' + k) || '')) return json({ error: 'the place the resize started from is missing' }, 400); base[k] = +q.get('b' + k); }
      if (w.x !== base.x || w.y !== base.y || w.w !== base.w || w.h !== base.h) return json({ error: 'changed' }, 409);
      if (w.x !== n.x || w.y !== n.y) return json({ error: 'only the size can change' }, 400);
      if (w.landscapeHidden === true) return json({ error: 'widget is not on the landscape layout' }, 400);
      await loadCatalog();
      const [minW, minH] = catalogMin(w.type);
      if (n.w < Math.min(minW, 12) || n.w > 12) return json({ error: 'width out of range' }, 400);
      const rows = c.display?.tabletRows === true ? 18 : 6; // a phone's 6 rows unless More rows on a tablet is on, as the agent
      if (n.h < Math.min(minH, rows) || n.h > rows) return json({ error: 'height out of range' }, 400);
      if (n.x + n.w > 12 || n.y + n.h > rows) return json({ error: 'place is outside the grid' }, 400);
      if ((pg.widgets || []).some((o) => o !== w && o.landscapeHidden !== true && n.x < o.x + o.w && o.x < n.x + n.w && n.y < o.y + o.h && o.y < n.y + n.h))
        return json({ error: 'place overlaps another widget' }, 400);
      if (+q.get('version') !== cfgVersion()) return json({ error: 'changed' }, 409); // over newer settings, as in the agent
      if (w.w !== n.w || w.h !== n.h) {
        Object.assign(w, { w: n.w, h: n.h });
        store.set('pb-demo-config', c);
        store.set('pb-demo-version', cfgVersion() + 1);
      }
      return json({ version: cfgVersion(), place: n });
    }
    if (path.startsWith('/api/widget/') && path.endsWith('/discord-favorite') && method === 'POST') {
      const parts = path.split('/');
      const c = await config();
      const pg = (c.pages || []).find((p) => p.id === decodeURIComponent(parts[3]));
      const w = pg && (pg.widgets || []).find((x) => x.id === decodeURIComponent(parts[4]));
      if (!w || w.type !== 'discord') return json({ error: 'option not allowed' }, 400);
      if (!/^\d+$/.test(q.get('version') || '')) return json({ error: 'version is missing' }, 400);
      if (+q.get('version') !== cfgVersion()) return json({ error: 'changed' }, 409); // over newer settings, as in the agent
      const key = q.get('kind') === 'guild' ? 'favGuilds' : q.get('kind') === 'channel' ? 'favChannels' : null;
      if (!key) return json({ error: 'kind must be guild or channel' }, 400);
      const id = q.get('id') || '';
      const list = (w.options?.[key] || []).filter((x) => x !== id);
      w.options = { ...(w.options || {}), [key]: q.get('on') === 'false' ? list : [...list, id] };
      store.set('pb-demo-config', c);
      store.set('pb-demo-version', cfgVersion() + 1);
      return json({ version: cfgVersion() });
    }
    if (path.startsWith('/api/widget/') && path.endsWith('/app-favorite') && method === 'POST') {
      const parts = path.split('/');
      const c = await config();
      const w = (c.pages || []).find((p) => p.id === decodeURIComponent(parts[3]))?.widgets?.find((x) => x.id === decodeURIComponent(parts[4]));
      const app = DEMO_APPS.find((a) => a.id === q.get('id'));
      if (!w || w.type !== 'apps' || !app) return json({ error: 'option not allowed' }, 400);
      if (+q.get('version') !== cfgVersion()) return json({ error: 'changed' }, 409); // over newer settings, as in the agent
      const names = String(w.options?.pinned || '').split(',').map((s) => s.trim()).filter((s) => s && s.toLowerCase() !== app.name.toLowerCase());
      const pinned = (q.get('on') === 'false' ? names : [...names, app.name]).join(', ');
      w.options = { ...(w.options || {}), pinned };
      store.set('pb-demo-config', c);
      store.set('pb-demo-version', cfgVersion() + 1);
      return json({ version: cfgVersion(), pinned });
    }
    if ((path === '/api/volume' || path === '/api/media/volume') && method === 'POST') {
      // the agent answers with the new volume state (AudioSnapshot); the demo player has no mixer session of its own,
      // so Now Playing's volume row falls back to the computer's volume, as on a PC whose player has none
      const op = q.get('op'), level = q.has('level') ? +q.get('level') : null;
      if (op === 'mute') audio.muted = !audio.muted;
      else if (op === 'up' || op === 'down') audio.volume = Math.max(0, Math.min(100, audio.volume + (op === 'up' ? 5 : -5)));
      else if (Number.isFinite(level)) audio.volume = Math.max(0, Math.min(100, Math.round(level)));
      else return json({}, 400);
      return json({ ...audio });
    }
    // a Now playing or Synced lyrics widget on screen asks for a fresh reading (the agent's GET /api/media, #523)
    // Settings › Now playing offers the apps playing now (#1826): made-up ones here
    if (path === '/api/media/apps' && method === 'GET') return json({ apps: [{ key: 'Spotify.exe', name: 'Spotify' }, { key: 'chrome', name: 'Chrome' }] });
    if (path === '/api/media' && method === 'GET') return json({ media: state(null).media });
    if (path.startsWith('/api/media/') && method === 'POST') return json({}, mediaAction(path.slice(11), q.has('ms') ? +q.get('ms') : null) ? 200 : 400);
    if (path === '/api/procs/kill' && method === 'POST') {
      // KillResult; refused unless an enabled page has a processes widget that allows it (AgentConfig.AllowKill)
      const c = await config(), allowed = (c.pages || []).filter((p) => p.enabled !== false).some((p) => widgets({ pages: [p] }).some((w) => w.type === 'processes' && w.options?.allowKill !== false));
      if (!allowed) return json({ killed: 0, failed: 0, error: 'Terminating processes is disabled in the settings' }, 403);
      const i = PROCS.findIndex((x) => x[0] === q.get('name'));
      if (q.has('pid')) { const g = PROCS.find((x) => procDetail(x[0]).instances.some((n) => n.pid === +q.get('pid'))); if (g && g[0] !== 'explorer' && g[2] > 1) { g[2]--; return json({ killed: 1, failed: 0, error: null }); } if (g && g[0] !== 'explorer') { PROCS.splice(PROCS.indexOf(g), 1); return json({ killed: 1, failed: 0, error: null }); } }
      else if (i >= 0 && PROCS[i][0] !== 'explorer') { const [g] = PROCS.splice(i, 1); return json({ killed: g[2], failed: 0, error: null }); }
      return json({ killed: 0, failed: 0, error: i >= 0 || q.has('pid') ? 'That process is protected' : 'No such process' }, 409);
    }
    if (path.startsWith('/api/run/') && method === 'POST') {
      // on / off keys flip in the demo; the mute key mutes the made-up computer
      const id = decodeURIComponent(path.slice(9)), shortcuts = (await config()).shortcuts;
      let sc = shortcuts.find((s) => s.id === id);
      // ?hold=: read once, like the agent's bool binding ("True" is true), for the value check and the long press
      const hold = (q.get('hold') || '').toLowerCase() === 'true';
      // ?value=: only a key that starts a program or opens an address and has a range takes a number, inside it and on
      // a step from its lowest; never with a long press (the agent's own check, ShortcutValues; no rate limit here)
      if (sc && q.has('value')) {
        const refused = valueRefusal(sc, q.get('value'), hold);
        if (refused) return json({ error: refused }, 400);
      }
      // ?hold=true runs the key's long-press shortcut instead (the agent resolves it; the phone sends only the held key's id)
      if (sc && hold) sc = sc.longPress && sc.longPress !== sc.id ? shortcuts.find((s) => s.id === sc.longPress) : null;
      if (!sc) return json({ title: 'An error occurred while processing your request.', status: 500, detail: 'unknown shortcut' }, 500);
      if (sc.cmd === 'builtin:cycle') {
        const list = JSON.stringify(sc.cycle || []), n = (sc.cycle || []).length;
        if (cyclePos[sc.id]?.list !== list) cyclePos[sc.id] = { list, at: -1 }; // an edited list starts over
        if (n) { const at = cyclePos[sc.id].at = (cyclePos[sc.id].at + 1) % n; cycles[sc.id] = { target: sc.cycle[at], list }; }
      }
      else if (sc.cmd === 'builtin:mute') audio.muted = !audio.muted;
      else if (sc.toggle) toggles[sc.id] = !toggles[sc.id];
      return json({});
    }
    if (path === '/api/quotas' || (path === '/api/quotas/refresh' && method === 'POST')) return json(quotas());
    // One WorkBuddy task's usage, as /api/work/usage answers it: which models answered this
    // task and what it cost today, this month and all time. The demo answers for the wb rows
    // (workbuddy:12/13/14); an unknown id says "not found", the shape the panel hides on.
    if (path === '/api/work/usage') {
      const id = q.get('id') || '';
      const sid = id.startsWith('workbuddy:') ? id.slice('workbuddy:'.length) : id;
      const known = ['12', '13', '14'].includes(sid);
      return json(known ? {
        enabled: true, available: true, found: true,
        usage: {
          today: { calls: 12, tokens: 205_513, credit: 0.42 },
          month: { calls: 154, tokens: 2_468_301, credit: 4.98 },
          allTime: { calls: 154, tokens: 2_468_301, credit: 4.98 },
          models: [
            { name: 'glm-5.3-flash', calls: 96, tokens: 1_566_024, credit: 2.41 },
            { name: 'claude-sonnet-4-5', calls: 58, tokens: 902_277, credit: 2.57 },
          ],
        },
      } : { enabled: true, available: true, found: false, usage: null });
    }
    // made-up recent messages and steps of a Claude Code session (the real ones come from its chat file, and only when switched on)
    if (path === '/api/work/conversation') {
      const n = Date.now();
      return json({ enabled: true,
        messages: [
          { role: 'user', text: 'Add a retry to the upload helper', at: n - 9 * 60e3 },
          { role: 'assistant', text: 'I added three retries with a short pause between them and a test for the failing case.', at: n - 7 * 60e3 },
          { role: 'user', text: 'Does it also cover timeouts?', at: n - 2 * 60e3 },
          { role: 'assistant', text: 'Yes, a timeout counts as a failed attempt and is retried the same way.', at: n - 60e3 },
        ],
        steps: [
          { tool: 'Read', detail: 'upload.js', at: n - 8 * 60e3, running: false },
          { tool: 'Edit', detail: 'upload.js', at: n - 7 * 60e3, running: false },
          { tool: 'Bash', detail: 'npm', at: n - 20e3, running: true },
        ] });
    }
    if (path === '/api/calendar') {
      const c = await config();
      // per-event canOpen, as the agent computes it: the event carries an http(s) address and the widget's option
      // is on; the addresses themselves stay here, like the agent's
      const openOpt = shownWidgets(c).some((w) => ['agenda', 'nextup'].includes(w.type) && w.options?.open === true);
      const cal = calendar();
      return json({ ...cal, events: cal.events.map(({ url, ...e }) => ({ ...e, canOpen: openOpt && /^https?:\/\//i.test(url || '') })) });
    }
    if (path === '/api/calendar/open' && method === 'POST') {
      const id = q.get('id') || '';
      const okId = calendar().events.some((e) => e.id === id);
      return okId ? json({ ok: true }) : json({ error: 'That event is no longer in the list' }, 400);
    }
    if (path === '/api/docker') return json({ ...docker(), control: allows(await config(), (t) => t === 'docker') });
    // the MQTT widget: the state, the time of the last message and a kind of error, as the agent answers (never the broker or a topic)
    if (path === '/api/mqtt/status') { const c = await config(); return json(c.mqtt?.enabled === false ? { state: 'off', lastMessageAt: null, errorKind: null } : { state: 'connected', lastMessageAt: now() - 4000, errorKind: null }); }
    // an MQTT widget's action: allowed only for a widget that lists it with control on, as the agent checks. The demo has
    // no broker: a toggle's or a slider's state key takes the new state, as a device that reports it back would
    if (path.startsWith('/api/mqtt/action/') && method === 'POST') {
      const c = await config();
      const id = decodeURIComponent(path.slice('/api/mqtt/action/'.length));
      const a = (c.mqtt?.actions || []).find((x) => x && x.id === id);
      // the asking widget only ("pageId/widgetId", or "pageId/stackId:cardId", card-<i> for a card without an id), on an
      // enabled page, as PanelWidgets.Find
      const asking = panelWidget(c, q.get('widget'), 'mqtt');
      if (!a || !asking || !mqttControls(asking) || !mqttListed(asking).includes(id)) return json({ error: 'This action is not on an MQTT widget that may control it.', code: 'not-allowed' }, 403);
      const value = q.get('value');
      const kind = a.kind || 'button';
      if (kind !== 'slider' && value !== null) return json({ error: 'This action takes no value.', code: 'value' }, 400);
      // the new state reaches the other tabs too, as a pushed value does
      const setState = (data) => { if (!a.stateKey) return; setPush(a.stateKey, data); bc.postMessage({ type: 'push', key: a.stateKey, value: data, ttl: null }); };
      if (kind === 'toggle') {
        const item = livePush()[a.stateKey]; // an expired state is no state
        if (!item) return json({ error: 'The state of this toggle is not known yet.', code: 'state-unknown' }, 409);
        let d = item.data; if (d && typeof d === 'object' && 'value' in d) d = d.value;
        const on = d === true || (typeof d === 'number' && d !== 0) || (typeof d === 'string' && d.length > 0 && !['0', 'false', 'off', 'no'].includes(d.toLowerCase()));
        // the state a device would report back, not the message itself: {"state":"OFF"} is a message, not "off"
        setState(!on);
      } else if (kind === 'slider') {
        if (value === null || !/^-?[0-9]{1,15}(\.[0-9]{1,12})?$/.test(value)) return json({ error: 'The value must be a plain number, such as 37 or -2.5.', code: 'value' }, 400);
        const { min, max, step } = mqttRange(a.range);
        // as ShortcutValues.Clamp, which counts in decimals: into the range, to the nearest step (a half step rounds up),
        // and one step back if that step is past the top. Here in whole numbers of the smallest decimal the bounds, the
        // step and the value use, so 0.15 with a 0.1 step is 2 steps (0.2) and 0.1 steps end on 0.3, not 0.30000000000000004
        const decimals = Math.min(12, Math.max(...[min, max, step, value].map((x) => (String(x).split('.')[1] || '').length)));
        const scale = 10 ** decimals, whole = (x) => Math.round(+x * scale);
        const [lo, hi, st] = [whole(min), whole(max), whole(step)];
        let n = lo + Math.round((Math.min(hi, Math.max(lo, whole(value))) - lo) / st) * st;
        if (n > hi) n -= st;
        setState(n / scale);
      }
      return json({ ok: true });
    }
    if (path === '/api/obs') { const c = await config(); return json({ ...obsState(), enabled: c.obs?.enabled !== false, control: widgets(c).some((w) => w.type === 'obs' && w.options?.control === true) }); }
    if (path === '/api/discord') {
      const c = await config();
      // who is in Lounge: only when a widget that shows channels wants it, as the agent does (DiscordFavorites.WantedRooms);
      // with its server only open on the phone, just how many
      const lounge = shownWidgets(c).some((w) => w.type === 'discord' && w.options?.channels !== false
        && ((w.options?.favChannels || []).includes('c3') || ((w.options?.favGuilds || []).includes('g1') && !(w.options?.favChannels || []).includes('c1'))));
      const loungeCount = !lounge && dcWatched(c, 'g1') ? 2 : null;
      const standupCount = dcWatched(c, 'g2') ? 1 : null;
      if (!dcOn(c)) return json({ enabled: false, share: false, shareState: false, chat: false, chatTab: false, chatUnread: false, control: false, joinControl: false, widgetControl: false, chatControl: false, snapshot: null });
      return json({ enabled: true, share: dcShare(c), shareState: dcShareState(c), chat: dcChat(c), chatTab: dcChatTab(c), chatUnread: dcChat(c) && !dc.chatSeen, control: dcVoice(c), joinControl: dcVoice(c, 'join'), widgetControl: dcControl(c), chatControl: dcChatOpen(c), snapshot: {
        connected: true, error: null, user: 'demo', muted: dc.muted, deafened: dc.deaf, channelId: dc.in, channelName: dc.in ? 'Game night' : null, channelKind: dc.in ? 'voice' : null,
        inputMode: dc.ptt ? 'PUSH_TO_TALK' : 'VOICE_ACTIVITY', pttKey: true,
        members: dc.in ? [{ id: '1', name: 'demo', muted: dc.muted, deafened: dc.deaf }, { id: '2', name: 'Ada', muted: false, deafened: false, speaking: Math.floor(now() / 1500) % 2 === 0 }, { id: '3', name: 'Linus', muted: true, deafened: false }] : [],
        channels: [{ id: 'c1', name: 'Game night', guild: 'Friends', guildId: 'g1' }, { id: 'c3', name: 'Lounge', guild: 'Friends', guildId: 'g1',
          people: lounge ? [{ id: '4', name: 'Grace', muted: false, deafened: false }, { id: '5', name: 'Alan', muted: true, deafened: false }] : null, count: loungeCount },
          { id: 'c2', name: 'Stand-up', guild: 'Work', guildId: 'g2', count: standupCount }],
        notifications: dcNotes(c) ? [{ ts: dc.noteAt, title: 'Ada', body: dcNoteText(c) ? 'are you joining?' : '' }, { ts: dc.noteAt - 45e3, title: 'Linus (#general, Friends)', body: dcNoteText(c) ? '@demo ready for the review?' : '' }] : [] } });
    }
    if (path === '/api/steam') return json({ enabled: true, snapshot: {
      connected: true, error: null, totalFriends: 2, onlineCount: 1, updated: now(),
      friends: [
        { id: '76561198000000001', name: 'Ada', state: 1, game: 'Hades II', hasAvatar: true, lastLogoff: null },
        { id: '76561198000000002', name: 'Linus', state: 0, game: null, hasAvatar: true, lastLogoff: Math.floor(now() / 1000) - 7200 },
      ],
      activity: [{ id: '76561198000000001', name: 'Ada', hasAvatar: true, kind: 'playing', game: 'Hades II', at: now() - 180000 }],
    } });
    // Slack: the agent's last list of unread mentions and direct messages (made up; the agent never sends ids or links),
    // with the text only while a Slack widget on an enabled page has "Show message text" on, like the agent.
    // ↻ is always accepted, and every read is newer than its baseline
    if (path === '/api/slack/refresh' && method === 'POST') return json({ accepted: true, retryIn: 0, checked: 0 });
    if (path === '/api/slack') {
      const text = shownWidgets(await config()).some((w) => w.type === 'slack' && w.options?.text === true);
      const item = (kind, sender, conversation, ago, said) => ({ kind, sender, conversation, at: now() - ago, text: text ? said : null });
      return json({ enabled: true, snapshot: {
        connected: true, error: null, updated: now() - 20000, checked: now(), count: 4, capped: false,
        items: [
          item('dm', 'Ada', 'Ada', 120000, 'Can you look at the <build> logs before the 3 pm sync?'),
          item('mention', 'Linus', '#releases', 900000, '@demo the release notes are ready for review'),
          item('dm', 'Grace', 'grace, alan, demo', 3600000, 'Lunch on Friday?'),
          item('mention', 'Alan', '#design', 7200000, '@demo which icon did we pick for the panel?'),
        ],
      } });
    }
    // GitHub stars: the counts the agent would read for the repositories the GitHub stars widgets list, made up from
    // each name (never a request). A name with "missing" is not found, one with "new" has no earlier count yet.
    if (path === '/api/github-stars') {
      const seen = new Set(), repos = [];
      // like GitHubStars.Wanted: widgets on enabled pages and in Smart Stacks, an array of names only, '.' and '..' refused
      for (const w of shownWidgets(await config())) {
        if (w.type !== 'github-stars' || !Array.isArray(w.options?.repos)) continue;
        for (const raw of w.options.repos) {
          const name = String(raw).trim().replace(/^(https?:\/\/)?github\.com\//i, '').replace(/\/+$/, '').replace(/\.git$/i, '');
          if (!/^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}\/[A-Za-z0-9._-]{1,100}$/.test(name)) continue;
          if (/\/\.\.?$/.test(name) || seen.has(name.toLowerCase())) continue;
          seen.add(name.toLowerCase());
          repos.push(name);
        }
      }
      const hash = (text) => [...text].reduce((a, c) => (a * 31 + c.charCodeAt(0)) >>> 0, 7);
      return json({ at: now(), repos: repos.map((repo, i) => {
        if (i >= 8) return { repo, stars: null, today: null, week: null, weekDays: null, error: 'tooMany', updated: null };
        if (/missing/i.test(repo)) return { repo, stars: null, today: null, week: null, weekDays: null, error: 'notFound', updated: now() - 60000 };
        const h = hash(repo.toLowerCase()), fresh = /new/i.test(repo);
        const stars = repo.toLowerCase() === 'ersinkoc/phonebox' ? 10234 : 50 + h % 40000;
        return { repo, stars, today: fresh ? null : 3 + h % 60, week: fresh ? null : 20 + h % 400, weekDays: fresh ? null : 7, error: null, updated: now() - 120000 };
      }) });
    }
    // Settings › Cameras › a camera's row: made-up ONVIF cameras and streams (the demo asks nothing)
    if (path === '/api/onvif/search' && method === 'POST') return json({ cameras: [{ address: '192.168.1.20:8000', name: 'Front door' }, { address: 'https://192.168.1.21', name: 'Garage' }] });
    if (path === '/api/onvif/streams' && method === 'POST') return json({ streams: [
      { name: 'Main (H264 1920x1080)', url: 'rtsp://demo:demo@192.168.1.20:554/stream1' },
      { name: 'Sub (H264 640x360)', url: 'rtsp://demo:demo@192.168.1.20:554/stream2' }], error: null });
    // Settings › Klipper printers › Test: Moonraker's answer as a printer that is ready would give it (the demo asks nothing)
    if (path === '/api/klipper/test' && method === 'POST') return json({ ok: true, errorKind: null, klippyState: 'ready', version: 'v0.9.3' });
    // Klipper printers: the agent's last read of each printer in Settings › General › Klipper printers, made up (never an
    // address or a key). The first printer is printing on four heads, the second has finished, any others are idle. A
    // layout saved without the section (an older demo, the UI tests) gets the two printers of the defaults.
    if (path === '/api/klipper') {
      const k = (await config()).klipper || { enabled: true, printers: [{ name: 'Snapmaker U1' }, { name: 'Voron' }] };
      const tool = (index, temp, target, color, material, active = false) => ({ index, temp, target, color, material, active });
      const jobs = [
        { status: 'printing', percent: 37, remainingSec: 9840, remainingAt: now() - 3000, elapsedSec: 5520, layer: 77, layers: 208,
          file: 'Christmas Tree Keychain', message: null, bed: 35, bedTarget: 35, chamber: 33,
          tools: [tool(0, 33, 0, '#39FF14', 'PLA'), tool(1, 221, 220, '#6F4C2F', 'PLA', true), tool(2, 150, 170, '#E72F1D', 'PLA'), tool(3, 33, 0, '#FFFFFF', 'PLA')] },
        { status: 'complete', percent: 100, remainingSec: null, remainingAt: null, elapsedSec: 7260, layer: 140, layers: 140,
          file: 'Cable clips', message: null, bed: 41, bedTarget: 0, chamber: null, tools: [tool(0, 48, 0, null, null, true)] },
      ];
      const idle = { status: 'standby', percent: null, remainingSec: null, remainingAt: null, elapsedSec: null, layer: null, layers: null,
        file: null, message: null, bed: 24, bedTarget: 0, chamber: null, tools: [tool(0, 25, 0, null, null, true)] };
      return json({ enabled: k.enabled === true, printers: (k.printers || []).slice(0, 4).map((p, i) => ({
        name: String(p.name || '').trim() || 'Printer', state: k.enabled === true ? 'connected' : 'off', errorKind: null,
        updated: k.enabled === true ? now() - 2000 - i * 2000 : null, job: k.enabled === true ? jobs[i] || idle : null })) });
    }
    // Jellyfin: the agent's answer from a made-up server with two users. As in the agent, only the sections a widget on an
    // enabled page shows are filled, a user is needed for the two lists, and a poster is served only for an id handed out
    // Kodi in Now playing: the demo has none, so only the test button answers (any local-looking name does)
    if (path === '/api/kodi/test' && method === 'POST') {
      const sent = parse(body) || {};
      return json(/^[\w.-]+$/.test(String(sent.host || '').trim()) ? { ok: true, errorKind: null } : { ok: false, errorKind: 'config' });
    }
    // Sonos in Now playing: likewise; a name with "kitchen" is a speaker that follows another one
    if (path === '/api/sonos/test' && method === 'POST') {
      const host = String((parse(body) || {}).host || '').trim();
      const errorKind = !/^[\w.-]+$/.test(host) ? 'config' : host.includes('kitchen') ? 'follower' : null;
      return json({ ok: !errorKind, errorKind });
    }
    if (path === '/api/jellyfin/test' && method === 'POST') {
      const sent = parse(body) || {}, stored = (await config()).jellyfin || {};
      if (!jfServer(sent.url)) return json({ ok: false, errorKind: 'config', users: [] });
      const key = sent.apiKey ?? (jfSame(sent.url, stored.url) ? stored.apiKey : null);
      if (!key?.trim()) return json({ ok: false, errorKind: 'noKey', users: [] });
      if (!jfKey(key)) return json({ ok: false, errorKind: 'auth', users: [] });
      return json({ ok: true, errorKind: null, users: JF_USERS });
    }
    if (path === '/api/jellyfin') return json(jfState(await config()));
    if (path === '/api/jellyfin/poster') {
      const s = jfState(await config());
      const item = [...s.playing.map((p) => p.item), ...s.resume, ...s.latest].find((i) => i.poster && i.poster === q.get('id'));
      if (!item) return new Response('', { status: 404 });
      const hue = (parseInt(item.poster.slice(-2), 16) * 47) % 360;
      return new Response(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 300"><rect width="200" height="300" fill="hsl(${hue} 45% 32%)"/><circle cx="${40 + hue / 3}" cy="95" r="60" fill="hsl(${hue + 40} 60% 55%)"/><path d="M0 300V210L70 150l60 60 70-50v140z" fill="hsl(${hue} 50% 18%)"/></svg>`,
        { headers: { 'Content-Type': 'image/svg+xml' } });
    }
    // Internet box: a made-up Freebox in the shape the agent sends (FreeboxMonitor); only a view that a widget on an enabled page shows
    if (path === '/api/isp/freebox/pair') {
      if (method === 'POST') store.set('pb-demo-freebox', 'pending');
      else if (method === 'DELETE') { store.set('pb-demo-freebox', 'off'); return json({}); }
      else if (store.get('pb-demo-freebox', 'on') === 'pending') { store.set('pb-demo-freebox', 'on'); return json({ paired: true, state: 'granted', errorKind: null }); }
      const s = store.get('pb-demo-freebox', 'on');
      return json({ paired: s === 'on', state: s === 'pending' ? 'pending' : 'none', errorKind: null });
    }
    // Lights: made-up Elgato lights that remember what the widget sets. A change is allowed only for a widget that shows the
    // light with its control option on, as the agent checks (LightsMonitor)
    if (path === '/api/lights/test' && method === 'POST') return json({ ok: true, errorKind: null, product: 'Elgato Key Light Air' });
    // the bridge: the first Connect is before a press of its button, the next one after it
    if (path === '/api/lights/hue') {
      if (method === 'DELETE') store.set('pb-demo-hue', {});
      const hue = store.get('pb-demo-hue', {});
      if (method !== 'POST') return json({ paired: !!hue.on, host: hue.on ? hue.host : null, errorKind: null });
      const host = q.get('host') || '';
      if (!host) return json({ paired: !!hue.on, host: hue.on ? hue.host : null, errorKind: 'hue' });
      store.set('pb-demo-hue', hue.asked ? { on: true, host } : { ...hue, asked: true });
      return json(hue.asked ? { paired: true, host, errorKind: null } : { paired: !!hue.on, host: null, errorKind: 'button' });
    }
    if (path === '/api/lights' || (/^\/api\/lights\/(set|profile)\//.test(path) && method === 'POST')) {
      const c = await config(), l = c.lights || { enabled: true, elgato: [{ name: 'Key Light' }, { name: 'Fill Light' }] };
      const set = { 'key-light': { on: true, brightness: 42, temperature: 4700 }, 'fill-light': { on: false, brightness: 20, temperature: 3400 },
        'hue:sofa': { on: true, brightness: 64, temperature: 2700 }, 'hue:shelf': { on: false, brightness: 30, temperature: null }, ...store.get('pb-demo-lights', {}) };
      const lights = (l.elgato || []).map((x) => {
        const id = x.id || String(x.name || 'light').toLowerCase().replace(/[^a-z0-9]+/g, '-'); // saved ones have an id
        return { id, name: x.name || 'Light', state: l.enabled ? 'connected' : 'off', errorKind: null, on: false, brightness: 50, temperature: 5000, ...set[id], target: 'demo-' + id };
      });
      if (l.enabled && store.get('pb-demo-hue', {}).on) {
        for (const [id, name, range] of [['hue:shelf', 'Shelf', {}], ['hue:sofa', 'Sofa', { minTemperature: 2000, maxTemperature: 6500, colors: true }]]) lights.push({ id, name, state: 'connected', errorKind: null, ...set[id], ...range, target: 'demo-' + id });
      }
      if (l.enabled && l.openRgb?.enabled) {
        for (const [id, name, locked] of [['rgb:keyboard', 'Keyboard', null], ['rgb:memory', 'Memory', 'noOn']]) lights.push({ id, name, state: 'connected', errorKind: null, on: !locked, color: locked ? null : 'purple', ...set[id], brightness: null, temperature: null, locked: set[id]?.color ? null : locked, colors: true, target: '' });
      }
      const profiles = l.enabled && l.openRgb?.enabled ? [{ id: 'rgb:evening', name: 'Evening' }, { id: 'rgb:work', name: 'Work' }] : [];
      if (path === '/api/lights') return json({ enabled: !!l.enabled, configured: lights.length > 0, lights, profiles });
      const w = panelWidget(c, q.get('widget'), 'lights'), want = String(w?.options?.light || '').trim().toLowerCase();
      if (path.startsWith('/api/lights/profile/')) {
        const profile = profiles.find((x) => x.id === decodeURIComponent(path.slice('/api/lights/profile/'.length)));
        if (!profile || want || w?.options?.control !== true) return json({ error: 'This light is not on a Lights widget that may control it.', code: 'not-allowed' }, 403);
        store.set('pb-demo-light-profile', profile.id);
        return json({ ok: true });
      }
      const light = lights.find((x) => x.id === decodeURIComponent(path.slice('/api/lights/set/'.length)) && (!want || x.name.toLowerCase() === want));
      if (!l.enabled || !light || w?.options?.control !== true) return json({ error: 'This light is not on a Lights widget that may control it.', code: 'not-allowed' }, 403);
      if (q.get('target') !== light.target) return json({ error: 'This is not the light the panel showed.', code: 'changed' }, 409);
      const now = { on: light.on, brightness: light.brightness, temperature: light.temperature, color: light.color };
      if (['on', 'brightness', 'temperature', 'color'].filter((k) => q.has(k)).length !== 1) return json({ error: 'The value is not one this light takes.', code: 'value' }, 400);
      if (q.has('color')) {
        const color = q.get('color'), white = color === 'white' && !!light.minTemperature; // a lamp with its own white uses that one
        if (!light.colors || !['red', 'orange', 'yellow', 'green', 'cyan', 'blue', 'purple', 'white'].includes(color))
          return json({ error: 'The value is not one this light takes.', code: 'value' }, 400);
        Object.assign(now, { on: true, color: white ? null : color, temperature: white ? 4000 : null });
      } else if (q.has('on')) now.on = q.get('on') === 'true';
      else if (q.has('brightness')) now.brightness = +q.get('brightness');
      else Object.assign(now, { temperature: +q.get('temperature'), color: null });
      store.set('pb-demo-lights', { ...set, [light.id]: now });
      return json({ ok: true });
    }
    if (path === '/api/isp') {
      const c = await config(), show = q.get('show') || 'overview', at = now();
      const on = shownWidgets(c).filter((w) => w.type === 'isp' && (w.options?.show || 'overview') === show
        && (show !== 'history' || JSON.stringify(freeboxHistory(w.options)) === JSON.stringify(freeboxHistory(Object.fromEntries(q)))));
      const answer = (state, data = null) => json({ state, errorKind: null, at, data });
      if ((c.isp?.freebox ?? { enabled: true }).enabled !== true || !on.length) return answer('off');
      if (store.get('pb-demo-freebox', 'on') !== 'on') return answer('setup');
      return answer('ok', freeboxDemo(show, q, Object.fromEntries(['ip', 'offline', 'near'].map((k) => [k, on.some((w) => w.options?.[k] === true)])), at));
    }
    // Website status: the agent's last check of each site (made up; never an address). The third one is down
    if (path === '/api/websites/test' && method === 'POST') return json({ ok: true, code: 200, ms: 84, errorKind: null, fingerprint: null });
    if (path.startsWith('/api/todo-account/')) return json({ connected: false });
    if (path === '/api/todo') {
      const board = panelWidget(await config(), q.get('widget'), 'trello');
      if (board?.options?.source !== 'todo') return json({ enabled: false });
      const day = offset => {
        const d = new Date();
        d.setDate(d.getDate() + offset);
        return [d.getFullYear(), String(d.getMonth() + 1).padStart(2, '0'), String(d.getDate()).padStart(2, '0')].join('-');
      };
      const view = board.options.view;
      const cards = [
        { name: 'Renew library books', list: 'Errands', date: day(-1) },
        { name: 'Plan the weekend', list: 'Tasks', date: day(0), star: true },
        { name: 'Pick up groceries', list: 'Errands', date: day(2) },
        { name: 'Read a chapter', list: 'Tasks' },
        { name: 'Mail invitations', list: 'Tasks', done: true },
      ].filter(c => view === 'completed' ? c.done : !c.done && (view === 'today' ? c.date === day(0)
        : view === 'important' ? c.star : view === 'planned' ? c.date : true));
      return json({ enabled: true, snapshot: { connected: true, cards } });
    }
    // Task board with Jira or Linear: made-up issues (an overdue one, one due today, one in six days, one without a date)
    const tracker = (path.match(/^\/api\/(jira|linear)(?:\/open)?$/) || [])[1];
    if (tracker) {
      const c = await config(), board = panelWidget(c, q.get('widget'), 'trello');
      if (board?.options?.source !== tracker) return json({}, 404);
      const canOpen = board.options.openIssue === true;
      if (path.endsWith('/open')) return json({ ok: canOpen }, canOpen ? 200 : 400);
      const day = (offset) => {
        const d = new Date(now());
        d.setDate(d.getDate() + offset);
        return [d.getFullYear(), String(d.getMonth() + 1).padStart(2, '0'), String(d.getDate()).padStart(2, '0')].join('-');
      };
      const issue = (key, summary, status, priority, due = null) => ({ key, summary, status, priority, due });
      return json({ enabled: c[tracker]?.enabled !== false, canOpen, list: 'demo', snapshot: { connected: true, errorKind: null, updated: now() - 60000, issues: tracker === 'linear' ? [
        issue('ENG-81', 'Search forgets the last filter', 'In Progress', 'Urgent', day(-1)),
        issue('ENG-93', 'Plan the next cycle', 'Todo', 'Medium', day(0)),
        issue('DES-12', 'New icons for the menu', 'Backlog', null),
      ] : [
        issue('SHOP-118', 'Checkout keeps an expired voucher', 'In Progress', 'High', day(-1)),
        issue('SHOP-124', 'Write the release notes', 'To Do', 'Medium', day(0)),
        issue('APP-37', 'Dark theme for the order list', 'In Review', 'Medium', day(6)),
        issue('APP-52', 'Look at the slow start', 'To Do', 'Low'),
      ] } });
    }
    // Task board: made-up Trello cards (an overdue one, one due today, one next week, one without a due date)
    if (path === '/api/trello/open' && method === 'POST') return json({ ok: true });
    if (path === '/api/trello') {
      const day = 86_400_000, t0 = new Date(); t0.setHours(17, 0, 0, 0);
      const card = (id, name, due, board, list, labels = [], done = false) => ({ id: id.repeat(24), name, due, done, board, list, labels });
      // as the agent: a tap opens a card only while a Task board widget has "Open cards on the PC" on
      const canOpen = shownWidgets(await config()).some((w) => w.type === 'trello' && !['todo', 'github', 'jira', 'linear'].includes(w.options?.source) && w.options?.open === true);
      return json({ enabled: true, canOpen, snapshot: { connected: true, error: null, updated: now() - 60000, checked: now() - 60000, cards: [
        card('a', 'Send the invoice', t0.getTime() - 2 * day, 'Work', 'Doing', [{ name: 'Urgent', color: 'red' }]),
        card('b', 'Review the release notes', t0.getTime(), 'Work', 'Review', [{ name: 'Docs', color: 'blue' }]),
        card('c', 'Book the dentist', t0.getTime() + 5 * day, 'Home', 'To do', [{ name: '', color: 'green' }]),
        card('d', 'Plan the garden', null, 'Home', 'Ideas'),
      ] } });
    }
    // Task board with GitHub as its source: made-up task lists. pb-demo-tasks replaces them (the UI tests)
    if (path === '/api/task-lists' || (path === '/api/task-lists/tick' && method === 'POST')) {
      const list = (id, number, title, done, ...open) => ({ id, number, title, done: done.length, total: done.length + open.length,
        tasks: [...done.map((text) => ({ text, done: true })), ...open.map((text) => ({ text, done: false }))].map((x, i) => ({ id: id + i, ...x })) });
      const board = store.get('pb-demo-tasks', null) || { state: 'ok', unreadable: 0, updated: now() - 60000, lists: [
        list('a1', 42, 'New sign-in page', ['Draw the new form', 'Check the password rules'], 'Write the error messages', 'Test on a small screen', 'Update the guide'),
        list('b2', 40, 'Release 2.0', ['Freeze the features'], 'Write the release notes', 'Try the installer'),
        list('c3', 31, 'Faster start-up', ['Measure it'], 'Load the pictures later'),
      ] };
      // as the agent answers: the open tasks first, each part in the issue's order
      const sorted = () => ({ ...board, lists: board.lists.map((l) => ({ ...l, tasks: [...l.tasks].sort((a, b) => a.done - b.done) })) });
      if (path === '/api/task-lists') return json(sorted());
      // pb-demo-tick: the problem the UI tests want instead of a tick
      const result = store.get('pb-demo-tick', 'ok');
      const its = board.lists.find((l) => l.id === q.get('list')), task = its?.tasks.find((x) => x.id === q.get('task'));
      if (result === 'ok' && task) {
        task.done = q.get('done') === 'true';
        its.done = its.tasks.filter((x) => x.done).length;
        store.set('pb-demo-tasks', board);
      }
      return json({ result, board: sorted() });
    }
    // Gitea: made-up pull requests (two waiting for a review, two of the user's own with a CI state)
    if (path === '/api/gitea') {
      const g = (await config()).gitea || {};
      if (!g.enabled) return json({ enabled: false, snapshot: null }); // the agent answers like this when Gitea is off
      const pr = (repo, number, title, author, ci) => ({ repo, number, title, author, draft: number === 4, ci: ci || null, updated: now() - 3_600_000 * number });
      return json({ enabled: true, snapshot: { user: 'vadim', notifications: 3, updatedAt: now() - 60_000, error: null,
        reviewRequests: [pr('ersinkoc/phonebox', 1514, 'Stabilize the audio meter browser fixture', 'someone', null),
          pr('ersinkoc/phonebox', 1523, 'Add the Gitea widget', 'contributor', null)],
        myPrs: [pr('GooDAnDReaDY/phonebox', 1, 'Gitea: read the pull requests of your own server', 'vadim', 'SUCCESS'),
          pr('GooDAnDReaDY/phonebox', 2, 'Document the Gitea access token', 'vadim', 'PENDING')],
        notificationItems: [{ repo: 'ersinkoc/phonebox', title: 'Issue #42: the demo server is slow', type: 'Issue', updated: now() - 1_800_000 },
          { repo: 'GooDAnDReaDY/phonebox', title: 'Release v0.11.1 is out', type: 'Release', updated: now() - 7_200_000 }] } });
    }
    // Mail: made-up unread counts for the accounts in the config (never a server or a user name)
    if (path === '/api/mail/test' && method === 'POST') return json({ ok: true, errorKind: null, folders: [{ name: 'INBOX', unread: 3 }] });
    if (path === '/api/mail') {
      const c = (await config()).mail || { enabled: true, accounts: [{ name: 'Work', folders: 'INBOX, Clients' }, { name: 'Home' }] };
      const made = [[3, 1], [0], [12]];
      // the latest unread senders and subjects only for the widget asking, with its option on (as the agent checks it)
      const asking = panelWidget(await config(), `${q.get('page')}/${q.get('widget')}`, 'mail');
      const showN = asking?.options?.latest === true ? Math.min(10, Math.max(1, Math.round(Number(asking.options.latestCount) || 3))) : 0;
      const listed = String(asking?.options?.accounts || '').split(',').map((x) => x.trim().toLowerCase()).filter(Boolean);
      const madeMail = [['Ana Lima', 'Invoice 42 for December'], ['GitHub', '[phonebox] New issue: lyrics in Japanese'], ['Ravi Patel', 'Lunch on Friday?'],
        ['Bank', 'Your statement is ready'], ['Mina', 'Photos from the trip']];
      return json({ enabled: c.enabled === true, accounts: (c.accounts || []).slice(0, 4).map((a, i) => {
        const name = String(a.name || '').trim() || 'Mail';
        if (c.enabled !== true) return { name, state: 'off', errorKind: null, unread: 0, folders: [], checked: null };
        const names = String(a.folders || '').split(',').map((f) => f.trim()).filter(Boolean);
        // a folder called "Missing" is not found, as on a server that has no such folder: the others still count
        const folders = (names.length ? names : ['INBOX']).map((f, j) => ({ name: f, unread: made[i % 3][j] ?? 0 })).filter((f) => f.name !== 'Missing');
        const errorKind = names.includes('Missing') ? 'folder' : null;
        const unread = folders.reduce((n, f) => n + f.unread, 0);
        const latest = showN && (!listed.length || listed.includes(name.toLowerCase()))
          ? madeMail.slice(0, Math.min(showN, unread)).map(([sender, subject], j) => ({ sender, subject, folder: 'INBOX', date: now() - (j * 47 + 3) * 60_000 })) : undefined;
        return { name, state: folders.length || !errorKind ? 'ok' : 'error', errorKind, unread, folders, checked: now() - 30000, ...(latest ? { latest } : {}) };
      }) });
    }
    if (path === '/api/websites') {
      const c = (await config()).websites || { enabled: true, sites: [{ name: 'Home Assistant' }, { name: 'Jellyfin' }, { name: 'Blog' }] };
      const made = [{ state: 'up', code: 200, ms: 84, errorKind: null }, { state: 'up', code: 200, ms: 142, errorKind: null },
        { state: 'down', code: 502, ms: 61, errorKind: 'status' }];
      const used = new Set(); // the agent gives colliding fallback ids a number; the demo must pick the same ones
      return json({ enabled: c.enabled === true, sites: (c.sites || []).slice(0, 8).map((s, i) => {
        const name = String(s.name || '').trim() || 'Site';
        const stem = s.id || name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'site';
        let id = stem;
        for (let n = 2; used.has(id); n++) id = `${stem}-${n}`;
        used.add(id);
        return c.enabled === true ? { id, name, ...made[i % 3], checked: now() - 20000 } : { id, name, state: 'off', code: null, ms: null, errorKind: null, checked: null };
      }) });
    }
    // Computer time: made-up minutes per app for each of the last 7 days (today last), summed as ComputerTime.Sum does. A
    // layout saved without the section (the UI tests) is on; an ignored app's time is gone, and Clear deletes the rest
    if (path.startsWith('/api/computer-time')) {
      const c = await config(), s = c.computerTime || { enabled: true };
      if (path === '/api/computer-time/clear' && method === 'POST') { store.set('pb-demo-computer-time-cleared', true); return json({ ok: true }); } // stored: the panel and Settings are two pages
      const bare = (x) => String(x).trim().replace(/^"+|"+$/g, '').trim().replace(/^.*\\/, '').replace(/(\.exe\s*)+$/i, '').trim().toLowerCase(); // as ComputerTimeConfig.Name
      const ignored = (s.ignore || []).map(bare);
      const minutes = store.get('pb-demo-computer-time-cleared', false) ? [] : [['Visual Studio Code', 'Code', [190, 221, 64, 0, 205, 178, 126]], ['Google Chrome', 'chrome', [75, 88, 102, 46, 61, 93, 58]],
        ['Slack', 'slack', [34, 41, 0, 0, 38, 29, 17]], ['Spotify', 'Spotify', [12, 9, 25, 31, 8, 14, 11]], ['Hades II', 'Hades2', [0, 0, 96, 142, 0, 45, 0]],
        ['Figma', 'Figma', [22, 0, 0, 0, 47, 18, 9]], ['Windows Explorer', 'explorer', [6, 8, 3, 2, 5, 7, 4]]]
        .filter(([name, process]) => !ignored.includes(bare(name)) && !ignored.includes(process.toLowerCase()));
      const sum = (from, count) => {
        const apps = minutes.map(([name, , days]) => ({ name, sec: 60 * days.slice(from).reduce((a, b) => a + b, 0) })).filter((a) => a.sec > 0).sort((a, b) => b.sec - a.sec);
        return { sec: apps.reduce((a, b) => a + b.sec, 0), apps: apps.slice(0, count) };
      };
      if (path === '/api/computer-time/apps') return json({ apps: sum(0, Infinity).apps });
      const w = panelWidget(c, q.get('widget'), 'computer-time');
      if (!w) return json({ error: "this Computer time widget isn't on an enabled page of this phone" }, 404);
      if (s.enabled !== true) return json({ supported: true, enabled: false });
      const count = Math.min(12, Math.max(1, Number.isFinite(w.options?.count) ? Math.trunc(w.options.count) : 5));
      const date = (ago) => { const d = new Date(); d.setDate(d.getDate() - ago); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
      return json({ supported: true, enabled: true, today: sum(6, count), week: sum(0, count), days: w.options?.chart === false ? null
        : [0, 1, 2, 3, 4, 5, 6].map((i) => ({ date: date(6 - i), sec: 60 * minutes.reduce((a, [, , days]) => a + days[i], 0) })) });
    }
    // Settings › OctoPrint printers › Test: OctoPrint's answer as a server with a connected printer would give it
    if (path === '/api/octoprint/test' && method === 'POST') return json({ ok: true, errorKind: null, version: '1.10.3', state: 'Operational' });
    // OctoPrint printers: the agent's last read of each printer, in the Klipper widget's shape (made up; never an address
    // or a key). The first printer is printing, the second runs OctoPrint without a connection to the printer
    if (path === '/api/octoprint') {
      const k = (await config()).octoPrint || { enabled: true, printers: [{ name: 'Ender 3' }, { name: 'Prusa MK3S' }] };
      const jobs = [
        { status: 'printing', percent: 42, remainingSec: 4890, remainingAt: now() - 3000, elapsedSec: 3640, layer: null, layers: null,
          file: 'Benchy_0.2mm_PLA', message: null, bed: 59.8, bedTarget: 60, chamber: null, tools: [{ index: 0, temp: 215, target: 215, color: null, material: null, active: false }] },
        { status: 'offline', percent: null, remainingSec: null, remainingAt: null, elapsedSec: null, layer: null, layers: null,
          file: null, message: null, bed: null, bedTarget: null, chamber: null, tools: [] },
      ];
      return json({ enabled: k.enabled === true, printers: (k.printers || []).slice(0, 4).map((p, i) => ({
        name: String(p.name || '').trim() || 'Printer', state: k.enabled === true ? 'connected' : 'off', errorKind: null,
        updated: k.enabled === true ? now() - 2000 : null, job: k.enabled === true ? jobs[i % 2] : null })) });
    }
    // an Unraid container's picture, only for an id handed out below; the others keep their first letter
    if (path === '/api/truenas/icon') {
      const color = UNRAID_ICONS[String(q.get('id')).replace(/^icon-/, '')];
      return color ? new Response(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48"><rect width="48" height="48" rx="11" fill="${color}"/><path d="M24 11l12 7v13l-12 7-12-7V18z" fill="#fff" opacity=".9"/></svg>`,
        { headers: { 'Content-Type': 'image/svg+xml' } }) : new Response('', { status: 404 });
    }
    // Settings › NAS servers › Test: a server with a pinned certificate and a key that logs in
    if (path === '/api/truenas/test' && method === 'POST') return json((parse(body) || {}).type === 'unraid'
      ? { ok: true, errorKind: null, fingerprint: null, hostname: 'tower', version: '7.2.0' }
      : (parse(body) || {}).type === 'proxmox' ? { ok: true, errorKind: null, fingerprint: null, hostname: 'pve1, pve2', version: '9.1.2' }
      : { ok: true, errorKind: null, fingerprint: null, hostname: 'nas', version: '25.04.2.6' });
    // NAS servers: the agent's last read of each server (made up; never an address, a user, a key or a serial number).
    // A TrueNAS server's live figures wander a little, as TrueNAS pushes them every few seconds; an Unraid server has none
    if (path === '/api/truenas') {
      const k = (await config()).trueNas || { enabled: true, servers: [{ name: 'NAS' }] };
      const on = k.enabled === true, t = now(), wave = (n) => Math.sin(t / 7000 + n);
      const scan = (fn, state, end, percent) => ({ function: fn, state, end, percent, errors: 0 });
      const GB = 1e9, TB = 1e12, day = 86400000;
      const disk = (name, role, temp, size, more = {}) => ({ name, role, pool: role === 'pool' ? 'cache' : null, status: 'DISK_OK', healthy: true, temp, errors: 0,
        size, spinning: true, rotational: role !== 'pool', ...more });
      const app = (name, state, healthy, autoStart = true, upSec = null, stoppedSec = null, exitCode = null) => ({ name, state, healthy, autoStart, upSec, stoppedSec, exitCode,
        icon: UNRAID_ICONS[name] ? 'icon-' + name : null });
      // Unraid: an array of three data disks and a parity disk, one of them spun down, a two-SSD cache pool and a few containers
      const unraid = (s) => !on ? { name: String(s.name || '').trim() || 'Unraid', type: 'unraid', state: 'off', errorKind: null, updated: null,
        info: null, array: null, pools: null, disks: null, notices: null, alerts: null, docker: null } : {
        name: String(s.name || '').trim() || 'Unraid', type: 'unraid', state: 'connected', errorKind: null, updated: t - 20000,
        info: { hostname: 'tower', version: '7.2.0', uptimeSec: 278520, uptimeAt: t - 20000 },
        array: { state: 'STARTED', used: 14.23 * TB, size: 23.99 * TB, disks: 3, parities: 1,
          check: { status: 'COMPLETED', progress: null, errors: 0, started: t - 9 * day - 8 * 3600000, ended: t - 9 * day } },
        pools: [{ name: 'cache', status: 'DISK_OK', healthy: true, used: 312.4 * GB, size: 980.1 * GB, disks: 2, errors: 0 }],
        disks: [disk('parity', 'parity', 34, 8.0 * TB), disk('disk1', 'data', 36, 8.0 * TB), disk('disk2', 'data', 38, 8.0 * TB),
          disk('disk3', 'data', null, 8.0 * TB, { spinning: false }), disk('cache', 'pool', 41, 1.0 * TB), disk('cache2', 'pool', 43, 1.0 * TB)],
        notices: { info: 2, warning: 1, alert: 0 },
        alerts: [{ level: 'WARNING', subject: 'Disk 2 temperature', text: 'Disk 2 reached 46 °C', at: t - 5 * 3600000 }],
        docker: [app('backup', 'EXITED', null, false, null, 9 * 86400, 0), app('database', 'RUNNING', true, true, 2 * 86400), app('downloads', 'RUNNING', null, true, 47 * 3600),
          app('streaming', 'RUNNING', true, true, 2 * 86400), app('photos', 'RUNNING', false, true, 10 * 3600), app('web', 'RUNNING', null, true, 300)],
      };
      // Proxmox VE: a cluster of two nodes with a few machines, a storage on each node and a shared one
      const node = (name, cpu, mem, memTotal, uptimeSec) => ({ name, up: true, cpu, mem: mem * 2 ** 30, memTotal: memTotal * 2 ** 30, uptimeSec, uptimeAt: t - 10000 });
      const guest = (name, kind, on, cpu, mem, memTotal) => ({ name, kind, node: on, state: cpu == null ? 'STOPPED' : 'RUNNING', cpu: cpu ?? null,
        mem: cpu == null ? null : mem * 2 ** 30, memTotal: cpu == null ? null : memTotal * 2 ** 30, uptimeSec: cpu == null ? null : 172800 });
      const machines = [guest('database', 'vm', 'pve1', 18, 5.2, 8), guest('dns', 'ct', 'pve2', 1, 0.1, 0.5), guest('git', 'ct', 'pve1', 3, 0.9, 2),
        guest('home', 'vm', 'pve2', 12, 2.8, 4), guest('web', 'ct', 'pve1', 7, 0.4, 1), guest('desktop', 'vm', 'pve1'), guest('test', 'vm', 'pve2')];
      const proxmox = (s) => ({ name: String(s.name || '').trim() || 'Proxmox', type: 'proxmox', state: on ? 'connected' : 'off', errorKind: null, updated: on ? t - 10000 : null,
        ...(on ? { version: '9.1.2', nodes: [node('pve1', 24, 38.4, 64, 2160000), node('pve2', 9, 11.2, 32, 777600)], guests: machines, guestCount: 7, guestsRunning: 5,
          storages: [{ name: 'backup', node: null, shared: true, used: 5.1 * TB, size: 8 * TB }, { name: 'local', node: 'pve1', shared: false, used: 212 * GB, size: 960 * GB },
            { name: 'local', node: 'pve2', shared: false, used: 96 * GB, size: 480 * GB }],
          totals: { cpu: 24, cpuNode: 'pve1', mem: 49.6 * 2 ** 30, memTotal: 96 * 2 ** 30, used: 5.1 * TB + 308 * GB, size: 8 * TB + 1440 * GB, nodes: 2, storages: 3, nodesUp: 2, cpus: 16 } } : {}) });
      return json({ enabled: on, at: t, servers: (k.servers || []).slice(0, 4).map((s, i) => s.type === 'unraid' ? unraid(s) : s.type === 'proxmox' ? proxmox(s) : !on ? { name: String(s.name || '').trim() || 'TrueNAS', type: 'truenas', state: 'off', errorKind: null, updated: null, info: null, pools: null, boot: null, live: null } : {
        name: String(s.name || '').trim() || 'TrueNAS', type: 'truenas', state: 'connected', errorKind: null, updated: t - 20000,
        info: { hostname: i ? 'backup' : 'nas', version: '25.04.2.6', uptimeSec: 1714065 - i * 86400, uptimeAt: t - 20000, model: 'AMD Ryzen 7 5700G with Radeon Graphics', cores: 16, load: [0.57, 0.7, 0.7] },
        pools: [
          { name: 'tank', status: 'ONLINE', healthy: true, warning: false, used: 11140636442624, size: 22985773105152, layout: 'RAIDZ1', vdevs: 1, disks: 4, errors: 0, scan: scan('SCRUB', 'FINISHED', t - 12 * 86400000, null) },
          { name: 'fast', status: 'ONLINE', healthy: true, warning: false, used: 331804299264, size: 999663501312, layout: 'MIRROR', vdevs: 1, disks: 2, errors: 0, scan: scan('SCRUB', 'FINISHED', t - 5 * 86400000, null) },
        ],
        boot: { name: 'boot-pool', status: 'ONLINE', healthy: true, warning: false, used: 24834400256, size: 238370684928, layout: 'DISK', vdevs: 1, disks: 1, errors: 0, scan: scan('SCRUB', 'FINISHED', t - 3 * 86400000, null) },
        live: { cpu: Math.round((12 + 6 * wave(0)) * 10) / 10, cpuTemp: 58 + Math.round(2 * wave(1)), memTotal: 33518276608, memAvailable: 7038345216, arc: 5868065416,
          rx: Math.round(110000 + 90000 * wave(2)), tx: Math.round(150000 + 120000 * wave(3)), at: t - 1000 },
        alerts: [
          { level: 'WARNING', klass: 'SSHLoginFailures', text: '3 SSH login failures in the last 24 hours', at: t - 2 * 3600000 },
          { level: 'INFO', klass: 'HasUpdate', text: 'An update is available. Go to System › Update to download and apply it.', at: t - 26 * 3600000 },
        ],
        disks: [
          { name: 'sda', type: 'HDD', model: 'WDC WD60EFPX', size: 6001175126016, pool: 'tank', temp: 36, min: 35, max: 37 },
          { name: 'sdb', type: 'HDD', model: 'WDC WD60EFPX', size: 6001175126016, pool: 'tank', temp: 37, min: 36, max: 38 },
          { name: 'sdc', type: 'HDD', model: 'WDC WD60EFPX', size: 6001175126016, pool: 'tank', temp: 47, min: 45, max: 48 },
          { name: 'nvme0n1', type: 'SSD', model: 'Samsung SSD 980 1TB', size: 1000204886016, pool: 'fast', temp: 44, min: 43, max: 47 },
          { name: 'sdd', type: 'SSD', model: 'CT240BX500SSD1', size: 240057409536, pool: 'boot-pool', temp: 31, min: 30, max: 31 },
        ],
      }) });
    }    // Bambu Lab printers: the agent's last report of each printer (made up; never an address, a serial number or a code)
    if (path === '/api/bambu') {
      const job = (status, percent, remainingMin, layer, layers, file, temps) => ({ status, percent, remainingMin, remainingAt: now() - 30000, layer, layers, file,
        nozzle: temps[0], nozzleTarget: temps[1], bed: temps[2], bedTarget: temps[3], chamber: temps[4] ?? null, errorCode: null });
      return json({ enabled: true, printers: [
        { name: 'X2D', state: 'connected', errorKind: null, updated: now() - 2000, job: job('RUNNING', 42, 97, 118, 284, 'Planetary gearbox v3', [219.5, 220, 59.8, 60, 38]) },
        { name: 'A1', state: 'connected', errorKind: null, updated: now() - 5000, job: job('FINISH', 100, 0, 96, 96, 'Cable clips', [32, 0, 30, 0]) },
      ] });
    }
    // A printer's camera: the picture the agent would pull from the printer's own stream (made up here)
    if (path === '/api/bambu/camera') {
      const c = await config();
      const w = panelWidget(c, q.get('widget'), 'bambu');
      if (!w) return json({ error: "this Bambu widget isn't on an enabled page of this phone" }, 404);
      // only the two camera modes, and only the printer the widget names
      const mode = String(w.options?.camera || 'off').trim().toLowerCase();
      if (mode !== 'snapshot' && mode !== 'live') return json({ state: 'off' }, 404);
      const named = String(w.options?.printer || '').trim();
      const asked = String(q.get('printer') || '').trim();
      if (!named || (asked && asked.toLowerCase() !== named.toLowerCase())) return json({ state: 'notFound' }, 404);
      const name = named;
      const svg = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 320 180"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1">'
        + '<stop offset="0" stop-color="#1f2937"/><stop offset="1" stop-color="#0b1220"/></linearGradient></defs>'
        + '<rect width="320" height="180" fill="url(#g)"/><circle cx="160" cy="80" r="34" fill="none" stroke="#2dd4bf" stroke-width="6"/>'
        + '<circle cx="160" cy="80" r="12" fill="#2dd4bf"/><text x="160" y="152" text-anchor="middle" font-family="system-ui,sans-serif" '
        + 'font-size="20" font-weight="700" fill="#e5e7eb">' + name.replace(/[<>&]/g, '') + '</text></svg>';
      return new Response(svg, { status: 200, headers: { 'Content-Type': 'image/svg+xml', 'Cache-Control': 'no-store' } });
    }
    // the Steam library as the agent reads it from Steam's files: made-up games, covers drawn below
    if (path === '/api/steam/library') {
      const c = await config();
      const mine = shownWidgets(c).filter((w) => w.type === 'steam-library');
      return json({ enabled: mine.length > 0, found: true, error: null, running: '900010',
        games: DEMO_GAMES.map(([id, name, hoursAgo, state, progress]) => ({ id, name, lastPlayed: hoursAgo == null ? 0 : Math.floor(now() / 1000) - hoursAgo * 3600,
          sizeGb: 12.5, state, progress, cover: true })),
        // games found on this computer outside Steam (OtherGames)
        // (shortcuts: the ids of your shortcuts that start a program in the game's folder; none here)
        others: mine.length ? DEMO_OTHERS.map(([id, name, source]) => ({ id, name, source, cover: false, shortcuts: [] })) : [] });
    }
    // the favorites picker lists the games found outside Steam too, by name, like the agent
    if (path === '/api/steam/games') {
      return json([...DEMO_GAMES, ...DEMO_OTHERS].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name)));
    }
    if (path === '/api/steam/launch' && method === 'POST') {
      // the asking widget's own option, like the agent (PanelWidgets.Find): another widget's does not count; a game
      // found outside Steam needs an option of its own on top of the Steam one
      const options = panelWidget(await config(), q.get('widget'), 'steam-library')?.options;
      if (String(q.get('id')).startsWith('x:') && options?.allowLaunch === true) {
        if (options?.allowLaunchOthers !== true) {
          return json({ error: 'Turn on "Let the phone start the games found outside Steam" in this Game library widget\'s settings', code: 'othersoff' }, 400);
        }
        return DEMO_OTHERS.some((g) => g[0] === q.get('id')) ? json({ ok: true }) : json({ error: 'That game is not installed', code: 'notinstalled' }, 400);
      }
      if (options?.allowLaunch !== true) {
        return json({ error: 'Turn on "Let the phone start games" in this Steam library widget\'s settings', code: 'off' }, 400);
      }
      return DEMO_GAMES.some((g) => g[0] === q.get('id')) ? json({ ok: true }) : json({ error: 'That game is not installed', code: 'notinstalled' }, 400);
    }
    if (path === '/api/lyrics/files' && method === 'POST') return json({ files: /^([A-Z]:\\|\/)./i.test(JSON.parse(body).folder) ? 128 : null });
    // timed lyrics for the first made-up song, plain ones for the second, none for the third (LRCLIB is not asked)
    if (path === '/api/lyrics') {
      // the asking widget's own lookup option, like the agent (PanelWidgets.Find): another widget's does not count
      const own = !!(await config()).lyrics?.folder; // the user's own .lrc files need no lookup (#669)
      const source = own ? 'file' : (await config()).lyrics?.server ? 'server' : null;
      const asking = panelWidget(await config(), q.get('widget'), 'lyrics');
      if (!asking || (asking.options?.lookup !== true && !own)) return json({ status: 'off' });
      const [title, artist] = TRACKS[player.track];
      const stamp = (s) => `[${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}.00]`;
      if (player.track === 0) return json({ status: 'ok', title, artist, synced: DEMO_LYRICS.map(([s, l]) => `${stamp(s)} ${l}`).join('\n'), plain: DEMO_LYRICS.map((x) => x[1]).join('\n'), instrumental: false, source });
      if (player.track === 1) return json({ status: 'ok', title, artist, synced: null, plain: DEMO_LYRICS.slice(1, 7).map((x) => x[1]).join('\n'), instrumental: false, source });
      return json({ status: 'notfound', title, artist });
    }
    if (path === '/api/steam/avatar') {
      const ada = q.get('id') === '76561198000000001';
      const letter = ada ? 'A' : 'L', fill = ada ? '#7c3aed' : '#2563eb';
      const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96"><rect width="96" height="96" rx="48" fill="${fill}"/><text x="48" y="64" font-family="system-ui,sans-serif" font-size="48" font-weight="700" text-anchor="middle" fill="#fff">${letter}</text></svg>`;
      return new Response(svg, { headers: { 'Content-Type': 'image/svg+xml' } });
    }
    if (path === '/api/discord/watch' && method === 'POST') {
      // like DiscordMonitor.Watch: only listed servers, only while a widget shows channels, for 30 s
      const c = await config();
      const ids = (q.get('guilds') || '').split(',').filter((g) => ['g1', 'g2'].includes(g));
      if (!dcOn(c) || !shownWidgets(c).some((w) => w.type === 'discord' && w.options?.channels !== false)) return json({ watched: [] });
      for (const g of ids) dc.watched[g] = now() + 30000;
      return json({ watched: ids });
    }
    if (path === '/api/discord/share') {
      // screen share (off unless discord.screenShare is on): a few running apps; only the game shares directly
      const sc = await config();
      if (!dcShareState(sc)) return json({ enabled: false });
      // the agent reads it as a bool: anything but true or false is refused, as ASP.NET does
      if (q.has('apps') && !/^(true|false)$/i.test(q.get('apps'))) return json({}, 400);
      // the app list and the name of what is shared only for the Discord widget's share view, as the agent does
      const withApps = /^true$/i.test(q.get('apps') || '') && dcShare(sc);
      return json({ enabled: true, ready: true, inCall: !!dc.in, active: !!dc.sharing, name: withApps ? dc.sharing : null,
        apps: withApps ? [{ pid: 4242, name: 'Space Racers' }, { pid: 77, name: 'Firefox' }, { pid: 91, name: 'Visual Studio Code' }] : null });
    }
    if (path.startsWith('/api/discord/share/') && method === 'POST') {
      const c = await config();
      const no = (code, error) => json({ error, code }, 400); // DiscordShareError
      const a = path.slice(19);
      // the current-channel bar may only stop a share
      if (!dcControl(c) && !(a === 'stop' && dcBar(c))) return no('control', "controlling Discord is turned off in the widget's settings");
      if (c.discord?.screenShare !== true) return no('off', 'screen share is turned off');
      if (a === 'stop') dc.sharing = null;
      else if (!dc.in) return no('noCall', 'join a voice channel first');
      else if (dc.sharing) return no('sharing', 'you are already sharing');
      else if (a === 'pick') dc.sharing = 'Screen 1';
      else if (a === 'app' && q.get('pid') === '4242') dc.sharing = 'Space Racers';
      else if (a === 'app') return no('notDirect', 'Discord can\'t share this app directly: use "Choose on PC"');
      else return no('failed', 'unknown action');
      return json({ ok: true });
    }
    if (path === '/api/discord/chat') {
      // read-only chat (off unless discord.chat is on): one server with two text channels, a few messages
      if (!dcChat(await config())) return json({ enabled: false });
      // the agent reads them as bools: anything but true or false is refused, as ASP.NET does
      if (q.has('picker') && !/^(true|false)$/i.test(q.get('picker'))) return json({}, 400);
      if (q.has('peek') && !/^(true|false)$/i.test(q.get('peek'))) return json({}, 400);
      const picker = /^true$/i.test(q.get('picker') || '');
      const peek = /^true$/i.test(q.get('peek') || '');
      if (!picker && !peek) dc.chatSeen = true;
      const text = { t1: ['general', [['Ada', 'are you joining?'], ['Linus', 'in 5 min']]], t2: ['memes', [['Ada', 'look at this']]] };
      const id = dc.chatIn ?? (dc.in ? 'c1' : null);
      const msgs = id === null || picker ? [] : (text[id]?.[1] ?? [['Ada', 'hi from the call']]).map(([author, body], i) => ({ id: id + i, author, authorId: author, avatar: null, color: null, bot: false, text: body, ts: START - (5 - i) * 60e3, attachments: 0, embed: null, self: author === 'demo', mention: /\B@demo\b/i.test(body) }));
      return json({ enabled: true, ready: true, picker, voice: !dc.chatIn, callName: dc.in ? 'Game night' : null,
        channel: id === null ? null : { id, name: text[id]?.[0] ?? 'Game night', guild: 'Friends', voice: !dc.chatIn }, messages: msgs,
        servers: [{ id: 'g1', name: 'Friends', icon: null, unread: !dc.chatSeen }],
        channels: picker && q.get('guild') === 'g1' ? [{ id: 't1', name: 'general', unread: !dc.chatSeen }, { id: 't2', name: 'memes', unread: false }] : null });
    }
    // the soundboard (DiscordMonitor.SoundsAsync): Discord's own sounds and two of Friends', only while you are in a call
    if (path === '/api/discord/sounds') {
      const c = await config();
      if (!dcOn(c) || !shownWidgets(c).some((w) => w.type === 'discord')) return json({ ready: false, code: 'off' });
      const control = c.discord?.allowControl === true || dcControl(c); // ControlAllowed(cfg, "sound"): the bar's Control doesn't count
      if (!dc.in) return json({ ready: false, code: 'noCall', control });
      return json({ ready: true, control, sounds: DEMO_SOUNDS.map(([id, name, emoji, guildId]) => ({ id, name, emoji, guildId })) });
    }
    if (path === '/api/discord/sound' && method === 'POST') {
      const c = await config();
      const no = (code, error) => json({ error, code }, 400);
      if (!(c.discord?.allowControl === true || dcControl(c))) return no('off', "controlling Discord is turned off in the widget's settings and in Settings › General › Discord");
      if (!dc.in) return no('noCall', 'join a voice channel to play sounds');
      const snd = DEMO_SOUNDS.find(([id, , , guildId]) => id === q.get('id') && (guildId || '') === (q.get('guild') || ''));
      if (!snd) return no('unknown', 'not a sound Discord listed');
      // Discord's own cooldown, passed on in its words
      if (dc.soundAt && now() - dc.soundAt < 1500) return no('refused', 'You are on cooldown');
      dc.soundAt = now(); dc.played = snd[1];
      return json({ ok: true });
    }
    if (path === '/api/discord/chat/choose' && method === 'POST') { const ch = q.get('channel'); dc.chatIn = ch === 'voice' ? null : ch; return json({ ok: true }); }
    if (path === '/api/discord/chat/open' && method === 'POST') {
      const c = await config();
      if (!dcChatOpen(c)) return json({ error: "controlling Discord is turned off in the widget's settings" }, 400);
      return dcChat(c) ? json({ ok: true }) : json({ error: 'the chat is turned off' }, 400);
    }
    if (path.startsWith('/api/discord/') && method === 'POST') {
      const dcCfg = await config();
      const a = path.slice(13);
      if (!dcVoice(dcCfg, a)) return json({ error: "controlling Discord is turned off in the widget's settings and in Settings › General › Discord" }, 400);
      if (a === 'mute') dc.muted = !dc.muted; else if (a === 'deafen') dc.deaf = !dc.deaf; else if (a === 'inputmode') dc.ptt = !dc.ptt; else if (a === 'leave') dc.in = null; else if (a === 'join') dc.in = q.get('channel'); else return json({ error: 'unknown action' }, 400);
      return json({ ok: true });
    }
    if (path === '/api/phones') return json([
      { id: '3f9a1c0d7b2e', model: 'UMIDIGI BISON', lastSeen: now() - 2000, via: 'USB', webView: 'com.google.android.webview/134.0.6998.135', webviewProblem: null, name: null, pages: null, appVersion: VERSION },
      { id: 'c81e728d9d4c', model: 'samsung SM-X200', lastSeen: now() - 140000, via: 'Wi-Fi', webView: 'com.google.android.webview/134.0.6998.135', webviewProblem: null, name: null, pages: null, appVersion: VERSION },
    ]);
    if (path === '/api/sensors') return json({ sensors: demoSensors() });
    if (path === '/api/network/adapters') return json([{ name: 'Ethernet', description: 'Intel(R) Ethernet Controller I225-V', auto: true },
      { name: 'Wi-Fi', description: 'Intel(R) Wi-Fi 6E AX211 160MHz', auto: true }, { name: 'WireGuard', description: 'WireGuard Tunnel', auto: false }]);
    // ClipboardHistory: the demo plays a widget whose "Remember" option is on, with a few copies
    // (kept between calls, so Clear empties it until the page is loaded again)
    if (path === '/api/clipboard' && method === 'GET') {
      if (!demoClipboard) {
        const n = Date.now();
        demoClipboard = [
          { id: 3, text: 'git push origin feature/login', chars: 29, at: n - 40e3 },
          { id: 2, text: 'https://example.com/docs/getting-started', chars: 40, at: n - 6 * 60e3 },
          { id: 1, text: 'Meeting moved to 15:30, same room.', chars: 34, at: n - 52 * 60e3 }];
      }
      return json({ recording: true, windows: true, items: demoClipboard });
    }
    if (path === '/api/clipboard/clear' && method === 'POST') { demoClipboard = []; return json({ ok: true }); }
    if (path.startsWith('/api/clipboard/') && method === 'POST') {
      const id = +path.slice('/api/clipboard/'.length);
      return (demoClipboard || []).some((it) => it.id === id) ? json({ ok: true }) : json({ error: 'That copy is gone' }, 404);
    }
    if (path === '/api/batteries') return json({ devices: [
      { id: 'demo-battery-1', name: 'WH-1000XM5', level: 64, kind: 'headphones', charging: null },
      { id: 'demo-battery-2', name: 'MX Master 3S', level: 85, kind: 'mouse', charging: null },
      { id: 'demo-battery-3', name: 'MX Keys', level: 18, kind: 'keyboard', charging: null },
      { id: 'demo-battery-4', name: 'Xbox Wireless Controller', level: 40, kind: 'controller', charging: null },
    ] });
    // photo frame: like the agent, ids from an enabled page's widget, then one image by id (generated pictures here)
    if (path === '/api/photos') { const c = await config(); return json(photosOn(c) ? { ids: DEMO_PHOTOS.map((p) => p[0]), error: null, scanning: false } : { ids: [], error: 'Add a Photo frame widget to a page to show photos', scanning: false }); }
    // a photo's caption: like PhotoFrame.NameOf, only for the asking widget with "Show the file name" on
    if (path.startsWith('/api/photos/') && path.endsWith('/name')) {
      const c = await config();
      const p = DEMO_PHOTOS.find((x) => x[0] === decodeURIComponent(path.slice(12, -5)));
      return json({ name: p && panelWidget(c, q.get('widget'), 'photos')?.options?.filename === true ? p[3] : null });
    }
    if (path.startsWith('/api/photos/')) {
      const p = DEMO_PHOTOS.find((x) => x[0] === decodeURIComponent(path.slice(12)));
      if (!p || !photosOn(await config())) return json({ error: 'Unknown photo' }, 404);
      const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1600 1000"><defs><linearGradient id="g" x2="1" y2="1"><stop offset="0" stop-color="${p[1]}"/><stop offset="1" stop-color="${p[2]}"/></linearGradient></defs><rect width="1600" height="1000" fill="url(#g)"/><circle cx="1220" cy="260" r="120" fill="#fff8" /><path d="M0 820 L420 520 L760 760 L1100 480 L1600 860 V1000 H0Z" fill="#0006"/></svg>`;
      return new Response(svg, { status: 200, headers: { 'Content-Type': 'image/svg+xml' } });
    }
    // spectrum bars and Custom HTML with spectrum enabled: like the agent, frames only for a widget on an enabled page; a made-up beat with a bass kick here
    if (path === '/api/spectrum') {
      // and a Pet's screen face that reacts to sound (not a PNG character): SpectrumAnalyzer.Shown()
      const singingPet = (w) => w.type === 'pet' && w.options?.look === 'screen' && w.options?.reactMusic !== false && !String(w.options?.sprites || '').trim();
      const shown = shownWidgets(await config()).some((w) => w.type === 'spectrum' || (w.type === 'html' && w.options?.spectrum === true) || singingPet(w));
      const s = Date.now() / 1000, kick = Math.max(0, Math.cos(s * Math.PI * 2 * 2)) ** 6;
      const b = shown ? Array.from({ length: 48 }, (_, i) => Math.round(Math.max(0, Math.min(100,
        78 - i * 0.7 + (i < 8 ? kick * 22 : 0) + 14 * Math.sin(s * (2.1 + i * 0.37) + i) + 6 * Math.sin(s * 9.7 + i * 1.3))))) : null;
      return json({ shown, active: shown, fps: 30, b });
    }
    if (path === '/api/work/show' && method === 'POST') return json({ ok: true });
    if (path === '/api/feeds') { const c = await config(); return json({ items: DEMO_FEEDS(), updated: now(), errors: [], canOpen: feedsCanOpen(c) }); }
    if (path === '/api/feeds/open' && method === 'POST') {
      if (!feedsCanOpen(await config())) return json({ error: 'Opening articles is off: turn on "Open articles on the PC" in the News feeds widget\'s settings' }, 400);
      return DEMO_FEEDS().some((i) => i.id === q.get('id') && i.openable) ? json({ ok: true }) : json({ error: 'That headline is no longer in the list' }, 400);
    }
    if (path === '/api/apps') { const c = await config(); return json({ supported: true, canOpen: widgets(c).some((w) => w.type === 'apps'), apps: DEMO_APPS }); }
    if (path === '/api/apps/open' && method === 'POST') {
      if (!widgets(await config()).some((w) => w.type === 'apps')) return json({ error: 'Add an All apps widget to a page to open apps from the phone' }, 400);
      return DEMO_APPS.some((a) => a.id === q.get('id')) ? json({ ok: true }) : json({ error: 'Unknown app' }, 400);
    }
    // Dictation: the demo PC "types" the text if that widget allows it (Dictation.TypeAsync)
    // Camera: like CameraFeeds, a picture only for a camera widget on an enabled page with a camera chosen; the demo's
    // "camera" draws a moving sweep with the time instead of a stream
    // the displays a Camera widget on this computer's desktop can switch between (DisplayLayout): the demo PC has two
    if (path === '/api/camera/displays') {
      const c = await config();
      const w = panelWidget(c, q.get('widget'), 'camera');
      const source = (c.cameras?.sources || []).find((s) => s.id === w?.options?.camera);
      if (!w || !c.cameras?.desktop || source?.kind !== 'desktop') return json({}, 404);
      return json({ displays: [{ w: 2560, h: 1440 }, { w: 1920, h: 1080 }] });
    }
    if (path === '/api/camera') {
      const c = await config();
      const w = panelWidget(c, q.get('widget'), 'camera');
      if (!w) return json({ state: 'unknown' }, 404);
      const source = (c.cameras?.sources || []).find((s) => s.id === w.options?.camera);
      if (!source) return json({ state: 'pick' }, 404);
      // this computer's screen (#1131): its own switch, and over Wi-Fi only when allowed (the demo's phone is on Wi-Fi
      // when window.__demoTransport says so)
      // A browser tab (the /cast page) follows the same switches and sign; the demo shares one only while
      // window.__demoTab is set, like a page that is open and sharing
      const computer = source.kind === 'desktop' || source.kind === 'tab';
      if (computer && !c.cameras.desktop) return json({ state: 'screen-off' }, 403);
      if (computer && window.__demoTransport === 'wifi' && !c.cameras.desktopOverWifi) return json({ state: 'screen-wifi' }, 403);
      // the screen only to a widget that shows its sign (screen=1), and that sign only over the screen
      if (computer !== (q.get('screen') === '1')) return json({ state: 'screen-changed' }, 409);
      if (source.kind === 'tab' && !window.__demoTab) return json({ state: 'tab-waiting' }, 503);
      const d = new Date(), x = (d.getTime() / 25) % 640;
      const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 360"><rect width="640" height="360" fill="#1f2937"/><rect y="250" width="640" height="110" fill="#374151"/><rect x="${x.toFixed(0)}" y="0" width="6" height="360" fill="#22d3ee" opacity=".5"/><text x="16" y="34" fill="#fff" font-family="monospace" font-size="22">CAM 1  ${d.toTimeString().slice(0, 8)}</text></svg>`;
      return new Response(svg, { status: 200, headers: { 'Content-Type': 'image/svg+xml', 'Cache-Control': 'no-store' } });
    }
    if (path === '/api/conversation/process' && method === 'POST') {
      const w = panelWidget(await config(), q.get('widget'), 'ha-voice');
      if (!w)
        return json({ error: 'the Home Assistant voice widget is not enabled', errorCode: 'widgetDisabled' }, 403);
      if (w.options?.control !== true)
        return json({ error: 'voice control is turned off', errorCode: 'widgetDisabled' }, 403);
      const cleanText = (value) => {
        if (typeof value !== 'string') return '';
        return value.replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]+/g, ' ').trim()
          .split(/\s+/).filter(Boolean).join(' ');
      };
      let requestBody = null;
      try { requestBody = typeof body === 'string' ? JSON.parse(body) : body; } catch (_) {}
      const recognized = cleanText(requestBody?.text || '');
      if (!recognized) return json({ error: 'nothing was recognized', errorCode: 'nothingRecognized' }, 400);
      if (recognized.length > 1000) return json({ error: 'the text is too long', errorCode: 'textTooLong' }, 413);
      return json({ ok: true, reply: 'Demo: Home Assistant would answer your command.' });
    }
    // the screen's clipboard both ways (Dictation.CopyFromComputer / PasteAsync): a Camera widget that controls the screen only
    if (path === '/api/dictate/clipboard') {
      if (!demoScreenControl(await config(), q.get('widget')))
        return json({ error: "only a Camera widget that controls this computer's screen shares the clipboard" }, 403);
      if (method !== 'POST') return json({ text: 'Copied on the demo computer' });
      let pasted = null;
      try { pasted = typeof body === 'string' ? JSON.parse(body) : body; } catch (_) {}
      if (!pasted?.text) return json({ error: 'nothing to paste' }, 400);
      return pasted.text.length > 100000 ? json({ error: 'the text is too long' }, 413) : json({ ok: true });
    }
    if (path === '/api/dictate' && method === 'POST') {
      // the dictation widget, or (as a keyboard) a Camera widget that controls this computer's screen
      const c = await config();
      const screen = demoScreenControl(c, q.get('widget'));
      if (!screen && panelWidget(c, q.get('widget'), 'dictate')?.options?.control !== true)
        return json({ error: 'typing is off: turn on "Type the text on the computer" in the dictation widget\'s settings' }, 403);
      // a key of the widget's key row, like Dictation.Combo: only these names, each modifier once
      if (q.has('key')) {
        const key = q.get('key'), mods = (q.get('mods') || '').split(',').map((m) => m.trim()).filter(Boolean);
        const screenKey = screen && (['delete', 'insert', 'home', 'end', 'pageup', 'pagedown', 'space', 'win'].includes(key) || /^([a-z0-9]|f([1-9]|1[0-2]))$/.test(key));
        const known = (['enter', 'backspace', 'esc', 'tab', 'up', 'down', 'left', 'right'].includes(key) || screenKey)
          && mods.every((m) => ['ctrl', 'alt', 'shift'].includes(m) || (screen && m === 'win')) && new Set(mods).size === mods.length && !mods.includes(key);
        return known ? json({ ok: true }) : json({ error: 'not a key the dictation widget can press' }, 400);
      }
      const text = String(q.get('text') || '').replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]+/g, screen ? '' : ' ');
      return (screen ? text : text.trim()) ? json({ ok: true }) : json({ error: 'nothing to type' }, 400);
    }
    // App console: the demo PC always has Photoshop in front; like AppConsole, only enabled pages count
    if (path === '/api/console') {
      const w = consoleWidget(await config(), q.get('widget'));
      if (!w) return json({ error: "this app console widget isn't on an enabled page of this phone" }, 404);
      return json({ supported: true, control: w.options?.control === true, profile: DEMO_CONSOLE });
    }
    if (path.startsWith('/api/console/') && method === 'POST') {
      if (consoleWidget(await config(), q.get('widget'))?.options?.control !== true)
        return json({ error: 'sending keys is off: turn on "Send keys to the computer" in the app console widget\'s settings' }, 403);
      const [, , , profile, slot] = path.split('/');
      const ok = profile === DEMO_CONSOLE.id && (/^dial-(left|right|press)$/.test(slot) || (/^k(0|[1-9]\d*)$/.test(slot) && +slot.slice(1) < DEMO_CONSOLE.keys.length));
      return ok ? json({ ok: true }) : json({ error: 'nothing is set for this key' }, 404);
    }
    // Numpad (#909): like Numpad.Press, only the 17 fixed ids, for a widget on an enabled page with its control on
    if (path.startsWith('/api/numpad/') && method === 'POST') {
      const key = decodeURIComponent(path.split('/')[3] || '');
      if (!/^(numlock|divide|multiply|subtract|add|enter|decimal|[0-9])$/.test(key)) return json({ error: 'no such keypad key' }, 404);
      if (panelWidget(await config(), q.get('widget'), 'numpad')?.options?.control !== true)
        return json({ error: 'sending keys is off: turn on "Send keypad keys to the computer" in the Numpad widget\'s settings' }, 403);
      return json({ ok: true });
    }
    if (path.startsWith('/api/obs/') && method === 'POST') {
      if (!allows(await config(), isObs)) return json({ error: "controlling OBS is turned off in the widget's settings" }, 400);
      return obsAct(path.slice(9), q.get('scene')) ? json({ ok: true }) : json({ error: 'unknown action' }, 400);
    }
    if (path === '/api/ha/entities') return json({ configured: true, error: null, entities: Object.keys(ha).sort().map((id) => ({ id, name: ha[id].name, switchable: /^(light|switch|lock|scene)\./.test(id) })) });
    if (path === '/api/ha/dashboards') return json({ configured: true, error: null, phoneUrl: (await config()).homeAssistant?.url || 'http://192.168.1.10:8123', views: [
      { path: 'lovelace/0', name: 'Overview › Home' }, { path: 'desk-panel/home', name: 'Desk panel › Home' }, { path: 'desk-panel/climate', name: 'Desk panel › Climate' }] });
    if (path === '/api/ha/states') return json(haStates((q.get('ids') || '').split(',').filter(Boolean)));
    if (path.startsWith('/api/ha/toggle/') && method === 'POST') { haToggle(decodeURIComponent(path.slice(15))); return json({ ok: true }); }
    if (path.startsWith('/api/docker/') && method === 'POST') {
      const [, , , id, action] = path.split('/');
      if (!allows(await config(), (t) => t === 'docker')) return json({ error: "starting and stopping containers is turned off in the widget's settings" }, 400);
      if (!['start', 'stop', 'restart'].includes(action)) return json({ error: 'unknown action' }, 400);
      const c = containers.find((x) => x.id === id);
      if (!c) return json({ error: 'unknown container' }, 400);
      if (c && action === 'stop') Object.assign(c, { state: 'exited', status: 'Exited (0) 1 second ago', cpu: null, mem: null, health: null });
      if (c && (action === 'start' || action === 'restart')) Object.assign(c, { state: 'running', status: 'Up 1 second', cpu: 2, mem: '40MiB', health: null });
      return json({ ok: true });
    }
    if (path === '/api/work') return json(work());
    if (path === '/api/procs') return json(procs(q.get('group') === 'app'));
    if (path === '/api/procs/detail') return json(procDetail(q.get('name'), q.get('group') === 'app'));
    if (path.startsWith('/api/widget/')) return json({ output: String(3 + Math.floor(Math.random() * 3)), at: now() - 8000, ok: true, running: false, durationMs: 412 });
    if (path === '/api/approvals' && method === 'GET') return json({ items: approvals.filter((a) => a.expiresAt > now()), now: Date.now() });
    if (path.startsWith('/api/approvals/') && method === 'POST') {
      const id = decodeURIComponent(path.slice(15));
      if (!approvals.some((a) => a.id === id)) return json({}, 404);
      approvals = approvals.filter((a) => a.id !== id);
      bc.postMessage({ type: 'decided', id });
      return json({ ok: true });
    }
    if (path === '/api/push' && method === 'GET') return json({ version: pushVersion, items: livePush() });
    if (path === '/api/push' && method === 'DELETE') {
      const baseVersion = pushVersion;
      for (const k of Object.keys(push)) delete push[k];
      pushVersion++;
      emit('push', { baseVersion, version: pushVersion, clear: true }, false);
      return json({});
    }
    if (path.startsWith('/api/push/') && method === 'DELETE') {
      const key = decodeURIComponent(path.slice(10));
      if (!push[key]) return json({}, 404);
      const baseVersion = pushVersion;
      delete push[key];
      pushVersion++;
      emit('push', { baseVersion, version: pushVersion, key, item: null }, false);
      return json({});
    }
    if (path.startsWith('/api/push/') && method === 'POST') {
      const key = decodeURIComponent(path.slice(10)), value = body == null || body === '' ? (q.has('value') ? parse(q.get('value')) : true) : parse(body), ttl = q.has('ttl') ? +q.get('ttl') : null;
      setPush(key, value, ttl);
      bc.postMessage({ type: 'push', key, value, ttl });
      return json({ ok: true, key, version: pushVersion });
    }
    if (path === '/api/rules/test' && method === 'POST') {
      // runs the rule's action once, like the agent's Test button
      const r = parse(body) || {};
      if (r.then === 'goto' && r.page) emit('goto', { page: r.page, rule: r.id || 'test', name: r.name || null, priority: r.priority ?? 5, countdown: r.countdownSec ?? null, hold: false });
      else if (r.then === 'notify') emit('notify', { title: r.name || 'PhoneBox', text: (r.text || 'test').replace('{detail}', 'test'), level: r.level || 'info', sound: r.sound === true ? true : null });
      else if (r.then === 'push' && r.key) {
        const value = r.pushValue ?? true;
        setPush(r.key, value);
        bc.postMessage({ type: 'push', key: r.key, value });
      }
      return json({ ok: true });
    }
    if (path === '/api/rules/pause' && method === 'POST') {
      const m = q.has('minutes') ? +q.get('minutes') : 60;
      rulesPaused = m > 0 ? now() + m * 60e3 : 0;
      return json({ pausedUntil: rulesPaused || null });
    }
    if (path === '/api/phone/battery' && method === 'POST') {
      phoneBattery = {
        level: Math.max(0, Math.min(100, +q.get('level') || 0)),
        plugged: q.get('plugged') === 'true',
        temp: q.has('temp') ? +q.get('temp') : null,
        at: now(),
        source: (q.get('source') || '').trim().toLowerCase() || null,
        usb: (q.get('usb') || '').trim().toLowerCase() || null,
      };
      return json({ ok: true });
    }
    if (path === '/api/charge') return json({ phone: phoneBattery, power: null, switchedAt: null, error: null });
    if (path === '/api/notify' && method === 'POST') {
      const d = parse(body), payload = typeof d === 'object' && d && !Array.isArray(d) ? d : { text: d == null ? '' : String(d) };
      if (!('text' in payload) && !('title' in payload)) return json({ error: 'give a text or a title' }, 400);
      return json(emit('notify', payload));
    }
    if (path.startsWith('/api/goto/') && method === 'POST')
      return json(emit('goto', { page: decodeURIComponent(path.slice(10)), countdown: q.has('countdown') ? Math.max(0, Math.min(30, +q.get('countdown') || 0)) : null }));
    if (path === '/api/refresh' && method === 'POST') return json(emit('refresh'));
    // settings page
    if (path === '/api/catalog') return json(await loadCatalog());
    // Settings › Plugins: the demo installs nothing, so the list is empty (an install answers a plain failure)
    if (path === '/api/plugins' || path === '/api/plugins/rescan') return json({ plugins: [], limits: { maxPlugins: 30, maxZipBytes: 4 * 1024 * 1024 }, version: String(cfgVersion()), before: null });
    // what the agent could not use in config.json: the demo has no such file (a test may give an answer of its own)
    if (path === '/api/settings/file') return json(window.__demoSettingsFile || { ignored: [], kept: null });
    if (path === '/api/settings') {
      if (method === 'PUT') {
        const { jellyfin: old = {}, kodi: oldKodi = {} } = await config(); // read first: nothing is waited for between the version check and the save
        // a save over settings that changed since this page loaded them is refused, as by the agent (X-Config-Version)
        const loaded = headers.get('X-Config-Version');
        if (loaded && +loaded !== cfgVersion()) return json({ error: 'The settings were changed in another tab or window after this one loaded them. Reload the page to see them; the changes made here were not saved.' }, 409);
        const c = parse(body);
        if (!c || typeof c !== 'object') return json({ error: 'the settings are not valid JSON' }, 400);
        (c.pages || []).forEach((p, i) => { p.id ||= `page-${i + 1}`; p.title ||= 'Page'; const seen = {}; (p.widgets || []).forEach((w) => { if (!w.id) { const n = (seen[w.type] = (seen[w.type] || 0) + 1); w.id = `${w.type}-${Date.now() % 100000}-${n}`; } }); });
        (c.shortcuts || []).forEach((s, i) => { s.id ||= `shortcut-${i + 1}`; });
        // Claude Code on other machines: a named row gets an id and a key, as the agent makes them (a demo key, not a real one)
        if (Array.isArray(c.claude?.remoteMachines)) {
          const rnd = (n) => Array.from(crypto.getRandomValues(new Uint8Array(n)), (b) => 'abcdefghijklmnopqrstuvwxyz0123456789'[b % 36]).join('');
          c.claude.remoteMachines = c.claude.remoteMachines.filter((m) => m && String(m.name || '').trim())
            .map((m) => ({ id: m.id || rnd(12), name: String(m.name).trim(), key: m.key || rnd(43) }));
        }
        if (c.jellyfin) { // the key is write-only: left out it is kept, for the same address only, and "" removes it
          const j = c.jellyfin, turnedOn = j.enabled && !old.enabled; // a stored mistake is refused only when it is turned on
          j.apiKey = (j.apiKey ?? (jfSame(j.url, old.url) ? old.apiKey : null))?.trim();
          j.url = j.url?.trim() || null;
          if (j.url && (turnedOn || j.url !== old.url) && !jfServer(j.url)) return json({ error: 'The Jellyfin address must start with https://, or with http:// for a server on your local network' }, 400);
          if (j.apiKey && (turnedOn || j.apiKey !== old.apiKey) && !jfKey(j.apiKey)) return json({ error: 'The Jellyfin API key can only have letters and digits' }, 400);
          if (!j.apiKey) delete j.apiKey;
          delete j.apiKeySet;
        }
        if (c.kodi) { // write-only too: kept for the same address, port and user name, and "" removes it
          const k = c.kodi, port = (c) => (+c.port > 0 && +c.port <= 65535 ? Math.trunc(+c.port) : 8080), kept = port(k) === port(oldKodi) && ['host', 'user'].every((f) => String(k[f] || '').trim().toLowerCase() === String(oldKodi[f] || '').trim().toLowerCase());
          k.password ??= kept ? oldKodi.password : null;
          if (!k.password) delete k.password;
          delete k.passwordSet;
          k.port = port(k);
        }
        if (Array.isArray(c.lights?.elgato)) { // as LightsConfig.Normalized: an id stays when its light is renamed, and no two are the same
          const ids = new Set();
          for (const l of c.lights.elgato) if (!/^[a-z0-9-]{1,48}$/.test(l.id || '') || ids.has(l.id)) delete l.id; else ids.add(l.id);
          for (const l of c.lights.elgato.filter((x) => !x.id)) {
            const stem = String(l.name || '').trim().slice(0, 40).toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '') || 'light';
            let id = stem;
            for (let i = 2; ids.has(id); i++) id = `${stem}-${i}`;
            ids.add(l.id = id);
          }
        }
        store.set('pb-demo-config', c);
        store.set('pb-demo-version', cfgVersion() + 1);
        return json({ version: cfgVersion() });
      }
      const shown = JSON.parse(JSON.stringify(await config()));
      if (shown.jellyfin) { shown.jellyfin.apiKeySet = !!shown.jellyfin.apiKey; delete shown.jellyfin.apiKey; }
      if (shown.kodi) { shown.kodi.passwordSet = !!shown.kodi.password; delete shown.kodi.password; }
      return json(shown, 200, { 'X-Config-Version': String(cfgVersion()), 'X-GitHub-Wanted': githubWanted(shown) ? '1' : '0' });
    }
    if (path === '/api/games/rtss/measure' && method === 'POST') { demoRtss.state = 'measuring'; return json(demoRtssSnapshot(false)); }
    if (path === '/api/games/rtss/pause' && method === 'POST') { if (demoRtss.state === 'measuring') demoRtss.state = 'paused'; return json(demoRtssSnapshot(false)); }
    if (path === '/api/games/rtss/new' && method === 'POST') { demoRtss.state = 'idle'; demoRtss.samples = []; demoRtss.hist = []; demoRtss.measuredSec = 0; return json(demoRtssSnapshot(false)); }
    if (path === '/api/info') return json({ version: VERSION, os: window.__demoOs || 'windows', sensors: { lhm: 'connected', source: 'lhm' }, fps: { source: 'collector', rtss: { status: 'ok', message: 'OK', state: demoRtss.state, fps: demoRtss.fps, app: 'demo-game.exe' } }, configPath: 'browser storage (demo)', logPath: '—', adb: 'demo', connected: true, devices: ['DEMO0001'], appMissing: [], usbProblem: null, webviewProblem: null });
    // Pairing over Wi-Fi: a placeholder pattern instead of real QR codes (the demo has no agent to pair with)
    if (path === '/api/pair/start' && method === 'POST') {
      const box = (label) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 29 29"><rect width="29" height="29" fill="#fff"/>${
        [0, 22].flatMap((x) => [0, 22].filter((y) => !(x === 22 && y === 22)).map((y) => `<rect x="${x}" y="${y}" width="7" height="7" fill="#000"/><rect x="${x + 1}" y="${y + 1}" width="5" height="5" fill="#fff"/><rect x="${x + 2}" y="${y + 2}" width="3" height="3" fill="#000"/>`)).join('')
      }<text x="14.5" y="16" font-size="3" text-anchor="middle" font-family="sans-serif">${label}</text></svg>`;
      return json({ enabled: true, pc: 'DEMO-PC', hosts: ['192.168.1.20', '100.101.102.103'], port: 8766, expiresAt: now() + 300e3, claims: 0, attempt: 1, check: 'DE40 0001',
        link: 'https://ersinkoc.github.io/phonebox/pair/#v=1&pc=DEMO-PC&fp=demo&port=8766&h=192.168.1.20&c=demo',
        qr: box('demo pairing'), app: 'https://github.com/ersinkoc/phonebox/releases/latest', appQr: box('demo app') });
    }
    if (path === '/api/pair/status') return json({ claims: 0 });
    if (path === '/api/pair/cancel' && method === 'POST') return json({});
    if (path === '/api/lan') return json({ configured: true, active: true, port: 8766, restartNeeded: false, hosts: ['192.168.1.20', '100.101.102.103'], fingerprint: 'demo' });
    if (path === '/api/update') return json({ status: { agentVersion: VERSION, appVersion: VERSION, latest: VERSION, releaseUrl: 'https://github.com/ersinkoc/phonebox/releases/latest', agentUpdate: false, appUpdate: false,
      lastCheck: now() - 3600e3, state: 'idle', error: null }, auto: (await config()).updates?.auto !== false, installed: true, managedBy: null });
    if (path === '/api/update/changelog') return json({ from: '0.10.6', latest: '0.10.8', releases: [
      { version: '0.10.8', date: '2026-06-02', url: 'https://github.com/ersinkoc/phonebox/releases/tag/v0.10.8',
        notes: '- Calendar widget: **‹ and ›** next to the month show the previous and next months.\n- Docker widget: Podman containers show again when `docker ps` finds none (report by [a user](https://github.com/ersinkoc/phonebox/issues)).' },
      { version: '0.10.7', date: '2026-05-20', url: 'https://github.com/ersinkoc/phonebox/releases/tag/v0.10.7',
        notes: '- Night screen: a *flashlight* option lights the phone\'s flash\n  or a white screen for a few minutes.' },
    ] });
    if (path === '/api/stocks') return json({ quotes: [
      { code: 'sh000001', name: 'Shanghai Composite', price: 3375.21, change: 17.12, changePct: 0.51 },
      { code: 'hk00700', name: '腾讯控股', englishName: 'TENCENT', price: 410.8, change: -1.2, changePct: -0.29 },
    ], updated: now() });
    if (path === '/api/stocks/minutes') {
      if (q.get('code') === 'sh000001') return json({
        points: [['0930', 3370], ['0935', 3372.45], ['0940', 3369.12], ['0945', 3375.21]],
        prevClose: 3358.09, updated: now(),
      });
      if (q.get('code') === 'hk00700') return json({
        points: [['0930', 412], ['0935', 411.25], ['0940', 411.4], ['0945', 410.8]],
        prevClose: 412, updated: now(),
      });
      return json({ error: 'code not in watchlist' }, 404);
    }
    if (path === '/api/workbuddy/hook') return json({ installed: false, path: '~/.workbuddy/settings.json', paths: [{ label: null, path: '~/.workbuddy/settings.json', exists: true, installed: false }, { label: 'Global', path: '~/.workbuddy-ai/settings.json', exists: true, installed: false }] });
    // the Pet widget's own Claude Code hook (Settings › AI), off until installed
    if (path === '/api/pet/hook') return json({ installed: false, path: '' });
    if (path === '/api/antigravity/hook') return json({ installed: false, path: '~/.gemini/config/hooks.json' });
    // DeepSeek Harness plugin install targets: the desktop profile and one CLI profile, toggled per profile
    if (path === '/api/dsh/plugin') {
      const profiles = ['desktop', 'web'];
      const requested = q.get('profile') || 'desktop';
      if (method === 'POST' || method === 'DELETE') {
        if (!profiles.includes(requested)) return json({ error: 'unknown profile' }, 404);
        store.set('pb-demo-dsh-' + requested, method === 'POST');
      }
      return json({ home: '~/.dsh', bundlePath: 'C:/Users/me/AppData/Local/PhoneBox/dsh-plugin', bundleReady: true, targets: profiles.map((profile) => ({
        profile, kind: profile === 'desktop' ? 'desktop' : 'cli',
        cli: profile === 'desktop' ? 'C:/Program Files/DeepSeek Harness/resources/runtime/cli/bin/dsh.cmd' : '/usr/local/bin/dsh',
        installed: store.get('pb-demo-dsh-' + profile, false),
      })) });
    }
    if (path === '/api/codex/mcp/copy' && method === 'POST') return new Response(null, { status: 204 });
    if (path === '/api/codex/mcp/registration' || path === '/api/codex/mcp/registration/status') {
      if (path.endsWith('/registration') && (method === 'POST' || method === 'DELETE')) store.set('pb-demo-codex-mcp', method === 'POST');
      return json({ state: store.get('pb-demo-codex-mcp', false) ? 'installed' : 'absent' });
    }
    // what WorkBuddy's Allow always remembered (WorkBuddyAlways.ForSettings), with Forget (?key=) and Forget all
    if (path === '/api/workbuddy/always') {
      let list = store.get('pb-demo-wb-always', null) ?? [
        { key: '/users/me/work/phonebox-dev|Read', name: 'phonebox-dev', path: '/Users/me/work/phonebox-dev', tool: 'Read', allowedAt: now() - 3600e3 },
        { key: '/users/me/work/blog-engine|Grep', name: 'blog-engine', path: '/Users/me/work/blog-engine', tool: 'Grep', allowedAt: now() - 86400e3 },
      ];
      if (method === 'DELETE') {
        list = q.has('key') ? list.filter((e) => e.key !== q.get('key')) : [];
        store.set('pb-demo-wb-always', list);
        return json({});
      }
      return json({ entries: list });
    }
    if (path === '/api/guba') return json({
      posts: [{ id: 'demo-1', title: 'Morning market notes', author: 'Demo user', time: '2026-01-01 09:20', reads: 36, comments: 2 }],
      updated: now(),
    });
    if (path === '/api/claude/hook') {
      // the extra accounts' settings.json files too, and with WSL watching on a running distro's, so the settings show
      // where Install would write
      const claude = (await config()).claude || {};
      const extra = claude.extraCredentialDirs || [];
      // with WSL watching on, a running distro's file and one in a distro that is stopped (installed to before)
      const wsl = claude.watchWsl ? [
        { label: 'WSL', path: '\\\\wsl.localhost\\Ubuntu\\home\\demo\\.claude\\settings.json', exists: true, installed: false, wsl: true, running: true },
        { label: 'WSL', path: '\\\\wsl.localhost\\Debian\\home\\demo\\.claude\\settings.json', exists: true, installed: true, wsl: true, running: false },
      ] : [];
      return json({ installed: false, path: '~/.claude/settings.json', paths: [{ label: null, path: '~/.claude/settings.json', exists: true, installed: false },
        ...extra.map((d) => ({ label: d.label, path: d.dir.replace(/\/$/, '') + '/settings.json', exists: true, installed: false })), ...wsl] });
    }
    // Claude Code on other machines: what Set up shows (the demo's hooks hold no key, like the agent's)
    if (path === '/api/claude/remote') {
      const pin = 'sha256//ZGVtby1waW4tbm90LWEtcmVhbC1jZXJ0aWZpY2F0ZS1rZXk=';
      const hosts = ['192.168.1.20', '100.101.102.103'];
      const cmd = (h, ep, max) => `curl -s --noproxy '*' --max-time ${max} -k --pinnedpubkey '${pin}' -X POST https://${h}:8766${ep} -H @"$HOME/.claude/phonebox-hook.key" -H "Content-Type: application/json" --data-binary @- || exit 0`;
      const hook = (h, ep, max, timeout) => ({ type: 'command', command: cmd(h, ep, max), timeout });
      const snippet = (h) => JSON.stringify({ hooks: {
        PermissionRequest: [{ matcher: '*', hooks: [hook(h, '/api/hooks/claude/permission', 3600, 135)] }],
        PostToolUse: [{ matcher: '*', hooks: [hook(h, '/api/hooks/claude/continued', 3, 10)] }],
        UserPromptSubmit: [{ hooks: [hook(h, '/api/hooks/claude/continued', 3, 10)] }],
        Stop: [{ hooks: [hook(h, '/api/hooks/claude/continued', 3, 10)] }, { hooks: [hook(h, '/api/hooks/claude/stop', 3600, 135)] }],
      } }, null, 2);
      return json({ enabled: !!(await config()).claude?.remoteHooks, lan: true, port: 8766, hosts, pin, keyFile: '~/.claude/phonebox-hook.key',
        snippets: Object.fromEntries(hosts.map((h) => [h, snippet(h)])) });
    }
    if (method !== 'GET') return json({ ok: true });
    return json({ error: 'not in the demo' }, 404);
  }

  window.fetch = async (input, init = {}) => {
    const url = new URL(typeof input === 'string' ? input : input.url, location.href);
    const i = url.pathname.indexOf('/api/');
    if (url.origin !== location.origin || i < 0) return realFetch(input, init);
    // the demo has no custom font: a config that sets customFont asks the network, where a test answers
    // (custom-font.spec.js) and the site has nothing, so the panel keeps the original font
    if (url.pathname.slice(i) === '/api/font') return realFetch(input, init);
    // a plugin's bundle comes from the agent's plugin store, which the demo does not have: a test answers
    if (url.pathname.slice(i) === '/api/plugin') return realFetch(input, init);
    // the Pet widget's characters are PNG frames on the computer: the demo has none, and the tests serve their own
    if (url.pathname.slice(i).startsWith('/api/pets')) return realFetch(input, init);
    return handle((init.method || 'GET').toUpperCase(), url.pathname.slice(i), url.searchParams, init.body, new Headers(init.headers || {}));
  };

  // Album art and radio logos are <img>, which fetch() does not see: swap their address for the demo cover.
  // App icons become a coloured tile with the app's initial.
  const appIcon = (id) => {
    const a = DEMO_APPS.find((x) => x.id === id) || { name: '?', hue: 210 };
    return 'data:image/svg+xml,' + encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96"><rect x="6" y="6" width="84" height="84" rx="20" fill="hsl(${a.hue} 65% 52%)"/>`
      + `<text x="48" y="62" font-family="system-ui,sans-serif" font-size="42" font-weight="700" text-anchor="middle" fill="#fff">${a.name.slice(0, 1)}</text></svg>`);
  };
  // a portrait capsule for a made-up game: its colour and its name
  const gameCover = (id) => {
    const [, name = '?', , , , hue = 210] = DEMO_GAMES.find((g) => g[0] === id) || [];
    const words = name.split(' ').map((w, i) => `<text x="100" y="${190 + i * 34}" font-family="system-ui,sans-serif" font-size="30" font-weight="800" text-anchor="middle" fill="#fff">${w}</text>`).join('');
    return 'data:image/svg+xml,' + encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 300"><defs><linearGradient id="g" x1="0" y1="0" x2="0" y2="1">`
      + `<stop offset="0" stop-color="hsl(${hue} 70% 45%)"/><stop offset="1" stop-color="hsl(${hue + 40} 60% 14%)"/></linearGradient></defs><rect width="200" height="300" fill="url(#g)"/>${words}</svg>`);
  };
  const swapDemoImg = (img) => {
    if (img.tagName !== 'IMG') return;
    const src = img.getAttribute('src') || '';
    if (/\/api\/(art|controls\/radio-logo)|^https:\/\/i\.scdn\.co\/image\/demo\d+$/.test(src)) img.src = ART;
    else if (/\/api\/apps\/icon/.test(src)) img.src = appIcon(new URL(src, location.href).searchParams.get('id'));
    else if (/\/api\/steam\/cover/.test(src)) img.src = gameCover(new URL(src, location.href).searchParams.get('id'));
  };
  new MutationObserver((list) => {
    for (const m of list) {
      if (m.type === 'attributes') swapDemoImg(m.target);
      else for (const n of m.addedNodes) if (n.nodeType === 1) { swapDemoImg(n); n.querySelectorAll?.('img').forEach(swapDemoImg); }
    }
  }).observe(document.documentElement, { subtree: true, childList: true, attributes: true, attributeFilter: ['src'] });

  // A pretend Android bridge for phone-only widgets.
  const DEMO_QUEUE = { active: 1, items: [['Harbour Lights', 'Quiet Lanes'], ['Glass Rivers', 'Quiet Lanes'], ['Static Bloom', 'Northern Rooms'],
    ['Late Ferry', 'Hollow Pines'], ['Copper Skies', 'Neon Harbor'], ['Small Hours', 'Low Tide Lights']].map(([title, artist], i) => ({ id: String(7001 + i), title, artist })) };
  if (!window.Android && document.currentScript.dataset.panel !== undefined)
    window.Android = { battery: () => JSON.stringify({ level: 82, plugged: true, temp: 29.5 }), transport: () => 'usb', version: () => VERSION,
      // the app (Android 10 and later) can end a panel that a plugin froze: plugins run; a test turns it off (plugin-sandbox.spec.js)
      pluginRecovery: () => !window.__demoNoPluginRecovery,
      is24Hour: () => !new Intl.DateTimeFormat(undefined, { hour: 'numeric' }).resolvedOptions().hour12,
      haptic() {}, buzz() {}, setBrightness() {}, setVolumeKeys() {},
      // the Apps (this device) widget: made-up apps without icons (the widget shows their first letters); opening does nothing
      phoneApps: () => JSON.stringify(['Browser', 'Calculator', 'Calendar', 'Camera', 'Clock', 'Contacts', 'Files', 'Gallery', 'Maps',
        'Messages', 'Music', 'Notes', 'Phone', 'Recorder', 'Settings', 'Weather'].map((name) => ({ id: 'com.example.' + name.toLowerCase(), name }))),
      appBadges: () => JSON.stringify({ 'com.example.messages': 3, 'com.example.phone': 1 }),
      launchApp: () => true,
      // the Phone queue widget: a made-up queue of the phone's music app; a tap moves the playing mark
      phoneQueue: () => JSON.stringify({ app: 'Symfonium', ...DEMO_QUEUE.items[DEMO_QUEUE.active], playing: true, queueTitle: 'Evening mix',
        active: DEMO_QUEUE.items[DEMO_QUEUE.active].id, total: DEMO_QUEUE.items.length, items: DEMO_QUEUE.items }),
      phoneQueuePlay: (key, id) => { const i = DEMO_QUEUE.items.findIndex((t) => t.id === id); if (i >= 0) DEMO_QUEUE.active = i; return i >= 0; } };

  // Served by tools/demo-server.py: webhooks sent to that server with curl arrive here. Each tab applies them itself.
  if (document.currentScript.dataset.relay !== undefined && window.EventSource) {
    const es = new EventSource(ROOT + 'demo/events');
    const on = (kind, fn) => es.addEventListener(kind, (m) => fn(JSON.parse(m.data)));
    on('notify', (d) => emit('notify', d, false));
    on('goto', (d) => emit('goto', d, false));
    on('refresh', () => emit('refresh', null, false));
    on('push', (d) => setPush(d.key, d.value));
    on('ask', (d) => ask(d || undefined, false));
  }

  window.PhoneBoxDemo = { emit, ask,
    reset() { localStorage.removeItem('pb-demo-config'); localStorage.removeItem('pb-demo-computer-time-cleared'); store.set('pb-demo-version', cfgVersion() + 1); },
    // the agent restarted: PushStore keeps events in memory only, so its counter and backlog start over
    restart() { seq = 0; events.length = 0; } };
})();
