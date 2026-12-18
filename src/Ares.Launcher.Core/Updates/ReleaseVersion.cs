using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ares.Launcher.Core.Updates;

/// <summary>A release version, <c>YYYYMMDDNN</c>: later releases have larger values.</summary>
public readonly record struct ReleaseVersion(long Value) : IComparable<ReleaseVersion>
{
    public static bool operator <(ReleaseVersion left, ReleaseVersion right) => left.Value < right.Value;

    public static bool operator >(ReleaseVersion left, ReleaseVersion right) => left.Value > right.Value;

    public static bool operator <=(ReleaseVersion left, ReleaseVersion right) => left.Value <= right.Value;

    public static bool operator >=(ReleaseVersion left, ReleaseVersion right) => left.Value >= right.Value;

    /// <summary>Reads a ten-digit <c>YYYYMMDDNN</c> value; anything else (such as <c>dev</c>) is not a release.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out ReleaseVersion version)
    {
        version = default;
        if (text is not { Length: 10 } || !text.All(char.IsAsciiDigit) || !text.StartsWith("20", StringComparison.Ordinal)
            || !DateOnly.TryParseExact(text[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || text[8..] == "00")
        {
            return false;
        }

        version = new ReleaseVersion(long.Parse(text, CultureInfo.InvariantCulture));
        return true;
    }

    public int CompareTo(ReleaseVersion other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
