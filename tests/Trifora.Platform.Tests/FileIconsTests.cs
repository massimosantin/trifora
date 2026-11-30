using Trifora.Platform.Linux;

namespace Trifora.Platform.Tests;

/// <summary>The Linux desktops' types and icon themes, on a made-up system that every system can read.</summary>
public sealed class FreedesktopIconsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "trifora-icons-" + Guid.NewGuid().ToString("N"));
    private string Data => Path.Combine(_root, "share");
    private string ThemesDir => Path.Combine(Data, "icons");

    public FreedesktopIconsTests()
    {
        Write("share/mime/globs2", """
            # made by hand
            80:text/html:*.html
            50:application/gzip:*.gz
            50:application/x-compressed-tar:*.tar.gz
            50:text/x-makefile:Makefile:cs
            50:text/x-readme:README*
            50:text/x-python:*.py
            50:image/png:*.png
            50:text/plain:*.txt
            50:text/x-csrc:*.c:cs
            50:text/x-c++src:*.C:cs
            50:application/x-troff-man:*.[1-9]
            """);
        Write("share/mime/generic-icons", "application/x-compressed-tar:package-x-generic\ntext/x-python:text-x-script\n");
        Write("share/mime/icons", "text/html:text-html-special\n");
        Write("share/icons/Mine/index.theme", """
            [Icon Theme]
            Name=Mine
            Inherits=Parent
            Directories=16x16/mimetypes,16x16@2x/mimetypes,48x48/mimetypes,16x16/places,scalable/places

            [16x16/mimetypes]
            Size=16
            Type=Fixed

            [16x16@2x/mimetypes]
            Size=16
            Scale=2
            Type=Fixed

            [48x48/mimetypes]
            Size=48
            Type=Fixed

            [16x16/places]
            Size=16
            Type=Fixed

            [scalable/places]
            Size=16
            MinSize=8
            MaxSize=512
            Type=Scalable
            """);
        Write("share/icons/Parent/index.theme", """
            [Icon Theme]
            Name=Parent
            Directories=32x32/mimetypes

            [32x32/mimetypes]
            Size=32
            Type=Fixed
            """);
        Write("share/icons/hicolor/index.theme", "[Icon Theme]\nName=Hicolor\nDirectories=16x16/mimetypes\n\n[16x16/mimetypes]\nSize=16\nType=Fixed\n");
        foreach (var file in new[]
        {
            "Mine/16x16/mimetypes/text-x-generic.png", "Mine/16x16@2x/mimetypes/text-x-generic.png", "Mine/48x48/mimetypes/text-x-generic.png",
            "Mine/16x16/mimetypes/package-x-generic.png", "Mine/16x16/mimetypes/text-html-special.png",
            "Mine/16x16/places/folder.png", "Mine/scalable/places/folder-documents.svg",
            "Parent/32x32/mimetypes/image-png.png", "Parent/32x32/mimetypes/application-octet-stream.png",
            "hicolor/16x16/mimetypes/text-x-python.png", "hicolor/16x16/mimetypes/application-x-executable.png",
        })
        {
            Write("share/icons/" + file, "png");
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    private MimeDatabase Mime() => MimeDatabase.Load([Data]);

    private FreedesktopIcons Desktop(bool svg = false) => new(
        Mime, () => new IconThemes("Mine", [ThemesDir], svg), "/home/me",
        new Dictionary<string, string> { ["DOCUMENTS"] = "/home/me/Documenti", ["DESKTOP"] = "/home/me" },
        svg ? (file, pixels) => new SystemIcon(file + "@" + pixels, Width: pixels, Height: pixels, Bgra: new byte[pixels * pixels * 4]) : null);

    private string? Icon(string name, bool directory = false, int pixels = 16, string? path = null, bool svg = false) =>
        Desktop(svg).Load(new IconSubject(path ?? "/home/me/" + name, name, directory, OnDisk: path is not null || directory), pixels)?.Identity.Replace('/', Path.DirectorySeparatorChar);

    private string File_(string relative) => Path.Combine(ThemesDir, relative.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void Names_say_the_type_the_longest_pattern_and_the_heaviest_winning()
    {
        var mime = Mime();
        Assert.Equal("application/x-compressed-tar", mime.TypeOf("backup.tar.gz"));
        Assert.Equal("application/gzip", mime.TypeOf("notes.gz"));
        Assert.Equal("text/html", mime.TypeOf("INDEX.HTML"));
        Assert.Equal("text/x-makefile", mime.TypeOf("Makefile"));
        Assert.Null(mime.TypeOf("makefile"));
        Assert.Equal("text/x-readme", mime.TypeOf("README.md.old"));
        Assert.Equal("application/x-troff-man", mime.TypeOf("ls.1"));
        Assert.Equal("text/x-csrc", mime.TypeOf("main.c"));
        Assert.Equal("text/x-c++src", mime.TypeOf("main.C"));
        Assert.Null(mime.TypeOf("LICENSE"));
        Assert.Null(mime.TypeOf(".bashrc"));
    }

    [Fact]
    public void A_type_is_drawn_with_its_own_icon_else_its_generic_one()
    {
        Assert.Equal(["text-html-special", "text-html", "text-x-generic"], Mime().IconNames("text/html"));
        Assert.Equal(["application-x-compressed-tar", "package-x-generic", "application-x-generic"], Mime().IconNames("application/x-compressed-tar"));
    }

    [Fact]
    public void Icons_come_from_the_theme_its_parents_and_hicolor_the_theme_first()
    {
        Assert.Equal(File_("Mine/16x16/mimetypes/text-html-special.png"), Icon("page.html"));
        Assert.Equal(File_("Mine/16x16/mimetypes/package-x-generic.png"), Icon("backup.tar.gz"));
        Assert.Equal(File_("Parent/32x32/mimetypes/image-png.png"), Icon("photo.png"));
        // The theme's generic text icon wins over hicolor's particular one, as the desktops do.
        Assert.Equal(File_("Mine/16x16/mimetypes/text-x-generic.png"), Icon("tool.py"));
        // A name that says nothing, away from the disk: unknown data.
        Assert.Equal(File_("Parent/32x32/mimetypes/application-octet-stream.png"), Icon("blob", path: null));
    }

    [Fact]
    public void The_size_and_scale_asked_for_are_found_else_the_nearest()
    {
        Assert.Equal(File_("Mine/16x16@2x/mimetypes/text-x-generic.png"), Icon("a.txt", pixels: 32));
        Assert.Equal(File_("Mine/48x48/mimetypes/text-x-generic.png"), Icon("a.txt", pixels: 48));
        Assert.Equal(File_("Mine/16x16/mimetypes/text-x-generic.png"), Icon("a.txt", pixels: 20));
    }

    [Fact]
    public void The_usual_folders_have_their_own_icon_drawn_when_svg_can_be()
    {
        Assert.Equal(File_("Mine/16x16/places/folder.png"), Icon("Documenti", directory: true));
        Assert.Equal(File_("Mine/scalable/places/folder-documents.svg") + "@16", Icon("Documenti", directory: true, svg: true));
        Assert.Equal(File_("Mine/16x16/places/folder.png"), Icon("Altro", directory: true, svg: true));
        var icons = Desktop();
        Assert.Equal("d:folder-documents", icons.Key(new IconSubject("/home/me/Documenti/", "Documenti", true, true)));
        Assert.Equal("d:user-home", icons.Key(new IconSubject("/home/me", "me", true, true)));
        Assert.Equal("d:folder", icons.Key(new IconSubject("/home/me/Documenti", "Documenti", true, OnDisk: false)));
    }

    [Fact]
    public void A_file_whose_name_says_nothing_is_looked_into()
    {
        Directory.CreateDirectory(Path.Combine(_root, "files"));
        var text = Path.Combine(_root, "files", "LICENSE");
        File.WriteAllText(text, "Permission is hereby granted, free of charge…\n");
        var script = Path.Combine(_root, "files", "build");
        File.WriteAllText(script, "#!/bin/sh\necho hi\n");
        var data = Path.Combine(_root, "files", "blob");
        File.WriteAllBytes(data, [0, 1, 2, 3, 0xff]);

        Assert.Equal("text/plain", MimeDatabase.Sniff(text));
        Assert.Equal("application/x-shellscript", MimeDatabase.Sniff(script));
        Assert.Equal(MimeDatabase.Unknown, MimeDatabase.Sniff(data));
        var icons = Desktop();
        Assert.Equal("?" + text, icons.Key(new IconSubject(text, "LICENSE", false, true)));
        Assert.Equal(File_("Mine/16x16/mimetypes/text-x-generic.png"), Icon("LICENSE", path: text));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(data, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Assert.Equal("application/x-executable", MimeDatabase.Sniff(data));
        }
    }

    [Fact]
    public void Kinds_share_a_key_and_files_on_servers_are_known_by_name()
    {
        var icons = Desktop();
        Assert.Equal(icons.Key(new IconSubject("/a/x.py", "x.py", false, true)), icons.Key(new IconSubject("sftp://h/y.py", "y.py", false, false)));
        Assert.Equal("m:" + MimeDatabase.Unknown, icons.Key(new IconSubject("sftp://h/LICENSE", "LICENSE", false, false)));
    }
}

/// <summary>The icons of the system the tests run on.</summary>
public class SystemFileIconsTests
{
    private static IFileIcons Icons => CurrentPlatform.Instance.FileIcons;

    [Fact]
    public void Files_of_a_kind_share_an_icon_and_folders_have_one()
    {
        var a = new IconSubject(Path.Combine(Path.GetTempPath(), "a.txt"), "a.txt", false, false);
        var b = new IconSubject(Path.Combine(Path.GetTempPath(), "b.txt"), "b.txt", false, false);
        Assert.Equal(Icons.Key(a), Icons.Key(b));
        Assert.NotEqual(Icons.Key(a), Icons.Key(new IconSubject("x", "x.pdf", false, false)));
        Assert.NotEqual(Icons.Key(a), Icons.Key(new IconSubject(Path.GetTempPath(), "tmp", true, false)));
    }

    [Fact]
    public void The_system_gives_icons_for_a_text_file_and_a_folder()
    {
        if (OperatingSystem.IsLinux() && !Directory.Exists("/usr/share/icons/hicolor"))
        {
            Assert.Skip("No icon theme on this system.");
        }
        foreach (var subject in new[]
        {
            new IconSubject("notes.txt", "notes.txt", false, false),
            new IconSubject(Path.GetTempPath(), "tmp", true, true),
        })
        {
            var icon = Icons.Load(subject, 32);
            Assert.NotNull(icon);
            Assert.True(icon.File is not null && File.Exists(icon.File) || icon.Png is { Length: > 0 }
                || icon.Bgra is { } bgra && bgra.Length == icon.Width * icon.Height * 4 && icon.Width > 0,
                $"An icon without a picture: {icon.Identity}");
            if (icon.Png is { } png)
            {
                Assert.Equal((byte)0x89, png[0]);
            }
        }
    }
}
