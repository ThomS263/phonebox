using System.Text.Json;
using Microsoft.AspNetCore.Http;
using PhoneBox.Agent;
using Xunit;

/// <summary>Config normalization: templates, the pre-0.6.2 page migration, grid limits, ids and what the phone sees.</summary>
public class ConfigTests
{
    [Fact]
    public void UsbBatteryRemindersAreOptionalAndPublicWithoutPowerControls()
    {
        var old = Load("""{"charge":{"enabled":true,"min":35,"max":95,"entity":"switch.private_charger"}}""");
        Assert.False(old.Charge.Reminders);
        Assert.False(old.Charge.ReminderAutoDismiss);
        Assert.True(old.Charge.Enabled);
        Assert.Equal(35, old.Charge.Min);
        Assert.Equal(95, old.Charge.Max);

        var reminders = Load("""{"charge":{"reminders":true,"reminderAutoDismiss":true,"min":35,"max":95,"entity":"switch.private_charger"}}""");
        var publicCharge = JsonSerializer.SerializeToElement(reminders.ToPublic(), ConfigStore.WriteOpts).GetProperty("charge");
        Assert.False(publicCharge.GetProperty("enabled").GetBoolean());
        Assert.True(publicCharge.GetProperty("reminders").GetBoolean());
        Assert.True(publicCharge.GetProperty("reminderAutoDismiss").GetBoolean());
        Assert.False(publicCharge.TryGetProperty("entity", out _));
    }

    [Theory]
    [InlineData("""{"reminders":null,"reminderAutoDismiss":"true","min":35,"max":95}""", false, false)]
    [InlineData("""{"reminders":{"value":true},"reminderAutoDismiss":true,"min":35,"max":95}""", false, true)]
    [InlineData("""{"reminders":true,"reminderAutoDismiss":[true],"min":35,"max":95}""", true, false)]
    public void InvalidReminderFlagsLeaveSavedConfigurationReadable(string charge, bool reminders, bool autoDismiss)
    {
        var config = Load($$$"""{"charge":{{{charge}}},"libreHardwareMonitorPort":18085}""");
        Assert.Equal(reminders, config.Charge.Reminders);
        Assert.Equal(autoDismiss, config.Charge.ReminderAutoDismiss);
        Assert.Equal(35, config.Charge.Min);
        Assert.Equal(95, config.Charge.Max);
        Assert.Equal(18085, config.LibreHardwareMonitorPort);
    }

    [Theory]
    [InlineData("glass", "glass")]
    [InlineData("Glass", null)]
    public void GlassAppearanceStyleSurvivesNormalizationAndUnknownSpellingsDoNot(string style, string? expected)
    {
        var appearance = new AppearanceConfig { Style = style };
        appearance.Normalize();
        Assert.Equal(expected, appearance.Style);
    }

    private static AgentConfig Load(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-cfg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try { return new ConfigStore(path).Get(); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InvalidArtworkOriginDoesNotDiscardOtherSettings()
    {
        var config = Load("""{"mediaArtworkOrigin":false,"nvidiaSmi":false}""");
        Assert.Null(config.MediaArtworkOrigin);
        Assert.False(config.NvidiaSmi);
    }

    [Theory]
    [InlineData("{}", 8085)]
    [InlineData("""{"libreHardwareMonitorPort": 18085}""", 18085)]
    [InlineData("""{"libreHardwareMonitorPort": 1}""", 1)]
    [InlineData("""{"libreHardwareMonitorPort": 65535}""", 65535)]
    [InlineData("""{"libreHardwareMonitorPort": 0}""", 8085)]
    [InlineData("""{"libreHardwareMonitorPort": 65536}""", 8085)]
    public void LibreHardwareMonitorUsesTheDesktopPortOnLoopback(string json, int expectedPort)
    {
        var config = Load(json);
        Assert.Equal(expectedPort, config.LibreHardwareMonitorPort);
        Assert.Equal($"http://127.0.0.1:{expectedPort}/data.json", SystemMonitor.LhmDataUrl(config.LibreHardwareMonitorPort));
        var publicConfig = JsonSerializer.SerializeToElement(config.ToPublic(), ConfigStore.WriteOpts);
        Assert.False(publicConfig.TryGetProperty("libreHardwareMonitorPort", out _));
    }

    [Theory]
    [InlineData("{}", true)] // older configs keep reading NVIDIA cards as before
    [InlineData("""{"nvidiaSmi": true}""", true)]
    [InlineData("""{"nvidiaSmi": false}""", false)]
    public void NvidiaSmiIsOnUnlessTurnedOffAndStaysOnTheComputer(string json, bool expected)
    {
        var config = Load(json);
        Assert.Equal(expected, config.NvidiaSmi);
        var publicConfig = JsonSerializer.SerializeToElement(config.ToPublic(), ConfigStore.WriteOpts);
        Assert.False(publicConfig.TryGetProperty("nvidiaSmi", out _));
    }

    [Theory]
    [InlineData("{}", false)] // no Corsair device is asked anything until Settings says so
    [InlineData("""{"batteries": null}""", false)]
    [InlineData("""{"batteries": {"corsair": true}}""", true)]
    public void CorsairBatteriesAreOffUnlessTurnedOnAndStayOnTheComputer(string json, bool expected)
    {
        var config = Load(json);
        Assert.Equal(expected, config.Batteries.Corsair);
        var publicConfig = JsonSerializer.SerializeToElement(config.ToPublic(), ConfigStore.WriteOpts);
        Assert.False(publicConfig.TryGetProperty("batteries", out _));
    }

    [Fact]
    public void ExtraClaudeCredentialDirsDropBlankAndRepeatedEntries()
    {
        var c = Load("""{"claude":{"extraCredentialDirs":[{"label":" work ","dir":" ~/.claude-work "},{"label":"","dir":"/x"},{"label":"y","dir":""},{"label":"again","dir":"~/.claude-work/"},{"label":"relative","dir":"claude-x"},{"label":"default","dir":"~/.claude"},null]}}""");
        var d = Assert.Single(c.Claude.ExtraCredentialDirs);
        Assert.Equal("work", d.Label);
        Assert.Equal("~/.claude-work", d.Dir);
        Assert.Empty(Load("{}").Claude.ExtraCredentialDirs);
    }

    [Fact]
    public void AnExtraClaudeFolderCanBeKeptOutOfTheQuotaCardsAndNormalizingKeepsThat()
    {
        string Dir(string name) => Path.Combine(Path.GetTempPath(), name); // fully qualified on every platform
        var c = Load(JsonSerializer.Serialize(new { claude = new { extraCredentialDirs = new object[]
        {
            new { label = "remote", dir = Dir("remote"), noQuota = true },
            new { label = "work", dir = Dir("work") },
            new { label = "home", dir = Dir("home"), noQuota = false },
        } } }));
        Assert.True(c.Claude.ExtraCredentialDirs.Single(d => d.Label == "remote").NoQuota);
        Assert.False(c.Claude.ExtraCredentialDirs.Single(d => d.Label == "work").NoQuota); // a missing value is off
        Assert.False(c.Claude.ExtraCredentialDirs.Single(d => d.Label == "home").NoQuota); // so is an explicit false
    }

    [Fact]
    public void AMalformedNoQuotaValueStaysOffAndDoesNotDiscardTheOtherSettings()
    {
        string Dir(string name) => Path.Combine(Path.GetTempPath(), name); // fully qualified on every platform
        var c = Load(JsonSerializer.Serialize(new { claude = new { replyOnStop = true, extraCredentialDirs = new object[]
        {
            new { label = "text", dir = Dir("a"), noQuota = "true" },
            new { label = "nothing", dir = Dir("b"), noQuota = (string?)null },
            new { label = "number", dir = Dir("c"), noQuota = 1 },
            new { label = "on", dir = Dir("d"), noQuota = true },
        } } }));
        Assert.True(c.Claude.ReplyOnStop); // the rest of the file is still read
        Assert.Equal(["text", "nothing", "number", "on"], c.Claude.ExtraCredentialDirs.Select(d => d.Label));
        Assert.Equal([false, false, false, true], c.Claude.ExtraCredentialDirs.Select(d => d.NoQuota));
    }

    [Fact]
    public void NoQuotaIsOnlyWrittenWhenItIsOnSoSavedRowsKeepTheirShape()
    {
        var off = JsonSerializer.Serialize(new ClaudeCredentialDir { Label = "work", Dir = "/x" }, ConfigStore.WriteOpts);
        var on = JsonSerializer.Serialize(new ClaudeCredentialDir { Label = "work", Dir = "/x", NoQuota = true }, ConfigStore.WriteOpts);
        Assert.DoesNotContain("noQuota", off);
        Assert.Contains("\"noQuota\": true", on);
    }

    [Fact]
    public void WhenTwoRowsNameTheSameFolderNoQuotaFromEitherOneIsKept()
    {
        var folder = Path.Combine(Path.GetTempPath(), "claude-remote");
        var other = Path.Combine(Path.GetTempPath(), "claude-other");
        var c = Load(JsonSerializer.Serialize(new { claude = new { extraCredentialDirs = new object[]
        {
            new { label = "first", dir = folder },
            new { label = "second", dir = folder + Path.DirectorySeparatorChar, noQuota = true }, // the same folder, spelled differently
            new { label = "plain", dir = other },
            new { label = "plain-again", dir = other },
        } } }));
        Assert.Equal(["first", "plain"], c.Claude.ExtraCredentialDirs.Select(d => d.Label)); // the first row's label and folder stay
        Assert.Equal([true, false], c.Claude.ExtraCredentialDirs.Select(d => d.NoQuota));
    }

    [Fact]
    public void ExtraClaudeLabelsAreUniqueAndShortBecauseTheyMakeTheCardId()
    {
        string Dir(string name) => Path.Combine(Path.GetTempPath(), name); // fully qualified on every platform
        var c = Load(JsonSerializer.Serialize(new { claude = new { extraCredentialDirs = new[]
        {
            new { label = "Work", dir = Dir("a") }, new { label = " work ", dir = Dir("b") },
            new { label = "a-label-longer-than-twenty", dir = Dir("c") }, new { label = "home", dir = Dir("d") },
        } } }));
        Assert.Equal(["Work", "home"], c.Claude.ExtraCredentialDirs.Select(d => d.Label));
    }

    [Fact]
    public void ExtraClaudeFoldersAreComparedByTheirFullPath()
    {
        var work = Path.Combine(Path.GetTempPath(), "claude-work");
        var c = Load(JsonSerializer.Serialize(new { claude = new { extraCredentialDirs = new[]
        {
            new { label = "work", dir = work },
            new { label = "dots", dir = Path.Combine(Path.GetTempPath(), "x", "..", "claude-work") },
            new { label = "here", dir = Path.Combine(Path.GetTempPath(), ".", "claude-work") + Path.DirectorySeparatorChar },
            new { label = "home", dir = "~/x/../.claude" },
            new { label = "dot", dir = "~/./.claude" },
        } } }));
        Assert.Equal("work", Assert.Single(c.Claude.ExtraCredentialDirs).Label);
    }

    [Fact]
    public void AnExtraClaudeFolderThatCantBeMadeFullIsDroppedAndTheRestIsKept()
    {
        var c = Load(JsonSerializer.Serialize(new { claude = new { extraCredentialDirs = new[]
        {
            // throws in GetFullPath on every platform, like a path past the Windows length limit does there
            new { label = "nul", dir = Path.Combine(Path.GetTempPath(), "a\0b") },
            new { label = "work", dir = Path.Combine(Path.GetTempPath(), "claude-work") },
        } } }));
        Assert.Equal("work", Assert.Single(c.Claude.ExtraCredentialDirs).Label);
    }

    [Fact]
    public void ExtraCodexHomesAreNormalizedLikeTheClaudeFoldersAndNeverReachThePhone()
    {
        string Dir(string name) => Path.Combine(Path.GetTempPath(), name); // fully qualified on every platform
        var c = Load(JsonSerializer.Serialize(new { codexBar = new { extraCodexHomes = new object?[]
        {
            new { label = " work ", dir = " ~/.codex-work " }, new { label = "", dir = Dir("blank") }, new { label = "y", dir = "" },
            new { label = "again", dir = "~/.codex-work/" }, new { label = "relative", dir = "codex-x" },
            new { label = "default", dir = "~/.codex" }, new { label = "dots", dir = "~/x/../.codex" }, null,
            new { label = "WORK", dir = Dir("b") }, new { label = "a-label-longer-than-twenty", dir = Dir("c") },
            new { label = "nul", dir = Dir("a\0b") }, new { label = "home", dir = Dir("codex-home") },
        } } }));
        Assert.Equal(["work", "home"], c.CodexBar.ExtraCodexHomes.Select(d => d.Label));
        Assert.Equal("~/.codex-work", c.CodexBar.ExtraCodexHomes[0].Dir);
        Assert.Empty(Load("{}").CodexBar.ExtraCodexHomes);

        var many = Load(JsonSerializer.Serialize(new { codexBar = new { extraCodexHomes =
            Enumerable.Range(0, 12).Select(i => new { label = "p" + i, dir = Dir("codex-" + i) }) } }));
        Assert.Equal(10, many.CodexBar.ExtraCodexHomes.Length);

        // the phone gets the rest of codexBar, never a folder
        var json = JsonSerializer.Serialize(c.ToPublic(), ConfigStore.WriteOpts);
        Assert.DoesNotContain("codex-work", json);
        Assert.DoesNotContain("codex-home", json);
        Assert.False(JsonSerializer.SerializeToElement(c.ToPublic(), ConfigStore.WriteOpts).GetProperty("codexBar").TryGetProperty("extraCodexHomes", out _));

        // every other codexBar field reaches the phone, so a new one is not dropped without notice
        // null fields too: WriteOpts would leave a null default out of both lists
        var all = new JsonSerializerOptions(ConfigStore.WriteOpts) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never };
        var full = JsonSerializer.SerializeToElement(new CodexBarConfig(), all).EnumerateObject().Select(p => p.Name);
        var phone = JsonSerializer.SerializeToElement(new CodexBarConfig().ForPhone(), all).EnumerateObject().Select(p => p.Name);
        Assert.Equal(full.Where(n => n is not "extraCodexHomes" and not "cliIntervalMinutes").Order(), phone.Order());
        Assert.False(JsonSerializer.SerializeToElement(c.ToPublic(), ConfigStore.WriteOpts).GetProperty("codexBar").TryGetProperty("cliIntervalMinutes", out _));
    }

    [Fact]
    public void CliQuotaIntervalDefaultsToThreeMinutesAndClampsToThreeThroughSixty()
    {
        var fresh = Load("{}");
        Assert.Equal(3, fresh.CodexBar.CliIntervalMinutes);

        var low = Load("""{"codexBar":{"cliIntervalMinutes":1}}""");
        Assert.Equal(3, low.CodexBar.CliIntervalMinutes);

        var high = Load("""{"codexBar":{"cliIntervalMinutes":99}}""");
        Assert.Equal(60, high.CodexBar.CliIntervalMinutes);
    }

    [Fact(DisplayName = "A batteries section that is not an object reads as the defaults, and the rest still loads")]
    public void ABatteriesSectionThatIsNotAnObjectReadsAsTheDefaults()
    {
        foreach (var bad in new[] { "5", "\"x\"", "null", "[1]", """{"corsair":null}""" })
        {
            var c = Load("{\"batteries\":" + bad + ",\"llamaSwap\":{\"url\":\"localhost:8080\"}}");
            Assert.False(c.Batteries.Corsair);
            Assert.Equal("http://localhost:8080", c.LlamaSwap.Url); // the rest of the file loaded
        }
        Assert.True(Load("""{"batteries":{"corsair":true}}""").Batteries.Corsair);
    }

    [Fact(DisplayName = "The llama-swap address becomes an absolute url that keeps its path")]
    public void LlamaSwapAddressBecomesAnAbsoluteUrlKeepingItsPath()
    {
        Assert.Equal("http://localhost:8080", ConfigStore.NormalizeLlamaSwapUrl("localhost:8080"));
        Assert.Equal("http://127.0.0.1:8080/llama/", ConfigStore.NormalizeLlamaSwapUrl("  127.0.0.1:8080/llama/  "));
        Assert.Equal("https://h:1/p/", ConfigStore.NormalizeLlamaSwapUrl("https://h:1/p/"));
        Assert.Equal("", ConfigStore.NormalizeLlamaSwapUrl(""));
        Assert.Equal("", ConfigStore.NormalizeLlamaSwapUrl(null));
        Assert.Equal("", ConfigStore.NormalizeLlamaSwapUrl("ftp://router.test:8080/llama"));
        Assert.Equal("", ConfigStore.NormalizeLlamaSwapUrl("file:///tmp/router"));
        Assert.Equal("", ConfigStore.NormalizeLlamaSwapUrl("http://"));
        // and the same address typed without a scheme still counts as configured
        var c = Load("""{"llamaSwap":{"url":"localhost:8080","refreshSeconds":0}}""");
        Assert.Equal("http://localhost:8080", c.LlamaSwap.Url);
        Assert.Equal(10, c.LlamaSwap.RefreshSeconds); // a hand-edited 0 is clamped, not shown as the effective interval
        // a query or fragment is dropped so the trailing slash lands on the path, not after the query
        Assert.Equal("http://router.test/llama/", ConfigStore.NormalizeLlamaSwapUrl("http://router.test/llama?view=stats"));
        Assert.Equal("http://router.test:8080", ConfigStore.NormalizeLlamaSwapUrl("router.test:8080#top"));
        // a "://" inside the query is not the address's scheme
        Assert.Equal("http://router.test:8080/llama/", ConfigStore.NormalizeLlamaSwapUrl("router.test:8080/llama?next=https://example.test"));
    }

    [Theory(DisplayName = "A wrong type in the llama-swap section does not cost the rest of the config")]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":null}""", "http://localhost:8080", 60)]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":"30"}""", "http://localhost:8080", 60)]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":99999999999}""", "http://localhost:8080", 3600)]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":12.6}""", "http://localhost:8080", 13)]
    [InlineData("""{"url":42,"refreshSeconds":20}""", "", 20)]
    [InlineData("""{"url":null}""", "", 60)]
    [InlineData("null", "", 60)]
    [InlineData("5", "", 60)]
    [InlineData("\"http://h:1\"", "", 60)]
    public void LlamaSwapWrongTypesKeepTheRestOfTheConfig(string section, string url, int refresh)
    {
        var c = Load($$"""{ "llamaSwap": {{section}}, "pages": [ { "title": "Kept", "widgets": [ { "type": "clock" } ] } ] }""");
        Assert.Equal("Kept", Assert.Single(c.Pages).Title); // the saved pages load, not the defaults
        Assert.Equal(url, c.LlamaSwap.Url);
        Assert.Equal(refresh, c.LlamaSwap.RefreshSeconds);
    }

    [Theory(DisplayName = "A wrong type in the Basalt refreshSeconds falls back to the 30-second default, and the rest still loads")]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":null}""", "http://localhost:8080", 30)]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":"30"}""", "http://localhost:8080", 30)]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":12.6}""", "http://localhost:8080", 13)]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":99999999999}""", "http://localhost:8080", 3600)]
    [InlineData("""{"url":"localhost:8080","refreshSeconds":0}""", "http://localhost:8080", 10)]
    [InlineData("""{"url":42,"refreshSeconds":20}""", "", 20)]
    [InlineData("""{"url":null}""", "", 30)]
    [InlineData("null", "", 30)]
    [InlineData("5", "", 30)]
    public void BasaltWrongTypesKeepTheRestOfTheConfig(string section, string url, int refresh)
    {
        var c = Load($$"""{ "basalt": {{section}}, "pages": [ { "title": "Kept", "widgets": [ { "type": "clock" } ] } ] }""");
        Assert.Equal("Kept", Assert.Single(c.Pages).Title); // the saved pages load, not the defaults
        Assert.Equal(url, c.Basalt.Url);
        Assert.Equal(refresh, c.Basalt.RefreshSeconds);
    }

    [Fact(DisplayName = "The Basalt key is kept only for the address it was saved for")]
    public void BasaltKeyStaysWithItsAddress()
    {
        static AgentConfig Proposed(string url, string? key) => new() { Basalt = new BasaltConfig { Url = url, ApiKey = key } };
        static BasaltConfig Stored(string url, string? key) => new() { Url = url, ApiKey = key };

        // the same address, the key left out (the page never had it): kept
        var same = Proposed("http://h:1", null);
        Assert.True(BasaltConfig.KeepApiKey(same, Stored("http://h:1", "k1")));
        Assert.Equal("k1", same.Basalt.ApiKey);

        // the same place typed without a scheme: kept - the save runs before the config's own normalization
        var bare = Proposed("h:1", null);
        Assert.True(BasaltConfig.KeepApiKey(bare, Stored("http://h:1", "k1")));
        Assert.Equal("k1", bare.Basalt.ApiKey);

        // a different address: not kept - the key must not follow it somewhere else
        var moved = Proposed("http://other:2", null);
        Assert.False(BasaltConfig.KeepApiKey(moved, Stored("http://h:1", "k1")));
        Assert.Null(moved.Basalt.ApiKey);

        // "": an explicit empty key is a clearing, not "left out"
        var cleared = Proposed("http://h:1", "");
        Assert.False(BasaltConfig.KeepApiKey(cleared, Stored("http://h:1", "k1")));
        Assert.Equal("", cleared.Basalt.ApiKey);

        // nothing stored: nothing to keep
        Assert.False(BasaltConfig.KeepApiKey(Proposed("http://h:1", null), Stored("http://h:1", null)));
    }

    [Fact]
    public void EmptyConfigGetsTheDefaultPagesAndFreshTokens()
    {
        var c = Load("{}");
        Assert.NotEmpty(c.Pages);
        Assert.All(c.Pages, p => Assert.NotEmpty(p.Widgets!));
        Assert.False(string.IsNullOrEmpty(c.Lan.Token));
        Assert.False(string.IsNullOrEmpty(c.Lan.WebhookToken));
        Assert.NotEqual(c.Lan.Token, c.Lan.WebhookToken);
    }

    [Theory]
    [InlineData(2, 5)]      // below the minimum
    [InlineData(5, 5)]      // the minimum
    [InlineData(30, 30)]
    [InlineData(99999, 3600)] // above the maximum
    public void RotationIntervalIsClamped(int configured, int expected)
    {
        Assert.Equal(expected, Load($"{{\"display\":{{\"rotationSec\":{configured}}}}}").Display.RotationSec);
    }

    [Fact]
    public void RotationPageListKeepsOnlyKnownPages()
    {
        var c = Load("{}");
        var known = c.Pages[0].Id;
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-cfg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $"{{\"display\":{{\"rotationPages\":[\"{known}\",\"no-such-page\"]}}}}");
        try { Assert.Equal([known], new ConfigStore(path).Get().Display.RotationPages); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RotationPageListOfUnknownPagesBecomesNull()
    {
        Assert.Null(Load("{\"display\":{\"rotationPages\":[\"no-such-page\"]}}").Display.RotationPages);
    }

    [Theory]
    [InlineData(2, 5)]        // below the minimum
    [InlineData(40, 40)]
    [InlineData(99999, 3600)] // above the maximum
    public void RotationPageTimeIsClamped(int configured, int expected)
    {
        var known = Load("{}").Pages[0].Id;
        var d = Load($"{{\"display\":{{\"rotationPageSec\":{{\"{known}\":{configured}}}}}}}").Display;
        Assert.Equal(expected, d.RotationPageSec![known]);
    }

    [Fact]
    public void RotationPageTimeDropsUnknownPagesAndEmptiesToNull()
    {
        var known = Load("{}").Pages[0].Id;
        var d = Load($"{{\"display\":{{\"rotationPageSec\":{{\"{known}\":30,\"no-such-page\":30,\"\":30}}}}}}").Display;
        Assert.Equal([known], d.RotationPageSec!.Keys);
        Assert.Null(Load("{\"display\":{\"rotationPageSec\":{\"no-such-page\":30}}}").Display.RotationPageSec);
        Assert.Null(Load("{\"display\":{\"rotationPageSec\":{}}}").Display.RotationPageSec);
    }

    [Fact]
    public void RotationPageTimeDropsAPageTakenOutOfTheRotation()
    {
        var pages = Load("{}").Pages;
        var in1 = pages[0].Id;
        var in2 = pages[1].Id;
        var out1 = pages[2].Id;
        var d = Load($"{{\"display\":{{\"rotationPages\":[\"{in1}\",\"{in2}\"],\"rotationPageSec\":{{\"{in1}\":20,\"{out1}\":20}}}}}}").Display;
        Assert.Equal([in1], d.RotationPageSec!.Keys);
    }

    [Fact]
    public void RotationPageTimeIsNotWrittenWhenEmpty()
    {
        Assert.DoesNotContain("rotationPageSec", JsonSerializer.Serialize(Load("{}").Display, ConfigStore.WriteOpts));
    }

    // The panel converts the forecast itself, so the only values the agent hands it are the two it knows how to show.
    [Theory]
    [InlineData("""{"weather":{"city":"Tallinn","lat":59.437,"lon":24.745}}""", "celsius")]
    [InlineData("""{"weather":{"unit":"fahrenheit"}}""", "fahrenheit")]
    [InlineData("""{"weather":{"unit":" Fahrenheit "}}""", "fahrenheit")]
    [InlineData("""{"weather":{"unit":"kelvin"}}""", "celsius")]
    [InlineData("""{"weather":{"unit":null}}""", "celsius")]
    [InlineData("""{"weather":{"city":"Oslo","unit":123}}""", "celsius")]
    [InlineData("""{"weather":{"city":"Oslo","unit":true}}""", "celsius")]
    [InlineData("""{"weather":{"city":"Oslo","unit":{"deep":[1]}}}""", "celsius")]
    public void WeatherUnitDefaultsToCelsiusAndReachesThePhone(string json, string expected)
    {
        var c = Load(json);
        Assert.Equal(expected, c.Weather.Unit);
        // a bad unit costs only the unit: the rest of the weather section (and the file) still loads
        if (json.Contains("Oslo")) Assert.Equal("Oslo", c.Weather.City);
        var weather = JsonSerializer.SerializeToElement(c.ToPublic(), ConfigStore.WriteOpts).GetProperty("weather");
        Assert.Equal(expected, weather.GetProperty("unit").GetString());
    }

    // The model goes into the phone's forecast URL, so only the names the settings offer get through.
    [Theory]
    [InlineData("""{"weather":{"city":"Tallinn","lat":59.437,"lon":24.745}}""", "")]
    [InlineData("""{"weather":{"model":"gfs_seamless"}}""", "gfs_seamless")]
    [InlineData("""{"weather":{"model":" GFS_Seamless "}}""", "gfs_seamless")]
    [InlineData("""{"weather":{"model":"ecmwf_ifs025"}}""", "ecmwf_ifs025")]
    [InlineData("""{"weather":{"model":"gfs_seamless&daily=x"}}""", "")]
    [InlineData("""{"weather":{"model":"accuweather"}}""", "")]
    [InlineData("""{"weather":{"model":null}}""", "")]
    [InlineData("""{"weather":{"city":"Oslo","model":42}}""", "")]
    [InlineData("""{"weather":{"city":"Oslo","model":["gfs_seamless"]}}""", "")]
    public void WeatherModelIsOneOfTheOfferedModelsOrBestMatch(string json, string expected)
    {
        var c = Load(json);
        Assert.Equal(expected, c.Weather.Model);
        if (json.Contains("Oslo")) Assert.Equal("Oslo", c.Weather.City);
        var weather = JsonSerializer.SerializeToElement(c.ToPublic(), ConfigStore.WriteOpts).GetProperty("weather");
        Assert.Equal(expected, weather.GetProperty("model").GetString());
    }

    [Fact]
    public void BurnInProtectionIsOffByDefaultAndTheDimTimeIsClamped()
    {
        var defaults = Load("{}").Display;
        Assert.False(defaults.PixelShift);
        Assert.Equal(0, defaults.IdleDimMin);
        Assert.Equal(1440, Load("""{ "display": { "pixelShift": true, "idleDimMin": 99999 } }""").Display.IdleDimMin);
        Assert.Equal(0, Load("""{ "display": { "idleDimMin": -5 } }""").Display.IdleDimMin);
        Assert.True(Load("""{ "display": { "pixelShift": true } }""").Display.PixelShift);
        Assert.False(Load("{}").Display.LcdRetention);
        Assert.True(Load("""{ "display": { "lcdRetention": true } }""").Display.LcdRetention);
        Assert.False(Load("""{ "display": { "lcdRetention": "true" } }""").Display.LcdRetention);
    }

    [Fact]
    public void UnreachableNightScreenIsOffByDefaultAndDelayIsClamped()
    {
        var defaults = Load("{}").Display;
        Assert.False(defaults.NightWhenUnreachable);
        Assert.Equal(5, defaults.UnreachableNightDelayMin);
        Assert.Equal(30, Load("""{ "display": { "nightWhenUnreachable": true, "unreachableNightDelayMin": 999 } }""").Display.UnreachableNightDelayMin);
        Assert.Equal(1, Load("""{ "display": { "nightWhenUnreachable": true, "unreachableNightDelayMin": -5 } }""").Display.UnreachableNightDelayMin);
        Assert.True(Load("""{ "display": { "nightWhenUnreachable": true } }""").Display.NightWhenUnreachable);
    }

    [Fact]
    public void NightFlashlightIsOffByDefaultAndKeepsOnlyKnownChoices()
    {
        var defaults = Load("{}").Night;
        Assert.Equal("off", defaults.Torch);
        Assert.Equal(5, defaults.TorchMin);
        Assert.Equal("flash", Load("""{ "night": { "torch": " Flash " } }""").Night.Torch);
        Assert.Equal("warm", defaults.TextColor);
        Assert.Equal("white", Load("""{ "night": { "textColor": " White " } }""").Night.TextColor);
        Assert.Equal("accent", Load("""{ "night": { "textColor": "accent" } }""").Night.TextColor);
        Assert.Equal("warm", Load("""{ "night": { "textColor": "pink" } }""").Night.TextColor);
        Assert.Equal("warm", Load("""{ "night": { "textColor": 3 } }""").Night.TextColor);
        Assert.Equal("screen", Load("""{ "night": { "torch": "screen" } }""").Night.Torch);
        Assert.Equal("off", Load("""{ "night": { "torch": "laser" } }""").Night.Torch);
        Assert.Equal("off", Load("""{ "night": { "torch": null } }""").Night.Torch);
        Assert.Equal(15, Load("""{ "night": { "torchMin": 15 } }""").Night.TorchMin);
        Assert.Equal(5, Load("""{ "night": { "torchMin": 60 } }""").Night.TorchMin);
    }

    [Fact]
    public void HandEditedFlashlightValuesOfTheWrongTypeKeepTheRestOfTheFile()
    {
        var c = Load("""{ "night": { "torch": 42, "torchMin": null, "start": "01:00" }, "lan": { "port": 9000 } }""");
        Assert.Equal("off", c.Night.Torch);
        Assert.Equal(5, c.Night.TorchMin);
        Assert.Equal("01:00", c.Night.Start);
        Assert.Equal(9000, c.Lan.Port);
        Assert.Equal(5, Load("""{ "night": { "torchMin": "15" } }""").Night.TorchMin);
        Assert.Equal(5, Load("""{ "night": { "torchMin": 2.5 } }""").Night.TorchMin);
        Assert.Equal(1, Load("""{ "night": { "torchMin": 1.0 } }""").Night.TorchMin);
        Assert.Equal(15, Load("""{ "night": { "torchMin": 1.5e1 } }""").Night.TorchMin);
        Assert.Equal(5, Load("""{ "night": { "torchMin": 1e300 } }""").Night.TorchMin);
    }

    [Fact]
    public void DisplayFinishSoundVolumeDefaultsAndRange()
    {
        var defaults = Load("{}").Display;
        Assert.False(defaults.FinishSound);
        Assert.Equal(70, defaults.FinishSoundVolume);
        Assert.Equal(100, Load("""{ "display": { "finishSoundVolume": 999 } }""").Display.FinishSoundVolume);
        Assert.Equal(10, Load("""{ "display": { "finishSoundVolume": -5 } }""").Display.FinishSoundVolume);
        Assert.Equal(10, Load("""{ "display": { "finishSoundVolume": 0 } }""").Display.FinishSoundVolume);
        Assert.Equal(50, Load("""{ "display": { "finishSoundVolume": 50 } }""").Display.FinishSoundVolume);
    }

    /// <summary>WorkBuddy's Allow always is a security switch: only a JSON true turns it on, and any other value reads
    /// as off instead of failing the file (which would keep a previous true in force).</summary>
    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("\"no\"", false)]
    [InlineData("\"true\"", false)]
    [InlineData("null", false)]
    [InlineData("[true]", false)]
    [InlineData("""{"on":true}""", false)]
    public void WorkBuddyAlwaysAllowIsOnOnlyForTrue(string value, bool expected)
    {
        Assert.False(Load("{}").WorkBuddy.AlwaysAllow);
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-cfg-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            Assert.Null(store.Save("""{ "workBuddy": { "alwaysAllow": true, "timeoutSec": 40 } }"""));
            Assert.True(store.Get().WorkBuddy.AlwaysAllow);
            // a later hand edit to any other value turns it off, and the rest of the file still counts
            Assert.Null(store.Save($$"""{ "workBuddy": { "alwaysAllow": {{value}}, "timeoutSec": 41 } }"""));
            Assert.Equal(expected, store.Get().WorkBuddy.AlwaysAllow);
            Assert.Equal(41, store.Get().WorkBuddy.TimeoutSec);
        }
        finally { File.Delete(path); }
    }

    /// <summary>A hand-edited quickReplies value must not cost the rest of workBuddy: a non-list reads as empty
    /// and non-text entries are dropped, then Normalize trims, drops empty/overlong/repeats and keeps six.</summary>
    [Fact]
    public void BadQuickRepliesDoNotDiscardOtherWorkBuddySettings()
    {
        // (a) a string instead of a list reads as empty, and the sibling setting still loads
        var asString = Load("""{"workBuddy":{"quickReplies":"","timeoutSec":41}}""");
        Assert.Empty(asString.WorkBuddy.QuickReplies);
        Assert.Equal(41, asString.WorkBuddy.TimeoutSec);

        // (b) a non-text entry is dropped, the text survives, and the sibling setting still loads
        var withNumber = Load("""{"workBuddy":{"quickReplies":["OK",42],"timeoutSec":41}}""");
        Assert.Equal(["OK"], withNumber.WorkBuddy.QuickReplies);
        Assert.Equal(41, withNumber.WorkBuddy.TimeoutSec);

        // (c) trim, drop null/number/blank/overlong/repeats, keep the first six, sibling intact
        var overlong = new string('x', 81);
        var mixed = Load($$$"""{"workBuddy":{"quickReplies":["  A  ",null,42,"   ","B","B","C ","{{{overlong}}}","D","E","F","G"],"timeoutSec":41}}""");
        Assert.Equal(["A", "B", "C", "D", "E", "F"], mixed.WorkBuddy.QuickReplies);
        Assert.Equal(41, mixed.WorkBuddy.TimeoutSec);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("\"yes\"", false)]
    [InlineData("null", false)]
    [InlineData("[true]", false)]
    [InlineData("{\"on\":true}", false)]
    [InlineData("true", true)]
    public void VibePhoneApprovalsIsOnOnlyForTrue(string value, bool expected)
    {
        var config = Load($$$"""{"vibe":{"phoneApprovals":{{{value}}},"timeoutSec":90}}""");
        Assert.Equal(expected, config.Vibe.PhoneApprovals);
        Assert.Equal(90, config.Vibe.TimeoutSec); // the rest of the section still loads
    }

    [Theory]
    [InlineData("null", 90)]
    [InlineData("\"soon\"", 90)]
    [InlineData("{}", 90)]
    [InlineData("[90]", 90)]
    [InlineData("90", 90)]
    [InlineData("120.4", 120)]
    [InlineData("5", 10)]     // Normalize still clamps to 10–3600
    [InlineData("9999", 3600)]
    public void VibeTimeoutSecReadsAs90ForNonNumbers(string value, int expected)
    {
        var config = Load($$$"""{"vibe":{"phoneApprovals":true,"timeoutSec":{{{value}}}}}""");
        Assert.True(config.Vibe.PhoneApprovals);
        Assert.Equal(expected, config.Vibe.TimeoutSec);
    }

    [Theory]
    [InlineData("""{ "rev": "-42", "normal": 300, "bold": 800 }""", "-42", 300, 800)]
    [InlineData("""{ "rev": "7", "normal": 0, "bold": 5000 }""", "7", 1, 1000)]       // CSS weights
    [InlineData("""{ "rev": "7", "normal": 600, "bold": 500 }""", "7", 600, 600)]     // bold is never lighter
    [InlineData("""{ "rev": "7", "normal": 350.6 }""", "7", 351, null)]
    [InlineData("""{ "rev": "7", "normal": "heavy", "bold": 700 }""", "7", null, 700)]
    public void CustomFontWeightsAreKeptWithinCssWeights(string weights, string rev, int? normal, int? bold)
    {
        var config = Load($$"""{ "display": { "customFontWeights": {{weights}}, "idleReturnSec": 30 } }""");
        var w = config.Display.CustomFontWeights!;
        Assert.Equal(rev, w.Rev);
        Assert.Equal(normal, w.Normal);
        Assert.Equal(bold, w.Bold);
        Assert.Equal(30, config.Display.IdleReturnSec);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"bold\"")]
    [InlineData("[400, 700]")]
    [InlineData("""{ "normal": 300, "bold": 800 }""")]                  // for no font
    [InlineData("""{ "rev": 7, "normal": 300 }""")]                     // a revision is text
    [InlineData("""{ "rev": "not a revision", "normal": 300 }""")]
    [InlineData("""{ "rev": "7" }""")]                                  // nothing chosen
    public void UnusableCustomFontWeightsAreDroppedAndTheRestOfTheFileLoads(string weights)
    {
        var config = Load($$"""{ "display": { "customFontWeights": {{weights}}, "idleReturnSec": 30 } }""");
        Assert.Null(config.Display.CustomFontWeights);
        Assert.Equal(30, config.Display.IdleReturnSec);
        Assert.Null(Load("{}").Display.CustomFontWeights);
    }

    [Fact]
    public void CustomFontWeightsAreReadWhateverTheCaseOfTheirKeys()
    {
        var w = Load("""{ "display": { "customFontWeights": { "Rev": "7", "NORMAL": 500, "Bold": 800, "bold": 850 } } }""").Display.CustomFontWeights;
        Assert.NotNull(w);
        Assert.Equal("7", w!.Rev);
        Assert.Equal(500, w.Normal);
        Assert.Equal(850, w.Bold); // the last of repeated keys
    }

    [Fact]
    public void DisplayMinimizeButtonIsOffUntilTurnedOn()
    {
        Assert.False(Load("{}").Display.MinimizeButton);
        Assert.True(Load("""{ "display": { "minimizeButton": true } }""").Display.MinimizeButton);
        Assert.False(Load("""{ "display": { "minimizeButton": "true" } }""").Display.MinimizeButton);
    }

    [Fact]
    public void DisplayTapSoundIsOffUntilTurnedOn()
    {
        Assert.False(Load("{}").Display.TapSound);
        Assert.True(Load("""{ "display": { "tapSound": true } }""").Display.TapSound);
        Assert.False(Load("""{ "display": { "tapSound": "true" } }""").Display.TapSound);
    }

    [Fact]
    public void DisplayApprovalSoundIsOffUntilTurnedOn()
    {
        Assert.False(Load("{}").Display.ApprovalSound);
        Assert.True(Load("""{ "display": { "approvalSound": true } }""").Display.ApprovalSound);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("null")]
    [InlineData("1")]
    [InlineData("\"true\"")]
    [InlineData("[true]")]
    [InlineData("""{"enabled":true}""")]
    public void SavingAnInvalidApprovalSoundKeepsItOffAndPreservesOtherSettings(string value)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-cfg-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            Assert.Null(store.Save($$"""{ "display": { "approvalSound": {{value}}, "finishSoundVolume": 41 } }"""));
            var display = store.Get().Display;
            Assert.False(display.ApprovalSound);
            Assert.Equal(41, display.FinishSoundVolume);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("null", false)]
    [InlineData("1", false)]
    [InlineData("\"true\"", false)]
    public void NotificationSoundsAreOffUntilTurnedOn(string value, bool on)
    {
        Assert.False(Load("{}").Display.NotifySound);
        Assert.Equal(on, Load($$"""{ "display": { "notifySound": {{value}} } }""").Display.NotifySound);
        Assert.False(Load("{}").Display.NotifySpeak);
        var speak = Load($$"""{ "display": { "notifySpeak": {{value}} } }""");
        Assert.Equal(on, speak.Display.NotifySpeak);
        // the phone gets it, so it can stay silent
        Assert.Equal(on, JsonSerializer.SerializeToElement(speak.ToPublic(), ConfigStore.WriteOpts).GetProperty("display").GetProperty("notifySpeak").GetBoolean());
        var rules = Load($$"""{ "rules": [ { "when": "always", "then": "notify" }, { "when": "always", "then": "notify", "sound": {{value}} } ] }""").Rules;
        Assert.Equal([false, on], rules.Select(r => r.Sound));
    }

    // #1220: a hand-edited Always allow countdown that is not a number keeps the rest of the file (and its switches) loading
    [Theory]
    [InlineData("null", 10)]
    [InlineData("\"5\"", 10)]
    [InlineData("{}", 10)]
    [InlineData("4.6", 5)]
    [InlineData("-3", 0)]
    [InlineData("600", 60)]
    public void WorkBuddyAlwaysCountdownThatIsNotANumberReadsAsTen(string value, int expected)
    {
        var c = Load($$"""{ "workBuddy": { "phoneApprovals": true, "alwaysCountdownSec": {{value}} } }""");
        Assert.Equal(expected, c.WorkBuddy.AlwaysCountdownSec);
        Assert.True(c.WorkBuddy.PhoneApprovals);
    }

    // #1210: a tone for each sound; a missing, unknown or non-text value is that sound's own default
    [Theory]
    [InlineData("\"bell\"", "bell")]
    [InlineData("\" Falling \"", "falling")]
    [InlineData("\"DINGDONG\"", "dingdong")]
    [InlineData("\"trumpet\"", null)]
    [InlineData("\"\"", null)]
    [InlineData("null", null)]
    [InlineData("3", null)]
    [InlineData("true", null)]
    [InlineData("[\"bell\"]", null)]
    public void SoundTonesSnapToAKnownToneOrTheSoundsOwnDefault(string value, string? expected)
    {
        var defaults = Load("{}").Display;
        Assert.Equal(("rising", "beeps", "beeps"), (defaults.FinishTone, defaults.ApprovalTone, defaults.NotifyTone));
        var d = Load($$"""{ "display": { "finishTone": {{value}}, "approvalTone": {{value}}, "notifyTone": {{value}} } }""").Display;
        Assert.Equal((expected ?? "rising", expected ?? "beeps", expected ?? "beeps"), (d.FinishTone, d.ApprovalTone, d.NotifyTone));
    }

    [Theory] // how a notification is announced (#1835)
    [InlineData("show", "show")]
    [InlineData(" Vibrate ", "vibrate")]
    [InlineData("both", "both")]
    [InlineData("loud", "both")]
    [InlineData(null, "both")]
    public void NotifyWithTakesOnlyItsThreeValues(string? given, string kept) =>
        Assert.Equal(kept, ConfigStore.Normalize(new AgentConfig { Display = new() { NotifyWith = given! } }).Display.NotifyWith);

    [Fact]
    public void SavingAnUnknownToneKeepsTheDefaultAndPreservesOtherSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-cfg-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            Assert.Null(store.Save("""{ "display": { "finishTone": 7, "approvalTone": "bell", "notifyTone": "nope", "finishSoundVolume": 41 } }"""));
            var d = store.Get().Display;
            Assert.Equal(("rising", "bell", "beeps", 41), (d.FinishTone, d.ApprovalTone, d.NotifyTone, d.FinishSoundVolume));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("{}", "default", "default")]
    [InlineData("""{"display":{"finishVibrationPattern":"single","finishVibrationStrength":"soft"}}""", "single", "soft")]
    [InlineData("""{"display":{"finishVibrationPattern":"long","finishVibrationStrength":"strong"}}""", "long", "strong")]
    [InlineData("""{"display":{"finishVibrationPattern":"unknown","finishVibrationStrength":"medium"}}""", "default", "medium")]
    [InlineData("""{"display":{"finishVibrationPattern":{},"finishVibrationStrength":35,"vibrate":false}}""", "default", "default")]
    public void FinishVibrationUsesKnownOptionsOrDefaults(string json, string pattern, string strength)
    {
        var display = Load(json).Display;
        Assert.Equal(pattern, display.FinishVibrationPattern);
        Assert.Equal(strength, display.FinishVibrationStrength);
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.Equal(display.Vibrate, JsonSerializer.Deserialize<AgentConfig>(stream, ConfigStore.ReadOpts)!.Display.Vibrate);
    }

    // #1164: how long the finished-session message stays; 0 keeps it until it is tapped
    [Theory]
    [InlineData("10", 10)]
    [InlineData("0", 0)]
    [InlineData("1", 3)]
    [InlineData("-5", 3)]
    [InlineData("300", 30)]
    [InlineData("7", 10)]
    [InlineData("4.4", 5)]
    [InlineData("3.25", 5)]
    [InlineData("0.25", 3)]
    [InlineData("-0.25", 3)]
    [InlineData("null", 3)]
    [InlineData("\"ten\"", 3)]
    [InlineData("true", 3)]
    public void FinishToastTimeIsClampedAndZeroMeansUntilTapped(string value, int expected)
    {
        Assert.Equal(3, Load("{}").Display.FinishToastSec);
        Assert.Equal(expected, Load($$"""{ "display": { "finishToastSec": {{value}} } }""").Display.FinishToastSec);
    }

    // #2076: the finished message as a banner (the default) or a full-screen card; anything else is the banner
    [Theory]
    [InlineData("{}", "banner")]
    [InlineData("""{"display":{"finishStyle":"card"}}""", "card")]
    [InlineData("""{"display":{"finishStyle":"banner"}}""", "banner")]
    [InlineData("""{"display":{"finishStyle":"Card"}}""", "banner")]
    [InlineData("""{"display":{"finishStyle":7}}""", "banner")]
    [InlineData("""{"display":{"finishStyle":null}}""", "banner")]
    public void FinishStyleIsBannerOrCard(string json, string expected) =>
        Assert.Equal(expected, Load(json).Display.FinishStyle);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorkBuddyUsageSettingReachesPublicConfig(bool enabled)
    {
        var c = Load("{}");
        c.WorkBuddy.ShowUsage = enabled;
        var workBuddy = JsonSerializer.SerializeToElement(c.ToPublic(), ConfigStore.WriteOpts).GetProperty("workBuddy");
        Assert.Equal(enabled, workBuddy.GetProperty("showUsage").GetBoolean());
    }

    // #1379: high-risk second tap stays on by default and reaches the phone through ToPublic
    [Fact]
    public void ConfirmHighRiskSecondTapDefaultsOnAndIsPublic()
    {
        Assert.True(Load("{}").Display.ConfirmHighRiskSecondTap);
        Assert.False(Load("""{ "display": { "confirmHighRiskSecondTap": false } }""").Display.ConfirmHighRiskSecondTap);
        var display = JsonSerializer.SerializeToElement(Load("{}").ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.True(display.GetProperty("confirmHighRiskSecondTap").GetBoolean());
    }

    // New Year fireworks: on by default, a switch turns them off, and the phone reads it through ToPublic
    [Fact]
    public void NewYearShowDefaultsOnAndIsPublic()
    {
        Assert.True(Load("{}").Display.NewYearShow);
        var display = JsonSerializer.SerializeToElement(Load("{}").ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.True(display.GetProperty("newYearShow").GetBoolean());
        var off = Load("""{ "display": { "newYearShow": false } }""");
        Assert.False(off.Display.NewYearShow);
        display = JsonSerializer.SerializeToElement(off.ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.False(display.GetProperty("newYearShow").GetBoolean());
    }

    // #1666: pages in a ring stay off by default and reach the phone through ToPublic
    [Fact]
    public void RingPagesDefaultsOffAndIsPublic()
    {
        Assert.False(Load("{}").Display.RingPages);
        // a malformed value reads as off and the rest of the file still loads (a failed load would give the defaults)
        foreach (var bad in new[] { "null", "\"yes\"" })
        {
            var c = Load($$"""{ "display": { "ringPages": {{bad}}, "idleReturnSec": 41 } }""");
            Assert.False(c.Display.RingPages);
            Assert.Equal(41, c.Display.IdleReturnSec);
        }
        var on = Load("""{ "display": { "ringPages": true } }""");
        Assert.True(on.Display.RingPages);
        var display = JsonSerializer.SerializeToElement(on.ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.True(display.GetProperty("ringPages").GetBoolean());
    }

    // #2246: the page-wrap vibration is on by default, can be turned off, and reaches the phone through ToPublic
    [Fact]
    public void VibratePageWrapDefaultsOnAndIsPublic()
    {
        Assert.True(Load("{}").Display.VibratePageWrap);
        Assert.True(Load("""{ "display": { "vibratePageWrap": true } }""").Display.VibratePageWrap);
        var off = Load("""{ "display": { "vibratePageWrap": false, "idleReturnSec": 41 } }""");
        Assert.False(off.Display.VibratePageWrap);
        Assert.Equal(41, off.Display.IdleReturnSec);
        var display = JsonSerializer.SerializeToElement(off.ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.False(display.GetProperty("vibratePageWrap").GetBoolean());
        // a malformed value reads as on and leaves the rest of the file in use
        foreach (var bad in new[] { "null", "\"false\"", "0", "{ \"a\": [1] }" })
        {
            var c = Load($$"""{ "display": { "vibratePageWrap": {{bad}}, "idleReturnSec": 41 } }""");
            Assert.True(c.Display.VibratePageWrap);
            Assert.Equal(41, c.Display.IdleReturnSec);
        }
    }

    // discussion 2703: thick sliders are off by default, and the switch survives a save and reaches the phone
    [Fact]
    public void ThickSlidersDefaultsOff_IsSavedAndIsPublic()
    {
        Assert.False(Load("{}").Display.ThickSliders);
        Assert.False(Load("""{ "display": { "thickSliders": "yes" } }""").Display.ThickSliders);
        var path = Path.Combine(Path.GetTempPath(), "pb-thick-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{}");
            Assert.Null(new ConfigStore(path).Save("""{ "display": { "thickSliders": true } }"""));
            var again = new ConfigStore(path).Get();
            Assert.True(again.Display.ThickSliders);
            Assert.True(JsonSerializer.SerializeToElement(again.ToPublic(), ConfigStore.WriteOpts).GetProperty("display").GetProperty("thickSliders").GetBoolean());
        }
        finally { File.Delete(path); }
    }

    // a switch that only the page knows looks fine in the demo, but the agent drops it when it saves
    [Fact]
    public void EveryDisplaySettingOnThePageIsKnownToTheAgent()
    {
        using var page = new StreamReader(AppPaths.Resource("settings.html")!);
        var bound = System.Text.RegularExpressions.Regex.Matches(page.ReadToEnd(), "data-bind=\"display\\.(\\w+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(bound.Count > 50);
        var known = typeof(DisplayConfig).GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ToHashSet();
        Assert.Empty(bound.Where(k => !known.Contains(k)));
    }

    // #1940: page edges in the cutout strip stay off by default and reach the phone through ToPublic
    [Fact]
    public void PageEdgesCutoutDefaultsOffAndIsPublic()
    {
        Assert.False(Load("{}").Display.PageEdgesCutout);
        foreach (var bad in new[] { "null", "\"yes\"", "1" })
        {
            var c = Load($$"""{ "display": { "pageEdgesCutout": {{bad}}, "idleReturnSec": 41 } }""");
            Assert.False(c.Display.PageEdgesCutout);
            Assert.Equal(41, c.Display.IdleReturnSec);
        }
        var on = Load("""{ "display": { "pageEdgesCutout": true } }""");
        Assert.True(on.Display.PageEdgesCutout);
        var display = JsonSerializer.SerializeToElement(on.ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.True(display.GetProperty("pageEdgesCutout").GetBoolean());
    }

    // #1924: the approval card text size is 100 to 200 %, anything else reads as 100, and it reaches the phone
    [Fact]
    public void ApprovalTextSizeDefaultsTo100AndStaysInRange()
    {
        Assert.Equal(100, Load("{}").Display.ApprovalTextSize);
        foreach (var bad in new[] { "0", "99", "201", "1000", "-150", "150.5", "null", "\"big\"", "true", "[150]" })
        {
            var c = Load($$"""{ "display": { "approvalTextSize": {{bad}}, "idleReturnSec": 41 } }""");
            Assert.Equal(100, c.Display.ApprovalTextSize);
            Assert.Equal(41, c.Display.IdleReturnSec);
        }
        foreach (var good in new[] { 100, 130, 200 })
            Assert.Equal(good, Load($$"""{ "display": { "approvalTextSize": {{good}} } }""").Display.ApprovalTextSize);
        var on = Load("""{ "display": { "approvalTextSize": 150 } }""");
        var display = JsonSerializer.SerializeToElement(on.ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.Equal(150, display.GetProperty("approvalTextSize").GetInt32());
    }

    // #1924 follow-up: the value is kept on the Settings slider's 10 % steps, so the slider, its label and the panel agree
    [Theory]
    [InlineData(155, 160)]
    [InlineData(154, 150)]
    [InlineData(105, 110)]
    [InlineData(104, 100)]
    [InlineData(199, 200)]
    [InlineData(130, 130)]
    public void ApprovalTextSizeIsKeptOnTheSlidersSteps(int stored, int read)
    {
        var c = Load($$"""{ "display": { "approvalTextSize": {{stored}} } }""");
        Assert.Equal(read, c.Display.ApprovalTextSize);
        // a value set in code is written on the steps too
        c.Display.ApprovalTextSize = stored;
        var display = JsonSerializer.SerializeToElement(c.ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.Equal(read, display.GetProperty("approvalTextSize").GetInt32());
    }

    [Fact]
    public void ToastSizesDefaultTo100AndStayOnTheSlidersSteps()
    {
        var d = Load("{}").Display;
        Assert.Equal(100, d.ToastTextSize);
        Assert.Equal(100, d.ToastSize);
        foreach (var bad in new[] { "0", "99", "201", "-150", "null", "\"big\"", "true", "[150]" })
        {
            var c = Load($$"""{ "display": { "toastTextSize": {{bad}}, "toastSize": {{bad}}, "idleReturnSec": 41 } }""");
            Assert.Equal(100, c.Display.ToastTextSize);
            Assert.Equal(100, c.Display.ToastSize);
            Assert.Equal(41, c.Display.IdleReturnSec);
        }
        var on = Load("""{ "display": { "toastTextSize": 155, "toastSize": 120 } }""");
        Assert.Equal(160, on.Display.ToastTextSize);
        Assert.Equal(120, on.Display.ToastSize);
        var display = JsonSerializer.SerializeToElement(on.ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.Equal(160, display.GetProperty("toastTextSize").GetInt32());
        Assert.Equal(120, display.GetProperty("toastSize").GetInt32());
    }

    [Theory]
    [InlineData("\"#FF1F3D\"", "#ff1f3d")]
    [InlineData("\"#1c1a2b\"", "#1c1a2b")]
    [InlineData("\"\"", "")]
    [InlineData("\"red\"", "")]
    [InlineData("\"#fff\"", "")]
    [InlineData("\"#ff1f3d\\n\"", "")]
    [InlineData("\"#ff1f3d; background: url(https://example.com/x)\"", "")]
    [InlineData("\"url(https://example.com/x)\"", "")]
    [InlineData("42", "")]
    [InlineData("null", "")]
    [InlineData("{}", "")]
    public void ToastColoursKeepOnlyASixDigitHexColour(string stored, string read)
    {
        var c = Load($$"""{ "display": { "toastBackground": {{stored}}, "toastTextColor": {{stored}}, "idleReturnSec": 41 } }""");
        Assert.Equal(read, c.Display.ToastBackground);
        Assert.Equal(read, c.Display.ToastTextColor);
        Assert.Equal(41, c.Display.IdleReturnSec);
        var display = JsonSerializer.SerializeToElement(c.ToPublic(), ConfigStore.WriteOpts).GetProperty("display");
        Assert.Equal(read, display.GetProperty("toastBackground").GetString());
        Assert.Equal(read, display.GetProperty("toastTextColor").GetString());
    }

    [Fact]
    public void TemplatesExpandIntoWidgets()
    {
        var c = Load("""{ "pages": [ { "template": "music" }, { "template": "music" } ] }""");
        Assert.Equal(["music", "music-2"], c.Pages.Select(p => p.Id));
        Assert.Contains(c.Pages[0].Widgets!, w => w.Type == "media");
        Assert.Null(c.Pages[0].Template);
    }

    [Theory]
    [InlineData("Desk / Live", "desk-live")]
    [InlineData("Desk + Live", "desk-live-2")]
    [InlineData("kitchen", "kitchen")]
    public void PageReferencesFollowIdNormalizationOnSaveAndReload(string reference, string expectedId)
    {
        var directory = Directory.CreateTempSubdirectory("phonebox-page-references-");
        try
        {
            var path = Path.Combine(directory.FullName, "config.json");
            var json = JsonSerializer.Serialize(new
            {
                pages = new[] { new { id = "Desk / Live" }, new { id = "Desk + Live" }, new { id = "kitchen" } },
                display = new { homePage = reference },
                phones = new[] { new { id = "desk", pages = new[] { reference } } },
                rules = new[] { new { when = "time", then = "goto", page = reference } },
            });
            var store = new ConfigStore(path);
            Assert.Null(store.Save(json));

            foreach (var config in new[] { store.Get(), new ConfigStore(path).Get() })
            {
                Assert.Equal(["desk-live", "desk-live-2", "kitchen"], config.Pages.Select(p => p.Id));
                var actual = (Home: config.Display.HomePage, Phone: string.Join(",", config.PagesFor("desk").Select(p => p.Id)),
                    Rule: Assert.Single(config.Rules).Page);
                Assert.Equal((expectedId, expectedId, expectedId), actual);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void ANewTemplateCannotTakeAnExistingPagesId()
    {
        var config = Load("""
            {
              "pages": [
                { "template": "music" },
                { "id": "music", "title": "Existing music page" }
              ]
            }
            """);

        Assert.Equal(["music-2", "music"], config.Pages.Select(p => p.Id));
    }

    [Fact]
    public void ANewWidgetCannotTakeAnExistingWidgetsPersistenceKey()
    {
        var config = Load("""
            {
              "pages": [{
                "id": "desk",
                "widgets": [
                  { "type": "timer" },
                  { "type": "timer", "id": "timer" }
                ]
              }]
            }
            """);

        Assert.Equal(["timer-2", "timer"], Assert.Single(config.Pages).Widgets!.Select(w => w.Id));
    }

    [Fact]
    public void TurkishCapitalDottedIKeepsItsLetterInIds()
    {
        // ToLowerInvariant leaves İ (U+0130) as it is; the id must not lose the letter ("zmir")
        var c = Load("""
        { "pages": [ { "title": "İzmir", "icon": "x", "widgets": [ { "type": "clock" } ] },
                     { "title": "İş Akışı", "icon": "x", "widgets": [ { "type": "clock" } ] } ],
          "shortcuts": [ { "label": "İndir", "cmd": "notepad" } ],
          "rules": [ { "name": "İkindi", "when": "always", "then": "notify" } ] }
        """);
        Assert.Equal(["izmir", "is-akisi"], c.Pages.Select(p => p.Id));
        Assert.Equal("indir", c.Shortcuts.Single().Id);
        Assert.Equal("ikindi", c.Rules.Single().Id);
    }

    [Fact]
    public void ANewShortcutNeverReusesAJustDeletedOnesId()
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-config-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            Assert.Null(store.Save("""{ "shortcuts": [ { "label": "Terminal", "cmd": "cmd.exe" } ] }"""));
            Assert.Equal("terminal", store.Get().Shortcuts.Single().Id);

            Assert.Null(store.Save("""{ "shortcuts": [ { "label": "Terminal", "cmd": "wt.exe" } ] }"""));
            Assert.Equal("terminal-2", store.Get().Shortcuts.Single().Id);
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void AStaleIdRejectedForANewShortcutDoesNotStealAKeptShortcutsId()
    {
        // A new shortcut's rejected (stale) candidate id must not occupy "used", or processing it before a kept
        // shortcut that still owns that exact id would bump the kept one to an unrelated id instead.
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-config-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            Assert.Null(store.Save("""{ "shortcuts": [ { "label": "Terminal", "cmd": "a.exe" }, { "label": "Terminal", "cmd": "b.exe" } ] }"""));
            Assert.Equal(["terminal", "terminal-2"], store.Get().Shortcuts.Select(s => s.Id));

            // "terminal" is deleted; a brand-new "Terminal" (no id, listed first) must not end up claiming
            // "terminal-2" ahead of the shortcut that explicitly keeps it.
            Assert.Null(store.Save("""{ "shortcuts": [ { "label": "Terminal", "cmd": "c.exe" }, { "id": "terminal-2", "label": "Terminal", "cmd": "b.exe" } ] }"""));
            Assert.Equal(["terminal-3", "terminal-2"], store.Get().Shortcuts.Select(s => s.Id));
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void ABlankIdShortcutListedFirstDoesNotStealAnExplicitIdListedAfterIt()
    {
        // Explicit ids are reserved in a first pass before any blank-id shortcut is assigned one, so list order
        // cannot let a brand-new shortcut take an id another shortcut in the same save explicitly asked to keep.
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-config-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            Assert.Null(store.Save("""{ "shortcuts": [ { "label": "Terminal", "cmd": "a.exe" } ] }"""));
            Assert.Equal("terminal", store.Get().Shortcuts.Single().Id);

            Assert.Null(store.Save("""
                { "shortcuts": [ { "label": "Terminal", "cmd": "new.exe" }, { "id": "terminal-2", "label": "Other", "cmd": "x.exe" } ] }
                """));
            Assert.Equal(["terminal-3", "terminal-2"], store.Get().Shortcuts.Select(s => s.Id));
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void LegacyHomePageKeepsItsTilesAndOptions()
    {
        // 0.6.1: a fixed "home" page with options
        var c = Load("""{ "pages": [ { "type": "home", "title": "Start", "options": { "tiles": ["cpu", "ram"], "media": false, "weather": false } } ] }""");
        var p = c.Pages.Single();
        Assert.Equal("Start", p.Title);
        Assert.DoesNotContain(p.Widgets!, w => w.Type == "media");
        var stats = p.Widgets!.Where(w => w.Type == "stat").ToList();
        Assert.Equal(["cpu", "ram"], stats.Select(w => w.Str("metric")));
        Assert.Equal(12, stats.Sum(w => w.W));                         // the tiles share the full width
        Assert.False(p.Widgets!.Single(w => w.Type == "clock").Bool("weather"));
        Assert.Equal(12, p.Widgets!.Single(w => w.Type == "clock").W); // no media: the clock takes the row
    }

    [Theory]
    [InlineData(null, true)] // on unless it says otherwise
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("\"false\"", false)] // a hand-written value that isn't true or false counts as off
    [InlineData("\"yes\"", false)]
    [InlineData("0", false)]
    [InlineData("null", false)]
    public void EndingProcessesIsAllowedByTrueOrByNothingWrittenOnly(string? value, bool allowed)
    {
        var option = value is null ? "" : ", \"allowKill\": " + value;
        var c = Load("{\"pages\":[{\"id\":\"p\",\"widgets\":[{\"id\":\"w\",\"type\":\"processes\",\"x\":0,\"y\":0,\"w\":6,\"h\":3,\"options\":{\"top\":5" + option + "}}]}]}");
        Assert.Equal(allowed, c.AllowKill());
    }

    [Fact]
    public void LegacyProcessPageKeepsTheKillSetting()
    {
        var c = Load("""{ "pages": [ { "type": "procs", "options": { "allowKill": false } } ] }""");
        Assert.False(c.Pages.Single().Widgets!.Single(w => w.Type == "processes").Bool("allowKill"));
    }

    [Fact]
    public void WidgetsStayOnTheGridAndGetUniqueIds()
    {
        var c = Load("""
        { "pages": [ { "id": "p", "title": "P", "widgets": [
            { "type": "clock", "x": 10, "y": 5, "w": 20, "h": 9 },
            { "type": "note", "id": "n", "x": -3, "y": 0, "w": 2, "h": 2 },
            { "type": "note", "id": "n", "x": 0, "y": 0, "w": 2, "h": 2 },
            { "type": "no-such-widget", "x": 0, "y": 0, "w": 2, "h": 2 } ] } ] }
        """);
        var ws = c.Pages.Single().Widgets!;
        Assert.Equal(3, ws.Count);                                      // the unknown widget is dropped
        var clock = ws[0];
        Assert.True(clock.X + clock.W <= Catalog.Cols && clock.Y + clock.H <= Catalog.MaxRows);
        Assert.Equal(9, clock.H); // taller than a phone page, still inside the tablet maximum
        Assert.Equal(0, ws[1].X);
        Assert.Equal(["clock", "n", "n-2"], ws.Select(w => w.Id));
    }

    [Fact]
    public void WidgetsOnLaterRowsStayThereUntilTheMaximum()
    {
        var c = Load("""
        { "pages": [ { "id": "p", "title": "P", "widgets": [
            { "type": "clock", "x": 0, "y": 6, "w": 6, "h": 2 },
            { "type": "note", "x": 0, "y": 40, "w": 2, "h": 30 } ] } ] }
        """);
        var ws = c.Pages.Single().Widgets!;
        Assert.Equal(6, ws[0].Y); // below a phone's 6 rows: kept for a tablet
        Assert.Equal(2, ws[0].H);
        Assert.Equal(Catalog.MaxRows, ws[1].H);
        Assert.True(ws[1].Y + ws[1].H <= Catalog.MaxRows);
    }

    [Fact]
    public void MoreRowsOnATabletIsOffByDefaultAndKeptWhenOn()
    {
        Assert.False(Load("{}").Display.TabletRows);
        Assert.True(Load("""{ "display": { "tabletRows": true } }""").Display.TabletRows);
        // the default files are embedded in the agent, not copied next to the tests
        foreach (var name in new[] { "config.default.json", "config.default.linux.json", "config.default.macos.json" })
        {
            using var stream = typeof(AgentConfig).Assembly.GetManifestResourceStream(name);
            Assert.NotNull(stream);
            using var doc = System.Text.Json.JsonDocument.Parse(stream, new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
            Assert.Equal(System.Text.Json.JsonValueKind.False, doc.RootElement.GetProperty("display").GetProperty("tabletRows").ValueKind);
        }
    }

    [Fact]
    public void AtLeastOnePageStaysEnabled()
    {
        var c = Load("""{ "pages": [ { "template": "clock", "enabled": false }, { "template": "music", "enabled": false } ] }""");
        Assert.True(c.Pages[0].Enabled);
    }

    [Fact]
    public void ThePhoneNeverSeesCommands()
    {
        var c = Load("""
        { "pages": [ { "id": "p", "title": "P", "widgets": [ { "type": "command", "x": 0, "y": 0, "w": 3, "h": 2, "options": { "command": "secret-script.ps1", "commandUnix": "secret-unix.sh", "future": "secret-x", "title": "T" } } ] } ],
          "shortcuts": [ { "id": "s", "label": "S", "cmd": "secret.exe", "args": "--token abc" } ] }
        """);
        var json = JsonSerializer.Serialize(c.ToPublic());
        Assert.DoesNotContain("secret", json);
        Assert.DoesNotContain("--token", json);
        Assert.Contains("\"T\"", json);
    }

    // The Home Assistant dashboard widget opens the server from the phone: the phone gets the address, only while one of
    // its pages has such a widget (also inside a Smart Stack), and never the token.
    [Theory]
    [InlineData("""{ "type": "hadash", "x": 0, "y": 0, "w": 12, "h": 6 }""", true)]
    [InlineData("""{ "type": "stack", "x": 0, "y": 0, "w": 6, "h": 3, "options": { "widgets": [ { "id": "a", "type": "hadash" } ] } }""", true)]
    [InlineData("""{ "type": "ha", "x": 0, "y": 0, "w": 6, "h": 3 }""", false)]
    public void ThePhoneGetsTheHomeAssistantAddressOnlyForADashboardWidget(string widget, bool sent)
    {
        var c = Load($$"""
        { "homeAssistant": { "url": "http://192.168.1.10:8123", "token": "secret-ha-token" },
          "pages": [ { "id": "p", "title": "P", "widgets": [ {{widget}} ] } ] }
        """);
        var pub = JsonSerializer.SerializeToElement(c.ToPublic(), ConfigStore.WriteOpts);
        Assert.DoesNotContain("secret-ha-token", pub.GetRawText());
        var ha = pub.TryGetProperty("homeAssistant", out var x) ? x : default;
        if (sent) Assert.Equal("http://192.168.1.10:8123", ha.GetProperty("url").GetString());
        else Assert.True(ha.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
    }

    // Some Android versions cannot find a .local name (mDNS) in a WebView: the phone may also try the addresses the name
    // has on this computer (after the name itself: this computer may be on another network than the phone).
    [Theory]
    [InlineData("http://homeassistant.local:8123", "http://192.168.1.10:8123|http://172.31.0.5:8123")]
    [InlineData("http://homeassistant.local:8123/", "http://192.168.1.10:8123/|http://172.31.0.5:8123/")]
    [InlineData("https://HA.local", "https://192.168.1.10|https://172.31.0.5")]
    [InlineData("http://192.168.1.20:8123", "")]           // an address needs nothing else
    [InlineData("https://ha.example.com", "")]             // nor does a name in DNS
    [InlineData("homeassistant.local:8123", "")]           // not a URL
    public void ALocalNameComesWithTheAddressesItHasHere(string url, string expected) =>
        Assert.Equal(expected, string.Join('|', HaAddress.Alternatives(url, host => host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? ["192.168.1.10", "172.31.0.5"] : [])));

    [Fact]
    public void ALocalNameThatCannotBeFoundHasNoAlternatives() =>
        Assert.Empty(HaAddress.Alternatives("http://nowhere.local:8123", _ => []));

    [Fact]
    public void ALocalNameThatIsNotFoundOnceKeepsTheAddressesFoundBefore()
    {
        var host = $"ha-{Guid.NewGuid():N}.local";
        var t0 = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        var answer = new[] { System.Net.IPAddress.Parse("192.168.1.10") };
        Task<System.Net.IPAddress[]> Dns(string _) => Task.FromResult(answer);
        Assert.Equal(["192.168.1.10"], HaAddress.Lookup(host, Dns, t0));
        // ten minutes on, Windows answers with IPv6 only (or nothing): the phone keeps the address it has
        answer = [System.Net.IPAddress.Parse("fe80::1")];
        Assert.Equal(["192.168.1.10"], HaAddress.Lookup(host, Dns, t0.AddMinutes(11)));
        // and the name is looked up again a minute later, with what it has now
        answer = [System.Net.IPAddress.Parse("192.168.1.20")];
        Assert.Equal(["192.168.1.10"], HaAddress.Lookup(host, Dns, t0.AddMinutes(11.5)));
        Assert.Equal(["192.168.1.20"], HaAddress.Lookup(host, Dns, t0.AddMinutes(12.1)));
    }

    [Fact]
    public void AnAddressNotFoundAgainIsKeptForSixHoursAtMost()
    {
        var host = $"ha-{Guid.NewGuid():N}.local";
        var t0 = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        var answer = new[] { System.Net.IPAddress.Parse("192.168.1.10") };
        Task<System.Net.IPAddress[]> Dns(string _) => Task.FromResult(answer);
        Assert.Equal(["192.168.1.10"], HaAddress.Lookup(host, Dns, t0));
        // from now on every lookup fails: the address found at t0 is kept, but not past six hours from then,
        // as DHCP may have given it to another device by that time
        answer = [];
        for (var m = 1.5; m < 6 * 60; m += 1.5) Assert.Equal(["192.168.1.10"], HaAddress.Lookup(host, Dns, t0.AddMinutes(m)));
        // a failed lookup just before the limit leaves a cache entry that must not outlive the limit either
        var host2 = $"ha-{Guid.NewGuid():N}.local";
        answer = [System.Net.IPAddress.Parse("192.168.1.11")];
        HaAddress.Lookup(host2, Dns, t0);
        answer = [];
        Assert.Equal(["192.168.1.11"], HaAddress.Lookup(host2, Dns, t0.AddMinutes(359.5)));
        Assert.Empty(HaAddress.Lookup(host2, Dns, t0.AddMinutes(360.25)));
        Assert.Empty(HaAddress.Lookup(host, Dns, t0.AddHours(6).AddMinutes(1)));
        Assert.Empty(HaAddress.Lookup(host, Dns, t0.AddDays(7)));
        // found again, it is kept again from then
        answer = [System.Net.IPAddress.Parse("192.168.1.10")];
        Assert.Equal(["192.168.1.10"], HaAddress.Lookup(host, Dns, t0.AddDays(7).AddMinutes(2)));
    }

    [Fact]
    public void ALocalNameNeverFoundIsLookedUpAgainAfterAMinute()
    {
        var host = $"ha-{Guid.NewGuid():N}.local";
        var t0 = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        var calls = 0;
        Task<System.Net.IPAddress[]> Dns(string _) { calls++; return Task.FromResult(Array.Empty<System.Net.IPAddress>()); }
        Assert.Empty(HaAddress.Lookup(host, Dns, t0));
        Assert.Empty(HaAddress.Lookup(host, Dns, t0.AddSeconds(30)));
        Assert.Equal(1, calls);
        Assert.Empty(HaAddress.Lookup(host, Dns, t0.AddMinutes(1.5)));
        Assert.Equal(2, calls);
    }

    // The dashboard widget signs in with Home Assistant's own sign-in: the phone gets the server's address, never the token.
    [Fact]
    public void TheDashboardWidgetNeverGetsTheToken()
    {
        var c = Load("""
        { "homeAssistant": { "url": "http://192.168.1.10:8123", "token": "secret-ha-token" },
          "pages": [ { "id": "p", "title": "P", "widgets": [ { "id": "d", "type": "hadash", "x": 0, "y": 0, "w": 12, "h": 6 } ] } ] }
        """);
        var pub = JsonSerializer.Serialize(c.ToPublic());
        Assert.Contains("192.168.1.10:8123", pub);
        Assert.DoesNotContain("secret-ha-token", pub);
    }

    // A user name or password written into the address stays on the computer too.
    [Theory]
    [InlineData("http://alice:secret-pass@ha.example.com:8123", "http://ha.example.com:8123")]
    [InlineData("https://alice@ha.example.com/", "https://ha.example.com")]
    [InlineData("http://192.168.1.10:8123", "http://192.168.1.10:8123")]
    [InlineData("ftp://ha.example.com", null)]
    public void TheDashboardWidgetGetsTheAddressWithoutUserInfo(string url, string? expected)
    {
        var c = Load($$"""
        { "homeAssistant": { "url": "{{url}}" },
          "pages": [ { "id": "p", "title": "P", "widgets": [ { "id": "d", "type": "hadash", "x": 0, "y": 0, "w": 12, "h": 6 } ] } ] }
        """);
        var ha = JsonSerializer.SerializeToElement(c.ToPublic()).GetProperty("homeAssistant");
        Assert.Equal(expected, ha.GetProperty("url").GetString());
        Assert.DoesNotContain("alice", ha.ToString());
    }

    [Fact]
    public void ThePhoneLearnsWhichShortcutPicturesAreUploads()
    {
        // only an uploaded picture may fill a Big button; a program's own icon (also with an iconRev) may not
        var c = Load("""{ "shortcuts": [ { "id": "up", "label": "Up", "cmd": "a.exe" }, { "id": "own", "label": "Own", "cmd": "b.exe" } ] }""");
        var pub = JsonSerializer.SerializeToElement(c.ToPublic(null, s => (7, s.Id == "up")));
        var byId = pub.GetProperty("shortcuts").EnumerateArray().ToDictionary(s => s.GetProperty("Id").GetString()!);
        Assert.True(byId["up"].GetProperty("iconUpload").GetBoolean());
        Assert.False(byId["own"].GetProperty("iconUpload").GetBoolean());
        Assert.Equal(7, byId["own"].GetProperty("iconRev").GetInt64());
        // without the lookup (tests, older callers) nothing counts as an upload
        Assert.All(JsonSerializer.SerializeToElement(c.ToPublic()).GetProperty("shortcuts").EnumerateArray(),
            s => Assert.False(s.GetProperty("iconUpload").GetBoolean()));
    }

    [Fact]
    public void RulesAreCleanedUp()
    {
        var c = Load("""{ "rules": [ { "when": "explode", "then": "goto" }, { "name": "Away", "when": "idle", "value": 99999, "then": "notify", "level": "weird" }, { "name": "Away", "when": "idle", "then": "goto" } ] }""");
        Assert.Equal(["away", "away-2"], c.Rules.Select(r => r.Id));
        Assert.Equal(1440, c.Rules[0].Value);
        Assert.Equal("info", c.Rules[0].Level);
    }

    [Theory]
    [InlineData("""{"display":{"standby":"power"}}""", false, "off")]
    [InlineData("""{"deviceSerial":"FAKE1","display":{"standby":"power"}}""", false, "off")]
    [InlineData("""{"deviceSerial":"FAKE1","display":{"standby":"power"}}""", true, "power")]
    [InlineData("""{"deviceSerial":"FAKE1","ignoredDeviceSerials":["FAKE1"],"display":{"standby":"power"}}""", true, "off")]
    public void StandbyReachesOnlyTheSelectedUsbPhone(string json, bool selected, string expected)
    {
        var c = Load(json);
        var display = JsonSerializer.SerializeToElement(c.ToPublic(standbyForPhone: selected), ConfigStore.WriteOpts).GetProperty("display");
        Assert.Equal(expected, display.GetProperty("standby").GetString());
        Assert.Equal("power", c.Display.Standby); // the saved value is unchanged
    }

    [Fact]
    public void ComputerNotificationsDefaultsAreOffAndEmpty()
    {
        var config = Load("{}");
        Assert.False(config.ComputerNotifications.Enabled);
        Assert.Empty(config.ComputerNotifications.Apps);
        Assert.False(config.ComputerNotifications.TitleOnly);
    }

    [Fact]
    public void ComputerNotificationsNullSectionIsCreatedWithDefaults()
    {
        var config = Load("""{"computerNotifications": null}""");
        Assert.False(config.ComputerNotifications.Enabled);
        Assert.Empty(config.ComputerNotifications.Apps);
        Assert.False(config.ComputerNotifications.TitleOnly);
    }

    [Fact]
    public void ComputerNotificationsAppsAreNormalized()
    {
        var config = Load("""{"computerNotifications": {"apps": ["  App1  ", "app1", "APP2 with extra", "  ", null, ""]}}""");
        var apps = config.ComputerNotifications.Apps;
        Assert.Equal(2, apps.Count);
        Assert.Equal("App1", apps[0]);
        Assert.Equal("APP2 with extra", apps[1]);
    }

    [Fact]
    public void ComputerNotificationsAppsLongerThan100CharsAreDropped()
    {
        // shortening one would allow a different app than the one named, so it is dropped instead
        var json = "{\"computerNotifications\": {\"apps\": [\"" + new string('A', 100) + "B\", \"" + new string('C', 100) + "\"]}}";
        var config = Load(json);
        Assert.Equal([new string('C', 100)], config.ComputerNotifications.Apps);
    }

    [Fact]
    public void ComputerNotificationsNullAppsReadAsEmpty()
    {
        var config = Load("""{"computerNotifications": {"enabled": true, "apps": null}}""");
        Assert.NotNull(config.ComputerNotifications.Apps);
        Assert.Empty(config.ComputerNotifications.Apps);
    }

    [Theory]
    [InlineData("""{"computerNotifications": {"enabled": false, "titleOnly": null}}""")]
    [InlineData("""{"computerNotifications": {"enabled": "yes", "titleOnly": 1}}""")]
    [InlineData("""{"computerNotifications": {"enabled": null, "titleOnly": "true"}}""")]
    public void ComputerNotificationsMalformedSwitchesReadAsTheirCarefulSide(string json)
    {
        // a bad value must not make the whole file unreadable (which would keep an earlier, enabled configuration);
        // it reads as the side that sends less: off for the switch, titles only (ConfigLoad.Careful)
        var config = Load(json);
        Assert.False(config.ComputerNotifications.Enabled);
        Assert.True(config.ComputerNotifications.TitleOnly);
    }

    [Fact]
    public void ComputerNotificationsAppsAreDeduplicatedCaseInsensitively()
    {
        var config = Load("{\"computerNotifications\": {\"apps\": [\"Firefox\", \"firefox\", \"FIREFOX\", \"chrome\"]}}");
        var apps = config.ComputerNotifications.Apps;
        Assert.Equal(2, apps.Count);
        Assert.Equal("Firefox", apps[0]);
        Assert.Equal("chrome", apps[1]);
    }

    [Fact]
    public void ComputerNotificationsAppsAreCappedAt200Entries()
    {
        var apps = Enumerable.Range(0, 250).Select(i => "app" + i).ToList();
        var appsJson = string.Join(",", apps.Select(a => $"\"{a}\""));
        var json = "{\"computerNotifications\": {\"apps\": [" + appsJson + "]}}";
        var config = Load(json);
        Assert.Equal(200, config.ComputerNotifications.Apps.Count);
    }

    [Fact]
    public void ComputerNotificationsSectionAbsentFromPublicConfig()
    {
        var config = Load("""{"computerNotifications": {"enabled": true, "apps": ["test"], "titleOnly": true}}""");
        var publicConfig = JsonSerializer.SerializeToElement(config.ToPublic(), ConfigStore.WriteOpts);
        Assert.False(publicConfig.TryGetProperty("computerNotifications", out _));
    }
}

public class LanTests
{
    [Theory]
    [InlineData("/api/state", true)]
    [InlineData("/api/stream", true)]
    [InlineData("/api/run/terminal", true)]
    [InlineData("/api/apps", true)]
    [InlineData("/api/apps/open", true)]
    [InlineData("/api/feeds", true)]
    [InlineData("/api/feeds/open", true)]
    [InlineData("/api/photos", true)]
    [InlineData("/api/photos/0123456789abcdef", true)]
    [InlineData("/api/steam", true)]
    [InlineData("/api/steam/avatar", true)]
    [InlineData("/api/steam/other", false)]
    [InlineData("/api/steam/library", true)]
    [InlineData("/api/steam/cover", true)]
    [InlineData("/api/steam/launch", true)]
    [InlineData("/api/steam/library/x", false)]
    [InlineData("/api/steam/games", false)]
    [InlineData("/api/slack", true)]
    [InlineData("/api/slack/refresh", true)]
    [InlineData("/api/slack/x", false)]
    [InlineData("/api/slack/scopes", false)]
    [InlineData("/api/lyrics", true)]
    [InlineData("/api/lyrics/search", false)]
    [InlineData("/api/llamaswap", true)]
    [InlineData("/api/push/temperature", true)]
    [InlineData("/api/settings", false)]
    [InlineData("/api/pair", false)]
    [InlineData("/api/pair/claim", true)]
    [InlineData("/api/pair/start", false)]
    [InlineData("/api/pair/cancel", false)]
    [InlineData("/api/pair/status", false)]
    [InlineData("/api/pair/claim/x", false)]
    [InlineData("/api/shortcuts/test", false)]
    [InlineData("/api/shortcuts/icon", true)]
    [InlineData("/api/settings/shortcut-icon", false)]
    [InlineData("/api/settings/output-icon", false)]
    [InlineData("/api/claude/hook", false)]
    [InlineData("/api/codex/hook", false)]
    [InlineData("/api/hooks/copilot/permission", true)]
    [InlineData("/api/hooks/copilot/permission/0a1b", true)]
    [InlineData("/api/hooks/copilot/permission/history", false)]
    [InlineData("/api/obs-test", false)]
    [InlineData("/api/ha/test", false)]
    [InlineData("/api/phones", false)]
    [InlineData("/api/rules/test", false)]
    [InlineData("/api/computer-time", true)]
    [InlineData("/api/computer-time/apps", false)]
    [InlineData("/api/computer-time/clear", false)]
    [InlineData("/panel/main.js", false)]
    [InlineData("/", false)]
    public void OnlyThePhoneApiIsReachableOverWifi(string path, bool allowed) => Assert.Equal(allowed, Lan.AllowedOverLan(new PathString(path)));

    [Theory]
    [InlineData("/api/push/x", true)]
    [InlineData("/api/notify", true)]
    [InlineData("/api/goto/2", true)]
    [InlineData("/api/refresh", true)]
    [InlineData("/api/hooks/copilot/permission", true)]
    [InlineData("/api/hooks/copilot/permission/0a1b", true)]
    [InlineData("/api/hooks/copilot/permission/history", false)]
    [InlineData("/api/hooks/copilot/permission/History", false)]
    [InlineData("/api/hooks/copilot/permission/a/b", false)]
    [InlineData("/api/hooks/claude/permission", false)]
    [InlineData("/api/approvals/abc", false)]
    [InlineData("/api/state", false)]
    [InlineData("/api/run/x", false)]
    public void TheWebhookKeyOpensOnlyWebhooks(string path, bool webhook) => Assert.Equal(webhook, Lan.IsWebhook(new PathString(path)));

    [Fact]
    public void TokensAreComparedExactly()
    {
        Assert.True(Lan.Matches("Bearer abc123", "abc123"));
        Assert.False(Lan.Matches("Bearer abc12", "abc123"));
        Assert.False(Lan.Matches("abc123", "abc123"));
        Assert.False(Lan.Matches(null, "abc123"));
        Assert.True(Lan.MatchesQuery("abc123", "abc123"));
        Assert.False(Lan.MatchesQuery("", "abc123"));
        Assert.False(Lan.MatchesQuery(null, "abc123"));
    }

    [Theory]
    // A Hyper-V external switch owns the physical NIC's address and gateway: skipping it emptied
    // the pairing QR's host list (#175). Host-only and NAT virtual adapters have no gateway.
    [InlineData("Hyper-V Virtual Ethernet Adapter vEthernet (WAN)", true, false)]
    [InlineData("Hyper-V Virtual Ethernet Adapter vEthernet (Default Switch)", false, true)]
    [InlineData("WSL adapter vEthernet (WSL)", false, true)]
    [InlineData("VMware Virtual Ethernet Adapter VMnet8", false, true)]
    [InlineData("Bluetooth Device (Personal Area Network)", false, true)]
    [InlineData("Intel(R) Ethernet Controller I219-LM Ethernet", false, false)]
    [InlineData("Intel(R) Ethernet Controller I219-LM Ethernet", true, false)]
    public void VirtualAdaptersAreSkippedUnlessTheyCarryTheDefaultRoute(string desc, bool hasGateway, bool skip) =>
        Assert.Equal(skip, Lan.ShouldSkipAdapter(desc, hasGateway));
}

public class PushTests
{
    [Theory]
    [InlineData("temperature", true)]
    [InlineData("build.main-ci_2", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("../etc", false)]
    public void Keys(string key, bool valid) => Assert.Equal(valid, PushStore.ValidKey(key));

    [Fact]
    public void ValuesAreTyped()
    {
        Assert.Equal(JsonValueKind.Number, PushStore.ParseValue("21.5").ValueKind);
        Assert.Equal(JsonValueKind.True, PushStore.ParseValue("true").ValueKind);
        Assert.Equal(JsonValueKind.String, PushStore.ParseValue("passed").ValueKind);
        Assert.Equal(JsonValueKind.String, PushStore.ParseValue("NaN").ValueKind);
    }
}

/// <summary>Audit F10: a settings tab loaded earlier must not silently undo a change saved since (a stale tab once turned the night screen back on).</summary>
public class ConfigConcurrencyTests
{
    private static (ConfigStore Store, string Path) NewStore()
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{}");
        return (new ConfigStore(path), path);
    }

    private static string With(ConfigStore s, Action<AgentConfig> edit)
    {
        var c = JsonSerializer.Deserialize<AgentConfig>(System.Text.Json.JsonSerializer.Serialize(s.Get(), ConfigStore.WriteOpts), ConfigStore.WriteOpts)!;
        edit(c);
        return JsonSerializer.Serialize(c, ConfigStore.WriteOpts);
    }

    [Fact]
    public void AStaleSaveIsRefusedAndTheNewerChangeStays()
    {
        var (s, path) = NewStore();
        try
        {
            var loadedByTabA = s.Version;
            var tabA = With(s, c => c.Night.Brightness = 0.03);
            Thread.Sleep(20);
            Assert.Null(s.Save(With(s, c => c.Night.Start = "01:11"), s.Version));   // tab B, up to date
            Assert.Equal(ConfigStore.Conflict, s.Save(tabA, loadedByTabA));           // tab A, stale
            Assert.Equal("01:11", s.Get().Night.Start);
            Assert.Equal(0.02, s.Get().Night.Brightness);
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void EveryWriteMovesTheVersionForward()
    {
        // The version is the file's write time, which Windows keeps in coarse steps: two quick writes could share one
        // version, and a stale save got through. A write time ahead of the clock stands in for "the same step" here, on
        // any machine: a write must still move the version past it.
        var (s, path) = NewStore();
        try
        {
            var ahead = DateTime.UtcNow.AddMinutes(5);
            File.SetLastWriteTimeUtc(path, ahead);
            var loaded = s.Version;
            Assert.Null(s.Save(With(s, c => c.Night.Start = "01:11"), loaded));
            Assert.True(s.Version > loaded);
            Assert.Equal(ConfigStore.Conflict, s.Save(With(s, c => c.Night.End = "06:06"), loaded)); // the stale one

            File.SetLastWriteTimeUtc(path, ahead);
            loaded = s.Version;
            s.Touch();
            Assert.True(s.Version > loaded);
            Assert.True(s.VersionConflict(loaded.ToString()));
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void TouchAdvancesVersionSoAnotherTabsConflictCheckNoticesIt()
    {
        var (s, path) = NewStore();
        try
        {
            var loaded = s.Version;
            Assert.False(s.VersionConflict(loaded.ToString()));
            Assert.False(s.VersionConflict(null)); // no header sent: never a conflict
            Thread.Sleep(20);
            s.Touch();
            Assert.True(s.VersionConflict(loaded.ToString()));
            Assert.False(s.VersionConflict(s.Version.ToString()));
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void GeneratedKeysPersistForANewConfigWithoutReplacingUnreadableFiles()
    {
        var dir = Directory.CreateTempSubdirectory("phonebox-config-");
        try
        {
            var path = Path.Combine(dir.FullName, "config.json");
            var store = new ConfigStore(path);
            var generated = store.Get().Lan;
            store.PersistGenerated();
            Assert.True(File.Exists(path));
            var restarted = new ConfigStore(path).Get().Lan;
            Assert.Equal(generated.Token, restarted.Token);
            Assert.Equal(generated.WebhookToken, restarted.WebhookToken);

            const string invalid = "{ incomplete";
            File.WriteAllText(path, invalid);
            new ConfigStore(path).PersistGenerated();
            Assert.Equal(invalid, File.ReadAllText(path));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void DeletingSettingsInvalidatesTheVersionHeldByOpenTabs()
    {
        var (store, path) = NewStore();
        try
        {
            var version = store.Version;
            var stale = With(store, c => c.Night.Start = "01:11");
            File.Delete(path);

            Assert.Equal(ConfigStore.Conflict, store.Save(stale, version));
            Assert.False(File.Exists(path));
            Assert.Null(store.Save(stale, store.Version));
            Assert.True(File.Exists(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AnUpToDateSaveAndASaveWithoutAVersionGoThrough()
    {
        var (s, path) = NewStore();
        try
        {
            Assert.Null(s.Save(With(s, c => c.Night.Start = "01:11"), s.Version));
            Thread.Sleep(20);
            Assert.Null(s.Save(With(s, c => c.Night.Start = "02:22"), null));        // scripts and backups send no version
            Assert.Equal("02:22", s.Get().Night.Start);
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Theory]
    [InlineData("{}", "weather")]
    [InlineData("""{"sensorTemperatureUnit":"fahrenheit"}""", "fahrenheit")]
    [InlineData("""{"sensorTemperatureUnit":"celsius"}""", "celsius")]
    [InlineData("""{"sensorTemperatureUnit":"unknown"}""", "weather")]
    [InlineData("""{"sensorTemperatureUnit":true}""", "weather")]
    [InlineData("""{"sensorTemperatureUnit":null}""", "weather")]
    public void SensorTemperatureUnitSurvivesSaveAndReachesThePanel(string display, string expected)
    {
        var (store, path) = NewStore();
        try
        {
            Assert.Null(store.Save("{\"display\":" + display + "}"));
            var saved = new ConfigStore(path).Get();
            Assert.Equal(expected, saved.Display.SensorTemperatureUnit);
            var publicConfig = JsonSerializer.SerializeToElement(saved.ToPublic(), ConfigStore.WriteOpts);
            Assert.Equal(expected, publicConfig.GetProperty("display").GetProperty("sensorTemperatureUnit").GetString());
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Theory]
    [InlineData("{}", "bytes")]
    [InlineData("""{"networkSpeedUnit":"bits"}""", "bits")]
    [InlineData("""{"networkSpeedUnit":"bytes"}""", "bytes")]
    [InlineData("""{"networkSpeedUnit":"unknown"}""", "bytes")]
    [InlineData("""{"networkSpeedUnit":true}""", "bytes")]
    [InlineData("""{"networkSpeedUnit":null}""", "bytes")]
    public void NetworkSpeedUnitSurvivesSaveAndReachesThePanel(string display, string expected)
    {
        var (store, path) = NewStore();
        try
        {
            Assert.Null(store.Save("{\"display\":" + display + "}"));
            var saved = new ConfigStore(path).Get();
            Assert.Equal(expected, saved.Display.NetworkSpeedUnit);
            var publicConfig = JsonSerializer.SerializeToElement(saved.ToPublic(), ConfigStore.WriteOpts);
            Assert.Equal(expected, publicConfig.GetProperty("display").GetProperty("networkSpeedUnit").GetString());
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void DisplayLanguageDefaultsAndExposesToPublic()
    {
        var (s, path) = NewStore();
        try
        {
            Assert.Equal("auto", s.Get().Display.Language);

            Assert.Null(s.Save("""{"display":{"language":"tr"}}"""));
            Assert.Equal("tr", s.Get().Display.Language);
            var pub = JsonSerializer.Serialize(s.Get().ToPublic(), ConfigStore.WriteOpts);
            using var doc = JsonDocument.Parse(pub);
            Assert.Equal("tr", doc.RootElement.GetProperty("display").GetProperty("language").GetString());
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Theory]
    [InlineData("\"TR\"", "tr")]       // any case
    [InlineData("\" de \"", "de")]     // stray spaces
    [InlineData("\"vi\"", "vi")]       // added after the list was first written (#177)
    [InlineData("\"pt-BR\"", "pt-BR")] // distinct from pt; casing must survive the round trip, i18n.js looks it up by exact code
    [InlineData("\"pt-br\"", "pt-BR")] // any case still normalizes to the canonical pt-BR, not a lowercase copy
    [InlineData("\"zh-hant\"", "zh-Hant")]
    [InlineData("\"AR\"", "ar")]
    [InlineData("\"FA\"", "fa")]
    [InlineData("\"xx\"", "auto")]     // a language PhoneBox does not have
    [InlineData("null", "auto")]
    [InlineData("\"\"", "auto")]
    public void ADisplayLanguageItDoesNotKnowFollowsThePhone(string json, string expected)
    {
        var (s, path) = NewStore();
        try
        {
            Assert.Null(s.Save("{\"display\":{\"language\":" + json + "}}"));
            Assert.Equal(expected, s.Get().Display.Language);
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void EmbeddedI18nResourceExists()
    {
        using var s = AppPaths.Resource("www/i18n.js");
        Assert.NotNull(s);
    }

    [Fact]
    public void EveryLanguageThePanelHasCanBeSaved()
    {
        // a language added to i18n.js but not to DisplayConfig.Languages is saved as "auto", so picking it does nothing
        using var s = AppPaths.Resource("www/i18n.js");
        Assert.NotNull(s);
        var js = new StreamReader(s!).ReadToEnd();
        var codes = System.Text.RegularExpressions.Regex.Matches(js, @"\{\s*code:\s*'([A-Za-z]{2,3}(?:-[A-Za-z]{2,4})?)'").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Contains("en", codes);
        Assert.Equal(codes.Order(), DisplayConfig.Languages.Where(l => l != "auto").Order());
    }
}

public class Hour12ConfigTests
{
    [Theory]
    [InlineData("{}", "false", JsonValueKind.False)]
    [InlineData("""{"display":{"hour12":false}}""", "false", JsonValueKind.False)]
    [InlineData("""{"display":{"hour12":true}}""", "true", JsonValueKind.True)]
    [InlineData("""{"display":{"hour12":"true"}}""", "true", JsonValueKind.True)]
    [InlineData("""{"display":{"hour12":"12h"}}""", "true", JsonValueKind.True)]
    [InlineData("""{"display":{"hour12":"false"}}""", "false", JsonValueKind.False)]
    [InlineData("""{"display":{"hour12":"auto"}}""", "auto", JsonValueKind.String)]
    [InlineData("""{"display":{"hour12":" AUTO "}}""", "auto", JsonValueKind.String)]
    [InlineData("""{"display":{"hour12":"bogus"}}""", "false", JsonValueKind.False)]
    [InlineData("""{"display":{"hour12":null}}""", "false", JsonValueKind.False)]
    [InlineData("""{"display":{"hour12":123}}""", "false", JsonValueKind.False)]
    [InlineData("""{"display":{"hour12":["bad"]}}""", "false", JsonValueKind.False)]
    public void DisplayHour12NormalizesAndPreservesWireTypes(string inputJson, string expectedNormalized, JsonValueKind expectedWrittenKind)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-h12-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(inputJson));
            Assert.Equal(expectedNormalized, store.Get().Display.Hour12);

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var prop = doc.RootElement.GetProperty("display").GetProperty("hour12");
            Assert.Equal(expectedWrittenKind, prop.ValueKind);
            if (expectedWrittenKind == JsonValueKind.String) Assert.Equal("auto", prop.GetString());
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }
}

public class ArtTintConfigTests
{
    // display.artTint was an on/off switch before its levels (#1802): a saved true/false reads as subtle/off and is written
    // back the same, so shipped configs need no migration and an older phone app (artTint !== false) keeps working.
    [Theory]
    [InlineData("{}", "subtle", JsonValueKind.True)]
    [InlineData("""{"display":{"artTint":true}}""", "subtle", JsonValueKind.True)]
    [InlineData("""{"display":{"artTint":false}}""", "off", JsonValueKind.False)]
    [InlineData("""{"display":{"artTint":"subtle"}}""", "subtle", JsonValueKind.True)]
    [InlineData("""{"display":{"artTint":"off"}}""", "off", JsonValueKind.False)]
    [InlineData("""{"display":{"artTint":"vivid"}}""", "vivid", JsonValueKind.String)]
    [InlineData("""{"display":{"artTint":" Immersive "}}""", "immersive", JsonValueKind.String)]
    [InlineData("""{"display":{"artTint":"bogus"}}""", "subtle", JsonValueKind.True)]
    [InlineData("""{"display":{"artTint":null}}""", "subtle", JsonValueKind.True)]
    [InlineData("""{"display":{"artTint":3}}""", "subtle", JsonValueKind.True)]
    public void DisplayArtTintReadsTheOldSwitchAndKeepsItsWireType(string inputJson, string expectedNormalized, JsonValueKind expectedWrittenKind)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-tint-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(inputJson));
            Assert.Equal(expectedNormalized, store.Get().Display.ArtTint);

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var prop = doc.RootElement.GetProperty("display").GetProperty("artTint");
            Assert.Equal(expectedWrittenKind, prop.ValueKind);
            if (expectedWrittenKind == JsonValueKind.String) Assert.Equal(expectedNormalized, prop.GetString());
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }
}

public class ControlsSideConfigTests
{
    [Theory]
    [InlineData("{}", "none")]
    [InlineData("""{"display":{"controlsSide":"left"}}""", "left")]
    [InlineData("""{"display":{"controlsTop":true,"controlsSide":"right"}}""", "right")]
    [InlineData("""{"display":{"controlsSide":"top"}}""", "none")]
    [InlineData("""{"display":{"controlsSide":null}}""", "none")]
    [InlineData("""{"display":{"controlsSide":0}}""", "none")]
    [InlineData("""{"display":{"controlsSide":true}}""", "none")]
    [InlineData("""{"display":{"controlsSide":{"side":"left"}}}""", "none")]
    [InlineData("""{"display":{"controlsSide":["left"]}}""", "none")]
    [InlineData("""{"display":{"controlsTop":true,"controlsSide":0}}""", "none")]
    public void ASideThePanelDoesNotKnowIsSavedAsNone(string inputJson, string side)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-controls-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(inputJson));
            Assert.Equal(side, store.Get().Display.ControlsSide);
            // a value the panel does not know must not stop the rest of the file from loading
            Assert.Equal(inputJson.Contains("\"controlsTop\":true"), store.Get().Display.ControlsTop);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class PixelShiftDistanceConfigTests
{
    [Theory]
    [InlineData("{}", 2)]
    [InlineData("""{"display":{"pixelShiftDistance":2}}""", 2)]
    [InlineData("""{"display":{"pixelShiftDistance":4}}""", 4)]
    [InlineData("""{"display":{"pixelShiftDistance":8}}""", 8)]
    [InlineData("""{"display":{"pixelShiftDistance":9,"pixelShift":true}}""", 2)]
    [InlineData("""{"display":{"pixelShiftDistance":4.5,"pixelShift":true}}""", 2)]
    [InlineData("""{"display":{"pixelShiftDistance":"8","pixelShift":true}}""", 2)]
    [InlineData("""{"display":{"pixelShiftDistance":{"pixels":8},"pixelShift":true}}""", 2)]
    [InlineData("""{"display":{"pixelShiftDistance":[8],"pixelShift":true}}""", 2)]
    [InlineData("""{"display":{"pixelShiftDistance":null,"pixelShift":true}}""", 2)]
    public void OnlySupportedDistancesAreSaved(string inputJson, int distance)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-pixel-shift-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(inputJson));
            var display = new ConfigStore(path).Get().Display;
            Assert.Equal(distance, display.PixelShiftDistance);
            Assert.Equal(inputJson.Contains("\"pixelShift\":true"), display.PixelShift);
            Assert.Equal(distance, display.ForPhone(true, new PhoneConfig { PixelShift = true }).PixelShiftDistance);
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(inputJson));
            var streamedDisplay = JsonSerializer.Deserialize<AgentConfig>(stream, ConfigStore.ReadOpts)!.Display;
            Assert.Equal(distance, streamedDisplay.PixelShiftDistance);
            Assert.Equal(display.PixelShift, streamedDisplay.PixelShift);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class PageBarConfigTests
{
    [Theory]
    [InlineData("{}", "dots", "bottom")]
    [InlineData("""{"display":{"pageBar":"bar","pageBarSide":"left"}}""", "bar", "left")]
    [InlineData("""{"display":{"pageBar":"auto","pageBarSide":"right"}}""", "auto", "right")]
    [InlineData("""{"display":{"pageBar":"hidden"}}""", "hidden", "bottom")]
    [InlineData("""{"display":{"pageBar":"sideways","pageBarSide":"top"}}""", "dots", "bottom")]
    [InlineData("""{"display":{"pageBar":null,"pageBarSide":null}}""", "dots", "bottom")]
    public void APageBarSettingThePanelDoesNotKnowIsSavedAsTheDefault(string inputJson, string bar, string side)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-pagebar-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(inputJson));
            Assert.Equal((bar, side), (store.Get().Display.PageBar, store.Get().Display.PageBarSide));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }
}

public class PageAnimationConfigTests
{
    [Theory]
    [InlineData("{}", "slide")]
    [InlineData("""{"display":{"pageAnimation":"fade"}}""", "fade")]
    [InlineData("""{"display":{"pageAnimation":"zoom"}}""", "zoom")]
    [InlineData("""{"display":{"pageAnimation":"slide"}}""", "slide")]
    [InlineData("""{"display":{"pageAnimation":"spin"}}""", "slide")]
    [InlineData("""{"display":{"pageAnimation":null}}""", "slide")]
    [InlineData("""{"display":{"pageAnimation":3}}""", "slide")]
    public void APageAnimationThePanelDoesNotKnowIsSavedAsTheDefault(string inputJson, string animation)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-pageanimation-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(inputJson));
            Assert.Equal(animation, store.Get().Display.PageAnimation);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }
}

public class PageSwipeConfigTests
{
    [Theory]
    [InlineData("{}", "normal")]
    [InlineData("""{"display":{"pageSwipe":"off"}}""", "off")]
    [InlineData("""{"display":{"pageSwipe":"short"}}""", "short")]
    [InlineData("""{"display":{"pageSwipe":"normal"}}""", "normal")]
    [InlineData("""{"display":{"pageSwipe":"long"}}""", "long")]
    [InlineData("""{"display":{"pageSwipe":"far"}}""", "normal")]
    [InlineData("""{"display":{"pageSwipe":null}}""", "normal")]
    [InlineData("""{"display":{"pageSwipe":2}}""", "normal")]
    public void APageSwipeThePanelDoesNotKnowIsSavedAsNormal(string inputJson, string swipe)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-pageswipe-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(inputJson));
            Assert.Equal(swipe, store.Get().Display.PageSwipe);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }
}

public class DisplayThemeConfigTests
{
    private static DisplayConfig SavedDisplay(string input)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-display-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(input));
            return store.Get().Display;
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Theory]
    [InlineData("""{"display":{"theme":"white"}}""", "white")]
    [InlineData("""{"display":{"theme":"graphite"}}""", "graphite")]
    [InlineData("""{"display":{"theme":"instrument"}}""", "instrument")]
    [InlineData("""{"display":{"theme":"terminal"}}""", "terminal")]
    [InlineData("""{"display":{"theme":"neumorphism"}}""", "neumorphism")]
    [InlineData("""{"display":{"theme":"depth"}}""", "depth")]
    [InlineData("""{"display":{"theme":"umber"}}""", "umber")]
    [InlineData("""{"display":{"theme":"slate"}}""", "slate")]
    [InlineData("""{"display":{"theme":"paper"}}""", "paper")]
    [InlineData("""{"display":{"theme":"system"}}""", "system")]
    [InlineData("""{"display":{"theme":"unknown"}}""", "default")]
    public void NormalizesThemeOnSave(string input, string expected) =>
        Assert.Equal(expected, SavedDisplay(input).Theme);

    [Theory]
    [InlineData("""{"display":{"fontStyle":"rounded"}}""", "rounded")]
    [InlineData("""{"display":{"fontStyle":"serif"}}""", "serif")]
    [InlineData("""{"display":{"fontStyle":"mono"}}""", "mono")]
    [InlineData("""{"display":{"fontStyle":"system"}}""", "system")]
    [InlineData("""{"display":{"fontStyle":"Comic Sans"}}""", "system")]
    [InlineData("""{"display":{"fontStyle":"sans-serif-rounded"}}""", "system")]
    [InlineData("""{"display":{"fontStyle":null}}""", "system")]
    [InlineData("""{"display":{"fontStyle":2}}""", "system")]
    [InlineData("{}", "system")]
    public void NormalizesFontStyleOnSave(string input, string expected) =>
        Assert.Equal(expected, SavedDisplay(input).FontStyle);

    [Theory]
    [InlineData("""{"display":{"eInk":true}}""", true)]
    [InlineData("""{"display":{"eInk":false}}""", false)]
    [InlineData("""{"display":{"eInk":"true"}}""", false)]
    [InlineData("""{"display":{"eInk":1}}""", false)]
    [InlineData("""{"display":{"eInk":null}}""", false)]
    [InlineData("{}", false)]
    public void EInkRequiresAnExplicitBooleanTrue(string input, bool expected) =>
        Assert.Equal(expected, SavedDisplay(input).EInk);

    [Theory]
    [InlineData("""{"display":{"eInk":true,"eInkContrast":true}}""", true)]
    [InlineData("""{"display":{"eInk":true,"eInkContrast":false}}""", false)]
    [InlineData("""{"display":{"eInk":true,"eInkContrast":"true"}}""", false)]
    [InlineData("""{"display":{"eInk":true,"eInkContrast":null}}""", false)]
    [InlineData("""{"display":{"eInk":true}}""", false)]
    [InlineData("{}", false)]
    public void EInkContrastRequiresAnExplicitBooleanTrue(string input, bool expected) =>
        Assert.Equal(expected, SavedDisplay(input).EInkContrast);
}

/// <summary>The shared "Tracked AI services" list (#351) that widgets without their own Providers list follow.</summary>
public class SharedProvidersConfigTests
{
    /// <summary>Saves <paramref name="json"/> through a fresh store and returns what it keeps.</summary>
    private static AgentConfig SavedConfig(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-providers-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{}");
            var store = new ConfigStore(path);
            Assert.Null(store.Save(json));
            return store.Get();
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Theory]
    [InlineData("""["claude","bogus","grok"]""", new[] { "claude", "grok" })] // unknown ids are dropped
    [InlineData("""["opencode","ollama"]""", new[] { "opencode", "ollama" })] // OpenCode through CodexBar (#1295)
    [InlineData("""["kilo"]""", new[] { "kilo" })] // Kilo through CodexBar (#1964)
    [InlineData("""["codex","codex","claude","codex"]""", new[] { "codex", "claude" })] // duplicates are removed
    [InlineData("null", new string[0])] // null becomes an empty list
    [InlineData("[]", new string[0])] // an empty list stays empty
    [InlineData("""["Claude","GROK"]""", new string[0])] // ids are matched exactly, as the checkboxes save them
    public void SharedListIsNormalized(string providers, string[] expected)
    {
        var cfg = SavedConfig($$$"""{"codexBar":{"providers":{{{providers}}}}}""");
        Assert.Equal(expected, cfg.CodexBar.Providers);
    }

    [Theory]
    // a widget without its own list follows the shared one
    [InlineData("""{"type":"clock","options":{"status":true}}""", """["claude"]""", false)]
    [InlineData("""{"type":"clock","options":{"status":true}}""", """["claude","grok"]""", true)]
    [InlineData("""{"type":"quotas","options":{}}""", """["claude"]""", false)]
    [InlineData("""{"type":"quotas","options":{}}""", """["grok"]""", true)]
    // its own list wins
    [InlineData("""{"type":"clock","options":{"status":true,"providers":["grok"]}}""", """["claude"]""", true)]
    [InlineData("""{"type":"quotas","options":{"providers":["claude"]}}""", """["grok"]""", false)]
    // a Smart Stack card follows the same way
    [InlineData("""{"type":"stack","options":{"widgets":[{"type":"quotas","enabled":true}]}}""", """["claude"]""", false)]
    [InlineData("""{"type":"stack","options":{"widgets":[{"type":"quotas","enabled":true}]}}""", """["grok"]""", true)]
    public void WidgetWithoutProvidersFollowsSharedListForGrok(string widget, string shared, bool grok)
    {
        var c = SavedConfig($$"""{"codexBar":{"providers":{{shared}}},"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{{widget.Insert(1, "\"id\":\"w\",\"x\":0,\"y\":0,\"w\":6,\"h\":4,")}}]}]}""");
        Assert.Equal(grok, c.ShowGrokQuota());
    }

    [Theory]
    // a widget without its own list follows the shared one
    [InlineData("""{"type":"clock","options":{"status":true}}""", """["claude"]""", false)]
    [InlineData("""{"type":"clock","options":{"status":true}}""", """["claude","antigravity"]""", true)]
    [InlineData("""{"type":"clock","options":{"status":false}}""", """["antigravity"]""", false)]
    [InlineData("""{"type":"quotas","options":{}}""", """["claude"]""", false)]
    [InlineData("""{"type":"quotas","options":{}}""", """["antigravity"]""", true)]
    [InlineData("""{"type":"codexbar","options":{}}""", """["antigravity"]""", true)]
    [InlineData("""{"type":"quotaring","options":{"provider":"antigravity"}}""", """["claude"]""", true)]
    [InlineData("""{"type":"quotaring","options":{"provider":"claude"}}""", """["antigravity"]""", false)]
    // its own list wins
    [InlineData("""{"type":"clock","options":{"status":true,"providers":["antigravity"]}}""", """["claude"]""", true)]
    [InlineData("""{"type":"quotas","options":{"providers":["claude"]}}""", """["antigravity"]""", false)]
    // a Smart Stack card follows the same way; disabled children do not enable polling
    [InlineData("""{"type":"stack","options":{"widgets":[{"type":"quotas","enabled":true}]}}""", """["claude"]""", false)]
    [InlineData("""{"type":"stack","options":{"widgets":[{"type":"quotas","enabled":true}]}}""", """["antigravity"]""", true)]
    [InlineData("""{"type":"stack","options":{"widgets":[{"type":"quotas","enabled":false}]}}""", """["antigravity"]""", false)]
    public void WidgetWithoutProvidersFollowsSharedListForAntigravity(string widget, string shared, bool antigravity)
    {
        var c = SavedConfig($$"""{"codexBar":{"providers":{{shared}}},"pages":[{"id":"p","title":"P","enabled":true,"widgets":[{{widget.Insert(1, "\"id\":\"w\",\"x\":0,\"y\":0,\"w\":6,\"h\":4,")}}]}]}""");
        Assert.Equal(antigravity, c.ShowAntigravityQuota());
    }

    [Fact]
    public void DisabledPageDoesNotEnableAntigravityQuotaPolling()
    {
        var c = SavedConfig("""{"codexBar":{"providers":["antigravity"]},"pages":[{"id":"p1","title":"P1","enabled":true,"widgets":[]},{"id":"p2","title":"P2","enabled":false,"widgets":[{"id":"w","type":"quotas","x":0,"y":0,"w":6,"h":4,"options":{}}]}]}""");
        Assert.False(c.ShowAntigravityQuota());
    }

    [Theory]
    [InlineData("ai")]
    [InlineData("codexbar")]
    public void TemplatePagesFollowTheSharedList(string template)
    {
        // a page made from a template keeps no Providers list, so its quotas widget follows the shared one
        var c = SavedConfig($$"""{"codexBar":{"providers":["claude"]},"pages":[{"template":"{{template}}"}]}""");
        var quotas = Assert.Single(c.Pages[0].Widgets!, w => w.Type == "quotas");
        Assert.Null(quotas.Opt("providers"));
        Assert.False(c.ShowGrokQuota());
        Assert.False(c.ShowAntigravityQuota());
    }
}

/// <summary>Which adb devices the agent sets up and updates (#1213): USB phones as before, network devices only by an exact pick.</summary>
public sealed class DeviceChoiceTests
{
    private static AgentConfig With(string? serial, params string[] ignored) => new() { DeviceSerial = serial, IgnoredDeviceSerials = ignored };

    [Theory]
    [InlineData("192.168.1.20:41000", true)]
    [InlineData("[fd00::7]:5555", true)]
    [InlineData("vsock:3:5555", true)]
    [InlineData("adb-R58M12345-AbCdEf._adb-tls-connect._tcp", true)]
    [InlineData("adb-R58M12345-AbCdEf._adb._tcp", true)]
    [InlineData("R58M12345XY", false)]
    [InlineData("0123456789ABCDEF", false)]
    [InlineData("emulator-5554", false)]
    public void NetworkSerialsAreTold(string serial, bool network) => Assert.Equal(network, AgentConfig.IsNetworkSerial(serial));

    [Theory]
    [InlineData("192.168.1.20:41000")]
    [InlineData("adb-R58M12345-AbCdEf._adb-tls-connect._tcp")]
    public void ANetworkDeviceIsUsedOnlyWhenPhoneToUseNamesExactlyIt(string network)
    {
        Assert.False(With(null).UsesUsbDevice(network));
        Assert.False(With("").UsesUsbDevice(network));
        Assert.False(With("R58M12345XY").UsesUsbDevice(network));
        Assert.False(With(null, "R58M12345XY").UsesUsbDevice(network)); // the same phone, ignored under its USB serial
        Assert.False(With(network.Replace("41000", "41001").Replace("AbCdEf", "ZzZzZz")).UsesUsbDevice(network)); // a new port or name
        Assert.False(With(network + " ").UsesUsbDevice(network));
        Assert.True(With(network).UsesUsbDevice(network));
        Assert.False(With(network, network).UsesUsbDevice(network)); // ignored wins
    }

    [Fact]
    public void UsbPhonesAreUsedAsBefore()
    {
        Assert.True(With(null).UsesUsbDevice("R58M12345XY"));
        Assert.True(With("").UsesUsbDevice("R58M12345XY"));
        Assert.True(With("R58M12345XY").UsesUsbDevice("R58M12345XY"));
        Assert.False(With("OTHER").UsesUsbDevice("R58M12345XY"));
        Assert.False(With(null, "R58M12345XY").UsesUsbDevice("R58M12345XY"));
        Assert.False(With("192.168.1.20:41000").UsesUsbDevice("R58M12345XY"));
    }
}
