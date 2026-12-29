using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The "packaged" marker a package manager puts next to the agent (#1934): its name is read from the first line, anything
/// unusable is "unknown", and a packaged agent never updates itself, whatever folder it runs from.
/// </summary>
public class PackageMarkerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "phonebox-marker-" + Guid.NewGuid().ToString("N"));

    public PackageMarkerTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string? ReadWith(string content)
    {
        File.WriteAllText(Path.Combine(_root, PackageMarker.FileName), content);
        return PackageMarker.Read(_root);
    }

    [Fact]
    public void WithoutTheMarkerTheAgentIsNotPackaged() => Assert.Null(PackageMarker.Read(_root));

    [Fact]
    public void AFolderNamedLikeTheMarkerIsNotAMarker()
    {
        Directory.CreateDirectory(Path.Combine(_root, PackageMarker.FileName));
        Assert.Null(PackageMarker.Read(_root));
    }

    [Theory]
    [InlineData("apt", "apt")]
    [InlineData("apt\n", "apt")]
    [InlineData("dnf\r\n", "dnf")]                 // written on Windows
    [InlineData("  pacman  \nsecond line", "pacman")] // only the first line counts
    [InlineData("nix-env", "nix-env")]
    [InlineData("rpm-ostree2", "rpm-ostree2")]
    [InlineData("abcdefghijklmnopqrstuvwxyz012345", "abcdefghijklmnopqrstuvwxyz012345")] // 32, the longest name
    public void TheManagersNameComesFromTheFirstLine(string content, string expected) => Assert.Equal(expected, ReadWith(content));

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("\napt")]                              // the name must be on the first line
    [InlineData("APT")]                                // lowercase only
    [InlineData("apt get")]
    [InlineData("apt_get")]
    [InlineData("apt/../../etc")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("pacmän")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456")] // 33
    public void AMarkerWithoutAUsableNameStillMeansPackaged(string content) =>
        Assert.Equal(PackageMarker.Unknown, ReadWith(content));

    [Fact]
    public void AVeryLongFirstLineIsNotReadWhole() =>
        Assert.Equal(PackageMarker.Unknown, ReadWith(new string('a', 10_000_000)));

    [Fact]
    public void ANameFollowedByLongPaddingAndJunkIsUnknown()
    {
        Assert.Equal(PackageMarker.Unknown, ReadWith("   apt" + new string(' ', 80) + "junk\n"));
        Assert.Equal(PackageMarker.Unknown, ReadWith("apt" + new string(' ', 80) + "\n"));
    }

    [Fact]
    public void AByteOrderMarkIsNotPartOfTheName()
    {
        File.WriteAllBytes(Path.Combine(_root, PackageMarker.FileName), [0xEF, 0xBB, 0xBF, (byte)'a', (byte)'p', (byte)'t']);
        Assert.Equal("apt", PackageMarker.Read(_root));
    }

    [Theory]
    [InlineData(null, true, false, true)]       // setup or the zip, in the install folder
    [InlineData(null, false, true, true)]       // PhoneBox.app
    [InlineData(null, false, false, false)]     // a copy somewhere else (#497)
    [InlineData("apt", false, false, false)]    // /usr/lib/phonebox
    [InlineData("pacman", true, false, false)]  // packaged, even if XDG_DATA_HOME points the install folder at it
    [InlineData("unknown", false, true, false)]
    public void APackagedAgentNeverUpdatesItself(string? managedBy, bool installed, bool inBundle, bool expected) =>
        Assert.Equal(expected, UpdateService.CanUpdate(managedBy, installed, inBundle));

    [Fact]
    public void TheTestAgentIsNotPackaged() => Assert.Null(PackageMarker.ManagedBy);

    [Fact]
    public void APackagedAgentSkipsInstallOldCleanupButCleansOldDownloads()
    {
        var installDir = Path.Combine(_root, "install");
        var downloadsDir = Path.Combine(_root, "downloads");
        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(downloadsDir);

        var current = Path.Combine(installDir, "PhoneBoxAgent.exe");
        var oldCopy = current + ".old";
        var orphanOld = Path.Combine(installDir, "missing.dll.old");
        File.WriteAllText(current, "new");
        File.WriteAllText(oldCopy, "prev");
        File.WriteAllText(orphanOld, "orphan");

        var staleDownload = Path.Combine(downloadsDir, "PhoneBox-old.apk");
        var boundaryDownload = Path.Combine(downloadsDir, "PhoneBox-boundary.apk");
        var freshDownload = Path.Combine(downloadsDir, "PhoneBox-fresh.apk");
        var staleSubDir = Path.Combine(downloadsDir, "extracted-old");
        Directory.CreateDirectory(staleSubDir);
        File.WriteAllText(Path.Combine(staleSubDir, "nested.txt"), "old");
        File.WriteAllText(staleDownload, "old");
        File.WriteAllText(boundaryDownload, "boundary");
        File.WriteAllText(freshDownload, "fresh");
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(staleDownload, now.AddDays(-8));
        File.SetLastWriteTimeUtc(boundaryDownload, now.AddDays(-7));
        File.SetLastWriteTimeUtc(freshDownload, now.AddDays(-1));
        Directory.SetLastWriteTimeUtc(staleSubDir, now.AddDays(-8));

        var restored = UpdateService.CleanupOldFiles(installDir, downloadsDir, managedBy: "apt", nowUtc: now);

        Assert.Empty(restored);
        Assert.True(File.Exists(oldCopy));
        Assert.True(File.Exists(orphanOld));
        Assert.False(File.Exists(staleDownload));
        Assert.False(Directory.Exists(staleSubDir));
        Assert.True(File.Exists(boundaryDownload));
        Assert.True(File.Exists(freshDownload));

        // unpackaged agents still tidy .old copies and restore missing ones
        var unpackagedRestored = UpdateService.CleanupOldFiles(installDir, downloadsDir, managedBy: null, nowUtc: now);
        Assert.Equal([Path.Combine(installDir, "missing.dll")], unpackagedRestored);
        Assert.False(File.Exists(oldCopy));
        Assert.False(File.Exists(orphanOld));
        Assert.True(File.Exists(Path.Combine(installDir, "missing.dll")));
        Assert.True(File.Exists(boundaryDownload));
        Assert.True(File.Exists(freshDownload));
    }
}
