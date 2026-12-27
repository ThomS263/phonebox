using PhoneBox.Agent;
using Xunit;

/// <summary>Which MPRIS player Now Playing shows and controls on Linux, from <c>playerctl --all-players metadata</c>.</summary>
public sealed class LinuxMediaPlayerTests
{
    [Theory]
    [InlineData(null, "http://localhost:8096/Items/123/Images/Primary", false)]
    [InlineData(" http://LOCALHOST:8096/ ", "http://localhost:8096/Items/123/Images/Primary?width=300", true)]
    [InlineData("http://localhost:8096", "https://localhost:8096/art", false)]
    [InlineData("http://localhost:8096", "http://localhost:8765/art", false)]
    [InlineData("http://localhost:8096", "http://127.0.0.1:8096/art", false)]
    [InlineData("http://localhost:8096", "http://user@localhost:8096/art", false)]
    [InlineData("http://localhost:8096?token=secret", "http://localhost:8096/art", false)]
    [InlineData("file:///tmp/art.jpg", "file:///tmp/art.jpg", false)]
    public void OnlyTheConfiguredArtworkOriginIsTrusted(string? configured, string url, bool expected)
    {
        var origin = ConfigStore.NormalizeMediaArtworkOrigin(configured);
        Assert.Equal(expected, MediaMonitor.IsTrustedArtOrigin(url, origin));
    }

    private static string Line(string instance, string status, string title, string name) =>
        $"{instance}\t{status}\t{title}\tArtist\tAlbum\t1000000\t200000000\thttps://example.com/a.jpg\t{name}";

    [Fact]
    public void APlayingPlayerWinsOverAPausedOneListedFirst()
    {
        // without playerctld, playerctl's default player is the first one: a paused tab hid the music
        var lines = Line("chromium.instance42", "Paused", "Old tab", "chromium") + "\n" + Line("spotify", "Playing", "Song", "spotify") + "\n";
        var f = MediaMonitor.PickPlayer(lines, null)!;
        Assert.Equal("spotify", f[0]);
        Assert.Equal("Song", f[2]);
    }

    [Fact]
    public void TheShownPlayerStaysWhilePlayingAndAfterItPauses()
    {
        var both = Line("firefox.instance_1_9", "Playing", "Video", "firefox") + "\n" + Line("vlc", "Playing", "Film", "vlc");
        Assert.Equal("vlc", MediaMonitor.PickPlayer(both, "vlc")![0]);  // two playing: no flipping between them
        var paused = Line("firefox.instance_1_9", "Stopped", "Video", "firefox") + "\n" + Line("vlc", "Paused", "Film", "vlc");
        Assert.Equal("vlc", MediaMonitor.PickPlayer(paused, "vlc")![0]); // paused: still the one to resume
        Assert.Equal("firefox.instance_1_9", MediaMonitor.PickPlayer(paused, "gone")![0]); // gone: the first
    }

    private static string NoLength(string instance, string status, string title, string name) =>
        $"{instance}\t{status}\t{title}\tArtist\t\t0\t\tfile:///tmp/a.png\t{name}";

    [Fact]
    public void APlayingPlayerWithALengthWinsOverOneWithout()
    {
        // Firefox's own MPRIS player has no length; KDE's Plasma Integration add-on publishes the same tab with one (#932)
        var lines = NoLength("firefox.instance_1_9", "Playing", "Video", "firefox") + "\n"
            + Line("plasma-browser-integration", "Playing", "(3) Video - YouTube", "plasma-browser-integration");
        Assert.Equal("plasma-browser-integration", MediaMonitor.PickPlayer(lines, null)![0]);
        Assert.Equal("plasma-browser-integration", MediaMonitor.PickPlayer(lines, "gone")![0]);
        // only playing ones count: a paused player with a length does not beat one that plays
        var paused = NoLength("firefox.instance_1_9", "Playing", "Video", "firefox") + "\n" + Line("vlc", "Paused", "Film", "vlc");
        Assert.Equal("firefox.instance_1_9", MediaMonitor.PickPlayer(paused, null)![0]);
    }

    [Fact]
    public void AShownPlayerWithoutALengthIsKeptWhileItPlays()
    {
        // another playing player with a length, but something else: no switching
        var lines = NoLength("firefox.instance_1_9", "Playing", "Video", "firefox") + "\n" + Line("vlc", "Playing", "Film", "vlc");
        Assert.Equal("firefox.instance_1_9", MediaMonitor.PickPlayer(lines, "firefox.instance_1_9")![0]);
        // the shown one with a length stays too, whoever else plays
        var both = NoLength("firefox.instance_1_9", "Playing", "Video", "firefox") + "\n" + Line("vlc", "Playing", "Video", "vlc");
        Assert.Equal("vlc", MediaMonitor.PickPlayer(both, "vlc")![0]);
        // an empty title is not the same thing as any other
        var untitled = NoLength("firefox.instance_1_9", "Playing", "", "firefox") + "\n" + Line("vlc", "Playing", "Film", "vlc");
        Assert.Equal("firefox.instance_1_9", MediaMonitor.PickPlayer(untitled, "firefox.instance_1_9")![0]);
    }

    [Theory]
    [InlineData("200000000", 200_000)]
    [InlineData("0", 0)]
    [InlineData("", 0)]
    [InlineData("nope", 0)]
    [InlineData("-1", 0)]
    [InlineData("9223372036854775807", 0)] // Chromium's live-stream sentinel (long.MaxValue microseconds)
    public void AnUnusableMprisLengthIsNoLength(string raw, long ms) =>
        Assert.Equal(ms, MediaMonitor.MprisLengthMs(raw));

    [Fact]
    public void AChromiumLiveSentinelDoesNotCountAsALength()
    {
        // both playing and nothing shown yet: the song with a real length wins over a live stream whose length is a sentinel
        var live = "chromium.instance1\tPlaying\tStream\tChannel\t\t1000\t9223372036854775807\thttps://example.com/a.jpg\tchromium";
        var song = Line("spotify", "Playing", "Song", "spotify");
        Assert.Equal("spotify", MediaMonitor.PickPlayer(live + "\n" + song, null)![0]);
        // on its own the live stream is still the player to show; the snapshot length is what drops the timeline
        Assert.Equal("chromium.instance1", MediaMonitor.PickPlayer(live, null)![0]);
        Assert.Equal(0, MediaMonitor.MprisLengthMs("9223372036854775807"));
    }

    [Fact]
    public void AShownPlayerWithoutALengthStaysEvenForASimilarTitle()
    {
        // the shown player stays while it plays: a title that holds the shown one's ("Live" in "Live at …") may be
        // something else entirely, so it is no reason to switch
        var lines = NoLength("firefox.instance_1_9", "Playing", "Live", "firefox") + "\n"
            + Line("spotify", "Playing", "Live at Wembley", "spotify");
        Assert.Equal("firefox.instance_1_9", MediaMonitor.PickPlayer(lines, "firefox.instance_1_9")![0]);
        // once it stops playing, the playing one with a length is taken
        var stopped = NoLength("firefox.instance_1_9", "Paused", "Live", "firefox") + "\n"
            + Line("spotify", "Playing", "Live at Wembley", "spotify");
        Assert.Equal("spotify", MediaMonitor.PickPlayer(stopped, "firefox.instance_1_9")![0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("No players found\n")]
    [InlineData("vlc\tPlaying\tonly three")]
    public void NoCompleteLineIsNothingPlaying(string? lines) => Assert.Null(MediaMonitor.PickPlayer(lines, null));

    [Fact]
    public void ATitleWithATabLeftAsIsStillParsesTheOtherPlayers()
    {
        var lines = "broken\n" + Line("mpv", "Playing", "Track", "mpv");
        Assert.Equal("mpv", MediaMonitor.PickPlayer(lines, null)![0]);
    }

    [Theory]
    [InlineData("firefox", "Firefox")]
    [InlineData("chromium", "Chromium")]
    [InlineData("vlc", "VLC")]
    [InlineData("plasma-browser-integration", "Browser")]
    [InlineData("kdeconnect", "KDE Connect")]
    [InlineData("spotify", "Spotify")]
    [InlineData("elisa", "Elisa")]
    [InlineData("", "Player")]
    public void ThePlayerNameReadsAsTheApp(string name, string app) => Assert.Equal(app, MediaMonitor.PlayerApp(name));

    [Fact]
    public void ControlsGoToTheShownPlayer()
    {
        Assert.Equal(["--player", "firefox.instance_1_9", "play-pause"], MediaMonitor.PlayerctlArgs("firefox.instance_1_9", "play-pause"));
        Assert.Equal(["next"], MediaMonitor.PlayerctlArgs(null, "next"));
    }

    [Fact]
    public void AFailingPlayerAfterACompleteLineKeepsTheOneThatAnswered()
    {
        if (OperatingSystem.IsWindows()) return;
        // playerctl --all-players prints the players it read, then exits 1 when another one fails (a player leaving the
        // bus): Now Playing keeps the one that answered, and a half-written line does not count
        var printed = Line("spotify", "Playing", "Song", "spotify") + "\nvlc\tPlay";
        string[] script = ["-c", "printf '%s' \"$1\"; echo 'Could not execute command: player vanished' >&2; exit 1", "sh", printed];
        Assert.Null(Sh.Run("/bin/sh", script)); // a control command still fails on a nonzero exit
        var kept = Sh.RunKeepingOutput("/bin/sh", script);
        Assert.Equal(printed, kept);
        var f = MediaMonitor.PickPlayer(kept, null)!;
        Assert.Equal("spotify", f[0]);
        Assert.Equal("Song", f[2]);
    }

    [Fact]
    public void OnlyStoppedPlayersAreIgnoredAfterAPlayerctlCrash()
    {
        const string statuses = "N2215\tStopped\nbrave.instance3410\tPlaying\nvlc\tPaused\n";
        Assert.Equal(["N2215"], MediaMonitor.StoppedPlayerInstances(statuses));
    }

    [Fact]
    public void IgnoredPlayersAreRemovedWhenTheyLeaveOrResume()
    {
        const string statuses = "N2215\tPlaying\nbrave.instance3410\tPlaying\n";
        Assert.Empty(MediaMonitor.RetainStoppedPlayers(["N2215", "gone"], statuses));
        Assert.Equal(["N2215"], MediaMonitor.RetainStoppedPlayers(["N2215", "gone"], "N2215\tStopped\n"));
        Assert.Equal(["N2215"], MediaMonitor.RetainStoppedPlayers(["N2215"], "N2215\tPlaying\n", complete: false));
    }

    [Fact]
    public void StaleIgnoredPlayerRefreshCannotOverwriteANewerStoppedObservation()
    {
        Assert.Equal(["N2215"], MediaMonitor.RetainIgnoredPlayersFromRefresh(
            ["N2215"], "N2215\tPlaying\n", complete: true, observedRevision: 4, currentRevision: 5));
        Assert.Empty(MediaMonitor.RetainIgnoredPlayersFromRefresh(
            ["N2215"], "N2215\tPlaying\n", complete: true, observedRevision: 5, currentRevision: 5));
    }

    [Fact]
    public void IncompleteStatusEnumerationKeepsLastKnownRowsOnlyForIgnoredPlayers()
    {
        const string previous = "N2215\tStopped\nvlc\tPaused\n";
        const string partial = "spotify\tPlaying\n";
        Assert.Equal("spotify\tPlaying\nN2215\tStopped",
            MediaMonitor.MergeIgnoredPlayerStatusRows(previous, partial, ["N2215"]));
        Assert.Equal("N2215\tPlaying",
            MediaMonitor.MergeIgnoredPlayerStatusRows(previous, "N2215\tPlaying\n", ["N2215"]));
    }

    [Theory]
    [InlineData(134, true)]
    [InlineData(139, true)]
    [InlineData(1, false)]
    [InlineData(0, false)]
    public void OnlySignalStylePlayerctlExitsTriggerTheWorkaround(int exitCode, bool expected) =>
        Assert.Equal(expected, MediaMonitor.IsPlayerctlCrashExit(exitCode));

    [Theory]
    [InlineData("Error: GDBus.Error:org.freedesktop.DBus.Error.InvalidArgs: No such property 'Metadata'", true)]
    [InlineData("Error: GDBus.Error:org.freedesktop.DBus.Error.ServiceUnknown", false)]
    [InlineData(null, false)]
    public void OnlyTheMissingMprisMetadataPropertyIsQuarantined(string? error, bool expected) =>
        Assert.Equal(expected, MediaMonitor.IsMissingMprisMetadata(error));

    [Fact]
    public void PlayerctlIgnoreOptionsAreCombinedBeforeTheOriginalArguments()
    {
        Assert.Equal(["--ignore-player=N2215,vlc", "--all-players", "metadata"],
            MediaMonitor.PlayerctlReadArgs(["N2215", "vlc"], "--all-players", "metadata"));
        Assert.Equal(["--all-players", "metadata"], MediaMonitor.PlayerctlReadArgs([], "--all-players", "metadata"));
    }

    [Fact]
    public void AMissingToolKeepsNoOutput() => Assert.Null(Sh.RunKeepingOutput("/nonexistent/playerctl", "metadata"));

    // Now Playing's volume row finds the player's own stream by this name (ControlDeck.MediaSessions)
    private static string[] Fields(string line) => line.Split('\t');

    [Theory]
    [InlineData("spotify", "spotify")]
    [InlineData("firefox", "firefox")]
    [InlineData("vlc", "vlc")]
    [InlineData("Sidra", "sidra")]
    public void ThePlayersNameIsWhatItsStreamsAreCalled(string name, string expected) =>
        Assert.Equal(expected, MediaMonitor.LinuxSourceId(Fields(Line(name + ".instance_1_9", "Playing", "T", name)), null, _ => null));

    [Fact]
    public void KdesBrowserIntegrationSpeaksForTheBrowserThatStartedIt()
    {
        var kde = Fields(Line("plasma-browser-integration", "Playing", "Video", "plasma-browser-integration") + "\t4006");
        Assert.Equal("firefox", MediaMonitor.LinuxSourceId(kde, null, pid => pid == 4006 ? "firefox" : null));
        Assert.Equal("chrome", MediaMonitor.LinuxSourceId(kde, null, _ => "chrome"));
    }

    [Fact]
    public void StartedThroughThePortalItFallsBackToTheOneBrowserWithAPlayer()
    {
        // a Firefox that starts the add-on's host through the desktop portal: kde:pid is the portal, not the browser
        var kde = Line("plasma-browser-integration", "Playing", "Video", "plasma-browser-integration") + "\t4006";
        var portal = (Func<int, string?>)(_ => "xdg-desktop-portal");
        var lines = NoLength("firefox.instance_1_9", "Playing", "Video", "firefox") + "\n" + kde + "\n" + Line("spotify", "Paused", "Song", "spotify");
        Assert.Equal("firefox", MediaMonitor.LinuxSourceId(Fields(kde), lines, portal));
        // two browsers: which one plays is unknown, so the row keeps the master volume
        var two = lines + "\n" + Line("chromium.instance42", "Paused", "Tab", "chromium");
        Assert.Null(MediaMonitor.LinuxSourceId(Fields(kde), two, portal));
        Assert.Null(MediaMonitor.LinuxSourceId(Fields(kde), kde, portal));
    }

    [Fact]
    public void BrowserAttributionCountsPlayersHiddenFromTheMetadataQuery()
    {
        var kde = Fields(Line("plasma-browser-integration", "Playing", "Video", "plasma-browser-integration"));
        var statuses = "plasma-browser-integration\tPlaying\nfirefox.instance_1_9\tPaused\n";
        Assert.Equal("firefox", MediaMonitor.LinuxSourceId(kde, Line("plasma-browser-integration", "Playing", "Video", "plasma-browser-integration"), statuses, _ => null));
        Assert.Null(MediaMonitor.LinuxSourceId(kde, Line("plasma-browser-integration", "Playing", "Video", "plasma-browser-integration"),
            statuses + "chromium.instance42\tPaused\n", _ => null));
    }

    [Fact]
    public void BrowserAttributionUsesCurrentMetadataAlongsideIgnoredPlayerStatuses()
    {
        var kde = Line("plasma-browser-integration", "Playing", "Video", "plasma-browser-integration");
        var metadata = kde + "\n" + Line("firefox.instance_1_9", "Playing", "Video", "firefox");
        const string cachedStatuses = "N2215\tStopped\n";
        Assert.Equal("firefox", MediaMonitor.LinuxSourceId(Fields(kde), metadata, cachedStatuses, ["N2215"], _ => null));
    }

    [Fact]
    public void BrowserAttributionDoesNotTreatAnotherBrowserAsUniqueWhenAnIgnoredRowWasOmitted()
    {
        var kde = Line("plasma-browser-integration", "Playing", "Video", "plasma-browser-integration");
        var metadata = kde + "\n" + Line("chrome.instance42", "Paused", "Tab", "chrome");
        var mergedStatuses = MediaMonitor.MergeIgnoredPlayerStatusRows("firefox.instance42\tPaused\n", "chrome.instance42\tPaused\n", ["firefox.instance42"]);
        Assert.Null(MediaMonitor.LinuxSourceId(Fields(kde), metadata, mergedStatuses, ["firefox.instance42"], _ => null));
    }

    [Fact]
    public void TheNameFindsTheStreamsInTheLinuxMixer()
    {
        // PulseDeckAudio's sessions: application.name as the name, application.process.binary as the process
        DeckSession S(string id, string name, string binary, int pid) => new(id, name, pid, "sink", 50, false, 0, binary);
        DeckSession[] mixer = [S("1006024", "Firefox", "firefox", 2610358), S("2", "Sidra", "sidra", 3828798), S("3", "Spotify", "spotify", 77)];
        Assert.Equal(["1006024"], ControlDeck.MediaSessions("firefox", "Firefox", mixer).Select(s => s.Id));
        Assert.Equal(["2"], ControlDeck.MediaSessions("sidra", "Sidra", mixer).Select(s => s.Id));
        Assert.Equal(["3"], ControlDeck.MediaSessions("spotify", "Spotify", mixer).Select(s => s.Id));
        Assert.Empty(ControlDeck.MediaSessions("vlc", "VLC", mixer));
    }

    [Fact]
    public void ReusedLocalArtFileChangesItsCacheKeyWhenOverwritten()
    {
        var dir = Directory.CreateTempSubdirectory("phonebox-art-key-").FullName;
        try
        {
            var file = Path.Combine(dir, "1942_24.png");
            File.WriteAllBytes(file, [1, 2, 3, 4]);
            var url = new Uri(file).AbsoluteUri;
            var first = MediaMonitor.ArtKey(url);
            Assert.Equal(first, MediaMonitor.ArtKey(url));
            File.WriteAllBytes(file, [1, 2, 3, 4, 5, 6]);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(2));
            Assert.NotEqual(first, MediaMonitor.ArtKey(url));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ASnapPlayersArtIsReadFromItsOwnRoot()
    {
        if (OperatingSystem.IsWindows()) return; // Unix paths
        // a Snap browser names its private /tmp (#1216): the file is only under the player's root
        var root = Directory.CreateTempSubdirectory("phonebox-snap-root-").FullName;
        try
        {
            var name = $".org.chromium.Chromium.{Guid.NewGuid():N}"[..29];
            Directory.CreateDirectory(Path.Combine(root, "tmp"));
            File.WriteAllBytes(Path.Combine(root, "tmp", name), [0x89, 0x50, 0x4e, 0x47]);
            File.WriteAllBytes(Path.Combine(root, "tmp", "notes.txt"), [0x89, 0x50, 0x4e, 0x47]);
            var asked = new List<string>();
            string? RootOf(string player) { asked.Add(player); return root; }

            var mapped = MediaMonitor.SandboxedArtUrl($"file:///tmp/{name}", "chromium.instance42", RootOf);
            Assert.Equal(new Uri(Path.Combine(root, "tmp", name)).AbsoluteUri, mapped);
            Assert.Equal(["chromium.instance42"], asked);
            Assert.NotEqual(mapped, MediaMonitor.ArtKey(mapped)); // found, so keyed by its time and size

            // only a name the allow-list lets through, and nothing without a player or its root
            foreach (var url in new[] { "file:///tmp/notes.txt", "https://example.com/a.png" })
                Assert.Equal(url, MediaMonitor.SandboxedArtUrl(url, "chromium.instance42", RootOf));
            Assert.Equal($"file:///tmp/{name}", MediaMonitor.SandboxedArtUrl($"file:///tmp/{name}", null, RootOf));
            Assert.Equal($"file:///tmp/{name}", MediaMonitor.SandboxedArtUrl($"file:///tmp/{name}", "chromium.instance42", _ => null));
            Assert.Single(asked);

            // a file the agent can already see is read where it is
            var local = new Uri(Path.Combine(root, "tmp", name)).AbsoluteUri;
            Assert.Equal(local, MediaMonitor.SandboxedArtUrl(local, "chromium.instance42", RootOf));
            Assert.Single(asked);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void DecodesDataUriArtAndRecognizesBrowserTempFiles()
    {
        byte[] png = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
        var dataUrl = "data:image/png;base64," + Convert.ToBase64String(png);
        var art = MediaMonitor.DecodeDataArt(dataUrl);
        Assert.NotNull(art);
        Assert.Equal("image/png", art.Mime);
        Assert.Equal(png, art.Bytes);

        Assert.Null(MediaMonitor.DecodeDataArt("data:text/plain;base64," + Convert.ToBase64String("hello"u8.ToArray())));
        Assert.Null(MediaMonitor.DecodeDataArt("data:image/png,notbase64"));

        Assert.True(MediaMonitor.IsChromiumTempName(".com.brave.Browser.Ab12Cd"));
        Assert.True(MediaMonitor.IsChromiumTempName(".com.microsoft.Edge.Xy98Za"));
        Assert.False(MediaMonitor.IsChromiumTempName(".com.brave.Browser.short"));
    }
}

