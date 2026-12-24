using System.Text;

using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Tests.Guard;

/// <summary>The module's reader of dialect 3 (D58): what is code and what is not, what it refuses to read, and that it never loses a character.</summary>
public class FirebirdTokenizerTests
{
    private static string Read(string text) =>
        string.Join(" ", FirebirdTokenizer.Read(text).Significant().Select(static x => x.Kind switch
        {
            FirebirdTokenKind.Word => x.Value,
            FirebirdTokenKind.QuotedName => "[" + x.Value + "]",
            FirebirdTokenKind.Literal => "L" + x.Text,
            _ => x.Text,
        }));

    [Theory]
    [InlineData("select 1 from rdb$database", "SELECT 1 FROM RDB$DATABASE")]
    [InlineData("select 'a;b', 'it''s' from t", "SELECT L'a;b' , L'it''s' FROM T")]
    [InlineData("select q'{a'b}', Q'(x))', q'[y]', q'<z>', q'!w!' from t", "SELECT Lq'{a'b}' , LQ'(x))' , Lq'[y]' , Lq'<z>' , Lq'!w!' FROM T")]
    [InlineData("select x'0A1b' from t", "SELECT Lx'0A1b' FROM T")]
    [InlineData("select _utf8'ab' from t", "SELECT _UTF8 L'ab' FROM T")]
    [InlineData("select \"Mixed\"\"Name\" from \"t ; u\"", "SELECT [Mixed\"Name] FROM [t ; u]")]
    [InlineData("select \"V_BUMP  \" from t", "SELECT [V_BUMP] FROM T")]
    [InlineData("select 1 -- ; delete\nfrom t", "SELECT 1 FROM T")]
    [InlineData("select 1 -- x\r, gen_id(s1,1)", "SELECT 1 , GEN_ID ( S1 , 1 )")]
    [InlineData("select /* a /* b */ 1 from t", "SELECT 1 FROM T")]
    [InlineData("select /* x */ GEN_ID/**/(\"S1\", 1) from rdb$database", "SELECT GEN_ID ( [S1] , 1 ) FROM RDB$DATABASE")]
    [InlineData("select 1.5e+3, .5, 0x1F, 2 from t", "SELECT 1.5e+3 , .5 , 0x1F , 2 FROM T")]
    [InlineData("select a || b, a <> b, a ~= b, a ^= b from t", "SELECT A | | B , A < > B , A ~ = B , A ^ = B FROM T")]
    public void Reads_what_the_server_reads_as_code_and_as_text(string statement, string expected)
    {
        FirebirdTokenizer.Read(statement).IsComplete.Should().BeTrue();
        Read(statement).Should().Be(expected);
    }

    [Theory]
    [InlineData("select 'open", 7)]
    [InlineData("select \"open", 7)]
    [InlineData("select /* open", 7)]
    [InlineData("select q'{open'", 7)]
    [InlineData("select x'0A", 7)]
    [InlineData("select \"\" from t", 7)]
    [InlineData("select 1x from t", 7)]
    [InlineData("select 1 from t\0 delete", 15)]
    [InlineData("select {", 7)]
    [InlineData("select é", 7)]
    [InlineData("select `t`", 7)]
    [InlineData("select 1 from t\f", 15)]
    [InlineData("select 1 from t\u00a0", 15)]
    [InlineData("select q'' from t", 7)]
    public void Refuses_what_it_does_not_know_and_says_where(string statement, int fault)
    {
        FirebirdTokens read = FirebirdTokenizer.Read(statement);

        read.IsComplete.Should().BeFalse();
        read.Fault.Should().Be(fault);
    }

    /// <summary>Random text of the characters that matter: it never throws, the tokens join up to the fault, and a complete read holds every character.</summary>
    [Fact]
    public void Half_of_a_surrogate_pair_is_not_read()
    {
        // The strings are made here, for an argument of a theory could not hold them: what the server is sent is U+FFFD, and it reads another name.
        foreach (string statement in (string[])
                 [
                     "select x from \"V" + '\ud800' + "\"",
                     "select x from \"V" + '\udc00' + "\"",
                     "select '" + '\udc00' + '\ud800' + "' from t",
                     "select 1 /* " + '\ud800' + " */ from t",
                     "select x from t" + '\ud800',
                 ])
        {
            FirebirdTokenizer.Read(statement).IsComplete.Should().BeFalse(statement);
        }

        FirebirdTokenizer.Read("select '" + char.ConvertFromUtf32(0x1F600) + "' from \"" + char.ConvertFromUtf32(0x20000) + "\"").IsComplete.Should().BeTrue("a whole pair is a character");
    }

    [Fact]
    public void A_fuzz_never_throws_and_never_loses_a_character()
    {
        const string alphabet = "abqxQX019 _$\"'-/*;(){}[]<>.\r\n\t\0é!=+,";
        Random random = new(20261223);
        StringBuilder text = new();

        for (int round = 0; round < 50_000; round++)
        {
            text.Clear();

            for (int length = random.Next(0, 40); length > 0; length--)
            {
                text.Append(alphabet[random.Next(alphabet.Length)]);
            }

            string statement = text.ToString();
            FirebirdTokens read = FirebirdTokenizer.Read(statement);
            string joined = string.Concat(read.Tokens.Select(static x => x.Text));

            joined.Should().Be(statement[..(read.IsComplete ? statement.Length : read.Fault)], statement);

            int at = 0;

            foreach (FirebirdToken token in read.Tokens)
            {
                token.Start.Should().Be(at, statement);
                token.Text.Should().NotBeEmpty(statement);
                at += token.Text.Length;
            }
        }
    }
}
