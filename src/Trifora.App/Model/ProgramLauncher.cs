using System.Diagnostics;
using Trifora.Core;
using Trifora.Platform;

namespace Trifora.App.Model;

/// <summary>
/// Starts the programs the user asked for: an editor, a terminal. The window
/// uses the system's; the tests put one in its place that only remembers.
/// </summary>
public interface IProgramLauncher
{
    /// <summary>Starts a program without waiting for it; throws when it cannot be started.</summary>
    void Start(ProgramStart start);

    /// <summary>Opens a file in the system's text editor: F4 when no editor is chosen.</summary>
    void EditWithSystem(string path);
}

/// <summary>The launcher of the running app.</summary>
public sealed class SystemLauncher(IPlatform platform) : IProgramLauncher
{
    public void Start(ProgramStart start)
    {
        var info = new ProcessStartInfo(start.Program) { UseShellExecute = start.NewConsole };
        if (start.WorkingDirectory is { } directory && Directory.Exists(directory))
        {
            info.WorkingDirectory = directory;
        }
        foreach (var argument in start.Arguments)
        {
            info.ArgumentList.Add(argument);
        }
        if (!start.NewConsole)
        {
            // Not tied to Trifora's own streams: an editor or a terminal lives on its own.
            info.RedirectStandardInput = false;
            info.RedirectStandardOutput = false;
            info.RedirectStandardError = false;
        }
        using var process = Process.Start(info);
    }

    public void EditWithSystem(string path) => platform.Edit(path);
}
