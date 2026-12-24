using System.Globalization;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Schema;

namespace DataStudio.Database.Components.Pages.Database;

/// <summary>
/// How the database browser says things: kinds, owners, estimates, sizes and the default order. One place,
/// so the grids, the rail and the object header never spell the same fact two ways.
/// </summary>
internal static class DatabasePresentation
{
    /// <summary>What a kind is called in a sentence or a badge.</summary>
    public static string KindLabel(DatabaseObjectKind kind) => kind switch
    {
        DatabaseObjectKind.PartitionedTable => "partitioned table",
        DatabaseObjectKind.View => "view",
        DatabaseObjectKind.MaterializedView => "materialized view",
        DatabaseObjectKind.ForeignTable => "foreign table",
        DatabaseObjectKind.Function => "function",
        DatabaseObjectKind.Procedure => "procedure",
        DatabaseObjectKind.Aggregate => "aggregate",
        DatabaseObjectKind.WindowFunction => "window function",
        DatabaseObjectKind.Trigger => "trigger",
        DatabaseObjectKind.Sequence => "sequence",
        DatabaseObjectKind.EnumType => "enum",
        DatabaseObjectKind.DomainType => "domain",
        DatabaseObjectKind.RangeType => "range",
        DatabaseObjectKind.CompositeType => "composite",
        DatabaseObjectKind.Package => "package",
        DatabaseObjectKind.Exception => "exception",
        _ => "table",
    };

    /// <summary>
    /// What a policy's refusal of a link adds under the service's own sentence: the module's sentence that the structure is still shown - so a visitor the
    /// policy refuses knows why some tables are listed at all - or <see langword="null" /> for any other refusal.
    /// </summary>
    /// <remarks>
    /// Only for the two policies. Either of them refusing <c>BrowseDatabase</c> leaves the structure
    /// in view (D27), which a visitor who has just been told their account may not browse the database cannot be
    /// expected to guess; a capability or <c>ReadOnly</c> refusal is the whole studio's, and already says what
    /// the host would change. It says nothing about the object asked for, so it is as neutral as the panel.
    /// </remarks>
    public static string? StructureStillShown(DatabaseRefusal refusal, DatabaseText text) =>
        refusal is DatabaseRefusal.WritePolicy or DatabaseRefusal.StorePolicy ? text.StructureStillShownByPolicy : null;

    /// <summary>A routine's kind, short enough for a narrow column.</summary>
    public static string RoutineKindShort(DatabaseObjectKind kind) => kind switch
    {
        DatabaseObjectKind.Procedure => "proc",
        DatabaseObjectKind.Aggregate => "agg",
        DatabaseObjectKind.WindowFunction => "window",
        _ => "fn",
    };

    /// <summary>A kind tab's label.</summary>
    /// <param name="category">The kind.</param>
    /// <param name="text">The studio's words: what the engine calls a declared type.</param>
    public static string CategoryLabel(DatabaseObjectCategory category, DatabaseText text) => category switch
    {
        DatabaseObjectCategory.Views => "Views",
        DatabaseObjectCategory.Functions => "Functions",
        DatabaseObjectCategory.Triggers => "Triggers",
        DatabaseObjectCategory.Sequences => "Sequences",
        DatabaseObjectCategory.Types => char.ToUpperInvariant(text.UserTypeNoun[0]) + text.UserTypeNoun[1..] + "s",
        DatabaseObjectCategory.Packages => "Packages",
        DatabaseObjectCategory.Exceptions => "Exceptions",
        _ => "Tables",
    };

    /// <summary>A count of one kind, as a noun phrase: "14 tables", "1 view".</summary>
    /// <param name="category">The kind.</param>
    /// <param name="count">How many.</param>
    /// <param name="text">The studio's words: what the engine calls a declared type.</param>
    public static string CountOf(DatabaseObjectCategory category, int count, DatabaseText text)
    {
        string noun = category switch
        {
            DatabaseObjectCategory.Views => count == 1 ? "view" : "views",
            DatabaseObjectCategory.Functions => count == 1 ? "function" : "functions",
            DatabaseObjectCategory.Triggers => count == 1 ? "trigger" : "triggers",
            DatabaseObjectCategory.Sequences => count == 1 ? "sequence" : "sequences",
            DatabaseObjectCategory.Types => count == 1 ? text.UserTypeNoun : text.UserTypeNoun + "s",
            DatabaseObjectCategory.Packages => count == 1 ? "package" : "packages",
            DatabaseObjectCategory.Exceptions => count == 1 ? "exception" : "exceptions",
            _ => count == 1 ? "table" : "tables",
        };

        return Number(count) + " " + noun;
    }

    /// <summary>Tables and views together, as object detail's rail counts them: "14 tables", "11 tables, 3 views".</summary>
    /// <param name="tables">How many tables.</param>
    /// <param name="views">How many views.</param>
    /// <param name="text">The studio's words.</param>
    public static string RelationsOf(int tables, int views, DatabaseText text) =>
        views == 0
            ? CountOf(DatabaseObjectCategory.Tables, tables, text)
            : CountOf(DatabaseObjectCategory.Tables, tables, text) + ", " + CountOf(DatabaseObjectCategory.Views, views, text);

    /// <summary>
    /// The kind tab a link asks for, or the first the module draws when the module has no such kind (SQLite has no functions, sequences or types): a link written by hand, or for another
    /// module, opens the browser rather than an empty tab that is not there.
    /// </summary>
    /// <param name="token">The <c>?kind=</c> value.</param>
    /// <param name="descriptor">The module's descriptor: the kinds it draws.</param>
    public static DatabaseObjectCategory ParseKind(string? token, StudioDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        DatabaseObjectCategory asked = DatabaseLinks.ParseKind(token);

        return descriptor.ObjectCategories.Contains(asked)
            ? asked
            : descriptor.ObjectCategories.Count > 0 ? descriptor.ObjectCategories[0] : DatabaseObjectCategory.Tables;
    }

    /// <summary>
    /// A relation's row estimate (D8): <c>~1,204</c>, the module's words for a table that has none (<see cref="DatabaseText.NoRowEstimate" />),
    /// and a dash for a view or a foreign table, which have no rows of their own to estimate.
    /// </summary>
    /// <param name="relation">The relation.</param>
    /// <param name="text">The studio's words.</param>
    public static string Rows(DatabaseRelationSummary relation, DatabaseText text)
    {
        ArgumentNullException.ThrowIfNull(relation);
        ArgumentNullException.ThrowIfNull(text);

        if (relation.EstimatedRows is { } rows)
        {
            return "~" + Number(rows);
        }

        return HasNoOwnRows(relation.Kind) ? "—" : text.NoRowEstimate;
    }

    /// <summary>What the estimate is, for its tooltip.</summary>
    /// <param name="relation">The relation.</param>
    /// <param name="text">The studio's words: the engine's name.</param>
    public static string RowsTitle(DatabaseRelationSummary relation, DatabaseText text)
    {
        ArgumentNullException.ThrowIfNull(relation);
        ArgumentNullException.ThrowIfNull(text);

        if (relation.EstimatedRows is not null)
        {
            return text.EstimatedRowsTitle;
        }

        return relation.Kind switch
        {
            DatabaseObjectKind.View => "A view keeps no rows of its own; each read runs its query",
            DatabaseObjectKind.ForeignTable => "A foreign table's rows live on the remote server",
            _ => text.NoRowEstimateTitle,
        };
    }

    /// <summary>A relation's size, or a dash where there is nothing stored locally.</summary>
    public static string Size(DatabaseRelationSummary relation)
    {
        ArgumentNullException.ThrowIfNull(relation);

        // A size the engine does not know is unknown, never "0 B".
        if (relation.SizeBytes is not { } size)
        {
            return "—";
        }

        return size <= 0 && HasNoOwnRows(relation.Kind) ? "—" : SchemaFormat.Bytes(size);
    }

    /// <summary>A number, grouped, culture-invariant.</summary>
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>What an owner is called in the owner column when there is no link to make of it.</summary>
    /// <param name="ownership">Whose the object is.</param>
    /// <param name="text">The studio's words: the store's name.</param>
    public static string OwnerLabel(DatabaseObjectOwnership ownership, DatabaseText text)
    {
        ArgumentNullException.ThrowIfNull(ownership);
        ArgumentNullException.ThrowIfNull(text);

        return ownership.Owner switch
        {
            DatabaseObjectOwner.StoreDocument => ownership.Alias ?? "document table",
            DatabaseObjectOwner.StoreEventStore => "event store",
            DatabaseObjectOwner.StoreProjectionOrExtended => text.StoreName + "-managed",
            DatabaseObjectOwner.StoreInfrastructure => text.StoreName + " internal",
            _ => ownership.RecognisedAs ?? text.OwnerNotAStore,
        };
    }

    /// <summary>What an owner means, for the badge's tooltip.</summary>
    /// <param name="ownership">Whose the object is.</param>
    /// <param name="text">The studio's words for what the <c>mt_</c> rule calls Marten's own.</param>
    public static string OwnerTitle(DatabaseObjectOwnership ownership, DatabaseText text)
    {
        ArgumentNullException.ThrowIfNull(ownership);
        ArgumentNullException.ThrowIfNull(text);

        return ownership.Owner switch
        {
            DatabaseObjectOwner.StoreDocument =>
                "A " + text.StoreName + " document table. Its rows are browsed in Documents, where tenancy, soft delete and the serializer apply.",
            DatabaseObjectOwner.StoreEventStore =>
                "Part of " + text.StoreName + "'s event store. Its rows are browsed in Streams, the Feed and Projections.",
            DatabaseObjectOwner.StoreProjectionOrExtended =>
                "Relational data " + text.StoreName + " manages for this application - a flat-table projection or an extended schema object. Its rows are browsable here.",
            DatabaseObjectOwner.StoreInfrastructure => text.StoreInternalTitle,
            _ when ownership.RecognisedAs is { } hint =>
                "Recognised by name as " + hint + ". A guess from the name, not something the database says.",
            _ => "Not " + text.StoreName + "'s: this application's own, or another library's.",
        };
    }

    /// <summary>
    /// The browser's default order: what Marten does not own first - that is what somebody opens this
    /// screen to find - then by schema and name.
    /// </summary>
    public static IOrderedEnumerable<T> DefaultOrder<T>(IEnumerable<T> items)
        where T : DatabaseObjectSummary =>
        items
            .OrderBy(static x => x.Ownership.IsStore)
            .ThenBy(static x => x.Schema, StringComparer.Ordinal)
            .ThenBy(static x => x.Name, StringComparer.Ordinal);

    /// <summary>The value of <c>aria-sort</c> for a header, or <see langword="null" /> when it is not the sorted one.</summary>
    public static string? AriaSort(bool sorted, bool descending) =>
        sorted ? (descending ? "descending" : "ascending") : null;

    /// <summary>Whether a kind keeps no rows of its own, so an estimate and a size mean nothing for it.</summary>
    private static bool HasNoOwnRows(DatabaseObjectKind kind) =>
        kind is DatabaseObjectKind.View or DatabaseObjectKind.ForeignTable;
}
