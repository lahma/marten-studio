using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>What the reach check says of one object.</summary>
internal enum FirebirdReachKind
{
    /// <summary>Using it changes nothing.</summary>
    Safe,

    /// <summary>Using it can change state: a sequence, a monitoring table, or a package that does.</summary>
    Reaches,

    /// <summary>The catalog cannot say what using it does.</summary>
    CannotJudge,
}

/// <summary>A verdict and why, in words of the module (<see cref="FirebirdWords" />).</summary>
/// <param name="Kind">The verdict.</param>
/// <param name="Reason">Why: <c>reads the sequence S1</c>, <c>through the function F</c>; empty when safe.</param>
internal sealed record FirebirdReachVerdict(FirebirdReachKind Kind, string Reason)
{
    /// <summary>Using it changes nothing.</summary>
    public static FirebirdReachVerdict Safe { get; } = new(FirebirdReachKind.Safe, string.Empty);
}

/// <summary>Which of the two kinds of routine one is; Firebird keeps a name for each.</summary>
internal enum FirebirdRoutineKind
{
    /// <summary>A stored procedure.</summary>
    Procedure,

    /// <summary>A stored function.</summary>
    Function,
}

/// <summary>One row of <c>RDB$DEPENDENCIES</c>.</summary>
/// <param name="Dependent">The object that uses the other.</param>
/// <param name="DependentType">Its type code.</param>
/// <param name="DependedOn">The object used.</param>
/// <param name="DependedOnType">Its type code.</param>
/// <param name="Package">The package of the object used, when it is a packaged routine.</param>
internal sealed record FirebirdDependency(string Dependent, int DependentType, string DependedOn, int DependedOnType, string? Package);

/// <summary>A column of a relation and the field that says what it is.</summary>
internal sealed record FirebirdColumnField(string Relation, string Column, string Field);

/// <summary>A table or view; an external table is one whose rows are a file outside the database.</summary>
internal sealed record FirebirdRelationRow(string Name, bool IsView, string? ViewSource, bool IsExternalFile = false);

/// <summary>A computed field and the expression it computes.</summary>
internal sealed record FirebirdComputedField(string Name, string? Source);

/// <summary>A domain that has a check, which the server runs when a value is made that domain's, and not when a column of it is read.</summary>
internal sealed record FirebirdDomainCheck(string Name, string? Source);

/// <summary>A stored procedure or function; a packaged one is judged as its package.</summary>
internal sealed record FirebirdRoutineRow(FirebirdRoutineKind Kind, string Name, string? Package, string? Source, bool IsExternal);

/// <summary>A package.</summary>
internal sealed record FirebirdPackageRow(string Name, bool IsSystem, string? HeaderSource, string? BodySource);

/// <summary>Everything of the catalog the reach check reads.</summary>
internal sealed record FirebirdReachRows(
    IReadOnlyList<FirebirdDependency> Dependencies,
    IReadOnlyList<FirebirdRelationRow> Relations,
    IReadOnlyList<FirebirdColumnField> Columns,
    IReadOnlyList<FirebirdComputedField> ComputedFields,
    IReadOnlyList<FirebirdDomainCheck> DomainChecks,
    IReadOnlyList<FirebirdRoutineRow> Routines,
    IReadOnlyList<FirebirdPackageRow> Packages)
{
    /// <summary>A catalog with nothing in it.</summary>
    public static FirebirdReachRows Empty { get; } = new([], [], [], [], [], [], []);
}

/// <summary>
/// What of a database can change state when it is used, and what cannot be judged (D58). Names are exactly as the catalog has them, without the blanks at their end.
/// A name the map does not know is <see cref="FirebirdReachKind.Safe" />.
/// </summary>
internal sealed class FirebirdReachMap
{
    private readonly IReadOnlyDictionary<string, FirebirdReachVerdict> relations;
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, FirebirdReachVerdict>> columns;
    private readonly IReadOnlyDictionary<string, FirebirdReachVerdict> routines;
    private readonly IReadOnlyDictionary<string, FirebirdReachVerdict> packages;
    private readonly IReadOnlyDictionary<string, FirebirdReachVerdict> domains;

    internal FirebirdReachMap(
        IReadOnlyDictionary<string, FirebirdReachVerdict> relations,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, FirebirdReachVerdict>> columns,
        IReadOnlyDictionary<string, FirebirdReachVerdict> routines,
        IReadOnlyDictionary<string, FirebirdReachVerdict> packages,
        IReadOnlyDictionary<string, FirebirdReachVerdict> domains)
    {
        this.relations = relations;
        this.columns = columns;
        this.routines = routines;
        this.packages = packages;
        this.domains = domains;
    }

    /// <summary>
    /// The verdict on reading a relation as a whole: a view whose query or one of whose columns reaches, or a monitoring table. A table some of whose columns reach is
    /// safe here: see <see cref="ReachingColumnsOf" />.
    /// </summary>
    public FirebirdReachVerdict OfRelation(string name) =>
        FirebirdReach.IsMonitoring(name)
            ? new FirebirdReachVerdict(FirebirdReachKind.Reaches, FirebirdWords.OfMonitoring)
            : relations.GetValueOrDefault(name, FirebirdReachVerdict.Safe);

    /// <summary>The verdict on reading one column.</summary>
    public FirebirdReachVerdict OfColumn(string relation, string column) =>
        columns.TryGetValue(relation, out IReadOnlyDictionary<string, FirebirdReachVerdict>? found)
            ? found.GetValueOrDefault(column, FirebirdReachVerdict.Safe)
            : FirebirdReachVerdict.Safe;

    /// <summary>The columns of a relation that are not safe to read.</summary>
    public IReadOnlyDictionary<string, FirebirdReachVerdict> ReachingColumnsOf(string relation) =>
        columns.GetValueOrDefault(relation) ?? new Dictionary<string, FirebirdReachVerdict>(StringComparer.Ordinal);

    /// <summary>The verdict on calling a routine outside a package: of the procedure and the function of that name, the worse.</summary>
    public FirebirdReachVerdict OfRoutine(string name) => routines.GetValueOrDefault(name, FirebirdReachVerdict.Safe);

    /// <summary>The verdict on calling anything of a package.</summary>
    public FirebirdReachVerdict OfPackage(string name) => packages.GetValueOrDefault(name, FirebirdReachVerdict.Safe);

    /// <summary>
    /// The verdict on making a value of a domain's, which runs the domain's check: a cast to it, or a parameter, an output or a variable of it. Reading a table's
    /// column of the domain runs no check: see <see cref="OfColumn" />.
    /// </summary>
    public FirebirdReachVerdict OfDomain(string name) => domains.GetValueOrDefault(name, FirebirdReachVerdict.Safe);
}

/// <summary>
/// The closure of the reach check (D58), over rows alone: it follows <c>RDB$DEPENDENCIES</c> from what changes state - a sequence, a monitoring table, a package that
/// does - and from what cannot be judged, to everything that uses it. The sources are scanned as well, because the catalog does not record everything: a restore
/// loses what a declared sub-routine calls, so every name of a source is also a use of what has that name. A source that writes to a table cannot be judged.
/// </summary>
internal static class FirebirdReach
{
    private const int ViewType = 1;
    private const int ComputedType = 3;
    private const int ValidationType = 4;
    private const int ProcedureType = 5;
    private const int FieldType = 9;
    private const int SequenceType = 14;
    private const int FunctionType = 15;
    private const int PackageHeaderType = 18;
    private const int PackageBodyType = 19;

    /// <summary>The system packages that change nothing. Every other one does until somebody has read about it.</summary>
    private static readonly HashSet<string> HarmlessSystemPackages = new(StringComparer.Ordinal) { "RDB$TIME_ZONE_UTIL", "RDB$BLOB_UTIL" };

    /// <summary>The package of the profiler, which creates and fills tables in a transaction of its own.</summary>
    internal const string Profiler = "RDB$PROFILER";

    private enum Kind
    {
        Relation,
        AnyColumn,
        Field,
        Procedure,
        Function,
        Package,

        /// <summary>A domain's check, apart from <see cref="Field" />: a column of the domain is read without running it.</summary>
        Domain,
    }

    private readonly record struct Node(Kind Kind, string Name);

    /// <summary>Whether <paramref name="name" /> is one of the monitoring tables.</summary>
    public static bool IsMonitoring(string name) => name.StartsWith("MON$", StringComparison.Ordinal);

    /// <summary>The verdicts on everything <paramref name="rows" /> holds.</summary>
    public static FirebirdReachMap Close(FirebirdReachRows rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        HashSet<string> unsafePackages = new(
            rows.Packages.Where(static x => x.IsSystem && !HarmlessSystemPackages.Contains(x.Name)).Select(static x => x.Name),
            StringComparer.Ordinal) { Profiler };
        Graph graph = new(Named(rows, unsafePackages));

        // What the catalog records comes first: of two reasons of the same weight the first one stays, and the catalog's names the thing.
        foreach (FirebirdDependency dependency in rows.Dependencies)
        {
            if (DependentOf(dependency) is { } dependent)
            {
                Follow(graph, dependent, dependency, unsafePackages);
            }
        }

        foreach (FirebirdPackageRow package in rows.Packages)
        {
            Node node = new(Kind.Package, package.Name);

            if (package.IsSystem)
            {
                if (unsafePackages.Contains(package.Name))
                {
                    graph.Seed(node, FirebirdReachKind.Reaches, FirebirdWords.UsesSystemPackage(package.Name));
                }

                continue;
            }

            if (package.BodySource is null)
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.SourceHidden);
            }

            Scan(graph, node, package.HeaderSource);
            Scan(graph, node, package.BodySource);
        }

        foreach (FirebirdRoutineRow routine in rows.Routines)
        {
            if (routine.Package is { } package)
            {
                // Judged as its package, whose body is its source; an external routine of a package has none there.
                if (routine.IsExternal)
                {
                    graph.Seed(new Node(Kind.Package, package), FirebirdReachKind.CannotJudge, FirebirdWords.IsExternal);
                }

                continue;
            }

            Node node = new(routine.Kind == FirebirdRoutineKind.Procedure ? Kind.Procedure : Kind.Function, routine.Name);

            if (routine.IsExternal)
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.IsExternal);
            }
            else if (routine.Source is null)
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.SourceHidden);
            }

            Scan(graph, node, routine.Source);
        }

        HashSet<string> views = new(rows.Relations.Where(static x => x.IsView).Select(static x => x.Name), StringComparer.Ordinal);

        // A view's column that is an expression has a field of its own with no source, ever: the view's query is its source, and the view is judged by that. A field a
        // table has as well is the table's computed column, whose source a login may not see.
        HashSet<string> expressionsOfViews = new(rows.Columns.Where(x => views.Contains(x.Relation)).Select(static x => x.Field), StringComparer.Ordinal);
        expressionsOfViews.ExceptWith(rows.Columns.Where(x => !views.Contains(x.Relation)).Select(static x => x.Field));

        foreach (FirebirdComputedField field in rows.ComputedFields)
        {
            Node node = new(Kind.Field, field.Name);

            if (field.Source is null && !expressionsOfViews.Contains(field.Name))
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.SourceHidden);
            }

            Scan(graph, node, field.Source);
        }

        foreach (FirebirdDomainCheck check in rows.DomainChecks)
        {
            Node node = new(Kind.Domain, check.Name);

            if (check.Source is null)
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.SourceHidden);
            }

            Scan(graph, node, check.Source);
        }

        foreach (FirebirdRelationRow relation in rows.Relations)
        {
            Node node = new(Kind.Relation, relation.Name);

            // What uses a relation uses it whole or through any of its columns.
            graph.Inherit(new Node(Kind.AnyColumn, relation.Name), node);

            if (IsMonitoring(relation.Name))
            {
                graph.Seed(node, FirebirdReachKind.Reaches, FirebirdWords.ReadsMonitoringTable(relation.Name));
            }

            // Reading it opens a file the database does not hold.
            if (relation.IsExternalFile)
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.IsExternalTable);
            }

            if (!relation.IsView)
            {
                continue;
            }

            if (relation.ViewSource is null)
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.SourceHidden);
            }

            Scan(graph, node, relation.ViewSource);
        }

        foreach (FirebirdColumnField column in rows.Columns)
        {
            graph.Inherit(new Node(Kind.AnyColumn, column.Relation), new Node(Kind.Field, column.Field));

            // A view any of whose columns reaches, reaches: its query computes them.
            if (views.Contains(column.Relation))
            {
                graph.Inherit(new Node(Kind.Relation, column.Relation), new Node(Kind.Field, column.Field));
            }
        }

        return graph.Close(rows);
    }

    /// <summary>What a source may mean by a name, where the catalog has such a thing: and the reason its user is given, or the thing's own.</summary>
    private static Dictionary<string, List<(Node Used, string? Through)>> Named(FirebirdReachRows rows, HashSet<string> unsafePackages)
    {
        Dictionary<string, List<(Node Used, string? Through)>> named = new(StringComparer.Ordinal);

        void Add(Kind kind, string name, string? through)
        {
            if (!named.TryGetValue(name, out List<(Node, string?)>? things))
            {
                named[name] = things = [];
            }

            things.Add((new Node(kind, name), through));
        }

        foreach (FirebirdRoutineRow routine in rows.Routines.Where(static x => x.Package is null))
        {
            if (routine.Kind == FirebirdRoutineKind.Procedure)
            {
                Add(Kind.Procedure, routine.Name, FirebirdWords.ThroughProcedure(routine.Name));
            }
            else
            {
                Add(Kind.Function, routine.Name, FirebirdWords.ThroughFunction(routine.Name));
            }
        }

        foreach (FirebirdPackageRow package in rows.Packages)
        {
            Add(Kind.Package, package.Name, unsafePackages.Contains(package.Name) ? null : FirebirdWords.ThroughPackage(package.Name));
        }

        foreach (FirebirdRelationRow relation in rows.Relations)
        {
            Add(Kind.AnyColumn, relation.Name, FirebirdWords.ThroughRelation(relation.Name));
        }

        foreach (FirebirdDomainCheck check in rows.DomainChecks)
        {
            Add(Kind.Domain, check.Name, FirebirdWords.ThroughDomainCheck(check.Name));
        }

        return named;
    }

    private static Node? DependentOf(FirebirdDependency dependency) => dependency.DependentType switch
    {
        ViewType => new Node(Kind.Relation, dependency.Dependent),
        ComputedType => new Node(Kind.Field, dependency.Dependent),
        ValidationType => new Node(Kind.Domain, dependency.Dependent),
        ProcedureType => new Node(Kind.Procedure, dependency.Dependent),
        FunctionType => new Node(Kind.Function, dependency.Dependent),
        PackageHeaderType or PackageBodyType => new Node(Kind.Package, dependency.Dependent),
        _ => null,
    };

    private static void Follow(Graph graph, Node dependent, FirebirdDependency dependency, HashSet<string> unsafePackages)
    {
        string name = dependency.DependedOn;

        // A packaged routine is judged as its package, and a system package by what is known of it.
        if (dependency.Package is { Length: > 0 } package)
        {
            if (unsafePackages.Contains(package))
            {
                graph.Seed(dependent, FirebirdReachKind.Reaches, FirebirdWords.UsesSystemPackage(package));
            }
            else
            {
                graph.Use(dependent, new Node(Kind.Package, package), FirebirdWords.ThroughPackage(package));
            }

            return;
        }

        switch (dependency.DependedOnType)
        {
            case SequenceType:
                graph.Seed(dependent, FirebirdReachKind.Reaches, FirebirdWords.ReadsSequence(name));
                break;

            case 0 or ViewType when IsMonitoring(name):
                graph.Seed(dependent, FirebirdReachKind.Reaches, FirebirdWords.ReadsMonitoringTable(name));
                break;

            case 0 or ViewType:
                graph.Use(dependent, new Node(Kind.AnyColumn, name), FirebirdWords.ThroughRelation(name));
                break;

            case ComputedType:
                graph.Use(dependent, new Node(Kind.Field, name), null);
                break;

            // A domain, as the type of a parameter, a variable or a cast: what makes a value of it runs its check.
            case FieldType:
                graph.Use(dependent, new Node(Kind.Field, name), null);
                graph.Use(dependent, new Node(Kind.Domain, name), FirebirdWords.ThroughDomainCheck(name));
                break;

            case ProcedureType:
                graph.Use(dependent, new Node(Kind.Procedure, name), FirebirdWords.ThroughProcedure(name));
                break;

            case FunctionType:
                graph.Use(dependent, new Node(Kind.Function, name), FirebirdWords.ThroughFunction(name));
                break;

            case PackageHeaderType or PackageBodyType:
                if (unsafePackages.Contains(name))
                {
                    graph.Seed(dependent, FirebirdReachKind.Reaches, FirebirdWords.UsesSystemPackage(name));
                }
                else
                {
                    graph.Use(dependent, new Node(Kind.Package, name), FirebirdWords.ThroughPackage(name));
                }

                break;

            default:
                break;
        }
    }

    /// <summary>What a stored source says of itself, whatever the catalog records of it.</summary>
    private static void Scan(Graph graph, Node node, string? source)
    {
        if (source is null)
        {
            return;
        }

        // The server reads some text the tokenizer does not ("1=1then"), so what follows it is looked at too: a routine that resets the session is refused whoever asks.
        FirebirdTokens read = FirebirdTokenizer.Read(source, pastFaults: true);

        if (!read.IsComplete)
        {
            graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.SourceUnreadable);
        }

        IReadOnlyList<FirebirdToken> tokens = read.Significant();

        for (int i = 0; i < tokens.Count; i++)
        {
            FirebirdToken token = tokens[i];

            if (!token.IsName)
            {
                continue;
            }

            string upper = token.Value.ToUpperInvariant();
            FirebirdToken? next = i + 1 < tokens.Count ? tokens[i + 1] : null;

            graph.Mention(node, token.Value);

            if (upper == "GEN_ID" && next?.IsSymbol('(') == true)
            {
                graph.Seed(node, FirebirdReachKind.Reaches, FirebirdWords.SourceCallsGenId);
            }
            else if (token.IsWord("NEXT") && next?.IsWord("VALUE") == true)
            {
                graph.Seed(node, FirebirdReachKind.Reaches, FirebirdWords.SourceReadsNextValue);
            }
            else if (token.IsWord("POST_EVENT"))
            {
                // In an autonomous transaction, which commits, the event is sent though the read is rolled back.
                graph.Seed(node, FirebirdReachKind.Reaches, FirebirdWords.SourcePostsEvent);
            }
            else if (token.IsWord("ALTER") && next?.IsWord("SESSION") == true)
            {
                // Refused whoever asks: on 5.0.4, ALTER SESSION RESET inside a routine ends the server's process, and every connection with it.
                graph.Seed(node, FirebirdReachKind.Reaches, FirebirdWords.SourceResetsSession);
            }
            else if (token.IsWord("INSERT") || token.IsWord("UPDATE") || token.IsWord("DELETE") || token.IsWord("MERGE"))
            {
                // A read-only transaction writes to a global temporary table, and runs what hangs on it. Which table a write reaches is not followed.
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.SourceWrites);
            }
            else if (upper == Profiler)
            {
                graph.Seed(node, FirebirdReachKind.Reaches, FirebirdWords.UsesSystemPackage(Profiler));
            }
            else if (IsMonitoring(upper))
            {
                graph.Seed(node, FirebirdReachKind.Reaches, FirebirdWords.ReadsMonitoringTable(upper));
            }
            else if (token.IsWord("EXECUTE") && next?.IsWord("STATEMENT") == true)
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.RunsDynamicSql);
            }
            else if (token.IsWord("ON") && next?.IsWord("EXTERNAL") == true)
            {
                graph.Seed(node, FirebirdReachKind.CannotJudge, FirebirdWords.RunsOnAnotherDatabase);
            }
        }
    }

    /// <summary>The verdicts so far, and who uses whom. A verdict only ever gets worse, so a cycle ends.</summary>
    private sealed class Graph(Dictionary<string, List<(Node Used, string? Through)>> named)
    {
        private readonly HashSet<(Node User, string Name)> mentioned = [];
        private readonly List<(Node User, string Name)> mentions = [];
        private readonly Dictionary<Node, FirebirdReachVerdict> verdicts = [];
        private readonly Dictionary<Node, List<(Node User, string? Through)>> users = [];
        private readonly Queue<Node> changed = new();

        public void Seed(Node node, FirebirdReachKind kind, string reason)
        {
            if (Rank(kind) > Rank(Of(node).Kind))
            {
                verdicts[node] = new FirebirdReachVerdict(kind, reason);
                changed.Enqueue(node);
            }
        }

        /// <summary><paramref name="user" /> uses <paramref name="used" />; its reason says through what, or is <paramref name="used" />'s own.</summary>
        public void Use(Node user, Node used, string? through)
        {
            if (!users.TryGetValue(used, out List<(Node, string?)>? list))
            {
                users[used] = list = [];
            }

            list.Add((user, through));
        }

        /// <summary><paramref name="user" /> is <paramref name="used" />, as far as a verdict goes.</summary>
        public void Inherit(Node user, Node used) => Use(user, used, null);

        /// <summary>A name in a source of <paramref name="user" />'s: a use of everything that has that name, once.</summary>
        public void Mention(Node user, string name)
        {
            if (named.ContainsKey(name) && mentioned.Add((user, name)))
            {
                mentions.Add((user, name));
            }
        }

        public FirebirdReachMap Close(FirebirdReachRows rows)
        {
            Follow();

            // The names of the sources count only once everything the catalog records has been followed: its reason stays, for it names the thing that is used.
            foreach ((Node user, string name) in mentions)
            {
                foreach ((Node used, string? through) in named[name])
                {
                    Use(user, used, through);

                    if (Of(used) is { Kind: not FirebirdReachKind.Safe } found)
                    {
                        Seed(user, found.Kind, through ?? found.Reason);
                    }
                }
            }

            Follow();

            Dictionary<string, FirebirdReachVerdict> relations = new(StringComparer.Ordinal);
            Dictionary<string, FirebirdReachVerdict> routines = new(StringComparer.Ordinal);
            Dictionary<string, FirebirdReachVerdict> packages = new(StringComparer.Ordinal);
            Dictionary<string, FirebirdReachVerdict> domains = new(StringComparer.Ordinal);

            foreach ((Node node, FirebirdReachVerdict verdict) in verdicts)
            {
                if (node.Kind == Kind.Relation)
                {
                    relations[node.Name] = verdict;
                }
                else if (node.Kind == Kind.Package)
                {
                    packages[node.Name] = verdict;
                }
                else if (node.Kind == Kind.Domain)
                {
                    // Said of the domain's name in a statement, as of what uses it: it is the check that does it.
                    domains[node.Name] = verdict with { Reason = FirebirdWords.ThroughDomainCheck(node.Name) };
                }
                else if (node.Kind is Kind.Procedure or Kind.Function
                    && (!routines.TryGetValue(node.Name, out FirebirdReachVerdict? other) || Rank(verdict.Kind) > Rank(other.Kind)))
                {
                    routines[node.Name] = verdict;
                }
            }

            Dictionary<string, Dictionary<string, FirebirdReachVerdict>> columns = new(StringComparer.Ordinal);

            foreach (FirebirdColumnField column in rows.Columns)
            {
                FirebirdReachVerdict verdict = Of(new Node(Kind.Field, column.Field));

                if (verdict.Kind == FirebirdReachKind.Safe)
                {
                    continue;
                }

                if (!columns.TryGetValue(column.Relation, out Dictionary<string, FirebirdReachVerdict>? of))
                {
                    columns[column.Relation] = of = new(StringComparer.Ordinal);
                }

                of[column.Column] = verdict;
            }

            return new FirebirdReachMap(
                relations,
                columns.ToDictionary(static x => x.Key, static x => (IReadOnlyDictionary<string, FirebirdReachVerdict>) x.Value, StringComparer.Ordinal),
                routines,
                packages,
                domains);
        }

        /// <summary>Gives every verdict to what uses the thing it is on.</summary>
        private void Follow()
        {
            while (changed.TryDequeue(out Node node))
            {
                if (!users.TryGetValue(node, out List<(Node User, string? Through)>? list))
                {
                    continue;
                }

                FirebirdReachVerdict verdict = Of(node);

                foreach ((Node user, string? through) in list)
                {
                    Seed(user, verdict.Kind, through ?? verdict.Reason);
                }
            }
        }

        private FirebirdReachVerdict Of(Node node) => verdicts.GetValueOrDefault(node, FirebirdReachVerdict.Safe);

        /// <summary>What can change state says more than what cannot be judged, which no login excuses.</summary>
        private static int Rank(FirebirdReachKind kind) => kind switch
        {
            FirebirdReachKind.Reaches => 2,
            FirebirdReachKind.CannotJudge => 1,
            _ => 0,
        };
    }
}
