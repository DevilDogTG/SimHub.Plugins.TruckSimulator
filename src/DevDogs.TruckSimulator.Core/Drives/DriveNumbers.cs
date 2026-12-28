using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Reads a few number columns of a drive's rows, block by block. Only their cells become text: a row has some 150, and an hour of
/// driving 72,000 rows.
/// </summary>
/// <param name="columns">The columns wanted.</param>
internal sealed class DriveNumbers(params DriveColumn[] columns)
{
    private readonly double[] _values = new double[columns.Length];
    private int[]? _wanted; // for each cell of a line up to the last one wanted: which value it is, or -1

    /// <summary>
    /// Reads a block's rows. The drive's first block has to be read first: its first line names the columns.
    /// </summary>
    /// <param name="block">The block's data; it ends with a whole line.</param>
    /// <returns>
    /// The wanted columns' values of each row, in the order asked for; NaN where the row or the file has none. It is the same array
    /// for every row.
    /// </returns>
    public IEnumerable<double[]> Rows(byte[] block)
    {
        for (int start = 0, end; start < block.Length; start = end + 1)
        {
            end = Array.IndexOf(block, (byte)'\n', start);
            end = end < 0 ? block.Length : end;
            if (_wanted is null && ReadNames(block, start, end))
            {
                continue;
            }

            Read(block, start, end);
            yield return _values;
        }
    }

    // Where the wanted columns are; false when the line is not the columns' names but a row, whose columns are then today's.
    private bool ReadNames(
        byte[] block,
        int start,
        int end)
    {
        var names = Encoding.UTF8.GetString(block, start, end - start).Split(',');
        var named = names[0] == DriveColumns.Time.Name;
        var places = columns.Select(column => named ? Array.IndexOf(names, column.Name) : column.Index).ToList();
        _wanted = Enumerable.Range(0, places.Max() + 1).Select(place => places.IndexOf(place)).ToArray();
        return named;
    }

    private void Read(
        byte[] block,
        int start,
        int end)
    {
        for (var i = 0; i < _values.Length; i++)
        {
            _values[i] = double.NaN;
        }

        var quoted = false;
        var cell = 0;
        for (var i = start; i <= end && cell < _wanted!.Length; i++) // not null: the names come before the first row
        {
            if (i < end && block[i] == (byte)'"')
            {
                quoted = !quoted;
            }
            else if (i == end || (block[i] == (byte)',' && !quoted))
            {
                if (_wanted[cell] >= 0
                    && double.TryParse(Encoding.ASCII.GetString(block, start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    _values[_wanted[cell]] = value;
                }

                cell++;
                start = i + 1;
            }
        }
    }
}
