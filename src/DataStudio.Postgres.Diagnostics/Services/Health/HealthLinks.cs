using DataStudio.Database.Services.Health;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Postgres.Services.Health;

/// <summary>Where the Postgres module's Health page lives, as members of <see cref="HealthLinks" />.</summary>
internal static class PostgresHealthLinks
{
    extension(HealthLinks)
    {
        /// <summary>The Health page's address below the mount.</summary>
        public static string Route => PostgresRoutes.Root + "/health";

        /// <summary>A link to the Health page, carrying the scope.</summary>
        /// <param name="sourceParameter">The studio's source parameter (<see cref="DiagnosticsDescriptor.SourceQueryParameter" />).</param>
        /// <param name="scope">The scope to carry, or <see langword="null" />.</param>
        public static string ToPage(string sourceParameter, StudioScope? scope) =>
            HealthLinks.To(sourceParameter, HealthLinks.Route, scope);

        /// <summary>A link to one finding's card on the Health page.</summary>
        /// <param name="sourceParameter">The studio's source parameter.</param>
        /// <param name="scope">The scope to carry, or <see langword="null" />.</param>
        /// <param name="finding">The finding.</param>
        public static string ToFinding(string sourceParameter, StudioScope? scope, HealthReportFinding finding) =>
            HealthLinks.ToFinding(sourceParameter, HealthLinks.Route, scope, finding);
    }
}
