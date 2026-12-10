using System.Reflection;

using Marten.Schema;

using NpgsqlTypes;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Query;

namespace DataStudio.Marten.Tests.Sql;

/// <summary>An enum Marten stores as its integer by default.</summary>
public enum LocatorStatus
{
    /// <summary>Open.</summary>
    Open,

    /// <summary>Shipped.</summary>
    Shipped,
}

/// <summary>A nested member.</summary>
public sealed class LocatorAddress
{
    public string City { get; set; } = string.Empty;
}

/// <summary>A document with a member of each type Marten writes a locator for.</summary>
public sealed class LocatorDoc
{
    public Guid Id { get; set; }

    public string Email { get; set; } = string.Empty;

    public int Number { get; set; }

    public long Big { get; set; }

    public short Small { get; set; }

    public decimal Money { get; set; }

    public double Ratio { get; set; }

    public float Floaty { get; set; }

    public bool Flag { get; set; }

    public Guid Ref { get; set; }

    public DateTime Date { get; set; }

    public DateTime? Maybe { get; set; }

    public DateTimeOffset Stamp { get; set; }

    public DateOnly Day { get; set; }

    public TimeOnly Clock { get; set; }

    public LocatorStatus Status { get; set; }

    public LocatorAddress Address { get; set; } = new();

    [Newtonsoft.Json.JsonProperty("renamed_by_newtonsoft")]
    public int Mapped { get; set; }
}

/// <summary>
/// 8f7r: <see cref="MartenMemberLocator.Read" /> recognizes exactly what Marten's <c>ComputedIndex</c> writes for a member, and writes the search's
/// own expression from it - which, normalised, is Postgres' deparse of Marten's index.
/// </summary>
public class MartenMemberLocatorTests
{
    private static readonly IDocumentType Mapping = SqlTestStore.DocumentType<LocatorDoc>();

    private static string? Text(params string[] path) =>
        MartenJsonMembers.ResolveMembers(typeof(LocatorDoc), path, null) is { } chain ? MartenIndexDdl.Locator(Mapping, chain) : null;

    private static MartenMemberLocator Of(params string[] path) =>
        MartenMemberLocator.Read(Text(path) ?? throw new InvalidOperationException("Marten has no locator for " + string.Join('.', path)))
        ?? throw new InvalidOperationException("Read refused " + Text(path));

    [Theory]
    [InlineData("Email", "Text", NpgsqlDbType.Text)]
    [InlineData("Number", "Integer", NpgsqlDbType.Integer)]
    [InlineData("Big", "Bigint", NpgsqlDbType.Bigint)]
    [InlineData("Small", "Smallint", NpgsqlDbType.Smallint)]
    [InlineData("Money", "Numeric", NpgsqlDbType.Numeric)]
    [InlineData("Ratio", "Double", NpgsqlDbType.Double)]
    [InlineData("Floaty", "Real", NpgsqlDbType.Real)]
    [InlineData("Flag", "Boolean", NpgsqlDbType.Boolean)]
    [InlineData("Ref", "Uuid", NpgsqlDbType.Uuid)]
    [InlineData("Date", "Timestamp", NpgsqlDbType.Timestamp)]
    [InlineData("Maybe", "Timestamp", NpgsqlDbType.Timestamp)]
    [InlineData("Stamp", "TimestampTz", NpgsqlDbType.TimestampTz)]
    [InlineData("Day", "Date", NpgsqlDbType.Date)]
    [InlineData("Clock", "Time", NpgsqlDbType.Time)]
    [InlineData("Status", "Integer", NpgsqlDbType.Integer)]
    public void Read_maps_the_text_Marten_writes_for_each_member_type(string member, string cast, NpgsqlDbType dbType)
    {
        MartenMemberLocator locator = Of(member);

        locator.Cast.ToString().Should().Be(cast, Text(member));
        locator.DbType.Should().Be(dbType);
        locator.Keys.Should().Equal(member);
    }

    [Theory]
    [InlineData("Date", "mt_immutable_timestamp", "Timestamp")]
    [InlineData("Stamp", "mt_immutable_timestamptz", "TimestampTz")]
    [InlineData("Day", "mt_immutable_date", "Date")]
    [InlineData("Clock", "mt_immutable_time", "Time")]
    public void A_date_or_time_member_keeps_Martens_function_with_its_schema_lower_cased(string member, string function, string cast)
    {
        MartenMemberLocator locator = Of(member);

        // DateTime? is the one date member Weasel unwraps to a plain cast; the others are Marten's functions.
        locator.FunctionName.Should().Be(function, Text(member));
        locator.FunctionSchema.Should().Be(SqlTestStore.Schema.ToLowerInvariant());
        locator.Cast.ToString().Should().Be(cast);
    }

    [Fact]
    public void A_nullable_DateTime_is_a_timestamp_and_a_nested_member_is_a_chain()
    {
        // At Marten 10.0.0-rc.6 a DateTime? is written with the function like a DateTime; a plain CAST is the other form Read accepts for a timestamp.
        Of("Maybe").Cast.Should().Be(MartenMemberCast.Timestamp);
        Of("Address", "City").Keys.Should().Equal("Address", "City");
        Of("Address", "City").Cast.Should().Be(MartenMemberCast.Text);
    }

    [Fact]
    public void Sql_writes_each_form_with_the_builders_own_data_reference()
    {
        Of("Email").Chain().Should().Be("(d.\"data\" ->> 'Email')");
        Of("Email").Sql(true).Should().Be("(d.\"data\" ->> 'Email')");
        Of("Address", "City").Sql(false).Should().Be("(d.\"data\" -> 'Address' ->> 'City')");
        Of("Number").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Number') AS integer)");
        Of("Number").Sql(true).Should().Be("CAST((d.\"data\" ->> 'Number') AS integer)", "a plain cast has no function to write");
        Of("Big").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Big') AS bigint)");
        Of("Small").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Small') AS smallint)");
        Of("Money").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Money') AS numeric)");
        Of("Ratio").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Ratio') AS double precision)");
        Of("Floaty").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Floaty') AS real)");
        Of("Flag").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Flag') AS boolean)");
        Of("Ref").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Ref') AS uuid)");
        MartenMemberLocator.Read("(CAST(data ->> 'Maybe' as timestamp without time zone))")!.Sql(true)
            .Should().Be("CAST((d.\"data\" ->> 'Maybe') AS timestamp without time zone)");

        string schema = "\"" + SqlTestStore.Schema.ToLowerInvariant() + "\"";

        Of("Date").Sql(true).Should().Be(schema + ".\"mt_immutable_timestamp\"((d.\"data\" ->> 'Date'))");
        Of("Date").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Date') AS timestamp without time zone)");
        Of("Stamp").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Stamp') AS timestamp with time zone)");
        Of("Stamp").Sql(true).Should().Be(schema + ".\"mt_immutable_timestamptz\"((d.\"data\" ->> 'Stamp'))");
        Of("Day").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Day') AS date)");
        Of("Clock").Sql(false).Should().Be("CAST((d.\"data\" ->> 'Clock') AS time without time zone)");
    }

    [Fact]
    public void Apply_writes_the_members_typed_expression_of_any_text_and_Sql_is_Apply_of_the_chain()
    {
        string schema = "\"" + SqlTestStore.Schema.ToLowerInvariant() + "\"";

        Of("Email").Apply("@k", true).Should().Be("@k", "a string member compares as the text itself");
        Of("Number").Apply("@k", false).Should().Be("CAST(@k AS integer)");
        Of("Number").Apply("@k", true).Should().Be("CAST(@k AS integer)", "a plain cast has no function to write");
        Of("Ref").Apply("@k", false).Should().Be("CAST(@k AS uuid)");
        Of("Date").Apply("@k", true).Should().Be(schema + ".\"mt_immutable_timestamp\"(@k)");
        Of("Date").Apply("@k", false).Should().Be("CAST(@k AS timestamp without time zone)");
        Of("Stamp").Apply("@k", true).Should().Be(schema + ".\"mt_immutable_timestamptz\"(@k)");
        Of("Day").Apply("@k", true).Should().Be(schema + ".\"mt_immutable_date\"(@k)");
        Of("Day").Apply("@k", false).Should().Be("CAST(@k AS date)");

        foreach (string member in new[] { "Email", "Number", "Date", "Stamp", "Day", "Flag", "Ref", "Maybe" })
        {
            MartenMemberLocator locator = Of(member);

            foreach (bool useFunction in new[] { true, false })
            {
                locator.Sql(useFunction).Should().Be(locator.Apply(locator.Chain(), useFunction), member);
            }
        }

        Of("Address", "City").Sql(false).Should().Be(Of("Address", "City").Apply(Of("Address", "City").Chain(), false));
    }

    /// <summary>
    /// What Postgres prints for the index Marten creates (measured on 15.20 and 18.6), and what the search writes, are the same expression once
    /// qualifiers, quotes, casts and parentheses are normalised: the planner matches the expression, not its spelling.
    /// </summary>
    [Theory]
    [InlineData("Email", true, "((data ->> 'Email'::text))")]
    [InlineData("Number", true, "((((data ->> 'Number'::text))::integer))")]
    [InlineData("Date", true, "(mt_immutable_timestamp((data ->> 'Date'::text)))")]
    [InlineData("Address.City", true, "(((data -> 'Address'::text) ->> 'City'::text))")]
    [InlineData("Flag", true, "((((data ->> 'Flag'::text))::boolean))")]
    public void Sql_normalises_to_Postgres_deparse_of_Martens_index(string member, bool useFunction, string deparsed)
    {
        MartenMemberLocator locator = Of(member.Split('.'));

        JsonIndexExpression.Normalize(locator.Sql(useFunction)).Should().Be(JsonIndexExpression.Normalize(deparsed));
    }

    [Theory]
    [InlineData("(data ->> 'a''b')")]
    [InlineData("(data ->> 'a\\b')")]
    [InlineData("(data ->> 'a\u0001b')")]
    [InlineData("(data ->> '')")]
    [InlineData("(CAST(data ->> 'Number' as varchar))")]
    [InlineData("(CAST(data ->> 'Number' as jsonb))")]
    [InlineData("(CAST(data ->> 'Number' as numeric(10,2)))")]
    [InlineData("(CAST(data ->> 'Number' as integer[]))")]
    [InlineData("(CAST(data ->> 'Number' integer))")]
    [InlineData("(data ->> 0)")]
    [InlineData("(data -> 'a')")]
    [InlineData("(data ->> 'a' ->> 'b')")]
    [InlineData("(public.lower(data ->> 'Date'))")]
    [InlineData("(public.mt_immutable_other(data ->> 'Date'))")]
    [InlineData("lower((data ->> 'Name'))")]
    [InlineData("(data ->> 'a'")]
    [InlineData("((data ->> 'a')")]
    [InlineData("(data ->> 'a')) (data ->> 'b'")]
    [InlineData("(data ->> 'a') or true")]
    [InlineData("(color)")]
    [InlineData("")]
    public void Read_refuses_anything_that_is_not_a_shape_Marten_writes(string text) =>
        MartenMemberLocator.Read(text).Should().BeNull();

    [Fact]
    public void Read_refuses_a_key_of_300_characters_and_more_than_eight_keys()
    {
        MartenMemberLocator.Read("(data ->> '" + new string('k', 256) + "')").Should().NotBeNull();
        MartenMemberLocator.Read("(data ->> '" + new string('k', 257) + "')").Should().BeNull();
        MartenMemberLocator.Read("(data ->> '" + new string('k', 300) + "')").Should().BeNull();

        string eight = "(data" + string.Concat(Enumerable.Repeat(" -> 'a'", 7)) + " ->> 'z')";
        string nine = "(data" + string.Concat(Enumerable.Repeat(" -> 'a'", 8)) + " ->> 'z')";

        MartenMemberLocator.Read(eight).Should().NotBeNull();
        MartenMemberLocator.Read(nine).Should().BeNull();
    }

    [Theory]
    [InlineData("( DATA  ->  'a' ->>  'b' )", "Text")]
    [InlineData("(cast(data ->> 'a' AS INT4))", "Integer")]
    [InlineData("(CAST(data ->> 'a' as   timestamp   with   time   zone))", "TimestampTz")]
    [InlineData("CAST(data ->> 'a' as double precision)", "Double")]
    [InlineData("(Public.MT_Immutable_Date(data ->> 'a'))", "Date")]
    public void Read_ignores_the_case_and_the_spacing_of_the_keywords(string text, string cast) =>
        MartenMemberLocator.Read(text).Should().NotBeNull().And.Subject.As<MartenMemberLocator>().Cast.ToString().Should().Be(cast);

    [Fact]
    public void Locator_is_null_for_a_duplicated_member_whose_locator_is_its_column_or_for_a_chain_with_no_member()
    {
        IDocumentType duplicated = SqlTestStore.DocumentType<LocatorDoc>(static o => o.Schema.For<LocatorDoc>().Duplicate(x => x.Email));
        MemberInfo[] chain = [typeof(LocatorDoc).GetProperty(nameof(LocatorDoc.Email))!];

        // Marten's locator for a duplicated member is its column: not a shape Read recognizes, and the service never asks for one.
        if (MartenIndexDdl.Locator(duplicated, chain) is { } column)
        {
            MartenMemberLocator.Read(column).Should().BeNull();
        }

        MartenIndexDdl.Locator(Mapping, []).Should().BeNull();
    }
}
