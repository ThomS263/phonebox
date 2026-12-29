using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class ControlDeckCommandTests
{
    private sealed class Native : IDeckNative
    {
        public readonly List<string> Writes=[];
        public readonly List<(string Id,int? Volume,bool? Muted)> DeviceWrites=[];
        public List<DeckDevice> More=[];
        public List<DeckSession> Sessions=[];
        public Dictionary<string,string> Defaults=new(){{"output:1","speaker"}};
        public bool SavedDefaultIsTheDefaultOutput { get; set; }
        public DeckAudio Audio()=>new(true,null,[new("speaker","Speaker","output",true,40,false,0,2),
            new("headset","Headset","output",false,60,false,0,2),new("mic","Mic","input",true,70,true,0,1),..More],
            Sessions.ToArray(),Defaults);
        public bool CanRouteApplications => true;
        public int? RouteApplication(string application, string deviceId, CancellationToken ct)
        {
            Writes.Add($"route:{application}:{deviceId}");
            return 1;
        }
        public int? RouteStreams(IReadOnlyCollection<(string Id, int Pid)> streams, string deviceId, CancellationToken ct)
        {
            Writes.Add($"streams:{string.Join(',', streams.Select(s => $"{s.Id}/{s.Pid}"))}:{deviceId}");
            return streams.Count;
        }
        public bool Device(string id,int? volume,bool? muted,int? channel=null)
        {
            Writes.Add("device:"+id);
            DeviceWrites.Add((id,volume,muted));
            return true;
        }
        public bool Session(string id,int? volume,bool? muted){Writes.Add("session:"+id);Sessions=Sessions.Select(s=>s.Id==id?s with{Volume=volume??s.Volume,Muted=muted??s.Muted}:s).ToList();return true;}
        public bool DefaultDevice(string id,int? role=null){Writes.Add("default:"+id+":"+role);return true;}
        public IReadOnlyList<DeckMonitor> Monitors()=>[];
        public bool Brightness(string id,int value)=>false;
        public IReadOnlyList<DeckItem> Plans=[];
        public IReadOnlyList<DeckItem> PowerPlans()=>Plans;
        public bool PlatformActionResult = true;
        public string? LastPlatformTarget;
        public Task<bool> PlatformAction(string kind,string target,string? argument,int value,CancellationToken ct){Writes.Add("platform:"+kind);LastPlatformTarget=target;return Task.FromResult(PlatformActionResult);}
        public Task<IReadOnlyList<DeckMedia>> Media(CancellationToken ct)=>Task.FromResult<IReadOnlyList<DeckMedia>>([new("Spotify.exe","Spotify","Track",true,0,100000,true,true,true,false,"None")]);
        public Task<bool> MediaAction(string id,string action,long value,CancellationToken ct){Writes.Add("media:"+action);return Task.FromResult(true);}
        public void Play(string id,string file,string? device,int volume){Writes.Add("sound:"+volume);}
        public void StopSound(string? id){Writes.Add("stop:"+(id ?? ""));}
        public IReadOnlyList<DeckItem> MidiPorts()=>[];
        public void Midi(int port,string message,int value){}
        public async IAsyncEnumerable<DeckAudioPacket> Listen([System.Runtime.CompilerServices.EnumeratorCancellation]CancellationToken ct){await Task.CompletedTask;yield break;}
        public void Dispose(){}
    }
    private sealed class Fixture : IDisposable
    {
        public ConfigStore Config { get; }
        private readonly string _directory=Path.Combine(Path.GetTempPath(),"phonebox-controls-"+Guid.NewGuid().ToString("N"));
        public readonly Native Native=new();
        public readonly ControlDeck Deck;
        public long Now=1000;
        public Fixture(string controls="{}", string configFields = "")
        {
            Directory.CreateDirectory(_directory);var path=Path.Combine(_directory,"config.json");
            File.WriteAllText(path,"{\"controls\":"+controls+configFields+"}");
            Config=new ConfigStore(path);
            Deck=new(Config,Native,NullLogger<ControlDeck>.Instance,()=>Now);
        }
        public Task<DeckResult> Act(string kind,string id,int? value=null,string? op=null)=>Deck.Act(kind,id,op,value,null,null,default);
        public void Dispose(){Deck.Dispose();Directory.Delete(_directory,true);}
    }

    [Fact]
    public async Task HiddenOutputsAreMarkedAndStaySentForTheDefaultAndTheRoutes()
    {
        using var f = new Fixture("""{"hiddenOutputs":["speaker","mic","disconnected"]}""");
        var json = System.Text.Json.JsonSerializer.SerializeToElement(await f.Deck.Snapshot(default));
        var devices = json.GetProperty("audio").GetProperty("Devices").EnumerateArray().ToArray();
        Assert.Equal(3, devices.Length); // a volume widget on the default output still finds it when it is hidden
        // an input with a listed id is not hidden, and only a hidden output carries the mark
        Assert.Equal(["speaker"], devices.Where(x => x.TryGetProperty("Hidden", out var h) && h.GetBoolean()).Select(x => x.GetProperty("Id").GetString()!));
    }

    [Fact]
    public async Task NoHiddenOutputsPreservesAllDevices()
    {
        using var f = new Fixture();
        var json = System.Text.Json.JsonSerializer.SerializeToElement(await f.Deck.Snapshot(default));
        var devices = json.GetProperty("audio").GetProperty("Devices").EnumerateArray().ToArray();
        Assert.Equal(3, devices.Length);
        Assert.DoesNotContain(devices, x => x.TryGetProperty("Hidden", out _));
    }

    [Fact]
    public void HiddenOutputsAreKeptOnceAndABadListReadsAsNone()
    {
        using var f = new Fixture("""{"hiddenOutputs":["speaker",null," ","speaker","headset"]}""");
        Assert.Equal(["speaker", "headset"], f.Config.Get().Controls.HiddenOutputs);
        // a malformed list costs only itself: the rest of the section is still read
        foreach (var bad in new[] { "null", "42", "\"speaker\"", "{}" })
        {
            using var g = new Fixture($$"""{"hiddenOutputs":{{bad}},"allowPower":true}""");
            Assert.Empty(g.Config.Get().Controls.HiddenOutputs);
            Assert.True(g.Config.Get().Controls.AllowPower);
        }
        using var mixed = new Fixture("""{"hiddenOutputs":["speaker",42],"allowPower":true}""");
        Assert.Equal(["speaker"], mixed.Config.Get().Controls.HiddenOutputs);
        Assert.True(mixed.Config.Get().Controls.AllowPower);
    }

    [Fact]
    public async Task MixerRoutesOnlyFromAnOptedInWidgetOnTheRequestingPhonesEnabledPages()
    {
        using var f = new Fixture(configFields: """
            ,"phones":[{"id":"phone-a","pages":["audio"]},{"id":"phone-b","pages":["other"]}],
            "pages":[
              {"id":"audio","enabled":true,"widgets":[
                {"id":"mixer","type":"audio-mixer","options":{"routeOutput":true}},
                {"id":"default","type":"audio-mixer"}]},
              {"id":"other","enabled":true,"widgets":[]},
              {"id":"disabled","enabled":false,"widgets":[
                {"id":"mixer","type":"audio-mixer","options":{"routeOutput":true}}]}]
            """);
        f.Native.Sessions = [new("stream", "Browser", 42, "speaker", 40, false, 0, "browser-bin")];
        Task<DeckResult> Route(string phone, string? widget) =>
            f.Deck.Act("route-application", "application:browser", null, null, null, null, default,
                "headset", widget, phone);

        Assert.False((await Route("phone-b", "audio/mixer")).Ok);
        Assert.False((await Route("phone-a", "audio/default")).Ok);
        Assert.False((await Route("phone-a", "disabled/mixer")).Ok);
        Assert.False((await Route("phone-a", null)).Ok);
        Assert.Empty(f.Native.Writes);
        Assert.True((await Route("phone-a", "audio/mixer")).Ok);
        Assert.Equal(["streams:stream/42:headset"], f.Native.Writes); // the row's own stream, not every one named browser-bin
    }

    [Fact]
    public async Task AMixerRowMovesItsOwnStreams_NotAnotherAppWithTheSameProcessName()
    {
        using var f = new Fixture(configFields: """
            ,"pages":[{"id":"audio","enabled":true,"widgets":[
              {"id":"mixer","type":"audio-mixer","options":{"routeOutput":true}}]}]
            """);
        f.Native.Sessions = [
            new("desk", "Mixing desk", 20, "speaker", 40, false, 0, "python3"),
            new("desk-2", "Mixing desk", 22, "speaker", 40, false, 0, "python3", Active: false),
            new("game", "Game server", 21, "speaker", 40, false, 0, "python3")];
        Assert.True((await f.Deck.Act("route-application", "application:mixing desk", null, null, null, null, default, "headset", "audio/mixer")).Ok);
        Assert.Equal(["streams:desk/20,desk-2/22:headset"], f.Native.Writes);
    }

    [Fact]
    public async Task MixerRoutesOnlyTheApplicationsPickedOnTheWidget()
    {
        using var f = new Fixture(configFields: """
            ,"pages":[{"id":"audio","enabled":true,"widgets":[
              {"id":"list","type":"audio-mixer","options":{"routeOutput":true,"application":["spotify","browser"]}},
              {"id":"other","type":"audio-mixer","options":{"routeOutput":true,"application":["spotify"]}},
              {"id":"text","type":"audio-mixer","options":{"routeOutput":true,"application":"spotify"}},
              {"id":"old","type":"audio-mixer","options":{"routeOutput":true,"application":"browser"}},
              {"id":"all","type":"audio-mixer","options":{"routeOutput":true,"application":[]}}]}]
            """);
        f.Native.Sessions = [new("stream", "Browser", 42, "speaker", 40, false, 0, "browser-bin")];
        Task<DeckResult> Route(string widget) =>
            f.Deck.Act("route-application", "application:browser", null, null, null, null, default, "headset", "audio/" + widget);

        Assert.False((await Route("other")).Ok);
        Assert.False((await Route("text")).Ok);
        Assert.Empty(f.Native.Writes);
        Assert.True((await Route("list")).Ok);
        Assert.True((await Route("old")).Ok);
        Assert.True((await Route("all")).Ok);
    }

    [Fact]
    public async Task MixerRejectsStaleSessionsInvalidOutputsAndOverlongTargets()
    {
        using var f = new Fixture(configFields: """
            ,"pages":[{"id":"audio","enabled":true,"widgets":[
              {"id":"mixer","type":"audio-mixer","options":{"routeOutput":true}}]}]
            """);
        f.Native.Sessions = [new("stream", "Browser", 42, "speaker", 40, false, 0, "browser-bin")];
        Task<DeckResult> Route(string app, string? output) =>
            f.Deck.Act("route-application", app, null, null, null, null, default, output, "audio/mixer");

        Assert.False((await Route("application:ended", "headset")).Ok);
        Assert.False((await Route("application:browser", "mic")).Ok);
        Assert.False((await Route("application:browser", "unplugged")).Ok);
        Assert.False((await Route("application:browser", null)).Ok);
        Assert.Empty(f.Native.Writes);
        // the row goes by its streams' ids and processes, never by a name: a process name of any length is not passed on
        f.Native.Sessions[0] = f.Native.Sessions[0] with { ProcessName = new string('x', 257) };
        Assert.True((await Route("application:browser", "headset")).Ok);
        Assert.Equal(["streams:stream/42:headset"], f.Native.Writes);
    }

    private static AgentConfig Pages(string widgets, bool enabled = true) => System.Text.Json.JsonSerializer.Deserialize<AgentConfig>(
        $$"""{"pages":[{"id":"p","enabled":{{(enabled ? "true" : "false")}},"widgets":{{widgets}}}]}""",
        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    [Fact]
    public async Task RemoteArtworkRequiresAnEnabledMatchingWidgetAndReadsOnlyOnDemand()
    {
        const string pinned = """[{"type":"media-remote","options":{"player":"A","showArtwork":true}}]""";
        var config = Pages(pinned);
        var covers = new RemoteCovers();
        int reads = 0;
        var a = new DeckMedia("A", "Player", "Song", true, 0, 0, false, false, false, false, "None")
        {
            Cover = new("Artist", "Album", _ => { reads++; return Task.FromResult<byte[]?>([255, 216, 255]); })
        };
        Assert.Null(covers.Publish(covers.BeginRead(), [a], Pages(pinned, false))[0].ArtworkId);
        Assert.Null(covers.Publish(covers.BeginRead(), [a], Pages("""[{"type":"media-remote"}]"""))[0].ArtworkId);
        var result = covers.Publish(covers.BeginRead(), [a, a with { Id = "B" }], config);
        var id = Guid.ParseExact(result[0].ArtworkId!, "N");
        Assert.Null(result[1].ArtworkId);
        Assert.Equal(result[0].ArtworkId, covers.Publish(covers.BeginRead(), [a with { Position = 45 }], config)[0].ArtworkId);
        Assert.Null(await covers.Read(id, () => Pages("[]"), default));
        Assert.Equal(0, reads);
        Assert.Equal("image/jpeg", (await covers.Read(id, () => config, default))?.Mime);
        Assert.Equal(1, reads);
        covers.Publish(covers.BeginRead(), [a with { Title = "Next" }], config);
        Assert.Null(await covers.Read(id, () => config, default));
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task LateMatchingPollReusesTheIdWithoutReplacingTheNewerReader()
    {
        var config = Pages("""[{"type":"media-remote","options":{"showArtwork":true}}]""");
        var covers = new RemoteCovers();
        var player = new DeckMedia("A", "Player", "Song", true, 0, 0, false, false, false, false, "None")
        { Cover = new("", "", _ => Task.FromResult<byte[]?>([255, 216, 255])) };
        var late = covers.BeginRead();
        var disabled = covers.BeginRead();
        var latest = covers.Publish(covers.BeginRead(), [player], config)[0];
        var older = player with { Position = 10, Cover = new("", "", _ => Task.FromResult<byte[]?>(null)) };
        Assert.Null(covers.Publish(disabled, [older], Pages("[]"))[0].ArtworkId);
        var response = covers.Publish(late, [older, older with { Id = "B" }], config);
        Assert.Equal(latest.ArtworkId, response[0].ArtworkId);
        Assert.Null(response[1].ArtworkId);
        Assert.NotNull(await covers.Read(Guid.Parse(latest.ArtworkId!), () => config, default));
    }

    [Fact]
    public async Task OlderMediaCompletionCannotEvictRevisedCoverForTheSameTrack()
    {
        var config = Pages("""[{"type":"media-remote","options":{"showArtwork":true}}]""");
        var covers = new RemoteCovers();
        var reads = 0;
        var player = new DeckMedia("A", "Player", "Song", true, 0, 0, false, false, false, false, "None")
        { Cover = new("", "", _ => { reads++; return Task.FromResult<byte[]?>([255, 216, 255]); }, 1) };
        var original = covers.Publish(covers.BeginRead(), [player], config)[0];
        var slow = covers.BeginRead();
        var revised = player with { Cover = player.Cover! with { Revision = 2 } };
        var latest = covers.Publish(covers.BeginRead(), [revised], config)[0];
        Assert.NotEqual(original.ArtworkId, latest.ArtworkId);
        Assert.Null(covers.Publish(slow, [player], config)[0].ArtworkId);
        Assert.Equal(0, reads);
        Assert.Null(await covers.Read(Guid.Parse(original.ArtworkId!), () => config, default));
        Assert.NotNull(await covers.Read(Guid.Parse(latest.ArtworkId!), () => config, default));
        Assert.Equal(1, reads);
        Assert.Equal(latest.ArtworkId, covers.Publish(covers.BeginRead(), [revised], config)[0].ArtworkId);
    }

    [Fact]
    public async Task RemoteArtworkDiscardsStaleAndNonImageResponses()
    {
        var config = Pages("""[{"type":"media-remote","options":{"showArtwork":true}}]""");
        var covers = new RemoteCovers();
        var pending = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var player = new DeckMedia("A", "Player", "Song", true, 0, 0, false, false, false, false, "None")
        { Cover = new("", "", _ => pending.Task) };
        var first = covers.Publish(covers.BeginRead(), [player], config)[0];
        var read = covers.Read(Guid.Parse(first.ArtworkId!), () => config, default);
        // Portable players share the id "current" even when the app changes.
        var second = covers.Publish(covers.BeginRead(), [player with { Name = "Another player",
            Cover = new("", "", _ => Task.FromResult<byte[]?>("<html>"u8.ToArray())) }], config)[0];
        Assert.NotEqual(first.ArtworkId, second.ArtworkId);
        pending.SetResult([255, 216, 255]);
        Assert.Null(await read);
        Assert.Null(await covers.Read(Guid.Parse(second.ArtworkId!), () => config, default));
    }

    [Theory]
    [InlineData("""[{"type":"equalizer","options":{"control":true}}]""", true, true)]
    [InlineData("""[{"type":"stack","options":{"widgets":[{"type":"equalizer","options":{"control":true}}]}}]""", true, true)]
    [InlineData("""[{"type":"equalizer"}]""", true, false)] // the option is off by default
    [InlineData("""[{"type":"equalizer","options":{"control":false}}]""", true, false)]
    [InlineData("""[{"type":"equalizer","options":{"control":true}}]""", false, false)] // on a disabled page
    [InlineData("""[{"type":"device-volume","options":{"control":true}}]""", true, false)]
    [InlineData("[]", true, false)]
    public void TheEqualizerNeedsItsWidgetWithTheControlOptionOnAnEnabledPage(string widgets, bool pageEnabled, bool shown) =>
        Assert.Equal(shown, ControlDeck.EqualizerShown(Pages(widgets, pageEnabled)));

    [Theory]
    [InlineData("on",null,"")]
    [InlineData("band",50,"5")]
    [InlineData("reset",null,"")]
    public async Task ThePhoneCannotControlTheEqualizerWithoutTheOption(string op,int? value,string id)
    {
        // no page holds an Equalizer widget that allows it: the phone can neither start the filter chain nor move a band
        using var f=new Fixture();
        var r=await f.Act("equalizer",id,value,op);
        Assert.False(r.Ok);
        Assert.Contains("equalizer",r.Error);
    }
    [Fact]
    public async Task APowerPlanChosenOnThePhoneIsShownActiveAtOnce()
    {
        using var f=new Fixture();
        f.Native.Plans=[new("balanced","Balanced","power-plan","Active"),new("turbo","Turbo","power-plan","Available")];
        await f.Deck.Snapshot(default);
        var job=(Task?)typeof(ControlDeck).GetField("_hardwareJob",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(f.Deck);
        if(job is not null) await job;
        Assert.True((await f.Act("power-plan","turbo")).Ok);
        // the computer is read again only after 30 s: the plan shown is the one just chosen, not the last read
        var json=System.Text.Json.JsonSerializer.Serialize(await f.Deck.Snapshot(default));
        var plans=System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("powerPlans").EnumerateArray()
            .ToDictionary(p=>p.GetProperty("Id").GetString()!,p=>p.GetProperty("State").GetString());
        Assert.Equal("Active",plans["turbo"]);Assert.Equal("Available",plans["balanced"]);
        Assert.False((await f.Act("power-plan","unknown")).Ok);
    }
    [Fact]
    public async Task AProfileEndsAtAMacroThatIsStillRunningButATapOnItsKeyIsFine()
    {
        var id = "busy-" + Guid.NewGuid().ToString("N");
        using var f = new Fixture("""{"profiles":[{"id":"profile","actions":["shortcut:ID"]}]}""".Replace("ID", id),
            ""","shortcuts":[{"id":"ID","label":"Busy","cmd":"builtin:macro","steps":["repeat:1","endrepeat"]}]""".Replace("ID", id));
        using (MacroFlow.Enter(new Shortcut { Id = id }))
        {
            Assert.False((await f.Act("profile", "profile")).Ok);
            Assert.True((await f.Act("action", "shortcut:" + id)).Ok);
        }
        Assert.True((await f.Act("profile", "profile")).Ok);
    }
    [Fact]
    public async Task MissingExplicitProfileDeviceDoesNotWriteAnyLevels()
    {
        using var f=new Fixture("""{"profiles":[{"id":"profile","output":"unplugged","levels":[{"kind":"device","id":"speaker","volume":20,"muted":false}]}]}""");
        Assert.False((await f.Act("profile","profile")).Ok);Assert.Empty(f.Native.Writes);
    }
    [Fact]
    public async Task AProfileLevelSavedForTheSystemOutputSetsTheDefaultOutput()
    {
        // captured while only the system output was listed (macOS before its Core Audio devices): "default" is the default output now
        using var f=new Fixture("""{"profiles":[{"id":"profile","levels":[{"kind":"device","id":"default","volume":20,"muted":false}]}]}""");
        f.Native.SavedDefaultIsTheDefaultOutput=true;
        Assert.True((await f.Act("profile","profile")).Ok);
        Assert.Equal(["device:speaker"],f.Native.Writes);
    }
    [Fact]
    public async Task AProfileLevelForADeviceNamedDefaultIsNotMovedOutsideMacOs()
    {
        // a Pulse sink can itself be named "default": when it is gone the profile is refused, its level does not go to the default output
        using var f=new Fixture("""{"profiles":[{"id":"profile","levels":[{"kind":"device","id":"default","volume":20,"muted":false}]}]}""");
        Assert.False((await f.Act("profile","profile")).Ok);
        Assert.Empty(f.Native.Writes);
    }
    [Fact]
    public void ACapturedProfileKeepsOnlyTheMuteChoiceOfAMicrophoneWithOnlyAMute()
    {
        using var f=new Fixture();
        f.Native.More.Add(new("conf","Conference mic","input",false,100,true,0,1,HasVolume:false));
        var level=Assert.Single(f.Deck.CaptureProfile().Levels,l=>l.Id=="conf");
        Assert.True(level.Muted);
    }
    [Fact]
    public async Task AnOlderProfileLevelForAMicrophoneWithOnlyAMuteSetsOnlyItsMute()
    {
        using var f=new Fixture(
            """{"profiles":[{"id":"profile","levels":[{"kind":"device","id":"conf","volume":100,"muted":true}]}]}""");
        f.Native.More.Add(new("conf","Conference mic","input",false,100,false,0,1,HasVolume:false));
        Assert.True((await f.Act("profile","profile")).Ok);
        Assert.Equal([("conf",(int?)null,(bool?)true)],f.Native.DeviceWrites);
    }
    [Fact]
    public async Task ExplicitProfileOutputOverridesCapturedRoleSelection()
    {
        using var f=new Fixture("""{"profiles":[{"id":"profile","output":"headset","defaults":{"output:1":"speaker"},"levels":[]}]}""");
        Assert.True((await f.Act("profile","profile")).Ok);
        Assert.Equal(["default:speaker:1","default:headset:"],f.Native.Writes);
    }
    [Fact]
    public async Task PhoneCannotProvideAnExecutableOrUnknownTarget()
    {
        using var f=new Fixture();
        Assert.False((await f.Act("action","powershell.exe")).Ok);
        Assert.False((await f.Act("device","unplugged",50)).Ok);
        Assert.False((await f.Act("session","ended",50)).Ok);
        Assert.False((await f.Act("device","speaker",101)).Ok);
        Assert.False((await f.Act("device","speaker")).Ok);
        Assert.Empty(f.Native.Writes);
    }
    [Fact]
    public async Task GroupedApplicationVolumeUpdatesEveryMatchingSessionAcrossOutputs()
    {
        using var f=new Fixture();
        f.Native.Sessions=
        [
            new("chrome-speakers","Chrome",10,"speaker",100,false,0),
            new("chrome-headset","chrome",11,"headset",32,true,0),
            new("other","OpenCode",12,"speaker",80,false,0),
        ];
        Assert.True((await f.Act("session","application:CHROME",55)).Ok);
        Assert.Equal(["session:chrome-speakers","session:chrome-headset"],f.Native.Writes);
        Assert.All(f.Native.Sessions.Where(s=>s.Name.Equals("chrome",StringComparison.OrdinalIgnoreCase)),s=>Assert.Equal(55,s.Volume));
        Assert.Equal(80,f.Native.Sessions.Single(s=>s.Name=="OpenCode").Volume);
    }
    [Fact]
    public async Task SnapshotGroupsApplicationSessionsAcrossOutputs()
    {
        using var f=new Fixture();
        f.Native.Sessions=
        [
            new("chrome-speakers","Chrome",10,"speaker",100,false,.2f),
            new("chrome-headset","chrome",11,"headset",32,true,.8f),
            new("other","OpenCode",12,"speaker",80,false,.1f),
        ];
        var json=System.Text.Json.JsonSerializer.Serialize(await f.Deck.Snapshot(default));
        using var document=System.Text.Json.JsonDocument.Parse(json);
        var sessions=document.RootElement.GetProperty("audio").GetProperty("Sessions");
        var chrome=Assert.Single(sessions.EnumerateArray(),s=>s.GetProperty("Id").GetString()=="application:chrome");
        Assert.Equal(.8,chrome.GetProperty("Peak").GetDouble(),.001);
        Assert.Equal(100,chrome.GetProperty("Volume").GetInt32());
        Assert.Equal(["speaker", "headset"], chrome.GetProperty("OutputDeviceIds").EnumerateArray().Select(d => d.GetString()));
    }
    [Fact]
    public async Task SnapshotHidesInactiveSessionsButGroupedWritesStillReachThem()
    {
        using var f=new Fixture();
        f.Native.Sessions=
        [
            new("active","Friendly app",10,"speaker",100,false,0,"rawapp",true),
            new("inactive","Friendly app",10,"headset",40,false,0,"rawapp",false),
        ];
        var json=System.Text.Json.JsonSerializer.Serialize(await f.Deck.Snapshot(default));
        using var document=System.Text.Json.JsonDocument.Parse(json);
        Assert.Single(document.RootElement.GetProperty("audio").GetProperty("Sessions").EnumerateArray());
        Assert.True((await f.Act("session","application:friendly app",55)).Ok);
        Assert.Equal(["session:active","session:inactive"],f.Native.Writes);
    }
    [Fact]
    public async Task UnknownProcessesDoNotCollapseIntoOneApplication()
    {
        using var f=new Fixture();
        f.Native.Sessions=
        [
            new("unknown-one","Application",10,"speaker",100,false,0,"",true),
            new("unknown-two","Application",11,"speaker",80,false,0,"",true),
        ];
        var json=System.Text.Json.JsonSerializer.Serialize(await f.Deck.Snapshot(default));
        using var document=System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(2,document.RootElement.GetProperty("audio").GetProperty("Sessions").GetArrayLength());
    }
    [Fact]
    public async Task GroupedSessionIdFromAnExistingPhoneUpdatesEveryCopy()
    {
        using var f=new Fixture();
        f.Native.Sessions=
        [
            new("system-speakers","System sounds",0,"speaker",100,false,0),
            new("system-headset","System sounds",0,"headset",70,false,0),
        ];
        Assert.True((await f.Act("session","application:System sounds",40)).Ok);
        Assert.Equal(["session:system-speakers","session:system-headset"],f.Native.Writes);
        Assert.All(f.Native.Sessions,s=>Assert.Equal(40,s.Volume));
    }
    [Fact]
    public async Task PowerActionsCannotBypassOptInOrHoldNonce()
    {
        using var f=new Fixture("""{"allowPower":true}""");
        Assert.False((await f.Act("power","shutdown")).Ok);
        Assert.False((await f.Act("power","hibernate")).Ok);
        Assert.False((await f.Act("power-arm","format-drive")).Ok);
        Assert.Empty(f.Native.Writes);
    }

    [Fact]
    public async Task HibernatePowerActionRequiresOptInAndHoldAndReportsUnavailableCleanly()
    {
        using (var disabled = new Fixture())
        {
            var refused = await disabled.Act("power-arm", "hibernate");
            Assert.False(refused.Ok);
            Assert.Equal("Enable power controls in desktop settings", refused.Error);
        }

        using (var hiddenWidget = new Fixture("""{"allowPower":true}"""))
        {
            var blocked = await hiddenWidget.Act("power-arm", "hibernate");
            Assert.False(blocked.Ok);
        }

        var cfgDir = Path.Combine(Path.GetTempPath(), "phonebox-hibernate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cfgDir);
        try
        {
            var cfgPath = Path.Combine(cfgDir, "config.json");
            File.WriteAllText(cfgPath, """{"controls":{"allowPower":true},"pages":[{"id":"p1","enabled":true,"widgets":[{"id":"pc1","type":"power-controls","options":{"showHibernate":true}}]}]}""");
            var store = new ConfigStore(cfgPath);
            var native = new Native();
            using var deck = new ControlDeck(store, native, NullLogger<ControlDeck>.Instance, () => 1000);

            var armed = await deck.Act("power-arm", "hibernate", null, null, null, null, default);
            var armedFail = await deck.Act("power-arm", "hibernate", null, null, null, null, default);
            Assert.True(armed.Ok);
            Assert.NotNull(armed.Lease);
            Assert.True(armedFail.Ok);
            Assert.NotNull(armedFail.Lease);

            // too early (< 1500 ms hold)
            Assert.False((await deck.Act("power", "hibernate", null, null, null, armed.Lease, default)).Ok);

            await Task.Delay(1600);
            var ok = await deck.Act("power", "hibernate", null, null, null, armed.Lease, default);
            Assert.True(ok.Ok);
            Assert.Null(ok.Error);
            Assert.Equal("hibernate", native.LastPlatformTarget);

            // disabled/unsupported on Windows returns a clean error instead of throwing
            native.PlatformActionResult = false;
            var fail = await deck.Act("power", "hibernate", null, null, null, armedFail.Lease, default);
            Assert.False(fail.Ok);
            Assert.Equal("Hibernation is disabled or not supported on this device", fail.Error);
        }
        finally
        {
            if (Directory.Exists(cfgDir)) Directory.Delete(cfgDir, true);
        }
        // non-Windows portable backend returns false cleanly
        using var portable = new PortableDeckNative(new AudioControl(), new MediaMonitor(NullLogger<MediaMonitor>.Instance), _ => null);
        Assert.False(await portable.PlatformAction("power", "hibernate", null, 0, default));
    }
    [Fact]
    public async Task ZeroSoundVolumeIsPreserved()
    {
        using var f=new Fixture("""{"actions":[{"id":"sound","kind":"sound","target":"configured.wav","value":0}]}""");
        Assert.True((await f.Act("action","sound")).Ok);Assert.Equal(["sound:0"],f.Native.Writes);
    }
    [Fact]
    public async Task SleepFadesOnlyTheSelectedPlayerThenPausesAndRestoresVolume()
    {
        using var f=new Fixture();
        f.Native.Sessions=[new("spotify-session","Spotify",123,"speaker",80,false,0),new("browser","Chrome",124,"speaker",55,false,0)];
        Assert.True((await f.Act("sleep","Spotify.exe",1)).Ok);
        f.Now+=45_000;await f.Deck.TickSleep(default);
        Assert.Equal(40,f.Native.Sessions[0].Volume);Assert.Equal(55,f.Native.Sessions[1].Volume);
        f.Now+=15_000;await f.Deck.TickSleep(default);
        Assert.Equal(80,f.Native.Sessions[0].Volume);Assert.Equal(55,f.Native.Sessions[1].Volume);
        Assert.Contains("media:pause",f.Native.Writes);
    }
    [Fact]
    public async Task SleepFadePreservesManualVolumeChanges()
    {
        using var f=new Fixture();f.Native.Sessions=[new("spotify-session","Spotify",123,"speaker",80,false,0)];
        Assert.True((await f.Act("sleep","Spotify.exe",1)).Ok);
        f.Now+=45_000;await f.Deck.TickSleep(default);Assert.Equal(40,f.Native.Sessions[0].Volume);
        f.Native.Sessions[0]=f.Native.Sessions[0] with{Volume=65};
        f.Now+=15_000;await f.Deck.TickSleep(default);Assert.Equal(65,f.Native.Sessions[0].Volume);
    }

    /// <summary>
    /// Verifies disabled controls stay hidden from snapshots, refuse execution (while still allowing stop),
    /// stop running instances on disable, and preserve profile/Spotify/default-enabled semantics.
    /// </summary>
    [Fact]
    public async Task DisabledControlIsHiddenRejectedAndStopped()
    {
        using var f=new Fixture("""{"actions":[{"id":"r1","label":"Station 1","kind":"radio","target":"https://example.com/1","value":80,"enabled":false},{"id":"r2","label":"Station 2","kind":"radio","target":"https://example.com/2","value":80,"enabled":true},{"id":"s1","label":"Chime","kind":"sound","target":"chime.wav","value":50,"enabled":false}]}""");
        var snap=System.Text.Json.JsonSerializer.Serialize(await f.Deck.Snapshot(default));
        Assert.DoesNotContain("\"r1\"",snap);
        Assert.Contains("\"r2\"",snap);
        var res=await f.Act("action","r1");
        Assert.False(res.Ok);
        Assert.Equal("Control is disabled",res.Error);
        var stopRadio=await f.Act("action","r1",op:"stop");
        Assert.True(stopRadio.Ok);
        var stopSound=await f.Act("action","s1",op:"stop");
        Assert.True(stopSound.Ok);
        f.Deck.StopDisabledControls();
        Assert.Contains("stop:r1",f.Native.Writes);
        Assert.Contains("stop:s1",f.Native.Writes);
        Assert.DoesNotContain("stop:r2",f.Native.Writes);
    }

    /// <summary>
    /// Verifies disabled playlist controls return "Control is disabled", profiles skip disabled actions,
    /// disabled tasks/servers can still be stopped, and missing JSON "enabled" defaults to true.
    /// </summary>
    [Fact]
    public async Task DisabledPlaylistProfileAndDefaultEnablementBehaveSafely()
    {
        var dir=Path.Combine(Path.GetTempPath(),"phonebox-ctrl-disabled-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cfgPath=Path.Combine(dir,"config.json");
            File.WriteAllText(cfgPath,"""
                {"controls":{
                  "actions":[
                    {"id":"pl1","label":"Chill","kind":"playlist","target":"spotify:playlist:37i9dQZF1DX4WYpdgoIcn6","enabled":false},
                    {"id":"r1","label":"Disabled Radio","kind":"radio","target":"https://example.com/1","value":70,"enabled":false},
                    {"id":"r2","label":"Enabled Radio","kind":"radio","target":"https://example.com/2","value":75},
                    {"id":"t1","label":"Disabled Task","kind":"task","target":"missing-shortcut","enabled":false}
                  ],
                  "profiles":[{"id":"p1","label":"Mix","levels":[],"actions":["r1","r2"]}]
                }}
                """);
            var cfg=new ConfigStore(cfgPath);
            Assert.True(cfg.Get().Controls.Actions.First(a=>a.Id=="r2").Enabled);

            using var spotify=new SpotifyControl(cfg,new AgentEndpoint(19885),new HttpClient());
            var spRes=await spotify.Act("playlist","pl1",CancellationToken.None);
            Assert.False(spRes.Ok);
            Assert.Equal("Control is disabled",spRes.Error);

            var native=new Native();
            using var deck=new ControlDeck(cfg,native,NullLogger<ControlDeck>.Instance,()=>1000);
            var taskStop=await deck.Act("action","t1","stop",null,null,null,default);
            Assert.False(taskStop.Ok);
            Assert.Equal("This task is not running",taskStop.Error);

            var profRes=await deck.Act("profile","p1",null,null,null,null,default);
            Assert.True(profRes.Ok);
            Assert.Contains("sound:75",native.Writes);
            Assert.DoesNotContain("sound:70",native.Writes);
        }
        finally
        {
            try{Directory.Delete(dir,true);}catch{}
        }
    }
}
