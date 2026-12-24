using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>Which rule of the statement check refused a statement.</summary>
internal enum FirebirdRefusal
{
    /// <summary>Allowed.</summary>
    None,

    /// <summary>Something the tokenizer does not read.</summary>
    Unreadable,

    /// <summary>No statement.</summary>
    Empty,

    /// <summary>More than one statement.</summary>
    MoreThanOne,

    /// <summary>The first word is not <c>SELECT</c> or <c>WITH</c>.</summary>
    NotARead,

    /// <summary><c>NEXT VALUE</c>.</summary>
    NextValue,

    /// <summary><c>GEN_ID(</c>.</summary>
    GenId,

    /// <summary><c>RDB$PROFILER</c>.</summary>
    Profiler,

    /// <summary><c>RDB$SET_CONTEXT(</c>.</summary>
    SetContext,

    /// <summary><c>WITH LOCK</c>.</summary>
    WithLock,

    /// <summary><c>?</c>: the provider would send the statement with nothing for it, and show no rows and no error.</summary>
    Parameter,

    /// <summary>A name whose use can change state.</summary>
    Reaches,

    /// <summary>A name the catalog cannot judge, and the console has no login of its own.</summary>
    CannotJudge,
}

/// <summary>What the statement check says.</summary>
/// <param name="Refusal">Which rule refused it, or <see cref="FirebirdRefusal.None" />.</param>
/// <param name="Message">What to tell the person who typed it; empty when allowed.</param>
/// <param name="Token">What was found, or the first word of an allowed statement.</param>
/// <param name="Position">Where it was found, zero-based.</param>
internal sealed record FirebirdCheckResult(FirebirdRefusal Refusal, string Message, string? Token, int Position)
{
    /// <summary>Whether the statement may run.</summary>
    public bool Allowed => Refusal == FirebirdRefusal.None;
}

/// <summary>
/// The statement check of the SQL console (D58): the read-only transaction refuses most writes and not all of them, so a typed statement is one <c>SELECT</c> or
/// <c>WITH</c> that names nothing whose use changes state. A false refusal is acceptable; a false pass is not.
/// </summary>
internal static class FirebirdStatementCheck
{
    /// <summary>Checks <paramref name="statement" />.</summary>
    /// <param name="statement">As typed.</param>
    /// <param name="map">The reach check's verdicts, read in the transaction that will run it.</param>
    /// <param name="hasConsoleLogin">Whether it runs on <c>ConsoleDataSource</c>'s login, which what the catalog cannot judge is left to.</param>
    /// <param name="inProcess">
    /// Whether the engine runs in the application's process: nothing is left to a login then, for a routine that ends the engine would end the application.
    /// </param>
    public static FirebirdCheckResult Check(string statement, FirebirdReachMap map, bool hasConsoleLogin, bool inProcess = false)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(map);

        FirebirdTokens read = FirebirdTokenizer.Read(statement);

        if (!read.IsComplete)
        {
            return Refuse(FirebirdRefusal.Unreadable, FirebirdWords.StatementUnreadable(read.Fault + 1), null, read.Fault);
        }

        IReadOnlyList<FirebirdToken> tokens = read.Significant();

        if (tokens.Count == 0)
        {
            return Refuse(FirebirdRefusal.Empty, FirebirdWords.StatementEmpty, null, 0);
        }

        for (int i = 0; i < tokens.Count - 1; i++)
        {
            if (tokens[i].IsSymbol(';'))
            {
                return Refuse(FirebirdRefusal.MoreThanOne, FirebirdWords.OneStatement(tokens[i].Start + 1), ";", tokens[i].Start);
            }
        }

        if (!tokens[0].IsWord("SELECT") && !tokens[0].IsWord("WITH"))
        {
            return Refuse(FirebirdRefusal.NotARead, FirebirdWords.OnlyReads(tokens[0].Text), tokens[0].Text, tokens[0].Start);
        }

        return Words(tokens) ?? Names(tokens, map, new Unjudged(!hasConsoleLogin || inProcess, inProcess)) ?? new FirebirdCheckResult(FirebirdRefusal.None, string.Empty, tokens[0].Value, tokens[0].Start);
    }

    private static FirebirdCheckResult Refuse(FirebirdRefusal refusal, string message, string? token, int position) => new(refusal, message, token, position);

    /// <summary>What is refused wherever it appears, whatever the database holds.</summary>
    private static FirebirdCheckResult? Words(IReadOnlyList<FirebirdToken> tokens)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            FirebirdToken token = tokens[i];

            if (token.IsSymbol('?'))
            {
                return Refuse(FirebirdRefusal.Parameter, FirebirdWords.NotAllowed("?", FirebirdRefusal.Parameter, token.Start + 1), "?", token.Start);
            }

            if (!token.IsName)
            {
                continue;
            }

            string upper = token.Value.ToUpperInvariant();
            FirebirdToken? next = i + 1 < tokens.Count ? tokens[i + 1] : null;
            bool called = next?.IsSymbol('(') == true;

            (FirebirdRefusal Refusal, string Found)? refused =
                token.IsWord("NEXT") && next?.IsWord("VALUE") == true ? (FirebirdRefusal.NextValue, "NEXT VALUE")
                : upper == "GEN_ID" && called ? (FirebirdRefusal.GenId, "GEN_ID")
                : upper == FirebirdReach.Profiler ? (FirebirdRefusal.Profiler, FirebirdReach.Profiler)
                : upper == "RDB$SET_CONTEXT" && called ? (FirebirdRefusal.SetContext, "RDB$SET_CONTEXT")
                : token.IsWord("WITH") && next?.IsWord("LOCK") == true ? (FirebirdRefusal.WithLock, "WITH LOCK")
                : null;

            if (refused is { } found)
            {
                return Refuse(found.Refusal, FirebirdWords.NotAllowed(found.Found, found.Refusal, token.Start + 1), found.Found, token.Start);
            }
        }

        return null;
    }

    /// <summary>Every name of the statement, looked up in the map as a relation, a routine, a package and a domain.</summary>
    private static FirebirdCheckResult? Names(IReadOnlyList<FirebirdToken> tokens, FirebirdReachMap map, Unjudged unjudged)
    {
        HashSet<string> named = new(tokens.Where(static x => x.IsName).Select(static x => x.Value), StringComparer.Ordinal);
        // A natural join reads, and so computes, every column its two sides have in common without naming one.
        bool everyColumn = tokens.Any(static x => x.IsSymbol('*') || x.IsWord("NATURAL"));

        foreach (FirebirdToken token in tokens)
        {
            if (!token.IsName)
            {
                continue;
            }

            foreach (FirebirdReachVerdict verdict in (FirebirdReachVerdict[]) [map.OfRelation(token.Value), map.OfRoutine(token.Value), map.OfPackage(token.Value), map.OfDomain(token.Value)])
            {
                if (Judge(token, token.Value, verdict, unjudged) is { } refused)
                {
                    return refused;
                }
            }

            // A table whose columns reach: the statement may name the table, and not those columns nor all of them.
            foreach ((string column, FirebirdReachVerdict verdict) in map.ReachingColumnsOf(token.Value))
            {
                if ((everyColumn || named.Contains(column)) && Judge(token, token.Value + "." + column, verdict, unjudged) is { } refused)
                {
                    return refused;
                }
            }
        }

        return null;
    }

    /// <summary>What becomes of a name the catalog cannot judge: whether it is refused, and whether that is because the engine runs in the application's process.</summary>
    private readonly record struct Unjudged(bool Refused, bool InProcess);

    private static FirebirdCheckResult? Judge(FirebirdToken token, string what, FirebirdReachVerdict verdict, Unjudged unjudged) => verdict.Kind switch
    {
        FirebirdReachKind.Reaches => Refuse(FirebirdRefusal.Reaches, FirebirdWords.NameReaches(what, verdict.Reason, token.Start + 1), what, token.Start),
        FirebirdReachKind.CannotJudge when unjudged.Refused =>
            Refuse(FirebirdRefusal.CannotJudge, FirebirdWords.NameCannotBeJudged(what, verdict.Reason, token.Start + 1, unjudged.InProcess), what, token.Start),
        _ => null,
    };
}
