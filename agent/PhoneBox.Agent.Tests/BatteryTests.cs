using PhoneBox.Agent;
using Xunit;

public class BatteryTests
{
    [Fact]
    public void ActiveBatteryRefreshBalancesResponsivenessAndReceiverWakeups()
        => Assert.InRange(BatteryMonitor.ActiveRefreshIntervalMs, 15_000, 20_000);

    [Fact]
    public void MacBatteriesStayAtOnceAMinuteBecauseSystemProfilerIsSlow()
    {
        Assert.Equal(60_000, BatteryMonitor.RefreshIntervalMs(macOS: true));
        Assert.Equal(BatteryMonitor.ActiveRefreshIntervalMs, BatteryMonitor.RefreshIntervalMs(macOS: false));
    }

    // `upower -i` on Ubuntu names a G502 on a Logitech receiver battery_hidpp_battery_0 and calls it a mouse: the
    // path says "battery", the type line says what it is.
    [Fact]
    public void AReceiverMouseIsAMouseAndNotThisLaptop()
    {
        var device = BatteryMonitor.LinuxDevice("/org/freedesktop/UPower/devices/battery_hidpp_battery_0", """
              native-path:          hidpp_battery_0
              model:                G502 LIGHTSPEED Wireless Gaming Mouse
              power supply:         no
              updated:              Sun 29 Nov 2026 09:56:04 PM HKT (22 seconds ago)
              has history:          yes
              has statistics:       yes
              mouse
                present:             yes
                rechargeable:        yes
                state:               discharging
                percentage:          88%
            """);

        Assert.Equal(new DeviceBattery("G502 LIGHTSPEED Wireless Gaming Mouse", 88, "mouse", false), device);
    }

    [Fact]
    public void TheComputersOwnBatteryIsThisLaptop()
    {
        var device = BatteryMonitor.LinuxDevice("/org/freedesktop/UPower/devices/battery_BAT0", """
              native-path:          BAT0
              model:                01AV406
              power supply:         yes
              has history:          yes
              has statistics:       yes
              battery
                present:             yes
                rechargeable:        yes
                state:               charging
                percentage:          57%
            """);

        Assert.Equal(new DeviceBattery("This laptop", 57, "laptop", true), device);
    }

    [Theory]
    [InlineData("mouse", "mouse")]
    [InlineData("keyboard", "keyboard")]
    [InlineData("touchpad", "mouse")]
    [InlineData("headset", "headphones")]
    [InlineData("headphones", "headphones")]
    [InlineData("gaming-input", "controller")]
    [InlineData("pen", "pen")]
    [InlineData("tablet", "pen")]
    [InlineData("phone", "phone")]
    [InlineData("battery", "laptop")]
    [InlineData("computer", "other")] // a paired computer, not this machine's own battery
    [InlineData("ups", "other")]
    [InlineData("monitor", "other")] // a kind with no icon of its own is still never the laptop
    [InlineData("remote-control", "other")]
    [InlineData("unknown", null)] // UPower does not know: the device's name decides, not its path
    public void UpowerTypeLinesBecomeTheWidgetsKinds(string type, string? expected)
        => Assert.Equal(expected, BatteryMonitor.UpowerKind(type));

    [Fact]
    public void TheTypeLineIsTheUnindentedLineThatIsShownAfterTheProperties()
    {
        Assert.Equal("mouse", BatteryMonitor.UpowerType("  native-path:          hidpp_battery_0\n  has statistics:       yes\n  mouse\n    present:             yes\n"));
        Assert.Null(BatteryMonitor.UpowerType("  native-path:          BAT0\n  model:                01AV406\n"));
    }

    [Fact]
    public void AnUnknownTypeFallsBackToTheNameAndNotToThePath()
    {
        var device = BatteryMonitor.LinuxDevice("/org/freedesktop/UPower/devices/battery_hidpp_battery_0", """
              native-path:          hidpp_battery_0
              model:                G502 LIGHTSPEED Wireless Gaming Mouse
              has statistics:       yes
              unknown
                present:             yes
                percentage:          88%
            """);

        Assert.Equal(new DeviceBattery("G502 LIGHTSPEED Wireless Gaming Mouse", 88, "mouse", null), device);
    }

    // UPower calls a peripheral's battery "battery" too: only the one it also supplies power to is this laptop's own.
    [Fact]
    public void ABatteryThatSuppliesNoPowerIsAPeripheralAndKeepsItsName()
    {
        var device = BatteryMonitor.LinuxDevice("/org/freedesktop/UPower/devices/battery_hidpp_battery_0", """
              native-path:          hidpp_battery_0
              model:                G502 LIGHTSPEED Wireless Gaming Mouse
              power supply:         no
              has statistics:       yes
              battery
                present:             yes
                percentage:          88%
            """);

        Assert.Equal(new DeviceBattery("G502 LIGHTSPEED Wireless Gaming Mouse", 88, "mouse", null), device);

        // and without a name the icon is a plain battery, still not the laptop's
        Assert.Equal(new DeviceBattery("battery_hidpp_battery_0", 88, "other", null), BatteryMonitor.LinuxDevice(
            "/org/freedesktop/UPower/devices/battery_hidpp_battery_0",
            "  power supply:         no\n  battery\n    present:             yes\n    percentage:          88%\n"));
    }

    [Fact]
    public void ATypeWithNoIconOfItsOwnStillLetsTheNameTell()
    {
        DeviceBattery? Device(string model) => BatteryMonitor.LinuxDevice("/org/freedesktop/UPower/devices/bluetooth_generic_hid", $"""
              native-path:          hid-00:11:22:33:44:55
              model:                {model}
              has statistics:       yes
              bluetooth-generic
                present:             yes
                percentage:          64%
            """);

        Assert.Equal(new DeviceBattery("MX Keys", 64, "keyboard", null), Device("MX Keys"));
        Assert.Equal(new DeviceBattery("Office Gadget", 64, "other", null), Device("Office Gadget"));
    }

    // The path prefix is what went wrong, so it must stay trapped behind a UPower that prints no type line: an
    // "unknown" type line still reads the model name.
    [Fact]
    public void WithoutATypeLineThePathStillTellsAKeyboardFromTheLaptop()
    {
        Assert.Equal(new DeviceBattery("This laptop", 57, "laptop", null), BatteryMonitor.LinuxDevice(
            "/org/freedesktop/UPower/devices/battery_BAT0", "  model:                01AV406\n  percentage:          57%\n"));
        Assert.Equal(new DeviceBattery("MX Keys", 64, "keyboard", null), BatteryMonitor.LinuxDevice(
            "/org/freedesktop/UPower/devices/keyboard_hidpp_battery_1", "  model:                MX Keys\n  percentage:          64%\n"));
    }

    [Fact]
    public void ALinuxDeviceWithNoPresentLevelIsLeftOut()
    {
        const string absent = """
              native-path:          hidpp_battery_0
              model:                M720 Triathlon
              mouse
                present:             no
                percentage:          55%
            """;
        Assert.Null(BatteryMonitor.LinuxDevice("/org/freedesktop/UPower/devices/mouse_hidpp_battery_0", absent));
        Assert.Null(BatteryMonitor.LinuxDevice("/org/freedesktop/UPower/devices/mouse_hidpp_battery_0", "  mouse\n    present:             yes\n"));
    }

    // #1803: UPower knows only "normal" for this mouse and prints a percentage it tells everyone to ignore. The kernel's
    // hid-logitech-hidpp names its battery hidpp_battery_N and keeps the Bluetooth address as its serial number.
    [Fact]
    public void ABluetoothMouseWithACoarseLevelTakesThePercentageOfBluez()
    {
        const string path = "/org/freedesktop/UPower/devices/battery_hidpp_battery_0";
        const string info = """
              native-path:          hidpp_battery_0
              vendor:               Logitech
              model:                MX Master 2S
              serial:               00:11:22:aa:bb:cc
              power supply:         no
              mouse
                present:             yes
                state:               discharging
                battery-level:       normal
                percentage:          55% (should be ignored)
            """;
        Assert.Null(BatteryMonitor.LinuxDevice(path, info)); // 55 % is never shown
        Assert.Equal("00:11:22:AA:BB:CC", BatteryMonitor.CoarseBluetoothAddress(info));
        var level = BatteryMonitor.BluezBatteryLevel("Device 00:11:22:AA:BB:CC (public)\n\tConnected: yes\n\tBattery Percentage: 0x32 (50)\n");
        Assert.Equal(new DeviceBattery("MX Master 2S", 50, "mouse", false), BatteryMonitor.LinuxDevice(path, info, level));
    }

    [Theory]
    [InlineData("  serial: 00:11:22:aa:bb:cc\n  percentage: 55%\n", null)] // a real percentage needs no second source
    [InlineData("  native-path: hidpp_battery_0\n  serial: 4069-55-6c-7d-8e\n  percentage: 55% (should be ignored)\n", null)] // on a receiver
    [InlineData("  native-path: hid-00:11:22:aa:bb:cc-battery\n  percentage: 55% (should be ignored)\n", "00:11:22:AA:BB:CC")]
    [InlineData("  native-path: /org/bluez/hci0/dev_00_11_22_AA_BB_CC\n  percentage: 55% (should be ignored)\n", "00:11:22:AA:BB:CC")]
    public void OnlyABluetoothDeviceWithACoarseLevelIsLookedUpInBluez(string info, string? expected)
        => Assert.Equal(expected, BatteryMonitor.CoarseBluetoothAddress(info));

    [Fact]
    public void GaugeIdentitySurvivesRenamingAndTheSwitchBetweenUpowerAndBluez()
    {
        var mouse = new DeviceBattery("MX Master", 50, "mouse", false);
        var one = BatteryMonitor.IdentifyUpower(mouse, "mouse_0", "native-path: /org/bluez/hci0/dev_00_11_22_AA_BB_CC");
        var two = BatteryMonitor.IdentifyUpower(mouse, "mouse_1", "serial: 00:11:22:AA:BB:DD");
        var renamed = BatteryMonitor.IdentifyUpower(mouse with { Name = "Office", Level = 70 }, "mouse_2", "serial: 00:11:22:aa:bb:cc");
        Assert.NotNull(one.SourceKey);
        Assert.Equal(one.SourceKey, renamed.SourceKey);
        Assert.NotEqual(one.SourceKey, two.SourceKey);
        Assert.NotEqual(BatteryMonitor.IdentifyUpower(mouse, "a", "").SourceKey, BatteryMonitor.IdentifyUpower(mouse, "b", "").SourceKey);
    }

    [Fact]
    public void TwoMiceOfOneModelAreToldApartByTheirAddress()
    {
        var first = new DeviceBattery("MX Master 2S", 50, "mouse", false);
        var second = first with { Level = 80 };
        // UPower has a percentage for 01 after all, and lists 02 twice
        Assert.Equal([second], BatteryMonitor.WithoutExact([("00:00:00:00:00:01", first), ("00:00:00:00:00:02", second), ("00:00:00:00:00:02", second)],
            new HashSet<string> { "00:00:00:00:00:01" }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Device 00:11:22:AA:BB:CC not available")]
    [InlineData("\tBattery Percentage: 0xff (255)")]
    public void BluezWithoutAUsableLevelGivesNone(string? info) => Assert.Null(BatteryMonitor.BluezBatteryLevel(info));

    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(true, 0, false)]
    [InlineData(true, 1, true)]
    public void DisconnectedWindowsDevicesAreExcluded(bool hasProperty, byte value, bool expected)
        => Assert.Equal(expected, BatteryMonitor.IncludeWindowsBatteryDevice(hasProperty, [value]));

    [Fact]
    public void ClassicAudioBatteryNodesUseTheConnectionOfTheirOwnBluetoothDevice()
    {
        var devices = BatteryMonitor.WindowsBluetoothBatteries([
            new(@"BTHENUM\DEV_78C11D112233\A&BLUETOOTHDEVICE_78C11D112233", true),
            new(@"BTHENUM\{0000111E-0000-1000-8000-00805f9b34fb}\DEV&78c11d112233_C00000000", false, "Hands-Free AG", 92),
            new(@"BTHLE\DEV_78C11D112233\one", false, "Galaxy Buds4 Pro", 93),
            new(@"BTHLE\DEV_78C11D112234\two", false, "Disconnected Buds", 42),
            new(@"BTHLE\DEV_123456AABBCC\three", true, "M720 Triathlon", 100),
            new(@"BTHLE\DEV_123456AABBDD\four", null, "Unknown connection mouse", 80),
        ]);
        Assert.Equal([new("Galaxy Buds4 Pro", 93, "headphones", null),
            new("M720 Triathlon", 100, "mouse", null), new("Unknown connection mouse", 80, "mouse", null)], devices.Select(d => d with { SourceKey = null }));
    }

    [Fact]
    public void WindowsInstanceIdStopsAtTheFirstNulInTheReusedBuffer()
        => Assert.Equal(@"BTHLE\DEV_123456AABBCC", BatteryMonitor.WindowsInstanceId("BTHLE\\DEV_123456AABBCC\0LEFTOVER\0"));

    [Fact]
    public void ClassicServiceSuffixMatchesTheAddressAndDistinguishesIdenticalModels()
    {
        var devices = BatteryMonitor.WindowsBluetoothBatteries([
            new(@"BTHENUM\DEV_123456ABCDEF\parent", true),
            new(@"BTHENUM\service\branch&123456ABCDEF_C00000000", false, "Bose headphones", 85),
            new(@"BTHENUM\DEV_123456ABCDEC\parent", true),
            new(@"BTHENUM\service\branch&123456ABCDEC_C00000000", false, "Bose headphones", 75),
            new(@"BTHENUM\service\branch&123456ABCDED_C00000000", false, "Bose headphones", 40),
        ]);
        Assert.Equal(["Bose headphones (CDEF)", "Bose headphones (CDEC)"], devices.Select(d => d.Name));
        var alone = Assert.Single(BatteryMonitor.WindowsBluetoothBatteries([
            new(@"BTHLE\DEV_123456abcdec\other", true, "Bose headphones", 62),
        ]));
        Assert.NotNull(alone.SourceKey);
        Assert.NotEqual(devices[0].SourceKey, alone.SourceKey);
        Assert.Equal(devices[1].SourceKey, alone.SourceKey);
    }

    [Theory]
    [InlineData("WH-1000XM5", "headphones")]
    [InlineData("Galaxy Buds2 Pro", "headphones")]
    [InlineData("AirPods Pro", "headphones")]
    [InlineData("Razer BlackShark V2 Pro 2.4", "headphones")]
    [InlineData("Razer Barracuda X", "headphones")]
    [InlineData("MX Master 3S", "mouse")]
    [InlineData("Logitech Pebble M350", "mouse")]
    [InlineData("Razer Basilisk V3 Pro", "mouse")]
    [InlineData("Razer Viper V3 Pro", "mouse")]
    [InlineData("Razer Lancehead Wireless", "mouse")]
    [InlineData("MX Keys", "keyboard")]
    [InlineData("Slim Solar+", "keyboard")]
    [InlineData("Razer BlackWidow V4 Pro", "keyboard")]
    [InlineData("Xbox Wireless Controller", "controller")]
    [InlineData("DualSense Wireless Controller", "controller")]
    [InlineData("Some Speaker", "other")]
    public void KindFromName(string name, string kind) => Assert.Equal(kind, BatteryMonitor.KindOf(name));

    [Fact]
    public void BuildRazerReport_ConstructsValidBatteryAndChargingRequests()
    {
        var batteryReq = BatteryMonitor.BuildRazerReport(0x1F, BatteryMonitor.RazerCmdBattery);
        Assert.Equal(BatteryMonitor.RazerReportLength, batteryReq.Length);
        Assert.Equal(0x00, batteryReq[0]);
        Assert.Equal(BatteryMonitor.RazerStatusNew, batteryReq[1]);
        Assert.Equal(0x1F, batteryReq[2]);
        Assert.Equal(0x02, batteryReq[6]);
        Assert.Equal(BatteryMonitor.RazerClassPower, batteryReq[7]);
        Assert.Equal(BatteryMonitor.RazerCmdBattery, batteryReq[8]);
        // CRC is XOR of Razer frame bytes [2..87] (HID buffer indices [3..88]) = 0x02 ^ 0x07 ^ 0x80 = 0x85.
        Assert.Equal(0x85, batteryReq[89]);

        var chargingReq = BatteryMonitor.BuildRazerReport(0x3F, BatteryMonitor.RazerCmdCharging);
        Assert.Equal(BatteryMonitor.RazerReportLength, chargingReq.Length);
        Assert.Equal(0x3F, chargingReq[2]);
        Assert.Equal(0x02, chargingReq[6]);
        Assert.Equal(BatteryMonitor.RazerClassPower, chargingReq[7]);
        Assert.Equal(BatteryMonitor.RazerCmdCharging, chargingReq[8]);
        // CRC = 0x02 ^ 0x07 ^ 0x84 = 0x81.
        Assert.Equal(0x81, chargingReq[89]);
    }

    [Fact]
    public void ParseRazerBattery_And_Charging_FromCapturedDeviceResponses()
    {
        // Real 91-byte HidD_GetFeature responses captured from Razer Basilisk V3 Pro (PID 0x00AB, wireless).
        byte[] capturedBattery = Convert.FromHexString("00021F0000000207800039" + new string('0', 78 * 2) + "BC00");
        byte[] capturedCharging = Convert.FromHexString("00021F0000000207840000" + new string('0', 78 * 2) + "8100");

        Assert.Equal(22, BatteryMonitor.ParseRazerBattery(capturedBattery));
        Assert.False(BatteryMonitor.ParseRazerCharging(capturedCharging));

        // Real 91-byte battery response shape from an earlier wireless session (0x78 = 47%) and full-charge (0xFF = 100%).
        byte[] midBattery = Convert.FromHexString("00021F0000000207800078" + new string('0', 78 * 2) + "FD00");
        byte[] fullBatteryTx3F = Convert.FromHexString("00023F00000002078000FF" + new string('0', 78 * 2) + "7A00");
        byte[] activeCharging = Convert.FromHexString("00023F0000000207840001" + new string('0', 78 * 2) + "8000");

        Assert.Equal(47, BatteryMonitor.ParseRazerBattery(midBattery));
        Assert.Equal(100, BatteryMonitor.ParseRazerBattery(fullBatteryTx3F));
        Assert.True(BatteryMonitor.ParseRazerCharging(activeCharging));

        // Edge cases: sleeping/off (raw=0), busy (status=0x01), foreign command class (0x0F), short buffer.
        byte[] sleeping = Convert.FromHexString("00021F0000000207800000" + new string('0', 78 * 2) + "8500");
        byte[] busy = Convert.FromHexString("00011F0000000207800078" + new string('0', 78 * 2) + "FD00");
        byte[] foreign = Convert.FromHexString("00021F0000002C0F030000" + new string('0', 78 * 2) + "0000");

        Assert.Null(BatteryMonitor.ParseRazerBattery(sleeping));
        Assert.Null(BatteryMonitor.ParseRazerBattery(busy));
        Assert.Null(BatteryMonitor.ParseRazerBattery(foreign));
        Assert.Null(BatteryMonitor.ParseRazerCharging(foreign));
        Assert.Null(BatteryMonitor.ParseRazerBattery(new byte[16]));
        Assert.Null(BatteryMonitor.ParseRazerCharging(new byte[16]));
    }

    [Fact]
    public void RazerPaProtocol_BuildsFramesAndParsesCapturedHeadsetResponses()
    {
        var remoteOn = BatteryMonitor.BuildRazerPaRemoteFrame(true);
        Assert.Equal(BatteryMonitor.RazerPaReportLength, remoteOn.Length);
        Assert.Equal(BatteryMonitor.RazerPaReportId, remoteOn[0]);
        Assert.Equal((byte)'P', remoteOn[5]);
        Assert.Equal((byte)'A', remoteOn[6]);
        Assert.Equal(0xE1, remoteOn[10]);
        Assert.Equal(0x01, remoteOn[11]);

        var remoteOff = BatteryMonitor.BuildRazerPaRemoteFrame(false);
        Assert.Equal(0x00, remoteOff[11]);

        var query = BatteryMonitor.BuildRazerPaQueryFrame(BatteryMonitor.RazerPaCmdBattery);
        Assert.Equal(BatteryMonitor.RazerPaReportLength, query.Length);
        Assert.Equal(BatteryMonitor.RazerPaReportId, query[0]);
        Assert.Equal(BatteryMonitor.RazerPaCmdBattery, query[10]);

        // Real 64-byte PA replies captured from Razer BlackShark V2 Pro 2.4 (PID 0x0555, wireless).
        byte[] capturedPaBattery = Convert.FromHexString(
            "020E504908C8ED6B510004002101011D" +
            "504908C683FB4C0004002A0201000002" +
            "060B0002060B" +
            new string('0', 26 * 2));
        byte[] capturedPaCharging = Convert.FromHexString(
            "020E504908C9126C510004002A010100" +
            "504908C683FB4C0004002A0201000002" +
            "060B0002060B" +
            new string('0', 26 * 2));

        Assert.Equal((byte)29, BatteryMonitor.ParseRazerPaReply(capturedPaBattery, BatteryMonitor.RazerPaCmdBattery));
        Assert.Null(BatteryMonitor.ParseRazerPaReply(capturedPaBattery, BatteryMonitor.RazerPaCmdCharging));
        Assert.Equal((byte)0, BatteryMonitor.ParseRazerPaReply(capturedPaCharging, BatteryMonitor.RazerPaCmdCharging));
        Assert.Null(BatteryMonitor.ParseRazerPaReply(new byte[10], BatteryMonitor.RazerPaCmdBattery));
    }

    [Fact]
    public void BarracudaPaProtocol_UsesItsOwnOffsetsAndParsesRepliesWithOrWithoutReportId()
    {
        var remote = BatteryMonitor.BuildRazerBarracudaRemoteFrame(true);
        Assert.Equal(BatteryMonitor.RazerBarracudaReportId, remote[0]);
        Assert.Equal((byte)'P', remote[3]);
        Assert.Equal((byte)'A', remote[4]);
        Assert.Equal(0xE1, remote[8]);
        Assert.Equal(1, remote[9]);

        var query = BatteryMonitor.BuildRazerBarracudaQueryFrame(BatteryMonitor.RazerPaCmdBattery);
        Assert.Equal(BatteryMonitor.RazerPaCmdBattery, query[8]);

        var reply = new byte[BatteryMonitor.RazerPaReportLength];
        reply[0] = BatteryMonitor.RazerBarracudaReportId;
        reply[3] = (byte)'P'; reply[4] = (byte)'I';
        reply[13] = BatteryMonitor.RazerPaCmdBattery;
        reply[14] = 0x01; reply[15] = 0x01; reply[16] = 73;
        Assert.Equal((byte)73, BatteryMonitor.ParseRazerBarracudaReply(reply, BatteryMonitor.RazerPaCmdBattery));
        Assert.Equal((byte)73, BatteryMonitor.ParseRazerBarracudaReply(reply.AsSpan(1), BatteryMonitor.RazerPaCmdBattery));
        Assert.Null(BatteryMonitor.ParseRazerBarracudaReply(reply, BatteryMonitor.RazerPaCmdCharging));
    }

    [Theory]
    [InlineData(0x00AB, "mouse")]
    [InlineData(0x00C1, "mouse")]
    [InlineData(0x0555, "headphones")]
    [InlineData(0x053A, "headphones")]
    [InlineData(0x025C, "keyboard")]
    [InlineData(0xFFFF, null)]
    public void RazerKindFromPid_MapsKnownDevicesAndFallsBackToName(int pid, string? expectedKind)
        => Assert.Equal(expectedKind, BatteryMonitor.RazerKindFromPid(pid));

    [Theory]
    [InlineData("corsair")]
    [InlineData("razer")]
    public void IndividualBatteryReadingsSurviveTheListMerge(string source)
    {
        var mouse = new DeviceBattery("Gaming mouse", 40, "mouse", false);
        var receiver = mouse.IdentifiedBy(source, "receiver");
        var other = (mouse with { Level = 60 }).IdentifiedBy(source, "receiver-2");
        var cable = (mouse with { Level = 45, Charging = true }).IdentifiedBy(source, "cable");
        var sleeping = new DeviceBattery("Sleeping", 75, "keyboard", false);

        var both = BatteryMonitor.WindowsBatteryViews([], [receiver, other, cable], [sleeping]);
        Assert.Equal([cable, sleeping], both.List);
        Assert.Equal([receiver, other, cable, sleeping], both.Individual); // a gauge can be set to it too (#2712)
        var unplugged = BatteryMonitor.WindowsBatteryViews([], [other, receiver], []);
        Assert.Equal(40, Assert.Single(unplugged.Individual, d => d.SourceKey == receiver.SourceKey).Level);
        var missing = BatteryMonitor.WindowsBatteryViews([], [other], []);
        Assert.DoesNotContain(missing.Individual, d => d.SourceKey == receiver.SourceKey);
    }

    [Fact]
    public void MergeRazerIntoBluetooth_PreservesBluetoothDuplicatesAndCollapsesCableWithDongle()
    {
        var bluetooth = new[]
        {
            new DeviceBattery("Office Mouse", 60, "mouse", null),
            new DeviceBattery("office mouse", 40, "mouse", null),
            new DeviceBattery("Razer Basilisk V3 Pro", 45, "mouse", null),
        };
        var hid = new[]
        {
            new DeviceBattery("Razer Basilisk V3 Pro", 46, "mouse", false), // wireless dongle
            new DeviceBattery("Razer Basilisk V3 Pro", 47, "mouse", true),  // USB cable
            new DeviceBattery("Razer BlackWidow V3 Pro", 80, "keyboard", false),
        };

        var merged = BatteryMonitor.MergeRazerIntoBluetooth(bluetooth, hid);
        Assert.Equal(4, merged.Count);
        Assert.Equal(2, merged.Count(d => string.Equals(d.Name, "Office Mouse", StringComparison.OrdinalIgnoreCase)));
        var mouse = Assert.Single(merged, d => d.Name == "Razer Basilisk V3 Pro");
        Assert.True(mouse.Charging);
        Assert.Equal(47, mouse.Level);
    }

    [Fact]
    public void QueryRazerFeatureDevice_EverySentFrameHasReadBitSet()
    {
        var sentFrames = new List<byte[]>();

        foreach (var pid in BatteryMonitor.RazerFeaturePids)
        {
            // Path 1: device responds NotSupported across all transaction IDs.
            BatteryMonitor.QueryRazerFeatureDevice(pid, null, req =>
            {
                sentFrames.Add((byte[])req.Clone());
                var resp = (byte[])req.Clone();
                resp[1] = BatteryMonitor.RazerStatusNotSupported;
                return resp;
            });

            // Path 2: device responds StatusOk on battery and charging queries.
            BatteryMonitor.QueryRazerFeatureDevice(pid, null, req =>
            {
                sentFrames.Add((byte[])req.Clone());
                var resp = (byte[])req.Clone();
                resp[1] = BatteryMonitor.RazerStatusOk;
                resp[10] = req[8] == BatteryMonitor.RazerCmdBattery ? (byte)0x80 : (byte)0x01;
                return resp;
            });
        }

        Assert.NotEmpty(sentFrames);
        foreach (var frame in sentFrames)
        {
            Assert.Equal(BatteryMonitor.RazerClassPower, frame[7]);
            Assert.True((frame[8] & 0x80) != 0, $"Sent command 0x{frame[8]:X2} must have the read bit (bit 7) set.");
        }
    }

    [Fact]
    public void QueryRazerFeatureDevice_NeverSendsToUnknownOrHeadsetOnlyPids()
    {
        var sent = new List<byte[]>();
        byte[]? Spy(byte[] req) { sent.Add(req); return null; }

        Assert.Equal((null, null, null), BatteryMonitor.QueryRazerFeatureDevice(0x9999, null, Spy));
        Assert.Equal((null, null, null), BatteryMonitor.QueryRazerFeatureDevice(0x0555, null, Spy));
        Assert.Empty(sent);
    }

    [Fact]
    public void QueryRazerFeatureDevice_StopsOnOkAndUsesPreferredTxFirst()
    {
        var sentTx = new List<byte>();
        byte[]? SleepingOnFirstTx(byte[] req)
        {
            sentTx.Add(req[2]);
            var resp = (byte[])req.Clone();
            resp[1] = BatteryMonitor.RazerStatusOk;
            resp[10] = 0x00; // sleeping
            return resp;
        }

        var (level, charging, workingTx) = BatteryMonitor.QueryRazerFeatureDevice(0x00AB, null, SleepingOnFirstTx);
        Assert.Null(level);
        Assert.Null(charging);
        Assert.Equal((byte)0x1F, workingTx);
        Assert.Equal([(byte)0x1F], sentTx);

        sentTx.Clear();
        byte[]? RespondOnPreferred(byte[] req)
        {
            sentTx.Add(req[2]);
            var resp = (byte[])req.Clone();
            resp[1] = BatteryMonitor.RazerStatusOk;
            resp[10] = req[8] == BatteryMonitor.RazerCmdBattery ? (byte)0x78 : (byte)0x01;
            return resp;
        }

        var res = BatteryMonitor.QueryRazerFeatureDevice(0x00AB, 0x3F, RespondOnPreferred);
        Assert.Equal(47, res.Level);
        Assert.True(res.Charging);
        Assert.Equal((byte)0x3F, res.WorkingTxId);
        Assert.Equal([(byte)0x3F, (byte)0x3F], sentTx);
    }

    // The accepted replies are the start of input reports captured from an HS80 RGB Wireless (0x0A69) and an Ironclaw
    // RGB Wireless (0x1B4C), behind their receiver (0x0A6B) and on a USB cable; the rest of each report is zeroed here.
    // Replies that must be refused or ignored, and bit fields other than "both connected", are made up from them.
    private static byte[] CorsairReport(string head)
        => Convert.FromHexString(head + new string('0', 64 * 2 - head.Length));

    private const byte Level = BatteryMonitor.CorsairPropBatteryLevel;
    private const byte State = BatteryMonitor.CorsairPropBatteryState;
    private const byte Pid = BatteryMonitor.CorsairPropProductId;
    private const byte Connected = BatteryMonitor.CorsairPropConnectedSlots;

    // What the receiver answers about itself: the headset is on slot 0x09, the mouse on slot 0x0A.
    private static readonly (byte, byte, string) CorsairBothConnected = (0x08, Connected, "010002000600");
    private static readonly (byte, byte, string) CorsairMouseConnected = (0x08, Connected, "010002000400");

    private static readonly (byte, byte, string)[] CorsairHeadsetSlot =
        [(0x09, Level, "010102008403"), (0x09, State, "010102000200"), (0x09, Pid, "01010200690A")];
    private static readonly (byte, byte, string)[] CorsairMouseSlot =
        [(0x0A, Level, "01020200AC03"), (0x0A, State, "010202000200"), (0x0A, Pid, "010202004C1B")];

    /// <summary>Answers each read with the listed reports in order, repeating the last; unlisted reads get silence.</summary>
    private static Func<byte, byte, BatteryMonitor.CorsairReply?> CorsairReplies(
        List<(byte Target, byte Property)> sent, params (byte Target, byte Property, string Report)[] replies)
    {
        var queues = replies.GroupBy(r => (r.Target, r.Property))
            .ToDictionary(g => g.Key, g => new Queue<string>(g.Select(r => r.Report)));
        return (target, property) =>
        {
            sent.Add((target, property));
            if (!queues.TryGetValue((target, property), out var queue)) return null;
            var report = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
            return BatteryMonitor.ParseCorsairReply(CorsairReport(report), target);
        };
    }

    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    public void BuildCorsairRequest_OnlyEverReadsOneProperty(int length)
    {
        var request = BatteryMonitor.BuildCorsairRequest(length, 0x02, 0x09, Level);

        Assert.Equal(length, request.Length);
        Assert.Equal(new byte[] { 0x02, 0x09, BatteryMonitor.CorsairCmdGet, 0x0F }, request[..4]);
        Assert.All(request[4..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void ParseCorsairReply_AcceptsOnlyTheAnswerForTheAskedSlot()
    {
        BatteryMonitor.CorsairReply? Parse(string head, byte target)
            => BatteryMonitor.ParseCorsairReply(CorsairReport(head), target);

        Assert.Equal(new BatteryMonitor.CorsairReply(0, 900), Parse("010102008403000000392A1C", 0x09));
        Assert.Equal(new BatteryMonitor.CorsairReply(0, 940), Parse("01020200AC03", 0x0A));
        Assert.Equal(new BatteryMonitor.CorsairReply(0, 1000), Parse("00000200E803", 0x08));
        // A refusal keeps its status: here a receiver asked for a battery of its own (5, not supported).
        Assert.Equal(5, Parse("0100020528420020", 0x08)!.Value.Status);
        // Seen while iCUE was starting: a notification, then replies for other slots.
        Assert.Null(Parse("010206000000", 0x0A));
        Assert.Null(Parse("010102000200", 0x0B));
        Assert.Null(Parse("010002001C1B", 0x09));
        Assert.Null(BatteryMonitor.ParseCorsairReply(new byte[4], 0x08));
    }

    [Fact]
    public void QueryCorsairBattery_ReadsLevelStateThenLevelAgain()
    {
        var sent = new List<(byte, byte)>();
        var cabledHeadset = CorsairReplies(sent, (0x08, Level, "010002008403"), (0x08, State, "010002000100"));

        var reading = BatteryMonitor.QueryCorsairBattery(0x08, cabledHeadset);

        Assert.Equal(90, reading.Level);
        Assert.True(reading.Charging);
        Assert.Equal([(0x08, Level), (0x08, State), (0x08, Level)], sent);

        // The cabled mouse says "full": its level is reported as it comes, shown as charging.
        var full = BatteryMonitor.QueryCorsairBattery(0x08,
            CorsairReplies([], (0x08, Level, "00000200E803"), (0x08, State, "000002000300")));
        Assert.Equal(100, full.Level);
        Assert.True(full.Charging);

        var onBattery = BatteryMonitor.QueryCorsairBattery(0x09,
            CorsairReplies([], (0x09, Level, "010102008403"), (0x09, State, "010102000200")));
        Assert.False(onBattery.Charging);
    }

    [Theory]
    [InlineData("010102008403", "010102008403", "010102008403")] // a late level reply taken for the state
    [InlineData("010102008403", "010102000200", "010102000200")] // the two levels differ
    [InlineData("010102000200", "010102000200", "010102000200")] // iCUE's "mode 2" reply: 0.2% is not a level
    [InlineData("010102001C1B", "010102000200", "010102001C1B")] // iCUE's vendor id reply
    [InlineData("010102008403", "010102050000", "010102008403")] // state not supported
    [InlineData("010102050000", "010102000200", "010102050000")] // level not supported
    public void QueryCorsairBattery_RefusesDoubtfulReadings(string first, string state, string second)
    {
        var reading = BatteryMonitor.QueryCorsairBattery(0x09,
            CorsairReplies([], (0x09, Level, first), (0x09, State, state), (0x09, Level, second)));

        Assert.Null(reading.Level);
    }

    [Fact]
    public void QueryCorsairBattery_AsksNothingMoreOfASilentDevice()
    {
        var sent = new List<(byte, byte)>();

        Assert.Null(BatteryMonitor.QueryCorsairBattery(0x09, CorsairReplies(sent)).Level);
        Assert.Single(sent);
    }

    [Theory]
    [InlineData("01010200690A", "01010200690A", 0x0A69)]
    [InlineData("01010200690A", "010102005203", null)] // the two product ids differ
    [InlineData("010102001C1B", "010102001C1B", null)] // a vendor id reply taken for the product id
    [InlineData("010102000000", "010102000000", null)] // no product
    [InlineData("010102050000", "010102050000", null)] // not supported
    public void QueryCorsairProductId_NeedsTwoEqualPlausibleReads(string first, string second, int? expected)
        => Assert.Equal(expected, BatteryMonitor.QueryCorsairProductId(0x09,
            CorsairReplies([], (0x09, Pid, first), (0x09, Pid, second))));

    [Theory]
    [InlineData("010002000600", "010002000600", new byte[] { 0x09, 0x0A })]
    [InlineData("010002000400", "010002000400", new byte[] { 0x0A })]
    [InlineData("010002000000", "010002000000", new byte[0])]
    [InlineData("010002000600", "010002000400", null)] // the two reads differ
    [InlineData("010002001C1B", "010002001C1B", null)] // a vendor id reply taken for the bit field
    [InlineData("010002000100", "010002000100", null)] // bit 0 would be the receiver itself
    [InlineData("010002004600", "010002004600", null)] // a bit above the slots
    [InlineData("010002000602", "010002000602", null)] // a bit in the high byte
    [InlineData("010002050000", "010002050000", null)] // not supported
    public void QueryCorsairConnectedTargets_NeedsTwoEqualPlausibleReads(string first, string second, byte[]? expected)
        => Assert.Equal(expected, BatteryMonitor.QueryCorsairConnectedTargets(
            CorsairReplies([], (0x08, Connected, first), (0x08, Connected, second))));

    private static readonly (byte, byte, string)[] CorsairBothAnswering =
        [CorsairBothConnected, .. CorsairHeadsetSlot, .. CorsairMouseSlot];
    // The headset's bit is set, but it answers nothing.
    private static readonly (byte, byte, string)[] CorsairSilentHeadset = [CorsairBothConnected, .. CorsairMouseSlot];

    /// <summary>A receiver read time after time, as the agent does.</summary>
    private sealed class CorsairReceiver
    {
        public readonly BatteryMonitor.CorsairInterfaceState State = new();
        public readonly List<(byte Target, byte Property)> Sent = [];
        public long Now = 1_000;

        public List<(int ProductId, int Level, bool Charging, byte Target)> Read(params (byte, byte, string)[] replies)
        {
            Sent.Clear();
            return BatteryMonitor.QueryCorsairInterface(0x0A6B, State, CorsairReplies(Sent, replies), clock: () => Now);
        }

        public int SentTo(byte target) => Sent.Count(s => s.Target == target);
    }

    [Fact]
    public void QueryCorsairInterface_AsksASlotOnceTwoReadsReportedItConnected()
    {
        var receiver = new CorsairReceiver();

        Assert.Empty(receiver.Read(CorsairBothAnswering));
        Assert.All(receiver.Sent, s => Assert.Equal((0x08, Connected), s));

        Assert.Equal([(0x0A69, 90, false, (byte)0x09), (0x1B4C, 94, false, (byte)0x0A)], receiver.Read(CorsairBothAnswering));

        // A bit set for the first time waits for the next read.
        receiver = new CorsairReceiver();
        (byte, byte, string)[] mouseOnly = [CorsairMouseConnected, .. CorsairHeadsetSlot, .. CorsairMouseSlot];
        receiver.Read(mouseOnly);
        Assert.Single(receiver.Read(CorsairBothAnswering));
        Assert.Equal(0, receiver.SentTo(0x09));
        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);
    }

    [Fact]
    public void QueryCorsairInterface_AsksConnectedDevicesAndIdentifiesThemOnceInAWhile()
    {
        var receiver = new CorsairReceiver();
        receiver.Read(CorsairBothAnswering);

        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);
        // Nothing but the list of connected devices is asked of the receiver, and nothing of the other slots.
        Assert.All(receiver.Sent.Where(s => s.Target is not (0x09 or 0x0A)), s => Assert.Equal((0x08, Connected), s));

        receiver.Now += BatteryMonitor.CorsairReidentifyMs - 1;
        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);
        Assert.DoesNotContain(receiver.Sent, s => s.Property == Pid);

        receiver.Now += 1;
        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);
        Assert.Contains(receiver.Sent, s => s.Property == Pid);
    }

    [Fact]
    public void QueryCorsairInterface_SendsNothingToADeviceThatIsAway()
    {
        var receiver = new CorsairReceiver();
        receiver.Read(CorsairBothAnswering);
        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);

        // The headset leaves: the receiver would keep anything sent to it.
        (byte, byte, string)[] mouseOnly = [CorsairMouseConnected, .. CorsairHeadsetSlot, .. CorsairMouseSlot];
        Assert.Equal([(0x1B4C, 94, false, (byte)0x0A)], receiver.Read(mouseOnly));
        Assert.Equal(0, receiver.SentTo(0x09));

        Assert.Empty(receiver.Read((0x08, Connected, "010002000000")));
        Assert.All(receiver.Sent, s => Assert.Equal(0x08, s.Target));

        // Back again: it is identified anew.
        receiver.Read(CorsairBothAnswering);
        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);
        Assert.Contains(receiver.Sent, s => s == (0x09, Pid));
    }

    [Fact]
    public void QueryCorsairInterface_StopsAskingASilentSlotUntilItLeavesAndComesBack()
    {
        var receiver = new CorsairReceiver();
        receiver.Read(CorsairSilentHeadset);

        for (var read = 0; read < BatteryMonitor.CorsairMaxMisses; read++)
        {
            Assert.Single(receiver.Read(CorsairSilentHeadset));
            Assert.Equal(1, receiver.SentTo(0x09));
        }
        for (var read = 0; read < 3; read++)
        {
            receiver.Now += BatteryMonitor.CorsairReidentifyMs;
            Assert.Single(receiver.Read(CorsairSilentHeadset));
            Assert.Equal(0, receiver.SentTo(0x09));
        }

        receiver.Read([CorsairMouseConnected, .. CorsairMouseSlot]);
        receiver.Read(CorsairBothAnswering);
        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);
    }

    [Fact]
    public void QueryCorsairInterface_AnOldReadingDoesNotCountAsTheLastOne()
    {
        var receiver = new CorsairReceiver();
        receiver.Read(CorsairBothAnswering);
        receiver.Now += BatteryMonitor.CorsairStaleMs + 1; // the widget was closed for a while
        Assert.Empty(receiver.Read(CorsairBothAnswering)); // one reading is not enough again
        Assert.Equal(0, receiver.SentTo(0x09));
        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count); // the second one in a row is
    }

    [Fact]
    public void QueryCorsairInterface_ForgetsAMissOnceTheSlotAnswers()
    {
        var receiver = new CorsairReceiver();
        receiver.Read(CorsairSilentHeadset);

        for (var round = 0; round <= BatteryMonitor.CorsairMaxMisses; round++)
        {
            receiver.Read(CorsairSilentHeadset);
            Assert.Equal(1, receiver.SentTo(0x09));
            Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);
        }
    }

    [Fact]
    public void QueryCorsairInterface_ForgetsAProductItCannotIdentifyAgain()
    {
        var receiver = new CorsairReceiver();
        receiver.Read(CorsairBothAnswering);
        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);

        // The next identification of the headset's slot fails: another device may be there.
        receiver.Now += BatteryMonitor.CorsairReidentifyMs;
        var found = receiver.Read(
            [CorsairBothConnected, .. CorsairHeadsetSlot, (0x09, Pid, "010102005203"), .. CorsairMouseSlot]);
        Assert.Equal([(0x1B4C, 94, false, (byte)0x0A)], found);
        Assert.All(receiver.Sent.Where(s => s.Target == 0x09), s => Assert.Equal(Pid, s.Property));

        Assert.Equal(2, receiver.Read(CorsairBothAnswering).Count);
        Assert.Contains(receiver.Sent, s => s == (0x09, Pid));
    }

    [Fact]
    public void QueryCorsairInterface_ReadsTwoSlowDevicesWithinItsBudget()
    {
        var state = new BatteryMonitor.CorsairInterfaceState { Connected = [0x09, 0x0A], ConnectedAt = 0 };
        var replies = CorsairReplies([], CorsairBothAnswering);
        long now = 0;

        var found = BatteryMonitor.QueryCorsairInterface(0x0A6B, state, (target, property) =>
        {
            now += target == 0x08 ? 5 : 290;
            return replies(target, property);
        }, deadlineMs: BatteryMonitor.CorsairTotalBudgetMs, clock: () => now);

        Assert.Equal(2, found.Count);
    }

    [Theory]
    [InlineData(BatteryMonitor.CorsairReplyTimeoutMs - 1, 0)]
    [InlineData(BatteryMonitor.CorsairReplyTimeoutMs, 3)]
    public void QueryCorsairInterface_SendsNothingItHasNoTimeToHearFrom(long budget, int requests)
    {
        var sent = new List<(byte Target, byte Property)>();

        BatteryMonitor.QueryCorsairInterface(0x1B4C, new(),
            CorsairReplies(sent, (0x08, Level, "00000200E803"), (0x08, State, "000002000300")),
            deadlineMs: budget, clock: () => 0);

        Assert.Equal(requests, sent.Count);
    }

    [Fact]
    public void QueryCorsairInterface_AsksNoSlotWithoutTheListOfConnectedDevices()
    {
        var receiver = new CorsairReceiver();

        for (var read = 0; read < 2; read++)
        {
            Assert.Empty(receiver.Read([.. CorsairHeadsetSlot, .. CorsairMouseSlot]));
            Assert.All(receiver.Sent, s => Assert.Equal(0x08, s.Target));
        }
    }

    [Theory]
    [InlineData(null)]           // it does not say which product it is
    [InlineData("01010200491B")] // a product that is not listed (a wired keyboard's id)
    public void QueryCorsairInterface_ReadsNoBatteryOfAnUnknownDeviceOnASlot(string? productId)
    {
        (byte, byte, string)[] identity = productId is null ? [] : [(0x09, Pid, productId)];
        (byte, byte, string)[] replies =
            [CorsairBothConnected, .. CorsairHeadsetSlot[..2], .. identity, .. CorsairMouseSlot];
        var receiver = new CorsairReceiver();
        receiver.Read(replies);

        Assert.Equal([(0x1B4C, 94, false, (byte)0x0A)], receiver.Read(replies));
        Assert.All(receiver.Sent.Where(s => s.Target == 0x09), s => Assert.Equal(Pid, s.Property));
    }

    [Theory]
    [InlineData(0x1B49)] // a Corsair keyboard that is not listed
    [InlineData(0x1BF0)] // iCUE's virtual device
    public void QueryCorsairInterface_AsksNothingOfAnUnknownProduct(int productId)
    {
        var sent = new List<(byte Target, byte Property)>();

        var found = BatteryMonitor.QueryCorsairInterface(productId, new(), CorsairReplies(sent, CorsairBothAnswering));

        Assert.Empty(found);
        Assert.Empty(sent);
    }

    [Fact]
    public void QueryCorsairInterface_DoesAnInterruptedIdentificationAgain()
    {
        var state = new BatteryMonitor.CorsairInterfaceState { Connected = [0x09, 0x0A], ConnectedAt = 0 };
        var sent = new List<(byte Target, byte Property)>();
        var replies = CorsairReplies(sent, CorsairBothAnswering);
        long now = 0;

        // The time runs out once the list of connected devices has been read.
        BatteryMonitor.QueryCorsairInterface(0x0A6B, state, (target, property) =>
        {
            now += 100;
            return replies(target, property);
        }, deadlineMs: 450, clock: () => now);

        Assert.Equal(2, sent.Count);
        Assert.Null(state.IdentifiedAt);
    }

    [Fact]
    public void QueryCorsairInterface_ReadsACabledDeviceWithoutAskingForSlots()
    {
        var sent = new List<(byte Target, byte Property)>();

        var found = BatteryMonitor.QueryCorsairInterface(0x1B4C, new(),
            CorsairReplies(sent, (0x08, Level, "00000200E803"), (0x08, State, "000002000300")));

        Assert.Equal([(0x1B4C, 100, true, (byte)0x08)], found);
        Assert.All(sent, s => Assert.Equal(0x08, s.Target));
    }

    [Fact]
    public void CorsairReportIds_AreBothTriedOnlyUntilOneWorks()
    {
        Assert.Equal(new byte[] { 0x02, 0x00 }, BatteryMonitor.CorsairReportIdsFor(null));
        Assert.Equal(new byte[] { 0x00 }, BatteryMonitor.CorsairReportIdsFor(0x00));
    }

    [Fact]
    public void CorsairEnabled_IsOffWithoutTheSetting()
        => Assert.False(new BatteryMonitor(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BatteryMonitor>.Instance).CorsairEnabled);

    [Theory]
    [InlineData(0x0A69, "headphones")]
    [InlineData(0x1B4C, "mouse")]
    [InlineData(0x1B6E, "keyboard")]
    [InlineData(0x2B10, "keyboard")]
    [InlineData(0x0A6B, null)] // a receiver is not a device
    [InlineData(0x2B07, null)]
    public void CorsairDeviceInfo_KnowsPairedDevices(int pid, string? expectedKind)
        => Assert.Equal(expectedKind, BatteryMonitor.CorsairDeviceInfo(pid).Kind);

    [Fact]
    public void CorsairDeviceBattery_NamesFromTheTable()
    {
        var onReceiver = BatteryMonitor.CorsairDeviceBattery(0x0A69, 90, false);
        Assert.Equal(new DeviceBattery("Corsair HS80 RGB Wireless", 90, "headphones", false), onReceiver);

        // The cable and the receiver slot of one device end up as one entry.
        var cabled = BatteryMonitor.CorsairDeviceBattery(0x0A69, 91, true);
        Assert.Equal([cabled], BatteryMonitor.MergeRazerIntoBluetooth([], [onReceiver, cabled]));
    }

    // ---------------------------------------------------------------- SONiX (AULA / AJAZZ 2.4 GHz dongle)

    /// <summary>A frame of the dongle, as it answers a request for the battery level.</summary>
    private static byte[] SonixFrame(byte level, bool goodChecksum = true)
    {
        var frame = new byte[BatteryMonitor.SonixReportLength];
        frame[1] = BatteryMonitor.SonixCommand;
        frame[2] = BatteryMonitor.SonixSubCommand;
        frame[4] = level;
        frame[BatteryMonitor.SonixReportLength - 1] = goodChecksum
            ? BatteryMonitor.SonixChecksum(frame, 1, BatteryMonitor.SonixReportLength - 2)
            : (byte)0;
        return frame;
    }

    [Fact]
    public void BuildSonixRequest_AsksForTheBatteryLevelAndChecksumsIt()
    {
        var request = BatteryMonitor.BuildSonixRequest();

        Assert.Equal(BatteryMonitor.SonixReportLength, request.Length);
        Assert.Equal(0, request[0]); // the report id
        Assert.Equal(0x20, request[1]);
        Assert.Equal(0x01, request[2]);
        Assert.All(request[3..^1], b => Assert.Equal(0, b));
        Assert.Equal(BatteryMonitor.SonixChecksum(request, 1, BatteryMonitor.SonixReportLength - 2), request[^1]);
    }

    [Fact]
    public void SonixChecksum_SumsTheBytesOfTheFrame()
    {
        var frame = new byte[] { 0x00, 0x20, 0x01, 0x00, 0x64 };

        // 0x20 + 0x01 + 0x00 + 0x64 = 0x85
        Assert.Equal(0x85, BatteryMonitor.SonixChecksum(frame, 1, 4));
    }

    [Fact]
    public void ParseSonixReply_TakesOnlyAFrameWithTheRightChecksum()
    {
        Assert.Equal(100, BatteryMonitor.ParseSonixReply(SonixFrame(100)));
        Assert.Equal(64, BatteryMonitor.ParseSonixReply(SonixFrame(64)));

        // a broken checksum, another command, a short frame
        Assert.Null(BatteryMonitor.ParseSonixReply(SonixFrame(100, goodChecksum: false)));
        var other = SonixFrame(100);
        other[2] = 0x02;
        Assert.Null(BatteryMonitor.ParseSonixReply(other));
        Assert.Null(BatteryMonitor.ParseSonixReply(new byte[8]));
    }

    [Fact]
    public void SonixBatteryLevel_HasNothingToShowWhenTheKeyboardIsOff()
    {
        Assert.Equal(100, BatteryMonitor.SonixBatteryLevel(SonixFrame(100)));
        // 0: the keyboard is off, out of range or in another mode
        Assert.Null(BatteryMonitor.SonixBatteryLevel(SonixFrame(0)));
    }

    [Theory]
    [InlineData("F108Pro Dongle", "F108Pro")]
    [InlineData("AJAZZ AK820 MAX 2.4G", "AJAZZ AK820 MAX")]
    [InlineData("AJAZZ AK980 V2", "AJAZZ AK980 V2")]
    public void SonixDeviceName_TakesTheNameOfTheKeyboard(string product, string expected)
        => Assert.Equal(expected, BatteryMonitor.SonixDeviceName(product));

    [Fact]
    public void SonixEnabled_IsOffWithoutTheSetting()
        => Assert.False(new BatteryMonitor(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BatteryMonitor>.Instance).SonixEnabled);

    [Fact]
    public void SonixStopped_StopsTheScanWhenTheSettingIsTurnedOff()
    {
        // a scan that does not watch the setting is never stopped
        Assert.False(BatteryMonitor.SonixStopped(null));
        Assert.False(BatteryMonitor.SonixStopped(() => true));
        // turned off while the scan runs: no more requests
        Assert.True(BatteryMonitor.SonixStopped(() => false));
    }

    [Fact]
    public void SonixBackoff_WaitsLongerAfterEachMissAndResetsWhenTheKeyboardAnswers()
    {
        var path = "test-sonix-" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.False(BatteryMonitor.SonixBackedOff(path, 1_000));
            Assert.Equal(61_000, BatteryMonitor.SonixMissed(path, 1_000));
            Assert.True(BatteryMonitor.SonixBackedOff(path, 60_999));
            Assert.False(BatteryMonitor.SonixBackedOff(path, 61_000));
            Assert.Equal(61_000 + 120_000, BatteryMonitor.SonixMissed(path, 61_000));
            BatteryMonitor.SonixAnswered(path);
            Assert.False(BatteryMonitor.SonixBackedOff(path, 61_001));
            Assert.Equal(70_000, BatteryMonitor.SonixMissed(path, 10_000)); // after an answer the wait starts over at a minute
            BatteryMonitor.SonixForget([]);
            Assert.False(BatteryMonitor.SonixBackedOff(path, 70_000));
        }
        finally { BatteryMonitor.SonixAnswered(path); }
    }

    [Fact]
    public void SonixRead_AsksAGoodKeyboardOnlyOnce()
    {
        var asked = 0;
        var level = BatteryMonitor.ReadSonixLevel(null, long.MaxValue, () => { asked++; return 90; });
        Assert.Equal(90, level);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void SonixRead_AsksAnAsleepKeyboardAgain()
    {
        var asked = 0;
        var level = BatteryMonitor.ReadSonixLevel(null, long.MaxValue, () => ++asked >= 2 ? 90 : null);
        Assert.Equal(90, level);
        Assert.Equal(2, asked);
    }

    [Fact]
    public void SonixRead_AsksNoMoreWhenTheSettingIsTurnedOffDuringThePause()
    {
        var asked = 0;
        var enabled = true;
        // the setting is turned off while the first answer is waited for: the try after the pause is not made
        var level = BatteryMonitor.ReadSonixLevel(() => enabled, long.MaxValue, () => { asked++; enabled = false; return null; });
        Assert.Null(level);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void DisambiguateDeviceNames_TellsTwoDevicesOfTheSameModelApart()
    {
        var readings = new List<DeviceBattery>
        {
            new("F108Pro", 10, "mouse", null),
            new("F108Pro", 90, "mouse", null),
            new("MX Master", 50, "mouse", null),
        };

        BatteryMonitor.DisambiguateDeviceNames(readings);

        Assert.Equal("F108Pro", readings[0].Name);
        Assert.Equal("F108Pro (2)", readings[1].Name);
        Assert.Equal("MX Master", readings[2].Name);
    }

    [Fact]
    public void TwoSonixDevicesOfTheSameModel_BothReachTheWidget()
    {
        var readings = new List<DeviceBattery>
        {
            new("F108Pro", 10, "mouse", null),
            new("F108Pro", 90, "mouse", null),
        };

        BatteryMonitor.DisambiguateDeviceNames(readings);
        var merged = BatteryMonitor.MergeRazerIntoBluetooth([], readings);

        // the merge keeps one reading per name: the devices have to be told apart before it
        Assert.Equal(2, merged.Count);
    }
    // ---------------------------------------------------------------- VGN (vendor collection, 64-byte reports)

    private static byte[] VgnFrame(int level)
    {
        var frame = new byte[BatteryMonitor.VgnReportLength];
        frame[0] = BatteryMonitor.VgnReplyReportId;
        frame[1] = BatteryMonitor.VgnGetDeviceInfo;
        frame[BatteryMonitor.VgnBatteryIndex] = (byte)level;
        return frame;
    }

    [Fact]
    public void BuildVgnRequest_AsksForTheDeviceInfo()
    {
        var request = BatteryMonitor.BuildVgnRequest();

        Assert.Equal(BatteryMonitor.VgnReportLength, request.Length);
        Assert.Equal(0xB3, request[0]); // the report id
        Assert.Equal(0x06, request[1]); // getDeviceInfo
        Assert.All(request[2..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void ParseVgnReply_ReadsTheLevelInThe20thByte()
    {
        Assert.Equal(96, BatteryMonitor.ParseVgnReply(VgnFrame(96)));
        Assert.Equal(100, BatteryMonitor.ParseVgnReply(VgnFrame(100)));

        // the high bit of the byte is not part of the level
        var highBit = VgnFrame(96);
        highBit[BatteryMonitor.VgnBatteryIndex] = 0xE0;
        Assert.Equal(96, BatteryMonitor.ParseVgnReply(highBit));

        // 0 is not a level, and neither is an answer to another request
        Assert.Null(BatteryMonitor.ParseVgnReply(VgnFrame(0)));
        var otherRequest = VgnFrame(96);
        otherRequest[1] = 0x05;
        Assert.Null(BatteryMonitor.ParseVgnReply(otherRequest));
        Assert.Null(BatteryMonitor.ParseVgnReply(new byte[8]));
    }

    [Fact]
    public void NumberVgnMice_TellsTwoOfTheSameModelApartByPathNotByWhoAnswers()
    {
        var mice = new List<(string Path, string Name)>
        {
            (@"\\?\hid#b", "VGN F1"),
            (@"\\?\hid#a", "VGN F1"),
            (@"\\?\hid#c", "VGN Dragonfly"),
        };
        var named = BatteryMonitor.NumberVgnMice(mice);
        // the list keeps its order; the numbers follow the paths, so the same mouse gets the same name every scan
        Assert.Equal([(@"\\?\hid#b", "VGN F1 (2)"), (@"\\?\hid#a", "VGN F1"), (@"\\?\hid#c", "VGN Dragonfly")], named);
        // in the other order, each path keeps its name
        Assert.Equal("VGN F1 (2)",
            BatteryMonitor.NumberVgnMice([mice[1], mice[0]]).Single(m => m.Path == @"\\?\hid#b").Name);
    }

    [Fact]
    public void ReleaseFinished_FreesOnlyTheRequestsThatAreDone()
    {
        var pending = new List<int> { 1, 2, 3, 4 };
        var freed = new List<int>();
        Assert.Equal(2, BatteryMonitor.ReleaseFinished(pending, n => n % 2 == 0, freed.Add));
        Assert.Equal([1, 3], pending);
        Assert.Equal([4, 2], freed);
        Assert.Equal(0, BatteryMonitor.ReleaseFinished(pending, _ => false, freed.Add));
    }

    [Fact]
    public void ParseVgnReply_ReadsTheAnswerAMouseSent()
    {
        // the 64 bytes a Dragonfly 3 Turbo+ (391D:1A21) answered on its dongle, with 96 % in the 20th byte
        var frame = Convert.FromHexString(
            "b40600212161900120034006800c0019810604016050c300000000bb0000010404040404040404040450c3010001020304050705ff0097010000080000db0100");

        Assert.Equal(BatteryMonitor.VgnReportLength, frame.Length);
        Assert.Equal(96, BatteryMonitor.ParseVgnReply(frame));
    }

    [Fact]
    public void ParseVgnReply_RefusesALevelAbove100()
    {
        // the low seven bits hold up to 127, but a level is 1 to 100
        Assert.Equal(100, BatteryMonitor.ParseVgnReply(VgnFrame(100)));
        Assert.Null(BatteryMonitor.ParseVgnReply(VgnFrame(101)));
        Assert.Null(BatteryMonitor.ParseVgnReply(VgnFrame(127)));
    }

    [Fact]
    public void ParseVgnReply_RefusesAnotherReportId()
    {
        // only the answer to the device info request is read
        var frame = VgnFrame(96);
        frame[0] = 0xB5;
        Assert.Null(BatteryMonitor.ParseVgnReply(frame));
    }

    [Theory]
    [InlineData(@"\\?\hid#vid_391d&pid_1a21&mi_01&col02#7&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", 1)]
    [InlineData(@"\\?\hid#vid_391d&pid_1a3e&mi_02&col02#7&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", 2)]
    [InlineData(@"\\?\hid#vid_391d&pid_1a21&col02#7&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", null)]
    public void VgnInterfaceNumber_TakesTheUsbInterfaceFromThePath(string path, int? expected)
        => Assert.Equal(expected, BatteryMonitor.VgnInterfaceNumber(path));

    [Fact]
    public void VgnDevices_KeepThe3RtPlusOnTheSecondInterface()
    {
        Assert.Equal(2, BatteryMonitor.VgnDevices[BatteryMonitor.VgnPidDragonfly3RtPlus].Interface);
        Assert.All(BatteryMonitor.VgnDevices.Where(p => p.Key != BatteryMonitor.VgnPidDragonfly3RtPlus),
            p => Assert.Equal(1, p.Value.Interface));
        // the Turbo+ is the model the protocol was checked on
        Assert.Equal(1, BatteryMonitor.VgnDevices[0x1A21].Interface);
    }

    [Fact]
    public void VgnDevices_ShowVgnsOwnRetailName()
    {
        // the English names, as VGN's own English software shows them; the widget shows them in every language
        Assert.Equal("VGN Dragonfly 3 Turbo+", BatteryMonitor.VgnDevices[0x1A21].Name);
        Assert.All(BatteryMonitor.VgnDevices.Values, mouse => Assert.False(string.IsNullOrWhiteSpace(mouse.Name)));
    }

    [Fact]
    public void VgnEnabled_IsOffWithoutTheSetting()
        => Assert.False(new BatteryMonitor(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BatteryMonitor>.Instance).VgnEnabled);

    [Fact]
    public void VgnStopped_StopsTheScanWhenTheSettingIsTurnedOff()
    {
        // a scan that does not watch the setting is never stopped
        Assert.False(BatteryMonitor.VgnStopped(null));
        Assert.False(BatteryMonitor.VgnStopped(() => true));
        // turned off while the scan runs: no more requests
        Assert.True(BatteryMonitor.VgnStopped(() => false));
    }

    // ---------------------------------------------------------------- Logitech (HID++ 2.0)

    [Fact]
    public void BuildLogitechRequest_IsAHidppFrameOfTheLengthOfTheCollection()
    {
        var request = BatteryMonitor.BuildLogitechRequest(20, 0x01, 0x06, 0x00, [0x10, 0x01]);
        Assert.Equal(20, request.Length);
        Assert.Equal(0x11, request[0]); // the long frame
        Assert.Equal(0x01, request[1]); // the device
        Assert.Equal(0x06, request[2]); // the feature
        Assert.Equal(0x07, request[3]); // the function in the high nibble, our software id in the low one
        Assert.Equal(new byte[] { 0x10, 0x01 }, request[4..6]);
        Assert.All(request[6..], b => Assert.Equal(0, b));

        var shortRequest = BatteryMonitor.BuildLogitechRequest(7, 0xFF, 0x00, 0x01, null);
        Assert.Equal(0x10, shortRequest[0]); // the short frame
        Assert.Equal(0xFF, shortRequest[1]);
        Assert.Equal(0x17, shortRequest[3]);
    }

    [Fact]
    public void ParseLogitechReply_TakesOnlyTheAnswerToOurOwnRequest()
    {
        // what a G502 LIGHTSPEED behind its receiver answered on the long collection: 4133 mV
        var answer = Convert.FromHexString("1101060710250000000000000000000000000000");
        var payload = BatteryMonitor.ParseLogitechReply(answer, 0x01, 0x06, 0x00)!;
        Assert.Equal(new byte[] { 0x10, 0x25 }, payload[..2]); // 4133 mV

        // another question, another device, another feature
        Assert.Null(BatteryMonitor.ParseLogitechReply(answer, 0x01, 0x06, 0x01));
        Assert.Null(BatteryMonitor.ParseLogitechReply(answer, 0x02, 0x06, 0x00));
        Assert.Null(BatteryMonitor.ParseLogitechReply(answer, 0x01, 0x03, 0x00));
        // the answer of another program (G HUB) on the same collection
        var other = (byte[])answer.Clone();
        other[3] = 0x0D;
        Assert.Null(BatteryMonitor.ParseLogitechReply(other, 0x01, 0x06, 0x00));
        Assert.Null(BatteryMonitor.ParseLogitechReply(new byte[4], 0x01, 0x06, 0x00));
    }

    [Theory]
    [InlineData(4186, 100)]
    [InlineData(4100, 93)]
    [InlineData(3800, 47)]
    [InlineData(3600, 3)]
    [InlineData(3500, 0)]
    [InlineData(3000, 0)]
    public void LogitechBatteryPercent_FollowsTheLiIonCurve(int millivolts, int expected)
        => Assert.Equal(expected, BatteryMonitor.LogitechBatteryPercent(millivolts));

    [Fact]
    public void ParseLogitechUnifiedBattery_ReadsThePercentageAndTheChargingState()
    {
        var discharging = BatteryMonitor.ParseLogitechUnifiedBattery([100, 8, 0]);
        Assert.Equal(100, discharging!.Value.Level);
        Assert.False(discharging.Value.Charging);

        var recharging = BatteryMonitor.ParseLogitechUnifiedBattery([62, 4, 1]);
        Assert.Equal(62, recharging!.Value.Level);
        Assert.True(recharging.Value.Charging);

        // full, on power
        var full = BatteryMonitor.ParseLogitechUnifiedBattery([100, 8, 3]);
        Assert.True(full!.Value.Charging);

        // no percentage: the level code says how much is left, as Solaar reads it
        var coded = BatteryMonitor.ParseLogitechUnifiedBattery([0, 4, 0]);
        Assert.Equal(50, coded!.Value.Level);
        var fullLevel = BatteryMonitor.ParseLogitechUnifiedBattery([0, 8, 0]);
        Assert.Equal(90, fullLevel!.Value.Level);
        var low = BatteryMonitor.ParseLogitechUnifiedBattery([0, 2, 0]);
        Assert.Equal(20, low!.Value.Level);
        var critical = BatteryMonitor.ParseLogitechUnifiedBattery([0, 1, 0]);
        Assert.Equal(5, critical!.Value.Level);

        // an empty battery stays empty, and is not read as "critical"
        var empty = BatteryMonitor.ParseLogitechUnifiedBattery([0, 0, 0]);
        Assert.Equal(0, empty!.Value.Level);

        Assert.Null(BatteryMonitor.ParseLogitechUnifiedBattery([0, 0]));
    }

    [Fact]
    public void ParseLogitechVoltage_TurnsTheVoltageIntoALevel()
    {
        var reading = BatteryMonitor.ParseLogitechVoltage([0x10, 0x25, 0x00]); // 4133 mV
        Assert.Equal(96, reading!.Value.Level);
        Assert.False(reading.Value.Charging);

        var charging = BatteryMonitor.ParseLogitechVoltage([0x10, 0x25, 0x80]);
        Assert.True(charging!.Value.Charging);

        Assert.Null(BatteryMonitor.ParseLogitechVoltage([0x00, 0x00, 0x00])); // no voltage
        Assert.Null(BatteryMonitor.ParseLogitechVoltage([0x00]));
    }

    [Fact]
    public void ParseLogitechBatteryStatus_ReadsTheLevelAndTheStatus()
    {
        var discharging = BatteryMonitor.ParseLogitechBatteryStatus([88, 80, 0]);
        Assert.Equal(88, discharging!.Value.Level);
        Assert.False(discharging.Value.Charging);

        // a full battery is reported as 0 with the status "full"
        var full = BatteryMonitor.ParseLogitechBatteryStatus([0, 0, 3]);
        Assert.Equal(100, full!.Value.Level);
        Assert.True(full.Value.Charging);

        // a level of 0 with another status means the device does not say how much is left
        Assert.Null(BatteryMonitor.ParseLogitechBatteryStatus([0, 0, 1]));
    }

    [Theory]
    [InlineData("G502 LIGHTSPEED Wireless Gaming Mouse", "Logitech G502 LIGHTSPEED")]
    [InlineData("K380 Keyboard", "Logitech K380")]
    [InlineData("MX Master 3S", "Logitech MX Master 3S")]
    [InlineData("Logitech G Pro X Superlight 2", "Logitech G Pro X Superlight 2")]
    public void LogitechDeviceName_KeepsTheMarketingName(string raw, string expected)
        => Assert.Equal(expected, BatteryMonitor.LogitechDeviceName(raw));

    [Theory]
    [InlineData(0x00, "keyboard")]
    [InlineData(0x02, "keyboard")]
    [InlineData(0x03, "mouse")]
    [InlineData(0x05, "mouse")]
    [InlineData(0x08, "headphones")]
    [InlineData(0x0B, "controller")]
    [InlineData(0x07, null)]
    public void LogitechKind_KnowsTheDeviceTypes(byte type, string? expected)
        => Assert.Equal(expected, BatteryMonitor.LogitechKind(type));

    /// <summary>A Logitech device that answers like one: the features it has and what it says about them.</summary>
    private sealed class FakeLogitechDevice
    {
        public readonly Dictionary<ushort, byte> Features = new();
        public readonly Dictionary<(byte, byte), byte[]> Answers = new();
        public readonly List<(byte Feature, byte Function)> Asked = [];
        public string? DeviceName;
        /// <summary>Answers nothing at all, like a device that is asleep.</summary>
        public bool Silent;

        public void Has(ushort feature, byte index) => Features[feature] = index;

        public BatteryMonitor.LogitechCall Call => (feature, function, parameters) =>
        {
            Asked.Add((feature, function));
            if (Silent) return null;
            if (feature == BatteryMonitor.LogitechRootFeature && function == BatteryMonitor.LogitechFnRootGetFeature)
            {
                var id = (ushort)((parameters![0] << 8) | parameters[1]);
                return Features.TryGetValue(id, out var index) ? [index] : [(byte)0];
            }
            if (DeviceName is not null && function == BatteryMonitor.LogitechFnNameChunk && parameters is { Length: > 0 })
            {
                var offset = parameters[0];
                return DeviceName.Skip(offset).Take(16).Select(c => (byte)c).ToArray();
            }
            return Answers.TryGetValue((feature, function), out var answer) ? answer : null;
        };
    }

    [Fact]
    public void LogitechFeatureIndex_TellsAnAbsentFeatureFromASilentDevice()
    {
        var device = new FakeLogitechDevice();

        // the device answered: it has no such feature
        Assert.Equal((byte?)0, BatteryMonitor.LogitechFeatureIndex(device.Call, 0x01, 0x1004));
        device.Has(0x1004, 7);
        Assert.Equal((byte?)7, BatteryMonitor.LogitechFeatureIndex(device.Call, 0x01, 0x1004));

        // the device said nothing at all
        var silent = new FakeLogitechDevice { Silent = true };
        Assert.Null(BatteryMonitor.LogitechFeatureIndex(silent.Call, 0x01, 0x1004));
    }

    [Fact]
    public void QueryLogitechDevice_ReadsTheVoltageOfAMouseWithoutAUnifiedBattery()
    {
        var device = new FakeLogitechDevice();
        device.Has(0x1004, 0); // no unified battery
        device.Has(0x1001, 6); // the voltage
        device.Has(0x0005, 3); // the name
        device.Answers[(6, 0x00)] = [0x10, 0x25, 0x00]; // 4133 mV
        device.Answers[(3, 0x00)] = [(byte)"G502 LIGHTSPEED Wireless Gaming Mouse".Length, 0, 0];
        device.Answers[(3, 0x02)] = [0x03]; // a mouse
        device.DeviceName = "G502 LIGHTSPEED Wireless Gaming Mouse";

        var reading = BatteryMonitor.QueryLogitechDevice(0x01, device.Call);

        Assert.Equal(new DeviceBattery("Logitech G502 LIGHTSPEED", 96, "mouse", false), reading);
    }

    [Fact]
    public void QueryLogitechDevice_ReadsTheMeasuredVoltageOfAHeadset()
    {
        var device = new FakeLogitechDevice();
        device.Has(0x1F20, 5); // the measured voltage is all this headset has
        device.Has(0x0005, 3);
        device.Answers[(5, 0x00)] = [0x0F, 0x13, 0x01]; // 3859 mV
        device.Answers[(3, 0x00)] = [(byte)"G535 Wireless Gaming Headset".Length, 0, 0];
        device.Answers[(3, 0x02)] = [0x08];
        device.DeviceName = "G535 Wireless Gaming Headset";

        Assert.Equal(new DeviceBattery("Logitech G535", 60, "headphones", false), BatteryMonitor.QueryLogitechDevice(0xFF, device.Call));

        device.Answers[(5, 0x00)] = [0, 0, 0]; // switched off: the receiver answers without a voltage
        Assert.Null(BatteryMonitor.QueryLogitechDevice(0xFF, device.Call));
    }

    [Fact]
    public void ParseLogitechAdcMeasurement_ReadsTheVoltageAndTheState()
    {
        Assert.Equal((60, false), BatteryMonitor.ParseLogitechAdcMeasurement([0x0F, 0x13, 0x01]));
        Assert.Equal((60, true), BatteryMonitor.ParseLogitechAdcMeasurement([0x0F, 0x13, 0x03]));
        Assert.Equal((100, true), BatteryMonitor.ParseLogitechAdcMeasurement([0x0F, 0x13, 0x07]));
        Assert.Null(BatteryMonitor.ParseLogitechAdcMeasurement([0x0F, 0x13, 0x0F]));
        Assert.Null(BatteryMonitor.ParseLogitechAdcMeasurement([0x00, 0x00, 0x01]));
        Assert.Null(BatteryMonitor.ParseLogitechAdcMeasurement([0x0F, 0x13]));
    }

    [Theory]
    [InlineData(0xFF00, 0x0001, 7, 7, true)]
    [InlineData(0xFF00, 0x0002, 20, 20, true)]
    [InlineData(0xFF00, 0x0004, 32, 32, false)]
    [InlineData(0xFF43, 0x0202, 20, 20, true)]
    [InlineData(0xFF43, 0x0202, 0, 20, false)]
    [InlineData(0x000C, 0x0001, 20, 20, true)]
    [InlineData(0x000C, 0x0001, 0, 5, false)] // the media keys of a keyboard
    [InlineData(0x000C, 0x0001, 2, 20, false)]
    [InlineData(0x0001, 0x0006, 20, 20, false)]
    public void IsLogitechHidppCollection_TakesOnlyTheOnesThatAnswer(int usagePage, int usage, int output, int input, bool expected)
        => Assert.Equal(expected, BatteryMonitor.IsLogitechHidppCollection((ushort)usagePage, (ushort)usage, output, input));

    [Fact]
    public void LogitechIndices_AsksAHeadsetItselfAlsoThroughItsReceiver()
    {
        Assert.Equal([1, 2, 3, 4, 5, 6], BatteryMonitor.LogitechIndices(0xFF00, "USB Receiver"));
        Assert.Equal([0xFF], BatteryMonitor.LogitechIndices(0xFF00, "G502 LIGHTSPEED"));
        Assert.Equal([0xFF], BatteryMonitor.LogitechIndices(0xFF43, "G733 Receiver"));
        Assert.Equal([0xFF], BatteryMonitor.LogitechIndices(0x000C, "USB Receiver"));
    }

    [Fact]
    public void ParseLogitechUnifiedBattery_KeepsAZeroPercentOfAStateOfChargeDevice()
    {
        // a state-of-charge device that really reports 0 % is empty, not low: no level-code fallback
        Assert.Equal((0, false), BatteryMonitor.ParseLogitechUnifiedBattery([0, 2, 0], stateOfCharge: true));
        // and one without a state of charge reads the level code as before
        Assert.Equal((20, false), BatteryMonitor.ParseLogitechUnifiedBattery([0, 2, 0], stateOfCharge: false));
    }

    [Fact]
    public void QueryLogitechDevice_ReadsTheCapabilitiesForTheStateOfCharge()
    {
        var soc = new FakeLogitechDevice();
        soc.Has(0x1004, 7);
        soc.Answers[(7, 0x00)] = [0x0F, 0x02]; // flags bit 0x02: state of charge
        soc.Answers[(7, 0x01)] = [0, 2, 0];
        Assert.Equal(0, BatteryMonitor.QueryLogitechDevice(0x01, soc.Call)!.Level);

        var coded = new FakeLogitechDevice();
        coded.Has(0x1004, 7);
        coded.Answers[(7, 0x00)] = [0x0F, 0x00]; // no state of charge: the level code is the fallback
        coded.Answers[(7, 0x01)] = [0, 2, 0];
        Assert.Equal(20, BatteryMonitor.QueryLogitechDevice(0x01, coded.Call)!.Level);
    }

    [Fact]
    public void QueryLogitechDevice_PrefersTheUnifiedBattery()
    {
        var device = new FakeLogitechDevice();
        device.Has(0x1004, 7);
        device.Answers[(7, 0x00)] = [0x0F, 0x02]; // capabilities: state of charge supported
        device.Answers[(7, 0x01)] = [80, 4, 1]; // 80 %, charging

        var reading = BatteryMonitor.QueryLogitechDevice(0x01, device.Call);

        Assert.Equal(80, reading!.Level);
        Assert.True(reading!.Charging);
        // the voltage is not asked for
        Assert.DoesNotContain(device.Asked, a => a.Feature == 0x06);
    }

    [Fact]
    public void QueryLogitechDevice_HasNothingToShowWithoutABattery()
    {
        var device = new FakeLogitechDevice();
        device.Has(0x1004, 0);
        device.Has(0x1001, 0);
        device.Has(0x1000, 0);

        Assert.Null(BatteryMonitor.QueryLogitechDevice(0x01, device.Call));
    }

    [Fact]
    public void LogitechSweep_KeepsTheDevicesFoundBeforeTheBudgetRanOut()
    {
        var state = new BatteryMonitor.LogitechInterfaceState();
        state.BeginSweep();
        state.Found(0x01); // the first slot answers
        state.SweptTo = 1; // the budget runs out here
        // the next read goes on with the sweep and finds nothing: the device found earlier stays
        state.EndSweep(0);
        Assert.Equal([0x01], state.Indices);

        // a new sweep forgets the answers of the last one
        state.BeginSweep();
        Assert.Empty(state.SweepFound);
    }

    [Fact]
    public void LogitechGaugeIdFollowsTheSlotModelAndKind()
    {
        var mouse = new DeviceBattery("G502", 25, "mouse", false);
        string? Id(DeviceBattery device) => BatteryMonitor.IdentifyLogitech(device, "receiver", 1).SourceKey;
        Assert.NotNull(Id(mouse));
        Assert.Equal(Id(mouse), Id(mouse with { Level = 42, Charging = true }));
        Assert.NotEqual(Id(mouse), Id(mouse with { Name = "G305" }));
        Assert.NotEqual(Id(mouse), Id(mouse with { Kind = "keyboard" }));
        Assert.NotEqual(Id(mouse), BatteryMonitor.IdentifyLogitech(mouse, "receiver", 2).SourceKey);
    }

    [Fact]
    public void QueryLogitechDevice_CachesTheFeatureIndexesAndTheNameBetweenReads()
    {
        var device = new FakeLogitechDevice();
        device.Has(0x1004, 7);
        device.Answers[(7, 0x00)] = [0x0F, 0x02];
        device.Answers[(7, 0x01)] = [80, 4, 0];
        device.Has(0x0005, 8);
        device.Answers[(8, 0x00)] = [(byte)"G502".Length, 0, 0];
        device.Answers[(8, 0x02)] = [0x03]; // a mouse
        device.DeviceName = "G502";
        var cache = new BatteryMonitor.LogitechDeviceCache();

        var first = BatteryMonitor.QueryLogitechDevice(0x01, device.Call, cache);

        var rootAsked = device.Asked.Count(a => a.Feature == BatteryMonitor.LogitechRootFeature && a.Function == BatteryMonitor.LogitechFnRootGetFeature);
        Assert.True(rootAsked > 0);
        Assert.Equal(80, first!.Level);
        Assert.Equal("Logitech G502", first.Name);
        Assert.Equal("mouse", first.Kind);

        var second = BatteryMonitor.QueryLogitechDevice(0x01, device.Call, cache);

        Assert.Equal(first, second);
        Assert.Equal(rootAsked, device.Asked.Count(a => a.Feature == BatteryMonitor.LogitechRootFeature && a.Function == BatteryMonitor.LogitechFnRootGetFeature));
        Assert.Equal(2, device.Asked.Count(a => a.Feature == 7 && a.Function == 0x01)); // the status is still asked every read
    }

    [Fact]
    public void LogitechSweep_KeepsTheSlotWhosePingTheBudgetCutShort()
    {
        byte[] indices = [1, 2, 3, 4];
        var state = new BatteryMonitor.LogitechInterfaceState();
        state.BeginSweep();
        var swept = BatteryMonitor.LogitechSweep(state, indices, 0, index => index == 2
            ? BatteryMonitor.LogitechPingOutcome.Cut
            : BatteryMonitor.LogitechPingOutcome.Answer, () => false);
        Assert.Equal(1, swept); // the cursor stays on the slot the budget cut short
        Assert.Equal([1], state.SweepFound);
        state.SweptTo = swept;
        var done = BatteryMonitor.LogitechSweep(state, indices, state.SweptTo, _ => BatteryMonitor.LogitechPingOutcome.Answer, () => false);
        Assert.Equal(4, done);
        Assert.Equal([1, 2, 3, 4], state.SweepFound);
    }

    [Fact]
    public void BatteryScan_WaitsForEveryEnabledReaderEvenWhenTheResultIsEmpty()
    {
        using var monitor = new BatteryMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<BatteryMonitor>.Instance);
        Assert.Empty(monitor.Snapshot(individual: true));
        Assert.False(monitor.Scanned);

        var receiver = new TaskCompletionSource();
        monitor.TrackFirstScan(Task.CompletedTask, null, receiver.Task);
        Assert.False(monitor.Scanned);
        receiver.SetResult();
        Assert.True(monitor.Scanned);
        Assert.Empty(monitor.Snapshot(individual: true));

        // Later refreshes do not turn a completed empty scan back into a loading state.
        monitor.TrackFirstScan(new TaskCompletionSource().Task);
        Assert.True(monitor.Scanned);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InitialBatteryScanWaitsForReceiverDiscoveryButStopsAfterThreePasses(bool completesOnSecondPass)
    {
        using var monitor = new BatteryMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<BatteryMonitor>.Instance);
        monitor.ObserveLogitechDiscovery(false);
        monitor.TrackFirstScan(Task.CompletedTask);
        Assert.False(monitor.Scanned);

        monitor.ObserveLogitechDiscovery(completesOnSecondPass);
        Assert.Equal(completesOnSecondPass, monitor.Scanned);
        monitor.ObserveLogitechDiscovery(false);
        Assert.True(monitor.Scanned);
        monitor.ObserveLogitechDiscovery(false);
        Assert.True(monitor.Scanned);
    }

    [Fact]
    public void LogitechEnabled_IsOffWithoutTheSetting()
        => Assert.False(new BatteryMonitor(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BatteryMonitor>.Instance).LogitechEnabled);

    [Fact]
    public void LogitechStopped_StopsTheScanWhenTheSettingIsTurnedOff()
    {
        // a scan that does not watch the setting is never stopped
        Assert.False(BatteryMonitor.LogitechStopped(null));
        Assert.False(BatteryMonitor.LogitechStopped(() => true));
        // turned off while the scan runs: no more requests
        Assert.True(BatteryMonitor.LogitechStopped(() => false));
    }

    [Fact]
    public void DisambiguateLogitechNames_TellsTwoDevicesOfTheSameModelApart()
    {
        var readings = new List<DeviceBattery>
        {
            new("G502 LIGHTSPEED", 10, "mouse", null),
            new("G502 LIGHTSPEED", 90, "mouse", null),
            new("MX Master", 50, "mouse", null),
        };

        BatteryMonitor.DisambiguateLogitechNames(readings);

        Assert.Equal("G502 LIGHTSPEED", readings[0].Name);
        Assert.Equal("G502 LIGHTSPEED (2)", readings[1].Name);
        Assert.Equal("MX Master", readings[2].Name);
    }

    [Fact]
    public void TwoLogitechDevicesOfTheSameModel_BothReachTheWidget()
    {
        var readings = new List<DeviceBattery>
        {
            new("G502 LIGHTSPEED", 10, "mouse", null),
            new("G502 LIGHTSPEED", 90, "mouse", null),
        };

        BatteryMonitor.DisambiguateLogitechNames(readings);
        var merged = BatteryMonitor.MergeRazerIntoBluetooth([], readings);

        // the merge keeps one reading per name: the devices have to be told apart before it
        Assert.Equal(2, merged.Count);
    }

    // what the widget lists after one scan, with nothing on Bluetooth
    private static List<DeviceBattery> LogitechListed(List<DeviceBattery> fresh, Dictionary<string, (DeviceBattery Reading, long At)> seen, long now) =>
        BatteryMonitor.AddKept(fresh, BatteryMonitor.LogitechKeepRecent(fresh, seen, now));

    [Fact]
    public void LogitechKeepRecent_KeepsTheLastReadingOfADeviceThatStoppedAnswering()
    {
        var seen = new Dictionary<string, (DeviceBattery Reading, long At)>();
        var mouse = new DeviceBattery("MX Master 3S", 55, "mouse", false);
        var keyboard = new DeviceBattery("MX Keys S", 30, "keyboard", false);

        Assert.Equal(2, LogitechListed([mouse, keyboard], seen, 0).Count);

        // the keyboard went to sleep: it stays, with its last level
        var next = LogitechListed([mouse with { Level = 54 }], seen, 20_000);
        Assert.Equal(2, next.Count);
        Assert.Equal(54, next.Single(d => d.Name == "MX Master 3S").Level);
        Assert.Equal(30, next.Single(d => d.Name == "MX Keys S").Level);

        // a scan that finds nothing does not empty the widget either
        Assert.Equal(2, LogitechListed([], seen, 40_000).Count);
    }

    [Fact]
    public void LogitechKeepRecent_ForgetsADeviceThatStaysSilentTooLong()
    {
        var seen = new Dictionary<string, (DeviceBattery Reading, long At)>();
        LogitechListed([new DeviceBattery("MX Keys S", 30, "keyboard", false)], seen, 0);

        Assert.Single(LogitechListed([], seen, BatteryMonitor.LogitechKeepMs));
        Assert.Empty(LogitechListed([], seen, BatteryMonitor.LogitechKeepMs + 1));
        Assert.Empty(seen);
    }

    [Fact]
    public void LogitechKeepRecent_KeepsASleepingDeviceForHoursWhileItsReceiverIsPluggedIn()
    {
        const string bolt = @"\\?\hid#vid_046d&pid_c548&mi_02&col02#1";
        var seen = new Dictionary<string, (DeviceBattery Reading, long At)>();
        var mouse = BatteryMonitor.IdentifyLogitech(new("MX Anywhere 3S", 45, "mouse", false), bolt, 2);
        List<DeviceBattery> Kept(long now, params string[] paths) =>
            BatteryMonitor.LogitechKeepRecent([], seen, now, d => BatteryMonitor.LogitechPlugged(d, paths));

        BatteryMonitor.LogitechKeepRecent([mouse], seen, 0);
        Assert.Equal(mouse, Assert.Single(Kept(3 * 60 * 60_000, bolt.ToUpperInvariant())));
        // another receiver, or none: as before
        Assert.Empty(Kept(3 * 60 * 60_000, bolt + "0"));

        BatteryMonitor.LogitechKeepRecent([mouse], seen, 0);
        Assert.Empty(Kept(BatteryMonitor.LogitechKeepPluggedMs + 1, bolt));
    }

    [Fact]
    public void LogitechKeepRecent_DoesNotKeepTheNumberedTwinOfAnIdenticalDevice()
    {
        var seen = new Dictionary<string, (DeviceBattery Reading, long At)>();
        // while both answer, both are listed
        Assert.Equal([("G502", 10), ("G502 (2)", 90)],
            LogitechListed([new("G502", 10, "mouse", null), new("G502 (2)", 90, "mouse", null)], seen, 0).Select(d => (d.Name, (int)d.Level)));

        // only the second one answers and is now named "G502": no stale "G502 (2)" next to it
        var next = LogitechListed([new("G502", 89, "mouse", null)], seen, 20_000);

        Assert.Equal(89, Assert.Single(next).Level);
    }

    [Fact]
    public void AKeptLogitechReadingNeverReplacesACurrentBluetoothOne()
    {
        var seen = new Dictionary<string, (DeviceBattery Reading, long At)>();
        LogitechListed([new("MX Keys S", 80, "keyboard", false)], seen, 0);

        // the keyboard went over to Bluetooth, which gives no charging state: its reading is the current one
        var kept = BatteryMonitor.LogitechKeepRecent([], seen, 20_000);
        Assert.Equal(80, Assert.Single(kept).Level);
        Assert.Equal(70, Assert.Single(BatteryMonitor.AddKept([new("mx keys s", 70, "keyboard", null)], kept)).Level);
    }

    [Fact]
    public void LogitechKeepRecent_DoesNotKeepADeviceThatHasNotSaidItsName()
    {
        var seen = new Dictionary<string, (DeviceBattery Reading, long At)>();
        Assert.Single(LogitechListed([new(BatteryMonitor.LogitechUnnamed, 60, "other", null)], seen, 0));

        // the next scan has its name: one device, not two
        Assert.Equal("MX Keys S", Assert.Single(LogitechListed([new("MX Keys S", 60, "keyboard", null)], seen, 20_000)).Name);
    }
}
