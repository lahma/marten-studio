using System.Globalization;

namespace DataStudio.Database.Services;

/// <summary>A duration as a page says it, the same in every module.</summary>
internal static class DurationText
{
    /// <summary>"45 s", "12 min", "3 h 5 min", "2 d 4 h".</summary>
    /// <param name="value">The duration; a negative one reads as none.</param>
    public static string Of(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }

        if (value < TimeSpan.FromMinutes(1))
        {
            return ((int) value.TotalSeconds).ToString(CultureInfo.InvariantCulture) + " s";
        }

        if (value < TimeSpan.FromHours(1))
        {
            return ((int) value.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min";
        }

        if (value < TimeSpan.FromDays(1))
        {
            return ((int) value.TotalHours).ToString(CultureInfo.InvariantCulture) + " h "
                + value.Minutes.ToString(CultureInfo.InvariantCulture) + " min";
        }

        return ((int) value.TotalDays).ToString(CultureInfo.InvariantCulture) + " d "
            + value.Hours.ToString(CultureInfo.InvariantCulture) + " h";
    }
}
