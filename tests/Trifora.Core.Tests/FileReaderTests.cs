using Trifora.Core;

namespace Trifora.Core.Tests;

public sealed class FileReaderTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "trifora-reader-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Reads_across_pieces_and_stops_where_the_file_ends()
    {
        var bytes = Enumerable.Range(0, 200_000).Select(i => (byte)(i % 251)).ToArray();
        File.WriteAllBytes(_file, bytes);
        var reader = new FileReader(_file);
        Assert.Equal(bytes[65_530..65_600], reader.Bytes(65_530, 65_600));
        Assert.Equal(bytes[199_990..], reader.Bytes(199_990, 210_000));
        Assert.Empty(reader.Bytes(300_000, 300_010));
    }

    [Fact]
    public void Sees_what_was_added_once_told_to_forget()
    {
        File.WriteAllText(_file, "one\n");
        var reader = new FileReader(_file);
        Assert.Equal("one\n"u8.ToArray(), reader.Bytes(0, 100));
        File.AppendAllText(_file, "two\n");
        reader.Forget(4);
        Assert.Equal("one\ntwo\n"u8.ToArray(), reader.Bytes(0, 100));
    }
}
