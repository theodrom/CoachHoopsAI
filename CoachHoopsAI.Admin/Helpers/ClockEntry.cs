using System.Text.RegularExpressions;
using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Helpers;

/// <summary>
/// The checkpoint clock as the coach types it. Two to four digits are read with the last
/// two as seconds and any digits before them as minutes ("30" = 0:30, "745" = 7:45,
/// "1200" = 12:00); "m:ss" / "mm:ss" (e.g. a pasted "7:45") is accepted as well. The live
/// formatting while typing is in GameCheckpoints.razor.js; this is what counts once the
/// field loses focus or the form is saved. A quick client-side check only: the API
/// validates the clock against the game's stored format.
/// </summary>
public static partial class ClockEntry
{
    public const string FormatHelp = "Enter the clock remaining as 2 to 4 digits or m:ss, e.g. 30 for 0:30 or 745 for 7:45.";

    [GeneratedRegex(@"^(?:(?<m>\d{1,2}):(?<s>\d{2})|(?<m>\d{0,2})(?<s>\d{2}))$")]
    private static partial Regex Pattern();

    /// <summary>Parses a typed clock into whole seconds, or explains why it cannot.</summary>
    public static bool TryParse(string? text, out int seconds, out string? error)
    {
        seconds = 0;
        error = null;
        var match = Pattern().Match(text?.Trim() ?? "");
        if (!match.Success)
        {
            error = FormatHelp;
            return false;
        }

        var minutesText = match.Groups["m"].Value;
        var secondsPart = int.Parse(match.Groups["s"].Value);
        if (secondsPart > 59)
        {
            error = "Seconds must be between 00 and 59.";
            return false;
        }

        seconds = (minutesText.Length == 0 ? 0 : int.Parse(minutesText)) * 60 + secondsPart;
        return true;
    }

    public static bool TryParse(string? text, out int seconds) => TryParse(text, out seconds, out _);

    /// <summary>
    /// The length of a period in seconds: the regulation length in regulation, the
    /// overtime length in overtime (OT1, OT2, ... after the last regulation period).
    /// </summary>
    public static int PeriodSeconds(int period, GameFormatDto format) =>
        (period > format.RegulationPeriods ? format.OvertimePeriodMinutes : format.RegulationPeriodMinutes) * 60;

    /// <summary>
    /// Checks a typed clock for a period. On success <paramref name="normalized"/> is the
    /// clock as m:ss ("30" -> "0:30") and the result is null; otherwise the result is the
    /// message to show and <paramref name="normalized"/> is null.
    /// </summary>
    public static string? Validate(string? text, int period, GameFormatDto format, out string? normalized)
    {
        normalized = null;
        if (!TryParse(text, out var seconds, out var error))
            return error;

        var max = PeriodSeconds(period, format);
        if (seconds > max)
            return $"Enter a time between 0:00 and {DisplayFormatting.FormatClock(max)} for this period.";

        normalized = DisplayFormatting.FormatClock(seconds);
        return null;
    }
}
