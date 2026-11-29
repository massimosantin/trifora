namespace Trifora.Core.Tests;

/// <summary>
/// Ported from Bifora's <c>ChecksumTests.swift</c>. Its <c>AgentTests</c>
/// (agent presets, the folder an agent starts in, the terminal script) test
/// wave-3 features and are not ported here.
/// </summary>
public class ChecksumTests
{
    [Fact]
    public void Computes_the_known_values()
    {
        using var box = new Sandbox();
        box.File("abc.txt", "abc");
        box.File("empty.txt", "");
        var abc = Checksum.Compute(box.PathOf("abc.txt"));
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", abc[ChecksumAlgorithm.Md5]);
        Assert.Equal("a9993e364706816aba3e25717850c26c9cd0d89d", abc[ChecksumAlgorithm.Sha1]);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", abc[ChecksumAlgorithm.Sha256]);
        Assert.StartsWith("ddaf35a193617aba", abc[ChecksumAlgorithm.Sha512], StringComparison.Ordinal);
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            Checksum.Compute(box.PathOf("empty.txt"))[ChecksumAlgorithm.Sha256]);

        // Larger than one piece, with progress.
        var big = box.PathOf("big.bin");
        File.WriteAllBytes(big, Enumerable.Repeat((byte)7, 3 << 20).ToArray());
        long seen = 0;
        Checksum.Compute(big, progress: read => seen = read);
        Assert.Equal(3 << 20, seen);
        Assert.Throws<OperationCanceledException>(() => Checksum.Compute(big, shouldStop: () => true));
    }

    [Fact]
    public void Compares_written_checksums()
    {
        Assert.True(Checksum.Matches("900150983CD24FB0D6963F7D28E17F72", "900150983cd24fb0d6963f7d28e17f72"));
        Assert.True(Checksum.Matches(" 9001 5098 3cd2 4fb0d6963f7d28e17f72 ", "900150983cd24fb0d6963f7d28e17f72"));
        Assert.False(Checksum.Matches("", ""));
        Assert.False(Checksum.Matches("abc", "abd"));
        Assert.Equal(ChecksumAlgorithm.Sha256, ChecksumAlgorithms.Of(new string('a', 64)));
        Assert.Null(ChecksumAlgorithms.Of("abc"));
    }

    [Fact]
    public void Reads_and_writes_checksum_files()
    {
        var sha = string.Concat(Enumerable.Repeat("ab", 32));
        var md5 = string.Concat(Enumerable.Repeat("cd", 16));
        var text = $"""
            # made by hand
            {sha}  release/app.zip
            {md5} *notes.txt
            SHA256 (My File.dmg) = {sha.ToUpperInvariant()}
            MD5 (x) = not-a-hash
            garbage line

            """;
        Assert.Equal(
        [
            new ChecksumFile.Line(sha, "release/app.zip", ChecksumAlgorithm.Sha256),
            new ChecksumFile.Line(md5, "notes.txt", ChecksumAlgorithm.Md5),
            new ChecksumFile.Line(sha, "My File.dmg", ChecksumAlgorithm.Sha256),
        ], ChecksumFile.Parse(text));
        Assert.Equal($"{md5}  a.txt\n", ChecksumFile.Text([("a.txt", md5)]));
        Assert.True(ChecksumFile.IsChecksumFile("app.zip.sha256"));
        Assert.True(ChecksumFile.IsChecksumFile("SHA256SUMS"));
        Assert.False(ChecksumFile.IsChecksumFile("main.swift"));
    }

    [Fact]
    public void Changes_the_executable_bits()
    {
        Assert.Equal(Convert.ToInt32("755", 8), FileUtilities.ExecutableMode(Convert.ToInt32("644", 8), executable: true));
        Assert.Equal(Convert.ToInt32("700", 8), FileUtilities.ExecutableMode(Convert.ToInt32("600", 8), executable: true));
        Assert.Equal(Convert.ToInt32("644", 8), FileUtilities.ExecutableMode(Convert.ToInt32("755", 8), executable: false));
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no executable bit.");
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        using var box = new Sandbox();
        var a = box.File("a.sh");
        var b = box.File("b.sh");
        File.SetUnixFileMode(a, (UnixFileMode)Convert.ToInt32("644", 8));
        File.SetUnixFileMode(b, (UnixFileMode)Convert.ToInt32("755", 8));
        int Mode(string path) => (int)File.GetUnixFileMode(path);
        // One is not executable: both become so; then both stop being.
        Assert.True(FileUtilities.ToggleExecutable([a, b]));
        Assert.Equal(Convert.ToInt32("755", 8), Mode(a));
        Assert.False(FileUtilities.ToggleExecutable([a, b]));
        Assert.Equal(Convert.ToInt32("644", 8), Mode(a));
        Assert.Equal(Convert.ToInt32("644", 8), Mode(b));
    }

    [Fact]
    public void Finds_relative_paths()
    {
        static string Native(string path) => path.Replace('/', Path.DirectorySeparatorChar);
        static string RelativePath(string target, string from) => FileUtilities.RelativePath(Native(target), Native(from));
        Assert.Equal(Native("../lib/a.txt"), RelativePath("/work/lib/a.txt", "/work/bin"));
        Assert.Equal("a.txt", RelativePath("/work/a.txt", "/work"));
        Assert.Equal(".", RelativePath("/work", "/work"));
        Assert.Equal(Native("../../../other/x"), RelativePath("/other/x", "/work/deep/er"));
    }
}
