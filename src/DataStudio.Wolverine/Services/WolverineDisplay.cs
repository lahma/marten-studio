using System.Globalization;

namespace DataStudio.Wolverine.Services;

/// <summary>How the module writes what it shows: numbers as the other monitors write them (thousands separated, the invariant rules), and a store by its database and schema.</summary>
internal static class WolverineDisplay
{
    /// <summary>A count, thousands separated with the invariant culture's separator.</summary>
    /// <param name="value">The count.</param>
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>A count, or the word for a count that was not read.</summary>
    /// <param name="value">The count, or <see langword="null" />.</param>
    public static string Number(long? value) => value is { } known ? Number(known) : WolverineText.NotRead;

    /// <summary>A noun in its singular or plural form for a count.</summary>
    /// <param name="count">The count.</param>
    /// <param name="singular">The singular.</param>
    /// <param name="plural">The plural.</param>
    public static string Noun(long count, string singular, string plural) => count == 1 ? singular : plural;

    /// <summary>
    /// A store as <c>{database}/{schema}</c>, read from the address Wolverine gives it (<c>wolverinedb://{engine}/{server}/{database}/{schema}</c>); an address of another shape is shown whole.
    /// </summary>
    /// <param name="store">The store's address.</param>
    public static string StoreName(string store)
    {
        if (!Uri.TryCreate(store, UriKind.Absolute, out Uri? uri) || !string.Equals(uri.Scheme, "wolverinedb", StringComparison.OrdinalIgnoreCase))
        {
            return store;
        }

        // The engine is the host of the address, then the server, the database and the schema are its path segments.
        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        return segments.Length == 3
            ? Uri.UnescapeDataString(segments[1]) + "/" + Uri.UnescapeDataString(segments[2])
            : store;
    }

    /// <summary>The words for a store's kind.</summary>
    /// <param name="kind">The kind.</param>
    public static string Kind(WolverineStoreKind kind) => kind switch
    {
        WolverineStoreKind.Main => WolverineText.KindMain,
        WolverineStoreKind.TenantDatabase => WolverineText.KindTenantDatabase,
        _ => WolverineText.KindAncillary,
    };

    /// <summary>The words for a read that did not give its counts.</summary>
    /// <param name="failure">The failure.</param>
    public static string Failure(WolverineReadFailure failure) => failure switch
    {
        WolverineReadFailure.TimedOut => WolverineText.FailureTimeout,
        WolverineReadFailure.Unreachable => WolverineText.FailureUnreachable,
        WolverineReadFailure.MissingTables => WolverineText.FailureMissingTables,
        _ => WolverineText.FailureOther,
    };
}
