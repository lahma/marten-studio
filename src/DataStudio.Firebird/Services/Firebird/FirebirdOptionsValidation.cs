using Microsoft.Extensions.Options;

using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>The module's own validation of <see cref="FirebirdOptions" />, after the kit's bounds (<c>DatabaseOptionsValidation</c>): the names its sources go by.</summary>
internal static class FirebirdOptionsValidation
{
    /// <summary>
    /// The names <c>AddDataSource</c> and <c>AddDatabaseSource</c> were given: each a key a URL carries, none <c>default</c> (the application's own data source's) and each
    /// unique, ignoring case, across both.
    /// </summary>
    /// <param name="builder">The module's options builder.</param>
    public static OptionsBuilder<FirebirdOptions> ValidateSourceNames(this OptionsBuilder<FirebirdOptions> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .Validate(static options => Names(options).All(StudioSourceNames.IsValidKey), FirebirdWords.SourceNameNotAKey)
            .Validate(static options => !Names(options).Contains(StudioSourceNames.Default, StringComparer.OrdinalIgnoreCase), FirebirdWords.SourceNamedDefault)
            .Validate(static options => Names(options).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Names(options).Count(), FirebirdWords.SourceNamesNotUnique);
    }

    /// <summary>The set of <c>NONE</c> columns is one the studio can decode, and so one of the names it writes into statements itself.</summary>
    /// <param name="builder">The module's options builder.</param>
    public static OptionsBuilder<FirebirdOptions> ValidateNoneCharacterSet(this OptionsBuilder<FirebirdOptions> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.Validate(
            static options => options.NoneCharacterSet is not { } name || FirebirdNoneText.IsKnown(name),
            FirebirdWords.NoneCharacterSetNotAName);
    }

    private static IEnumerable<string> Names(FirebirdOptions options) => options.DataSources.Concat(options.DatabaseSources).Select(static x => x.Name);
}
