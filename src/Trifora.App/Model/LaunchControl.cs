using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// The app's end of the <c>trifora</c> command: each running Trifora listens
/// on a socket named after its process, in a folder only this user can open,
/// notes when its window was active last, and opens what the command asks.
/// </summary>
/// <remarks>As Bifora's <c>LaunchControl.swift</c>. Bifora also asks macOS which app is in front; Trifora takes the one active last.</remarks>
public sealed class LaunchControl(Workspace workspace, string? folder = null) : IDisposable
{
    private readonly string _folder = folder ?? DefaultFolder;
    private McpSocketListener? _listener;

    /// <summary><c>/tmp/trifora-ctl-&lt;uid&gt;</c>; <c>%LOCALAPPDATA%\Trifora\ctl</c> on Windows.</summary>
    public static string DefaultFolder => McpSocket.UserFolder("ctl");

    public static string SocketPath(string folder, int processId) =>
        Path.Combine(folder, processId.ToString(CultureInfo.InvariantCulture) + ".sock");

    private static string LastActiveFile(string folder) => Path.Combine(folder, "last-active");

    public bool IsListening => _listener?.IsListening == true;

    public void Start()
    {
        RemoveStaleSockets(_folder);
        var listener = new McpSocketListener(SocketPath(_folder, Environment.ProcessId), (name, arguments) =>
            name == "open" && McpTools.TextOf(arguments, "request") is { } text && LaunchRequest.Decode(text) is { } request
                ? Dispatcher.UIThread.Invoke(() => workspace.OpenFromCommandLine(request))
                : McpToolResult.Failure("Bad request"));
        try
        {
            listener.Start();
            _listener = listener;
        }
        catch (McpSocketException e)
        {
            Console.Error.WriteLine("Trifora: the command line channel could not start: " + e.Message);
        }
        NoteActive();
    }

    /// <summary>The command picks this Trifora: its window is the one used last.</summary>
    public void NoteActive()
    {
        try
        {
            File.WriteAllText(LastActiveFile(_folder), Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The newest copy is chosen instead.
        }
    }

    public void Dispose()
    {
        _listener?.Stop();
        _listener = null;
    }

    private static bool IsAlive(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>The copies with a socket, alive, newest first.</summary>
    private static List<(int Id, string Socket)> Running(string folder)
    {
        var found = new List<(int, string, DateTime)>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.sock"))
            {
                if (int.TryParse(Path.GetFileNameWithoutExtension(path), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    && IsAlive(id))
                {
                    found.Add((id, path, File.GetLastWriteTimeUtc(path)));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // No folder: none runs.
        }
        return [.. found.OrderByDescending(f => f.Item3).Select(f => (f.Item1, f.Item2))];
    }

    /// <summary>Sockets left by a Trifora that ended without removing its own.</summary>
    private static void RemoveStaleSockets(string folder)
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.sock"))
            {
                if (int.TryParse(Path.GetFileNameWithoutExtension(path), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    && id != Environment.ProcessId && !IsAlive(id))
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing to clean, or not ours to clean.
        }
    }

    /// <summary>The Trifora active last if it is still running, else the newest; null when none listens.</summary>
    public static (int Id, string Socket)? Choose(string folder)
    {
        var running = Running(folder);
        try
        {
            if (int.TryParse(File.ReadAllText(LastActiveFile(folder)).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var last)
                && running.FindIndex(r => r.Id == last) is var index and >= 0)
            {
                return running[index];
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // None noted.
        }
        return running.Count > 0 ? running[0] : null;
    }

    /// <summary>Whether a Trifora with its window is running for this user.</summary>
    public static bool AnyRunning() => Running(DefaultFolder).Count > 0;

    /// <summary>A new Trifora, not tied to the terminal, given the request.</summary>
    public static void StartApp(LaunchRequest? request) =>
        ProgramStart.StartDetached(Environment.ProcessPath ?? "Trifora", request is null ? [] : ["--from-cli", request.Encoded()]);
}

/// <summary>
/// The program started as <c>trifora</c>: it hands the request to the Trifora
/// used last, or opens Trifora with it; then it ends. It never stays running
/// beside the app.
/// </summary>
/// <remarks>As Bifora's <c>LaunchCommandLine</c>.</remarks>
public static class LaunchCommandLine
{
    public static int Run(IReadOnlyList<string> arguments, string workingDirectory, TextWriter output, TextWriter error,
        string? folder = null, Action<LaunchRequest>? start = null)
    {
        switch (LaunchArguments.Parse(arguments, workingDirectory))
        {
            case LaunchCommand.Help:
                output.WriteLine(LaunchArguments.Usage);
                return 0;
            case LaunchCommand.Version:
                output.WriteLine("Trifora " + McpBridge.Version);
                return 0;
            case LaunchCommand.Failure failure:
                error.WriteLine("trifora: " + failure.Message);
                error.WriteLine(L("Scrivi trifora --help per l'aiuto."));
                return 2;
            case LaunchCommand.Request { Value: var request }:
                var missing = request.LocalPaths.Where(p => FileNode.Of(p) is null).ToList();
                foreach (var path in missing)
                {
                    error.WriteLine("trifora: " + L("non esiste: %@", path));
                }
                return missing.Count > 0 ? 1 : Deliver(request, folder ?? LaunchControl.DefaultFolder, error, start ?? LaunchControl.StartApp);
            default:
                return 2;
        }
    }

    private static int Deliver(LaunchRequest request, string folder, TextWriter error, Action<LaunchRequest> start)
    {
        if (LaunchControl.Choose(folder) is var (id, socket))
        {
            try
            {
                // On Windows the program in front lets the other bring its window forward.
                ProgramStart.AllowForeground(id);
                var result = McpSocket.Call("open", new JsonObject { ["request"] = request.Encoded() }, socket, TimeSpan.FromSeconds(30));
                if (result.IsError)
                {
                    error.WriteLine("trifora: " + result.Text);
                    return 1;
                }
                return 0;
            }
            catch (McpSocketException)
            {
                // It did not answer: a new Trifora is opened instead.
            }
        }
        try
        {
            start(request);
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            error.WriteLine("trifora: " + L("Trifora non si è aperto: %@", e.Message));
            return 1;
        }
    }
}

/// <summary>Before any window: <c>Trifora --mcp</c>, started by an agent, or the <c>trifora</c> command.</summary>
public static class CommandLineEntry
{
    /// <summary>The exit code when the program runs without windows; null to start the app.</summary>
    public static int? Run(string[] arguments)
    {
        if (arguments is ["--mcp", ..])
        {
            return McpBridge.RunStandardStreams();
        }
        if (!LaunchArguments.IsCommandLine(ProgramStart.Name(), arguments))
        {
            return null;
        }
        ProgramStart.AttachParentConsole();
        var settings = AppSettings.Load();
        Localization.Use(Localization.Resolve(settings.Language, Localization.SystemLanguages()));
        return LaunchCommandLine.Run(LaunchArguments.CommandArguments(arguments), Environment.CurrentDirectory, Console.Out, Console.Error);
    }

    /// <summary>The request the command gave a new Trifora, after <c>--from-cli</c>.</summary>
    public static LaunchRequest? FromCommandLine(IReadOnlyList<string>? arguments)
    {
        if (arguments is null)
        {
            return null;
        }
        var index = arguments.ToList().IndexOf("--from-cli");
        return index >= 0 && index + 1 < arguments.Count ? LaunchRequest.Decode(arguments[index + 1]) : null;
    }
}
