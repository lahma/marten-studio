using System.Collections.Frozen;
using System.Text;

using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// The character set the bytes of <c>CHARACTER SET NONE</c> are read as. The studio's connection cannot know it, so the studio reads the bytes and decodes them itself,
/// strictly: bytes that are no text of the set are said as bytes, and no row fails for them.
/// </summary>
internal sealed class FirebirdNoneText
{
    /// <summary>Firebird's names of the sets the studio decodes, and the code page of each.</summary>
    private static readonly FrozenDictionary<string, int> CodePages = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["ASCII"] = 20127, ["UTF8"] = 65001, ["UNICODE_FSS"] = 65001,
        ["ISO8859_1"] = 28591, ["ISO8859_2"] = 28592, ["ISO8859_3"] = 28593, ["ISO8859_4"] = 28594, ["ISO8859_5"] = 28595,
        ["ISO8859_6"] = 28596, ["ISO8859_7"] = 28597, ["ISO8859_8"] = 28598, ["ISO8859_9"] = 28599, ["ISO8859_13"] = 28603,
        ["WIN1250"] = 1250, ["WIN1251"] = 1251, ["WIN1252"] = 1252, ["WIN1253"] = 1253, ["WIN1254"] = 1254,
        ["WIN1255"] = 1255, ["WIN1256"] = 1256, ["WIN1257"] = 1257, ["WIN1258"] = 1258,
        ["DOS437"] = 437, ["DOS737"] = 737, ["DOS775"] = 775, ["DOS850"] = 850, ["DOS852"] = 852, ["DOS857"] = 857, ["DOS858"] = 858,
        ["DOS860"] = 860, ["DOS861"] = 861, ["DOS862"] = 862, ["DOS863"] = 863, ["DOS864"] = 864, ["DOS865"] = 865, ["DOS866"] = 866,
        ["DOS869"] = 869,
        ["KOI8R"] = 20866, ["KOI8U"] = 21866, ["TIS620"] = 874,
        ["SJIS_0208"] = 932, ["EUCJ_0208"] = 20932, ["KSC_5601"] = 949, ["BIG_5"] = 950, ["GB_2312"] = 936, ["GBK"] = 936, ["GB18030"] = 54936,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly Encoding encoding;

    private FirebirdNoneText(string name)
    {
        Name = name;

        int codePage = CodePages[name];

        // Asked of the provider itself, never registered with Encoding: registering would change the host.
        encoding = CodePagesEncodingProvider.Instance.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
            ?? Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    /// <summary>The set where nothing names one.</summary>
    public static FirebirdNoneText Utf8 { get; } = new("UTF8");

    /// <summary>The names <see cref="For" /> knows.</summary>
    public static IEnumerable<string> Names => CodePages.Keys;

    /// <summary>The set's name, spelled as the table spells it: the only form of it a statement ever holds.</summary>
    public string Name { get; }

    /// <summary>Whether the studio decodes the set of this name.</summary>
    /// <param name="name">Firebird's name of a character set.</param>
    public static bool IsKnown(string name) => CodePages.ContainsKey(name);

    /// <summary>
    /// The set a read uses: the option's, else the one the host's connection string names, else UTF8. A host that names <c>NONE</c> names none; one that names a set the studio
    /// has no decoder for is read as ASCII, so that nothing is guessed.
    /// </summary>
    /// <param name="configured">The option's value, validated by the options, or <see langword="null" />.</param>
    /// <param name="host">What the host's connection string names, or <see langword="null" />.</param>
    public static FirebirdNoneText For(string? configured, string? host)
    {
        string? name = configured ?? (string.Equals(host, "NONE", StringComparison.OrdinalIgnoreCase) ? null : host);

        return name is null ? Utf8 : new FirebirdNoneText(IsKnown(name) ? name.ToUpperInvariant() : "ASCII");
    }

    /// <summary>
    /// The bytes as text, when they are text of the set that writes back as the same bytes and is not itself the form of a hex literal; <see langword="null" /> when they can
    /// only be said as hex.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    public string? Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        try
        {
            string text = encoding.GetString(bytes);

            return IsText(text) && encoding.GetBytes(text).AsSpan().SequenceEqual(bytes) ? text : null;
        }
        catch (ArgumentException)
        {
            // What a decoder and an encoder throw for what the set does not hold.
            return null;
        }
    }

    /// <summary>The start of a value that was cut by bytes, as <see cref="Decode(byte[])" /> but leaving out a character the cut went through.</summary>
    /// <param name="bytes">The first bytes of the value.</param>
    public string? DecodeStart(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        try
        {
            char[] characters = new char[encoding.GetMaxCharCount(bytes.Length)];
            int written = encoding.GetDecoder().GetChars(bytes, 0, bytes.Length, characters, 0, flush: false);
            string text = new(characters, 0, written);

            return IsText(text) ? text : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A value's bytes as text: all of it, or the start of one that was cut.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="cut">Whether they are only the first of the value.</param>
    public string? Decode(byte[] bytes, bool cut) => cut ? DecodeStart(bytes) : Decode(bytes);

    /// <summary>The cell of bytes that are no text of the set: the bytes, saying which option names their encoding.</summary>
    /// <param name="bytes">The first bytes of the value, or all of them.</param>
    /// <param name="length">How long the value is, in bytes.</param>
    /// <param name="binaryCap">The most bytes shown.</param>
    public SqlCell AsBytes(byte[] bytes, int length, int binaryCap)
    {
        SqlCell binary = FirebirdValues.BinaryCell(bytes, length, binaryCap);

        return binary with { Text = binary.Text + " " + FirebirdWords.NotInCharacterSet(Name) };
    }

    /// <summary>The bytes the set writes <paramref name="text" /> as, or <see langword="null" /> where it cannot.</summary>
    /// <param name="text">The text.</param>
    public byte[]? Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        try
        {
            return encoding.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }

    private static bool IsText(string text) => !text.Contains('\0', StringComparison.Ordinal) && !FirebirdValues.TryHex(text, out _);
}
