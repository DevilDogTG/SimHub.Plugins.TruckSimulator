using System;
using System.Globalization;
using System.IO;

namespace DevDogs.TruckSimulator.DataBuilder;

/// <summary>
/// Writes progress as <c>progress &lt;fraction&gt; &lt;text&gt;</c> lines (the fraction from 0 to 1 with two decimals,
/// invariant culture), which the plugin page reads for its progress bar. Within a step, a line is written only when the
/// whole percent changes, so a build writes about a hundred of them; a new step is always written.
/// </summary>
internal sealed class ProgressLines
{
    private readonly TextWriter _output;
    private int _lastPercent = -1;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProgressLines"/> class.
    /// </summary>
    /// <param name="output">Where the lines go.</param>
    public ProgressLines(TextWriter output)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
    }

    /// <summary>
    /// Reports a new step: always written.
    /// </summary>
    /// <param name="fraction">Done so far, 0 to 1.</param>
    /// <param name="text">What the builder does now.</param>
    public void Step(
        double fraction,
        string text) => Write(Percent(fraction), text);

    /// <summary>
    /// Reports how far the current step is: written when the whole percent changes.
    /// </summary>
    /// <param name="fraction">Done so far, 0 to 1.</param>
    /// <param name="text">What the builder does now.</param>
    public void Report(
        double fraction,
        string text)
    {
        var percent = Percent(fraction);
        if (percent != _lastPercent)
        {
            Write(percent, text);
        }
    }

    /// <summary>
    /// A fraction as a whole percent, 0 to 100.
    /// </summary>
    /// <param name="fraction">The fraction.</param>
    /// <returns>The percent, rounded down (a hair above, so 0.22 + 0.76 is 98, not 97).</returns>
    private static int Percent(double fraction) => (int)Math.Floor((Math.Min(1, Math.Max(0, fraction)) * 100) + 1e-9);

    /// <summary>
    /// Writes one line.
    /// </summary>
    /// <param name="percent">The percent.</param>
    /// <param name="text">The text.</param>
    private void Write(
        int percent,
        string text)
    {
        _lastPercent = percent;
        _output.WriteLine($"progress {(percent / 100.0).ToString("0.00", CultureInfo.InvariantCulture)} {text}");
    }
}
