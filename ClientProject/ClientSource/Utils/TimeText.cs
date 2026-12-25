using System.Globalization;

namespace EnhancedModList.Utils;

/// <summary>
/// Various date and time formatters 
/// </summary>

internal static class TimeText
{
    /// <summary>Formats how long ago a time was as a string</summary>
    public static string Ago(DateTime time)
    {
        TimeSpan age = DateTime.UtcNow - time.ToUniversalTime();
        if (time == DateTime.MinValue || age < TimeSpan.Zero)
        {
            return "earlier";
        }
        if (age.TotalMinutes < 1)
        {
            return "just now";
        }
        if (age.TotalHours < 1)
        {
            return age.TotalMinutes < 2 ? "1 minute ago" : $"{(int)age.TotalMinutes} minutes ago";
        }
        if (age.TotalDays < 1)
        {
            return age.TotalHours < 2 ? "1 hour ago" : $"{(int)age.TotalHours} hours ago";
        }

        int days = (int)age.TotalDays;
        if (days < 2)
        {
            return "yesterday";
        }
        if (days < 30)
        {
            return $"{days} days ago";
        }
        if (days < 365)
        {
            return days / 30 == 1 ? "1 month ago" : $"{days / 30} months ago";
        }
        return days / 365 == 1 ? "1 year ago" : $"{days / 365} years ago";
    }

    /// <summary>Formats the string according to d MMM yyyy</summary>
    public static string Date(DateTime time) => time.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>Formats the string according to d MMM yyyy HH:mm</summary>
    public static string DateAndTime(DateTime time) => time.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
}
