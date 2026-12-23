using System.Globalization;

namespace Tread.Health;

/// <summary>The input as a whole cannot be used: not an export, not JSON, too large, or (for a canonical batch)
/// any record wrong. The message is written for the person who made the file or the Shortcut.</summary>
public sealed class HealthFormatException : Exception
{
    /// <summary>Keeps the message short enough to show; the rest is counted.</summary>
    internal const int MaxListed = 20;

    /// <summary>One problem.</summary>
    public HealthFormatException(string message, Exception? inner = null) : base(message, inner) => Problems = [message];

    /// <summary>Several problems, each a line like "line 3: ...".</summary>
    public HealthFormatException(IReadOnlyList<string> problems)
        : base(Describe(problems)) => Problems = problems;

    /// <summary>Every problem found, one per entry, in input order.</summary>
    public IReadOnlyList<string> Problems { get; }

    private static string Describe(IReadOnlyList<string> problems)
    {
        var listed = string.Join("\n", problems.Take(MaxListed));
        var more = problems.Count > MaxListed ? string.Create(CultureInfo.InvariantCulture, $"\n... and {problems.Count - MaxListed} more.") : "";
        var count = problems.Count == 1 ? "1 problem" : string.Create(CultureInfo.InvariantCulture, $"{problems.Count} problems");
        return $"The batch was rejected as a whole; fix this and send it again ({count}):\n{listed}{more}";
    }
}
