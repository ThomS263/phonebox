using System.Net;
using System.Text.Json;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>SteelSeries GG's local API with the answers recorded in #1521. No test asks a real GG.</summary>
public sealed class SteelSeriesBatteryTests : IDisposable
{
    private const string Core = """{"address":"127.0.0.1:6326","encryptedAddress":"127.0.0.1:6327","ggEncryptedAddress":"127.0.0.1:6328"}""";
    private const string Devices = """
        {"devices":[
          {"name":"aerox_3_wireless","full_name":"Aerox 3 Wireless","connected":1,"deviceTypeName":"Mouse","genericDevicePropertiesStatus":["wirelessConnection","batteryLevels"]},
          {"name":"apex_pro","full_name":"Apex Pro","connected":1,"deviceTypeName":"Keyboard","genericDevicePropertiesStatus":[]}
        ]}
        """;
    private const string Loadout = """{"activeLoadout":{"id":"a b&c","name":"private","configs":[],"bindings":[]}}""";
    private const string Battery = """{"loadoutConfiguration":{"statuses":{"batteryLevels":{"type":"single_battery","statusKnown":true,"percent":85,"charging":false}}}}""";

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("pb-steelseries-");
    private readonly Gg _gg = new();
    private string CoreProps => Path.Combine(_dir.FullName, "coreProps.json");

    public void Dispose() => _dir.Delete(true);

    /// <summary>Answers by path; a path that is not listed gives 404.</summary>
    private sealed class Gg : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        public readonly Dictionary<string, Func<HttpResponseMessage>> Answers = new()
        {
            ["/devices"] = () => Json(Devices),
            ["/v1/loadouts/active"] = () => Json(Loadout),
            ["/v2/device/config/loadout"] = () => Json(Battery),
        };

        public static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.Method + " " + request.RequestUri!.AbsoluteUri);
            return Task.FromResult(Answers.TryGetValue(request.RequestUri.AbsolutePath, out var answer) ? answer() : new(HttpStatusCode.NotFound));
        }
    }

    private Task<List<DeviceBattery>> Read(Func<bool>? enabled = null) =>
        BatteryMonitor.ReadSteelSeries(CoreProps, BatteryMonitor.NewSteelSeriesClient(_gg), enabled ?? (() => true), CancellationToken.None);

    [Fact]
    public async Task ReadsTheConnectedDevicesThatHaveABattery()
    {
        File.WriteAllText(CoreProps, Core);
        var mouse = Assert.Single(await Read());
        Assert.Equal(("Aerox 3 Wireless", 85, "mouse", (bool?)false, "steelseries:aerox_3_wireless"),
            (mouse.Name, mouse.Level, mouse.Kind, mouse.Charging, mouse.SourceKey));
        Assert.Equal([
            "GET https://127.0.0.1:6327/devices",
            "GET https://127.0.0.1:6328/v1/loadouts/active",
            "GET https://127.0.0.1:6327/v2/device/config/loadout?device=aerox_3_wireless&loadoutId=a%20b%26c",
        ], _gg.Asked);
    }

    [Theory]
    [InlineData("{}", false)]
    [InlineData("{\"batteries\":{\"steelSeries\":true}}", true)]
    [InlineData("{\"batteries\":{\"steelSeries\":\"yes\"}}", false)]
    public void OffUnlessTurnedOn(string json, bool expected) =>
        Assert.Equal(expected, JsonSerializer.Deserialize<AgentConfig>(json, ConfigStore.ReadOpts)!.Batteries.SteelSeries);

    [Fact]
    public async Task AsksNothingWithoutGgOrWhileOff()
    {
        Assert.Empty(await Read());
        File.WriteAllText(CoreProps, Core);
        Assert.Empty(await Read(() => false));
        Assert.Empty(_gg.Asked);
    }

    [Fact]
    public async Task TurnedOffWhileReadingStopsAndShowsNothing()
    {
        File.WriteAllText(CoreProps, Core);
        Assert.Empty(await Read(() => _gg.Asked.Count < 2));
        Assert.Equal(2, _gg.Asked.Count);
    }

    [Fact]
    public async Task OneDeviceWithoutAnAnswerDoesNotHideTheOthers()
    {
        File.WriteAllText(CoreProps, Core);
        _gg.Answers["/devices"] = () => Gg.Json(Devices.Replace("\"genericDevicePropertiesStatus\":[]", "\"genericDevicePropertiesStatus\":[\"batteryLevels\"]"));
        _gg.Answers["/v2/device/config/loadout"] = () => _gg.Asked[^1].Contains("aerox") ? new(HttpStatusCode.InternalServerError) : Gg.Json(Battery);
        var keyboard = Assert.Single(await Read());
        Assert.Equal(("Apex Pro", "keyboard"), (keyboard.Name, keyboard.Kind));
    }

    [Fact]
    public async Task NoDeviceWithABatteryNeedsNoMoreRequests()
    {
        File.WriteAllText(CoreProps, Core);
        _gg.Answers["/devices"] = () => Gg.Json("""{"devices":[]}""");
        Assert.Empty(await Read());
        Assert.Single(_gg.Asked);
    }

    [Theory]
    [InlineData("192.168.1.5:6327")]
    [InlineData("example.com:6327")]
    [InlineData("localhost:6327")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:6327/x")]
    [InlineData("127.0.0.1:6327@example.com")]
    [InlineData("")]
    public async Task OnlyALoopbackAddressWithAPortIsAsked(string address)
    {
        File.WriteAllText(CoreProps, Core.Replace("127.0.0.1:6327", address));
        Assert.Empty(await Read());
        File.WriteAllText(CoreProps, Core.Replace("127.0.0.1:6328", address));
        Assert.Empty(await Read());
        Assert.Empty(_gg.Asked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"encryptedAddress":5,"ggEncryptedAddress":null}""")]
    public void AnUnreadableCorePropsGivesNoPorts(string json) => Assert.Null(BatteryMonitor.ParseSteelSeriesPorts(json));

    [Theory]
    [InlineData("""{"devices":5}""")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"devices":[5,null,{"name":"x"},{"name":"x","connected":0,"genericDevicePropertiesStatus":["batteryLevels"]}]}""")]
    [InlineData("""{"devices":[{"name":"x&loadoutId=1","connected":1,"genericDevicePropertiesStatus":["batteryLevels"]}]}""")]
    [InlineData("""{"devices":[{"name":"x","connected":1,"genericDevicePropertiesStatus":"batteryLevels"}]}""")]
    public void OtherDevicesAreLeftOut(string json) => Assert.Empty(BatteryMonitor.ParseSteelSeriesDevices(JsonDocument.Parse(json).RootElement));

    [Fact]
    public void ABareListOfDevicesIsTakenAsWell()
    {
        var list = JsonDocument.Parse(Devices).RootElement.GetProperty("devices");
        Assert.Equal("aerox_3_wireless", Assert.Single(BatteryMonitor.ParseSteelSeriesDevices(list)).Name);
    }

    [Theory]
    [InlineData("Headset", "Something", "headphones")]
    [InlineData("Other", "Arctis Nova 7", "headphones")]
    [InlineData(null, "Unknown thing", "other")]
    public void TheKindComesFromTheTypeAndThenFromTheName(string? type, string name, string expected)
    {
        var json = JsonSerializer.Serialize(new { devices = new[] { new { name = "x", full_name = name, connected = true, deviceTypeName = type, genericDevicePropertiesStatus = new[] { "batteryLevels" } } } });
        Assert.Equal(expected, Assert.Single(BatteryMonitor.ParseSteelSeriesDevices(JsonDocument.Parse(json).RootElement)).Kind);
    }

    [Theory]
    [InlineData("""{"statusKnown":true,"percent":0,"charging":true}""", 0, true)]
    [InlineData("""{"statusKnown":true,"percent":100}""", 100, null)]
    [InlineData("""{"statusKnown":false,"percent":85,"charging":false}""", null, null)]
    [InlineData("""{"percent":85}""", null, null)]
    [InlineData("""{"statusKnown":true,"percent":101}""", null, null)]
    [InlineData("""{"statusKnown":true,"percent":"85"}""", null, null)]
    [InlineData("null", null, null)]
    public void OnlyAKnownLevelIsShown(string battery, int? level, bool? charging)
    {
        var read = BatteryMonitor.ParseSteelSeriesBattery(JsonDocument.Parse("{\"loadoutConfiguration\":{\"statuses\":{\"batteryLevels\":" + battery + "}}}").RootElement);
        Assert.Equal((level, charging), (read?.Level, read?.Charging));
    }

    [Theory]
    [InlineData("""{"activeLoadout":{"id":7}}""", "7")]
    [InlineData("""{"activeLoadout":{"id":""}}""", null)]
    [InlineData("""{"activeLoadout":null}""", null)]
    [InlineData("[]", null)]
    public void TheLoadoutIsNamedByItsId(string json, string? id) => Assert.Equal(id, BatteryMonitor.ParseSteelSeriesLoadout(JsonDocument.Parse(json).RootElement));
}
