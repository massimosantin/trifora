using System.Text;
using System.Text.RegularExpressions;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>Why a file probably holds a secret.</summary>
/// <param name="ByName">True when its name is one secrets are kept under (<c>.env</c>, <c>id_ed25519</c>, <c>*.pem</c>), false when something in it looks like a key or a token.</param>
/// <param name="Kind">What kind of secret, by its name: "variabili d'ambiente", "chiave di accesso AWS"…</param>
public sealed record SecretReason(bool ByName, string Kind)
{
    public override string ToString() => Kind;
}

/// <summary>A file found with a secret, and why.</summary>
public sealed record SecretFile(string Path, SecretReason Reason);

/// <summary>
/// Recognises files that probably hold passwords, keys or tokens, so that
/// they are not handed out by mistake: to a language model, to a server,
/// into an archive or into git.
/// </summary>
/// <remarks>Ported from Bifora's <c>Secrets.swift</c>; the names are judged by <see cref="SecretNames"/>.</remarks>
public static partial class Secrets
{
    /// <summary>Files larger than this are judged by their name only.</summary>
    public const int ContentLimit = 256 * 1024;

    /// <summary>Folders not searched: git's own and those of dependencies and builds.</summary>
    public static IReadOnlySet<string> SkippedFolders { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        ".git", "node_modules", ".build", "DerivedData", "Pods", ".venv", "venv", "__pycache__",
        "target", "dist", "build", ".gradle", ".idea", ".swiftpm",
    };

    [GeneratedRegex("-----BEGIN [A-Z ]*PRIVATE KEY-----")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"\b(AKIA|ASIA)[0-9A-Z]{16}\b")]
    private static partial Regex AwsKey();

    [GeneratedRegex(@"\b(ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{36}\b|\bgithub_pat_[A-Za-z0-9_]{60,}")]
    private static partial Regex GitHubToken();

    [GeneratedRegex(@"\bsk-ant-[A-Za-z0-9_-]{20,}")]
    private static partial Regex AnthropicKey();

    [GeneratedRegex(@"\bsk-(proj-)?[A-Za-z0-9_-]{32,}")]
    private static partial Regex OpenAiKey();

    [GeneratedRegex(@"\bxox[baprs]-[A-Za-z0-9-]{10,}")]
    private static partial Regex SlackToken();

    [GeneratedRegex(@"\bAIza[0-9A-Za-z_-]{35}\b")]
    private static partial Regex GoogleKey();

    [GeneratedRegex(@"\b(sk|rk)_live_[0-9A-Za-z]{20,}")]
    private static partial Regex StripeKey();

    /// <summary>What in <paramref name="text"/> looks like a secret; null when nothing does.</summary>
    public static string? KindOfContent(string text)
    {
        // In Bifora's order: Anthropic's keys start like OpenAI's, and come first.
        if (PrivateKey().IsMatch(text))
        {
            return L("chiave privata");
        }
        if (AwsKey().IsMatch(text))
        {
            return L("chiave di accesso AWS");
        }
        if (GitHubToken().IsMatch(text))
        {
            return L("token di GitHub");
        }
        if (AnthropicKey().IsMatch(text))
        {
            return L("chiave di Anthropic");
        }
        if (OpenAiKey().IsMatch(text))
        {
            return L("chiave di OpenAI");
        }
        if (SlackToken().IsMatch(text))
        {
            return L("token di Slack");
        }
        if (GoogleKey().IsMatch(text))
        {
            return L("chiave delle API di Google");
        }
        return StripeKey().IsMatch(text) ? L("chiave di Stripe") : null;
    }

    /// <summary>Why a file holds a secret, by its name, then by what it holds.</summary>
    public static SecretReason? Check(string path, bool readingContent = true)
    {
        if (SecretNames.Kind(Path.GetFileName(path)) is { } kind)
        {
            return new SecretReason(true, kind);
        }
        if (!readingContent)
        {
            return null;
        }
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > ContentLimit)
            {
                return null;
            }
            var data = File.ReadAllBytes(path);
            if (TextSniffer.IsBinary(data.AsSpan(0, Math.Min(data.Length, TextSniffer.SampleSize))))
            {
                return null;
            }
            return KindOfContent(Encoding.UTF8.GetString(data)) is { } found ? new SecretReason(false, found) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The files with secrets among <paramref name="paths"/>, folders searched
    /// through (<c>.git</c> and the folders of dependencies left out), at most
    /// <paramref name="limit"/> files read.
    /// </summary>
    public static IReadOnlyList<SecretFile> Scan(IEnumerable<string> paths, int limit = 20_000, CancellationToken cancel = default)
    {
        var found = new List<SecretFile>();
        var seen = 0;
        void Look(string file)
        {
            seen++;
            if (Check(file) is { } reason)
            {
                found.Add(new SecretFile(file, reason));
            }
        }
        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                Look(path);
                continue;
            }
            if (!Directory.Exists(path))
            {
                continue;
            }
            var folders = new Stack<string>([path]);
            while (folders.Count > 0)
            {
                var folder = folders.Pop();
                IEnumerable<string> entries;
                try
                {
                    entries = Directory.EnumerateFileSystemEntries(folder).Order(StringComparer.Ordinal).ToList();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                var below = new List<string>();
                foreach (var entry in entries)
                {
                    if (seen >= limit || cancel.IsCancellationRequested)
                    {
                        return found;
                    }
                    var node = FileNode.Of(entry);
                    if (node?.Kind == NodeKind.Directory)
                    {
                        if (!SkippedFolders.Contains(Path.GetFileName(entry)))
                        {
                            below.Add(entry);
                        }
                    }
                    else if (node?.Kind == NodeKind.File)
                    {
                        Look(entry);
                    }
                }
                for (var i = below.Count - 1; i >= 0; i--)
                {
                    folders.Push(below[i]);
                }
            }
        }
        return found;
    }
}
