using System;
using System.Globalization;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Writes a drive's lines as UTF-8 into memory (docs/adr/ADR-0018). Numbers are written here rather than with
/// <see cref="double.ToString()"/>: a row has some 150 of them 20 times a second, and each would be a string for the garbage
/// collector of SimHub's 32-bit process.
/// </summary>
public sealed class DriveCsv
{
    private static readonly double[] Powers = [1, 10, 100, 1_000, 10_000, 100_000, 1_000_000, 10_000_000, 100_000_000, 1_000_000_000];

    private readonly byte[] _digits = new byte[24];
    private byte[] _buffer = new byte[64 * 1024];

    /// <summary>Gets the memory the lines are in; only the first <see cref="Length"/> bytes are.</summary>
    public byte[] Buffer => _buffer;

    /// <summary>Gets how many bytes are written.</summary>
    public int Length { get; private set; }

    /// <summary>
    /// Forgets what was written, for the next lines.
    /// </summary>
    public void Clear() => Length = 0;

    /// <summary>
    /// Writes the first line: the columns' names.
    /// </summary>
    public void WriteHeader()
    {
        Write(DriveColumns.Header);
        Write((byte)'\n');
    }

    /// <summary>
    /// Writes a row.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="time">Seconds since the drive started.</param>
    public void WriteRow(
        DriveRow row,
        double time)
    {
        var columns = DriveColumns.All;
        for (var i = 0; i < columns.Count; i++)
        {
            if (i > 0)
            {
                Write((byte)',');
            }

            var column = columns[i];
            switch (column.Kind)
            {
                case DriveColumnKind.Number:
                    WriteNumber(i == DriveColumns.Time.Index ? time : row.Number(column), column.Decimals);
                    break;
                case DriveColumnKind.Text:
                    WriteText(row.Text(column));
                    break;
                case DriveColumnKind.Flag:
                    var flag = row.Number(column);
                    Write(double.IsNaN(flag) ? "" : flag != 0 ? "true" : "false");
                    break;
                case DriveColumnKind.Bit:
                    WriteNumber(row.Number(column), 0);
                    break;
                case DriveColumnKind.WheelNumbers:
                    WriteWheels(row.Wheels(column), column.Decimals);
                    break;
            }
        }

        Write((byte)'\n');
    }

    /// <summary>
    /// Writes a number with a decimal point, without zeros at the end; nothing for NaN and infinity.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <param name="decimals">The most decimals, up to 9.</param>
    public void WriteNumber(
        double value,
        int decimals)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return;
        }

        var scaled = Math.Round(Math.Abs(value) * Powers[decimals], MidpointRounding.AwayFromZero);
        if (scaled >= 1e15)
        {
            // Past what a double holds to the last digit: only a broken value gets here, written as it is.
            Write(value.ToString("R", CultureInfo.InvariantCulture));
            return;
        }

        var left = (long)scaled;
        while (decimals > 0 && left % 10 == 0)
        {
            left /= 10;
            decimals--;
        }

        if (left == 0)
        {
            Write((byte)'0');
            return;
        }

        var at = _digits.Length;
        for (var written = 0; left > 0 || written <= decimals; written++)
        {
            if (written == decimals && decimals > 0)
            {
                _digits[--at] = (byte)'.';
            }

            _digits[--at] = (byte)('0' + (left % 10));
            left /= 10;
        }

        if (value < 0)
        {
            Write((byte)'-');
        }

        Write(_digits, at, _digits.Length - at);
    }

    /// <summary>
    /// Writes a text, in quotes when it has a comma, a quote or a line end in it.
    /// </summary>
    /// <param name="text">The text; nothing for <see langword="null"/>.</param>
    public void WriteText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (text!.IndexOfAny([',', '"', '\n', '\r']) < 0) // not null: checked above
        {
            Write(text);
            return;
        }

        Write((byte)'"');
        Write(text.Replace("\"", "\"\"").Replace('\r', ' ').Replace('\n', ' '));
        Write((byte)'"');
    }

    private void WriteWheels(
        ArraySegment<double> wheels,
        int decimals)
    {
        for (var i = 0; i < wheels.Count; i++)
        {
            if (i > 0)
            {
                Write((byte)';');
            }

            WriteNumber(wheels.Array![wheels.Offset + i], decimals); // a segment with a count has its array
        }
    }

    private void Write(byte value)
    {
        Reserve(1);
        _buffer[Length++] = value;
    }

    private void Write(
        byte[] bytes,
        int offset,
        int count)
    {
        Reserve(count);
        System.Buffer.BlockCopy(bytes, offset, _buffer, Length, count);
        Length += count;
    }

    private void Write(string text)
    {
        Reserve(Encoding.UTF8.GetMaxByteCount(text.Length));
        Length += Encoding.UTF8.GetBytes(text, 0, text.Length, _buffer, Length);
    }

    private void Reserve(int count)
    {
        if (Length + count > _buffer.Length)
        {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, Length + count));
        }
    }
}
