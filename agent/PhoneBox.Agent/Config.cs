using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

public sealed class AgentConfig
{
    internal const int DefaultLibreHardwareMonitorPort = 8085;

    public CodexBarConfig CodexBar { get; set; } = new();
    [JsonPropertyName("github")]
    [JsonConverter(typeof(LenientSectionJsonConverter<GitHubConfig>))]
    public GitHubConfig GitHub { get; set; } = new();
    public ControlDeckConfig Controls { get; set; } = new();
    public string? DeviceSerial { get; set; }
    public string[] IgnoredDeviceSerials { get; set; } = [];
    /// <summary>
    /// The USB phones (adb serials) the user trusted on this computer: Trust in Settings › Phone connection. A phone on the
    /// cable that is not here, and not named by "Phone to use", is left alone until then (see <see cref="UsbTrust"/>).
    /// Null only in a settings file written before the list existed; the first start fills it (<see cref="UsbTrust.Migrate"/>).
    /// </summary>
    public List<string>? TrustedUsbSerials { get; set; }

    /// <summary>
    /// Whether the agent sets up and updates the adb device with this serial. A USB phone: when "Phone to use" is empty
    /// or names it. A device adb reaches over the network (Wi-Fi ADB, #1213) only when "Phone to use" names exactly its
    /// serial: adb reconnects a paired phone by itself, under a serial other than its USB one, so neither "all phones"
    /// nor an ignored USB serial may let it in.
    /// </summary>
    internal bool UsesUsbDevice(string serial) => (string.IsNullOrEmpty(DeviceSerial) ? !IsNetworkSerial(serial) : DeviceSerial == serial)
        && !IgnoredDeviceSerials.Contains(serial, StringComparer.Ordinal);

    /// <summary>
    /// An adb serial of a network transport: an address and port (<c>192.168.1.20:41000</c>, <c>[fd00::7]:5555</c>, what
    /// <c>adb connect</c> gives), another socket spec with a colon (<c>vsock:3:5555</c>), or a service adb found by mDNS
    /// (<c>adb-R58M12345-AbCdEf._adb-tls-connect._tcp</c>). USB serials have none of these.
    /// </summary>
    internal static bool IsNetworkSerial(string serial) =>
        serial.Contains(':') || serial.EndsWith("._tcp", StringComparison.OrdinalIgnoreCase);
    public string? AdbPath { get; set; }
    /// <summary>
    /// The local port of the settings page and the local API (#682), read once at start (AgentEndpoint.SavedPort), so a
    /// change applies after a restart. Not for the phone: USB maps the phone's 8765 to the agent, Wi-Fi has its own port.
    /// </summary>
    [JsonConverter(typeof(LocalPortJsonConverter))]
    public int Port { get; set; } = AgentEndpoint.DefaultPort;
    public int LibreHardwareMonitorPort { get; set; } = DefaultLibreHardwareMonitorPort;
    /// <summary>
    /// Read NVIDIA cards through nvidia-smi (on by default). Off, nvidia-smi is never started, and LibreHardwareMonitor
    /// or the OS supply the GPU readings: on some drivers its queries make the screens go black for a moment (#716).
    /// On, it still runs only while a panel shows GPU data, and on Linux only while the GPU is awake (#1474).
    /// </summary>
    public bool NvidiaSmi { get; set; } = true;
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string? MediaArtworkOrigin { get; set; }
    /// <summary>Which of this computer's media apps Now playing follows (<see cref="PhoneBox.Agent.MediaApps"/>); kept here only,
    /// it is not in <see cref="ToPublic"/>.</summary>
    public MediaAppsConfig MediaApps { get; set; } = new();
    /// <summary>A Kodi on the local network that Now playing shows too (off by default). The address, the user name and the password stay on this computer.</summary>
    public KodiConfig Kodi { get; set; } = new();
    /// <summary>A Sonos speaker on the local network that Now playing shows too (off by default). The address stays on this computer.</summary>
    public SonosConfig Sonos { get; set; } = new();
    public WeatherConfig Weather { get; set; } = new();
    public PingConfig Ping { get; set; } = new();
    public NightConfig Night { get; set; } = new();
    public DisplayConfig Display { get; set; } = new();
    public LanConfig Lan { get; set; } = new();
    /// <summary>Settings › Phone connection › Wi-Fi ADB: connect remembered phones again by themselves.</summary>
    public WifiAdbConfig WifiAdb { get; set; } = new();
    /// <summary>Settings › Phone connection: what the agent does for a phone on the USB cable.</summary>
    public UsbConfig Usb { get; set; } = new();
    /// <summary>Settings › Display › Kiosk: follow the computer's lock, sleep and resume on Windows.</summary>
    public WindowsSessionConfig WindowsSession { get; set; } = new();
    public UpdateConfig Updates { get; set; } = new();
    public ClaudeConfig Claude { get; set; } = new();
    /// <summary>Symbols for the Stocks widget watchlist.</summary>
    public List<string> Stocks { get; set; } = [];
    /// <summary>WorkBuddy sessions and phone approvals (off by default).</summary>
    public WorkBuddyConfig WorkBuddy { get; set; } = new();
    /// <summary>Cursor agent-transcript sessions on the AI sessions widget (off by default).</summary>
    public CursorConfig Cursor { get; set; } = new();
    /// <summary>Clipboard sharing with the paired phone (macOS only; off by default).</summary>
    public BridgeConfig Bridge { get; set; } = new();
    /// <summary>Linux system notifications forwarded to the panel (off by default).</summary>
    [JsonConverter(typeof(ComputerNotificationsSectionJsonConverter))]
    public ComputerNotificationsConfig ComputerNotifications { get; set; } = new();
    /// <summary>Optional sources of the Device batteries widget.</summary>
    [JsonConverter(typeof(BatteriesSectionJsonConverter))]
    public BatteriesConfig Batteries { get; set; } = new();
    /// <summary>Pi agent sessions on the AI sessions widget (off by default).</summary>
    public PiConfig Pi { get; set; } = new();
    /// <summary>Gentle Shell sessions on the AI sessions widget (off by default). Gentle Shell is Pi with its own
    /// agent folder, so its sessions are read the same way as Pi's and shown as their own entry.</summary>
    public GentleShellConfig GentleShell { get; set; } = new();
    /// <summary>Antigravity chats on the AI sessions widget (off by default).</summary>
    public AntigravityConfig Antigravity { get; set; } = new();
    /// <summary>Mistral Vibe sessions on the AI sessions widget (off by default).</summary>
    public VibeConfig Vibe { get; set; } = new();
    /// <summary>zcode sessions on the AI sessions widget (off by default). They are read from the agent folders under
    /// ~/.zcode/cli/agents; nothing is asked of the network.</summary>
    [JsonPropertyName("zcode")]
    [JsonConverter(typeof(LenientSectionJsonConverter<ZcodeConfig>))]
    public ZcodeConfig Zcode { get; set; } = new();
    /// <summary>MiniMax Code sessions on the AI sessions widget (off by default). They are read from the session folders
    /// under ~/.minimax/v2/sessions; nothing is asked of the network.</summary>
    [JsonPropertyName("minimaxCode")]
    [JsonConverter(typeof(LenientSectionJsonConverter<MiniMaxCodeConfig>))]
    public MiniMaxCodeConfig MiniMaxCode { get; set; } = new();
    /// <summary>Command Code sessions on the AI sessions widget (off by default). They are read from the session files
    /// under ~/.commandcode/projects; nothing is asked of the network.</summary>
    [JsonPropertyName("commandCode")]
    [JsonConverter(typeof(LenientSectionJsonConverter<CommandCodeConfig>))]
    public CommandCodeConfig CommandCode { get; set; } = new();
    /// <summary>Hermes Agent sessions on the AI sessions widget (off by default).</summary>
    [JsonConverter(typeof(HermesSectionJsonConverter))]
    public HermesConfig Hermes { get; set; } = new();
    /// <summary>Cline sessions on the AI sessions widget (off by default). They are read from the session records
    /// Cline writes in its own data folder; nothing is asked of the network.</summary>
    [JsonPropertyName("cline")]
    public ClineConfig Cline { get; set; } = new();
    /// <summary>Kiro sessions on the AI sessions widget, and their conversation on the phone (both off by default).
    /// They are read from the session files Kiro writes under ~/.kiro; nothing is asked of the network.</summary>
    [JsonPropertyName("kiro")]
    public KiroConfig Kiro { get; set; } = new();
    /// <summary>GitHub Copilot app and CLI sessions on the AI sessions widget (off by default). Reading the host and
    /// running WSL distributions are separate switches; titles are shared only when explicitly enabled.</summary>
    [JsonPropertyName("copilot")]
    [JsonConverter(typeof(LenientSectionJsonConverter<CopilotConfig>))]
    public CopilotConfig Copilot { get; set; } = new();
    /// <summary>Usage stats of the local llama-swap LLM router; off until its address is entered.</summary>
    [JsonConverter(typeof(LlamaSwapSectionJsonConverter))]
    public LlamaSwapConfig LlamaSwap { get; set; } = new();
    /// <summary>The local Basalt inference engine on the Basalt widget (status, models and chat); off until its address is entered.</summary>
    [JsonConverter(typeof(LenientSectionJsonConverter<BasaltConfig>))]
    public BasaltConfig Basalt { get; set; } = new();
    /// <summary>OpenCode prompts and sessions on the phone; everything is off until the settings page turns it on.</summary>
    [JsonPropertyName("opencode")]
    public OpenCodeConfig OpenCode { get; set; } = new();
    /// <summary>DeepSeek Harness permission prompts on the phone; off until the settings page turns it on.</summary>
    public DshConfig Dsh { get; set; } = new();
    public List<PageConfig> Pages { get; set; } = [];
    public List<Shortcut> Shortcuts { get; set; } = [];
    public List<RuleConfig> Rules { get; set; } = [];
    public ChargeConfig Charge { get; set; } = new();
    /// <summary>Per-phone settings when several phones use this agent: name, pages, home page, and screen-protection overrides.</summary>
    public List<PhoneConfig> Phones { get; set; } = [];
    internal const int MaxBlockedPhones = 50;
    /// <summary>Device ids (X-PhoneBox-Device) disconnected and blocked from connecting until re-allowed.</summary>
    [JsonConverter(typeof(BlockedPhoneIdsJsonConverter))]
    public List<string> BlockedPhoneIds { get; set; } = [];

    internal bool IsPhoneBlocked(string? deviceId) =>
        !string.IsNullOrWhiteSpace(deviceId) && BlockedPhoneIds.Contains(deviceId, StringComparer.Ordinal);
    /// <summary>iCalendar feeds for the Agenda widget; the URLs are secrets and never go to the phone.</summary>
    public List<CalendarSource> Calendars { get; set; } = [];
    /// <summary>RSS and Atom feeds for the Feeds widget; like the calendars, the addresses never go to the phone.</summary>
    public List<FeedSource> Feeds { get; set; } = [];
    /// <summary>The Photo frame widget's folder; like the feeds, it never goes to the phone.</summary>
    public PhotoFrameConfig Photos { get; set; } = new();
    /// <summary>The user's own .lrc files for the Synced lyrics widget (#669).</summary>
    public LyricsConfig Lyrics { get; set; } = new();
    /// <summary>IP cameras for the Camera widget; their addresses (with the passwords in them) never go to the phone.</summary>
    public CameraConfig Cameras { get; set; } = new();
    /// <summary>Home Assistant address and long-lived access token (the token never goes to the phone).</summary>
    public HomeAssistantConfig HomeAssistant { get; set; } = new();
    /// <summary>OBS Studio's WebSocket server (obs-websocket 5).</summary>
    public ObsConfig Obs { get; set; } = new();
    /// <summary>Discord desktop app (local IPC): the developer application's client id and secret (the secret never goes to the phone).</summary>
    public DiscordConfig Discord { get; set; } = new();
    /// <summary>App console widget: key and dial bindings per app (the phone gets labels and ids, not the keys to press).</summary>
    public ConsoleConfig Console { get; set; } = new();
    /// <summary>Steam friends presence (the Web API key stays on this computer and is never sent to the phone).</summary>
    public SteamConfig Steam { get; set; } = new();
    /// <summary>Slack unread mentions and direct messages (the user token is write-only and stays on this computer).</summary>
    public SlackConfig Slack { get; set; } = new();
    /// <summary>Ollama Cloud quotas: the API key is write-only and stays on this computer (OLLAMA_API_KEY is used without one).</summary>
    public OllamaConfig Ollama { get; set; } = new();
    /// <summary>Z.ai (GLM Coding Plan) quotas: the API key is write-only and stays on this computer (ZAI_API_KEY is used without one).</summary>
    public ZaiConfig Zai { get; set; } = new();

    /// <summary>MiniMax Token Plan quotas: the subscription key is write-only and stays on this computer (MINIMAX_API_KEY is used without one).</summary>
    [JsonPropertyName("minimax")]
    public MiniMaxConfig MiniMax { get; set; } = new();
    /// <summary>OpenCode Go quotas: the API key of the plan is write-only and stays on this computer (OPENCODE_GO_API_KEY is used without one).</summary>
    [JsonPropertyName("opencodeGo")]
    public OpenCodeGoConfig OpenCodeGo { get; set; } = new();
    /// <summary>Kimi for Coding quotas: the Kimi Code API key is write-only and stays on this computer (KIMI_CODE_API_KEY is used without one).</summary>
    [JsonPropertyName("kimi")]
    public KimiConfig Kimi { get; set; } = new();
    /// <summary>StepFun Step Plan quotas: the API key is write-only and stays on this computer (STEP_API_KEY is used without one).</summary>
    [JsonPropertyName("stepfun")]
    public StepFunConfig StepFun { get; set; } = new();
    /// <summary>NaN Builders quotas: the API key is write-only and stays on this computer (NAN_API_KEY is used without one).</summary>
    [JsonPropertyName("nan")]
    public NanConfig Nan { get; set; } = new();
    /// <summary>
    /// The other accounts of the plans that are read with an API key (Z.ai, Ollama Cloud, the MiniMax Token Plan):
    /// each one gets a card of its own, next to the provider's own card. The keys are write-only and stay on this
    /// computer.
    /// </summary>
    [JsonPropertyName("quotaAccounts")]
    public QuotaAccount[] QuotaAccounts { get; set; } = [];
    /// <summary>An MQTT broker the agent connects to (off by default). Like the Home Assistant token, none of it goes to the phone.</summary>
    public MqttConfig Mqtt { get; set; } = new();
    /// <summary>Klipper printers on the local network, read through Moonraker (off by default). The phone gets their names and state, never their addresses or API keys.</summary>
    public KlipperConfig Klipper { get; set; } = new();
    /// <summary>Bambu Lab printers on the local network (off by default). The phone gets their names and reports, never their access codes.</summary>
    public BambuConfig Bambu { get; set; } = new();
    /// <summary>OctoPrint printers on the local network (off by default). The phone gets their names and state, never their addresses or API keys.</summary>
    public OctoPrintConfig OctoPrint { get; set; } = new();
    /// <summary>TrueNAS servers on the local network, read with a read-only API key (off by default). The phone gets their names and state, never their addresses, users or keys.</summary>
    public TrueNasConfig TrueNas { get; set; } = new();
    /// <summary>Websites checked with a plain GET for the Website status widget and the "a website is down" rule (off by default). The phone gets their names and results, never their addresses.</summary>
    public WebsiteConfig Websites { get; set; } = new();

    /// <summary>Trello for the Task board widget and the "a Trello card is due" rule (off by default). The key and the token are write-only and never reach the phone.</summary>
    public TrelloConfig Trello { get; set; } = new();
    /// <summary>The user's own Gitea server for the Gitea widget (off by default). The address and the access token stay on this computer.</summary>
    public GiteaConfig Gitea { get; set; } = new();
    /// <summary>Jira Cloud as a source of the Task board widget (off by default). The site, the email and the token stay on this computer; the token is write-only.</summary>
    public JiraConfig Jira { get; set; } = new();
    /// <summary>Linear as a source of the Task board widget (off by default). The API key stays on this computer and is write-only.</summary>
    public LinearConfig Linear { get; set; } = new();

    /// <summary>IMAP accounts whose unread messages the Mail widget and the "unread mail" rule count (off by default). Passwords are write-only; the phone gets names and counts, and the latest senders and subjects only for a widget with that option on.</summary>
    public MailConfig Mail { get; set; } = new();
    /// <summary>The Jellyfin server of the Jellyfin widget (off by default). The phone gets titles and posters, never the address, the API key or a user's id.</summary>
    public JellyfinConfig Jellyfin { get; set; } = new();
    /// <summary>Internet providers' boxes, for the Internet box widget (off by default). The phone gets what a widget shows, never a token, a MAC address or a serial number.</summary>
    public IspConfig Isp { get; set; } = new();
    /// <summary>Elgato lights on the local network, for the Lights widget (off by default). The phone gets their ids, names and state, never their addresses.</summary>
    public LightsConfig Lights { get; set; } = new();
    /// <summary>Time per app, recorded on this computer for the Computer time widget (Windows; off by default). The phone cannot change it and gets only the totals its widget shows.</summary>
    public ComputerTimeConfig ComputerTime { get; set; } = new();
    /// <summary>The phone's microphone, played into a virtual audio cable (Windows; off by default).</summary>
    public PhoneMicConfig PhoneMic { get; set; } = new();
    /// <summary>The user's corrections of the shipped interface text (Settings › System › Translations), by language and
    /// key: dictionary keys as they are, catalog and panel entries as "tc:" or "tp:" and their English text. Text only
    /// (<see cref="TranslationOverrides"/>); the settings page, the panel preview and the phones show them.</summary>
    public Dictionary<string, Dictionary<string, TranslationOverride>> Translations { get; set; } = new(StringComparer.Ordinal);
    /// <summary>How many corrections the last read of config.json left out because they broke the rules (not saved).</summary>
    [JsonIgnore]
    public int TranslationsDropped { get; set; }
    /// <summary>Installed plugins the user reviewed (#40): on or off, and the hash of the files approved. Written only by
    /// the plugin store (<see cref="ConfigStore.UpdatePlugins"/>); a settings save keeps the stored value. Never sent to
    /// the phone.</summary>
    [JsonConverter(typeof(PluginApprovalsConverter))]
    public Dictionary<string, PluginApproval> Plugins { get; set; } = new(StringComparer.Ordinal);

    private PhoneConfig? PhoneFor(string? deviceId) =>
        string.IsNullOrWhiteSpace(deviceId) ? null : Phones.FirstOrDefault(p => p.Id == deviceId);

    /// <summary>The pages a phone shows: its own selection (Settings › Phones), or all of them. Sub pages always come
    /// along: they only open from a key, and that key may be on any of the phone's pages. This is layout, not a limit: the
    /// phone names itself, and every paired phone is trusted alike (SECURITY.md).</summary>
    public IEnumerable<PageConfig> PagesFor(string? deviceId)
    {
        var ids = PhoneFor(deviceId)?.Pages;
        if (ids is not { Count: > 0 }) return Pages;
        var chosen = Pages.Where(p => p.SubPage == true || ids.Contains(p.Id)).ToList();
        return chosen.Any(p => p.Enabled && p.SubPage != true) ? chosen : Pages;
    }

    /// <summary>The home page a device chose for itself, if that page is enabled and among the ones it shows; null
    /// otherwise, so a disabled one falls back to the global home page (the panel drops disabled pages before it looks).</summary>
    public string? HomePageFor(string? deviceId)
    {
        var home = PhoneFor(deviceId)?.HomePage;
        return home is not null && PagesFor(deviceId).Any(p => p.Id == home && p.Enabled && p.SubPage != true) ? home : null;
    }

    /// <summary>The part sent to the phone: commands (shortcut cmd/args/cwd, command widget scripts) are never included.</summary>
    /// <param name="shortcutIcon">A shortcut's picture: its revision (null when it has none), and whether the user uploaded
    /// it rather than it being the program's own icon; only an upload may fill a Big button (a program icon is small, or on
    /// Linux a theme logo). One lookup gives both, so they always describe the same picture.</param>
    /// <param name="wallpaperRev">The uploaded wallpaper's revision (null without one): the panel loads the picture
    /// with it in the URL, so a new upload is fetched and an unchanged one comes from the cache. Sent as text: a 64-bit
    /// value loses its last digits as a JavaScript number, and two pictures could then share a cached URL.</param>
    /// <param name="standbyForPhone">Whether an ignored or unselected USB phone should use standby mode.</param>
    /// <param name="bridgeExists">Whether this computer has a phone bridge at all (null uses the platform default).</param>
    /// <param name="pagePicture">A page's own uploaded picture revision by page id (null without one), sent as text like
    /// <paramref name="wallpaperRev"/>; asked only for a page whose photo background uses its own picture.</param>
    /// <param name="customFont">The uploaded custom font's revision, whether it is a variable font and its weight axis (null without one).</param>
    /// <param name="plugins">The plugins this phone may fetch (<see cref="PluginStore.Announce"/>): id, revision, API version and
    /// the widgets it uses, nothing else (null announces none).</param>
    public object ToPublic(string? deviceId = null, Func<Shortcut, (long? Rev, bool Upload)>? shortcutIcon = null,
        long? wallpaperRev = null, bool standbyForPhone = false, bool? bridgeExists = null,
        Func<string, long?>? pagePicture = null, Func<string, long?>? soundRev = null,
        FontInfo? customFont = null, IReadOnlyList<PluginAnnouncement>? plugins = null,
        Func<string, (int MinW, int MinH)>? minSize = null) => new
    {
        // the plugins (#40) this phone may fetch with GET /api/plugin, and the plugin API versions this agent speaks
        plugins = (plugins ?? []).Select(p => new { p.Id, p.Rev, p.Api, p.Widgets }),
        pluginApi = new[] { PluginIds.Api },
        weather = Weather,
        // that there is a folder with lyrics, never which (#669)
        lyrics = new { files = Lyrics.Folder.Length > 0 },
        // never the extra Codex homes: their folders stay on this computer (the quota cards carry the labels)
        codexBar = CodexBar.ForPhone(),
        night = Night,
        // the user's corrections of the interface text (Settings › System › Translations), the text alone: the panel checks
        // each one again against the English it ships, and an app older than the corrections ignores them
        translations = TranslationOverrides.ForPhone(Translations),
        display = Display.ForPhone(standbyForPhone && DeviceSerial is { Length: > 0 } serial && UsesUsbDevice(serial), PhoneFor(deviceId)),
        // this device's own home page (Settings › Phones), when it has one among the pages it shows
        homePage = HomePageFor(deviceId),
        wallpaperRev = wallpaperRev?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        // the uploaded custom font (null without one), for the widgets whose appearance font is "custom"
        customFont = Program.PublicFont(customFont),
        soundRevs = soundRev is null ? null : new
        {
            finish = soundRev("finish")?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            approval = soundRev("approval")?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            notify = soundRev("notify")?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        },
        pages = PagesFor(deviceId).Select(p => new
        {
            p.Id, p.Title, p.Icon, p.Enabled, p.SubPage, p.IdleSec, p.Appearance, p.PhotoBg, p.Upright,
            // the page's own picture (photo background "A picture for this page"): its revision goes in the address
            pictureRev = p.PhotoBg is { Enabled: true, Source: PhotoBgConfig.ImageSource } && pagePicture?.Invoke(p.Id) is { } pictureRev
                ? pictureRev.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            widgets = (p.Widgets ?? []).Select(w => new
            {
                w.Id, w.Type, w.X, w.Y, w.W, w.H, w.Appearance, w.Upright, w.LandscapeHidden,
                // the smallest size the agent accepts for this widget: the panel's resize stops there (PlaceEdit checks it again)
                minW = (minSize?.Invoke(w.Type) ?? Catalog.MinSize(w.Type)).MinW, minH = (minSize?.Invoke(w.Type) ?? Catalog.MinSize(w.Type)).MinH,
                // command widgets: only what the panel shows; the scripts (command, commandUnix, …) stay on this computer
                options = StackWidgets.PublicOptions(w),
            }),
        }),
        // cameras: only how often the Camera widget may ask for a picture, and whether it shows this computer's screen (the
        // panel then marks it) and is the desktop itself (its displays, its mouse); addresses and names stay on this computer
        cameras = Cameras.Sources.Select(c => new { c.Id, c.Fps, screen = CameraFeeds.ShowsComputer(c.Kind), desktop = c.Kind == CameraFeeds.DesktopKind }),
        shortcuts = Shortcuts.Select(s =>
        {
            var pic = shortcutIcon?.Invoke(s);
            return new { s.Id, s.Label, s.Icon, s.Color, iconSize = s.IconSize, iconStyle = s.IconStyle, toggle = s.Toggle || PhoneBox.Agent.Shortcuts.HasOwnState(s.Cmd), hold = s.LongPress is not null,
                // the sub page the key opens, only while this phone has it: otherwise the key is an ordinary one
                subPage = s.SubPage is not null && PagesFor(deviceId).Any(p => p.Id == s.SubPage && p.Enabled) ? s.SubPage : null, s.SubPageHold,
                s.Folder, s.FolderKeepOpen,
                cycle = s.Cmd == "builtin:cycle" && s.Cycle is { Count: > 0 }, iconRev = pic?.Rev, iconUpload = pic?.Upload == true };
        }),
        // names, what a rule reacts to and its action (the phone keeps a rule's page and, for the "night" action,
        // shows the night screen while the rule is active); what a rule matches on stays here. A rule with a group of
        // conditions names its first trigger, which the phone draws an icon for
        rules = Rules.Where(r => r.RunsOn(deviceId)).Select(r => new { r.Id, r.Name, r.Enabled, When = r.Leaves().FirstOrDefault()?.When ?? r.When, r.Then }),
        charge = new { Charge.Enabled, Charge.Min, Charge.Max, Charge.Reminders, Charge.ReminderAutoDismiss },
        // OpenCode prompts: how long the Allow always button waits before it can be pressed (it saves a pattern),
        // and the chat switch the panel's send row follows (the read switches stay enforced here, not forwarded)
        opencode = new { OpenCode.AlwaysCountdownSec, Chat = OpenCode.Chat },
        // the WorkBuddy switches as booleans: the phone's self-check card follows them, and ShowProgress is the
        // one the settings page needs back to draw its own checkbox from the saved file (the settings file, the
        // timeouts and the paths all stay on this computer). ShareSessionTitles rides along for the same reason:
        // the settings page has a checkbox of its own for it, and a checkbox drawn from a stale value would lie.
        // ProgressDetail rides too: the row's own step rendering is the phone's choice to draw, but the phone can
        // only draw what it is told (an older agent that sends no field reads as off on the phone).
        // ShowUsage lets an already-open details panel clear its cached usage as soon as the switch is off.
        workBuddy = new { WorkBuddy.PhoneApprovals, WorkBuddy.Sessions, WorkBuddy.OnlyWhenAway, WorkBuddy.ShowProgress, WorkBuddy.ShowToday, WorkBuddy.ShowUsage, WorkBuddy.ShareSessionTitles, WorkBuddy.AlwaysCountdownSec, ProgressDetail = WorkBuddy.ProgressDetail.ToString().ToLowerInvariant() },
        // "supported" refers to the Mac clipboard/notifications bridge. Battery reports work on all platforms.
        bridge = new { Bridge.Clipboard, Bridge.Notifications, Bridge.CopyCodes, supported = bridgeExists ?? BridgeConfig.PlatformHasBridge, battery = true },
        // Home Assistant dashboard widget: the server's address, which the phone opens itself; the token stays here.
        // Sent only while a page this phone shows has such a widget; with a .local name, its IP addresses to try too (HaAddress).
        homeAssistant = PagesFor(deviceId).SelectMany(p => p.Widgets ?? []).SelectMany(w => new[] { w }.Concat(StackWidgets.Children(w)
            .Select(c => new WidgetConfig { Type = c.Type }))).Any(w => w.Type == "hadash") ? new { url = HaAddress.ForPhone(HomeAssistant.Url), alternatives = HaAddress.Alternatives(HaAddress.ForPhone(HomeAssistant.Url)) } : null,
        // MQTT widget actions: the name, the kind and a slider's range of those an MQTT widget on an enabled page this phone
        // shows lists with its control option on. The topics, payloads, QoS and retain flags stay on this computer
        mqttActions = MqttActions.ForPhone(Mqtt, PagesFor(deviceId).Where(p => p.Enabled).SelectMany(p => p.Widgets ?? [])
            .SelectMany(w => new[] { w }.Concat(StackWidgets.Children(w).Where(c => c.Enabled).Select(c => new WidgetConfig { Type = c.Type, Options = c.Options })))),
    };


    /// <summary>Include disabled stack cards only when looking for saved content to keep.</summary>
    public IEnumerable<WidgetConfig> Widgets(bool enabledPagesOnly = false, bool includeDisabledCards = false) => Pages.Where(p => !enabledPagesOnly || p.Enabled)
        .SelectMany(p => p.Widgets ?? []).SelectMany(w => new[] { w }.Concat(StackWidgets.Children(w).Where(c => includeDisabledCards || c.Enabled)
            .Select(c => new WidgetConfig { Type = c.Type, Options = c.Options })));

    /// <summary>
    /// Whether anything reads the ping, so the agent pings at all: a metric tile or gauge showing the ping or the
    /// network (whose line under it carries the ping), a chart with the ping or the network in it (its header shows
    /// the ping), a Custom HTML widget (it can read the whole state), on an enabled page or an enabled Smart Stack
    /// card; an enabled "ping high" rule; or an enabled plugin that reads the "ping" state field.
    /// </summary>
    public bool ShowsPing()
    {
        if (Rules.Any(r => r is not null && r.Enabled && r.Uses("ping-high"))) return true;
        if (Plugins.Values.Any(a => a is not null && a.Enabled && a.Reads?.State?.Contains("ping") == true)) return true;
        return Widgets(enabledPagesOnly: true).Any(w => w.Type switch
        {
            "stat" or "gauge" => w.Str("metric") is "ping" or "net",
            "chart" => w.Opt("metrics") is { ValueKind: JsonValueKind.Array } m
                && m.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() is "ping" or "down" or "up" or "net"),
            "html" => true,
            _ => false,
        });
    }

    /// <summary>Ending processes is allowed when an enabled page has a processes widget that allows it: on unless it
    /// says otherwise, and a hand-written value that isn't true or false counts as off.</summary>
    public bool AllowKill() => Widgets(enabledPagesOnly: true)
        .Any(w => w.Type == "processes" && (w.Opt("allowKill") is null || w.Bool("allowKill") == true));

    /// <summary>True when an enabled page (including enabled Smart Stack children) shows the quota cost overview card.</summary>
    public bool ShowQuotaOverview() => Widgets(enabledPagesOnly: true)
        .Any(w => w.Type is "codexbar" or "quotas" && w.Bool("showOverview") == true);

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows Grok quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include Grok, or a Quota ring set to Grok.
    /// </summary>
    public bool ShowGrokQuota() => ShowProviderQuota("grok");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows Antigravity quotas: a Quotas or
    /// CodexBar widget, or a Clock with its status line, whose providers include Antigravity, or a Quota ring set to
    /// Antigravity.
    /// </summary>
    public bool ShowAntigravityQuota() => ShowProviderQuota("antigravity");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows Ollama quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include Ollama, or a Quota ring set to Ollama.
    /// Ollama is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowOllamaQuota() => ShowProviderQuota("ollama");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows Z.ai quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include Z.ai, or a Quota ring set to Z.ai.
    /// Z.ai is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowZaiQuota() => ShowProviderQuota("zai");

    /// True when an enabled page (including enabled Smart Stack children) shows MiniMax quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include MiniMax, or a Quota ring set to MiniMax.
    /// MiniMax is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowMiniMaxQuota() => ShowProviderQuota("minimax");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows OpenCode Go quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include OpenCode Go, or a Quota ring set to it.
    /// OpenCode Go is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowOpenCodeGoQuota() => ShowProviderQuota("opencodego");
    /// True when an enabled page (including enabled Smart Stack children) shows Kimi for Coding quotas: a Quotas or
    /// CodexBar widget, or a Clock with its status line, whose providers include Kimi, or a Quota ring set to Kimi.
    /// Kimi is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowKimiQuota() => ShowProviderQuota("kimi");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows StepFun quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include StepFun, or a Quota ring set to StepFun.
    /// StepFun is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowStepFunQuota() => ShowProviderQuota("stepfun");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows NaN Builders quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include NaN Builders, or a Quota ring set to NaN Builders.
    /// NaN Builders is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowNanQuota() => ShowProviderQuota("nan");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows Command Code quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include Command Code, or a Quota ring set to Command Code.
    /// Command Code is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowCommandCodeQuota() => ShowProviderQuota("commandcode");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows Cline quotas: a Quotas or CodexBar
    /// widget whose providers include Cline. Cline has no limits, so it shows on no quota ring and on no clock's
    /// status line, and nothing is asked for those.
    /// Cline is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowClineQuota() => Widgets(enabledPagesOnly: true)
        .Any(w => w.Type is "codexbar" or "quotas" && ProviderSelected(w, "cline"));

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows Kiro quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include Kiro, or a Quota ring set to Kiro.
    /// Kiro is not in the default provider list, so this stays false until someone picks it.
    /// </summary>
    public bool ShowKiroQuota() => ShowProviderQuota("kiro");

    /// <summary>
    /// True when an enabled page (including enabled Smart Stack children) shows Vibe quotas: a Quotas or CodexBar
    /// widget, or a Clock with its status line, whose providers include Vibe, or a Quota ring set to Vibe.
    /// Vibe is in the default provider list, so this is on by default when a page shows it.
    /// </summary>
    public bool ShowVibeQuota() => ShowProviderQuota("vibe");

    /// <summary>
    /// True when an enabled page shows quotas of this card: the exact id ("zai@work"), or a widget or ring set to
    /// its provider ("zai" shows every Z.ai account, as the panel's quotaWanted does). A Quota ring with no provider
    /// set is set to Claude, as the panel's default.
    /// </summary>
    internal bool ShowsQuota(string id)
    {
        var provider = id.Split('@')[0];
        return Widgets(enabledPagesOnly: true)
            .Any(w => w.Type switch
            {
                "codexbar" or "quotas" => WidgetShowsCard(w, id, provider),
                "clock" => w.Bool("status") != false && WidgetShowsCard(w, id, provider),
                // a ring with no provider, or an empty one, is Claude's, as the panel draws it (o.provider || 'claude')
                "quotaring" => (string.IsNullOrEmpty(w.Str("provider")) ? "claude" : w.Str("provider")) is var ring && (ring == id || ring == provider),
                _ => false,
            });
    }

    private bool WidgetShowsCard(WidgetConfig w, string id, string provider)
    {
        if (w.Opt("providers") is { ValueKind: JsonValueKind.Array } arr)
            return !HiddenAccounts(w).Contains(id)
                && arr.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.String && e.GetString() is var p && (p == id || p == provider));
        return CodexBar.Providers.Any(p => p == id || p == provider);
    }

    /// <summary>
    /// True when a widget on an enabled page hides this account (<c>hiddenAccounts</c>) and none shows it. An account no
    /// widget mentions is not hidden: quota rules and the API may still use it.
    /// </summary>
    internal bool HidesQuota(string id) => !ShowsQuota(id)
        && Widgets(enabledPagesOnly: true).Any(w => (w.Type is "codexbar" or "quotas" || w.Type == "clock" && w.Bool("status") != false)
            && HiddenAccounts(w).Contains(id));

    /// <summary>
    /// Whether anything reads the quotas: a Quotas, CodexBar or Quota ring widget, a Clock with its status line, a pet
    /// that reacts to quotas, or a Custom HTML widget (it can ask for them), on an enabled page or an enabled Smart Stack
    /// card; or an enabled quota rule.
    /// </summary>
    internal bool ReadsQuotas() =>
        Rules.Any(r => r is not null && r.Enabled && (r.Uses("quota-above") || r.Uses("quota-below") || r.Uses("quota-error") || r.Uses("quota-stale")))
        || Widgets(enabledPagesOnly: true).Any(w => w.Type switch
        {
            "quotas" or "codexbar" or "quotaring" or "html" => true,
            "clock" => w.Bool("status") != false,
            "pet" => w.Bool("reactQuota") != false,
            _ => false,
        });

    /// <summary>
    /// Whether anything reads Claude's quota (QuotaMonitor.ClaudeRead): a widget that shows Claude or one of its extra
    /// accounts (<see cref="ShowsQuota"/>), a pet that reacts to quotas or a Custom HTML widget on an enabled page or
    /// Smart Stack card, or an enabled quota rule that can match Claude (its names empty, or one of them in a Claude
    /// card's id or name, as RuleEngine matches them).
    /// </summary>
    internal bool ReadsClaudeQuota()
    {
        List<(string Id, string Name)> cards = [("claude", "Claude")];
        cards.AddRange((Claude?.ExtraCredentialDirs ?? []).Where(d => d is not null && !d.NoQuota).Select(d => ("claude@" + d.Label, "Claude · " + d.Label)));
        if (cards.Any(c => ShowsQuota(c.Id))) return true;
        if (Widgets(enabledPagesOnly: true).Any(w => w.Type == "html" || (w.Type == "pet" && w.Bool("reactQuota") != false))) return true;
        return Rules.Any(r => r is not null && r.Enabled && r.Leaves().Any(l =>
            l.When is "quota-above" or "quota-below" or "quota-error" or "quota-stale"
            && RuleEngine.RuleNames(l.Match) is var names
            && cards.Any(c => RuleEngine.QuotaNamesMatch(names, c.Id, c.Name))));
    }

    /// <summary>Whether an enabled rule watches a quota's level or errors ("quota-stale" looks only at what a page shows).</summary>
    internal bool HasQuotaRule() => Rules.Any(r => r.Enabled && (r.Uses("quota-above") || r.Uses("quota-below") || r.Uses("quota-error")));

    /// <summary>The most accounts one widget can keep out of its cards.</summary>
    internal const int MaxHiddenAccounts = 32;

    // ASCII white space only, as the panel and settings.html trim: .NET's Trim and JavaScript's trim disagree on U+FEFF
    // and U+0085, and a hand-edited id must hide the same card in the agent as in the panel
    private static readonly char[] AsciiSpace = [' ', '\t', '\n', '\v', '\f', '\r'];

    /// <summary>
    /// The cards a widget with its own Providers list keeps out (#2141): its <c>hiddenAccounts</c>, as the panel's
    /// <c>hiddenAccountsFor</c> reads them. Only <c>provider@label</c> ids count, so the main account is never hidden this
    /// way (unticking the provider does that). Trimmed, each once, the first <see cref="MaxHiddenAccounts"/>. A widget that
    /// follows the shared list has no list to hide from, and a missing or malformed value hides nothing.
    /// </summary>
    internal static HashSet<string> HiddenAccounts(WidgetConfig w)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        if (w.Opt("providers") is not { ValueKind: JsonValueKind.Array }
            || w.Opt("hiddenAccounts") is not { ValueKind: JsonValueKind.Array } arr) return hidden;
        foreach (var e in arr.EnumerateArray())
        {
            if (hidden.Count >= MaxHiddenAccounts) break;
            if (e.ValueKind != JsonValueKind.String || e.GetString()?.Trim(AsciiSpace) is not { } id) continue;
            var at = id.IndexOf('@');
            if (at > 0 && at < id.Length - 1) hidden.Add(id);
        }
        return hidden;
    }

    /// <summary>Native Copilot polling also requires the desktop opt-in, even for a widget with its own provider choice.</summary>
    internal bool ShowCopilotQuota() => CodexBar.Providers.Contains("copilot") && ShowProviderQuota("copilot");

    // A widget shows a provider when its Providers list names the provider or one of its accounts ("zai@work"):
    // the panel matches the same way (quotaWanted in main.js).
    private bool ProviderSelected(WidgetConfig w, string id)
    {
        if (w.Opt("providers") is { ValueKind: JsonValueKind.Array } arr)
        {
            // an account the widget hides doesn't count: a list that names only hidden accounts of this provider shows none of it
            var hidden = HiddenAccounts(w);
            // case-sensitive, as the panel compares them: "CODEX" shows no Codex card, so it starts no polling either
            return arr.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.String && e.GetString() is { } chosen
                && ProviderMatches(chosen, id) && !hidden.Contains(chosen));
        }
        return CodexBar.Providers.Any(p => p == id);
    }

    private static bool ProviderMatches(string? chosen, string id)
        => chosen == id || (chosen is not null && chosen.StartsWith(id + "@", StringComparison.Ordinal));

    internal bool ShowProviderQuota(string id) => Widgets(enabledPagesOnly: true)
        .Any(w => w.Type switch
        {
            "codexbar" or "quotas" => ProviderSelected(w, id),
            "clock" => w.Bool("status") != false && ProviderSelected(w, id),
            // a ring set to an account ("zai@work") shows that provider's quota too
            "quotaring" => ProviderMatches(w.Str("provider"), id),
            _ => false,
        });
}

public sealed class GitHubConfig
{
    /// <summary>Null uses the default host when discovered; an empty list selects no hosts.</summary>
    [JsonConverter(typeof(LenientNullableStringListJsonConverter))]
    public List<string>? Hosts { get; set; }
}

public sealed class WeatherConfig
{
    public string City { get; set; } = "Tallinn";
    public double Lat { get; set; } = 59.437;
    public double Lon { get; set; } = 24.745;
    /// <summary>
    /// "celsius" or "fahrenheit": how the panel shows weather temperatures. The forecast is always fetched in °C and converted
    /// on the phone, so a change applies to the cached forecast too and Custom HTML widgets keep Open-Meteo's values.
    /// </summary>
    [JsonConverter(typeof(WeatherUnitJsonConverter))]
    public string Unit { get; set; } = "celsius";
    /// <summary>
    /// The Open-Meteo forecast model the phone asks for ("gfs_seamless", "ecmwf_ifs025"…), or "" for Open-Meteo's own
    /// best match. Only the models in <see cref="WeatherModelJsonConverter.Models"/> reach the phone.
    /// </summary>
    [JsonConverter(typeof(WeatherModelJsonConverter))]
    public string Model { get; set; } = "";
}

public sealed class PingConfig
{
    /// <summary>Host or IP address pinged every 5 s for the ping metric and the "ping high" rule; empty = off.</summary>
    public string? Host { get; set; } = PingMonitor.DefaultHost;
    /// <summary>
    /// Network adapters (their names, as Windows or the OS shows them) whose traffic the network meters add up. Empty =
    /// automatic: the connected Ethernet and Wi-Fi adapters, without virtual ones. With a VPN that tunnels the same
    /// traffic, or a driver that reports it twice, picking the one adapter gives the real rate (#190, #169).
    /// </summary>
    public List<string> Adapters { get; set; } = [];
}

public sealed class NightConfig
{
    public bool Enabled { get; set; } = true;
    public string Start { get; set; } = "00:30";
    public string End { get; set; } = "07:30";
    public double Brightness { get; set; } = 0.02;
    /// <summary>
    /// A flashlight icon on the night screen (#369): off, flash (the phone's camera flash, or the white screen when it
    /// has none) or screen (white at full brightness).
    /// </summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string Torch { get; set; } = "off";
    /// <summary>Minutes before the flashlight turns itself off: 1, 5 or 15.</summary>
    [JsonConverter(typeof(TorchMinJsonConverter))]
    public int TorchMin { get; set; } = 5;
    public static readonly int[] TorchMinutes = [1, 5, 15];
    /// <summary>
    /// The night screen's text colour (#2010): warm (the dim brown, right for a bedroom), white (light grey, for a desk
    /// clock by day) or accent (the theme's accent colour). It applies to the scheduled night screen and AOD alike.
    /// </summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string TextColor { get; set; } = "warm";
}

/// <summary>The wallpaper's look; the picture itself is <see cref="WallpaperStore"/>'s.</summary>
public sealed class WallpaperConfig
{
    /// <summary>How much the picture is darkened under the widgets, in percent (0–90), so they stay readable.</summary>
    public int Dim { get; set; } = 45;
    /// <summary>Blur in pixels (0–20); a little blur keeps a busy picture from competing with the widgets.</summary>
    public int Blur { get; set; }
    /// <summary>Which part of the picture is shown, and how far it is zoomed in, like <see cref="PhotoBgConfig.CropX"/>.</summary>
    [JsonConverter(typeof(CropPlaceJsonConverter))]
    public double CropX { get; set; } = 50;
    [JsonConverter(typeof(CropPlaceJsonConverter))]
    public double CropY { get; set; } = 50;
    [JsonConverter(typeof(CropZoomJsonConverter))]
    public double CropZoom { get; set; } = 100;
}

/// <summary>
/// The weights a variable custom font draws the panel's normal (400) and bold (700) text with (Appearance › Font ›
/// Custom font); the weights in between follow in proportion. They are chosen for one font file: <see cref="Rev"/>
/// is its revision, and the panel ignores them for any other, so a new font starts from its own weights.
/// </summary>
[JsonConverter(typeof(CustomFontWeightsJsonConverter))]
public sealed class CustomFontWeightsConfig
{
    public string? Rev { get; set; }
    public int? Normal { get; set; }
    public int? Bold { get; set; }

    /// <summary>Weights within CSS's 1–1000, bold never lighter than normal; null when nothing usable is left.</summary>
    public CustomFontWeightsConfig? Normalized()
    {
        if (Rev is not { Length: > 0 and <= 24 } rev || !long.TryParse(rev, System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out _)) return null;
        int? normal = Normal is { } n ? Math.Clamp(n, 1, 1000) : null, bold = Bold is { } b ? Math.Clamp(b, 1, 1000) : null;
        if (normal is null && bold is null) return null;
        if (normal is { } low && bold < low) bold = low;
        return new CustomFontWeightsConfig { Rev = rev, Normal = normal, Bold = bold };
    }
}

public sealed class DisplayConfig
{
    public AppearanceConfig? Appearance { get; set; }
    /// <summary>The variable custom font's weights for normal and bold text; null keeps the font's own.</summary>
    public CustomFontWeightsConfig? CustomFontWeights { get; set; }
    /// <summary>How the uploaded wallpaper (Settings › Display) is drawn behind the pages.</summary>
    public WallpaperConfig Wallpaper { get; set; } = new();
    /// <summary>UI language code ("auto", "en", "tr", "de", "fr", "es", "it", "pt", "pt-BR", "nl", "pl", "ru", "el", "vi", "zh").</summary>
    public string Language { get; set; } = "auto";
    /// <summary>The codes the panel and the settings page are translated into (i18n.js). Casing matters for pt-BR:
    /// it is a distinct entry from pt, not a variant of it, so it must survive a save in this exact form.</summary>
    internal static readonly string[] Languages = ["auto", "en", "tr", "de", "fr", "es", "it", "pt", "pt-BR", "ro", "nl", "pl", "ru", "el", "vi", "zh", "ja", "ko", "id", "th", "uk", "hi", "cs", "ar", "fa", "zh-Hant"];
    public bool ShowSeconds { get; set; } = true;
    /// <summary>The panel's clocks and the night hours use this computer's time zone, not the phone's (off by default, #2272).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ComputerTimeZone { get; set; }
    /// <summary>New Year fireworks: a one-minute show over the pages at midnight on 1 January (fireworks.js). On by
    /// default; the switch turns it off for a panel that can be on screen in a stream or a recording at midnight.</summary>
    public bool NewYearShow { get; set; } = true;
    public string WeekStart { get; set; } = "monday";
    /// <summary>CPU, GPU and phone battery temperatures follow the weather unit unless explicitly overridden.</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string SensorTemperatureUnit { get; set; } = "weather";
    /// <summary>Display unit for network rates: bytes or bits per second.</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string NetworkSpeedUnit { get; set; } = "bytes";
    /// <summary>false ("14:05", default), true ("2:05 PM") or "auto" (follow the phone).</summary>
    [JsonConverter(typeof(Hour12JsonConverter))]
    public string Hour12 { get; set; } = "false";
    /// <summary>Return to the first page after this many idle seconds; 0 = never.</summary>
    public int IdleReturnSec { get; set; } = 90;
    /// <summary>Vibrate when a session finishes or needs input.</summary>
    public bool Vibrate { get; set; } = true;
    /// <summary>
    /// High-risk Allow / Always / approve* need a second tap on the phone (today's behaviour, on by default).
    /// Turning it off removes only that second tap; the high-risk banner and the countdown stay (#1379).
    /// </summary>
    public bool ConfirmHighRiskSecondTap { get; set; } = true;
    /// <summary>
    /// A banner over the approval card when another computer this phone is paired with has a card waiting, with Switch
    /// (#2169). The phone asks its other paired computers for their waiting cards' count, tool and project while the panel
    /// is on screen; nothing of a card's text. Off by default. The phone reads it from the computer it is switched to.
    /// </summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool OtherPcsAsking { get; set; }
    /// <summary>Pattern for a finished session: default (two pulses), single or long.</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string FinishVibrationPattern { get; set; } = "default";
    /// <summary>Vibration strength for a finished session: default (phone setting), soft, medium or strong.</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string FinishVibrationStrength { get; set; } = "default";
    /// <summary>Show a message when a session finishes. The "needs input" message always shows.</summary>
    public bool FinishToast { get; set; } = true;
    /// <summary>How long that message stays, in seconds (3-30); 0 keeps it until it is tapped (#1164).</summary>
    [JsonConverter(typeof(FinishToastSecJsonConverter))]
    public int FinishToastSec { get; set; } = 3;
    /// <summary>
    /// How a session's finished, needs-input and failed messages show: banner (the toast) or card (a full-screen card
    /// with the same timing, #2076).
    /// </summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string FinishStyle { get; set; } = "banner";
    /// <summary>A tap on such a message brings the session's window to the front on the computer (Windows, macOS, and Linux under X11, #1164).</summary>
    public bool SessionTap { get; set; }
    /// <summary>Play a chime when a session finishes.</summary>
    public bool FinishSound { get; set; }
    /// <summary>Play a chime when a permission prompt appears on the phone, at the finish sound's volume.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ApprovalSound { get; set; }
    /// <summary>Play a chime when a notification arrives, at the finish sound's volume. A notification's own "sound" wins.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool NotifySound { get; set; }
    /// <summary>Let a notification be spoken: its "speak" and "audio" fields, and GET /api/voice/{id}. Off by default, since
    /// anyone with the webhook key can send one and the phone's text-to-speech may use an online voice.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool NotifySpeak { get; set; }
    /// <summary>Play a short click on every tap that gives haptic feedback, at a third of the chimes' volume.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool TapSound { get; set; }
    /// <summary>A small Minimize button in a corner of the panel (the All pages overview always has a Minimize entry). Off by default.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool MinimizeButton { get; set; }
    /// <summary>The tone each of the three sounds plays, one of <see cref="SoundTone.Names"/> (#1210). The defaults are what they played before there was a choice.</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string FinishTone { get; set; } = SoundTone.Rising;
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string ApprovalTone { get; set; } = SoundTone.Beeps;
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string NotifyTone { get; set; } = SoundTone.Beeps;
    /// <summary>How a notification is announced (#1835): "both" (its message and a vibration), "show" (the message only) or
    /// "vibrate" (a vibration only; a phone that can't vibrate then shows the message). A notification's own "vibrate" wins.</summary>
    public string NotifyWith { get; set; } = "both";
    /// <summary>Sound volume (% of the phone's media volume).</summary>
    public int FinishSoundVolume { get; set; } = 70;
    /// <summary>The phone's volume keys switch pages.</summary>
    public bool VolumeKeys { get; set; } = true;
    /// <summary>The volume keys the other way round (#2521): for a screen that never turns and has them on its other side.</summary>
    public bool VolumeKeysSwap { get; set; }
    /// <summary>Whether the panel releases its keep-awake hold when the computer goes away: "off" (today's
    /// behaviour - hold the screen while the panel runs and keep it lit at system level while plugged), "power"
    /// (when USB charge is cut) or "data" (when the agent stops answering, whatever the cable reports). Any
    /// mode but off also clears the system stay_on_while_plugged_in, which would outvote the app. Off by
    /// default, so nothing changes.</summary>
    public string Standby { get; set; } = "off";
    /// <summary>Seconds the computer may be absent before the hold is released. Debounces a host reboot and a
    /// network hiccup; the system's own screen-off timeout is what actually sleeps the display.</summary>
    public int StandbyGraceSec { get; set; } = 30;
    /// <summary>
    /// The display settings as the phone should see them. Standby only works with a phone named in Settings
    /// (deviceSerial), so without one the phone is told "off": the app must not release its keep-awake hold
    /// when the agent will not write the matching system setting. Per-device burn-in overrides (Settings › Phones)
    /// are applied here as well so mixed setups (for example an OLED phone and an LCD tablet) can differ without
    /// changing the saved global values.
    /// </summary>
    public DisplayConfig ForPhone(bool standbyForPhone, PhoneConfig? phone = null)
    {
        var clearStandby = Standby != "off" && !standbyForPhone;
        var overrideIdleDim = phone?.IdleDimMin is { } dim && dim != IdleDimMin;
        var overridePixelShift = phone?.PixelShift is { } shift && shift != PixelShift;
        if (!clearStandby && !overrideIdleDim && !overridePixelShift) return this;
        var copy = (DisplayConfig)MemberwiseClone();
        if (clearStandby) copy.Standby = "off";
        if (phone?.IdleDimMin is { } d) copy.IdleDimMin = d;
        if (phone?.PixelShift is { } s) copy.PixelShift = s;
        return copy;
    }
    /// <summary>landscape, portrait or auto (follow the phone). In portrait the widgets are arranged automatically.</summary>
    public string Orientation { get; set; } = "landscape";
    /// <summary>
    /// A landscape tablet gets more rows (12 × 8 to 12 × 10, from its shape) and an upright one packs 12 columns, so a
    /// page holds more widgets. Off by default: turning it on changes how an arranged tablet looks.
    /// </summary>
    public bool TabletRows { get; set; }
    /// <summary>
    /// A long press on a card of the landscape panel starts an edit mode where the phone resizes a card and the
    /// agent saves the new size (<see cref="PlaceEdit"/>). Off by default, so a stray touch on a wall panel changes
    /// nothing; the agent refuses the write itself while it is off.
    /// </summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool PhoneCardEdit { get; set; }
    /// <summary>default, amoled, midnight, warm, graphite, white, instrument, terminal, neumorphism, depth, umber, slate, paper or system (white in a light system theme, default in a dark one).</summary>
    public string Theme { get; set; } = "default";
    /// <summary>The panel's typeface (Settings › Display › Font): "system" (the default), "rounded", "serif" or "mono", each a
    /// stack of fonts the phone already has. An uploaded font (Custom font) still wins for a widget that chooses it.</summary>
    // a hand-edited number or object reads as "system" instead of stopping the whole file from loading
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string FontStyle { get; set; } = "system";
    /// <summary>Reduce motion and fast widget refreshes on e-ink displays.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool EInk { get; set; }
    /// <summary>High contrast on an e-ink display (#2273): black outlines, no tints, stronger tracks and chart lines. The
    /// panel draws it only with <see cref="EInk"/> on and the White theme.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool EInkContrast { get; set; }
    public bool NoShadows { get; set; }
    /// <summary>The panel's sliders are wide bars instead of thin lines, easier to hit on a small screen.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ThickSliders { get; set; }
    /// <summary>Widget surface fill as a percentage of the selected appearance's default opacity.</summary>
    public int WidgetFill { get; set; } = 100;
    /// <summary>Text size of the permission prompt card as a percentage, 100 to 200 (#1924): the card's text, padding
    /// and button height scale with it and nothing else on the panel does. Anything else (below 100, above 200, null,
    /// a string) reads as 100. It is kept on the Settings slider's 10 % steps: 155 reads as 160.</summary>
    [JsonConverter(typeof(ApprovalTextSizeJsonConverter))]
    public int ApprovalTextSize { get; set; } = 100;
    [JsonConverter(typeof(ApprovalTextSizeJsonConverter))]
    public int ToastTextSize { get; set; } = 100;
    [JsonConverter(typeof(ApprovalTextSizeJsonConverter))]
    public int ToastSize { get; set; } = 100;
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string ToastBackground { get; set; } = "";
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string ToastTextColor { get; set; } = "";
    /// <summary>Accent colour (background glow, page dots), e.g. "#2dd4bf".</summary>
    public string Accent { get; set; } = "#2dd4bf";
    /// <summary>How the album art colours the background while music plays (#1802): "off"; "subtle", the faint glow of its
    /// average colour that was the whole setting before the levels; "vivid" or "immersive", its main colours, kept dark
    /// (or light) enough for the panel's text. A page can choose its own (<see cref="AppearanceConfig.ArtTint"/>).</summary>
    [JsonConverter(typeof(ArtTintJsonConverter))]
    public string ArtTint { get; set; } = "subtle";
    /// <summary>Screen brightness follows the room (the phone's light sensor).</summary>
    public bool AutoBrightness { get; set; }
    /// <summary>Show the night screen whenever the room is dark, not only at night.</summary>
    public bool NightWhenDark { get; set; }
    /// <summary>Show the night screen after the paired computer's agent has been unreachable for a while.</summary>
    public bool NightWhenUnreachable { get; set; }
    /// <summary>Minutes to wait after the agent becomes unreachable before showing the night screen.</summary>
    public int UnreachableNightDelayMin { get; set; } = 5;
    /// <summary>A hand near the phone (proximity sensor) wakes the night screen.</summary>
    public bool ProximityWake { get; set; } = true;
    /// <summary>OLED burn-in protection: every 2 minutes the panel moves by a few pixels and the night clock drifts.</summary>
    public bool PixelShift { get; set; }
    /// <summary>For LCD screens: the pixel shift, and the open page's widgets swap their places left to right every ten minutes.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool LcdRetention { get; set; }
    /// <summary>Maximum offset of the widgets on either axis in CSS pixels: 2 (default), 4 or 8.</summary>
    [JsonConverter(typeof(PixelShiftDistanceJsonConverter))]
    public int PixelShiftDistance { get; set; } = 2;
    /// <summary>The page dots and the permission prompt's Allow / Deny buttons at the top, for a panel whose bottom edge is hard to reach.</summary>
    public bool ControlsTop { get; set; }
    /// <summary>The same controls stacked down an edge instead: left or right (wins over <see cref="ControlsTop"/>), or none.</summary>
    // a hand-edited number or object reads as "none" instead of stopping the whole file from loading
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string ControlsSide { get; set; } = "none";
    /// <summary>How the panel shows its pages: dots, auto (a bar with each page's icon and name while the dots are used), bar (always, with its own strip of the screen) or hidden (no dots: swipe, and hold an empty spot for all pages).</summary>
    public string PageBar { get; set; } = "dots";
    /// <summary>Where the page bar goes: bottom (the top with <see cref="ControlsTop"/>, the edge of <see cref="ControlsSide"/>), left or right.</summary>
    public string PageBarSide { get; set; } = "bottom";
    /// <summary>How a programmatic page change (dots, overview, keys, rules, idle return) moves: "slide" (the
    /// smooth scroll), "fade" or "zoom". Finger swipes always slide; reduced motion and e-ink always slide too.</summary>
    // a hand-edited number or object reads as "slide" instead of stopping the whole file from loading
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string PageAnimation { get; set; } = "slide";
    /// <summary>How far a finger slides sideways before the page starts to turn (#1875): "normal" (the browser's own pan,
    /// a few pixels; the default), "short" (about 3 mm) or "long" (a sixth of the page), which keep a tap whose finger
    /// slips a tap, or "off" (only the dots, the page bar and the volume keys turn the page). Anything else reads as
    /// "normal".</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string PageSwipe { get; set; } = "normal";
    /// <summary>Pages in a ring: past the last page the first one comes in under the finger like any other page turn, and
    /// the other way round (#1666). Off by default; with reduced motion, e-ink or fewer than three pages the ends keep
    /// today's jump. A malformed value (null, a string) reads as off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool RingPages { get; set; }
    /// <summary>Vibrate when a swipe wraps from the last page to the first or back (#2246). On by default, today's
    /// behaviour; off keeps only the vibration silent (the tap sound, buttons and notifications are untouched). A malformed
    /// value (null, a string) reads as on.</summary>
    [JsonConverter(typeof(OptOutBoolJsonConverter))]
    public bool VibratePageWrap { get; set; } = true;
    /// <summary>Let pages reach into the display cutout strip (#1940): .page leaves out the safe-area insets and keeps
    /// Page edge padding, the floors that keep the page dots clear and the other clearances. Off by default; a
    /// malformed value (null, a string) reads as off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool PageEdgesCutout { get; set; }
    /// <summary>OLED burn-in protection: dim the panel after this many minutes without a touch; 0 = never.</summary>
    public int IdleDimMin { get; set; }
    /// <summary>Screen pinning: Home and Recents stay on the panel.</summary>
    public bool Pin { get; set; }
    /// <summary>The panel is the phone's home app: it starts after a reboot and Home returns to it.</summary>
    public bool HomeScreen { get; set; }
    /// <summary>Open an app's call screen when it rings while the panel is in front (#2112): Android does that by itself only
    /// with the screen off or locked. Needs Notification access on the phone. Off by default; a malformed value reads as off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool CallScreen { get; set; }

    /// <summary>Over USB, turn off Android's screen saver (it starts on the dock / charger) and keep the phone awake while it is plugged in.</summary>
    public bool KeepAwake { get; set; } = true;
    /// <summary>Over USB, wake the phone and open PhoneBox when it is plugged in (or adb reconnects). Off: the panel opens only
    /// when you start it on the phone, from the tray or the settings page.</summary>
    public bool OpenOnConnect { get; set; } = true;
    /// <summary>On macOS, sleep the connected phone when the computer locks; wake it and open PhoneBox after unlock.</summary>
    public bool FollowComputerLock { get; set; }
    /// <summary>When the agent opens PhoneBox on a phone just plugged in over USB (with <see cref="OpenOnConnect"/> on),
    /// step over a swipe-only lock screen. A PIN, pattern or password is never passed. Off: the phone shows its lock
    /// screen. (Follow the computer lock has its own unlock and does not use this.)</summary>
    public bool WakeOnUnlock { get; set; }
    /// <summary>Also sleep the connected phone screen whenever the Lock shortcut (builtin:lock) is executed.</summary>
    public bool LockPhoneWithShortcut { get; set; }
    /// <summary>The page the panel returns to (idle return, Back); null = the first page.</summary>
    public string? HomePage { get; set; }
    /// <summary>Seconds the panel counts down ("Switching to … in 3") before a rule or the idle return changes the page; 0 = at once.</summary>
    public int SwitchCountdownSec { get; set; } = 3;
    /// <summary>Rules wait until the panel has not been touched for this many seconds, so they never pull a page away from under your finger.</summary>
    public int TouchGraceSec { get; set; } = 20;
    /// <summary>At least this many seconds between two automatic page switches, so rules firing one after another do not bounce the screen.</summary>
    public int MinDwellSec { get; set; } = 15;
    /// <summary>A rule keeps its page at most this many minutes, then the idle return may take over; 0 = as long as the rule lasts.</summary>
    public int HoldMaxMin { get; set; } = 30;
    /// <summary>Automatically cycle through the pages every <see cref="RotationSec"/> seconds. A rule holding its page
    /// still wins while it lasts, and the phone still waits until you are done touching it.</summary>
    public bool RotationEnabled { get; set; }
    /// <summary>Seconds between two rotation steps. Below the phone's "at least between two automatic switches" the
    /// phone paces the switches itself, so raise both together for a fast cycle.</summary>
    public int RotationSec { get; set; } = 15;
    /// <summary>Page ids to rotate through, in order; null or empty = every enabled page.</summary>
    public List<string>? RotationPages { get; set; }
    /// <summary>Seconds a page stays up before the rotation steps on, by page id, for the pages that should not use
    /// <see cref="RotationSec"/>. Only pages that are in the rotation are kept; null = every page uses the global value.</summary>
    public Dictionary<string, int>? RotationPageSec { get; set; }
}

public sealed class UsbConfig
{
    /// <summary>
    /// Keep a script on the phone that makes it look for the computer again when it took the port of a computer that was
    /// still starting for a wall charger (see <see cref="AdbReverse"/>, #1825). Off by default: it leaves something running
    /// on the phone; a malformed value reads as off.
    /// </summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Reconnect { get; set; }
}

public sealed class WifiAdbConfig
{
    /// <summary>
    /// Connect the phones remembered by a manual Wi-Fi ADB Connect again when they drop off, finding a changed port through
    /// adb's mDNS list (see <see cref="AdbAutoConnect"/>). Does nothing until a phone is remembered. Off by default, like
    /// the other features that change what the agent does on the network; a malformed value reads as off.
    /// </summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool AutoConnect { get; set; }
}

public sealed class LanConfig
{
    /// <summary>Also accept the phone over Wi-Fi (HTTPS + token, paired over USB). Requires an agent restart.</summary>
    public bool Enabled { get; set; }
    public int Port { get; set; } = 8766;
    /// <summary>Extra private IPv4 addresses offered to paired phones before the detected ones (at most 6, see <see cref="Lan.MaxExtraHosts"/>).</summary>
    public List<string> ExtraHosts { get; set; } = [];
    /// <summary>Shared secret handed to the phone over USB. Empty = generate a new one (forces re-pairing).</summary>
    public string? Token { get; set; }
    /// <summary>Separate key for the webhook API from other machines (push/notify/goto/refresh only). May appear in URLs.</summary>
    public string? WebhookToken { get; set; }
    /// <summary>The browser panel (#41): serve the panel at https://&lt;address&gt;:&lt;port&gt;/panel/ to browsers paired with
    /// a code from Settings (see BrowserPanel.cs). Off by default; needs Wi-Fi on.</summary>
    public bool BrowserPanel { get; set; }
    /// <summary>Extra names a browser may open the panel at, such as this computer's Tailscale name
    /// (pc.tailnet.ts.net); the detected addresses and this computer's own name are always accepted.</summary>
    public List<string> BrowserHosts { get; set; } = [];
}

public sealed class UpdateConfig
{
    /// <summary>Install new GitHub releases automatically (phone app over USB, agent in place).</summary>
    public bool Auto { get; set; } = true;
    public string Repo { get; set; } = "ersinkoc/phonebox";
}

public sealed class ClaudeConfig
{
    /// <summary>Show AI coding-agent permission prompts on the phone (needs an agent hook, see Settings › General).</summary>
    public bool PhoneApprovals { get; set; } = true;
    /// <summary>How long the phone may take before the coding agent asks in its normal UI instead.</summary>
    public int TimeoutSec { get; set; } = 90;
    /// <summary>Let the phone open a Claude Code session's recent messages and steps, read from its chat file on this
    /// computer. They are your prompts and Claude's replies, so this stays off until you turn it on.</summary>
    public bool ShareConversation { get; set; }
    /// <summary>Only use the phone when the PC has been idle for a minute (you are away from the keyboard).</summary>
    public bool OnlyWhenAway { get; set; }
    /// <summary>Keep a Claude Code permission prompt or question waiting until its time runs out even while no phone is
    /// connected (asleep, reconnecting, switched to another computer), so a phone that connects in time still gets it.
    /// Claude Code asks in the terminal meanwhile, as always. Off by default: without it, a prompt made while the phone
    /// is away is left to the terminal at once.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool WaitForPhone { get; set; }
    /// <summary>When a Claude Code turn ends, put a card with a text field on the phone; a typed reply becomes Claude's
    /// next instruction (through the Stop hook). It lets the phone tell Claude what to do, so it stays off until you
    /// turn it on, and the session waits for the card until it is answered or its time runs out.</summary>
    public bool ReplyOnStop { get; set; }
    /// <summary>Answer a Claude Code question (AskUserQuestion) on the phone: one question with one set of choices (not
    /// multi-select) shows its choices as buttons, and the pick goes back to Claude Code. Any other question stays a text
    /// card, answered on the computer. Off until you turn it on.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool AnswerQuestions { get; set; }
    /// <summary>With <see cref="AnswerQuestions"/> on, also offer a field for a typed answer. A typed answer is free text
    /// Claude Code acts on, like a reply (<see cref="ReplyOnStop"/>), so it stays off until you turn it on.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool TypedAnswers { get; set; }
    /// <summary>Allow local MCP clients to ask a single question on a paired phone. Independent
    /// of the Claude Code question switches and the Codex permission hook.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool CodexQuestions { get; set; }
    /// <summary>Only with CodexQuestions. A typed answer is returned to the calling tool as user input.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool CodexTypedAnswers { get; set; }
    /// <summary>Show each Claude Code chat's title on the phone. The title is the name you gave the chat or the one
    /// Claude Code wrote, which it often draws from your first prompt, so it stays off until you turn it on.</summary>
    public bool ShareSessionTitles { get; set; }
    /// <summary>Windows: also show the Claude Code sessions (and use the sign-in for the quota, when Windows has none)
    /// of the running WSL distros' default users. A stopped distro is never started for it (off by default).</summary>
    public bool WatchWsl { get; set; }
    /// <summary>Other Claude Code config folders (CLAUDE_CONFIG_DIR) whose sign-ins get a quota card each, next to
    /// ~/.claude. Read only, like the default one. Paths stay on this computer; the phone only sees the labels.</summary>
    public ClaudeCredentialDir[] ExtraCredentialDirs { get; set; } = [];
    /// <summary>Also take permission, reply and withdrawal hooks from Claude Code on other machines (a server, a NAS, a
    /// VM) over the Wi-Fi port's TLS, each with its own key from <see cref="RemoteMachines"/>. Their cards name the
    /// machine and say they are remote. Off until you turn it on.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool RemoteHooks { get; set; }
    /// <summary>The other machines Claude Code's hooks may come from, one named key each, removable on its own.</summary>
    public List<ClaudeRemoteMachine> RemoteMachines { get; set; } = [];
}

/// <summary>
/// One machine allowed to send Claude Code's hooks (<see cref="ClaudeConfig.RemoteHooks"/>). Its key opens only the three
/// Claude Code hook endpoints on the Wi-Fi port, in the Authorization header; the card's machine name comes from the key
/// that matched, never from the request.
/// </summary>
public sealed class ClaudeRemoteMachine
{
    public const int MaxName = 32;
    public const int Max = 20;
    /// <summary>A random id that is not secret: a save without the key (a redacted read) keeps the key of this id.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The machine's key. Empty = make a new one on save.</summary>
    public string? Key { get; set; }

    /// <summary>A name the card can show: trimmed, without control or invisible formatting characters (zero-width and
    /// direction marks, which could make one name look like another), at most <see cref="MaxName"/>.</summary>
    internal static string CleanName(string? name)
    {
        var s = new string((name ?? "").Where(ch => !char.IsControl(ch)
            && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
        return s.Length <= MaxName ? s : s[..MaxName].TrimEnd();
    }

    internal static bool ValidId(string? id) => id is { Length: >= 8 and <= 32 } && id.All(char.IsAsciiLetterOrDigit);

    internal static string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();

    /// <summary>A key kept as it is: 32 to 128 base64url characters, as made by the agent. A hand-written key that is shorter
    /// or holds other characters (a quote, a space) is replaced on save, so a key is never guessable and never breaks the
    /// shell line that writes it to the other machine.</summary>
    internal static bool StrongKey([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? key) => key is { Length: >= 32 and <= 128 }
        && key.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');
}

public sealed class ClaudeCredentialDir
{
    /// <summary>Longest label kept: it is part of the card id (claude@label, codex@label) that widgets are set to.</summary>
    public const int MaxLabel = 20;
    public string Label { get; set; } = "";
    public string Dir { get; set; } = "";
    /// <summary>Extra Claude folders only: no quota card for this folder, and no request for its quota. Its sessions are
    /// still read. For a folder that holds no sign-in of its own, such as a copy of another machine's session files.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))] // a hand-edited string or null keeps it off, without rejecting the file
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] // only written when on: saved { label, dir } rows keep their shape
    public bool NoQuota { get; set; }
    /// <summary>The folder with a leading ~ turned into the home folder.</summary>
    public string FullPath() => Dir.StartsWith('~') ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + Dir[1..] : Dir;
    /// <summary>One identity for the folder however it is spelled: the full path without a trailing separator, case
    /// folded on Windows and macOS (their volumes are case-insensitive by default), kept on Linux. Its reader, schedule and cache follow it.</summary>
    public string Key() => KeyOf(FullPath());
    /// <summary><see cref="Key"/>, or null for a path that can't be made full (a NUL, too long): that entry is dropped.</summary>
    public string? TryKey()
    {
        try { return Key(); }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException) { return null; }
    }
    internal static string KeyOf(string path)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        // shortcut: a case-sensitive macOS volume can't hold two accounts whose folders differ only in case; probe the volume if anyone needs that
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? p.ToLowerInvariant() : p;
    }
}

public sealed class CursorConfig
{
    /// <summary>Show recent Cursor agent chats on the AI sessions widget (off by default).</summary>
    public bool Sessions { get; set; }
    /// <summary>Windows: also read the agent chats Cursor keeps inside the running WSL distros (projects opened over
    /// Remote - WSL). A stopped distro is never started for it (off by default).</summary>
    public bool WatchWsl { get; set; }
    /// <summary>Show the commands and MCP tool calls the Cursor agent is about to run on the phone, with Allow / Deny
    /// (needs the Cursor hook, see Settings › General). Cursor's hook runs before every command, also the ones it would
    /// run by itself, and waits for the phone while one is connected, so this stays off until you turn it on.</summary>
    public bool PhoneApprovals { get; set; }
}

public sealed class BatteriesConfig
{
    /// <summary>Read the batteries of Corsair devices over their USB receiver or cable (Windows; off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Corsair { get; set; }
    /// <summary>Read the batteries of AULA and AJAZZ wireless keyboards on their 2.4 GHz dongle (Windows; off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sonix { get; set; }
    /// <summary>Read the batteries of VGN wireless mice on their 2.4 GHz dongle (Windows; off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Vgn { get; set; }
    /// <summary>Allow status requests to supported 2.4 GHz USB receivers on Linux.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool LinuxReceivers { get; set; }
    /// <summary>Read the batteries of Logitech devices over their USB receiver or cable (Windows; off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Logitech { get; set; }
    /// <summary>Read the batteries of SteelSeries devices from SteelSeries GG's local API (Windows; off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool SteelSeries { get; set; }
}

public sealed class PiConfig
{
    /// <summary>Show recent Pi agent sessions on the AI sessions widget (off by default, like Cursor's).</summary>
    public bool Sessions { get; set; }
    /// <summary>Show each Pi session's title on the phone. The title is the name Pi wrote for the session, so it
    /// stays off the phone until you turn it on, like Antigravity's.</summary>
    public bool ShareSessionTitles { get; set; }
    /// <summary>Show the Pi tool calls that change something on this computer on the phone, with Allow / Deny (needs
    /// the Pi hook, see Settings › General). No answer leaves the call alone, so this only ever adds a way to stop one
    /// (off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool PhoneApprovals { get; set; }
}

public sealed class GentleShellConfig
{
    /// <summary>Show recent Gentle Shell sessions on the AI sessions widget (off by default, like Pi's).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sessions { get; set; }
    /// <summary>Show each Gentle Shell session's title on the phone, written by Gentle Shell itself, so it stays off
    /// the phone until you turn it on, like Pi's.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
    /// <summary>Show the Gentle Shell tool calls that change something on this computer on the phone, with Allow / Deny
    /// (the same hook as Pi's, installed into Gentle Shell's own agent folder; off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool PhoneApprovals { get; set; }
}

public sealed class AntigravityConfig
{
    /// <summary>Show recent Antigravity chats on the AI sessions widget (off by default).</summary>
    public bool Sessions { get; set; }
    /// <summary>Show each Antigravity chat's title from its local annotation file on the phone (off by default).</summary>
    public bool ShareSessionTitles { get; set; }
    /// <summary>Show mutating and external Antigravity tool calls on the phone with Allow / Deny (needs the Antigravity
    /// PreToolUse hook in ~/.gemini/config/hooks.json; off by default).</summary>
    public bool PhoneApprovals { get; set; }
}

public sealed class ZcodeConfig
{
    /// <summary>Show recent zcode sessions on the AI sessions widget (off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sessions { get; set; }
    /// <summary>Show each zcode session's title on the phone. The title is the agent's own description, so it stays off
    /// the phone until you turn it on, like Vibe's and Antigravity's.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
}

public sealed class MiniMaxCodeConfig
{
    /// <summary>Show recent MiniMax Code sessions on the AI sessions widget (off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sessions { get; set; }
    /// <summary>Show each MiniMax Code session's title on the phone. The title is the one MiniMax Code wrote for the
    /// session, so it stays off the phone until you turn it on, like Vibe's and Antigravity's.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
}

public sealed class CommandCodeConfig
{
    /// <summary>Show recent Command Code sessions on the AI sessions widget (off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sessions { get; set; }
    /// <summary>Show each Command Code session's title on the phone. The title is the session's own name, or its first
    /// question, so it stays off the phone until you turn it on, like Vibe's and Antigravity's.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
}

public sealed class VibeConfig
{
    /// <summary>Show recent Mistral Vibe sessions on the AI sessions widget (off by default).</summary>
    public bool Sessions { get; set; }
    /// <summary>Show each Vibe session's title on the phone. The title is the session name from Vibe, so it
    /// stays off the phone until you turn it on, like Pi's and Antigravity's.</summary>
    public bool ShareSessionTitles { get; set; }
    /// <summary>Show Mistral Vibe permission prompts on the phone, answered through Vibe's local app server
    /// (off by default, Settings › General; no file is written into the Vibe home). Only a JSON true turns it on:
    /// a hand-edited 0, "no", null or object reads as off instead of failing the whole file.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool PhoneApprovals { get; set; }
    /// <summary>How long the phone may answer a Vibe prompt before it is left to Vibe's own terminal prompt.
    /// A value that is not a number reads as 90 instead of failing the whole file.</summary>
    [JsonConverter(typeof(VibeTimeoutSecJsonConverter))]
    public int TimeoutSec { get; set; } = 90;
}

public sealed class HermesConfig
{
    /// <summary>Show recent Hermes Agent sessions on the AI sessions widget (off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sessions { get; set; }
    /// <summary>Show each Hermes session's title on the phone. The title is the session name Hermes wrote, so it
    /// stays off the phone until you turn it on, like Pi's and Vibe's.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
    /// <summary>Read the Hermes office for the office widget: one row per profile (state, tokens, cost) and the
    /// kanban boards under the Hermes home. Read read-only, and nothing is read while it is off (off by default,
    /// like the sessions).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Office { get; set; }
    /// <summary>Show kanban task titles on the phone. A task title is a sentence someone wrote about their work, so
    /// it stays off the phone until this is on; the board's counts travel either way. Off by default.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareTaskTitles { get; set; }
    /// <summary>Maximum kanban tasks sent per board (1-200). Higher values send more data to the phone; off-by-default-ish
    /// small cap keeps a big board from flooding a panel. Defaults to 24.</summary>
    [JsonConverter(typeof(HermesTaskLimitJsonConverter))]
    public int TaskLimit { get; set; } = 24;
}

public sealed class KiroConfig
{
    /// <summary>Show recent Kiro sessions (IDE and CLI) on the AI sessions widget (off by default; a null or invalid
    /// value reads as off).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sessions { get; set; }
    /// <summary>Show each Kiro session's title on the phone. Kiro writes the title from the chat, so it stays off the
    /// phone until you turn it on, like the other tools.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
    /// <summary>Let the phone open a Kiro session's recent messages and steps, read from its messages.jsonl on this
    /// computer. They are your prompts and Kiro's replies, so this stays off until you turn it on.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareConversation { get; set; }
}

public sealed class CopilotConfig
{
    /// <summary>Show GitHub Copilot app and CLI sessions from this computer (off by default).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sessions { get; set; }
    /// <summary>Read GitHub Copilot sessions from running WSL distributions (Windows only, off by default).
    /// Independent of <see cref="Sessions"/>: WSL can be watched alone, and a stopped distribution is never read.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool WatchWsl { get; set; }
    /// <summary>Share GitHub Copilot session titles on the phone. Off by default.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
}

public sealed class ClineConfig
{
    /// <summary>Show recent Cline sessions on the AI sessions widget (off by default).</summary>
    public bool Sessions { get; set; }
    /// <summary>Show each Cline session's title on the phone. The title is the one Cline wrote for the session, or
    /// its first question, so it stays off the phone until you turn it on, like Pi's and Vibe's.</summary>
    public bool ShareSessionTitles { get; set; }
}

/// <summary>WorkBuddy: permission prompts reuse the Claude Code hook protocol (its own settings file),
/// sessions come from ~/.workbuddy/sessions. Like Claude's, the hook is installed from Settings.</summary>
public sealed class WorkBuddyConfig
{
    /// <summary>Show WorkBuddy permission prompts on the phone (uses the Claude hook protocol).</summary>
    public bool PhoneApprovals { get; set; }
    /// <summary>Answer WorkBuddy's Elicitation forms on the phone: the question text and the option
    /// labels go out, the typed answer comes back, and no answer in time leaves the form to
    /// WorkBuddy's own UI. The hook itself is not installed automatically (its settings entry's
    /// shape is unknown), so this only matters once the hook is set up by hand. Off until you
    /// turn it on, like Claude's answerQuestions.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool AnswerElicitations { get; set; }
    /// <summary>Show WorkBuddy's live sessions on the AI sessions widget (off by default: sharing
    /// what you chat about is opt-in, like OpenCode's and Cursor's).</summary>
    public bool Sessions { get; set; }
    /// <summary>Show each WorkBuddy chat's own task progress on the phone: how many of its tasks are done, the total,
    /// and the step running now. Off by default — a chat's task list is its plan, which says what you are working on,
    /// so it stays here until you ask for it (like the sessions themselves).</summary>
    // a hand-edited "showProgress": 0 must read as off rather than fail the whole file, which would leave the previous
    // config (and so the previous value of this switch) in force
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShowProgress { get; set; }
    /// <summary>Show the "today" card on the phone: what WorkBuddy finished, touched and wrote since local
    /// midnight, plus how many chats are working right now. Off by default — the card says what someone's
    /// work produced, and that stays here until you ask for it (like the sessions and progress above).
    /// It needs <see cref="Sessions"/> too: the card is drawn beside the session list, and without rows
    /// the day's totals are not read.</summary>
    // a hand-edited "showToday": 0 must read as off rather than fail the whole file, which would leave the
    // previous config (and so the previous value of this switch) in force
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShowToday { get; set; }
    /// <summary>Show what one WorkBuddy task's model calls cost on the phone: today's and this
    /// month's tokens and credit, plus the models that answered in that task. Read from the
    /// selected task's own transcript — the <c>.jsonl</c> file whose name is the session id,
    /// under <c>~/.workbuddy/projects/&lt;project&gt;/&lt;sessionId&gt;.jsonl</c> (see
    /// <see cref="WorkBuddyTaskUsage"/>). Off by default — spending is yours alone, like
    /// the sessions and the progress above. It needs <see cref="Sessions"/> too: the totals are
    /// drawn in a WorkBuddy row's details panel, and without rows the file is not read.</summary>
    // a hand-edited "showUsage": 0 must read as off rather than fail the whole file, which would leave the
    // previous config (and so the previous value of this switch) in force
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShowUsage { get; set; }
    /// <summary>Show the text of those two things on the phone: the step running now ("Sum the quarter · 3/7") and
    /// the names of the files the last turn touched. Both are sentences from the chat, so they stay here unless this
    /// is turned on, like Claude's shareSessionTitles. With it off the counts are still shared — "3/7" and
    /// "3 files · +127 −40" are numbers, and a number names nothing.</summary>
    // same reason as ShowProgress: a hand-edited 0 is off, not a document the whole config fails on
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
    /// <summary>How much of a chat's step list the session row itself carries: "off" keeps the
    /// steps to the details panel (the row shows only the count and the running step), "compact"
    /// adds a per-step segment bar to the row, "full" expands every step's name and status under
    /// the row. It rides on showProgress and shareSessionTitles: the row draws nothing the two
    /// switches do not already share, so this only shapes where it lands. Off by default, like
    /// everything here.</summary>
    // a hand-edited "progressDetail": 3 or "" reads as off rather than fail the whole file,
    // the same way a hand-edited 0 above does
    [JsonConverter(typeof(OptInEnumJsonConverter<WorkBuddyProgressDetail>))]
    public WorkBuddyProgressDetail ProgressDetail { get; set; } = WorkBuddyProgressDetail.Off;
    /// <summary>How long the phone may answer before WorkBuddy asks in its own UI.</summary>
    public int TimeoutSec { get; set; } = 90;
    /// <summary>Only use the phone when the PC has been idle for a minute.</summary>
    public bool OnlyWhenAway { get; set; }
    /// <summary>Offer Always allow on the card of a read-only request, and allow a request the phone allowed always
    /// before without a card (see WorkBuddyAlways). Off by default: while off, nothing remembered is applied and
    /// nothing new is remembered. Only a JSON true turns it on: a hand-edited 0, "no", null or object reads as off
    /// instead of failing the file, which would keep a previous true in force.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool AlwaysAllow { get; set; }
    /// <summary>Seconds the Always allow button waits before it can be pressed (it is remembered for
    /// the workspace); 0 arms it at once. A value that is not a number reads as 10 instead of failing the whole file.</summary>
    [JsonConverter(typeof(AlwaysCountdownSecJsonConverter))]
    public int AlwaysCountdownSec { get; set; } = 10;
    /// <summary>Short answer texts offered on the phone beside the text field of a form that expects a
    /// typed answer (no enum). One list shared by every WorkBuddy chat, edited in Settings › General ›
    /// WorkBuddy. At most six texts of at most 80 characters each; an empty list turns the feature off.
    /// A form with fixed choices never gets these texts: its label is the enum value that comes back,
    /// and a quick reply is not one of those values.</summary>
    [JsonConverter(typeof(LenientStringListJsonConverter))]
    public List<string> QuickReplies { get; set; } = [];
}

/// <summary>How far a session row itself draws a chat's step list: not at all (the details panel
/// keeps it), a segment bar with the running step, or every step expanded under the row.</summary>
public enum WorkBuddyProgressDetail
{
    Off = 0,
    Compact = 1,
    Full = 2,
}

/// <summary>DeepSeek Harness: permission prompts are forwarded by a DSH plugin to this agent's loopback hook endpoint.
/// The plugin owns the address, so there is no hook file to install. Off by default: letting the phone approve a
/// tool call is opt-in, like the other agents.</summary>
public sealed class DshConfig
{
    /// <summary>Show DSH permission prompts on the phone (needs the DSH phone-bridge plugin).</summary>
    // A hand-edited "phoneApprovals": 0 must read as off rather than fail the whole file, which would leave the
    // previous config (and so the previous value of this switch) in force.
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool PhoneApprovals { get; set; }
    /// <summary>How long the phone may take before DSH's own approval answerers keep the question.</summary>
    [JsonConverter(typeof(VibeTimeoutSecJsonConverter))]
    public int TimeoutSec { get; set; } = 90;
    /// <summary>Only use the phone when the computer has been idle for a minute (you are away from the keyboard).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool OnlyWhenAway { get; set; }
    /// <summary>Show recent DSH sessions on the AI sessions widget (off by default: the session log holds the prompts).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Sessions { get; set; }
    /// <summary>Show the title DSH drew from the first prompt on the phone (off by default, only with Sessions on).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareSessionTitles { get; set; }
    /// <summary>Let the phone read the recent messages and steps of a DSH session (off by default, only with Sessions on).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareConversation { get; set; }
    /// <summary>Where DSH keeps its home (its profiles and its <c>sessions</c> folder are read from there). Empty means DSH_HOME, else ~/.dsh.</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string? Home { get; set; }
}

public sealed class OpenCodeConfig
{
    /// <summary>Show OpenCode permission prompts on the phone. Off until Settings › General turns it on: letting the
    /// phone approve commands is opt-in, like Claude Code's hook install.</summary>
    public bool PhoneApprovals { get; set; }
    /// <summary>Show recent OpenCode sessions on the AI sessions widget (off by default, like Cursor's).</summary>
    public bool Sessions { get; set; }
    /// <summary>How long the phone may answer before the prompt is left to OpenCode's own window on the desktop.</summary>
    public int TimeoutSec { get; set; } = 90;
    /// <summary>Only use the phone when the PC has been idle for a minute (OpenCode's own prompt is on the screen otherwise).</summary>
    public bool OnlyWhenAway { get; set; }
    /// <summary>Seconds the Allow always button waits before it can be pressed (it saves a pattern for the project); 0 arms it at once.</summary>
    public int AlwaysCountdownSec { get; set; } = 10;
    /// <summary>Also watch OpenCode inside WSL distros that are already running (see OpenCodeServices); off until turned on.</summary>
    public bool WatchWsl { get; set; }
    /// <summary>Show each OpenCode session's title on the phone. OpenCode draws the titles from the conversation,
    /// so they stay off the phone until you turn this on, like Claude's shareSessionTitles.</summary>
    public bool ShareSessionTitles { get; set; }
    /// <summary>Let the phone open an OpenCode session's recent messages and steps, read from OpenCode's local
    /// background service on this computer. They can contain your prompts and the assistant's replies, so this stays
    /// off until you turn it on.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ShareConversation { get; set; }
    /// <summary>Let the phone send a prompt to an OpenCode session, off by default. Checked on every POST; the prompt
    /// rides a JSON body (about 16 KB limit), never the URL.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Chat { get; set; }
}

/// <summary>
/// The phone bridge shares the clipboard's text between this computer and the phone, so its switch stays off until the
/// owner turns it on. The agent enforces it (the bridge endpoints answer 403 while it is off); the phone reads it from the
/// public config and stops sending.
/// </summary>
public sealed class BridgeConfig
{
    /// <summary>Share copied text with the phone, both ways (plain text, up to 64 KiB).</summary>
    public bool Clipboard { get; set; }

    /// <summary>Show the phone's call, message and app notifications as macOS notifications (the text of messages included).</summary>
    public bool Notifications { get; set; }

    /// <summary>Put a one-time code found in a message on this computer's clipboard. Does nothing unless <see cref="Notifications"/> is on.</summary>
    public bool CopyCodes { get; set; }

    /// <summary>True when codes are really copied: both switches on. Computed, never written to the config file.</summary>
    [JsonIgnore]
    public bool CodesActive => CopyCodes && Notifications;

    /// <summary>
    /// Whether this system has a bridge: macOS, where Program.cs creates it. A fact about the system, not a setting: it is
    /// not read from the config file, so editing the file cannot make a Windows or Linux agent claim one.
    /// </summary>
    public static bool PlatformHasBridge => OperatingSystem.IsMacOS();
}

/// <summary>
/// Computer notifications: mirror system notifications from Linux apps on the panel (off by default).
/// Text is held in memory only and never logged; it is shown on paired phones only, and never persisted on them.
/// </summary>
public sealed class ComputerNotificationsConfig
{
    /// <summary>Enable forwarding Linux system notifications to the panel. Anything but true reads as off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// Allow-list of app names (exact, case-insensitive match), one per line, no wildcards. Empty by default, and while
    /// it is empty nothing is read. A hand-edited value that is not an array reads as empty, so the file still loads.
    /// </summary>
    [JsonConverter(typeof(AppListJsonConverter))]
    public List<string> Apps { get; set; } = [];

    /// <summary>Show only the title (app + summary), without the body text. Anything but true reads as off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool TitleOnly { get; set; } = false;

    /// <summary>The longest app name the allow-list keeps; a longer one is dropped rather than shortened, which would
    /// allow a different app.</summary>
    public const int MaxAppName = 100;
}

public sealed class PageConfig
{
    public AppearanceConfig? Appearance { get; set; }
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    [JsonConverter(typeof(IconJsonConverter))]
    public string Icon { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>True for a page that only opens from a key (<see cref="Shortcut.SubPage"/>): swipes, the page dots, the
    /// overview and rotation leave it out, and it is never the home page. Null or false: an ordinary page.</summary>
    public bool? SubPage { get; set; }
    /// <summary>Return home after this many idle seconds on this page; null = the display setting, 0 = stay.</summary>
    public int? IdleSec { get; set; }
    /// <summary>Widgets on a 12-column grid: 6 rows on a phone, more on a tablet (up to <see cref="Catalog.MaxRows"/>).</summary>
    public List<WidgetConfig>? Widgets { get; set; }
    /// <summary>A dimmed photo behind this page's widgets, from the Photo frame's source or the page's own picture; null = off.</summary>
    public PhotoBgConfig? PhotoBg { get; set; }
    /// <summary>
    /// True when the page has its own upright layout, arranged in Settings › Pages › Upright: held upright, each
    /// widget sits at its <see cref="WidgetConfig.Upright"/> place and one without a place is left out. Null or false:
    /// upright, the panel packs the landscape page into columns by itself.
    /// </summary>
    public bool? Upright { get; set; }

    /// <summary>Create the page from this template (templates.json) when it has no widgets yet.</summary>
    public string? Template { get; set; }
    /// <summary>Pre-0.6.2 fixed page type (home | ai | work | system | procs | deck); migrated to widgets on load.</summary>
    public string? Type { get; set; }
    /// <summary>Pre-0.6.2 page options; migrated to widget options on load.</summary>
    public Dictionary<string, JsonElement>? Options { get; set; }
}

/// <summary>
/// A dimmed photo behind one page's widgets: the Photo frame's pictures (Settings › General › Photo frame), changing
/// every minute, or one picture uploaded for this page only (<see cref="PagePictures"/>).
/// Only what the panel draws goes to the phone: whether it is on, which source and how dark; the folder stays on this computer.
/// </summary>
public sealed class PhotoBgConfig
{
    public const string PhotosSource = "photos";
    public const string ImageSource = "image";
    public const string CoverFit = "cover";
    public const string ContainFit = "contain";
    public const string TopPosition = "top";
    public const string CenterPosition = "center";
    public const string BottomPosition = "bottom";

    public bool Enabled { get; set; }
    /// <summary>How dark the photo is, 0–90 % (45 when unset), like the wallpaper's dim.</summary>
    public int Dim { get; set; } = 45;
    /// <summary>How much the photo is blurred, 0–20 px (none when unset), like the wallpaper's blur.</summary>
    public int Blur { get; set; }
    /// <summary>"photos" (the Photo frame's pictures, the default) or "image" (this page's own uploaded picture).</summary>
    public string Source { get; set; } = PhotosSource;
    /// <summary>"cover" (fill the page, cropping if needed; the default) or "contain" (show the whole picture over the page background).</summary>
    [JsonConverter(typeof(PhotoBgFitJsonConverter))]
    public string Fit { get; set; } = CoverFit;
    /// <summary>Where the photo sits: "top", "center" (the default) or "bottom". Applies to "cover" and to "contain" along the axis with spare room.</summary>
    [JsonConverter(typeof(PhotoBgPositionJsonConverter))]
    public string Position { get; set; } = CenterPosition;
    /// <summary>Which part of the page's own picture is shown: from its left (0) to its right edge (100), in percent of
    /// what doesn't fit on the page. The uploaded picture itself is never cut.</summary>
    [JsonConverter(typeof(CropPlaceJsonConverter))]
    public double CropX { get; set; } = 50;
    /// <summary>The same from the picture's top (0) to its bottom edge (100).</summary>
    [JsonConverter(typeof(CropPlaceJsonConverter))]
    public double CropY { get; set; } = 50;
    /// <summary>How far the page's own picture is zoomed in, 100–400 % (100: as large as it takes to fill the page).</summary>
    [JsonConverter(typeof(CropZoomJsonConverter))]
    public double CropZoom { get; set; } = 100;
}

public sealed class WidgetConfig
{
    public AppearanceConfig? Appearance { get; set; }
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; } = 1;
    public int H { get; set; } = 1;
    public Dictionary<string, JsonElement>? Options { get; set; }
    /// <summary>Its place on the page's own upright layout (<see cref="PageConfig.Upright"/>); null = left off it.</summary>
    public GridPlace? Upright { get; set; }
    /// <summary>Leave this widget off landscape while keeping its upright place and options.</summary>
    [JsonConverter(typeof(OptionalTrueJsonConverter))]
    public bool? LandscapeHidden { get; set; }

    public JsonElement? Opt(string key) => Options is not null && Options.TryGetValue(key, out var v) ? v : null;
    /// <summary>The texts in a list option; empty when it isn't a list.</summary>
    public List<string> Strings(string key) => Opt(key) is { ValueKind: JsonValueKind.Array } list
        ? [.. list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!)] : [];
    /// <summary>Whether a list option has anything in it, also when none of it is a text: the phone takes that for a choice too.</summary>
    public bool HasChoice(string key) => Opt(key) is { ValueKind: JsonValueKind.Array } list && list.GetArrayLength() > 0;
    public string? Str(string key) => Opt(key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    public int? Int(string key) => Opt(key) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var d) ? (int)d : null;
    public bool? Bool(string key) => Opt(key) is { } v ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;
    public void Set(string key, object? value) => (Options ??= [])[key] = JsonSerializer.SerializeToElement(value);
    public WidgetConfig Clone() => new() { Id = Id, Type = Type, X = X, Y = Y, W = W, H = H, Appearance = Appearance?.Clone(), Options = Options?.ToDictionary(kv => kv.Key, kv => kv.Value.Clone()), Upright = Upright?.Clone(), LandscapeHidden = LandscapeHidden };
}

/// <summary>A widget's cells on a grid: column, row, width and height.</summary>
public sealed class GridPlace
{
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; } = 1;
    public int H { get; set; } = 1;

    public GridPlace Clone() => new() { X = X, Y = Y, W = W, H = H };
}

/// <summary>
/// An automation rule: when something happens on the PC, do something on the panel. With <see cref="WhileActive"/>
/// the effect lasts only as long as the condition (the phone goes back to its page, a pushed value is removed).
/// </summary>
/// <summary>
/// One condition of a rule: a trigger (<see cref="When"/> with its <see cref="Match"/>, <see cref="Value"/>,
/// <see cref="Op"/> and <see cref="Arg"/>), or a group ("all" / "any") of <see cref="Conditions"/>. A rule is a condition
/// itself, so a rule without a group reads exactly as before.
/// </summary>
public class RuleCondition
{
    // the order the settings file has always had, with a rule's own fields around its condition's
    /// <summary>A trigger (see <see cref="RuleConfig.Triggers"/>), or "all" / "any" for a group of <see cref="Conditions"/>.</summary>
    [JsonPropertyOrder(4)]
    public string When { get; set; } = "session-waiting";
    /// <summary>App / process names ("zoom|Teams"), a time window ("22:00-07:00") or a push key, depending on <see cref="When"/>.</summary>
    [JsonPropertyOrder(5)]
    public string? Match { get; set; }
    /// <summary>CPU percent, idle minutes, or the minutes before a calendar event starts.</summary>
    [JsonPropertyOrder(6)]
    public double? Value { get; set; }
    /// <summary>
    /// Push trigger: compare the value instead of "is on" (&gt;, &gt;=, &lt;, &lt;=, =, !=) with <see cref="Arg"/>, or
    /// "stale": the value has not been updated for <see cref="Arg"/> seconds (or is not there at all).
    /// </summary>
    [JsonPropertyOrder(22)]
    public string? Op { get; set; }
    [JsonPropertyOrder(23)]
    public string? Arg { get; set; }
    /// <summary>
    /// Push trigger with &gt;, &gt;=, &lt; or &lt;=: once the value has crossed <see cref="Arg"/>, the condition holds until
    /// it crosses back over this one (above 35, released below 32). Null releases at <see cref="Arg"/>.
    /// </summary>
    [JsonPropertyOrder(24)]
    public string? ReleaseArg { get; set; }
    /// <summary>The condition holds while its trigger or group does not.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    [JsonPropertyOrder(25)]
    public bool Not { get; set; }
    /// <summary>For "all" / "any": the conditions of the group.</summary>
    [JsonPropertyOrder(26)]
    public List<RuleCondition>? Conditions { get; set; }

    /// <summary>"all" or "any".</summary>
    [JsonIgnore]
    public bool IsGroup => When is "all" or "any";

    /// <summary>The triggers of this condition: itself, or every trigger inside its groups.</summary>
    public IEnumerable<RuleCondition> Leaves()
    {
        if (!IsGroup) { yield return this; yield break; }
        foreach (var c in Conditions ?? [])
            if (c is not null)
                foreach (var leaf in c.Leaves()) yield return leaf;
    }

    public bool HasDiscordEvent() => Leaves().Any(c => c.When is "discord-joined" or "discord-left");

    /// <summary>Whether any trigger of this condition is <paramref name="trigger"/>, nested ones included.</summary>
    public bool Uses(string trigger) => Leaves().Any(l => l.When == trigger);

    /// <summary>Groups inside groups, the rule's own group counting as the first.</summary>
    public const int MaxDepth = 3;
    /// <summary>Conditions in one rule, groups included.</summary>
    public const int MaxConditions = 20;
    public static readonly string[] Groups = ["all", "any"];
}

public sealed class RuleConfig : RuleCondition
{
    [JsonPropertyOrder(1)]
    public string Id { get; set; } = "";
    [JsonPropertyOrder(2)]
    public string Name { get; set; } = "";
    [JsonPropertyOrder(3)]
    public bool Enabled { get; set; } = true;
    /// <summary>goto, notify, push, shortcut or night (the phone shows its night screen while the rule is active).</summary>
    [JsonPropertyOrder(7)]
    public string Then { get; set; } = "goto";
    [JsonPropertyOrder(8)]
    public string? Page { get; set; }
    [JsonPropertyOrder(9)]
    public string? Text { get; set; }
    [JsonPropertyOrder(10)]
    public string? Level { get; set; }
    [JsonPropertyOrder(11)]
    public string? Key { get; set; }
    [JsonPropertyOrder(12)]
    public string? PushValue { get; set; }
    [JsonPropertyOrder(13)]
    public bool WhileActive { get; set; } = true;
    /// <summary>Shortcut id for the "shortcut" action.</summary>
    [JsonPropertyOrder(14)]
    public string? Shortcut { get; set; }

    /// <summary>0-9; a page switch of a higher rule wins and is not replaced by a lower one while it lasts.</summary>
    [JsonPropertyOrder(15)]
    public int Priority { get; set; } = 5;
    /// <summary>The condition has to hold this many seconds before the rule acts (0 = at once; the CPU rule defaults to 15).</summary>
    [JsonPropertyOrder(16)]
    public int ForSec { get; set; }
    /// <summary>The rule stays active this many seconds after its condition ends (0 = the usual 4 s release).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    [JsonPropertyOrder(17)]
    public int HoldSec { get; set; }
    /// <summary>After acting, the rule waits this many minutes before it may act again.</summary>
    [JsonPropertyOrder(18)]
    public int CooldownMin { get; set; }
    /// <summary>Only on these days ("mon,tue,wed,thu,fri"); null = every day.</summary>
    [JsonPropertyOrder(19)]
    public string? Days { get; set; }
    /// <summary>Only in this time window ("09:00-18:00"); null = all day.</summary>
    [JsonPropertyOrder(20)]
    public string? During { get; set; }
    /// <summary>Seconds the phone counts down before switching pages; null = the phone's setting, 0 = at once.</summary>
    [JsonPropertyOrder(21)]
    public int? CountdownSec { get; set; }
    /// <summary>Notify action: chime even when <see cref="DisplayConfig.NotifySound"/> is off; false follows that option.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    [JsonPropertyOrder(27)]
    public bool Sound { get; set; }
    /// <summary>Night action: also turns the screen of the phone chosen in "Phone to use" off, over USB (<see cref="RuleScreenOff"/>).</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    [JsonPropertyOrder(28)]
    public bool ScreenOff { get; set; }
    /// <summary>"Run on" (#1800): the device ids (X-PhoneBox-Device) the page switch, the notification or the night screen is
    /// for; null = every phone. The other actions happen on the computer and have no list.</summary>
    [JsonConverter(typeof(FolderJsonConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyOrder(29)]
    public List<string>? Phones { get; set; }

    /// <summary>Whether the phone that sent <paramref name="deviceId"/> takes part in this rule.</summary>
    internal bool RunsOn(string? deviceId) =>
        Phones is null || (!string.IsNullOrEmpty(deviceId) && Phones.Contains(deviceId, StringComparer.Ordinal));
    /// <summary>Why the rule was turned off when the file was read (a file edited by hand), for the log; never saved.</summary>
    [JsonIgnore]
    public string? LoadProblem { get; set; }

    public static readonly string[] Triggers = ["session-waiting", "session-busy", "session-ended", "media-playing", "media-title", "process-running", "app-in-front", "title-in-front", "url-in-front", "mic-in-use", "camera-in-use", "obs-live", "calendar-event", "calendar-soon",
        "cpu-above", "cpu-temp-above", "phone-battery-temp-above", "phone-battery-below", "phone-battery-above", "idle", "time", "push", "quota-above", "quota-below", "quota-error", "quota-stale", "review-requested", "ci-failed", "battery-low", "ping-high", "website-down", "trello-due", "mail-unread", "mail-from", "always", "discord-joined", "discord-left"];
    public static readonly string[] Actions = ["goto", "notify", "push", "shortcut", "night"];
    /// <summary>The actions that happen on a phone, so they can run on chosen ones.</summary>
    public static readonly string[] PhoneActions = ["goto", "notify", "night"];
}

/// <summary>Charge guard: keep the phone's battery between Min and Max by switching its power supply.</summary>
public sealed class ChargeConfig
{
    public bool Enabled { get; set; }
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Reminders { get; set; }
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool ReminderAutoDismiss { get; set; }
    public int Min { get; set; } = 50;
    public int Max { get; set; } = 80;
    /// <summary>"ha" (a Home Assistant switch entity) or "shortcuts" (one shortcut for power on, one for off).</summary>
    public string Method { get; set; } = "ha";
    public string? Entity { get; set; }
    public string? OnShortcut { get; set; }
    public string? OffShortcut { get; set; }
}

/// <summary>
/// The phone mic (see PhoneMic.cs): scrcpy-server 5.0.1 on the phone sends raw PCM over adb, played into a render
/// endpoint picked by name (a virtual cable, so apps pick its other end as their microphone).
/// </summary>
public sealed class PhoneMicConfig
{
    public bool Enabled { get; set; }
    /// <summary>scrcpy audio source: "mic-camcorder" (loud, no echo cancelling) works while an assistant holds "mic";
    /// "mic-voice-communication" is the call filter of Settings.</summary>
    public string Source { get; set; } = "mic-camcorder";
    /// <summary>The first active playback device whose name contains this (Windows; on Linux the agent makes its own microphone).</summary>
    public string Endpoint { get; set; } = "CABLE Input";
    /// <summary>Audio kept buffered before playing (ms); more piles up only to <see cref="MaxBufferMs"/>.</summary>
    public int LatencyMs { get; set; } = 50;
    public int MaxBufferMs { get; set; } = 150;
    /// <summary>Linear gain (1 = as captured).</summary>
    public double Gain { get; set; } = 1;
    /// <summary>scrcpy-server 5.0.1 (empty: "scrcpy-server" next to the agent or next to the config file).</summary>
    public string? ServerPath { get; set; }
    /// <summary>Starts muted (the phone's Control Deck button toggles it while the agent runs).</summary>
    public bool StartMuted { get; set; }
    /// <summary>
    /// Records from the Bluetooth headset connected to the phone: while the mic is on and not muted, the PhoneBox app
    /// holds the headset's call link, and a source that cannot reach it is replaced (see <see cref="ScrcpyAudio.EffectiveSource"/>).
    /// A malformed value reads as off: the default converter would reject the whole file and keep the previous settings.
    /// </summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Bluetooth { get; set; }
}

public sealed class ObsConfig
{
    public bool Enabled { get; set; }
    /// <summary>The address an empty one stands for (ConfigStore.Normalize puts it back).</summary>
    internal const string DefaultUrl = "ws://127.0.0.1:4455";
    public string Url { get; set; } = DefaultUrl;
    public string? Password { get; set; }
}

public sealed class DiscordConfig
{
    public bool Enabled { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    /// <summary>
    /// Allow mute, deafen, leave and join through <c>/api/discord/{action}</c> without a Discord widget: for shortcuts,
    /// scripts and custom widgets. Off by default; then only a Discord widget with its <c>control</c> option on, on an
    /// enabled page, allows them.
    /// </summary>
    public bool AllowControl { get; set; }
    /// <summary>
    /// Screen share from the phone (off by default). Asks Discord for rpc.screenshare.read / .write, so Discord asks to
    /// approve PhoneBox again; lists the apps with a window (names only) while the share view is open on the phone.
    /// </summary>
    public bool ScreenShare { get; set; }
    /// <summary>
    /// The Discord widget's chat (read-only) and new-message dots: asks Discord for the <c>messages.read</c> scope (one
    /// more approval in Discord) and sends message text to the phone. Off by default. Message text stays in the agent's
    /// memory only, for as long as the connection to Discord lasts.
    /// </summary>
    public bool Chat { get; set; }
}

public sealed class SteamConfig
{
    public bool Enabled { get; set; }
    public string? SteamId { get; set; }
    public string? ApiKey { get; set; }
}

public sealed class SlackConfig
{
    public bool Enabled { get; set; }
    /// <summary>A user token (xoxp-) from the user's own Slack app. Settings may write it but never read it.</summary>
    public string? Token { get; set; }

    /// <summary>The settings page's copy: "tokenSet" instead of the token, as for the MQTT password.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["slack"] is not System.Text.Json.Nodes.JsonObject slack) return;
        var set = slack["token"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var t) && t.Length > 0;
        slack.Remove("token");
        slack["tokenSet"] = set;
    }

    /// <summary>A save without a token (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepToken(AgentConfig? proposed, SlackConfig stored)
    {
        if (proposed?.Slack is not { Token: null } slack || stored.Token is null) return false;
        slack.Token = stored.Token;
        return true;
    }
}

public sealed class OllamaConfig
{
    /// <summary>
    /// An Ollama API key (ollama.com/settings/keys) for the Ollama quota card. Settings may write it but never read it.
    /// Empty: the agent uses the OLLAMA_API_KEY environment variable instead.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>The settings page's copy: "apiKeySet" instead of the key, as for the Slack token.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["ollama"] is not System.Text.Json.Nodes.JsonObject ollama) return;
        var set = ollama["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        ollama.Remove("apiKey");
        ollama["apiKeySet"] = set;
    }

    /// <summary>A save without a key (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepApiKey(AgentConfig? proposed, OllamaConfig stored)
    {
        if (proposed?.Ollama is not { ApiKey: null } ollama || stored.ApiKey is null) return false;
        ollama.ApiKey = stored.ApiKey;
        return true;
    }
}

/// <summary>
/// The local Basalt inference engine (the OpenAI-compatible server behind basalt-hub): where it listens, the API
/// key its /v1 endpoints require and how often the widget's data is polled. Nothing is polled while the address
/// is empty. The API key is write-only, like the Ollama one.
/// </summary>
public sealed class BasaltConfig
{
    /// <summary>The server address, e.g. <c>http://127.0.0.1:8080</c> (empty = off).</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string Url { get; set; } = "";
    /// <summary>The engine's API key. Settings may write it but never read it.</summary>
    public string? ApiKey { get; set; }
    /// <summary>How often the server is polled, in seconds (10 to 3600).</summary>
    [JsonConverter(typeof(BasaltRefreshJsonConverter))]
    public int RefreshSeconds { get; set; } = DefaultRefreshSeconds;

    internal const int DefaultRefreshSeconds = 30;

    /// <summary>The settings page's copy: "apiKeySet" instead of the key, as for the Ollama key.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["basalt"] is not System.Text.Json.Nodes.JsonObject basalt) return;
        var set = basalt["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        basalt.Remove("apiKey");
        basalt["apiKeySet"] = set;
    }

    /// <summary>A save without a key (the page never had it) keeps the stored one, but only for the address it
    /// was saved for: a save that moves the address without knowing the key cannot have it sent somewhere else
    /// (the rule every address-bound secret follows, see <see cref="SettingsSecrets.Keep"/>). "" clears it. The
    /// proposed address is normalized first: the save runs before the config's own normalization, and the stored
    /// one is already in its normalized form ("localhost:8080" and "http://localhost:8080" are the same place).</summary>
    internal static bool KeepApiKey(AgentConfig? proposed, BasaltConfig stored)
    {
        if (proposed?.Basalt is not { ApiKey: null } basalt || stored.ApiKey is null) return false;
        if (ConfigStore.NormalizeBasaltUrl(basalt.Url) != stored.Url) return false;
        basalt.ApiKey = stored.ApiKey;
        return true;
    }
}

public sealed class ZaiConfig
{
    /// <summary>
    /// A Z.ai API key for the Z.ai quota card. Settings may write it but never read it.
    /// Empty: the agent uses the ZAI_API_KEY environment variable instead.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>The settings page's copy: "apiKeySet" instead of the key, as for the Ollama key.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["zai"] is not System.Text.Json.Nodes.JsonObject zai) return;
        var set = zai["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        zai.Remove("apiKey");
        zai["apiKeySet"] = set;
    }

    /// <summary>A save without a key (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepApiKey(AgentConfig? proposed, ZaiConfig stored)
    {
        if (proposed?.Zai is not { ApiKey: null } zai || stored.ApiKey is null) return false;
        zai.ApiKey = stored.ApiKey;
        return true;
    }
}

public sealed class MiniMaxConfig
{
    /// <summary>
    /// A MiniMax Token Plan key (a subscription key, not a pay-as-you-go API key) for the MiniMax quota card. Settings
    /// may write it but never read it. Empty: the agent uses the MINIMAX_API_KEY environment variable instead (or
    /// MINIMAX_CN_API_KEY for the China site).
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>The settings page's copy: "apiKeySet" instead of the key, as for the Ollama key.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["minimax"] is not System.Text.Json.Nodes.JsonObject minimax) return;
        var set = minimax["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        minimax.Remove("apiKey");
        minimax["apiKeySet"] = set;
    }

    /// <summary>A save without a key (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepApiKey(AgentConfig? proposed, MiniMaxConfig stored)
    {
        if (proposed?.MiniMax is not { ApiKey: null } minimax || stored.ApiKey is null) return false;
        minimax.ApiKey = stored.ApiKey;
        return true;
    }
}

/// <summary>
/// An OpenCode Go API key for the OpenCode Go quota card. The key is write-only: Settings may write it, but never read
/// it back. Empty: the agent uses the OPENCODE_GO_API_KEY environment variable instead.
/// </summary>
public sealed class OpenCodeGoConfig
{
    /// <summary>The API key of the OpenCode Go plan.</summary>
    public string? ApiKey { get; set; }

    /// <summary>The settings page's copy: "apiKeySet" instead of the key, as for the other keys.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["opencodeGo"] is not System.Text.Json.Nodes.JsonObject opencodeGo) return;
        var set = opencodeGo["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        opencodeGo.Remove("apiKey");
        opencodeGo["apiKeySet"] = set;
    }

    /// <summary>A save without a key (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepApiKey(AgentConfig? proposed, OpenCodeGoConfig stored)
    {
        if (proposed?.OpenCodeGo is not { ApiKey: null } opencodeGo || stored.ApiKey is null) return false;
        opencodeGo.ApiKey = stored.ApiKey;
        return true;
    }
}

/// <summary>
/// Kimi for Coding: the Kimi Code API key is write-only and stays on this computer (KIMI_CODE_API_KEY is used without
/// one). The quota is read from api.kimi.com, the documented host of the Kimi Code usage endpoint.
/// </summary>
public sealed class KimiConfig
{
    public string? ApiKey { get; set; }

    /// <summary>The settings page's copy: "apiKeySet" instead of the key, as for the other keys.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["kimi"] is not System.Text.Json.Nodes.JsonObject kimi) return;
        var set = kimi["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        kimi.Remove("apiKey");
        kimi["apiKeySet"] = set;
    }

    /// <summary>A save without a key (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepApiKey(AgentConfig? proposed, KimiConfig stored)
    {
        if (proposed?.Kimi is not { ApiKey: null } kimi || stored.ApiKey is null) return false;
        kimi.ApiKey = stored.ApiKey;
        return true;
    }
}

/// <summary>
/// StepFun Step Plan: the API key is write-only and stays on this computer (STEP_API_KEY is used without one). The quota
/// is read from api.stepfun.com, the documented host of the Step Plan usage endpoint.
/// </summary>
public sealed class StepFunConfig
{
    public string? ApiKey { get; set; }

    /// <summary>The settings page's copy: "apiKeySet" instead of the key, as for the other keys.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["stepfun"] is not System.Text.Json.Nodes.JsonObject stepfun) return;
        var set = stepfun["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        stepfun.Remove("apiKey");
        stepfun["apiKeySet"] = set;
    }

    /// <summary>A save without a key (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepApiKey(AgentConfig? proposed, StepFunConfig stored)
    {
        if (proposed?.StepFun is not { ApiKey: null } stepfun || stored.ApiKey is null) return false;
        stepfun.ApiKey = stored.ApiKey;
        return true;
    }
}

/// <summary>
/// NaN Builders: the API key is write-only and stays on this computer (NAN_API_KEY is used without one). The quota is
/// read from api.nan.builders, the documented host of the usage endpoint.
/// </summary>
public sealed class NanConfig
{
    public string? ApiKey { get; set; }

    /// <summary>The settings page's copy: "apiKeySet" instead of the key, as for the other keys.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["nan"] is not System.Text.Json.Nodes.JsonObject nan) return;
        var set = nan["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        nan.Remove("apiKey");
        nan["apiKeySet"] = set;
    }

    /// <summary>A save without a key (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepApiKey(AgentConfig? proposed, NanConfig stored)
    {
        if (proposed?.Nan is not { ApiKey: null } nan || stored.ApiKey is null) return false;
        nan.ApiKey = stored.ApiKey;
        return true;
    }
}

/// <summary>
/// Another account of an AI quota provider: a label for the card and either the account's API key (for the plans read
/// with a key) or the folder/file of its sign-in (for Cline and Command Code). A key is write-only, like the provider's
/// own key: Settings may write it, but never read it back.
/// </summary>
public sealed class QuotaAccount
{
    /// <summary>The providers that can have more than one account.</summary>
    public static readonly string[] Providers = ["zai", "ollama", "minimax", "opencodego", "kimi", "stepfun", "nan", "cline", "commandcode"];

    /// <summary>The providers whose account holds a folder or file of its sign-in instead of an API key.</summary>
    public static readonly string[] PathProviders = ["cline", "commandcode"];

    /// <summary>How each provider is called on a card.</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zai"] = "Z.ai",
        ["ollama"] = "Ollama",
        ["minimax"] = "MiniMax",
        ["opencodego"] = "OpenCode Go",
        ["kimi"] = "Kimi",
        ["stepfun"] = "StepFun",
        ["nan"] = "NaN Builders",
        ["cline"] = "Cline",
        ["commandcode"] = "Command Code",
    };

    /// <summary>Longest label kept: it is part of the card id (zai@work) that the widgets are set to.</summary>
    public const int MaxLabel = 20;

    /// <summary>The provider this account belongs to: one of <see cref="Providers"/>.</summary>
    public string Provider { get; set; } = "";

    /// <summary>The label on the card: "Z.ai · work".</summary>
    public string Label { get; set; } = "";

    /// <summary>
    /// The account's own id. It stays with the account when the label changes, so the key stays with it too.
    /// </summary>
    public string Id { get; set; } = "";

    /// <summary>The API key of this account (for the providers that are read with a key).</summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// The Cline data folder or providers.json, or the Command Code app-state.json or its folder, for an account of
    /// one of <see cref="PathProviders"/>.
    /// </summary>
    public string Path { get; set; } = "";

    /// <summary>How the provider is called on a card.</summary>
    public static string NameOf(string provider) => Names.TryGetValue(provider, out var known) ? known : provider;

    /// <summary>The account's own identity: the provider and the label, so that a saved key stays with its account.</summary>
    public string Key() => Provider + "@" + Label;
}

/// <summary>The other accounts of the plans that are read with a key or a folder.</summary>
public sealed class QuotaAccountsConfig
{
    /// <summary>How many accounts are kept: a few plans, few enough to read quickly.</summary>
    public const int MaxAccounts = 10;

    /// <summary>The settings page's copy: "apiKeySet" instead of the key of every account.</summary>
    internal static void Redact(System.Text.Json.Nodes.JsonObject config)
    {
        if (config["quotaAccounts"] is not System.Text.Json.Nodes.JsonArray accounts) return;
        foreach (var account in accounts.OfType<System.Text.Json.Nodes.JsonObject>())
        {
            var set = account["apiKey"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
            account.Remove("apiKey");
            account["apiKeySet"] = set;
        }
    }

    /// <summary>
    /// A save that leaves an account's key out keeps the stored one: the settings page never had it (the key is
    /// write-only), so a save without it means "unchanged" and not "removed".
    /// </summary>
    internal static bool KeepApiKeys(AgentConfig? proposed, AgentConfig stored)
    {
        if (proposed?.QuotaAccounts is not { } accounts || stored.QuotaAccounts is not { } current) return false;
        var kept = false;
        var used = new HashSet<QuotaAccount>(); // a stored account gives its key to one row only
        var saved = current.OfType<QuotaAccount>().ToList();
        foreach (var account in accounts.OfType<QuotaAccount>())
        {
            if (QuotaAccount.PathProviders.Contains(account.Provider, StringComparer.OrdinalIgnoreCase)) continue; // a folder/file account has no key
            if (account.ApiKey is not null) continue; // the page sent a key: that one is used
            // the account's own id first, but only within its provider: a row changed from Z.ai to Ollama must not carry
            // the Z.ai key along (it would be sent to ollama.com); a label the user changed keeps the key
            var hasId = !string.IsNullOrEmpty(account.Id);
            var match = hasId ? saved.FirstOrDefault(c => !used.Contains(c) && !string.IsNullOrEmpty(c.Id)
                && string.Equals(c.Provider, account.Provider, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.Id, account.Id, StringComparison.OrdinalIgnoreCase)) : null;
            // the label is only a fallback for a row that has no id: a row with an id that did not match is a new row
            // and must not take the key of another account, which may be renamed in the same save
            if (match is null && !hasId)
                match = saved.FirstOrDefault(c => !used.Contains(c) && string.Equals(c.Provider, account.Provider, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(c.Label, account.Label, StringComparison.OrdinalIgnoreCase));
            if (match?.ApiKey is null) continue;
            used.Add(match);
            account.ApiKey = match.ApiKey;
            kept = true;
        }
        return kept;
    }
}

public sealed class HomeAssistantConfig
{
    public string? Url { get; set; }
    public string? Token { get; set; }
}

public sealed class PhoneConfig
{
    /// <summary>The id the phone sends (X-PhoneBox-Device).</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Page ids this phone shows, in the usual order; empty or null = all pages.</summary>
    public List<string>? Pages { get; set; }
    /// <summary>The page this device returns to (idle return, home button); null = the global home page.</summary>
    public string? HomePage { get; set; }
    /// <summary>Per-device override for <see cref="DisplayConfig.IdleDimMin"/> (0–1440, 0 = never); null = follow the global setting.</summary>
    public int? IdleDimMin { get; set; }
    /// <summary>Per-device override for <see cref="DisplayConfig.PixelShift"/>; null = follow the global setting.</summary>
    public bool? PixelShift { get; set; }
}

public sealed class FeedSource
{
    /// <summary>The row's own id: a save that leaves the address out (a plain settings read) keeps the stored one by it.</summary>
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string Category { get; set; } = "";
}

public sealed class CalendarSource
{
    /// <summary>The row's own id: a save that leaves the address out (a plain settings read) keeps the stored one by it.</summary>
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Color { get; set; }
}

public sealed class Shortcut
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    [JsonConverter(typeof(IconJsonConverter))]
    public string Icon { get; set; } = "";
    public string Color { get; set; } = "#6b7280";
    /// <summary>How big the icon (emoji or picture) is on the phone's key: empty = default, "m", "l" or "max" (fills the key).</summary>
    [JsonConverter(typeof(IconSizeJsonConverter))]
    public string? IconSize { get; set; }
    public static readonly string[] IconSizes = ["m", "l", "max"];
    /// <summary>How the phone draws an emoji icon: empty = as a plain glyph, "tile" = a white glyph on a rounded tile in the key's colour.</summary>
    [JsonConverter(typeof(IconSizeJsonConverter))]
    public string? IconStyle { get; set; }
    public static readonly string[] IconStyles = ["tile"];
    /// <summary>A program, address or file; or builtin:lock / monitor-off / mute / keys / text / macro, or the phone
    /// mic command (builtin:phone-mic, see PhoneDevices).</summary>
    public string Cmd { get; set; } = "";
    /// <summary>Program arguments; the key combination for builtin:keys ("ctrl+shift+m"); the text for builtin:text.</summary>
    public string? Args { get; set; }
    public string? Cwd { get; set; }
    /// <summary>builtin:macro steps, one per entry: "keys:ctrl+c", "text:hello", "wait:300", "shortcut:other-id".</summary>
    public List<string>? Steps { get; set; }
    /// <summary>An on / off key: the phone shows its state.</summary>
    public bool Toggle { get; set; }
    /// <summary>
    /// Where a toggle's state comes from: a pushed value (truthy = on), or "key=value" (on while the key holds that value).
    /// Empty: the agent remembers the last tap.
    /// </summary>
    public string? StateKey { get; set; }
    /// <summary>For toggles: the command (and arguments) that switch it off; empty = the same as switching on.</summary>
    public string? OffCmd { get; set; }
    public string? OffArgs { get; set; }
    /// <summary>Id of another shortcut that a long press on this key runs instead (the phone only says "held"; the id is looked up here).</summary>
    public string? LongPress { get; set; }
    /// <summary>Id of the page this key opens on the phone: a tap runs the key and opens the page, a long press only opens
    /// the page (so it takes the place of <see cref="LongPress"/>). The phone switches by itself; no other phone does.</summary>
    public string? SubPage { get; set; }
    /// <summary>With <see cref="SubPage"/>: only a long press opens the page, and a tap just runs the key.</summary>
    public bool SubPageHold { get; set; }
    /// <summary>Ids of the keys this key holds as a folder: a tap opens them in a window on the phone, and the key itself runs
    /// nothing. Null = not a folder; an empty list is a folder with nothing in it. A key has a folder or a
    /// <see cref="SubPage"/>, never both, and a folder holds no folder.</summary>
    [JsonConverter(typeof(FolderJsonConverter))]
    public List<string>? Folder { get; set; }
    /// <summary>With <see cref="Folder"/>: the window stays open after a key in it was tapped.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool FolderKeepOpen { get; set; }
    public const int MaxFolder = 60;
    /// <summary>builtin:cycle: ids of the shortcuts to run one after another, a tap each; the key shows the one that ran last.</summary>
    public List<string>? Cycle { get; set; }
    public const int MaxCycle = 20;
    /// <summary>
    /// The number a Custom HTML page (<c>phonebox.run(id, value)</c>) or a script (<c>POST /api/run/{id}?value=</c>) may
    /// send with a run, and its range. Only for keys that start a program or open an address; null = no value accepted.
    /// </summary>
    public ShortcutValue? Value { get; set; }
}

/// <summary>The range a shortcut's value must be in: from <see cref="Min"/> to <see cref="Max"/>, in steps of <see cref="Step"/> from Min.</summary>
public sealed class ShortcutValue
{
    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public double Step { get; set; } = 1;

    // bounds that keep every value exact as a decimal and short as text: within ±1e12, at most 6 decimals
    internal const double Limit = 1e12, MinStep = 1e-6;
    internal const int Decimals = 6;
}

/// <summary>Reads/writes config.json; external edits are picked up on the next request.</summary>
public sealed partial class ConfigStore(string path)
{
    /// <summary>Pages a fresh install (or an empty page list) starts with.</summary>
    public static readonly string[] DefaultPages = ["home", "ai", "work", "system", "procs", "deck"];

    public static readonly TimeSpan DefaultStatInterval = TimeSpan.FromMilliseconds(500);

    public static readonly JsonSerializerOptions ReadOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static readonly JsonSerializerOptions WriteOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep emoji and non-ASCII text readable
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Puts back each write-only secret the settings page leaves out of a save: the MQTT password, the Slack token, the
    /// Ollama and Jellyfin API keys, the Kodi password, the Klipper and OctoPrint printers' API keys, the Bambu Lab printers' access codes, the TrueNAS servers' API keys, the Trello key and token the mail accounts' passwords, the Gitea access token, the Jira token and the Linear API key. Every check runs on its own; true when any
    /// put one back, so the body is written again from <paramref name="proposed"/>.
    /// </summary>
    internal static bool KeepWriteOnly(AgentConfig? proposed, AgentConfig current)
    {
        var kept = MqttConfig.KeepPassword(proposed, current.Mqtt);
        kept |= SlackConfig.KeepToken(proposed, current.Slack);
        kept |= OllamaConfig.KeepApiKey(proposed, current.Ollama);
        kept |= BasaltConfig.KeepApiKey(proposed, current.Basalt);
        kept |= ZaiConfig.KeepApiKey(proposed, current.Zai);
        kept |= MiniMaxConfig.KeepApiKey(proposed, current.MiniMax);
        kept |= OpenCodeGoConfig.KeepApiKey(proposed, current.OpenCodeGo);
        kept |= KimiConfig.KeepApiKey(proposed, current.Kimi);
        kept |= StepFunConfig.KeepApiKey(proposed, current.StepFun);
        kept |= NanConfig.KeepApiKey(proposed, current.Nan);
        kept |= QuotaAccountsConfig.KeepApiKeys(proposed, current);
        kept |= KlipperConfig.KeepApiKeys(proposed, current.Klipper);
        kept |= BambuConfig.KeepAccessCodes(proposed, current.Bambu);
        kept |= OctoPrintConfig.KeepApiKeys(proposed, current.OctoPrint);
        kept |= TrueNasConfig.KeepApiKeys(proposed, current.TrueNas);
        kept |= TrelloConfig.KeepSecrets(proposed, current.Trello);
        kept |= GiteaConfig.KeepSecrets(proposed, current.Gitea);
        kept |= JiraConfig.KeepSecrets(proposed, current.Jira);
        kept |= LinearConfig.KeepSecrets(proposed, current.Linear);
        kept |= MailConfig.KeepPasswords(proposed, current.Mail);
        kept |= JellyfinConfig.KeepApiKey(proposed, current.Jellyfin);
        kept |= KodiConfig.KeepPassword(proposed, current.Kodi);
        return kept;
    }

    private readonly Lock _lock = new();
    // GitHub polling must check the selection and start or publish before a settings save can change it.
    internal Lock GitHubSelectionLock => _lock;

    private readonly TimeSpan _statInterval;
    private readonly TimeProvider _timeProvider = TimeProvider.System;
    private AgentConfig _config = Normalize(new AgentConfig());
    private DateTime _stamp = DateTime.MinValue;
    private DateTime _seen = DateTime.MinValue; // write time of the file as last looked at, readable or not
    // the values of the wrong type the last load left out (ConfigLoad), and whether a write has kept that file yet
    private IReadOnlyList<IgnoredValue> _ignored = [];
    private bool _ignoredKept;
    private (string? Setting, int? Line) _unreadable; // why the file could not be read, the last time it could not
    private CacheSnapshot? _snapshot;

    private sealed record CacheSnapshot(AgentConfig Config, long Version, long CheckedAtTimestamp);

    /// <summary>Raised under the store's lock each time a save or a reload replaces the settings; handlers must not block.</summary>
    internal event Action<AgentConfig>? Replaced;

    public ConfigStore(string path, TimeSpan statInterval) : this(path, statInterval, TimeProvider.System) { }

    public ConfigStore(string path, TimeSpan statInterval, TimeProvider timeProvider) : this(path)
    {
        _statInterval = statInterval;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public string Path => path;

    public string DataDir => System.IO.Path.GetDirectoryName(
    System.IO.Path.GetFullPath(path))!;

    /// <summary>Version stamp (file write time) so the phone can notice changes.</summary>
    public long Version => GetLive().Version;

    /// <summary>Current settings and their matching file-time version, read together without the short stat cache.</summary>
    public (AgentConfig Config, long Version) GetLive()
    {
        lock (_lock)
        {
            RefreshLocked();
            return (_config, _seen.Ticks);
        }
    }

    /// <summary>
    /// <see cref="Version"/> for a JSON reply. File-time ticks (~6.4e17) are beyond what a JavaScript number holds
    /// exactly (2^53), so as a JSON number the page gets it rounded, sends that back in X-Config-Version, and its next
    /// save is refused as a conflict. As text it comes back exactly.
    /// </summary>
    public string VersionText => Version.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// <see cref="Version"/> from the short stat cache that <see cref="Get()"/> uses: at most the stat interval old, without
    /// a stat of the file on every call. For the phone's state frame (#1620), which only has to notice a change; a save's
    /// conflict check keeps using the live <see cref="Version"/>.
    /// </summary>
    public long CachedVersion
    {
        get
        {
            if (CachedSnapshot() is { } cached) return cached.Version;
            lock (_lock)
            {
                if (CachedSnapshot() is { } lockedCached) return lockedCached.Version;
                RefreshLocked();
                return _seen.Ticks;
            }
        }
    }

    public AgentConfig Get() => Get(force: false);

    private AgentConfig Get(bool force)
    {
        if (!force && Cached() is { } cached) return cached;
        lock (_lock)
        {
            if (!force && Cached() is { } lockedCached) return lockedCached;
            RefreshLocked();
            return _config;
        }
    }

    private AgentConfig? Cached() => CachedSnapshot()?.Config;

    private CacheSnapshot? CachedSnapshot()
    {
        if (_statInterval <= TimeSpan.Zero || Volatile.Read(ref _snapshot) is not { } snapshot) return null;
        var elapsed = _timeProvider.GetElapsedTime(snapshot.CheckedAtTimestamp);
        return elapsed >= TimeSpan.Zero && elapsed < _statInterval ? snapshot : null;
    }

    private void RefreshLocked()
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            _seen = stamp;
            if (stamp != _stamp)
            {
                var (loaded, ignored) = ConfigLoad.Read(File.ReadAllText(path));
                _config = Normalize(loaded);
                _stamp = stamp;
                _ignored = ignored;
                _ignoredKept = false;
                if (ignored.Count > 0)
                    Console.Error.WriteLine($"config ({path}): {ignored.Count} value(s) of the wrong type left out, so their settings keep the default: "
                        + string.Join(", ", ignored.Select(i => i.Path + (i.Line is { } line ? $" (line {line})" : "")))
                        + $". The file as it is now is kept as {UnreadableCopy} before it is next saved.");
                if (_config.TranslationsDropped > 0)
                    Console.Error.WriteLine($"config ({path}): {_config.TranslationsDropped} translation correction(s) left out: they break the rules of Settings › System › Translations");
                Replaced?.Invoke(_config);
            }
            PublishSnapshotLocked();
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _snapshot, null);
            _unreadable = ex is ConfigUnreadableException u ? (u.Setting, u.Line) : (null, null);
            Console.Error.WriteLine($"could not read config ({path}): {ex.Message}");
        }
    }

    private void PublishSnapshotLocked()
    {
        if (_statInterval > TimeSpan.Zero)
            Volatile.Write(ref _snapshot, new CacheSnapshot(_config, _seen.Ticks, _timeProvider.GetTimestamp()));
    }

    /// <summary>
    /// Under the lock, after <see cref="RefreshLocked"/>: the settings file is there but could not be read, for example a
    /// hand edit with a value of the wrong type. The settings in memory are then older ones, or the defaults, and writing
    /// them would lose everything in the file. A missing file has nothing to lose.
    /// </summary>
    private bool UnreadableLocked() => _stamp != _seen && File.Exists(path);

    /// <summary>
    /// Whether the settings file is there but could not be read. What the agent writes on its own then waits until it can be;
    /// only a save of the whole settings page replaces it (see <see cref="UnreadableCopy"/>).
    /// </summary>
    internal bool Unreadable { get { lock (_lock) { RefreshLocked(); return UnreadableLocked(); } } }

    /// <summary>Where a save puts a settings file it could not read, or could read only in part (values of the wrong type
    /// left out, <see cref="ConfigLoad"/>), before it writes a new one: config.json.bak is replaced by the save after it,
    /// this copy only by the next such file.</summary>
    internal string UnreadableCopy => path + ".unreadable";

    /// <summary>The values of the wrong type the settings file has now, left out when it was read; empty for most files.</summary>
    internal IReadOnlyList<IgnoredValue> Ignored { get { lock (_lock) { RefreshLocked(); return UnreadableLocked() ? [] : _ignored; } } }

    /// <summary>Null when the settings file can be read; otherwise the setting that stopped it, if it was one, and its line.</summary>
    internal (string? Setting, int? Line)? WhyUnreadable { get { lock (_lock) { RefreshLocked(); return UnreadableLocked() ? _unreadable : null; } } }

    /// <summary>
    /// Under the lock, before a write: a file that was read without some of its values is copied to
    /// <see cref="UnreadableCopy"/> first, once, as the user left it. Null when the write may go on; otherwise why not.
    /// </summary>
    private string? KeepIgnoredLocked()
    {
        if (_ignored.Count == 0 || _ignoredKept || !File.Exists(path)) return null;
        var partial = UnreadableCopy + ".tmp"; // a copy that fails halfway must not cost an earlier one
        try { AppPaths.CopyPrivate(path, partial); File.Move(partial, UnreadableCopy, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(partial); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return "Some values in the settings file have the wrong type, and no copy of the file could be made, so nothing was saved: " + ex.Message;
        }
        _ignoredKept = true;
        Console.Error.WriteLine($"config ({path}): kept as {UnreadableCopy} before saving, with the {_ignored.Count} value(s) of the wrong type it has");
        return null;
    }

    /// <summary>Save refused: the file changed after the caller loaded it (<see cref="Save"/> with an expected version).</summary>
    public const string Conflict = "The settings were changed in another tab or window after this one loaded them. Reload the page to see them; the changes made here were not saved.";

    /// <summary>True when <paramref name="header"/> (X-Config-Version) names a version other than the current one.
    /// Missing or unparseable is not a conflict: scripts and other callers that never send it still go through.</summary>
    public bool VersionConflict(string? header) => long.TryParse(header, out var expected) && expected != Version;

    /// <summary>
    /// Advances <see cref="Version"/> without touching the saved settings: for a write that bypasses <see cref="Save"/>
    /// (a shortcut icon upload or removal), so another tab's own optimistic-concurrency check still notices it.
    /// </summary>
    public void Touch()
    {
        lock (_lock)
        {
            try
            {
                var before = File.GetLastWriteTimeUtc(path);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                Advance(before);
            }
            catch { }
            finally { Volatile.Write(ref _snapshot, null); }
        }
    }

    /// <summary>
    /// Makes sure a write moved <see cref="Version"/> on. It is the file's write time, which Windows keeps in coarse steps
    /// (often 1-16 ms): two writes in one step would leave the same version, and a caller holding the version from before
    /// the first would not see the second as a conflict. Call under <c>_lock</c>, right after the write.
    /// </summary>
    private void Advance(DateTime before)
    {
        if (File.GetLastWriteTimeUtc(path) <= before) File.SetLastWriteTimeUtc(path, before.AddTicks(1));
    }

    /// <summary>
    /// Validates and saves the settings. Returns an error message, or null on success. With
    /// <paramref name="expectedVersion"/> (the <see cref="Version"/> the caller loaded), a save over a newer file is
    /// refused with <see cref="Conflict"/> instead of silently undoing the newer change.
    /// </summary>
    public string? Save(string json, long? expectedVersion = null) => Save(json, expectedVersion, out _);

    /// <summary>
    /// Changes the plugin approvals (and nothing else) under the settings lock: <paramref name="change"/> gets a copy of
    /// the current ones and returns the new ones, or null to write nothing. Returns an error message or null.
    /// </summary>
    public string? UpdatePlugins(Func<Dictionary<string, PluginApproval>, Dictionary<string, PluginApproval>?> change)
    {
        lock (_lock)
        {
            RefreshLocked();
            var before = _seen.Ticks;
            // a newer file that could not be read is never overwritten with the settings read before it
            if (UnreadableLocked()) { _pluginScope.Value?.Fail(); return "The settings file could not be read; the plugin change was not saved."; }
            var copy = _config.Plugins.ToDictionary(x => x.Key, x => x.Value.Clone(), StringComparer.Ordinal);
            if (change(copy) is not { } next) { _pluginScope.Value?.Note(before, before); return null; }
            if (KeepIgnoredLocked() is { } notKept) { _pluginScope.Value?.Fail(); return notKept; }
            // only the approvals change: the rest is written back as it was read, without the settings page's checks,
            // so a setting those checks would refuse (a hand-edited shortcut) cannot block switching a plugin off
            var cfg = JsonSerializer.Deserialize<AgentConfig>(JsonSerializer.Serialize(_config, WriteOpts), ReadOpts)!;
            cfg.Plugins = next;
            try { var after = WriteLocked(cfg); _pluginScope.Value?.Note(before, after); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _pluginScope.Value?.Fail(); return "The settings could not be written: " + ex.Message; }
            return null;
        }
    }

    /// <summary>
    /// Switches Display › Sound when a notification arrives (and nothing else) under the settings lock: on, off, or the
    /// other one for null. A value it already has writes nothing. Returns an error message or null.
    /// </summary>
    public string? SetNotifySound(bool? on) =>
        SetSwitch(on, NotifySoundSwitch);

    /// <summary>Switches Phone mic on or off (#1780), as <see cref="SetNotifySound"/> does for its setting.</summary>
    public string? SetPhoneMic(bool? on) =>
        SetSwitch(on, PhoneMicSwitch);

    /// <summary>One saved setting that a key can switch without the settings page.</summary>
    private sealed record KeySwitch(string What, Func<AgentConfig, bool> Read, Action<AgentConfig, bool> Write);
    private static readonly KeySwitch NotifySoundSwitch = new("the notification sound", c => c.Display.NotifySound, (c, v) => c.Display.NotifySound = v);
    private static readonly KeySwitch PhoneMicSwitch = new("the phone mic", c => c.PhoneMic.Enabled, (c, v) => c.PhoneMic.Enabled = v);

    /// <summary>The last switches written, oldest first: the version each started from and made, and the value before it.</summary>
    private readonly List<(long Before, long After, KeySwitch Switch, bool Was)> _switched = [];
    private const int MaxSwitched = 200;

    /// <summary>
    /// When nothing but such keys wrote the settings between <paramref name="version"/> (what a settings page loaded) and
    /// <paramref name="live"/>: what brings the page's settings up to date, so its save does not have to be refused (#2570).
    /// A switch the page left as it was takes the value it has now; one the page changed stays as the page has it. Null
    /// when anything else wrote the file, which is a conflict.
    /// </summary>
    internal Action<AgentConfig>? SwitchesBetween(long version, long live)
    {
        lock (_lock)
        {
            var loaded = new Dictionary<KeySwitch, bool>();
            var at = version;
            foreach (var w in _switched)
            {
                if (w.Before != at) continue;
                loaded.TryAdd(w.Switch, w.Was);
                at = w.After;
                if (at == live) break;
            }
            if (loaded.Count == 0 || at != live || _seen.Ticks != live) return null;
            var now = loaded.Keys.ToDictionary(s => s, s => s.Read(_config));
            return page =>
            {
                foreach (var (s, was) in loaded)
                    if (s.Read(page) == was) s.Write(page, now[s]);
            };
        }
    }

    private string? SetSwitch(bool? on, KeySwitch it)
    {
        var (what, read, write) = it;
        lock (_lock)
        {
            RefreshLocked();
            if (UnreadableLocked()) return $"The settings file could not be read; {what} was not changed.";
            var next = on ?? !read(_config);
            if (next == read(_config)) return null;
            if (KeepIgnoredLocked() is { } notKept) return notKept;
            // like the plugin approvals: the rest is written back as it was read, without the settings page's checks
            var cfg = JsonSerializer.Deserialize<AgentConfig>(JsonSerializer.Serialize(_config, WriteOpts), ReadOpts)!;
            write(cfg, next);
            var before = _seen.Ticks;
            try
            {
                _switched.Add((before, WriteLocked(cfg), it, !next));
                if (_switched.Count > MaxSwitched) _switched.RemoveAt(0);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "The settings could not be written: " + ex.Message; }
            return null;
        }
    }

    private readonly AsyncLocal<PluginVersionScope?> _pluginScope = new();

    /// <summary>
    /// Records, for the plugin changes made on this thread until it is disposed, the settings version each
    /// <see cref="UpdatePlugins"/> saw under the settings lock before it wrote, and the one its write produced (a change
    /// that wrote nothing records the same version twice). So the pair is exactly what the plugin change did, and a
    /// Settings save that slipped in around it cannot be taken for part of it.
    /// </summary>
    public PluginVersionScope TrackPluginVersions()
    {
        var scope = new PluginVersionScope(this);
        _pluginScope.Value = scope;
        return scope;
    }

    public sealed class PluginVersionScope(ConfigStore owner) : IDisposable
    {
        private long? _first, _last;
        private bool _broken;

        internal void Note(long before, long after)
        {
            // a second update that did not start where the first one ended has another save between them
            if (_first is null) _first = before;
            else if (_last != before) _broken = true;
            _last = after;
        }

        internal void Fail() => _broken = true;

        /// <summary>The version the plugin change started from and the one it ended at, as text; null when nothing was
        /// recorded, an update failed, or a save by someone else came between two of its updates.</summary>
        public (string Before, string After)? Versions => _broken || _first is null || _last is null ? null
            : (_first.Value.ToString(CultureInfo.InvariantCulture), _last.Value.ToString(CultureInfo.InvariantCulture));

        public void Dispose() { if (ReferenceEquals(owner._pluginScope.Value, this)) owner._pluginScope.Value = null; }
    }

    /// <summary>
    /// Same as <see cref="Save(string, long?)"/>, and reports the version it wrote while it still holds the lock. With
    /// <paramref name="replaceUnreadable"/> (the settings page only) a file that could not be read is kept as
    /// <see cref="UnreadableCopy"/> and replaced. Every other save, such as a note edited on a phone, is refused then: it
    /// would turn the older settings or the defaults in memory into the saved ones.
    /// </summary>
    public string? Save(string json, long? expectedVersion, out long savedVersion, bool replaceUnreadable = false)
    {
        savedVersion = 0;
        AgentConfig cfg;
        try { cfg = JsonSerializer.Deserialize<AgentConfig>(json, ReadOpts) ?? throw new JsonException("empty"); }
        catch (JsonException ex) { return "Invalid JSON: " + ex.Message; }

        // before Normalize, which would quietly drop what the editor got wrong
        if (cfg.CodexBar?.ActiveHours is { } activeHours && activeHours.Problem() is { } scheduleProblem)
            return scheduleProblem;
        foreach (var r in cfg.Rules ?? [])
            if (r is not null && (RuleConfig.Triggers.Contains(r.When) || RuleCondition.Groups.Contains(r.When)) && RuleProblem(r) is { } ruleProblem)
                return ruleProblem;
        // two rows whose labels differ only in case are the same account: Normalize would drop the later one and its key
        if (DuplicateQuotaLabel(cfg.QuotaAccounts) is { } duplicate)
            return $"The other accounts have two rows for {QuotaAccount.NameOf((duplicate.Provider ?? "").Trim())} labelled '{duplicate.Label}': give one of them another label";
        var onDisk = Get(force: true);
        var staleIds = onDisk.Shortcuts.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        cfg = Normalize(cfg, staleIds);
        foreach (var s in cfg.Shortcuts)
        {
            if (string.IsNullOrWhiteSpace(s.Cmd) && s.SubPage is null && s.Folder is null) return $"Shortcut '{s.Label}' has no command";
            if (s.Cmd == "builtin:wake" && WakeOnLan.ParseArgs(s.Args, out _, out _) is { } wakeError) return $"Shortcut '{s.Label}': {wakeError}";
            // a macro that was already saved this way stays: it says so when it runs, and must not block every other change
            if (MacroFlow.Problem(s, cfg) is { } macroError && !(onDisk.Shortcuts.FirstOrDefault(o => o.Id == s.Id) is { } old
                && (old.Steps ?? []).SequenceEqual(s.Steps ?? []) && MacroFlow.Problem(old, onDisk) is not null)) return $"Shortcut '{s.Label}': {macroError}";
            // A toggle with separate off arguments can reuse its main command.
            var offCmd = s.OffCmd ?? (s.Toggle && s.OffArgs is not null ? s.Cmd : null);
            if (offCmd == "builtin:wake" && WakeOnLan.ParseArgs(s.OffArgs, out _, out _) is { } offWakeError) return $"Shortcut '{s.Label}' (off action): {offWakeError}";
        }
        // battery care switches the phone's charging: a key that acts on the computer (itself, or through a macro or a
        // cycle) would act on it every time the guard switches, so a newly chosen one is refused here (#2289). A key
        // already saved that way stays allowed: the guard refuses to run it, and refusing the save would block a note on
        // the phone, a new key or an unrelated setting for that same user.
        if (cfg.Charge.Enabled && cfg.Charge.Method == "shortcuts")
        {
            var savedShortcuts = onDisk.Charge.Enabled && onDisk.Charge.Method == "shortcuts";
            foreach (var (id, action, savedId) in new[] { (cfg.Charge.OnShortcut, "power on", onDisk.Charge.OnShortcut), (cfg.Charge.OffShortcut, "power off", onDisk.Charge.OffShortcut) })
                if (ChargeGuard.ActsOnComputer(cfg, id) is { } wrong && !(savedShortcuts && id == savedId && ChargeGuard.ActsOnComputer(onDisk, savedId) is not null))
                {
                    // a caller whose snapshot someone else replaced meanwhile (a repaired battery care, say) gets the
                    // conflict, not a repair message for settings it never saw
                    if (expectedVersion is { } expected && File.GetLastWriteTimeUtc(path).Ticks != expected) return Conflict;
                    return $"Battery care's {action} shortcut '{wrong.Label}' acts on this computer and can't switch the phone's power; choose another shortcut";
                }
        }
        if (cfg.Console.Profiles.Count > AppConsole.MaxProfiles) return $"The app console has more than {AppConsole.MaxProfiles} apps";
        foreach (var p in cfg.Console.Profiles)
            if (AppConsole.Validate(p) is { } consoleError) return consoleError;
        if (cfg.Cameras.Sources.Count > CameraFeeds.MaxCameras) return $"There are more than {CameraFeeds.MaxCameras} cameras";
        foreach (var cam in cfg.Cameras.Sources)
            if (cam.Kind == CameraFeeds.RtspKind && !CameraFeeds.ValidUrl(cam.Url))
                return $"Camera '{(cam.Name.Length > 0 ? cam.Name : "(no name)")}': the address must start with rtsp:// or rtsps://";
        if (cfg.Cameras.Extensions.Count > CameraFeeds.MaxExtensions) return $"There are more than {CameraFeeds.MaxExtensions} browser extensions";
        foreach (var ext in cfg.Cameras.Extensions)
            if (CameraFeeds.ExtensionOrigin(ext) != ext)
                return $"Browser extension '{ext}': an extension ID is 32 letters from a to p, as chrome://extensions shows it";
        if (cfg.Weather.Lat is < -90 or > 90 || cfg.Weather.Lon is < -180 or > 180) return "Invalid weather location";
        if (!HhMm().IsMatch(cfg.Night.Start ?? "") || !HhMm().IsMatch(cfg.Night.End ?? "")) return "Night mode times must be in HH:MM format";

        lock (_lock)
        {
            var before = File.GetLastWriteTimeUtc(path);
            if (expectedVersion is { } expected && before.Ticks != expected) return Conflict;
            // the plugin approvals come only from UpdatePlugins: any other save (the settings page, a script's PUT, a
            // phone-side edit) keeps the stored ones, whatever its body says
            RefreshLocked();
            if (UnreadableLocked())
            {
                if (!replaceUnreadable) return "The settings file could not be read, so the change was not saved. Open the settings on the computer.";
                // a file without this list counts as one from before it existed, and its known phones would be trusted at the next start
                cfg.TrustedUsbSerials ??= [];
                // the settings page must be able to save again after a hand edit broke the file, but not at the price of what is in it
                var partial = UnreadableCopy + ".tmp"; // a copy that fails halfway must not cost an earlier one
                try { AppPaths.CopyPrivate(path, partial); File.Move(partial, UnreadableCopy, overwrite: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    try { File.Delete(partial); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    return "The settings file could not be read, and no copy of it could be made, so nothing was saved: " + ex.Message;
                }
                Console.Error.WriteLine($"config ({path}): could not be read, so it was kept as {UnreadableCopy} before saving");
            }
            else if (KeepIgnoredLocked() is { } notKept) return notKept;
            cfg.Plugins = _config.Plugins;
            savedVersion = WriteLocked(cfg);
        }
        return null;
    }

    /// <summary>The first account whose provider and label, ignoring case, another row already has; null when all differ.</summary>
    private static QuotaAccount? DuplicateQuotaLabel(QuotaAccount[]? accounts)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in (accounts ?? []).OfType<QuotaAccount>())
        {
            var label = (a.Label ?? "").Trim();
            if (label.Length == 0) continue; // a blank label is given a name of its own in Normalize
            if (!seen.Add((a.Provider ?? "").Trim() + "@" + label)) return a;
        }
        return null;
    }

    /// <summary>Writes <paramref name="cfg"/> as the settings file (under the lock) and returns its version.</summary>
    private long WriteLocked(AgentConfig cfg)
    {
        var before = File.GetLastWriteTimeUtc(path);
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var tmp = path + ".tmp";
        // owner-only on macOS/Linux: the file holds the Wi-Fi, webhook and Home Assistant keys
        AppPaths.WriteAllTextPrivate(tmp, JsonSerializer.Serialize(cfg, WriteOpts));
        if (File.Exists(path)) AppPaths.CopyPrivate(path, path + ".bak");
        File.Move(tmp, path, overwrite: true);
        Advance(before);
        _config = cfg;
        _stamp = _seen = File.GetLastWriteTimeUtc(path);
        _ignored = []; // what this write wrote is the whole of it
        _ignoredKept = false;
        PublishSnapshotLocked();
        Replaced?.Invoke(cfg);
        return _seen.Ticks;
    }

    /// <summary>Fills in defaults: builds pages from templates, migrates old pages, generates unique ids.</summary>
    internal static AgentConfig Normalize(AgentConfig c, IReadOnlySet<string>? staleIds = null)
    {
        c.MediaArtworkOrigin = NormalizeMediaArtworkOrigin(c.MediaArtworkOrigin);
        c.MediaApps = PhoneBox.Agent.MediaApps.Normalize(c.MediaApps);
        if (!AgentEndpoint.Valid(c.Port)) c.Port = AgentEndpoint.DefaultPort;
        if (c.LibreHardwareMonitorPort is < 1 or > 65535)
            c.LibreHardwareMonitorPort = AgentConfig.DefaultLibreHardwareMonitorPort;
        c.Weather ??= new();
        c.Weather.Unit = WeatherUnitJsonConverter.Normalize(c.Weather.Unit);
        c.Weather.Model = WeatherModelJsonConverter.Normalize(c.Weather.Model);
        c.CodexBar ??= new();
        c.Plugins ??= new(StringComparer.Ordinal);
        // The same ids as the checkboxes in settings.html (cb_claude, cb_codex, cb_antigravity, cb_grok, cb_ollama, cb_vibe,
        // cb_opencode, cb_opencodego, cb_zai, cb_minimax, cb_kimi, cb_stepfun, cb_nan, cb_commandcode, cb_cline, cb_kiro, cb_copilot, cb_kilo).
        // OpenCode's and Kilo's quotas come from CodexBar (codexbar usage --provider opencode / kilo) (#1295, #1964).
        c.CodexBar.Providers = (c.CodexBar.Providers ?? []).Where(p => p is "claude" or "codex" or "antigravity" or "grok" or "ollama" or "vibe" or "opencode" or "opencodego" or "zai" or "minimax" or "kimi" or "stepfun" or "nan" or "commandcode" or "cline" or "kiro" or "copilot" or "kilo").Distinct().ToArray();
        c.CodexBar.PageSize = Math.Clamp(c.CodexBar.PageSize, 0, 6);
        c.CodexBar.RotateInterval = Math.Clamp(c.CodexBar.RotateInterval, 2, 300);
        c.CodexBar.CliIntervalMinutes = Math.Clamp(c.CodexBar.CliIntervalMinutes, 3, 60);
        c.CodexBar.ActiveHours = ActiveHoursConfig.Normalize(c.CodexBar.ActiveHours);
        // the same rules as claude.extraCredentialDirs, and never ~/.codex itself: it is read already
        var defaultCodex = ClaudeCredentialDir.KeyOf(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));
        c.CodexBar.ExtraCodexHomes = (c.CodexBar.ExtraCodexHomes ?? [])
            .OfType<ClaudeCredentialDir>()
            .Select(d => new ClaudeCredentialDir { Label = d.Label?.Trim() ?? "", Dir = d.Dir?.Trim() ?? "" })
            .Select(d => (d, key: d.Label.Length is > 0 and <= ClaudeCredentialDir.MaxLabel && System.IO.Path.IsPathFullyQualified(d.FullPath()) ? d.TryKey() : null))
            .Where(x => x.key is not null && x.key != defaultCodex)
            .DistinctBy(x => x.key).Select(x => x.d).DistinctBy(d => d.Label, StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
        c.Night ??= new();
        c.Controls ??= new();
        c.Controls.Actions ??= [];
        // kept at any length: a wrong id must fail as unavailable, never turn into "" (the default output)
        c.Controls.ListenDevice = (c.Controls.ListenDevice ?? "").Trim();
        c.Controls.HiddenOutputs = (c.Controls.HiddenOutputs ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Take(256).ToList();
        c.Controls.Profiles ??= [];
        c.Controls.Actions = c.Controls.Actions.Where(a => a is not null && !string.IsNullOrWhiteSpace(a.Id)).DistinctBy(a => a.Id).Take(512).ToList();
        foreach (var action in c.Controls.Actions) { action.Target ??= ""; action.Kind ??= "shortcut"; action.Label ??= action.Id; }
        c.Controls.Profiles = c.Controls.Profiles.Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id)).DistinctBy(p => p.Id).Take(128).ToList();
        foreach (var profile in c.Controls.Profiles) { profile.Levels = (profile.Levels ?? []).Where(l => l is not null).Take(512).ToList(); profile.Defaults ??= []; profile.Actions = (profile.Actions ?? []).Where(a => !string.IsNullOrEmpty(a)).Take(64).ToList(); profile.Label ??= profile.Id; }
        c.Controls.PlexUrl = PlexControl.NormalizeUrl(c.Controls.PlexUrl);
        c.Controls.PlexPlayerUrl = PlexControl.NormalizeUrl(c.Controls.PlexPlayerUrl) ?? PlexControl.DefaultPlayerUrl;
        // a control character (a stray newline from a paste) can't be part of a token, and would break the request header
        c.Controls.PlexToken = new string((c.Controls.PlexToken ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim() is { Length: > 0 } plexToken
            ? Cap(plexToken, 256) : null;
        c.IgnoredDeviceSerials = (c.IgnoredDeviceSerials ?? []).Select(s => s?.Trim())
            .OfType<string>().Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        // null stays null: it says the file predates the list (UsbTrust.Migrate)
        if (c.TrustedUsbSerials is { } trusted)
            c.TrustedUsbSerials = trusted.Select(s => s?.Trim()).Where(UsbTrust.IsValidSerial).Cast<string>()
                .Distinct(StringComparer.Ordinal).TakeLast(UsbTrust.MaxTrusted).ToList();
        c.BlockedPhoneIds =(c.BlockedPhoneIds ?? []).Select(s => s?.Trim())
            .Where(PhoneRegistry.IsValidId).Cast<string>().Distinct(StringComparer.Ordinal).Take(AgentConfig.MaxBlockedPhones).ToList();
        c.Stocks = (c.Stocks ?? []).Select(StockService.NormalizeCode).OfType<string>()
            .Distinct(StringComparer.Ordinal).Take(20).ToList();
        c.WorkBuddy ??= new();
        // Normalize quickReplies: trim texts, drop empty and overlong ones (a cut text would not be the
        // answer the user saved), deduplicate, cap at six; a null list reads as empty
        c.WorkBuddy.QuickReplies = (c.WorkBuddy.QuickReplies ?? [])
            .Select(r => (r ?? "").Trim())
            .Where(r => r.Length is > 0 and <= WorkBuddyElicitation.MaxLabel)
            .Distinct(StringComparer.Ordinal)
            .Take(WorkBuddyElicitation.MaxOptions)
            .ToList();
        c.WorkBuddy.TimeoutSec = Math.Clamp(c.WorkBuddy.TimeoutSec, 10, 3600);
        c.Dsh ??= new();
        c.Dsh.TimeoutSec = Math.Clamp(c.Dsh.TimeoutSec, 10, 3600);
        c.Dsh.Home = string.IsNullOrWhiteSpace(c.Dsh.Home) ? null : c.Dsh.Home.Trim();
        c.Display ??= new();
        c.Display.Appearance?.Normalize();
        if (c.Display.Appearance is { } globalAppearance) globalAppearance.ArtTint = null; // the global level is display.artTint
        c.Display.CustomFontWeights = c.Display.CustomFontWeights?.Normalized();
        c.Display.WidgetFill = Math.Clamp(c.Display.WidgetFill, 0, 100);
        c.Display.ApprovalTextSize = c.Display.ApprovalTextSize is < 100 or > 200 ? 100 : ApprovalTextSizeJsonConverter.Step(c.Display.ApprovalTextSize);
        c.Display.ToastTextSize = c.Display.ToastTextSize is < 100 or > 200 ? 100 : ApprovalTextSizeJsonConverter.Step(c.Display.ToastTextSize);
        c.Display.ToastSize = c.Display.ToastSize is < 100 or > 200 ? 100 : ApprovalTextSizeJsonConverter.Step(c.Display.ToastSize);
        c.Display.ToastBackground = c.Display.ToastBackground is { } background && HexColor().IsMatch(background) ? background.ToLowerInvariant() : "";
        c.Display.ToastTextColor = c.Display.ToastTextColor is { } textColor && HexColor().IsMatch(textColor) ? textColor.ToLowerInvariant() : "";
        c.Display.Theme = c.Display.Theme is "amoled" or "midnight" or "warm" or "graphite" or "white" or "instrument" or "terminal" or "neumorphism" or "depth" or "umber" or "slate" or "paper" or "system" ? c.Display.Theme : "default";
        c.Display.FontStyle = c.Display.FontStyle is "rounded" or "serif" or "mono" ? c.Display.FontStyle : "system";
        c.Display.Hour12 = Hour12JsonConverter.Normalize(c.Display.Hour12);
        c.Display.ArtTint = ArtTintJsonConverter.Normalize(c.Display.ArtTint);
        c.Display.WeekStart = c.Display.WeekStart is "auto" or "sunday" ? c.Display.WeekStart : "monday";
        c.Display.SensorTemperatureUnit = c.Display.SensorTemperatureUnit is "celsius" or "fahrenheit" ? c.Display.SensorTemperatureUnit : "weather";
        c.Display.NetworkSpeedUnit = c.Display.NetworkSpeedUnit is "bits" ? "bits" : "bytes";
        c.Display.PageBar = c.Display.PageBar is "dots" or "auto" or "bar" or "hidden" ? c.Display.PageBar : "dots";
        c.Display.PageBarSide = c.Display.PageBarSide is "bottom" or "left" or "right" ? c.Display.PageBarSide : "bottom";
        c.Display.PageAnimation = c.Display.PageAnimation is "fade" or "zoom" ? c.Display.PageAnimation : "slide";
        c.Display.PageSwipe = c.Display.PageSwipe is "off" or "short" or "long" ? c.Display.PageSwipe : "normal";
        c.Display.ControlsSide = c.Display.ControlsSide is "left" or "right" ? c.Display.ControlsSide : "none";
        c.Display.IdleReturnSec = Math.Clamp(c.Display.IdleReturnSec, 0, 3600);
        c.Display.IdleDimMin = Math.Clamp(c.Display.IdleDimMin, 0, 1440);
        c.Display.Wallpaper ??= new();
        c.Display.Wallpaper.Dim = Math.Clamp(c.Display.Wallpaper.Dim, 0, 90);
        c.Display.Wallpaper.Blur = Math.Clamp(c.Display.Wallpaper.Blur, 0, 20);
        c.Display.Wallpaper.CropX = Math.Clamp(c.Display.Wallpaper.CropX, 0, 100);
        c.Display.Wallpaper.CropY = Math.Clamp(c.Display.Wallpaper.CropY, 0, 100);
        c.Display.Wallpaper.CropZoom = Math.Clamp(c.Display.Wallpaper.CropZoom, 100, 400);
        c.Display.UnreachableNightDelayMin = Math.Clamp(c.Display.UnreachableNightDelayMin, 1, 30);
        // a language the panel does not have falls back to following the phone / browser. Matched case-insensitively
        // so "PT-br" still resolves, but stored in its canonical casing: i18n.js looks pt-BR up by exact code.
        var lang = (c.Display.Language ?? "").Trim();
        c.Display.Language = DisplayConfig.Languages.FirstOrDefault(l => l.Equals(lang, StringComparison.OrdinalIgnoreCase)) ?? "auto";
        c.Display.SwitchCountdownSec = Math.Clamp(c.Display.SwitchCountdownSec, 0, 30);
        c.Display.TouchGraceSec = Math.Clamp(c.Display.TouchGraceSec, 0, 600);
        c.Display.MinDwellSec = Math.Clamp(c.Display.MinDwellSec, 0, 600);
        c.Display.HoldMaxMin = Math.Clamp(c.Display.HoldMaxMin, 0, 1440);
        c.Display.RotationSec = Math.Clamp(c.Display.RotationSec, 5, 3600);
        c.Display.FinishToastSec = FinishToastSecJsonConverter.Snap(c.Display.FinishToastSec);
        c.Display.FinishStyle = c.Display.FinishStyle is "card" ? "card" : "banner";
        c.Display.FinishVibrationPattern = c.Display.FinishVibrationPattern is "single" or "long" ? c.Display.FinishVibrationPattern : "default";
        c.Display.FinishVibrationStrength = c.Display.FinishVibrationStrength is "soft" or "medium" or "strong" ? c.Display.FinishVibrationStrength : "default";
        c.Display.FinishSoundVolume = Math.Clamp(c.Display.FinishSoundVolume, 10, 100);
        c.Display.FinishTone = SoundTone.Snap(c.Display.FinishTone, SoundTone.Rising);
        c.Display.ApprovalTone = SoundTone.Snap(c.Display.ApprovalTone, SoundTone.Beeps);
        c.Display.NotifyTone = SoundTone.Snap(c.Display.NotifyTone, SoundTone.Beeps);
        c.Display.NotifyWith = c.Display.NotifyWith?.Trim().ToLowerInvariant() is "show" or "vibrate" ? c.Display.NotifyWith.Trim().ToLowerInvariant() : "both";
        c.Display.Standby = c.Display.Standby?.Trim().ToLowerInvariant() switch { "power" => "power", "data" => "data", _ => "off" };
        c.Display.StandbyGraceSec = Math.Clamp(c.Display.StandbyGraceSec, 3, 600);
        c.Lan ??= new();
        c.WifiAdb ??= new();
        c.Usb ??= new();
        c.WindowsSession ??= new();
        c.Updates ??= new();
        c.Ping ??= new();
        c.Ping.Host = c.Ping.Host?.Trim() ?? "";
        if (c.Ping.Host.Length > 253 || c.Ping.Host.Any(ch => ch <= ' ' || ch > '~')) c.Ping.Host = PingMonitor.DefaultHost;
        c.Claude ??= new();
        c.Copilot ??= new();
        c.GitHub ??= new();
        if (c.GitHub.Hosts is { } hosts)
        {
            var normalized = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in hosts)
                if (GitHubHosts.TryNormalizeHost(raw, out var host) && seen.Add(host)) normalized.Add(host);
            c.GitHub.Hosts = normalized;
        }
        c.Claude.TimeoutSec = Math.Clamp(c.Claude.TimeoutSec, 10, 3600);
        // only absolute folders (or ~/…), each once however it is spelled, and never ~/.claude itself: it is read already
        var defaultClaude = ClaudeCredentialDir.KeyOf(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"));
        c.Claude.ExtraCredentialDirs = (c.Claude.ExtraCredentialDirs ?? [])
            .OfType<ClaudeCredentialDir>()
            .Select(d => new ClaudeCredentialDir { Label = d.Label?.Trim() ?? "", Dir = d.Dir?.Trim() ?? "", NoQuota = d.NoQuota })
            .Select(d => (d, key: d.Label.Length is > 0 and <= ClaudeCredentialDir.MaxLabel && System.IO.Path.IsPathFullyQualified(d.FullPath()) ? d.TryKey() : null))
            .Where(x => x.key is not null && x.key != defaultClaude)
            // one row per folder: the first row's label and folder stay, and a No quota card ticked on any of them counts
            .GroupBy(x => x.key)
            .Select(g => new ClaudeCredentialDir { Label = g.First().d.Label, Dir = g.First().d.Dir, NoQuota = g.Any(x => x.d.NoQuota) })
            .DistinctBy(d => d.Label, StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
        // the other accounts of the quota providers: a known provider, a label and a key or path, each account once
        var quotaAccounts = (c.QuotaAccounts ?? [])
            .OfType<QuotaAccount>()
            .Select(a => new QuotaAccount
            {
                Provider = (a.Provider ?? "").Trim().ToLowerInvariant(),
                Label = (a.Label ?? "").Trim(),
                Id = (a.Id ?? "").Trim(),
                ApiKey = string.IsNullOrWhiteSpace(a.ApiKey) ? null : a.ApiKey.Trim(),
                Path = (a.Path ?? "").Trim(),
            })
            .Where(a => QuotaAccount.Providers.Contains(a.Provider))
            .ToList();
        // a folder/file account holds no key, and a key account holds no path
        foreach (var account in quotaAccounts)
        {
            if (QuotaAccount.PathProviders.Contains(account.Provider)) account.ApiKey = null;
            else account.Path = "";
        }
        // an account without a label is named after its provider, so that its card says what it is
        foreach (var provider in quotaAccounts.Select(a => a.Provider).Distinct())
        {
            var group = quotaAccounts.Where(a => a.Provider == provider).ToList();
            for (var i = 0; i < group.Count; i++)
            {
                var account = group[i];
                if (account.Label.Length == 0) account.Label = $"{QuotaAccount.NameOf(provider)} {i + 2}";
                else if (account.Label.Length > QuotaAccount.MaxLabel) account.Label = account.Label[..QuotaAccount.MaxLabel];
            }
        }
        c.QuotaAccounts = quotaAccounts
            .DistinctBy(a => a.Key(), StringComparer.OrdinalIgnoreCase)
            .Take(QuotaAccountsConfig.MaxAccounts)
            .ToArray();
        // an account that has no id yet gets one, and an id two hand-edited rows share is replaced: an id stays with
        // the account when its label changes, and a key is never restored onto another row by a shared id
        var quotaAccountIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var account in c.QuotaAccounts)
        {
            if (account.Id.Length > 32) account.Id = account.Id[..32];
            if (account.Id.Length > 0 && quotaAccountIds.Add(account.Id)) continue;
            do { account.Id = Guid.NewGuid().ToString("N")[..12]; } while (!quotaAccountIds.Add(account.Id));
        }
        c.Cursor ??= new();
        c.Batteries ??= new();
        c.Pi ??= new();
        c.GentleShell ??= new();
        c.Antigravity ??= new();
        c.Vibe ??= new(); // a hand-edited "vibe": null must not break the Vibe monitors
        c.Zcode ??= new(); // a hand-edited "zcode": null must not break the session monitor
        c.MiniMaxCode ??= new(); // a hand-edited "minimaxCode": null must not break the session monitor
        c.Hermes ??= new(); // a hand-edited "hermes": null must not break the sessions read
        c.Cline ??= new(); // a hand-edited "cline": null must not break the Cline sessions
        c.Kiro ??= new(); // a hand-edited "kiro": null must not break the Kiro sessions
        c.OpenCode ??= new();
        c.CommandCode ??= new(); // a hand-edited "commandCode": null must not break the session monitor
        c.Bridge ??= new(); // a hand-edited "bridge": null must not break /api/config or the clipboard poll
        c.ComputerNotifications ??= new();
        // Normalize computerNotifications: trim app names, drop empty and overlong ones (shortening one would allow a
        // different app), deduplicate (case-insensitive), cap list at 200; a null list reads as empty
        c.ComputerNotifications.Apps = (c.ComputerNotifications.Apps ?? [])
            .Select(a => (a ?? "").Trim())
            .Where(a => a.Length is > 0 and <= ComputerNotificationsConfig.MaxAppName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(200)
            .ToList();
        c.LlamaSwap ??= new();
        c.LlamaSwap.Url = NormalizeLlamaSwapUrl(c.LlamaSwap.Url);
        c.LlamaSwap.RefreshSeconds = Math.Clamp(c.LlamaSwap.RefreshSeconds, 10, 3600);
        c.Basalt ??= new();
        c.Basalt.Url = NormalizeBasaltUrl(c.Basalt.Url);
        c.Basalt.RefreshSeconds = Math.Clamp(c.Basalt.RefreshSeconds, 10, 3600);
        c.Basalt.ApiKey = string.IsNullOrWhiteSpace(c.Basalt.ApiKey) ? null : c.Basalt.ApiKey.Trim();
        c.OpenCode.TimeoutSec = Math.Clamp(c.OpenCode.TimeoutSec, 10, 3600);
        c.Vibe.TimeoutSec = Math.Clamp(c.Vibe.TimeoutSec, 10, 3600);
        c.OpenCode.AlwaysCountdownSec = Math.Clamp(c.OpenCode.AlwaysCountdownSec, 0, 60);
        c.WorkBuddy.AlwaysCountdownSec = Math.Clamp(c.WorkBuddy.AlwaysCountdownSec, 0, 60);
        if (string.IsNullOrWhiteSpace(c.Updates.Repo)) c.Updates.Repo = "ersinkoc/phonebox";
        c.Lan.Port = Math.Clamp(c.Lan.Port, 1024, 65535);
        c.Lan.ExtraHosts = Lan.NormalizeExtraHosts(c.Lan.ExtraHosts);
        c.Lan.BrowserHosts = PhoneBox.Agent.BrowserPanel.NormalizeHosts(c.Lan.BrowserHosts);
        if (string.IsNullOrWhiteSpace(c.Lan.Token)) c.Lan.Token = NewToken();
        if (string.IsNullOrWhiteSpace(c.Lan.WebhookToken)) c.Lan.WebhookToken = NewToken();
        c.Claude.RemoteMachines = NormalizeRemoteMachines(c.Claude.RemoteMachines, c.Lan);
        c.Night.Brightness = Math.Clamp(c.Night.Brightness, 0.01, 1);
        c.Night.Torch = c.Night.Torch?.Trim().ToLowerInvariant() switch { "flash" => "flash", "screen" => "screen", _ => "off" };
        if (!NightConfig.TorchMinutes.Contains(c.Night.TorchMin)) c.Night.TorchMin = 5;
        c.Night.TextColor = c.Night.TextColor?.Trim().ToLowerInvariant() switch { "white" => "white", "accent" => "accent", _ => "warm" };

        c.Pages = NormalizePages(c.Pages, out var originalPageIds);
        // an exact match first; a reference with stray spaces around it still finds the page it names
        string PageId(string id) =>
            originalPageIds.TryGetValue(id, out var exact) ? exact
            : originalPageIds.TryGetValue(id.Trim(), out var trimmed) ? trimmed
            : id.Trim();
        c.Display.HomePage = string.IsNullOrWhiteSpace(c.Display.HomePage) ? null : PageId(c.Display.HomePage).Trim();
        // rotation keeps only ids that name a page that exists; an unknown-only list is the same as no list
        if (c.Display.RotationPages is { } rotation)
        {
            var keep = rotation.Where(id => !string.IsNullOrWhiteSpace(id)).Select(PageId).Distinct().ToList();
            var existing = c.Pages.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            keep.RemoveAll(id => !existing.Contains(id));
            c.Display.RotationPages = keep.Count > 0 ? keep : null;
        }
        // a page's own rotation time: only for pages that are in the rotation (no list = every page), 5-3600 s like the
        // global value; written back only when something is left
        if (c.Display.RotationPageSec is { } pageSec)
        {
            var inRotation = c.Display.RotationPages is { } list
                ? list.ToHashSet(StringComparer.Ordinal)
                : c.Pages.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var kept = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (key, sec) in pageSec)
            {
                var id = string.IsNullOrWhiteSpace(key) ? "" : PageId(key);
                if (inRotation.Contains(id) && !kept.ContainsKey(id)) kept[id] = Math.Clamp(sec, 5, 3600);
            }
            c.Display.RotationPageSec = kept.Count > 0 ? kept : null;
        }

        var used = new HashSet<string>();
        c.Shortcuts = (c.Shortcuts ?? []).Where(s => s is not null).ToList(); // "shortcuts": [null] in a hand-written file

        // Pass 1: reserve every explicitly-provided id first. Otherwise a blank-id (brand-new) shortcut processed
        // earlier in the list than one that explicitly keeps an id could grab that id for itself, since at that
        // point nothing yet says it is taken — bumping the one that actually owns it to an unrelated id instead.
        var reserved = new Dictionary<Shortcut, string>();
        foreach (var s in c.Shortcuts.Where(s => !string.IsNullOrWhiteSpace(s.Id)))
        {
            var id = Slug(s.Id);
            if (id == "") id = "shortcut";
            var unique = id;
            for (var i = 2; !used.Add(unique); i++) unique = $"{id}-{i}";
            reserved[s] = unique;
        }

        foreach (var s in c.Shortcuts)
        {
            s.Label = s.Label?.Trim() ?? "";
            s.Icon = IconText.Repair(s.Icon);
            if (reserved.TryGetValue(s, out var keptId)) s.Id = keptId;
            else
            {
                var id = Slug(s.Label);
                if (id == "") id = "shortcut";
                var unique = id;
                for (var i = 2; staleIds?.Contains(unique) == true || !used.Add(unique); i++) unique = $"{id}-{i}";
                s.Id = unique;
            }
            if (string.IsNullOrWhiteSpace(s.Args)) s.Args = null;
            if (string.IsNullOrWhiteSpace(s.Cwd)) s.Cwd = null;
            s.Steps = s.Steps?.Where(x => x is not null).Select(x => x.Trim()).Where(x => x.Length > 0).Take(50).ToList();
            if (s.Steps is { Count: 0 }) s.Steps = null;
            if (string.IsNullOrWhiteSpace(s.StateKey)) s.StateKey = null;
            if (string.IsNullOrWhiteSpace(s.OffCmd)) s.OffCmd = null;
            if (string.IsNullOrWhiteSpace(s.OffArgs)) s.OffArgs = null;
        }
        // icon size: only the known presets; anything else falls back to the default
        foreach (var s in c.Shortcuts)
        {
            var sz = s.IconSize?.Trim().ToLowerInvariant();
            s.IconSize = sz is not null && Shortcut.IconSizes.Contains(sz) ? sz : null;
            var st = s.IconStyle?.Trim().ToLowerInvariant();
            s.IconStyle = st is not null && Shortcut.IconStyles.Contains(st) ? st : null;
        }
        // a folder only opens its keys: whatever else the key was set to do goes, a sub page included
        foreach (var s in c.Shortcuts)
        {
            if (s.Folder is null) { s.FolderKeepOpen = false; continue; }
            s.Cmd = "";
            s.Args = s.Cwd = s.StateKey = s.OffCmd = s.OffArgs = s.LongPress = s.SubPage = null;
            s.Steps = null;
            s.Toggle = false;
        }
        // the keys in it must exist (a deleted one drops out), once each, and none of them is a folder (itself included)
        var folderKeys = c.Shortcuts.Where(s => s.Folder is null).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var s in c.Shortcuts.Where(s => s.Folder is not null))
            s.Folder = s.Folder!.Select(x => x?.Trim() ?? "").Where(folderKeys.Contains).Distinct(StringComparer.Ordinal).Take(Shortcut.MaxFolder).ToList();
        // a key opens a page that exists; the page takes the long press
        foreach (var s in c.Shortcuts)
        {
            s.SubPage = string.IsNullOrWhiteSpace(s.SubPage) ? null : PageId(s.SubPage);
            if (s.SubPage is not null && !c.Pages.Any(p => p.Id == s.SubPage)) s.SubPage = null;
            if (s.SubPage is null) { s.SubPageHold = false; continue; }
            s.LongPress = null;
            s.Cmd ??= ""; // a key may open its page and do nothing else
        }
        // a long press runs another key: drop a blank, self-referencing or dangling target, or a folder (it runs nothing), so the phone never offers a hold that does nothing
        foreach (var s in c.Shortcuts)
        {
            s.LongPress = s.LongPress?.Trim();
            if (string.IsNullOrEmpty(s.LongPress) || s.LongPress == s.Id || !folderKeys.Contains(s.LongPress)) s.LongPress = null;
        }
        // a cycle key: the keys it runs must exist (a deleted or renamed one drops out), and none of them is the cycle itself or a folder
        foreach (var s in c.Shortcuts)
        {
            s.Cycle = s.Cmd == "builtin:cycle"
                ? (s.Cycle ?? []).Select(x => x?.Trim() ?? "").Where(x => x != s.Id && folderKeys.Contains(x)).Take(Shortcut.MaxCycle).ToList()
                : null;
            // a cycle key runs the next key, not a command of its own: an on / off setting would bypass the cycle
            if (s.Cmd == "builtin:cycle") { s.Toggle = false; s.StateKey = null; s.OffCmd = null; s.OffArgs = null; }
        }
        // these keys read their state from the computer: a state key or an off action left from another command would win
        foreach (var s in c.Shortcuts.Where(s => PhoneBox.Agent.Shortcuts.HasOwnState(s.Cmd))) { s.StateKey = null; s.OffCmd = null; s.OffArgs = null; }
        // a value goes only to a key that starts a program or opens an address, and never to an on / off key
        foreach (var s in c.Shortcuts) s.Value = ShortcutValues.Normalize(s);
        c.Phones = (c.Phones ?? []).Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id)).GroupBy(p => p.Id).Select(g => g.First()).Take(20).ToList();
        foreach (var ph in c.Phones)
        {
            ph.Name = ph.Name?.Trim() ?? "";
            ph.Pages = ph.Pages?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(PageId).Distinct().ToList();
            if (ph.Pages is { Count: 0 }) ph.Pages = null;
            ph.HomePage = string.IsNullOrWhiteSpace(ph.HomePage) ? null : PageId(ph.HomePage).Trim();
            if (ph.IdleDimMin is { } dim) ph.IdleDimMin = Math.Clamp(dim, 0, 1440);
        }
        c.Ping ??= new();
        c.Ping.Adapters = (c.Ping.Adapters ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToList();
        c.Obs ??= new();
        c.Mqtt = MqttConfig.Normalized(c.Mqtt);
        c.Klipper = KlipperConfig.Normalized(c.Klipper);
        c.Bambu = BambuConfig.Normalized(c.Bambu);
        c.OctoPrint = OctoPrintConfig.Normalized(c.OctoPrint);
        c.TrueNas = TrueNasConfig.Normalized(c.TrueNas);
        c.Websites = WebsiteConfig.Normalized(c.Websites);
        c.Trello = TrelloConfig.Normalized(c.Trello);
        c.Gitea = GiteaConfig.Normalized(c.Gitea);
        c.Jira = JiraConfig.Normalized(c.Jira);
        c.Linear = LinearConfig.Normalized(c.Linear);
        c.Mail = MailConfig.Normalized(c.Mail);
        c.Jellyfin = JellyfinConfig.Normalized(c.Jellyfin);
        c.Kodi = KodiConfig.Normalized(c.Kodi);
        c.Sonos = SonosConfig.Normalized(c.Sonos);
        c.Isp = IspConfig.Normalized(c.Isp);
        c.Lights = LightsConfig.Normalized(c.Lights);
        c.ComputerTime = ComputerTimeConfig.Normalized(c.ComputerTime);
        c.Translations = TranslationOverrides.Normalized(c.Translations, out var droppedTranslations);
        c.TranslationsDropped = droppedTranslations;
        c.PhoneMic ??= new();
        var mic = c.PhoneMic;
        if (!ScrcpyAudio.MicSources.Contains(mic.Source)) mic.Source = "mic-camcorder";
        mic.Endpoint = string.IsNullOrWhiteSpace(mic.Endpoint) ? "CABLE Input" : mic.Endpoint.Trim();
        mic.LatencyMs = Math.Clamp(mic.LatencyMs, 10, 500);
        mic.MaxBufferMs = Math.Clamp(mic.MaxBufferMs, mic.LatencyMs + 20, 900);
        mic.Gain = double.IsFinite(mic.Gain) ? Math.Clamp(mic.Gain, 0, 8) : 1;
        mic.ServerPath = string.IsNullOrWhiteSpace(mic.ServerPath) ? null : mic.ServerPath.Trim();
        c.Discord ??= new();
        c.Discord.ClientId = string.IsNullOrWhiteSpace(c.Discord.ClientId) ? null : c.Discord.ClientId.Trim();
        c.Discord.ClientSecret = string.IsNullOrWhiteSpace(c.Discord.ClientSecret) ? null : c.Discord.ClientSecret.Trim();
        c.Steam ??= new();
        c.Steam.SteamId = string.IsNullOrWhiteSpace(c.Steam.SteamId) ? null : c.Steam.SteamId.Trim();
        c.Steam.ApiKey = string.IsNullOrWhiteSpace(c.Steam.ApiKey) ? null : c.Steam.ApiKey.Trim();
        c.Slack ??= new();
        c.Slack.Token = string.IsNullOrWhiteSpace(c.Slack.Token) ? null : c.Slack.Token.Trim();
        c.Ollama ??= new();
        c.Ollama.ApiKey = string.IsNullOrWhiteSpace(c.Ollama.ApiKey) ? null : c.Ollama.ApiKey.Trim();
        c.Zai ??= new();
        c.Zai.ApiKey = string.IsNullOrWhiteSpace(c.Zai.ApiKey) ? null : c.Zai.ApiKey.Trim();
        c.MiniMax ??= new();
        c.MiniMax.ApiKey = string.IsNullOrWhiteSpace(c.MiniMax.ApiKey) ? null : c.MiniMax.ApiKey.Trim();
        c.OpenCodeGo ??= new();
        // a key of only spaces is no key: a stored one was put back before Normalize, and "" removes it
        c.OpenCodeGo.ApiKey = string.IsNullOrWhiteSpace(c.OpenCodeGo.ApiKey) ? null : c.OpenCodeGo.ApiKey.Trim();
        c.Kimi ??= new();
        // a key of only spaces is no key: a stored one was put back before Normalize, and "" removes it
        c.Kimi.ApiKey = string.IsNullOrWhiteSpace(c.Kimi.ApiKey) ? null : c.Kimi.ApiKey.Trim();
        c.StepFun ??= new();
        c.StepFun.ApiKey = string.IsNullOrWhiteSpace(c.StepFun.ApiKey) ? null : c.StepFun.ApiKey.Trim();
        c.Nan ??= new();
        c.Nan.ApiKey = string.IsNullOrWhiteSpace(c.Nan.ApiKey) ? null : c.Nan.ApiKey.Trim();
        if (string.IsNullOrWhiteSpace(c.Obs.Url)) c.Obs.Url = ObsConfig.DefaultUrl;
        c.HomeAssistant ??= new();
        c.HomeAssistant.Url = string.IsNullOrWhiteSpace(c.HomeAssistant.Url) ? null : c.HomeAssistant.Url.Trim().TrimEnd('/');
        c.HomeAssistant.Token = string.IsNullOrWhiteSpace(c.HomeAssistant.Token) ? null : c.HomeAssistant.Token.Trim();
        c.Console ??= new();
        c.Console.Profiles = (c.Console.Profiles ?? []).Where(p => p is not null).Take(200).ToList(); // more than 30 is refused on save
        var consoleIds = new HashSet<string>();
        foreach (var p in c.Console.Profiles)
        {
            p.Label = Cap(p.Label?.Trim() ?? "", 40);
            p.Apps = p.Apps?.Trim() ?? ""; // too long is refused on save (AppConsole.Validate), not cut short
            var id = Slug(string.IsNullOrWhiteSpace(p.Id) ? p.Label : p.Id);
            if (id == "") id = "app";
            var unique = id;
            for (var i = 2; !consoleIds.Add(unique); i++) unique = $"{id}-{i}";
            p.Id = unique;
            p.Keys = (p.Keys ?? []).Where(k => k is not null && !string.IsNullOrWhiteSpace(k.Keys)).Take(100).ToList();
            // a key without a label shows its keys on the phone ("ctrl+z")
            foreach (var k in p.Keys) { k.Keys = k.Keys.Trim(); k.Label = Cap(k.Label?.Trim() is { Length: > 0 } l ? l : k.Keys, 24); }
            p.DialLeft = string.IsNullOrWhiteSpace(p.DialLeft) ? null : p.DialLeft.Trim();
            p.DialRight = string.IsNullOrWhiteSpace(p.DialRight) ? null : p.DialRight.Trim();
            p.DialPress = string.IsNullOrWhiteSpace(p.DialPress) ? null : p.DialPress.Trim();
        }
        c.Calendars = (c.Calendars ?? []).Where(x => x is not null).Take(20).ToList();
        var calendarIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cal in c.Calendars) { cal.Name = cal.Name?.Trim() ?? ""; cal.Url = cal.Url?.Trim() ?? ""; cal.Id = RowId(cal.Id, calendarIds); }
        c.Feeds = (c.Feeds ?? []).Where(x => x is not null).Take(30).ToList();
        var feedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in c.Feeds) f.Id = RowId(f.Id, feedIds);
        c.Lyrics ??= new();
        c.Lyrics.Folder = Cap((c.Lyrics.Folder ?? "").Trim(), 1024);
        c.Lyrics.Server = Cap((c.Lyrics.Server ?? "").Trim(), LyricsService.ServerMax + 1); // one more, so that a cut address stays one that can't be used
        c.Photos ??= new();
        c.Photos.Folder = (c.Photos.Folder ?? "").Trim() is { Length: > 1024 } longFolder ? longFolder[..1024] : (c.Photos.Folder ?? "").Trim();
        c.Photos.Source = string.Equals(c.Photos.Source?.Trim(), PhotoFrameConfig.SourceImmich, StringComparison.OrdinalIgnoreCase) ? PhotoFrameConfig.SourceImmich : PhotoFrameConfig.SourceFolder;
        c.Photos.ImmichUrl = Cap((c.Photos.ImmichUrl ?? "").Trim(), 2048);
        // a control character (a stray newline from a paste) can't be part of a key, and would break the request header
        c.Photos.ImmichKey = Cap(new string((c.Photos.ImmichKey ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim(), 256);
        c.Photos.ImmichAlbum = Cap((c.Photos.ImmichAlbum ?? "").Trim(), 64);
        c.Photos.ImmichAlbumName = Cap((c.Photos.ImmichAlbumName ?? "").Trim(), 200);
        foreach (var f in c.Feeds)
        {
            var n = f.Name?.Trim() ?? "";
            f.Name = n.Length > 60 ? n[..60] : n;
            f.Url = f.Url?.Trim() ?? "";
            var cat = f.Category?.Trim() ?? "";
            f.Category = cat.Length > 40 ? cat[..40] : cat;
        }
        c.Cameras ??= new();
        c.Cameras.Ffmpeg = (c.Cameras.Ffmpeg ?? "").Trim() is { Length: > 1024 } longFfmpeg ? longFfmpeg[..1024] : (c.Cameras.Ffmpeg ?? "").Trim();
        // a row left empty in the editor is dropped; ids are random and kept, so widgets keep pointing at the same camera.
        // The screen has no address, and there is one screen: a second row for it is dropped
        var screens = 0;
        c.Cameras.Sources = (c.Cameras.Sources ?? []).Where(x => x is not null
            && (x.Kind?.Trim() == CameraFeeds.DesktopKind ? screens++ == 0 : x.Kind?.Trim() == CameraFeeds.TabKind || !string.IsNullOrWhiteSpace(x.Url))).Take(100).ToList();
        // an extension the user trusts to send a tab: kept as chrome-extension://<id> whether the ID was typed with it or not;
        // anything else stays as typed so the save can say which line is wrong (and the gate never matches it)
        c.Cameras.Extensions = (c.Cameras.Extensions ?? []).Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => CameraFeeds.ExtensionOrigin(x) ?? (x.Trim() is { Length: > 100 } longExt ? longExt[..100] : x.Trim()))
            .Distinct(StringComparer.Ordinal).Take(100).ToList();
        var cameraIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cam in c.Cameras.Sources)
        {
            var n = cam.Name?.Trim() ?? "";
            cam.Name = n.Length > 60 ? n[..60] : n;
            cam.Kind = cam.Kind?.Trim() switch { CameraFeeds.DesktopKind => CameraFeeds.DesktopKind, CameraFeeds.TabKind => CameraFeeds.TabKind, _ => CameraFeeds.RtspKind };
            // nothing from the settings reaches ffmpeg as the screen's input (see CameraFeeds.Arguments)
            if (cam.Kind != CameraFeeds.RtspKind) cam.Url = "";
            cam.Url = (cam.Url ?? "").Trim() is { Length: > 2048 } longUrl ? longUrl[..2048] : (cam.Url ?? "").Trim();
            cam.Transport = string.Equals(cam.Transport?.Trim(), "udp", StringComparison.OrdinalIgnoreCase) ? "udp" : "tcp";
            cam.Fps = cam.Fps is >= 1 and <= CameraFeeds.MaxFps ? cam.Fps : CameraFeeds.DefaultFps;
            cam.Id = RowId(cam.Id, cameraIds);
        }

        c.Charge ??= new();
        c.Charge.Min = Math.Clamp(c.Charge.Min, 5, 95);
        c.Charge.Max = Math.Clamp(c.Charge.Max, c.Charge.Min + 5, 100);
        c.Charge.Method = c.Charge.Method == "shortcuts" ? "shortcuts" : "ha";
        c.Charge.Entity = string.IsNullOrWhiteSpace(c.Charge.Entity) ? null : c.Charge.Entity.Trim();

        var ruleIds = new HashSet<string>();
        c.Rules = (c.Rules ?? []).Where(r => r is not null && (RuleConfig.Triggers.Contains(r.When) || RuleCondition.Groups.Contains(r.When))
            && RuleConfig.Actions.Contains(r.Then)).Take(50).ToList();
        foreach (var r in c.Rules)
        {
            r.Name = r.Name?.Trim() ?? "";
            var id = Slug(string.IsNullOrWhiteSpace(r.Id) ? (r.Name == "" ? r.When : r.Name) : r.Id);
            if (id == "") id = "rule";
            var unique = id;
            for (var i = 2; !ruleIds.Add(unique); i++) unique = $"{id}-{i}";
            r.Id = unique;
            // a file edited by hand: a rule whose conditions the settings page would refuse is kept, but off, so it
            // never acts on half of what was meant (Save refuses it with the same message)
            if (RuleProblem(r) is { } problem)
            {
                if (r.Enabled) r.LoadProblem = problem; // the rule engine logs it
                r.Enabled = false;
            }
            var budget = RuleCondition.MaxConditions;
            NormalizeCondition(r, 0, ref budget);
            r.Level = r.Level is "ok" or "warn" or "error" ? r.Level : "info";
            r.Priority = Math.Clamp(r.Priority, 0, 9);
            r.ForSec = Math.Clamp(r.ForSec, 0, 3600);
            r.HoldSec = Math.Clamp(r.HoldSec, 0, 3600);
            r.CooldownMin = Math.Clamp(r.CooldownMin, 0, 1440);
            if (r.CountdownSec is { } cd) r.CountdownSec = Math.Clamp(cd, 0, 30);
            r.Days = RuleEngine.NormalizeDays(r.Days);
            r.During = string.IsNullOrWhiteSpace(r.During) ? null : r.During.Trim();
            r.Shortcut = string.IsNullOrWhiteSpace(r.Shortcut) ? null : r.Shortcut.Trim();
            if (r.Page is { } page) r.Page = PageId(page);
            // an id of a phone that is away or forgotten stays: dropping it would turn "on that one" into "on every phone"
            r.Phones = RuleConfig.PhoneActions.Contains(r.Then) && PanelEvent.DeviceIds(r.Phones ?? []) is { } phones ? [.. phones] : null;
        }
        return c;
    }

    /// <summary>
    /// Cleans one condition and, for a group, its conditions: a trigger's value, operator and seconds as before; a group
    /// keeps only known triggers and groups, at most <see cref="RuleCondition.MaxDepth"/> groups deep and
    /// <see cref="RuleCondition.MaxConditions"/> conditions in all. Returns false when nothing usable is left of a group.
    /// </summary>
    private static bool NormalizeCondition(RuleCondition r, int depth, ref int budget)
    {
        budget--;
        if (r.IsGroup)
        {
            r.Match = null; r.Value = null; r.Op = null; r.Arg = null; r.ReleaseArg = null;
            var kept = new List<RuleCondition>();
            if (depth < RuleCondition.MaxDepth)
                foreach (var child in r.Conditions ?? [])
                {
                    if (budget <= 0) break;
                    if (child is null || !(RuleConfig.Triggers.Contains(child.When) || RuleCondition.Groups.Contains(child.When))) continue;
                    if (NormalizeCondition(child, depth + 1, ref budget)) kept.Add(child);
                }
            r.Conditions = kept;
            if (kept.Count > 0) return true;
            // nothing usable left: the rule's own group becomes a condition that never holds (RuleProblem has turned
            // the rule off already); a group inside one is dropped
            r.When = "always"; r.Conditions = null; r.Not = true;
            return depth == 0;
        }
        r.Conditions = null;
        if (r.Value is { } v) r.Value = r.When == "calendar-soon" ? RuleEngine.CalendarSoonMinutes(v)
            : r.When == "quota-stale" ? Math.Clamp(v, 1, 10080)
            : Math.Clamp(v, 0, r.When switch { "idle" => 1440, "ping-high" => 10000, _ => 100 });
        r.Op = r.Op is ">" or ">=" or "<" or "<=" or "=" or "!=" or "stale" ? r.Op : null;
        // seconds without an update: 1 s to a day, a minute when the box was left empty or holds text ("Infinity" too)
        if (r.Op == "stale")
            r.Arg = (double.TryParse(r.Arg, NumberStyles.Float, CultureInfo.InvariantCulture, out var staleSec) && double.IsFinite(staleSec) && staleSec > 0
                ? Math.Clamp(Math.Round(staleSec), 1, 86400) : 60).ToString(CultureInfo.InvariantCulture);
        // a release value only for a push comparison with numbers, and only on the side the value comes back from
        r.ReleaseArg = r.When == "push" && ReleaseValue(r.Op, r.Arg, r.ReleaseArg, out var release) is null && release is { } rel
            ? rel.ToString(CultureInfo.InvariantCulture) : null;
        return true;
    }

    /// <summary>
    /// Checks a push comparison's release value: null when it is fine or not set (<paramref name="release"/> is then the
    /// number, or null), otherwise what is wrong with it.
    /// </summary>
    internal static string? ReleaseValue(string? op, string? arg, string? releaseArg, out double? release)
    {
        release = null;
        if (string.IsNullOrWhiteSpace(releaseArg)) return null;
        if (op is not (">" or ">=" or "<" or "<=")) return "a release value needs above, at least, below or at most";
        if (!double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) || !double.IsFinite(a))
            return "a release value needs a number to compare with";
        if (!double.TryParse(releaseArg.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) || !double.IsFinite(b))
            return "the release value must be a number";
        var up = op is ">" or ">=";
        if (up ? b > a : b < a)
            return up ? $"the release value must be at or below {a.ToString(CultureInfo.InvariantCulture)}"
                : $"the release value must be at or above {a.ToString(CultureInfo.InvariantCulture)}";
        release = b;
        return null;
    }

    /// <summary>
    /// What is wrong with a rule's conditions, as the settings page shows it, or null: an unknown trigger inside a group,
    /// an empty group, groups nested too deep, too many conditions, or a release value that cannot work.
    /// </summary>
    public static string? RuleProblem(RuleConfig r)
    {
        var name = r.Name is { Length: > 0 } n ? n.Trim() : r.Id is { Length: > 0 } id ? id : r.When;
        var count = 0;
        string? Walk(RuleCondition c, int depth)
        {
            if (++count > RuleCondition.MaxConditions) return $"Rule '{name}': a rule can have at most {RuleCondition.MaxConditions} conditions";
            if (c.IsGroup)
            {
                if (depth + 1 > RuleCondition.MaxDepth) return $"Rule '{name}': groups can be nested at most {RuleCondition.MaxDepth} deep";
                var children = c.Conditions?.Where(x => x is not null).ToList() ?? [];
                if (children.Count == 0) return $"Rule '{name}': an all / any group has no conditions";
                foreach (var child in children)
                    if (Walk(child, depth + 1) is { } problem) return problem;
                return null;
            }
            if (!RuleConfig.Triggers.Contains(c.When)) return $"Rule '{name}': unknown condition '{c.When}'";
            if (c.When == "push" && ReleaseValue(c.Op, c.Arg, c.ReleaseArg, out _) is { } release) return $"Rule '{name}': {release}";
            return null;
        }
        if (Walk(r, 0) is { } error) return error;
        if (r.Uses("session-ended"))
        {
            if (r.ForSec > 0 || r.Then == "night")
                return $"Rule '{name}': a turn's end acts at once and cannot use forSec or night";
            static bool NegatedEnd(RuleCondition c) =>
                (c.Not && c.Uses("session-ended")) || (c.IsGroup && c.Conditions?.Any(x => x is not null && NegatedEnd(x)) == true);
            if (NegatedEnd(r)) return $"Rule '{name}': a turn's end cannot be negated";
            // the edge lasts one pass: a held value or toggle would only flicker —
            // a turn-end rule acts once, like "Run once", never "while active"
            if (r.Then != "notify" && r.WhileActive)
                return $"Rule '{name}': a turn's end acts once and cannot hold a value or a switch while active";
        }
        if (!r.HasDiscordEvent()) return null;
        if (r.ForSec > 0 || r.Then == "night")
            return $"Rule '{name}': Discord events cannot use forSec or night";
        static bool Negated(RuleCondition c) =>
            (c.Not && c.HasDiscordEvent()) || (c.IsGroup && c.Conditions?.Any(x => x is not null && Negated(x)) == true);
        return Negated(r) ? $"Rule '{name}': Discord events cannot be negated" : null;
    }

    /// <summary>Expands templates, migrates the old fixed pages, keeps widgets on the grid and makes ids unique.</summary>
    private static List<PageConfig> NormalizePages(List<PageConfig>? input, out Dictionary<string, string> originalIds)
    {
        originalIds = new(StringComparer.Ordinal);
        input = input?.Where(p => p is not null).ToList();
        var src = input is { Count: > 0 } ? input : DefaultPages.Select(t => new PageConfig { Template = t }).ToList();
        var pages = new List<PageConfig>();
        var pageIds = new HashSet<string>();
        var reservedPages = ReserveLayoutIds(src, p => p.Id, _ => "page", pageIds);
        foreach (var p in src)
        {
            if (p is null) continue;
            p.Appearance?.Normalize();
            var tpl = Catalog.Template(p.Template ?? p.Type);
            if ((p.Widgets is null || p.Widgets.Count == 0) && tpl is not null)
            {
                p.Widgets = tpl.Widgets.Select(w => w.Clone()).ToList();
                if (p.Type is not null) MigrateLegacy(p);
            }
            if (string.IsNullOrWhiteSpace(p.Title)) p.Title = tpl?.Title ?? "Page";
            if (string.IsNullOrWhiteSpace(p.Icon)) p.Icon = tpl?.Icon ?? "▫️";
            p.Icon = IconText.Repair(p.Icon);
            p.Title = p.Title.Trim();
            if (p.IdleSec is { } idleSec) p.IdleSec = Math.Clamp(idleSec, 0, 86400);
            // a photo background is off unless enabled; its dim and blur are bounded like the wallpaper's, its crop
            // stays inside the picture, and an unknown source reads as the Photo frame's pictures
            if (p.PhotoBg is { } photoBg)
            {
                photoBg.Dim = Math.Clamp(photoBg.Dim, 0, 90);
                photoBg.Blur = Math.Clamp(photoBg.Blur, 0, 20);
                photoBg.CropX = Math.Clamp(photoBg.CropX, 0, 100);
                photoBg.CropY = Math.Clamp(photoBg.CropY, 0, 100);
                photoBg.CropZoom = Math.Clamp(photoBg.CropZoom, 100, 400);
                photoBg.Source = photoBg.Source == PhotoBgConfig.ImageSource ? PhotoBgConfig.ImageSource : PhotoBgConfig.PhotosSource;
                photoBg.Fit = PhotoBgFitJsonConverter.Normalize(photoBg.Fit);
                photoBg.Position = PhotoBgPositionJsonConverter.Normalize(photoBg.Position);
                // turned off, a page's own picture keeps its choice (its picture stays on disk), so turning it on brings it back
                if (!photoBg.Enabled && photoBg.Source != PhotoBgConfig.ImageSource) p.PhotoBg = null;
            }
            var originalId = p.Id;
            p.Id = reservedPages.TryGetValue(p, out var reservedPage)
                ? reservedPage : UniqueLayoutId(LayoutId(tpl?.Id ?? p.Title, "page"), pageIds);
            if (!string.IsNullOrWhiteSpace(originalId)) originalIds.TryAdd(originalId, p.Id);
            if (p.Upright != true) p.Upright = null;
            if (p.SubPage != true) p.SubPage = null;
            p.Template = null;
            p.Type = null;
            p.Options = null;

            var widgetIds = new HashSet<string>();
            var widgets = new List<WidgetConfig>();
            var supportedWidgets = (p.Widgets ?? []).Where(w => w?.Type is not null && Catalog.IsWidget(w.Type)).ToList();
            var reservedWidgets = ReserveLayoutIds(supportedWidgets, w => w.Id, w => w.Type, widgetIds);
            foreach (var w in supportedWidgets)
            {
                MicrosoftTodo.RemoveTrelloOpen(w);
                w.Appearance?.Normalize(widget: true);
                if (w.LandscapeHidden != true) w.LandscapeHidden = null;
                var (minW, minH) = Catalog.MinSize(w.Type);
                w.W = Math.Clamp(w.W, Math.Min(minW, Catalog.Cols), Catalog.Cols);
                w.H = Math.Clamp(w.H, Math.Min(minH, Catalog.MaxRows), Catalog.MaxRows);
                w.X = Math.Clamp(w.X, 0, Catalog.Cols - w.W);
                w.Y = Math.Clamp(w.Y, 0, Catalog.MaxRows - w.H);
                // an upright place counts only on a page arranged for upright, and stays inside its 6 × 12 grid
                if (p.Upright != true) w.Upright = null;
                else if (w.Upright is { } u)
                {
                    u.W = Math.Clamp(u.W, Math.Min(minW, Catalog.UprightCols), Catalog.UprightCols);
                    u.H = Math.Clamp(u.H, Math.Min(minH, Catalog.UprightRows), Catalog.UprightRows);
                    u.X = Math.Clamp(u.X, 0, Catalog.UprightCols - u.W);
                    u.Y = Math.Clamp(u.Y, 0, Catalog.UprightRows - u.H);
                }
                w.Id = reservedWidgets.TryGetValue(w, out var reservedWidget)
                    ? reservedWidget : UniqueLayoutId(LayoutId(w.Type, w.Type), widgetIds);
                widgets.Add(w);
            }
            p.Widgets = widgets;
            // a page whose widgets have no upright place (its widgets replaced from a template, say) has no upright
            // layout of its own: upright, the panel packs it automatically
            if (p.Upright == true && widgets.All(w => w.Upright is null)) p.Upright = null;
            pages.Add(p);
        }
        if (pages.Count > 0 && pages.All(p => !p.Enabled)) pages[0].Enabled = true;
        // the phone needs an ordinary page to show: a sub page only opens from a key on one
        if (pages.Count > 0 && !pages.Any(p => p.Enabled && p.SubPage != true)) pages.First(p => p.Enabled).SubPage = null;
        return pages;
    }

    private static Dictionary<T, string> ReserveLayoutIds<T>(IEnumerable<T> items, Func<T, string> getId,
        Func<T, string> fallback, HashSet<string> used) where T : class
    {
        var reserved = new Dictionary<T, string>();
        var collisions = new List<(T Item, string Id)>();
        var explicitIds = items.Select(item => (Item: item, Original: getId(item)))
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Original))
            .Select(entry => (entry.Item, entry.Original, Id: LayoutId(entry.Original, fallback(entry.Item))))
            .OrderByDescending(entry => entry.Id == entry.Original);
        // Reserve existing canonical IDs and each explicit base before allocating suffixes.
        foreach (var (item, _, id) in explicitIds)
        {
            if (used.Add(id)) reserved[item] = id;
            else collisions.Add((item, id));
        }
        foreach (var (item, id) in collisions) reserved[item] = UniqueLayoutId(id, used);
        return reserved;
    }

    private static string LayoutId(string text, string fallback) => Slug(text) is { Length: > 0 } id ? id : fallback;

    /// <summary>The id a page sent with an explicit id is saved under (before a "-2" for a duplicate), or "" when it
    /// has none of its own.</summary>
    internal static string ExplicitPageId(string? id) => string.IsNullOrWhiteSpace(id) ? "" : Slug(id);

    private static string UniqueLayoutId(string id, HashSet<string> used)
    {
        var unique = id;
        for (var i = 2; !used.Add(unique); i++) unique = $"{id}-{i}";
        return unique;
    }

    /// <summary>Carries the options of a pre-0.6.2 fixed page over to the widgets of its template.</summary>
    private static void MigrateLegacy(PageConfig p)
    {
        bool On(string key, bool fallback = true) =>
            p.Options is not null && p.Options.TryGetValue(key, out var v) ? v.ValueKind != JsonValueKind.False : fallback;
        var ws = p.Widgets!;
        WidgetConfig? Find(string type) => ws.FirstOrDefault(w => w.Type == type);
        switch (p.Type)
        {
            case "home":
                var clock = Find("clock");
                clock?.Set("weather", On("weather"));
                var tiles = p.Options?.TryGetValue("tiles", out var t) == true && t.ValueKind == JsonValueKind.Array
                    ? t.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                    : ["cpu", "gpu", "ram", "net"];
                ws.RemoveAll(w => w.Type == "stat");
                if (!On("media")) { ws.RemoveAll(w => w.Type == "media"); if (clock is not null) clock.W = 12; }
                foreach (var w in ws) w.H = tiles.Count > 0 ? 4 : 6;
                for (var i = 0; i < tiles.Count; i++)
                {
                    var tw = new WidgetConfig { Type = "stat", X = 12 * i / tiles.Count, Y = 4, H = 2 };
                    tw.W = 12 * (i + 1) / tiles.Count - tw.X;
                    tw.Set("metric", tiles[i]);
                    ws.Add(tw);
                }
                break;
            case "ai":
                Find("quotas")?.Set("providers", new[] { "claude", "codex" }.Where(x => On(x)).ToArray());
                break;
            case "work":
                if (!On("sessions")) { ws.RemoveAll(w => w.Type == "sessions"); if (Find("github") is { } g) { g.X = 0; g.W = 12; } }
                else if (!On("github")) { ws.RemoveAll(w => w.Type == "github"); if (Find("sessions") is { } s) s.W = 12; }
                break;
            case "procs":
                Find("processes")?.Set("allowKill", On("allowKill"));
                break;
            case "deck":
                if (p.Options?.TryGetValue("columns", out var cols) == true && cols.ValueKind == JsonValueKind.Number && cols.TryGetInt32(out var n)) Find("shortcuts")?.Set("columns", n);
                break;
        }
    }

    internal static string NewToken() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// The remote Claude Code machines as the agent uses them: a name each (blank rows dropped, one machine per name in any
    /// letter case), an id each (made when missing), at most <see cref="ClaudeRemoteMachine.Max"/>. A key that is missing,
    /// weak (see <see cref="ClaudeRemoteMachine.StrongKey"/>), or equal to the phone's key, the webhook key or another machine's, is replaced with a new one: one key must never
    /// open two things.
    /// </summary>
    internal static List<ClaudeRemoteMachine> NormalizeRemoteMachines(IEnumerable<ClaudeRemoteMachine?>? machines, LanConfig lan)
    {
        var list = new List<ClaudeRemoteMachine>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(lan.Token)) keys.Add(lan.Token);
        if (!string.IsNullOrEmpty(lan.WebhookToken)) keys.Add(lan.WebhookToken);
        foreach (var m in machines ?? [])
        {
            if (m is null || list.Count >= ClaudeRemoteMachine.Max) continue;
            var name = ClaudeRemoteMachine.CleanName(m.Name);
            if (name.Length == 0 || !names.Add(name)) continue;
            var id = ClaudeRemoteMachine.ValidId(m.Id) && !ids.Contains(m.Id) ? m.Id : ClaudeRemoteMachine.NewId();
            ids.Add(id);
            var key = m.Key?.Trim();
            if (!ClaudeRemoteMachine.StrongKey(key) || !keys.Add(key)) { key = NewToken(); keys.Add(key); }
            list.Add(new ClaudeRemoteMachine { Id = id, Name = name, Key = key });
        }
        return list;
    }

    /// <summary>Makes sure the generated Wi-Fi token is written to disk so it stays stable across restarts.</summary>
    public void PersistGenerated()
    {
        AgentConfig c;
        long version;
        lock (_lock)
        {
            RefreshLocked();
            c = _config;
            // The first save needs the missing-file stamp. For existing files, only overwrite a snapshot we read.
            version = (_stamp == DateTime.MinValue && !File.Exists(path) ? _seen : _stamp).Ticks;
        }
        try
        {
            var onDisk = ConfigLoad.Read(File.ReadAllText(path)).Config;
            var damagedIcons = (onDisk?.Pages ?? []).Any(p => p is not null && IconText.Repair(p.Icon) != p.Icon)
                || (onDisk?.Shortcuts ?? []).Any(s => s is not null && IconText.Repair(s.Icon) != s.Icon);
            // a remote machine's key or id made at load (a hand-edited file) is written too, or it would change at each start
            var sameMachines = (onDisk?.Claude?.RemoteMachines ?? []).Select(m => (m?.Id, m?.Name, m?.Key))
                .SequenceEqual(c.Claude.RemoteMachines.Select(m => ((string?)m.Id, (string?)m.Name, m.Key)));
            // so are the ids made at load for calendar, feed and camera rows without one: a save that leaves a row's address
            // out (a plain settings read) keeps the stored one by its id, which must not change at each start
            static bool SameIds<T>(IEnumerable<T?>? disk, IEnumerable<T> now, Func<T, string?> id) where T : class
            {
                var onFile = (disk ?? []).Where(x => x is not null).Select(x => (id(x!) ?? "").Trim().ToLowerInvariant()).ToHashSet();
                return now.All(x => onFile.Contains(id(x) ?? "")); // no id made here that the file does not have
            }
            var sameRowIds = SameIds(onDisk?.Calendars, c.Calendars, x => x.Id) && SameIds(onDisk?.Feeds, c.Feeds, x => x.Id)
                && SameIds(onDisk?.Cameras?.Sources, c.Cameras.Sources, x => x.Id);
            if (!damagedIcons && sameMachines && sameRowIds && onDisk?.Lan?.Token == c.Lan.Token && onDisk?.Lan?.WebhookToken == c.Lan.WebhookToken) return;
        }
        catch { }
        Save(JsonSerializer.Serialize(c, WriteOpts), version);
    }

    private static string Cap(string s, int max) => s.Length > max ? s[..max] : s;

    /// <summary>
    /// A row's id as it is kept (trimmed, lower case, 6-32 letters and digits), or a new one when it has none, an unusable
    /// one or one an earlier row of the list took. New ones are written at the start (PersistGenerated), so they stay.
    /// </summary>
    internal static string RowId(string? id, HashSet<string> taken)
    {
        var kept = (id ?? "").Trim().ToLowerInvariant();
        if (!CameraId().IsMatch(kept) || !taken.Add(kept)) { kept = Guid.NewGuid().ToString("N")[..12]; taken.Add(kept); }
        return kept;
    }

    // What the user types is not always a URL: "localhost:8080" needs a scheme, and an address with a path must keep
    // it - the relative endpoints (api/version, api/events) resolve under the path, and only a trailing slash makes
    // that resolution keep the path.
    internal static string? NormalizeMediaArtworkOrigin(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0
        && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0
            ? uri.GetLeftPart(UriPartial.Authority)
            : null;

    internal static string NormalizeLlamaSwapUrl(string? u)
    {
        u = (u ?? "").Trim();
        if (u.Length == 0) return "";
        string scheme;
        string rest;
        // the scheme is looked for before any query or fragment: "host:8080/llama?next=https://x" has none
        var end = u.IndexOfAny(['?', '#']);
        var sep = (end >= 0 ? u[..end] : u).IndexOf("://", StringComparison.Ordinal);
        if (sep >= 0)
        {
            scheme = u[..sep].ToLowerInvariant();
            // An explicit scheme other than http(s) is not ours to rewrite: ftp:// or file:// must stay off.
            if (scheme is not ("http" or "https")) return "";
            rest = u[(sep + 3)..];
        }
        else
        {
            scheme = "http";
            rest = u;
        }
        // A query or fragment means nothing to the router's base address, and kept in place it would swallow the
        // trailing slash (http://h/llama?x=1/ still has the path /llama): it is dropped, the path is kept.
        var cut = rest.IndexOfAny(['?', '#']);
        if (cut >= 0) rest = rest[..cut];
        var slash = rest.IndexOf('/', StringComparison.Ordinal);
        var host = slash < 0 ? rest : rest[..slash];
        var path = slash < 0 ? "" : rest[(slash + 1)..];
        if (host.Length == 0 || host.Any(char.IsWhiteSpace)) return "";
        while (path.Length > 0 && path[^1] == '/') path = path[..^1];
        // the trailing slash when there is a path is not decoration: it is what makes the relative endpoints
        // (api/version, api/events) resolve under the path instead of at the host root
        var candidate = scheme + "://" + host + (path.Length > 0 ? "/" + path + "/" : "");
        return Uri.TryCreate(candidate, UriKind.Absolute, out var parsed)
            && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
            && parsed.UserInfo.Length == 0
            && !string.IsNullOrWhiteSpace(parsed.Host) ? candidate : "";
    }

    /// <summary>The Basalt engine's address is normalized exactly like the llama-swap router's: an http(s) base
    /// address with no query or fragment. The engine's endpoints (health, v1/models, metrics) are
    /// joined onto it as relative paths.</summary>
    internal static string NormalizeBasaltUrl(string? u) => NormalizeLlamaSwapUrl(u);

    // ToLowerInvariant keeps the Turkish capital İ (U+0130) as it is, so it is mapped by hand like the other letters
    private static string Slug(string s) => NonSlug().Replace(s.ToLowerInvariant()
        .Replace('İ', 'i').Replace('ı', 'i').Replace('ğ', 'g').Replace('ü', 'u').Replace('ş', 's').Replace('ö', 'o').Replace('ç', 'c'), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlug();

    [GeneratedRegex(@"^([01]\d|2[0-3]):[0-5]\d$")]
    private static partial Regex HhMm();

    [GeneratedRegex("^[a-z0-9]{6,32}$")]
    private static partial Regex CameraId();

    [GeneratedRegex(@"^#[0-9a-fA-F]{6}\z")]
    private static partial Regex HexColor();
}

/// <summary>
/// How long the finished-session message stays (#1164). A hand-edited value that is not a number (null, a string)
/// must not make the whole settings file unreadable, so it reads as the default; a number is snapped up to the next
/// choice Settings offers, so the select never shows blank.
/// </summary>
internal sealed class FinishToastSecJsonConverter : JsonConverter<int>
{
    internal const int Default = 3;
    internal static readonly int[] Choices = [3, 5, 10, 20, 30];

    public override bool HandleNull => true;

    /// <summary>0 stays 0 (until tapped); anything else becomes the smallest choice at or above it, at most 30.</summary>
    internal static int Snap(double value) => value == 0 ? 0 : Choices.FirstOrDefault(c => c >= value, Choices[^1]);

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var d) && double.IsFinite(d))
            return Snap(d);
        reader.Skip();
        return Default;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

/// <summary>
/// The tones a sound can play (#1210); the panel makes them (tones.js), the agent only keeps the name. A hand-edited
/// name the panel doesn't know becomes that sound's default, so the select in Settings never shows blank.
/// </summary>
internal static class SoundTone
{
    internal const string Beeps = "beeps", Rising = "rising";
    internal static readonly string[] Names = [Beeps, Rising, "falling", "dingdong", "bell"];

    internal static string Snap(string? value, string fallback) =>
        Names.FirstOrDefault(n => n.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? fallback;
}

/// <summary>
/// The llama-swap server (the local LLM router): where it listens and how often it is polled. Nothing runs and
/// nothing is polled while the address is empty.
/// </summary>
public sealed class LlamaSwapConfig
{
    /// <summary>The server address, e.g. <c>http://127.0.0.1:8080</c> (empty = off).</summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string Url { get; set; } = "";
    /// <summary>How often the server is polled, in seconds (10 to 3600).</summary>
    [JsonConverter(typeof(LlamaSwapRefreshJsonConverter))]
    public int RefreshSeconds { get; set; } = DefaultRefreshSeconds;

    internal const int DefaultRefreshSeconds = 60;
}

/// <summary>
/// The llamaSwap section: a hand-edited value that is not an object (a number, a string, null) must not make the
/// whole settings file unreadable, so it is skipped and the section starts from its defaults.
/// </summary>
internal sealed class LlamaSwapSectionJsonConverter : JsonConverter<LlamaSwapConfig>
{
    public override bool HandleNull => true;

    public override LlamaSwapConfig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartObject)
            return JsonSerializer.Deserialize<LlamaSwapConfig>(ref reader, options) ?? new();
        reader.Skip();
        return new();
    }

    public override void Write(Utf8JsonWriter writer, LlamaSwapConfig value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

/// <summary>A hand-edited "computerNotifications" that is not an object (false, a number, a string) reads as the defaults,
/// off with an empty allow-list; the rest of the file still loads, so an edit that turns mirroring off is not lost.</summary>
internal sealed class ComputerNotificationsSectionJsonConverter : JsonConverter<ComputerNotificationsConfig>
{
    public override bool HandleNull => true;

    public override ComputerNotificationsConfig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartObject)
            return JsonSerializer.Deserialize<ComputerNotificationsConfig>(ref reader, options) ?? new();
        reader.Skip();
        return new();
    }

    public override void Write(Utf8JsonWriter writer, ComputerNotificationsConfig value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

/// <summary>A list of app names: a value that is not an array reads as empty, and an entry that is not a string is left out.</summary>
internal sealed class AppListJsonConverter : JsonConverter<List<string>>
{
    public override bool HandleNull => true;

    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var list = new List<string>();
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return list;
        }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String) list.Add(reader.GetString() ?? "");
            else reader.Skip();
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

/// <summary>A hand-edited "batteries" that is not an object (a number, a string, null) reads as the defaults; the rest of the file still loads.</summary>
internal sealed class BatteriesSectionJsonConverter : JsonConverter<BatteriesConfig>
{
    public override bool HandleNull => true;

    public override BatteriesConfig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartObject)
            return JsonSerializer.Deserialize<BatteriesConfig>(ref reader, options) ?? new();
        reader.Skip();
        return new();
    }

    public override void Write(Utf8JsonWriter writer, BatteriesConfig value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

/// <summary>display.customFontWeights read field by field: a hand-edited value of the wrong kind (a weight given as text,
/// a revision as a number) is left out instead of costing the rest of the file; Normalize drops what is left unusable.</summary>
internal sealed class CustomFontWeightsJsonConverter : JsonConverter<CustomFontWeightsConfig?>
{
    public override CustomFontWeightsConfig? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        // matched as the rest of the file is (case-insensitive in config.json), the last of repeated keys winning
        var comparison = options.PropertyNameCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool Find(string name, out JsonElement found)
        {
            found = default;
            var any = false;
            foreach (var p in root.EnumerateObject())
                if (string.Equals(p.Name, name, comparison)) { found = p.Value; any = true; }
            return any;
        }
        string? Text(string name) => Find(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int? Weight(string name) => Find(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)
            && double.IsFinite(d) ? (int)Math.Round(Math.Clamp(d, -1e6, 1e6)) : null;
        return new CustomFontWeightsConfig { Rev = Text("rev"), Normal = Weight("normal"), Bold = Weight("bold") };
    }

    public override void Write(Utf8JsonWriter writer, CustomFontWeightsConfig? value, JsonSerializerOptions options)
    {
        if (value is null) { writer.WriteNullValue(); return; }
        writer.WriteStartObject();
        writer.WriteString("rev", value.Rev);
        if (value.Normal is { } n) writer.WriteNumber("normal", n); else writer.WriteNull("normal");
        if (value.Bold is { } b) writer.WriteNumber("bold", b); else writer.WriteNull("bold");
        writer.WriteEndObject();
    }
}

/// <summary>Reads the Hermes kanban task cap (1-200); a malformed value falls back to 24.</summary>
internal sealed class HermesTaskLimitJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;
    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var d) && double.IsFinite(d))
            return (int)Math.Clamp(Math.Round(d), 1, 200);
        reader.Skip();
        return 24;
    }
    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

/// <summary>A hand-edited "hermes" that is not an object (a number, a string, null) reads as the defaults; the rest of the file still loads.</summary>
internal sealed class HermesSectionJsonConverter : JsonConverter<HermesConfig>
{
    public override bool HandleNull => true;

    public override HermesConfig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartObject)
            return JsonSerializer.Deserialize<HermesConfig>(ref reader, options) ?? new();
        reader.Skip();
        return new();
    }

    public override void Write(Utf8JsonWriter writer, HermesConfig value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

/// <summary>
/// A settings section whose hand-edited value that is not an object (false, a number, a string, null) reads as the
/// section's defaults, every switch off, instead of failing the whole file and keeping the switches of the last load.
/// </summary>
internal sealed class LenientSectionJsonConverter<T> : JsonConverter<T> where T : class, new()
{
    public override bool HandleNull => true;

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartObject)
            return JsonSerializer.Deserialize<T>(ref reader, options) ?? new();
        reader.Skip();
        var fallback = new T();
        // A malformed GitHub section must not enable the implicit default host.
        if (fallback is GitHubConfig github) github.Hosts = [];
        return fallback;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

/// <summary>A string setting whose hand-edited non-string value (a number, a boolean, null) reads as empty.</summary>
internal sealed class LenientStringJsonConverter : JsonConverter<string>
{
    public override bool HandleNull => true;

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.GetString() ?? "";
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            using (JsonDocument.ParseValue(ref reader)) { }
        return "";
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

/// <summary>
/// A list of strings that keeps its string entries and skips anything else (a hand-edited number, object or null), and
/// reads any other value as an empty list, so one bad entry doesn't make the whole config fail to load.
/// </summary>
internal sealed class LenientStringListJsonConverter : JsonConverter<List<string>>
{
    public override bool HandleNull => true;

    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var list = new List<string>();
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            if (reader.TokenType is JsonTokenType.StartObject) reader.Skip();
            return list;
        }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String) { if (reader.GetString() is { } s) list.Add(s); }
            else if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var s in value ?? []) writer.WriteStringValue(s);
        writer.WriteEndArray();
    }
}

/// <summary>
/// <see cref="AgentConfig.BlockedPhoneIds"/>: an entry that is not text is left out, as it names no phone; a value that is
/// not a list, null too, makes the settings unreadable (see <see cref="ConfigLoad"/>: settings that decide who may connect
/// stay strict).
/// </summary>
internal sealed class BlockedPhoneIdsJsonConverter : JsonConverter<List<string>>
{
    private static readonly LenientStringListJsonConverter Entries = new();

    public override bool HandleNull => true;

    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.StartArray
            ? Entries.Read(ref reader, typeToConvert, options)
            : throw new JsonException("blockedPhoneIds must be a list");

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options) => Entries.Write(writer, value, options);
}

/// <summary><see cref="Shortcut.Folder"/>: a list as <see cref="LenientStringListJsonConverter"/> reads it; anything else is no folder
/// (null), not an empty one, so the key keeps its command.</summary>
internal sealed class FolderJsonConverter : JsonConverter<List<string>>
{
    private static readonly LenientStringListJsonConverter Ids = new();

    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartArray) return Ids.Read(ref reader, typeToConvert, options);
        reader.TrySkip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options) => Ids.Write(writer, value, options);
}

/// <summary>Reads loose string lists like <see cref="LenientStringListJsonConverter"/>, with null handled by the serializer.</summary>
internal sealed class LenientNullableStringListJsonConverter : JsonConverter<List<string>?>
{
    private static readonly LenientStringListJsonConverter Lists = new();

    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Lists.Read(ref reader, typeToConvert, options);

    public override void Write(Utf8JsonWriter writer, List<string>? value, JsonSerializerOptions options) =>
        Lists.Write(writer, value!, options);
}

internal sealed class ApprovalTextSizeJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    /// <summary>The Settings slider's 10 % steps, a half step rounded up as the browser rounds a range input: 155 is 160.</summary>
    internal static int Step(int size) => (size + 5) / 10 * 10;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var size) && size is >= 100 and <= 200)
            return Step(size);
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            using (JsonDocument.ParseValue(ref reader)) { }
        return 100;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value is >= 100 and <= 200 ? Step(value) : 100);
}

internal sealed class PixelShiftDistanceJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var distance) && distance is 4 or 8)
            return (int)distance;
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            using (JsonDocument.ParseValue(ref reader)) { }
        return 2;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value is 4 or 8 ? value : 2);
}

/// <summary>
/// port (#682): a whole number is kept (Normalize makes one that is not <see cref="AgentEndpoint.Valid"/> 8765), and
/// anything else (null, a string, a fraction) is 8765, as AgentEndpoint.SavedPort reads it - never an exception that
/// would cost the rest of the file. PUT /api/settings refuses such a port before it gets here.
/// </summary>
internal sealed class LocalPortJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n)) return n;
        reader.Skip();
        return AgentEndpoint.DefaultPort;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

/// <summary>
/// llamaSwap.refreshSeconds: a whole number is kept (Normalize clamps it to 10-3600), a fractional or out-of-range
/// number is rounded into that range, and anything else (null, a string, a boolean) is the 60-second default -
/// never an exception that would cost the rest of the file.
/// </summary>
internal sealed class LlamaSwapRefreshJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt32(out var n)) return n;
            if (reader.TryGetDouble(out var d) && double.IsFinite(d)) return (int)Math.Round(Math.Clamp(d, 10, 3600));
            return LlamaSwapConfig.DefaultRefreshSeconds;
        }
        reader.Skip();
        return LlamaSwapConfig.DefaultRefreshSeconds;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

/// <summary>
/// basalt.refreshSeconds: a whole number is kept (Normalize clamps it to 10-3600), a fractional or out-of-range
/// number is rounded into that range, and anything else (null, a string, a boolean) is the 30-second default -
/// never an exception that would cost the rest of the file. The same shape as <see cref="LlamaSwapRefreshJsonConverter"/>
/// with the Basalt default.
/// </summary>
internal sealed class BasaltRefreshJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt32(out var n)) return n;
            if (reader.TryGetDouble(out var d) && double.IsFinite(d)) return (int)Math.Round(Math.Clamp(d, 10, 3600));
            return BasaltConfig.DefaultRefreshSeconds;
        }
        reader.Skip();
        return BasaltConfig.DefaultRefreshSeconds;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

/// <summary>
/// night.torchMin: a whole number is kept, also when written as 1.0 or 1e0 (Normalize keeps 1, 5 or 15 and makes
/// anything else 5), and anything else (null, a string, a fraction) is the 5-minute default - never an exception that
/// would cost the rest of the file.
/// </summary>
internal sealed class TorchMinJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt32(out var n)) return n;
            if (reader.TryGetDouble(out var d) && d == Math.Floor(d) && d is >= int.MinValue and <= int.MaxValue) return (int)d;
            return 5;
        }
        reader.Skip();
        return 5;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

/// <summary>WorkBuddy's Always allow countdown: a hand-edited null, string or object reads as the default 10, so the rest
/// of the file (phone approvals turned off, say) still loads; Normalize clamps the number to 0–60.</summary>
internal sealed class AlwaysCountdownSecJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var d) && double.IsFinite(d))
            return (int)Math.Clamp(Math.Round(d), 0, 60);
        reader.Skip();
        return 10;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

public sealed class CodexBarConfig
{
    // Ollama is left out: it needs an API key and asks an online service, so it is ticked by hand.
    public string[] Providers { get; set; } = ["claude", "codex", "antigravity", "grok", "vibe"];
    public bool Rotate { get; set; } = true;
    public int PageSize { get; set; } = 2;
    public int RotateInterval { get; set; } = 8;
    public ActiveHoursConfig? ActiveHours { get; set; } = new();
    /// <summary>Opt-in: poll live Codex quotas through the local Codex CLI app-server (off by default).</summary>
    public bool CodexLiveQuota { get; set; }
    /// <summary>How often the Codex CLI and the Grok CLI are asked for quotas, in minutes. Stays on this computer.</summary>
    public int CliIntervalMinutes { get; set; } = 3;
    /// <summary>Opt-in: read a Grok Build sign-in with <c>grok usage --json</c> (off by default). A live xAI token still uses the billing host.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool GrokCliQuota { get; set; }
    /// <summary>Other Codex homes (CODEX_HOME), each with a quota card of its own next to ~/.codex and its sessions marked
    /// with its label. Paths stay on this computer; the phone only sees the labels.</summary>
    public ClaudeCredentialDir[] ExtraCodexHomes { get; set; } = [];

    /// <summary>Every field but the folders of <see cref="ExtraCodexHomes"/> and the CLI poll interval: a new field goes
    /// here too, unless it must stay on this computer (a test checks that nothing else is left out).</summary>
    public object ForPhone() => new { Providers, Rotate, PageSize, RotateInterval, CodexLiveQuota, GrokCliQuota, ActiveHours };
}

public sealed class ActiveHoursConfig
{
    private static readonly string[] Week = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    public bool Enabled { get; set; }
    public string[] Days { get; set; } = Week[..5];
    public string Start { get; set; } = "09:00";
    public string End { get; set; } = "18:00";

    internal string? Problem()
    {
        if (!IsTime(Start) || !IsTime(End)) return "Active hours times must be in HH:MM format";
        if (Start == End) return "Active hours must start and end at different times";
        if (Days is null || Days.Any(day => !Week.Contains(day))) return "Active hours has an invalid weekday";
        if (Enabled && Days.Length == 0) return "Choose at least one active day";
        return null;
    }

    internal static ActiveHoursConfig Normalize(ActiveHoursConfig? schedule)
    {
        if (schedule is null || schedule.Problem() is not null) return new();
        schedule.Days = Week.Where(schedule.Days.Contains).ToArray();
        return schedule;
    }

    private static bool IsTime(string? value) => value is { Length: 5 }
        && TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}

/// <summary>
/// weather.unit: "fahrenheit" in any case or padding, anything else "celsius". A hand-edited number or boolean must not
/// make the whole settings file unreadable, so a non-string token is skipped instead of thrown on.
/// </summary>
internal sealed class WeatherUnitJsonConverter : JsonConverter<string>
{
    public static string Normalize(string? value) => string.Equals(value?.Trim(), "fahrenheit", StringComparison.OrdinalIgnoreCase) ? "fahrenheit" : "celsius";

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return Normalize(reader.GetString());
        reader.Skip();
        return "celsius";
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(Normalize(value));
}

/// <summary>
/// weather.model: one of the Open-Meteo models the settings offer, anything else "" (Open-Meteo's best match). The value
/// goes into the phone's forecast URL, so only known names pass; like the unit, a non-string token is skipped.
/// </summary>
internal sealed class WeatherModelJsonConverter : JsonConverter<string>
{
    public static readonly string[] Models =
        ["gfs_seamless", "ecmwf_ifs025", "icon_seamless", "ukmo_seamless", "gem_seamless", "jma_seamless", "meteofrance_seamless", "cma_grapes_global"];

    public static string Normalize(string? value) =>
        Models.FirstOrDefault(m => string.Equals(m, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return Normalize(reader.GetString());
        reader.Skip();
        return "";
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(Normalize(value));
}

/// <summary>Reads/writes display.artTint as boolean false/true, the switch it was before the levels (#1802), or "vivid" /
/// "immersive": a config saved before reads the same (true is "subtle", false is "off") and is written back the same, and
/// an older phone app (it tests artTint !== false) shows the two new levels as the subtle tint.</summary>
internal sealed class ArtTintJsonConverter : JsonConverter<string>
{
    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "false" or "off" => "off",
        "vivid" => "vivid",
        "immersive" => "immersive",
        _ => "subtle",
    };

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.True) return "subtle";
        if (reader.TokenType == JsonTokenType.False) return "off";
        if (reader.TokenType == JsonTokenType.String) return Normalize(reader.GetString());
        reader.Skip();
        return "subtle";
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (value is "vivid" or "immersive") writer.WriteStringValue(value);
        else writer.WriteBooleanValue(value != "off");
    }
}

/// <summary>Reads/writes display.hour12 as boolean false/true or "auto" (follow the phone) so boolean configs stay wire-compatible.</summary>
internal sealed class Hour12JsonConverter : JsonConverter<string>
{
    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "true" or "12h" => "true",
        "auto" => "auto",
        _ => "false",
    };

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.True) return "true";
        if (reader.TokenType == JsonTokenType.False) return "false";
        if (reader.TokenType == JsonTokenType.String) return Normalize(reader.GetString());
        reader.Skip();
        return "false";
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (value == "true") writer.WriteBooleanValue(true);
        else if (value == "auto") writer.WriteStringValue("auto");
        else writer.WriteBooleanValue(false);
    }
}

/// <summary>photoBg.fit: "cover" (the default) or "contain"; a hand-edited null, non-string or unknown value reads as "cover".</summary>
internal sealed class PhotoBgFitJsonConverter : JsonConverter<string>
{
    public static string Normalize(string? value) =>
        string.Equals(value?.Trim(), PhotoBgConfig.ContainFit, StringComparison.OrdinalIgnoreCase)
            ? PhotoBgConfig.ContainFit : PhotoBgConfig.CoverFit;

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return Normalize(reader.GetString());
        reader.Skip();
        return PhotoBgConfig.CoverFit;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Normalize(value));
}

/// <summary>photoBg.position: "top", "center" (the default) or "bottom"; a hand-edited null, non-string or unknown value reads as "center".</summary>
internal sealed class PhotoBgPositionJsonConverter : JsonConverter<string>
{
    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        PhotoBgConfig.TopPosition => PhotoBgConfig.TopPosition,
        PhotoBgConfig.BottomPosition => PhotoBgConfig.BottomPosition,
        _ => PhotoBgConfig.CenterPosition,
    };

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return Normalize(reader.GetString());
        reader.Skip();
        return PhotoBgConfig.CenterPosition;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Normalize(value));
}

/// <summary>A picture's crop: a hand-edited null, string or object reads as the default, so the rest of the file still
/// loads; Normalize clamps the number.</summary>
internal abstract class CropJsonConverter(double fallback) : JsonConverter<double>
{
    public override bool HandleNull => true;

    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var d) && double.IsFinite(d)) return d;
        reader.TrySkip(); // not Skip: see OptInBoolJsonConverter
        return fallback;
    }

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}
internal sealed class CropPlaceJsonConverter() : CropJsonConverter(50);
internal sealed class CropZoomJsonConverter() : CropJsonConverter(100);

/// <summary>Only a JSON true enables the setting. A malformed value keeps the setting off.</summary>
internal sealed class OptInBoolJsonConverter : JsonConverter<bool>
{
    public override bool HandleNull => true;

    public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.True) return true;
        // TrySkip, not Skip: read from a stream, the reader's block is final only for the last buffer, and Skip throws on
        // any other block, even for a plain false. The serializer has the whole value buffered for a converter, so
        // TrySkip always gets past it.
        reader.TrySkip();
        return false;
    }

    public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) =>
        writer.WriteBooleanValue(value);
}

/// <summary>A switch that is on by default: only a real false turns it off, and any other value reads as on.</summary>
internal sealed class OptOutBoolJsonConverter : JsonConverter<bool>
{
    public override bool HandleNull => true;

    public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.False) return false;
        reader.TrySkip(); // see OptInBoolJsonConverter
        return true;
    }

    public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) => writer.WriteBooleanValue(value);
}

/// <summary>Vibe's prompt timeout: a hand-edited null, string or object reads as the default 90, so the rest
/// of the file (phone approvals turned off, say) still loads; Normalize clamps the number to 10–3600.</summary>
internal sealed class VibeTimeoutSecJsonConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var d) && double.IsFinite(d))
            return (int)Math.Clamp(Math.Round(d), 0, 3600);
        reader.Skip();
        return 90;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

/// <summary>Reads an enum from a string ("compact") or a number, and falls back to the default
/// (Off) for anything else — a hand-edited value must not fail the whole file, the same way a
/// hand-edited 0 cannot turn OptInBool on. Writes the lower-case string name.</summary>
internal sealed class OptInEnumJsonConverter<T> : JsonConverter<T> where T : struct, Enum
{
    private readonly T _default = default;

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var name = reader.GetString();
            // TryParse also answers "3" with the raw value 3 (Parse accepts undefined numeric
            // strings), so a successful parse is only final when the value is defined at all
            if (name is not null && Enum.TryParse<T>(name, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)) return parsed;
            reader.Skip();
            return _default;
        }
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n) && Enum.IsDefined(typeof(T), n))
            return (T)Enum.ToObject(typeof(T), n);
        reader.Skip();
        return _default;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString().ToLowerInvariant());
}

/// <summary>Keep optional layout flags out of legacy layouts unless they are explicitly enabled.</summary>
internal sealed class OptionalTrueJsonConverter : JsonConverter<bool?>
{
    public override bool? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.True) return true;
        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, bool? value, JsonSerializerOptions options)
    {
        if (value == true) writer.WriteBooleanValue(true);
        else writer.WriteNullValue();
    }
}
