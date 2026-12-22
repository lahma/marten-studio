using System.Globalization;

namespace DataStudio.StoreKit.Services.Projections;

/// <summary>A time span and a count, as the daemon screens and checks write them.</summary>
internal static class DaemonFigures
{
    /// <summary>A time span for a person: "45 s", "12 min", "3 h 5 min".</summary>
    public static string Format(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span < TimeSpan.FromSeconds(1))
        {
            return span.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms";
        }

        if (span < TimeSpan.FromMinutes(1))
        {
            return span.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";
        }

        if (span < TimeSpan.FromHours(1))
        {
            return ((int) span.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min";
        }

        if (span < TimeSpan.FromDays(2))
        {
            return ((int) span.TotalHours).ToString(CultureInfo.InvariantCulture) + " h "
                + span.Minutes.ToString(CultureInfo.InvariantCulture) + " min";
        }

        return ((int) span.TotalDays).ToString(CultureInfo.InvariantCulture) + " days";
    }

    /// <summary>A count for a person.</summary>
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
