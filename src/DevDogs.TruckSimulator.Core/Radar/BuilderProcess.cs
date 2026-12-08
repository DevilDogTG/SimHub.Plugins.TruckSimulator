using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// A running radar data builder.
/// </summary>
public interface IBuilderProcess : IDisposable
{
    /// <summary>
    /// Waits for the builder to end, after its output was read.
    /// </summary>
    /// <returns>Its exit code.</returns>
    int WaitForExit();

    /// <summary>
    /// Stops the builder at once.
    /// </summary>
    void Kill();
}

/// <summary>
/// Starts the radar data builder.
/// </summary>
public interface IBuilderProcesses
{
    /// <summary>
    /// Starts the builder.
    /// </summary>
    /// <param name="fileName">The builder's path.</param>
    /// <param name="arguments">Its command line, quoted (<see cref="CommandLine.Quote"/>).</param>
    /// <param name="output">Called with each line it writes to its output.</param>
    /// <param name="error">Called with each line it writes to its error output.</param>
    /// <returns>The running builder.</returns>
    /// <exception cref="IOException">The builder could not be started.</exception>
    IBuilderProcess Start(
        string fileName,
        string arguments,
        Action<string> output,
        Action<string> error);
}

/// <summary>
/// Starts the builder as a real process: no window, output and error read line by line, below normal priority.
/// </summary>
public sealed class SystemBuilderProcesses : IBuilderProcesses
{
    /// <inheritdoc />
    public IBuilderProcess Start(
        string fileName,
        string arguments,
        Action<string> output,
        Action<string> error)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(fileName) is { Length: > 0 } folder ? folder : Environment.CurrentDirectory,
            },
        };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                output(e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                error(e.Data);
            }
        };

        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            throw new IOException($"The radar data builder could not be started: {ex.Message}", ex);
        }

        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // It ended already, or the priority cannot be set; the builder lowers its own too.
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new Running(process);
    }

    /// <summary>
    /// A started process.
    /// </summary>
    /// <param name="process">The process.</param>
    private sealed class Running(Process process) : IBuilderProcess
    {
        /// <inheritdoc />
        public int WaitForExit()
        {
            // The overload without a timeout also waits for the redirected output to be read to its end.
            process.WaitForExit();
            return process.ExitCode;
        }

        /// <inheritdoc />
        public void Kill()
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // It ended meanwhile.
            }
        }

        /// <inheritdoc />
        public void Dispose() => process.Dispose();
    }
}

/// <summary>
/// Windows command lines.
/// </summary>
public static class CommandLine
{
    /// <summary>
    /// Quotes one argument so a program's C runtime (and .NET) reads it back unchanged: inside quotes, backslashes are
    /// literal except a run of them before a quote, which is doubled (and the quote escaped).
    /// </summary>
    /// <param name="argument">The argument.</param>
    /// <returns>The quoted argument.</returns>
    public static string Quote(string argument)
    {
        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            if (c == '"')
            {
                quoted.Append('\\', (backslashes * 2) + 1).Append('"');
            }
            else
            {
                quoted.Append('\\', backslashes).Append(c);
            }

            backslashes = 0;
        }

        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
