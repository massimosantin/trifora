// Checks that every package shipped with Trifora (the projects under src/,
// with their transitive dependencies) has a permissive open-source licence.
// Test-only packages are not checked: they never reach users.
//
//   dotnet run Scripts/check-licenses.cs
//
// Run it after `dotnet restore`; it reads the licences from the .nuspec files
// in the local NuGet cache. Exit code 1 lists the packages to look at.

#:property PublishAot=false

using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;

string[] allowed = ["MIT", "BSD-2-Clause", "BSD-3-Clause", "Apache-2.0", "ISC", "Zlib", "0BSD", "Unlicense"];

// Packages whose licence is a file rather than an SPDX expression, read by
// hand. Keep the reason: what the file says and when it was checked.
var reviewed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["Avalonia.Angle.Windows.Natives"] = "BSD-3-Clause, ANGLE Project licence file (checked 2026-11-27)",
    ["Unicode.net"] = "MIT, NeoSmart Technologies' LICENSE in the package (checked 2026-11-29)",
};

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
            if (!framework.TryGetProperty(group, out var list))
            {
                continue;
            }
            foreach (var package in list.EnumerateArray())
            {
                packages.Add((package.GetProperty("id").GetString()!, package.GetProperty("resolvedVersion").GetString()!));
            }
        }
    }
}

var problems = 0;
foreach (var (id, version) in packages)
{
    var (verdict, detail) = Check(id, version);
    Console.WriteLine($"{(verdict ? "ok  " : "FAIL")}  {id} {version}  {detail}");
    if (!verdict)
    {
        problems++;
    }
}

Console.WriteLine(problems == 0
    ? $"\n{packages.Count} packages, all with an allowed licence."
    : $"\n{problems} of {packages.Count} packages need a look (see docs/DEPENDENCIES.md).");
return problems == 0 ? 0 : 1;

(bool, string) Check(string id, string version)
{
    var lower = id.ToLowerInvariant();
    var nuspec = Path.Combine(packagesFolder, lower, version.ToLowerInvariant(), lower + ".nuspec");
    if (!File.Exists(nuspec))
    {
        return (false, "nuspec not found: run dotnet restore first");
    }
    var metadata = XDocument.Load(nuspec).Descendants().First(e => e.Name.LocalName == "metadata");
    var license = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "license");
    if (license?.Attribute("type")?.Value == "expression")
    {
        var expression = license.Value.Trim();
        return (IsAllowed(expression), expression);
    }
    if (reviewed.TryGetValue(id, out var reason))
    {
        return (true, reason);
    }
    var url = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "licenseUrl")?.Value;
    return (false, license is not null ? $"licence file '{license.Value}': read it, then add it to 'reviewed'" : $"licence URL only: {url}");
}

// "A OR B" needs one allowed licence; "A AND B" needs all of them.
bool IsAllowed(string expression)
{
    var cleaned = expression.Replace("(", " ", StringComparison.Ordinal).Replace(")", " ", StringComparison.Ordinal);
    if (cleaned.Contains(" AND ", StringComparison.Ordinal))
    {
        return cleaned.Split(" AND ", StringSplitOptions.TrimEntries).All(IsAllowed);
    }
    return cleaned.Split(" OR ", StringSplitOptions.TrimEntries).Any(id => allowed.Contains(id, StringComparer.OrdinalIgnoreCase));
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
    using var process = Process.Start(new ProcessStartInfo(file, arguments)
    {
        RedirectStandardOutput = true,
        UseShellExecute = false,
    })!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"{file} {arguments} failed with exit code {process.ExitCode}");
    }
    return output;
}
