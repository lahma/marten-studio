using Microsoft.Extensions.Options;

using DataStudio.Database.Services.Sources;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>The module's own validation of <see cref="SqliteOptions" />, after the kit's bounds (<c>DatabaseOptionsValidation</c>): the names its sources go by.</summary>
internal static class SqliteOptionsValidation
{
    /// <summary>
    /// The names <c>AddDataSource</c> and <c>AddDatabaseSource</c> were given: each a key a URL carries, none <c>default</c> (the application's own data source's) and each unique,
    /// ignoring case, across both. Three checks, in this order, so that the failures an <c>OptionsValidationException</c> lists are in registration order.
    /// </summary>
    /// <param name="builder">The module's options builder.</param>
    public static OptionsBuilder<SqliteOptions> ValidateSourceNames(this OptionsBuilder<SqliteOptions> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .Validate(static options => Names(options).All(StudioSourceNames.IsValidKey), SqliteWords.SourceNameNotAKey)
            .Validate(static options => !Names(options).Contains(StudioSourceNames.Default, StringComparer.OrdinalIgnoreCase), SqliteWords.SourceNamedDefault)
            .Validate(static options => Names(options).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Names(options).Count(), SqliteWords.SourceNamesNotUnique);
    }

    private static IEnumerable<string> Names(SqliteOptions options) => options.DataSources.Concat(options.DatabaseSources).Select(static x => x.Name);
}
