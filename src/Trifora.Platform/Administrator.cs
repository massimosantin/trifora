using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.Platform;

/// <summary>How a program run as an administrator ended.</summary>
public abstract record AdministratorOutcome
{
    public sealed record Done : AdministratorOutcome;

    /// <summary>The password was not given: the window was closed.</summary>
    public sealed record Cancelled : AdministratorOutcome;

    public sealed record Failed(string Message) : AdministratorOutcome;
}

/// <summary>
/// <c>chown</c> as an administrator, the system asking for the password in
/// its own window, so that Trifora never sees it: on macOS through
/// <c>osascript</c>'s <c>with administrator privileges</c>, as Bifora's
/// <c>NSAppleScript</c>; on Linux through <c>pkexec</c> and the desktop's
/// polkit agent. Windows has no owner to give in Change Attributes.
/// </summary>
/// <remarks>As <c>chownAsAdministrator</c> in Bifora's <c>AttributesSheet.swift</c>.</remarks>
public static class Administrator
{
    /// <summary>The program and the arguments that run <c>chown</c> with <paramref name="chownArguments"/> as an administrator; null on Windows.</summary>
    public static (string Program, IReadOnlyList<string> Arguments)? ChownCommand(PlatformKind kind, IReadOnlyList<string> chownArguments, string prompt)
    {
        switch (kind)
        {
            case PlatformKind.MacOS:
                var command = string.Join(' ', chownArguments.Prepend("/usr/sbin/chown").Select(ShellQuote.Posix));
                var script = $"do shell script {AppleScriptText(command)} with prompt {AppleScriptText(prompt)} with administrator privileges";
                return ("/usr/bin/osascript", ["-e", script]);
            case PlatformKind.Linux:
                // pkexec wants the program's whole path; it passes the arguments as they are.
                var chown = File.Exists("/usr/bin/chown") ? "/usr/bin/chown" : "/bin/chown";
                return ("pkexec", [chown, .. chownArguments]);
            default:
                return null;
        }
    }

    /// <summary>A string of AppleScript, in double quotes, with its backslashes and quotes escaped.</summary>
    public static string AppleScriptText(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>What the end of the command means: done, cancelled (osascript's error -128, pkexec's 126), or failed.</summary>
    public static AdministratorOutcome Outcome(PlatformKind kind, ProcessResult result)
    {
        if (result.Succeeded)
        {
            return new AdministratorOutcome.Done();
        }
        var cancelled = kind switch
        {
            PlatformKind.MacOS => result.Error.Contains("(-128)", StringComparison.Ordinal),
            PlatformKind.Linux => result.Code == 126,
            _ => false,
        };
        if (cancelled)
        {
            return new AdministratorOutcome.Cancelled();
        }
        var message = result.Error.Trim();
        // osascript: "0:42: execution error: chown: …: Operation not permitted (1)"
        if (kind == PlatformKind.MacOS && message.IndexOf("execution error: ", StringComparison.Ordinal) is var at and >= 0)
        {
            message = message[(at + "execution error: ".Length)..];
        }
        if (kind == PlatformKind.Linux && result.Code == 127 && message.Length == 0)
        {
            message = L("Non autorizzato");
        }
        return new AdministratorOutcome.Failed(message.Length > 0 ? message : L("codice di uscita %d", result.Code));
    }

    /// <summary>Runs <c>chown</c> as an administrator and waits for it; the outcome of the window and of the command.</summary>
    public static AdministratorOutcome ChangeOwner(PlatformKind kind, IReadOnlyList<string> chownArguments, string prompt, ProcessRunner run)
    {
        if (ChownCommand(kind, chownArguments, prompt) is not { } command)
        {
            return new AdministratorOutcome.Failed(L("Su Windows i file non si danno a un altro utente da qui."));
        }
        try
        {
            // No limit but a day: the password is typed by a person.
            var result = run(command.Program, command.Arguments, TimeSpan.FromHours(24), CancellationToken.None).GetAwaiter().GetResult();
            return Outcome(kind, result);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            // No pkexec, or no osascript: as without a password.
            return new AdministratorOutcome.Failed(e.Message);
        }
    }
}
