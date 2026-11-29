using System.Diagnostics;
using System.Text;

namespace Trifora.Platform;

/// <summary>How a program run to its end (or stopped) went: its code and what it wrote.</summary>
/// <param name="TimedOut">Stopped after the time it was given: <see cref="Output"/> is what it wrote until then.</param>
public sealed record ProcessResult(int Code, string Output, string Error, bool TimedOut = false)
{
    public bool Succeeded => Code == 0 && !TimedOut;
}

/// <summary>
/// Runs a program with its input closed and waits for it, at most for
/// <paramref name="limit"/>. The real one starts processes; the tests give one
/// that only answers, so that nothing is mounted and no password is asked.
/// </summary>
public delegate Task<ProcessResult> ProcessRunner(string program, IReadOnlyList<string> arguments, TimeSpan limit, CancellationToken cancel);

public static class Processes
{
    /// <summary>The system's: a real process; throws <see cref="System.ComponentModel.Win32Exception"/> when the program is not there.</summary>
    public static async Task<ProcessResult> Run(string program, IReadOnlyList<string> arguments, TimeSpan limit, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException(program);
        // No one to answer: a program that asks reads the end of its input.
        process.StandardInput.Close();
        var output = new StringBuilder();
        var error = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (output)
                {
                    output.Append(e.Data).Append('\n');
                }
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (error)
                {
                    error.Append(e.Data).Append('\n');
                }
            }
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(limit);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = true;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It ended meanwhile.
            }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
        }
        // The last lines of the streams arrive after the exit.
        process.WaitForExit();
        string Text(StringBuilder builder)
        {
            lock (builder)
            {
                return builder.ToString();
            }
        }
        return new ProcessResult(timedOut ? -1 : process.ExitCode, Text(output), Text(error), timedOut);
    }
}
