// Writes THIRD-PARTY-NOTICES.md: the notices of what Trifora ships, as
// Bifora's THIRD-PARTY-NOTICES.md does for Sparkle and Solarized. Every
// package under src/ with its transitive dependencies, grouped by whose it
// is, with its copyright line; then the licence texts. What is not a
// package (Solarized's colours, Lucide's icons) is written here by hand. The file goes inside
// the packages and opens from Help → Acknowledgements.
//
//   dotnet run Scripts/make-notices.cs
//
// Run it after adding or updating a package (and `dotnet restore`); the
// licence check (Scripts/check-licenses.cs) says whether a licence is allowed.

#:property PublishAot=false

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

var root = FindRoot();
var packagesFolder = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

var listing = Run("dotnet", $"list \"{Path.Combine(root, "Trifora.slnx")}\" package --include-transitive --format json");
using var json = JsonDocument.Parse(listing);
var packages = new SortedSet<(string Id, string Version)>();
foreach (var project in json.RootElement.GetProperty("projects").EnumerateArray())
{
    var path = project.GetProperty("path").GetString()!.Replace('\\', '/');
    if (!path.Contains("/src/", StringComparison.Ordinal) || !project.TryGetProperty("frameworks", out var frameworks))
    {
        continue;
    }
    foreach (var framework in frameworks.EnumerateArray())
    {
        foreach (var group in new[] { "topLevelPackages", "transitivePackages" })
        {
            if (framework.TryGetProperty(group, out var list))
            {
                foreach (var package in list.EnumerateArray())
                {
                    packages.Add((package.GetProperty("id").GetString()!, package.GetProperty("resolvedVersion").GetString()!));
                }
            }
        }
    }
}

// Packages of the same owner and licence go together: Avalonia's, SkiaSharp's…
var groups = new SortedDictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
foreach (var (id, version) in packages)
{
    var lower = id.ToLowerInvariant();
    var folder = Path.Combine(packagesFolder, lower, version.ToLowerInvariant());
    var metadata = XDocument.Load(Path.Combine(folder, lower + ".nuspec")).Descendants().First(e => e.Name.LocalName == "metadata");
    string Text(string name) => metadata.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
    var licenseElement = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "license");
    string license;
    string? licenseFile = null;
    if (licenseElement?.Attribute("type")?.Value == "file")
    {
        licenseFile = Path.Combine(folder, licenseElement.Value.Trim());
        license = "licence file";
    }
    else
    {
        license = licenseElement?.Value.Trim() ?? "see the project";
    }
    var copyright = Text("copyright");
    if (copyright.Length == 0)
    {
        copyright = "Copyright (c) " + Text("authors");
    }
    else if (!copyright.Contains("opyright", StringComparison.Ordinal) && !copyright.Contains('©'))
    {
        copyright = "Copyright (c) " + copyright;
    }
    var site = Text("projectUrl");
    if (site.Length == 0)
    {
        site = Text("repository");
    }
    var key = copyright + "|" + license;
    if (!groups.TryGetValue(key, out var entry))
    {
        groups[key] = entry = new Group(copyright, license, licenseFile, CleanUrl(site));
    }
    entry.Packages.Add($"{id} {version}");
    // The notices a package carries of what it holds (XTerm.NET's of xterm.js…) go with it.
    foreach (var notice in Directory.EnumerateFiles(folder)
        .Where(f => Path.GetFileName(f).StartsWith("THIRD-PARTY-NOTICES", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(f).StartsWith("NOTICE", StringComparison.OrdinalIgnoreCase))
        .Order(StringComparer.Ordinal))
    {
        entry.Notices.Add((id, notice));
    }
}

var text = new StringBuilder();
text.AppendLine("# Third-party notices");
text.AppendLine();
text.AppendLine("Trifora is made with the following software. Each is used under the licence named beside it; the texts of the licences follow.");
text.AppendLine();
text.AppendLine("## .NET");
text.AppendLine();
text.AppendLine("The .NET runtime and libraries, which the packages of Trifora carry. Copyright (c) .NET Foundation and Contributors. MIT License. Their own notices: https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT");
text.AppendLine();
text.AppendLine("## Skia and HarfBuzz");
text.AppendLine();
text.AppendLine("The native libraries of SkiaSharp and HarfBuzzSharp, which draw and shape Trifora's text, are made from Skia (Copyright (c) Google Inc., BSD 3-Clause License) and HarfBuzz (Old MIT License) with what they use. Their notices: https://github.com/mono/SkiaSharp/blob/main/THIRD-PARTY-NOTICES.txt");
text.AppendLine();
text.AppendLine("## Solarized");
text.AppendLine();
text.AppendLine("The colours of the Solarized theme. Copyright (c) 2011 Ethan Schoonover. MIT License. https://ethanschoonover.com/solarized/");
text.AppendLine();
text.AppendLine("## Lucide");
text.AppendLine();
text.AppendLine("The icons of the toolbar, in src/Trifora.App/Assets/Icons. Copyright (c) Lucide Icons and Contributors, ISC License; the icons Lucide took from Feather, Copyright (c) Cole Bemis, MIT License. https://lucide.dev");
text.AppendLine();
text.AppendLine("```");
text.AppendLine(File.ReadAllText(Path.Combine(root, "src", "Trifora.App", "Assets", "Icons", "LICENSE")).Trim());
text.AppendLine("```");
text.AppendLine();
var shownNotices = new Dictionary<string, string>(StringComparer.Ordinal);
foreach (var group in groups.Values.OrderBy(g => g.Packages[0], StringComparer.OrdinalIgnoreCase))
{
    text.AppendLine("## " + string.Join(", ", group.Packages));
    text.AppendLine();
    var line = group.Copyright + ". " + (group.LicenseFile is null ? LicenseName(group.License) + "." : "Licence below.");
    text.AppendLine(group.Site.Length > 0 ? line + " " + group.Site : line);
    text.AppendLine();
    if (group.LicenseFile is { } file && File.Exists(file))
    {
        text.AppendLine("```");
        text.AppendLine(File.ReadAllText(file).Trim());
        text.AppendLine("```");
        text.AppendLine();
    }
    foreach (var (id, notice) in group.Notices)
    {
        var content = File.ReadAllText(notice).Trim();
        // The same notices in several packages of a family are written once.
        if (shownNotices.TryGetValue(content, out var first))
        {
            text.AppendLine("The notices " + id + " carries are those of " + first + ", above.");
            text.AppendLine();
            continue;
        }
        shownNotices[content] = id;
        text.AppendLine("The notices " + id + " carries (" + Path.GetFileName(notice) + "):");
        text.AppendLine();
        text.AppendLine("~~~~");
        text.AppendLine(content);
        text.AppendLine("~~~~");
        text.AppendLine();
    }
}
text.AppendLine("## MIT License");
text.AppendLine();
text.AppendLine("The text of the MIT License, under the copyright of each package above that names it:");
text.AppendLine();
text.AppendLine("> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the \"Software\"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:");
text.AppendLine(">");
text.AppendLine("> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.");
text.AppendLine(">");
text.AppendLine("> THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.");

var output = Path.Combine(root, "THIRD-PARTY-NOTICES.md");
File.WriteAllText(output, text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
Console.WriteLine($"Wrote {output}: {packages.Count} packages in {groups.Count} groups.");
return 0;

static string LicenseName(string expression) => expression switch
{
    "MIT" => "MIT License",
    "Apache-2.0" => "Apache License 2.0",
    "BSD-2-Clause" => "BSD 2-Clause License",
    "BSD-3-Clause" => "BSD 3-Clause License",
    _ => expression,
};

// Tracking parameters are no part of a project's address.
static string CleanUrl(string url)
{
    var question = url.IndexOf('?', StringComparison.Ordinal);
    return question >= 0 && url.Contains("utm_", StringComparison.Ordinal) ? url[..question] : url;
}

static string FindRoot()
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Trifora.slnx")))
        {
            return dir.FullName;
        }
    }
    throw new InvalidOperationException("Run this from inside the Trifora repository.");
}

static string Run(string file, string arguments)
{
    using var process = Process.Start(new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true, UseShellExecute = false })!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"{file} {arguments} failed with exit code {process.ExitCode}");
    }
    return output;
}

sealed record Group(string Copyright, string License, string? LicenseFile, string Site)
{
    public List<string> Packages { get; } = [];

    public List<(string Id, string Path)> Notices { get; } = [];
}
