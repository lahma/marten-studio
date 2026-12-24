using System.Text;

using DataStudio.Components;
using DataStudio.Database.Components;
using DataStudio.Database.Services.Relationships;
using DataStudio.Database.Services.Settings;

using Microsoft.AspNetCore.WebUtilities;

namespace DataStudio.Database.Services.Database;

/// <summary>The tabs of the object detail page, in the order they are drawn.</summary>
internal enum DatabaseObjectTab
{
    /// <summary>The relation's rows, where it has any this visitor may read.</summary>
    Rows,

    /// <summary>Its columns.</summary>
    Columns,

    /// <summary>Its row key, constraints, indexes and foreign keys both ways.</summary>
    Keys,

    /// <summary>Its triggers.</summary>
    Triggers,

    /// <summary>What it points at and what points at it.</summary>
    Relationships,

    /// <summary>A view's query, or the sentence that says a table has none.</summary>
    Definition,

    /// <summary>What it uses and what uses it, where the engine records dependencies.</summary>
    Uses,
}

/// <summary>A row link, read back out of a URL.</summary>
/// <param name="Schema">The relation's schema, or <see langword="null" /> when the link names none.</param>
/// <param name="Name">The relation's name, or <see langword="null" /> likewise.</param>
/// <param name="Key">The key columns and their values, in the order the link carries them.</param>
internal sealed record DatabaseRowLink(string? Schema, string? Name, IReadOnlyList<KeyValuePair<string, string>> Key);

/// <summary>
/// Builds the database browser's URLs, and reads them back.
/// </summary>
/// <remarks>
/// <para>
/// Every piece of state the three screens have is in the URL (D9): the scope, the schema, the kind tab, the
/// owner filter, the name filter, the object and its tab, and a row's key. That is what makes a link
/// somebody pastes into a chat reopen the same screen - and it is why an object's name travels as
/// <c>?name=</c> rather than as a path segment: the hand-rolled router has no catch-all segment, and a
/// Postgres identifier may contain <c>/</c>, spaces, quotes and anything else Unicode has.
/// </para>
/// <para>
/// <b>A row's key is one readable parameter per key column</b> - <c>?key.sched_name=QRTZ&amp;key.trigger_name=nightly</c>
/// - rather than one opaque token, so a person can read a pasted link and edit it to the next row by hand.
/// The <c>key.</c> prefix is what keeps a key column called <c>schema</c>, <c>store</c> or <c>name</c> from
/// colliding with the link's own parameters, and it is stripped exactly once, so a column that is itself
/// called <c>key.x</c> travels as <c>key.key.x</c> and comes back as <c>key.x</c>.
/// </para>
/// <para>
/// The page parameters come first and the scope last, which is the order the event screens' links write
/// them in: the part a person reads is at the front of the address bar. The scope's source travels under the
/// studio's own parameter (<see cref="DataStudio.Database.Services.Settings.DiagnosticsDescriptor.SourceQueryParameter" />), which is why every link here takes
/// the descriptor beside the settings.
/// </para>
/// <para>
/// <b>Links out of the browser</b> - a Marten document table to its collection, the event store to Streams - are the
/// studio's own screens and go through <see cref="IStudioLinks" />, which answers <see langword="null" /> where a
/// studio has no such screen (<see cref="ToWhereItLives" />).
/// </para>
/// </remarks>
internal static class DatabaseLinks
{
    /// <summary>The browser: the schemas, the kind tabs and the grids, below the segment the module serves the kit's pages at.</summary>
    /// <param name="descriptor">The studio's descriptor: its pages segment.</param>
    public static string BrowserRoute(StudioDescriptor descriptor) => Page(descriptor, "database");

    /// <summary>One relation's detail.</summary>
    /// <param name="descriptor">The studio's descriptor: its pages segment.</param>
    public static string ObjectRoute(StudioDescriptor descriptor) => Page(descriptor, "database/object");

    /// <summary>One row's detail.</summary>
    /// <param name="descriptor">The studio's descriptor: its pages segment.</param>
    public static string RowRoute(StudioDescriptor descriptor) => Page(descriptor, "database/row");

    /// <summary>The Relationships screen's route below the studio root.</summary>
    /// <param name="descriptor">The studio's descriptor: its pages segment.</param>
    public static string RelationshipsRoute(StudioDescriptor descriptor) => Page(descriptor, "relationships");

    /// <summary>The SQL console's page below the studio root.</summary>
    /// <param name="descriptor">The studio's descriptor: its pages segment.</param>
    public static string QueryRoute(StudioDescriptor descriptor) => Page(descriptor, "query");

    private static string Page(StudioDescriptor descriptor, string relative)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return descriptor.PagesSegment + "/" + relative;
    }

    /// <summary>The query-string key the schema travels under.</summary>
    public const string SchemaParameter = DatabasePageRoutes.DatabaseSchemaParameter;

    /// <summary>The query-string key an object's name travels under.</summary>
    public const string NameParameter = "name";

    /// <summary>The query-string key the kind tab travels under.</summary>
    public const string KindParameter = DatabasePageRoutes.DatabaseKindParameter;

    /// <summary>The query-string key the owner filter travels under.</summary>
    public const string OwnerParameter = "owner";

    /// <summary>The query-string key the name filter travels under.</summary>
    public const string FilterParameter = DatabasePageRoutes.DatabaseFilterParameter;

    /// <summary>The query-string key the object detail tab travels under.</summary>
    public const string TabParameter = "tab";

    /// <summary>What every key-column parameter of a row link starts with.</summary>
    public const string KeyParameterPrefix = "key.";

    /// <summary>The query-string key the Rows tab's sort column travels under.</summary>
    public const string SortParameter = "sort";

    /// <summary>The query-string key the Rows tab's sort direction travels under: <c>asc</c> or <c>desc</c>.</summary>
    public const string DirectionParameter = "dir";

    /// <summary>The query-string key the Rows tab's keyset cursor travels under.</summary>
    public const string CursorParameter = "cursor";

    /// <summary>The query-string key the Rows tab's page size travels under.</summary>
    public const string SizeParameter = "size";

    /// <summary>The query-string key the Rows tab's chosen columns travel under.</summary>
    public const string ColumnsParameter = "cols";

    /// <summary>The query-string key the Rows tab's paging mode travels under: <c>offset</c> or nothing.</summary>
    public const string PagingParameter = "paging";

    /// <summary>The query-string key the Rows tab's one-based page number travels under, in offset mode.</summary>
    public const string PageParameter = "page";

    /// <summary>The query-string key a row link carries the list it was opened from under.</summary>
    public const string FromParameter = "from";

    /// <summary>The browser, on one kind tab, optionally narrowed to one schema, an owner and a name.</summary>
    /// <param name="descriptor">The studio's descriptor: its source parameter.</param>
    /// <param name="scope">The scope to carry, or <see langword="null" /> for none.</param>
    /// <param name="schema">One schema, or <see langword="null" /> for every schema this visitor may see.</param>
    /// <param name="kind">The kind tab, or <see langword="null" /> for the default (tables).</param>
    /// <param name="owner">The owner filter; <see cref="DatabaseOwnerFilter.All" /> is the default and is left out.</param>
    /// <param name="nameFilter">A case-insensitive substring of the name, or <see langword="null" />.</param>
    public static string ToBrowser(
        StudioDescriptor descriptor,
        StudioScope? scope,
        string? schema = null,
        DatabaseObjectCategory? kind = null,
        DatabaseOwnerFilter owner = DatabaseOwnerFilter.All,
        string? nameFilter = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        LinkBuilder link = new(StudioLink.To(BrowserRoute(descriptor)), descriptor.SourceQueryParameter);

        link.Add(SchemaParameter, schema);
        link.Add(KindParameter, kind is { } category ? KindToken(category) : null);
        link.Add(OwnerParameter, owner == DatabaseOwnerFilter.All ? null : OwnerToken(owner));
        link.Add(FilterParameter, string.IsNullOrWhiteSpace(nameFilter) ? null : nameFilter);
        link.AddScope(scope);

        return link.ToString();
    }

    /// <summary>One relation's detail page.</summary>
    /// <param name="descriptor">The studio's descriptor: its source parameter.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="tab">The tab to open, or <see langword="null" /> for the page's own default.</param>
    /// <param name="extra">
    /// Further parameters to carry - the Rows tab's filter, sort, cursor and page size - in order. A blank
    /// value is left out.
    /// </param>
    public static string ToObject(
        StudioDescriptor descriptor,
        StudioScope? scope,
        string schema,
        string name,
        DatabaseObjectTab? tab = null,
        IReadOnlyList<KeyValuePair<string, string?>>? extra = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);

        LinkBuilder link = new(StudioLink.To(ObjectRoute(descriptor)), descriptor.SourceQueryParameter);

        link.AddAlways(SchemaParameter, schema);
        link.AddAlways(NameParameter, name);
        link.Add(TabParameter, tab is { } value ? TabToken(value) : null);

        foreach (KeyValuePair<string, string?> pair in extra ?? [])
        {
            link.Add(pair.Key, pair.Value);
        }

        link.AddScope(scope);

        return link.ToString();
    }

    /// <summary>
    /// A relation's Rows tab, optionally filtered - where "filter by this value", a reference's parent and
    /// child rows, and "referenced by" all land.
    /// </summary>
    /// <param name="descriptor">The studio's descriptor: its source parameter.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="filter">A filter in <see cref="RowFilterGrammar" />'s syntax, or <see langword="null" /> for every row.</param>
    public static string ToRows(
        StudioDescriptor descriptor,
        StudioScope? scope,
        string schema,
        string name,
        string? filter = null) =>
        ToObject(
            descriptor,
            scope,
            schema,
            name,
            DatabaseObjectTab.Rows,
            string.IsNullOrWhiteSpace(filter) ? null : [new KeyValuePair<string, string?>(FilterParameter, filter)]);

    /// <summary>The link to the Relationships screen with a view and a schema chip.</summary>
    /// <remarks>
    /// Folded in from DB-6's own link builder unchanged, the scope first and the view and schema after it, so
    /// that no href the screen already drew moves.
    /// </remarks>
    /// <param name="descriptor">The studio's descriptor: its source parameter.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="view">Documents, tables or both.</param>
    /// <param name="schema">One schema chip, or <see langword="null" /> for all of them.</param>
    public static string ToRelationships(
        StudioDescriptor descriptor,
        StudioScope? scope,
        RelationshipViewMode view,
        string? schema)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        string url = StudioScopeQuery.Append(StudioLink.To(RelationshipsRoute(descriptor)), scope, descriptor.SourceQueryParameter);

        if (RelationshipViews.Token(view) is { } token)
        {
            url = QueryHelpers.AddQueryString(url, "view", token);
        }

        return string.IsNullOrEmpty(schema)
            ? url
            : QueryHelpers.AddQueryString(url, SchemaParameter, schema);
    }

    /// <summary>
    /// Writes <c>?cols=</c>: the names comma-separated, with a comma or a backslash inside a name escaped by a
    /// backslash - a Postgres column may be called anything, and one called <c>a,b</c> must not come back as two.
    /// </summary>
    public static string FormatColumns(IEnumerable<string> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);

        return string.Join(',', columns.Select(static x => x.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(",", "\\,", StringComparison.Ordinal)));
    }

    /// <summary>Reads <c>?cols=</c> back, the escapes undone; blank names are dropped.</summary>
    public static IReadOnlyList<string> ParseColumns(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return [];
        }

        List<string> columns = [];
        StringBuilder current = new();

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];

            if (c == '\\' && i + 1 < value.Length)
            {
                current.Append(value[++i]);
            }
            else if (c == ',')
            {
                Flush();
            }
            else
            {
                current.Append(c);
            }
        }

        Flush();
        return columns;

        void Flush()
        {
            if (current.Length > 0 && !string.IsNullOrWhiteSpace(current.ToString()))
            {
                columns.Add(current.ToString());
            }

            current.Clear();
        }
    }

    /// <summary>One row's detail page, with one readable parameter per key column.</summary>
    /// <param name="descriptor">The studio's descriptor: its source parameter.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="key">
    /// The key columns and their values, in key order. An empty value is carried as one - it is a value, and
    /// a key column is never null.
    /// </param>
    /// <param name="extra">Further parameters to carry, in order; a blank value is left out.</param>
    public static string ToRow(
        StudioDescriptor descriptor,
        StudioScope? scope,
        string schema,
        string name,
        IReadOnlyList<KeyValuePair<string, string>> key,
        IReadOnlyList<KeyValuePair<string, string?>>? extra = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(key);

        LinkBuilder link = new(StudioLink.To(RowRoute(descriptor)), descriptor.SourceQueryParameter);

        link.AddAlways(SchemaParameter, schema);
        link.AddAlways(NameParameter, name);

        foreach (KeyValuePair<string, string> column in key)
        {
            ArgumentException.ThrowIfNullOrEmpty(column.Key, nameof(key));
            link.AddAlways(KeyParameterPrefix + column.Key, column.Value ?? string.Empty);
        }

        foreach (KeyValuePair<string, string?> pair in extra ?? [])
        {
            link.Add(pair.Key, pair.Value);
        }

        link.AddScope(scope);

        return link.ToString();
    }

    /// <summary>A row link's schema, name and key, read back from a URL (absolute or relative).</summary>
    /// <param name="uri">The URL. Only what follows its <c>?</c> is read; with no <c>?</c> it names nothing.</param>
    public static DatabaseRowLink ReadRow(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        string? schema = null;
        string? name = null;

        foreach (KeyValuePair<string, string> pair in Pairs(uri))
        {
            if (schema is null && string.Equals(pair.Key, SchemaParameter, StringComparison.Ordinal))
            {
                schema = pair.Value;
            }
            else if (name is null && string.Equals(pair.Key, NameParameter, StringComparison.Ordinal))
            {
                name = pair.Value;
            }
        }

        return new DatabaseRowLink(schema, name, ReadKey(uri));
    }

    /// <summary>
    /// The <c>key.&lt;column&gt;</c> parameters of a URL, in the order it carries them, the prefix stripped
    /// once. A column named twice keeps its first value: a key names each column once, so a second one is
    /// somebody's edit gone wrong, and the first is what the link was built with.
    /// </summary>
    /// <param name="uri">The URL, absolute or relative.</param>
    public static IReadOnlyList<KeyValuePair<string, string>> ReadKey(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        List<KeyValuePair<string, string>> key = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (KeyValuePair<string, string> pair in Pairs(uri))
        {
            if (!pair.Key.StartsWith(KeyParameterPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            string column = pair.Key[KeyParameterPrefix.Length..];
            if (column.Length > 0 && seen.Add(column))
            {
                key.Add(new KeyValuePair<string, string>(column, pair.Value));
            }
        }

        return key;
    }

    /// <summary>The kind tab as <c>?kind=</c> spells it.</summary>
    public static string KindToken(DatabaseObjectCategory category) => DatabasePageRoutes.KindToken(category);

    /// <summary>Reads <c>?kind=</c>, defaulting to tables.</summary>
    public static DatabaseObjectCategory ParseKind(string? token) => DatabasePageRoutes.ParseKind(token);

    /// <summary>The owner filter as <c>?owner=</c> spells it.</summary>
    public static string OwnerToken(DatabaseOwnerFilter owner) => owner switch
    {
        DatabaseOwnerFilter.Store => "marten",
        DatabaseOwnerFilter.Other => "other",
        _ => "all",
    };

    /// <summary>Reads <c>?owner=</c>, defaulting to everything.</summary>
    public static DatabaseOwnerFilter ParseOwner(string? token) => token?.Trim().ToLowerInvariant() switch
    {
        "marten" => DatabaseOwnerFilter.Store,
        "other" => DatabaseOwnerFilter.Other,
        _ => DatabaseOwnerFilter.All,
    };

    /// <summary>The object detail tab as <c>?tab=</c> spells it.</summary>
    public static string TabToken(DatabaseObjectTab tab) => tab switch
    {
        DatabaseObjectTab.Rows => "rows",
        DatabaseObjectTab.Keys => "keys",
        DatabaseObjectTab.Triggers => "triggers",
        DatabaseObjectTab.Relationships => "relationships",
        DatabaseObjectTab.Definition => "definition",
        DatabaseObjectTab.Uses => "uses",
        _ => "columns",
    };

    /// <summary>Reads <c>?tab=</c>, or <see langword="null" /> when it is absent or not a tab.</summary>
    public static DatabaseObjectTab? ParseTab(string? token) => token?.Trim().ToLowerInvariant() switch
    {
        "rows" => DatabaseObjectTab.Rows,
        "columns" => DatabaseObjectTab.Columns,
        "keys" => DatabaseObjectTab.Keys,
        "triggers" => DatabaseObjectTab.Triggers,
        "relationships" => DatabaseObjectTab.Relationships,
        "definition" => DatabaseObjectTab.Definition,
        "uses" => DatabaseObjectTab.Uses,
        _ => null,
    };

    /// <summary>
    /// Where a Marten object's data is really read, or <see langword="null" /> when that is here.
    /// </summary>
    /// <remarks>
    /// A document table's rows are read in its Documents collection and the event store's in Streams, where
    /// tenancy, soft delete, archiving and the store's serializer apply; Marten's own bookkeeping is
    /// described on the Schema screen and read nowhere. A flat-table projection or an extended schema object
    /// is relational data Marten manages on the host's behalf, and its rows are browsed right here - as is
    /// everything Marten does not own.
    /// <para>
    /// <b>Another store's object links to that store.</b> The classifier unions the declarations of every
    /// registered store that shares the database, so a document table here may be another store's - and its
    /// alias means nothing in this one's Documents, where the link would open the wrong collection or none.
    /// When <see cref="DatabaseObjectOwnership.StoreKey" /> names a store other than the scope's, the link
    /// carries that store alone, with no database and no tenant: those were this store's, and the page it
    /// lands on settles its own and authorizes the visitor for it again.
    /// </para>
    /// <para>
    /// <b>A store the visitor is not told of has nowhere to link.</b> A document table or an event table always names its store, unless the
    /// gate blanked it (<c>DatabaseGate.Present</c>): the scope's own screens would open this store's documents and streams, not that one's.
    /// </para>
    /// </remarks>
    /// <param name="links">The studio's links into its own screens; a <see langword="null" /> answer is plain text.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="ownership">Whose the object is.</param>
    public static string? ToWhereItLives(IStudioLinks links, StudioScope? scope, DatabaseObjectOwnership ownership)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(ownership);

        if (!TryScopeOf(ownership, ref scope))
        {
            return null;
        }

        return ownership.Owner switch
        {
            DatabaseObjectOwner.StoreDocument => ownership.Alias is { Length: > 0 } alias
                ? links.ToCollection(scope, alias)
                : links.ToDocuments(scope),
            DatabaseObjectOwner.StoreEventStore => links.ToStreams(scope),
            DatabaseObjectOwner.StoreInfrastructure => links.ToSchema(scope),
            _ => null,
        };
    }

    /// <summary>
    /// The pages an event table's rows are read on, of the store it belongs to (<see cref="ToWhereItLives" />'s rules); <see langword="null" /> when there is none to link.
    /// </summary>
    /// <param name="links">The studio's links into its own screens.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="ownership">Whose the table is.</param>
    public static (string Streams, string? Feed, string? Projections)? ToEventPages(IStudioLinks links, StudioScope? scope, DatabaseObjectOwnership ownership)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(ownership);

        return TryScopeOf(ownership, ref scope) && links.ToStreams(scope) is { } streams ? (streams, links.ToFeed(scope), links.ToProjections(scope)) : null;
    }

    /// <summary>Moves a scope to the store an object belongs to; <see langword="false" /> when the visitor is not told which store that is.</summary>
    private static bool TryScopeOf(DatabaseObjectOwnership ownership, ref StudioScope? scope)
    {
        if (ownership.StoreKey is not { Length: > 0 } owner)
        {
            return ownership.Owner is not (DatabaseObjectOwner.StoreDocument or DatabaseObjectOwner.StoreEventStore);
        }

        if (!string.Equals(owner, scope?.StoreKey, StringComparison.OrdinalIgnoreCase))
        {
            scope = new StudioScope(owner, string.Empty, null);
        }

        return true;
    }

    /// <summary>The title of a link that opens the console with a <c>SELECT</c> of a relation in its editor.</summary>
    public const string SelectRelationTitle = "Open the SQL console with a SELECT of this relation written into it";

    /// <summary>The title of a link that opens the console with a <c>SELECT</c> of one row in its editor.</summary>
    public const string SelectRowTitle = "Open the SQL console with a SELECT of this row written into it";

    /// <summary>
    /// The SQL console, with a <c>SELECT</c> of this relation written into it - or <see langword="null" />
    /// when its name cannot be quoted safely, in which case there is no statement to offer.
    /// </summary>
    /// <remarks>
    /// This link only fills the editor. The statement runs when the visitor presses Run, through the console's
    /// own gate: <c>RunSql</c>, the write policy, the statement guard and the read-only transaction (D13).
    /// </remarks>
    /// <param name="descriptor">The studio's descriptor: its source parameter.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    public static string? ToQueryConsole(StudioDescriptor descriptor, StudioScope? scope, string schema, string name)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        // The statement itself is written in Internal/Sql (AGENTS.md hard rule 4): text that reaches an
        // editor is text somebody may press Run on.
        if (descriptor.SqlText.SelectStatement(schema, name) is not { } statement)
        {
            return null;
        }

        LinkBuilder link = new(StudioLink.To(QueryRoute(descriptor)), descriptor.SourceQueryParameter);

        link.AddAlways("mode", "sql");
        link.AddAlways("sql", statement);
        link.AddScope(scope);

        return link.ToString();
    }

    /// <summary>
    /// The SQL console with a statement of the studio's own composing written into it - never run until the
    /// visitor presses Run, through the console's own gate (D13).
    /// </summary>
    /// <param name="descriptor">The studio's descriptor: its source parameter.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="statement">The text for the editor, from <see cref="IDatabaseSqlText" />.</param>
    public static string ToQueryConsole(StudioDescriptor descriptor, StudioScope? scope, string statement)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(statement);

        LinkBuilder link = new(StudioLink.To(QueryRoute(descriptor)), descriptor.SourceQueryParameter);

        link.AddAlways("mode", "sql");
        link.AddAlways("sql", statement);
        link.AddScope(scope);

        return link.ToString();
    }

    /// <summary>The name as a person reads it: <c>schema.name</c>, unquoted. For a module whose engine has schemas; the kit's own pages ask the module's words (<c>DatabaseText.NameOf</c>).</summary>
    public static string QualifiedName(string schema, string name) => DatabasePageRoutes.QualifiedName(schema, name);

    /// <summary>
    /// Every parameter of <paramref name="uri" />'s query string, decoded, in order. <c>+</c> is a space, as
    /// it is for Blazor's own query-parameter reader, so the two never disagree about a hand-typed link.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, string>> Pairs(string uri)
    {
        int start = uri.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            yield break;
        }

        int end = uri.IndexOf('#', start);
        string query = end < 0 ? uri[(start + 1)..] : uri[(start + 1)..end];

        foreach (string part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('=', StringComparison.Ordinal);
            string key = equals < 0 ? part : part[..equals];
            string value = equals < 0 ? string.Empty : part[(equals + 1)..];

            yield return new KeyValuePair<string, string>(Decode(key), Decode(value));
        }
    }

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));

    /// <summary>A link's text, built one escaped parameter at a time.</summary>
    private sealed class LinkBuilder
    {
        private readonly StringBuilder builder;
        private readonly string sourceParameter;
        private bool first = true;

        public LinkBuilder(string path, string sourceParameter)
        {
            builder = new StringBuilder(path);
            this.sourceParameter = sourceParameter;
        }

        /// <summary>Adds a parameter unless its value is null or blank.</summary>
        public void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                AddAlways(key, value);
            }
        }

        /// <summary>Adds a parameter whatever its value is, an empty one included.</summary>
        public void AddAlways(string key, string value)
        {
            builder.Append(first ? '?' : '&')
                .Append(Uri.EscapeDataString(key))
                .Append('=')
                .Append(Uri.EscapeDataString(value));

            first = false;
        }

        /// <summary>Adds the studio's source parameter, <c>db</c> and <c>tenant</c>, each only when it is set.</summary>
        public void AddScope(StudioScope? scope)
        {
            if (scope is null)
            {
                return;
            }

            Add(sourceParameter, scope.StoreKey);
            Add(StudioScopeQuery.DatabaseIdParameter, scope.DatabaseId);
            Add(StudioScopeQuery.TenantIdParameter, scope.TenantId);
        }

        public override string ToString() => builder.ToString();
    }
}
