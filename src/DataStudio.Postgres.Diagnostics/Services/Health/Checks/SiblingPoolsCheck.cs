using System.Globalization;

using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Services.Connection;

namespace DataStudio.Postgres.Services.Health.Checks;

/// <summary>
/// C18: two or more Npgsql pools of this process connect to the data source's database as the same login, so the process can
/// open more connections than any one pool's ceiling says.
/// </summary>
/// <remarks>
/// <para>
/// <b>Counted from the pools' own names.</b> Npgsql reports every pool to its meter under the pool's name, which is the data
/// source's connection string unless it was given a <c>Name</c> (<c>NpgsqlDataSource.Name = name ?? ConnectionString</c>, Npgsql
/// 9.0.4). The sweep parses each name in memory and compares the sorted <c>host:port</c> list, the database and the login with the
/// data source's own (<see cref="ConnectionPoolSiblings" />), and keeps only the counts. <b>No name, host, connection string or
/// password is ever kept or shown</b> (NP-DESIGN §2).
/// </para>
/// <para>
/// <b>Named pools are identified, not guessed (issue #56).</b> A name that is not a connection string - a data source the host
/// built with <c>NpgsqlDataSourceBuilder.Name</c>, directly or in the builder callback that <c>AddNpgsqlDataSource</c> and Aspire
/// take (neither sets a name of its own), or, on Npgsql 11, any data source with an <c>Application Name</c>, which that Npgsql
/// reports its pool under when it has no <c>Name</c> - is looked up among the data sources the studio already resolves
/// (<see cref="NamedPoolIdentities" />, never a host's database source) and counted like an unnamed pool with that data source's
/// identity, when exactly one data source reports under the name. A named pool no resolved data source has, one several share, or
/// one the bounded walk did not reach stays unidentified, and the check says it did not judge it: a quiet C18 is then not proof,
/// and the verdict and the evidence count the pools it could not tell.
/// </para>
/// <para>
/// <b>An unpooled data source is not a pool (issue #251).</b> From Npgsql 10 the meter reports the usage of every data source but a
/// ceiling only for a pooling one, so a reading under those instruments without a ceiling is a data source with <c>Pooling=false</c>,
/// decided reading by reading (a host whose data sources are all unpooled, behind a pooler as C17 advises, has no pool at all): it is
/// counted apart (<see cref="ConnectionPoolSiblings.Unpooled" />), never as a pool, a name to identify or a pool without a ceiling.
/// Npgsql 8 and 9 do not read an unpooled data source, so under their instruments a reading without a ceiling stays a pool without one.
/// </para>
/// <para>
/// <b>Why Info.</b> Several pools are often deliberate (a pool per tenant database is a different database and is not counted;
/// a Wolverine pool beside Marten's is common). What the finding adds is the arithmetic: each pool may open its own Maximum Pool
/// Size, so N pools of 100 can hold 100 × N connections of this process on one database - C01 and C03 judge one pool, and this is
/// the sum they miss. The remedy is one shared <c>NpgsqlDataSource</c>.
/// </para>
/// <para>
/// <b>Not checked without a meter.</b> The pools are read from the process's Npgsql meter (<c>SessionPoolObserver</c>); where it
/// cannot be observed the check is "not checked", never quiet.
/// </para>
/// </remarks>
[HealthCheck("C18", HealthArea.Connections, HealthCostTier.Catalog, "Several pools to one database in this process", Reads = HealthCheckAttributeBase.ReadsConnection)]
internal sealed class SiblingPoolsCheck : HealthCheck<ConnectionFacts>
{
    /// <inheritdoc />
    public override async Task<ConnectionFacts> GatherAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ConnectionFacts facts = await ConnectionCheckSupport.ReadAsync(context).ConfigureAwait(false);

        if (facts.Siblings is null)
        {
            throw new HealthCheckUnavailableException(
                facts.SiblingsNotObserved
                ?? "This process's Npgsql pools cannot be observed (no pool name could be read from Npgsql's meter), so pools that share a database are not counted.");
        }

        return facts;
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(ConnectionFacts facts, HealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        ConnectionPoolSiblings? siblings = facts.Siblings;

        if (siblings is null)
        {
            return HealthVerdict.Quiet(facts.SiblingsNotObserved ?? "This process's Npgsql pools were not observed.");
        }

        if (siblings.Pools < 2)
        {
            return HealthVerdict.Quiet(QuietNote(siblings));
        }

        string pools = siblings.Pools.ToString(CultureInfo.InvariantCulture);

        // Issue #91: a named pool the studio cannot identify may connect anywhere, so it never makes the finding appear, and it is never
        // said to connect here; but the title says how many there are, so "2" is not read as all the pools this process holds.
        int named = siblings.UnparsedNames - siblings.NoHost;

        List<HealthEvidence> evidence = [new("Pools to this database as this login", pools)];

        if (named > 0)
        {
            evidence.Add(new("Named pools not identified", named.ToString(CultureInfo.InvariantCulture)));
        }

        if (siblings.NoHost > 0)
        {
            evidence.Add(new("Pools named by a connection string with no host, not identified", siblings.NoHost.ToString(CultureInfo.InvariantCulture)));
        }

        evidence.Add(new("Maximum Pool Size, added up", Ceilings(siblings)));

        if (siblings.Unpooled > 0)
        {
            evidence.Add(new(
                "Unpooled data sources in this process, not counted",
                siblings.Unpooled.ToString(CultureInfo.InvariantCulture)
                    + (siblings.UnpooledConnections is { } open ? ", " + Counted(open, "connection", "connections") + " open now" : string.Empty)));
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "C18",
            Severity = HealthSeverity.Info,
            Title = pools + " Npgsql pools in this process connect to this database as the same login"
                + (named > 0
                    ? ", and " + named.ToString(CultureInfo.InvariantCulture) + " more named " + (named == 1 ? "pool" : "pools") + " could not be identified"
                    : string.Empty),
            WhyItMatters =
                "Every NpgsqlDataSource has a pool of its own, and each may open up to its own Maximum Pool Size. Several pools to one "
                + "database add up: the process can hold the sum of their ceilings, more than any one of them says, so C01's saturation "
                + "and C03's headroom, which judge one pool at a time, understate what this process can ask of the server. They also "
                + "idle and retire separately, so the server holds more idle connections than one shared pool would."
                + (siblings.UnparsedNames > 0
                    ? " The pools that could not be identified are pools of this process that the studio could not compare with this one - a "
                        + "data source it does not resolve, or a connection string that names no host - so they may add to the connections "
                        + "this process holds on the same server; they are not in the count of pools above or in the sum."
                    : string.Empty),
            Evidence = evidence,
            Caveat =
                "Counted from the pool names Npgsql reports to its meter, compared by host, port, database and login. A pool per "
                + "tenant database is a different database and is not counted. A data source given a Name of its own - or, on Npgsql 11, "
                + "an Application Name, which names its pool when it has no Name - is counted when "
                + "the studio resolves it (the one it reads, or one registered with the studio) or a host's IPostgresPoolIdentitySource hands it "
                + "over, and no other data source shares the name; "
                + "one that is neither cannot be compared, and is counted apart as not identified"
                + (named > 0 ? " (" + named.ToString(CultureInfo.InvariantCulture) + " here)" : string.Empty)
                + (siblings.NoHost > 0
                    ? ". A pool named by a connection string with no host cannot be compared either ("
                        + siblings.NoHost.ToString(CultureInfo.InvariantCulture) + " here)"
                    : string.Empty)
                + (siblings.SharedOwnName > 0
                    ? ". " + Capitalized(SharedOwnSubject(siblings)) + " " + SharedOwnPredicate(siblings)
                        + ", so " + (siblings.OwnHosts > 1 ? "they are" : "it is") + " not among the pools counted"
                    : string.Empty)
                + (siblings.Unpooled > 0
                    ? ". A data source with Pooling=false reports its connections to Npgsql's meter but no ceiling, and is not a pool, so it is counted "
                        + "apart and is not in the sum"
                    : string.Empty)
                + ". A named pool the studio does not resolve can be identified by registering an IPostgresPoolIdentitySource that returns the data source"
                + ". Several pools are sometimes deliberate - a separate pool for a long-running job - in which case the check can be "
                + "accepted with AcceptedChecks.",
            Remedy = new HealthRemedy(evaluation.Text.SharedDataSourceRemedyCode, evaluation.Text.SharedDataSourceRemedyExplanation),
            Link = SessionEvidence.HoldersLink,
        });
    }

    /// <summary>
    /// The ceilings of the identified pools, added up over those that reported one, with how many that is and how many did not
    /// (issue #91): one pool's missing ceiling no longer hides the sum of the others'.
    /// </summary>
    private static string Ceilings(ConnectionPoolSiblings siblings)
    {
        if (siblings.SumMaxPoolSize is not { } sum)
        {
            return "not reported by any pool";
        }

        int reported = siblings.Pools - siblings.PoolsWithoutCeiling;
        string text = sum.ToString("N0", CultureInfo.InvariantCulture) + " connections at most from "
            + reported.ToString(CultureInfo.InvariantCulture) + (reported == 1 ? " pool" : " pools");

        if (siblings.PoolsWithoutCeiling > 0)
        {
            text += "; " + siblings.PoolsWithoutCeiling.ToString(CultureInfo.InvariantCulture)
                + (siblings.PoolsWithoutCeiling == 1 ? " pool did not report its ceiling" : " pools did not report their ceiling");
        }

        return text;
    }

    /// <summary>
    /// What a quiet verdict says. With every pool identified it counts none or one; with some unidentified it says the check did
    /// not judge them - quiet is then not proof - and what it did find (issue #56).
    /// </summary>
    private static string QuietNote(ConnectionPoolSiblings siblings)
    {
        string note = QuietNoteOfPools(siblings);

        // Issue #251: a data source with Pooling=false is no pool, so it is said apart, whatever else the note says, and never counted.
        return siblings.Unpooled == 0
            ? note
            : note + " This process also has " + Counted(siblings.Unpooled, "data source", "data sources") + " with Pooling=false, which "
                + (siblings.Unpooled == 1 ? "is not a pool and is" : "are not pools and are") + " not counted"
                + (siblings.UnpooledConnections is { } open
                    ? "; " + Counted(open, "connection", "connections") + (open == 1 ? " is" : " are") + " open on " + (siblings.Unpooled == 1 ? "it" : "them")
                    : string.Empty)
                + ".";
    }

    private static string QuietNoteOfPools(ConnectionPoolSiblings siblings)
    {
        if (siblings.UnparsedNames == 0)
        {
            return siblings.Pools == 0
                ? "No Npgsql pool of this process that connects to this database as this login reports to Npgsql's meter (pooling is off, or the pools are named or multi-host)."
                : "Only one Npgsql pool in this process connects to this database as this login.";
        }

        // A pool whose name is a connection string that names no host is not a named pool: it is counted and said apart.
        int named = siblings.UnparsedNames - siblings.NoHost;
        string judged = string.Empty;

        if (named > 0)
        {
            string reasons = "a data source named with NpgsqlDataSourceBuilder.Name, or on Npgsql 11 given an Application Name, that the studio "
                + "does not resolve (registering an IPostgresPoolIdentitySource that returns the data source lets the advisor identify the "
                + "pool), or several data sources that share one name";

            if (siblings.CutOff > 0)
            {
                reasons += "; " + siblings.CutOff.ToString(CultureInfo.InvariantCulture)
                    + " of them not judged because the studio could not identify them in time";
            }

            judged = "Not judged for " + named.ToString(CultureInfo.InvariantCulture)
                + " named pool(s) of this process that the studio cannot identify (" + reasons + ")";
        }

        if (siblings.NoHost > 0)
        {
            string hostless = siblings.NoHost.ToString(CultureInfo.InvariantCulture)
                + " pool(s) whose name is a connection string naming no host";

            judged = named > 0 ? judged + ", and for " + hostless : "Not judged for " + hostless;
        }

        // The sweep's own pool is among the pools not judged when its name has several reporters (Npgsql 11 names a pool after its
        // Application Name): said as that, not as "no pool it can identify", which would read as if this data source had no pool.
        if (siblings.SharedOwnName == 0)
        {
            return judged + "; "
                + (siblings.Pools == 0
                    ? "no pool it can identify connects to this database as this login."
                    : "one pool of this process connects to this database as this login.");
        }

        string shared = SharedOwnSubject(siblings) + " " + SharedOwnPredicate(siblings);

        // The own pool is real and is not in the count: with another pool identified the total is that one and the own, not "one".
        return siblings.Pools == 0
            ? judged + "; " + shared + "."
            : judged + "; " + shared + "; besides " + (siblings.OwnHosts > 1 ? "them" : "it")
                + ", one pool of this process connects to this database as this login.";
    }

    /// <summary>Whose pool shares the name: this data source's pool, or the pools of its hosts when it is multi-host.</summary>
    private static string SharedOwnSubject(ConnectionPoolSiblings siblings) =>
        siblings.OwnHosts > 1
            ? "this data source's " + siblings.OwnHosts.ToString(CultureInfo.InvariantCulture) + " pools, one for each of its hosts,"
            : "this data source's pool";

    /// <summary>
    /// What the pools of the data source's own name are doing: for one host, sharing the name with other pools of the process; for a
    /// multi-host data source, reporting under one name beside each other and, only when more pools than its hosts do, with others.
    /// </summary>
    private static string SharedOwnPredicate(ConnectionPoolSiblings siblings)
    {
        const string Apart = ", which cannot be told apart";

        if (siblings.OwnHosts <= 1)
        {
            return "shares its name with " + Pools(siblings.SharedOwnName) + " of this process" + Apart;
        }

        int others = siblings.SharedOwnName - (siblings.OwnHosts - 1);

        return others <= 0
            ? "report under one name" + Apart
            : "share their name with " + Pools(others) + " of this process" + Apart;
    }

    private static string Counted(int count, string singular, string plural) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? singular : plural);

    private static string Capitalized(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static string Pools(int count) =>
        count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " other pool" : " other pools");
}
