using System.Globalization;

using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Postgres.Components.Pages.Health;

/// <summary>What only the Postgres module's Health page words, as members of <see cref="HealthPresentation" />.</summary>
internal static class PostgresHealthPresentation
{
    extension(HealthPresentation)
    {
        /// <summary>An area as the page heads its group.</summary>
        /// <param name="area">The area.</param>
        public static string AreaTitle(HealthArea area) => PostgresHealthAreas.Of(area).Title;

        /// <summary>
        /// The studio's own footprint in one database (design R11): database time over every studio connection, from open
        /// to close, over the meter's window - and which of the studio's reads that covers.
        /// </summary>
        /// <param name="cost">What the meter measured.</param>
        /// <param name="text">The studio's words, which name what that covers here (<see cref="StudioText.StudioCostCovers" />).</param>
        public static string Cost(StudioCost cost, StudioText text)
        {
            ArgumentNullException.ThrowIfNull(text);

            string seconds = cost.Total.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture);
            string connections = cost.Connections == 1 ? "1 connection" : cost.Connections.ToString("N0", CultureInfo.InvariantCulture) + " connections";

            return "Studio cost: " + seconds + " s of database time over " + connections + " to this database in the last "
                + ((int) cost.Window.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " minutes, measured from open to close of "
                + "every connection the studio opens to it (" + text.StudioCostCovers + ").";
        }

        /// <summary>
        /// The studio's share of the data source's pool (issue #44), said after the cost line: the most connections it holds at once
        /// for this database, the option that sets it and what it came from, and how many it holds now.
        /// </summary>
        /// <param name="share">The share.</param>
        /// <param name="settings">The studio's settings, which name the option.</param>
        public static string Share(StudioConnectionShare share, IStudioSettings settings)
        {
            ArgumentNullException.ThrowIfNull(share);
            ArgumentNullException.ThrowIfNull(settings);

            string option = settings.OptionName("MaxStudioConnections");
            string reason = share.PoolSize is { } poolSize
                ? option + " is " + share.Configured.ToString(CultureInfo.InvariantCulture) + "; the data source's Maximum Pool Size is "
                    + poolSize.ToString(CultureInfo.InvariantCulture)
                : option;

            return "It holds at most " + share.Max.ToString(CultureInfo.InvariantCulture) + " of the pool's connections at a time ("
                + reason + "), " + share.InUse.ToString(CultureInfo.InvariantCulture) + " now.";
        }
    }
}
