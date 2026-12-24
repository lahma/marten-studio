using System.Globalization;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Database;

namespace DataStudio.Firebird.Tests.Database;

/// <summary>Which orders a relation is paged in from the last row shown, which an index serves, what a forged address binds and how a copied statement writes each value.</summary>
public class FirebirdRowWalkTests
{
    // RDB$FIELD_TYPE values, and the attributes of UNICODE, UNICODE_CI and UNICODE_CI_AI.
    private const int Integer = 8;
    private const int Single = 10;
    private const int DFloat = 11;
    private const int Date = 12;
    private const int Char = 14;
    private const int BigInt = 16;
    private const int Boolean = 23;
    private const int DecFloat = 25;
    private const int Double = 27;
    private const int Zoned = 29;
    private const int VarChar = 37;
    private const int Blob = 261;
    private const int Sensitive = 1;
    private const int CaseBlind = 3;
    private const int CaseAndAccentBlind = 7;
    private const int Utf8 = 4;
    private const int OctetsSet = 1;
    private const int NoneSet = 0;

    [Fact]
    public void The_keys_order_is_paged_from_a_row_unless_its_order_and_its_comparisons_can_disagree()
    {
        KeyNote(Column("A", Integer)).Should().BeNull();
        KeyNote(Column("A", VarChar, collation: Sensitive)).Should().BeNull();
        KeyNote(Column("A", VarChar, collation: CaseBlind)).Should().BeNull("one column that ignores case holds no two equal values");
        KeyNote(Column("A", VarChar, collation: CaseAndAccentBlind)).Should().BeNull();
        KeyNote(Column("A", Char, characterSet: 1, length: 16), Column("B", Zoned)).Should().BeNull();

        KeyNote(Column("A", VarChar, collation: CaseBlind), Column("B", Integer))
            .Should().Be("In the key's order it pages by offset, up to 10,000 rows in: the key has several columns and one of them ignores case or accents, so rows could be missed.");
        KeyNote(Column("A", Integer), Column("B", VarChar, collation: CaseAndAccentBlind)).Should().NotBeNull();

        KeyNote(Column("A", DecFloat)).Should().Contain("DECFLOAT");
        KeyNote(Column("A", Single)).Should().Contain("floating-point");
        KeyNote(Column("A", Double)).Should().Contain("floating-point");
        KeyNote(Column("A", DFloat)).Should().Contain("floating-point");

        // A dialect 1 database stores a NUMERIC as a DOUBLE, which its subtype or its scale says.
        KeyNote(Column("A", Double, subType: 1)).Should().BeNull();
        KeyNote(Column("A", Double, subType: 2)).Should().BeNull();
        KeyNote(Column("A", Double, scale: -2)).Should().BeNull();
    }

    [Fact]
    public void Only_a_number_a_date_a_time_or_a_boolean_is_sorted_from_the_last_row_shown()
    {
        FirebirdColumnFacts[] placed =
        [
            Column("I", Integer), Column("B", BigInt, subType: 1, scale: -4), Column("D", Date), Column("Z", Zoned), Column("O", Boolean),
            Column("N", Double, scale: -2),
        ];
        FirebirdColumnFacts[] unplaced =
        [
            Column("T", VarChar), Column("C", Char), Column("M", Blob, subType: 1), Column("F", Single), Column("R", Double), Column("X", DecFloat),
            Column("U", Char, characterSet: 1, length: 16), Column("Y", VarChar, characterSet: 1),
        ];

        RowWalkCapabilities walk = Walk([Column("ID", Integer), .. placed, .. unplaced], ["ID"]);

        walk.UnplacedSorts!.Keys.Should().BeEquivalentTo(unplaced.Select(static x => x.Name));
        walk.UnplacedSorts["T"].Should().Be("Sorted by T, it pages by offset, up to 10,000 rows in: text is not always sorted the way it is compared, so rows could be missed.");
        walk.UnplacedSorts["F"].Should().Contain("a floating-point number");
        walk.UnplacedSorts["X"].Should().Contain("a floating-point number");
        walk.UnplacedSorts["U"].Should().Contain("only a sort by an exact number");

        // Where the key holds no place, no sort does: the key is what follows the sorted column.
        RowWalkCapabilities over = Walk([Column("K", DecFloat), Column("I", Integer), Column("T", VarChar)], ["K"]);
        over.UnplacedSorts!["I"].Should().Contain("DECFLOAT");
        over.UnplacedSorts["T"].Should().Contain("text is not", "the column's own reason comes first");

        Walk([Column("I", Integer)], key: null).UnplacedSorts.Should().BeNull("a table with no key is walked by no sort at all");
    }

    [Fact]
    public void An_index_serves_the_keys_order_in_the_direction_it_is_declared_and_no_other()
    {
        RowWalkCapabilities forwards = Walk([Column("ID", Integer)], ["ID"]);
        forwards.ServedOrders.Should().Be(new RowServedOrders(true, false, "Firebird reads and sorts every row for this order."));
        forwards.UnkeyedInStoredOrder.Should().BeTrue();
        forwards.UnservedOperators!.Keys.Should().Equal(RowFilterOperator.IsNotNull);

        Walk([Column("ID", Integer)], ["ID"], descending: ["IX"]).ServedOrders.Should().Match<RowServedOrders>(static x => !x.KeyAscending && x.KeyDescending);
        Walk([Column("ID", Integer)], key: null).ServedOrders.Should().Match<RowServedOrders>(static x => !x.KeyAscending && !x.KeyDescending);

        // A view's order and its indexes are its tables', which the studio does not judge.
        RowWalkCapabilities view = Walk([Column("ID", Integer)], key: null, view: true);
        view.ServedOrders.Should().BeNull();
        view.UnkeyedInStoredOrder.Should().BeFalse();
        view.UnservedOperators.Should().BeNull("a view's chip says it has no indexes of its own");
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    public void A_table_with_no_key_is_walked_by_record_key_from_4(int major, bool walked) =>
        Walk([Column("ID", Integer)], key: null, major: major).KeysetOnLocator.Should().Be(walked);

    [Theory]
    [InlineData("x'41'")]
    [InlineData("x''")]
    [InlineData("A")]
    [InlineData("x'000000000000000000000001'")]
    [InlineData("x'0000000000000000000000000000000100'")]
    public void A_record_key_of_another_length_binds_as_the_key_no_record_has(string forged)
    {
        FirebirdRowSqlDialect dialect = new("T", new Dictionary<string, FirebirdRelationFacts>(), FirebirdNoneText.Utf8);

        dialect.BindLocator(forged).Should().BeOfType<byte[]>().Which.Should().Equal(new byte[8]);
        dialect.BindLocator("x'8000000001000000'").Should().BeOfType<byte[]>().Which.Should().Equal(0x80, 0, 0, 0, 1, 0, 0, 0);
    }

    /// <summary>
    /// What is no value of the column is bound longer than it, and ends in no zero byte: a server cuts trailing zeros where it casts to <c>OCTETS</c>, and the value would
    /// then match no row instead of failing as one that is none of the type.
    /// </summary>
    [Theory]
    [InlineData("x'41'")]
    [InlineData("A")]
    [InlineData("nonsense")]
    [InlineData("x'00112233445566778899AABBCCDDEEFF00'")]
    public void A_UUID_of_another_length_is_longer_than_the_column_and_never_padded(string forged) =>
        Bytes(Column("U", Char, characterSet: 1, length: 16), forged).Should().Equal(Enumerable.Repeat(byte.MaxValue, 18));

    [Fact]
    public void An_OCTETS_value_is_bound_only_at_a_length_the_column_holds()
    {
        FirebirdColumnFacts padded = Column("O", Char, characterSet: 1, length: 4);
        FirebirdColumnFacts varying = Column("V", VarChar, characterSet: 1, length: 4);

        Bytes(padded, "x'41424344'").Should().Equal(0x41, 0x42, 0x43, 0x44);
        Bytes(padded, "x'41'").Should().HaveCount(18, "a shorter value would be padded to another row's");
        Bytes(padded, "x'4142434445'").Should().HaveCount(18);
        Bytes(varying, "x'41'").Should().Equal(0x41);
        Bytes(varying, "x'4142434445'").Should().HaveCount(18);
    }

    [Fact]
    public void A_number_the_column_cannot_hold_is_never_bound_as_another_one()
    {
        object Bound(FirebirdColumnFacts column, string value) => FirebirdValues.Bind(column, value, FirebirdNoneText.Utf8);

        FirebirdColumnFacts real = Column("R", Double);
        FirebirdColumnFacts single = Column("F", Single);
        Bound(real, "1e999").Should().Be("not a number: 1e999", "it parses as an infinity, which a row may hold");
        Bound(single, "1e39").Should().Be("not a number: 1e39");
        Bound(real, "Infinity").Should().Be(double.PositiveInfinity);
        Bound(single, "-Infinity").Should().Be(float.NegativeInfinity);

        FirebirdColumnFacts short16 = Column("S", 24);
        FirebirdColumnFacts long34 = Column("L", DecFloat);
        Bound(short16, "1.234567890123456E-300").Should().Be("1.234567890123456E-300");
        Bound(short16, "12345678901234567").Should().Be("not a number the column holds: 12345678901234567", "it would be rounded to another row's");
        Bound(long34, "12345678901234567").Should().Be("12345678901234567");
        Bound(long34, "0.00012345678901234567890123456789012340000").Should().Be("0.00012345678901234567890123456789012340000");
        Bound(long34, "1000000000000000000000000000000000000000").Should().Be("1000000000000000000000000000000000000000");
        Bound(long34, "NaN").Should().Be("NaN");
    }

    [Fact]
    public void A_copied_statement_writes_each_column_as_its_cell_says()
    {
        FirebirdSqlText sql = FirebirdSqlText.Instance;

        static SqlKeyColumn Key(string name, string? value, string? literal = null, bool none = false) =>
            new(name, value, new SqlCell(value ?? "NULL", SqlCellKind.Text, false, 0) { Literal = literal, HasNoLiteral = none });

        sql.WhereClauseOf([Key("K", "x'41'", "x'41'")]).Should().Be("where K = x'41'");
        sql.WhereClauseOf([Key("K", "x'41'")]).Should().Be("where K = 'x''41'''", "a text that reads as a literal stays text");
        sql.WhereClauseOf([new SqlKeyColumn("K", "x'41'", null)]).Should().Be("where K = 'x''41'''");
        sql.RowStatementOf(string.Empty, "T", [Key("K", "1.5", "cast('1.5' as float)"), Key("ID", "1")])
            .Should().Be("select * from T\nwhere K = cast('1.5' as float)\n  and ID = '1'");

        // A NUL is in no statement as text, and is in one as bytes.
        sql.WhereClauseOf([Key("K", "a\0")]).Should().BeNull();
        sql.WhereClauseOf([Key("K", "a\0", "_none x'6100'")]).Should().Be("where K = _none x'6100'");

        sql.RowStatementOf(string.Empty, "T", [Key("ID", "1"), Key("K", "NaN", none: true)]).Should().BeNull();
        sql.WhereClauseOf([Key("K", null, none: true)]).Should().Be("where K is null", "a null needs no literal");
    }

    [Fact]
    public void A_cell_is_written_in_a_statement_by_what_its_column_is()
    {
        FirebirdColumnFacts octets = Column("O", VarChar, characterSet: OctetsSet);
        FirebirdColumnFacts none = Column("N", VarChar, characterSet: NoneSet);
        FirebirdColumnFacts uuid = Column("U", Char, length: 16, characterSet: OctetsSet);
        FirebirdColumnFacts single = Column("S", Single);
        FirebirdColumnFacts real = Column("R", Double);
        FirebirdColumnFacts decimals = Column("D", DecFloat);
        FirebirdColumnFacts text = Column("T", VarChar);

        static (string? Literal, bool None) Written(FirebirdColumnFacts column, object value, string? shown = null, bool cut = false)
        {
            SqlCell read = new(
                shown ?? Convert.ToString(value, CultureInfo.InvariantCulture)!, value is byte[] && shown is null ? SqlCellKind.Binary : SqlCellKind.Text, cut, 0);
            SqlCell cell = FirebirdSqlText.Written(read, column, value, longest: 4);

            return (cell.Literal, cell.HasNoLiteral);
        }

        Written(octets, new byte[] { 0x41, 0 }).Should().Be(("x'4100'", false));
        Written(octets, Array.Empty<byte>()).Should().Be(("x''", false));
        Written(octets, new byte[5]).Should().Be((null, true), "a value longer than a literal is kept for has none");
        Written(uuid, new Guid("00112233-4455-6677-8899-aabbccddeeff")).Should().Be(("x'00112233445566778899AABBCCDDEEFF'", false));

        Written(none, new byte[] { 0x61, 0x62 }, "ab").Should().Be((null, false), "its text in quotes is its bytes");
        Written(none, new byte[] { 0xC4 }).Should().Be(("_none x'C4'", false));
        Written(none, new byte[] { 0xC4 }, "Ä").Should().Be(("_none x'C4'", false), "UTF-8 writes the decoded text as other bytes");
        Written(none, new byte[] { 0x61, 0 }, "a\0").Should().Be(("_none x'6100'", false));
        Written(none, new byte[] { 0x61, 0x62 }, "a…", cut: true).Should().Be(("_none x'6162'", false), "the cell shows the start of the value alone");

        Written(single, 1.1f).Should().Be(("cast('1.1' as float)", false));
        Written(single, float.MaxValue).Should().Be(("cast('3.402823466E+38' as float)", false));
        Written(single, float.MinValue).Should().Be(("cast('-3.402823466E+38' as float)", false));
        ((float) double.Parse("3.402823466E+38", CultureInfo.InvariantCulture)).Should().Be(float.MaxValue);
        Written(single, float.NaN).Should().Be((null, true));
        Written(single, float.NegativeInfinity).Should().Be((null, true));

        // A short text is read exactly, in one rounding.
        foreach (double value in new[] { 0.1, -2.5, 0d, 100d, 1e22, 1e-22, 123456.789012345 })
        {
            Written(real, value).Should().Be((null, false), "{0}", value);
        }

        // A longer one is the arithmetic that makes it.
        Written(real, 0.30000000000000004).Should().Be(("1351079888211149 / power(2e0, 52)", false));
        Written(real, -1e23).Should().Be(("-2980232238769531 * power(2e0, 25)", false));
        Written(real, double.MaxValue).Should().Be(("9007199254740991 * power(2e0, 971)", false));
        Written(real, 2.2250738585072014E-308).Should().Be(("1 / power(2e0, 1022)", false), "the smallest normal one");
        Written(real, -double.Epsilon).Should().Be((null, true), "a subnormal one");
        Written(real, double.NaN).Should().Be((null, true));
        Written(real, double.PositiveInfinity).Should().Be((null, true));

        Written(decimals, "1.5").Should().Be((null, false));
        Written(decimals, "-Infinity").Should().Be(("cast('-Infinity' as decfloat(34))", false));
        Written(decimals, "Infinity").Should().Be(("cast('Infinity' as decfloat(34))", false));
        Written(decimals, "NaN").Should().Be((null, true));
        Written(decimals, "-sNaN").Should().Be((null, true));

        Written(text, "Infinity").Should().Be((null, false), "a text is itself, whatever it reads as");
    }

    private static byte[] Bytes(FirebirdColumnFacts column, string value) =>
        (byte[]) FirebirdValues.Bind(column, value, FirebirdNoneText.Utf8);

    private static FirebirdColumnFacts Column(
        string name,
        int type,
        int subType = 0,
        int length = 8,
        int characterSet = Utf8,
        int scale = 0,
        int collation = 0) =>
        FirebirdRowQueries.Column(name, type, subType, length, characterSet, 0, scale, collation);

    private static string? KeyNote(params FirebirdColumnFacts[] key) => Walk(key, [.. key.Select(static x => x.Name)]).UnplacedKeyOrder;

    private static RowWalkCapabilities Walk(
        IReadOnlyList<FirebirdColumnFacts> columns,
        IReadOnlyList<string>? key,
        bool view = false,
        int major = 5,
        IReadOnlyList<string>? descending = null)
    {
        FirebirdRelationFacts facts = new("T", false, columns.ToDictionary(static x => x.Name, StringComparer.Ordinal))
        {
            DescendingIndexes = new HashSet<string>(descending ?? [], StringComparer.Ordinal),
        };

        List<DatabaseColumnInfo> read =
        [
            .. columns.Select(static (x, i) => new DatabaseColumnInfo(x.Name, i + 1, "T", false, null, DatabaseIdentityKind.None, false, true, null, true)),
        ];

        return FirebirdRowWalk.Of(read, key is null ? null : new DatabaseRowKey(DatabaseRowKeySource.PrimaryKey, "IX", key), view, facts, major);
    }
}
