#if WINDOWS
using Windows.Storage.Streams;
using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class RemoteArtworkWindowsTests
{
    [Fact]
    public async Task ReadsTheSelectedWindowsThumbnailStream()
    {
        using var source = new InMemoryRandomAccessStream();
        byte[] bytes = [255, 216, 255, 1, 2, 3];
        using var output = source.AsStreamForWrite();
        await output.WriteAsync(bytes);
        await output.FlushAsync();
        Assert.Equal((ulong)bytes.Length, source.Size);
        source.Seek(0);
        var thumbnail = RandomAccessStreamReference.CreateFromStream(source);
        Assert.Equal(bytes, await WindowsDeckNative.ReadThumbnail(thumbnail, default));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(RemoteCovers.MaxBytes + 1)]
    public async Task IgnoresEmptyOrOversizedWindowsThumbnails(int size)
    {
        using var source = new InMemoryRandomAccessStream { Size = (ulong)size };
        var thumbnail = RandomAccessStreamReference.CreateFromStream(source);
        Assert.Null(await WindowsDeckNative.ReadThumbnail(thumbnail, default));
    }
}
#endif
