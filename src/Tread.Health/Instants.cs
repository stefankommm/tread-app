using System.Globalization;
using System.Text.RegularExpressions;

namespace Tread.Health;

/// <summary>The two ways health data writes a moment. Both must carry an offset: it decides which calendar day a
/// sample belongs to, and guessing the Mac's own zone would be wrong for anything recorded while travelling.</summary>
internal static partial class Instants
{
    /// <summary>Apple's export and Health Auto Export: "2026-11-25 09:00:00 +0100". "zzz" also takes the offset
    /// without its colon.</summary>
    private const string AppleFormat = "yyyy-MM-dd HH:mm:ss zzz";

    public static bool TryParseApple(string? s, out DateTimeOffset value) =>
        DateTimeOffset.TryParseExact(s, AppleFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>ISO 8601 with seconds and an offset or Z: "2026-11-25T09:00:00+01:00".</summary>
    public static bool TryParseIso(string? s, out DateTimeOffset value)
    {
        value = default;
        return s is not null && Iso().IsMatch(s)
            && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|[+-][0-9]{2}:?[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Iso();
}
