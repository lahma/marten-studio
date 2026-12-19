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

    /// <summary>
    /// A node's agents grouped by the scheme of their URI, as the page lists them: the leader (<c>wolverine</c>), the durability agents (<c>wolverinedb</c>), event subscriptions (<c>event-subscriptions</c>) and then every other scheme (the
    /// listeners and the rest) by name. An agent that is no URI is listed under the scheme "other". Each group's agents are sorted.
    /// </summary>
    /// <param name="agents">The agents' URIs.</param>
    public static IReadOnlyList<(string Title, IReadOnlyList<string> Agents)> AgentGroups(IReadOnlyList<string> agents)
    {
        ArgumentNullException.ThrowIfNull(agents);

        SortedDictionary<string, List<string>> bySchemes = new(StringComparer.Ordinal);

        foreach (string agent in agents)
        {
            string scheme = Uri.TryCreate(agent, UriKind.Absolute, out Uri? uri) ? uri.Scheme : "other";

            if (!bySchemes.TryGetValue(scheme, out List<string>? group))
            {
                group = [];
                bySchemes[scheme] = group;
            }

            group.Add(agent);
        }

        List<(string Title, IReadOnlyList<string> Agents)> result = [];

        foreach (string known in new[] { "wolverine", "wolverinedb", "event-subscriptions" })
        {
            if (bySchemes.Remove(known, out List<string>? group))
            {
                group.Sort(StringComparer.Ordinal);
                result.Add((known switch
                {
                    "wolverine" => WolverineText.AgentGroupLeader,
                    "wolverinedb" => WolverineText.AgentGroupDurability,
                    _ => WolverineText.AgentGroupEventSubscriptions,
                }, group));
            }
        }

        foreach ((string scheme, List<string> group) in bySchemes)
        {
            group.Sort(StringComparer.Ordinal);
            result.Add((WolverineText.AgentGroupOther(scheme), group));
        }

        return result;
    }

    /// <summary>A type's name without its namespace (the full name stays in a title), for a name of the plain <c>Namespace.Type</c> shape; any other shape (generic, array, nested) is shown whole.</summary>
    /// <param name="typeName">The type's full name as Wolverine stores it.</param>
    public static string ShortName(string typeName)
    {
        if (typeName.IndexOfAny(['`', '<', '[', '+']) >= 0)
        {
            return typeName;
        }

        int dot = typeName.LastIndexOf('.');

        return dot < 0 || dot == typeName.Length - 1 ? typeName : typeName[(dot + 1)..];
    }

    /// <summary>The first line of a message, cut at 160 characters.</summary>
    /// <param name="text">The text.</param>
    public static string FirstLine(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        string line = end < 0 ? text : text[..end];

        return line.Length <= 160 ? line : line[..160] + "…";
    }

    /// <summary>A span in the largest of days, hours and minutes it fills, or the word for less than a minute.</summary>
    /// <param name="span">The span; its sign is ignored.</param>
    public static string Duration(TimeSpan span)
    {
        TimeSpan length = span.Duration();

        if (length < TimeSpan.FromMinutes(1))
        {
            return WolverineText.LessThanAMinute;
        }

        if (length < TimeSpan.FromHours(1))
        {
            return WolverineText.Minutes(Number((long) length.TotalMinutes));
        }

        return length < TimeSpan.FromDays(1)
            ? WolverineText.Hours(Number((long) length.TotalHours))
            : WolverineText.Days(Number((long) length.TotalDays));
    }

    /// <summary>A time against now, both ways: <c>in 5 minutes</c> for one that has not come, <c>3 minutes ago</c> for one that has.</summary>
    /// <param name="time">The time.</param>
    /// <param name="now">Now.</param>
    public static string Relative(DateTimeOffset time, DateTimeOffset now) =>
        time > now ? WolverineText.InTime(Duration(time - now)) : WolverineText.TimeAgo(Duration(now - time));
}
