using System.Globalization;
using System.Text.RegularExpressions;

namespace BillReminder.Core;

/// <summary>Friendly wording, formatting, and lenient parsing of what users type.</summary>
public static partial class BillText
{
    public static string DueText(DateOnly due, DateOnly today)
    {
        int days = due.DayNumber - today.DayNumber;
        return days switch
        {
            < -1 => $"Overdue by {-days} days",
            -1 => "Overdue by 1 day",
            0 => "Due today",
            1 => "Due tomorrow",
            _ => $"Due in {days} days",
        };
    }

    /// <summary>"Fri, Dec 5" this year, "Fri, Dec 5, 2027" otherwise.</summary>
    public static string ShortDate(DateOnly date, DateOnly today) =>
        date.Year == today.Year
            ? date.ToString("ddd, MMM d", CultureInfo.CurrentCulture)
            : date.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture);

    /// <summary>"Dec 5" this year, "Dec 5, 2027" otherwise.</summary>
    public static string CompactDate(DateOnly date, DateOnly today) =>
        date.Year == today.Year
            ? date.ToString("MMM d", CultureInfo.CurrentCulture)
            : date.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);

    public static string LongDate(DateOnly date) => date.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture);

    public static string Time(TimeOnly time) => time.ToString("t", CultureInfo.CurrentCulture);

    /// <summary>The bill's "Notify me" setting in words, e.g. "Notify me 3 days before at 9:00 AM (default time)".</summary>
    public static string NotifySetting(int daysBefore, TimeOnly? remindTime, TimeOnly defaultTime)
    {
        var when = daysBefore switch
        {
            0 => "on the due date",
            1 => "1 day before",
            _ => $"{daysBefore} days before",
        };
        var time = remindTime is { } own ? Time(own) : Time(defaultTime) + " (default time)";
        return $"Notify me {when} at {time}";
    }

    public static string Amount(decimal? amount) =>
        amount is null ? "" : amount.Value.ToString("C", CultureInfo.CurrentCulture);

    public static string AmountForEditing(decimal? amount) =>
        amount is null ? "" : amount.Value.ToString("0.00", CultureInfo.CurrentCulture);

    /// <summary>Accepts "", "45", "45.5", "$1,234.56". Empty means "no amount".</summary>
    public static bool TryParseAmount(string? text, out decimal? amount)
    {
        amount = null;
        text = text?.Trim() ?? "";
        if (text.Length == 0) return true;

        var culture = CultureInfo.CurrentCulture;
        var cleaned = text.Replace(culture.NumberFormat.CurrencySymbol, "").Replace("$", "").Trim();
        if (decimal.TryParse(cleaned, NumberStyles.Number, culture, out var value)
            || decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out value))
        {
            if (value < 0 || value > BillInput.MaxAmount) return false;
            amount = Math.Round(value, 2, MidpointRounding.AwayFromZero);
            return true;
        }
        return false;
    }

    /// <summary>Accepts "9", "9am", "9:30 pm", "21:15", "7.45 a.m.".</summary>
    public static bool TryParseTime(string? text, out TimeOnly time)
    {
        time = default;
        text = text?.Trim() ?? "";
        if (text.Length == 0) return false;

        var match = TimePattern().Match(text);
        if (match.Success)
        {
            int hour = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
            int minute = match.Groups["m"].Success ? int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
            var meridiem = match.Groups["ampm"].Value.Replace(".", "").ToLowerInvariant();

            if (minute > 59) return false;
            if (meridiem.Length > 0)
            {
                if (hour is < 1 or > 12) return false;
                bool pm = meridiem.StartsWith('p');
                if (hour == 12) hour = 0;
                if (pm) hour += 12;
            }
            else if (hour > 23)
            {
                return false;
            }

            time = new TimeOnly(hour, minute);
            return true;
        }

        if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out var parsed))
        {
            time = TimeOnly.FromDateTime(parsed);
            return true;
        }
        return false;
    }

    [GeneratedRegex(@"^(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?\s*(?<ampm>[ap]\.?\s*m?\.?)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();
}
