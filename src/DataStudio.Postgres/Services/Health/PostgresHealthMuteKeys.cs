using DataStudio.Database.Services.Health;

namespace DataStudio.Postgres.Services.Health;

/// <summary>The purpose a browser's mute key is protected under in this module, as a member of <see cref="HealthMuteKeys" />.</summary>
internal static class PostgresHealthMuteKeys
{
    extension(HealthMuteKeys)
    {
        /// <summary>
        /// The Data Protection purpose: the one every release has used, so the mutes a visitor has still hold. Changing it loses
        /// every mute.
        /// </summary>
        public static string Purpose => "PostgresStudio.Health.MuteKeys.v1";
    }
}
