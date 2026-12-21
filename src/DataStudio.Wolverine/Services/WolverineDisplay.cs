using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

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

    /// <summary>
    /// A time Wolverine recorded, or <see langword="null" /> for none: a message that failed before its time was read is stored at minus infinity, which reaches the module as <see cref="DateTimeOffset.MinValue" />
    /// (the first year), and no time of that year is a time a message was sent or failed.
    /// </summary>
    /// <param name="time">The time as Wolverine returned it.</param>
    public static DateTimeOffset? Recorded(DateTimeOffset? time) => time is { Year: > 1 } known ? known : null;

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

    /// <summary>
    /// An address as the module may draw it: without its user info and its fragment, the value of every query parameter and of every <c>;</c>-parameter masked (<c>?code=•••</c>, <c>;jsessionid=•••</c>, the names kept), and, in an <c>http</c> or <c>https</c> address or one with no
    /// scheme, a path segment that looks like a token masked whole. Scheme, host, port and the short, meaningful segments of the path (<c>/api/orders</c>) are left as they are. Addresses can carry a secret (a webhook's <c>?code=</c>, a <c>user:password@</c>, a Slack,
    /// Discord or Telegram token that is a segment of the path), and Wolverine's HTTP transport makes an endpoint's address the outbound URL itself, so every address the module draws goes through here (D57).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>By hand, for every string.</b> System.Uri would normalize what it parses (a trailing slash, a lower-cased host, an escaped path) and cannot parse a relative or a malformed address at all, so the same rule is applied to the text of an
    /// absolute address, a relative one and one that is neither, and an address that carries nothing is returned as the same text (so that it still equals what a filter compares it with).
    /// </para>
    /// <para>
    /// The rule: everything from the first <c>#</c> is dropped; the user info is whatever stands before the last <c>@</c> of the authority, which is the text after <c>scheme://</c> (or after a leading <c>//</c>, or from the start of a string with
    /// no scheme) up to the first <c>/</c> or <c>\</c>, and it is removed with its <c>@</c>; the query is what follows the first <c>?</c>, split at <c>&amp;</c>: <c>name=value</c> becomes <c>name=•••</c> (a pair with an empty value is left,
    /// there is nothing to hide), and a pair with no <c>=</c> becomes <c>•••</c> whole, because a bare token is as likely to be the secret as to be a name. The path is what follows the authority, split at <c>/</c> and <c>\</c>: in each segment a
    /// <c>;</c>-parameter's value is masked the same way, and, in an <c>http</c> or <c>https</c> address or one with no scheme only, a segment of <see cref="TokenSegmentLength" /> characters or more, or one that holds <c>:</c>, <c>=</c> or <c>%</c> (not counting its <c>;</c>-parameters), is masked whole. An
    /// <c>@</c> in the path stays.
    /// </para>
    /// </remarks>
    /// <param name="address">The address, or any text that is shown as one.</param>
    public static string Address(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        string text = address;
        int fragment = text.IndexOf('#', StringComparison.Ordinal);

        if (fragment >= 0)
        {
            text = text[..fragment];
        }

        string? query = null;
        int mark = text.IndexOf('?', StringComparison.Ordinal);

        if (mark >= 0)
        {
            query = text[(mark + 1)..];
            text = text[..mark];
        }

        (int start, int end) = Authority(text);
        string authority = WithoutUserInfo(text.AsSpan(start, end - start));
        string path = MaskedPath(text.AsSpan(end), TokensInPath(text, start) || HoldsAnotherAddress(text, start));
        string cleaned = string.Concat(text.AsSpan(0, start), authority, path);

        return string.IsNullOrEmpty(query) ? cleaned : cleaned + "?" + MaskedQuery(query);
    }

    /// <summary>
    /// Whether the path of an address can hold a webhook's token: an address whose scheme, trimmed, ends with <c>http</c> or <c>https</c> (ignoring case, so a URL glued to a word in text counts), and one with no scheme (a relative one, or one that only looks like a host and a path). The path of any other scheme
    /// (<c>rabbitmq://queue/checkout-orders-queue</c>, <c>kafka://topic/checkout.confirmed.v1</c>, an agent's) names a queue, a topic or a projection and keeps its segments, however long.
    /// </summary>
    private static bool TokensInPath(string text, int authorityStart)
    {
        if (authorityStart < 3 || !text.AsSpan(authorityStart - 3, 3).SequenceEqual("://"))
        {
            return true;
        }

        // Recognised by its ending, trimmed: a URL glued to the word before it in text (Callbackhttps://), a padded scheme and a compound one (git+https://) are web addresses too. None of Wolverine's own schemes ends so
        // (local, rabbitmq, kafka, sqs, azureservicebus, pubsub, tcp, wolverinedb, event-subscriptions).
        ReadOnlySpan<char> scheme = text.AsSpan(0, authorityStart - 3).Trim();

        return scheme.EndsWith("http", StringComparison.OrdinalIgnoreCase) || scheme.EndsWith("https", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether what follows the scheme holds a second <c>://</c>: two addresses joined by <c>,</c> or <c>;</c> in free text are one match of <see cref="AddressInText" />, judged by its first scheme alone, so the second one's path
    /// (a webhook's token) would be kept. No single Wolverine address has a nested <c>://</c> after its own, so their paths stay. Looked for from the start of the authority and not of the path, because with <c>;</c> the second
    /// address's <c>:</c> ends the first's authority and its <c>//</c> begins the path.
    /// </summary>
    private static bool HoldsAnotherAddress(string text, int authorityStart) =>
        authorityStart > 0 && text.AsSpan(authorityStart).Contains("://", StringComparison.Ordinal);

    /// <summary>The shortest path segment that is taken for a token and masked whole: Slack's, Discord's and Telegram's tokens are 24, 68 and 35 characters, a meaningful segment (<c>orders</c>, <c>webhooks</c>) is shorter.</summary>
    public const int TokenSegmentLength = 16;

    /// <summary>
    /// Free text that may hold addresses (a node's description, a node record's, a dead letter's exception message, its failure title and a header's value): each <c>scheme://…</c> in it goes through <see cref="Address(string)" />, the
    /// rest is as it was. Wolverine's HTTP transport writes the outbound URL into its own error message.
    /// </summary>
    /// <param name="text">The text.</param>
    public static string AddressesIn(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return text.Contains("://", StringComparison.Ordinal) ? AddressInText.Replace(text, static match => AddressWithTrailingPunctuation(match.Value)) : text;
    }

    /// <summary>A match of <see cref="AddressInText" /> cleaned, without the <c>)</c>, <c>.</c> or <c>,</c> that ends the sentence it stands in when the address has no <c>(</c>: those are left where they were, after it.</summary>
    private static string AddressWithTrailingPunctuation(string match)
    {
        int end = match.Length;

        if (!match.Contains('(', StringComparison.Ordinal))
        {
            while (end > 0 && match[end - 1] is ')' or '.' or ',')
            {
                end--;
            }
        }

        return Address(match[..end]) + match[end..];
    }

    private static readonly Regex AddressInText = new(@"[A-Za-z][A-Za-z0-9+.\-]*://[^\s""'<>]+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Where the authority is: after <c>scheme://</c> or a leading <c>//</c>, else from the start; it ends at the first <c>/</c> or <c>\</c>.</summary>
    private static (int Start, int End) Authority(string text)
    {
        int start = 0;
        int scheme = text.IndexOf("://", StringComparison.Ordinal);

        if (scheme > 0 && IsScheme(text.AsSpan(0, scheme)))
        {
            start = scheme + 3;
        }
        else if (text.StartsWith("//", StringComparison.Ordinal))
        {
            start = 2;
        }

        int end = text.AsSpan(start).IndexOfAny('/', '\\');

        return (start, end < 0 ? text.Length : start + end);
    }

    private static string WithoutUserInfo(ReadOnlySpan<char> authority)
    {
        int at = authority.LastIndexOf('@');

        return (at < 0 ? authority : authority[(at + 1)..]).ToString();
    }

    /// <summary>The path, from its first separator, with each segment cleaned and the separators kept as they were.</summary>
    private static string MaskedPath(ReadOnlySpan<char> path, bool tokens)
    {
        if (path.IsEmpty)
        {
            return string.Empty;
        }

        StringBuilder result = new(path.Length);
        int segmentStart = 0;

        for (int i = 0; i <= path.Length; i++)
        {
            if (i < path.Length && path[i] is not ('/' or '\\'))
            {
                continue;
            }

            result.Append(MaskedSegment(path[segmentStart..i], tokens));

            if (i < path.Length)
            {
                result.Append(path[i]);
            }

            segmentStart = i + 1;
        }

        return result.ToString();
    }

    private static string MaskedSegment(ReadOnlySpan<char> segment, bool tokens)
    {
        int parameters = segment.IndexOf(';');
        ReadOnlySpan<char> name = parameters < 0 ? segment : segment[..parameters];

        if (tokens && (name.Length >= TokenSegmentLength || name.IndexOfAny(':', '=', '%') >= 0))
        {
            return WolverineText.MaskedQueryValue;
        }

        if (parameters < 0)
        {
            return segment.ToString();
        }

        StringBuilder result = new(segment.Length);
        result.Append(name);

        foreach (string parameter in segment[(parameters + 1)..].ToString().Split(';'))
        {
            int equals = parameter.IndexOf('=', StringComparison.Ordinal);

            result.Append(';');
            result.Append(equals < 0 ? (parameter.Length == 0 ? string.Empty : WolverineText.MaskedQueryValue) : equals == parameter.Length - 1 ? parameter : parameter[..(equals + 1)] + WolverineText.MaskedQueryValue);
        }

        return result.ToString();
    }

    /// <summary>Whether what stands before a <c>://</c> is a scheme for this rule's purpose: anything with no slash in it, so that a malformed scheme (a space, a stray character) still ends where the authority begins and its user info is removed.</summary>
    private static bool IsScheme(ReadOnlySpan<char> scheme) => scheme.IndexOfAny('/', '\\') < 0;

    private static string MaskedQuery(string query)
    {
        List<string> pairs = [];

        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=', StringComparison.Ordinal);

            pairs.Add(equals < 0 ? WolverineText.MaskedQueryValue : equals == pair.Length - 1 ? pair : pair[..(equals + 1)] + WolverineText.MaskedQueryValue);
        }

        return string.Join('&', pairs);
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

    /// <summary>The element type of an array type's full name (<c>Some.Namespace.Item[]</c>: <c>Some.Namespace.Item</c>; a jagged array's innermost one), or <see langword="null" /> when the name is not that of a one-dimensional array.</summary>
    /// <param name="typeName">The type's full name as Wolverine stores it.</param>
    public static string? ArrayElement(string typeName)
    {
        string element = typeName;

        while (element.EndsWith("[]", StringComparison.Ordinal))
        {
            element = element[..^2];
        }

        return element.Length == 0 || element.Length == typeName.Length ? null : element;
    }

    /// <summary>The short name of what a batch handler is handed in batches: the array type with its last <c>[]</c> removed (<c>Item[]</c>: <c>Item</c>; a jagged <c>Item[][]</c>: <c>Item[]</c>), shortened as <see cref="ShortName(string)" /> does, or <see langword="null" /> when the name is not an array's.</summary>
    /// <param name="typeName">The message type's full name as Wolverine stores it.</param>
    public static string? BatchElementName(string typeName)
    {
        ArgumentNullException.ThrowIfNull(typeName);

        return ArrayElement(typeName) is null ? null : ShortName(typeName[..^2]);
    }

    /// <summary>
    /// A type's name without its namespace (the full name stays in a title), for a name of the plain <c>Namespace.Type</c> shape; an array is its element's short name and the brackets (<c>Item[]</c>, #290), and any other shape (generic, nested) is shown whole. A name whose last segment is a version
    /// (<see cref="VersionSegment" />: <c>v1</c>, <c>V2</c>, <c>v1beta1</c>), as a CloudEvent type's is (<c>com.example.session.reserved.v1</c>), keeps the segment before it too (<c>reserved.v1</c>), so that two names that differ only before
    /// their version do not both read <c>v1</c> (#275).
    /// </summary>
    /// <param name="typeName">The type's full name as Wolverine stores it.</param>
    public static string ShortName(string typeName)
    {
        // An array is its element's short name and the brackets, which is how a batch handler's message type reads (#290); the element is shortened by the same rules, so a generic or nested one stays whole.
        if (ArrayElement(typeName) is { } element)
        {
            return ShortName(element) + typeName[element.Length..];
        }

        if (typeName.IndexOfAny(['`', '<', '[', '+']) >= 0)
        {
            return typeName;
        }

        int dot = typeName.LastIndexOf('.');

        if (dot < 0 || dot == typeName.Length - 1)
        {
            return typeName;
        }

        if (VersionSegment.IsMatch(typeName.AsSpan(dot + 1)))
        {
            int before = typeName.LastIndexOf('.', dot - 1 < 0 ? 0 : dot - 1);

            // The segment before the version, when there is one that is not empty: a lone version stays whole.
            if (dot > 0 && before != dot - 1)
            {
                return typeName[(before + 1)..];
            }
        }

        return typeName[(dot + 1)..];
    }

    /// <summary>A name's last segment that is a version: <c>v</c> or <c>V</c>, digits, then any letters and digits (<c>v1</c>, <c>V2</c>, <c>v1beta1</c>).</summary>
    private static readonly Regex VersionSegment = new("^[vV][0-9]+([a-zA-Z0-9]*)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The most characters an address takes in a table's cell (<see cref="ShortAddress(string)" />).</summary>
    public const int ShortAddressLength = 32;

    /// <summary>
    /// An address as a table cell shows it: as it is when it holds at most <see cref="ShortAddressLength" /> characters, else its scheme and <c>://</c>, <c>…</c>, and as many of its last characters as make that length (an address
    /// with no <c>://</c>: <c>…</c> and its last <c>ShortAddressLength - 1</c> characters). What tells local queues or topics apart is the ending, so the ending stays. It only shortens a value already cleaned by <see cref="Address(string)" /> or
    /// <see cref="AddressesIn(string)" />: whatever was masked stays masked, and the whole cleaned value is the cell's title.
    /// </summary>
    /// <param name="cleaned">The cleaned address.</param>
    public static string ShortAddress(string cleaned)
    {
        ArgumentNullException.ThrowIfNull(cleaned);

        if (cleaned.Length <= ShortAddressLength)
        {
            return cleaned;
        }

        int scheme = cleaned.IndexOf("://", StringComparison.Ordinal);
        string head = scheme > 0 && scheme + 3 < ShortAddressLength - 1 ? cleaned[..(scheme + 3)] : string.Empty;

        return head + "…" + cleaned[^(ShortAddressLength - head.Length - 1)..];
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

    /// <summary>A listener of this node in words: what it is doing, <c>faulted</c> when its receiver faulted, and the messages it holds (<c>paused, 4 queued</c>).</summary>
    /// <param name="listener">The listener.</param>
    public static string Listener(WolverineListenerInfo listener)
    {
        ArgumentNullException.ThrowIfNull(listener);

        string status = listener.Status switch
        {
            WolverineListenerStatus.Accepting => WolverineText.ListenerAccepting,
            WolverineListenerStatus.TooBusy => WolverineText.ListenerTooBusy,
            WolverineListenerStatus.Paused => WolverineText.ListenerPaused,
            WolverineListenerStatus.Stopped => WolverineText.ListenerStopped,
            WolverineListenerStatus.GloballyLatched => WolverineText.ListenerGloballyLatched,
            _ => WolverineText.ListenerUnknown,
        };

        return listener.ReceiverHasFaulted
            ? $"{status}, {WolverineText.ListenerFaulted}, {WolverineText.ListenerQueued(Number(listener.QueueCount))}"
            : $"{status}, {WolverineText.ListenerQueued(Number(listener.QueueCount))}";
    }
}
