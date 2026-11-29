using System.Globalization;
using System.Runtime.InteropServices;

namespace Trifora.App.Model;

/// <summary>
/// The pages the Help menu opens, on GitHub: the manual, what is new in this
/// version, the repository, a new issue with the versions already written.
/// </summary>
/// <remarks>As Bifora's <c>HelpMenu.swift</c>. Trifora has no PDF manual yet: the manual is the README.</remarks>
public static class HelpLinks
{
    /// <summary>Help → Trifora Manual: the README of the repository.</summary>
    public static string Manual => Updates.Repository + "#readme";

    /// <summary>Help → What's New in This Version: the release of this version.</summary>
    public static string ReleaseNotes(string version) => Updates.Repository + "/releases/tag/v" + version;

    /// <summary>The notices of what Trifora uses, beside the program and in the repository.</summary>
    public const string NoticesFile = "THIRD-PARTY-NOTICES.md";

    /// <summary>Help → Acknowledgements when the program has no notices beside it.</summary>
    public static string Notices => Updates.Repository + "/blob/main/" + NoticesFile;

    /// <summary>Help → Trifora on GitHub.</summary>
    public static string Project => Updates.Repository;

    /// <summary>Help → Report a Problem: a new issue, Trifora's version and the system's written at its end.</summary>
    public static string NewIssue(string version, string system) =>
        Updates.Repository + "/issues/new?body=" + Uri.EscapeDataString($"\n\n---\nTrifora {version}, {system}");

    /// <summary>
    /// The system and its version, as a report needs them: "macOS 15.2 (Arm64)",
    /// "Windows 10.0.26100 (X64)", "Ubuntu 24.04.1 LTS (Arm64)". Nothing about the user.
    /// </summary>
    public static string SystemDescription()
    {
        var architecture = RuntimeInformation.OSArchitecture.ToString();
        var version = Environment.OSVersion.Version;
        string name;
        if (OperatingSystem.IsMacOS())
        {
            name = "macOS " + Format(version);
        }
        else if (OperatingSystem.IsWindows())
        {
            name = "Windows " + Format(version);
        }
        else
        {
            // The distribution, from /etc/os-release, as .NET reads it.
            var description = RuntimeInformation.OSDescription.Trim();
            name = description.Length > 0 ? description : "Linux " + Format(version);
        }
        return $"{name} ({architecture})";
    }

    private static string Format(Version version) =>
        version.Build > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}.{version.Build}")
            : string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}");
}
