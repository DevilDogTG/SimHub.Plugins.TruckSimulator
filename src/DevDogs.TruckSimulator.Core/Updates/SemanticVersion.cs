using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// A semantic version (<c>X.Y.Z</c> with an optional pre-release such as <c>-dev.1</c>), ordered by semver precedence:
/// <c>1.6.0-dev.1</c> &lt; <c>1.6.0</c> &lt; <c>1.6.1</c>. Build metadata (<c>+abc123</c>) is accepted and ignored.
/// </summary>
public sealed class SemanticVersion : IComparable<SemanticVersion>
{
    private static readonly Regex Pattern = new(
        @"^[vV]?(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)"
        + @"(?:-(?<pre>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$",
        RegexOptions.CultureInvariant);

    private readonly string[] _preRelease;

    private SemanticVersion(int major, int minor, int patch, string[] preRelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        _preRelease = preRelease;
    }

    /// <summary>Gets the major version: it changes when a property, event, action or setting is renamed or removed.</summary>
    public int Major { get; }

    /// <summary>Gets the minor version.</summary>
    public int Minor { get; }

    /// <summary>Gets the patch version.</summary>
    public int Patch { get; }

    /// <summary>Gets a value indicating whether this is a pre-release (for example a <c>-dev.N</c> build).</summary>
    public bool IsPreRelease => _preRelease.Length > 0;

    /// <summary>
    /// Reads a version such as <c>1.6.0</c>, <c>v1.6.0</c> or <c>1.6.0-dev.1+abc123</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="version">The version, or <see langword="null"/> when the text is not one.</param>
    /// <returns><see langword="true"/> when the text is a version.</returns>
    public static bool TryParse(string? text, out SemanticVersion? version)
    {
        version = null;
        var match = Pattern.Match(text?.Trim() ?? "");
        if (!match.Success
            || !TryNumber(match.Groups["major"].Value, out var major)
            || !TryNumber(match.Groups["minor"].Value, out var minor)
            || !TryNumber(match.Groups["patch"].Value, out var patch))
        {
            return false;
        }

        var pre = match.Groups["pre"].Success ? match.Groups["pre"].Value.Split('.') : [];
        version = new SemanticVersion(major, minor, patch, pre);
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = Major != other.Major ? Major.CompareTo(other.Major)
            : Minor != other.Minor ? Minor.CompareTo(other.Minor)
            : Patch.CompareTo(other.Patch);
        if (core != 0)
        {
            return core;
        }

        // A release ranks above its pre-releases.
        if (!IsPreRelease || !other.IsPreRelease)
        {
            return other.IsPreRelease.CompareTo(IsPreRelease);
        }

        for (var i = 0; i < Math.Min(_preRelease.Length, other._preRelease.Length); i++)
        {
            var result = CompareIdentifier(_preRelease[i], other._preRelease[i]);
            if (result != 0)
            {
                return result;
            }
        }

        return _preRelease.Length.CompareTo(other._preRelease.Length);
    }

    /// <summary>The version as <c>X.Y.Z</c> or <c>X.Y.Z-pre</c>, without build metadata.</summary>
    /// <returns>The text.</returns>
    public override string ToString() =>
        $"{Major}.{Minor}.{Patch}" + (IsPreRelease ? "-" + string.Join(".", _preRelease) : "");

    /// <summary>Numeric identifiers compare as numbers and rank below alphanumeric ones, which compare as text.</summary>
    private static int CompareIdentifier(string left, string right)
    {
        var leftIsNumber = TryNumber(left, out var leftNumber);
        var rightIsNumber = TryNumber(right, out var rightNumber);
        return (leftIsNumber, rightIsNumber) switch
        {
            (true, true) => leftNumber.CompareTo(rightNumber),
            (true, false) => -1,
            (false, true) => 1,
            _ => string.CompareOrdinal(left, right),
        };
    }

    private static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
