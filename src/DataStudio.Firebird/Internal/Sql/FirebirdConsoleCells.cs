using System.Data.Common;
using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// One cell of a console result, formatted and capped. A blob is read up to the cell's cap and never whole, so that a row of large blobs costs what the grid shows of
/// them.
/// </summary>
/// <remarks>
/// <para>
/// Two formatters, because this one formats what the provider hands over for columns nobody knows, and <see cref="FirebirdValues" /> writes a key and binds it. What both
/// write alike - bytes, a floating number, a UUID, a time - is written there.
/// </para>
/// <para>
/// <b><c>CHARACTER SET NONE</c>.</b> The connection is UTF8, and the provider gives the text of a <c>CHAR</c> or a <c>VARCHAR</c> already decoded, so what was no UTF-8
/// in one is lost, and the console's note says how to read it. A text blob gives its bytes. No column says its set here, but the server sends every column that has
/// one as UTF-8: bytes that are none are of a <c>NONE</c> column, and are read as the row browser reads them.
/// </para>
/// </remarks>
internal static class FirebirdConsoleCells
{
    /// <summary>The most bytes one character takes in a character set Firebird sends text in.</summary>
    private const int BytesPerCharacter = 4;

    private const int UuidBytes = 16;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>A text blob's type as the server's declarations and the row browser say it.</summary>
    private const string TextBlobName = "BLOB SUB_TYPE TEXT";

    /// <summary>A column's type as the grid's header says it: the provider's name, and for a text blob the words the row browser uses.</summary>
    /// <param name="provider">The type as the provider names it.</param>
    public static string TypeName(string provider) => provider == "BLOB SUB_TYPE 1" ? TextBlobName : provider;

    /// <summary>The cell in column <paramref name="ordinal" /> of the row the reader is on.</summary>
    /// <param name="reader">The reader, on a row.</param>
    /// <param name="ordinal">The column.</param>
    /// <param name="typeName">The column's type as the provider names it.</param>
    /// <param name="isUuid">Whether it is sixteen bytes of fixed length, which the provider takes for a UUID.</param>
    /// <param name="caps">The caps on one cell.</param>
    /// <param name="none">What the bytes of a <c>NONE</c> text blob are read as.</param>
    public static async Task<SqlCell> ReadAsync(DbDataReader reader, int ordinal, string typeName, bool isUuid, ConsoleCellCaps caps, FirebirdNoneText none)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(caps);
        ArgumentNullException.ThrowIfNull(none);

        if (reader.IsDBNull(ordinal))
        {
            return SqlCell.Null;
        }

        switch (typeName)
        {
            case "BLOB":
                return await BinaryBlobAsync(reader, ordinal, caps).ConfigureAwait(false);

            case TextBlobName:
                return await TextBlobAsync(reader, ordinal, caps, none).ConfigureAwait(false);

            case "ARRAY":
                // The provider gives an array only whole.
                return new SqlCell(FirebirdWords.ConsoleArrayNotRead, SqlCellKind.Array, true, 0);

            default:
                object value = reader.GetValue(ordinal);

                // Asked for one byte more, for the sake of a VARCHAR(16) (FirebirdConsoleStatements.Bindings), the server pads a CHAR(16) with it.
                return Value(isUuid && value is byte[] bytes ? new Guid(bytes.AsSpan(0, UuidBytes), bigEndian: true) : value, typeName, caps);
        }
    }

    private static SqlCell Value(object value, string typeName, ConsoleCellCaps caps) => value switch
    {
        // What the server was asked to write itself (FirebirdConsoleStatements.Bindings).
        string text when typeName is "NUMERIC" or "DECIMAL" or "SMALLINT" or "INTEGER" or "BIGINT" or "INT128" or "DECFLOAT" => Short(text, SqlCellKind.Number),
        string text when typeName.EndsWith("TIME ZONE", StringComparison.Ordinal) => Short(text, SqlCellKind.Timestamp),
        string text => Text(text, caps.MaxCellLength),
        bool flag => Short(flag ? "TRUE" : "FALSE", SqlCellKind.Boolean),
        byte[] bytes => FirebirdValues.BinaryCell(bytes, bytes.Length, caps.MaxBinaryBytes),
        float real => Short(FirebirdValues.Number(real), SqlCellKind.Number),
        double real => Short(FirebirdValues.Number(real), SqlCellKind.Number),
        short or int or long or decimal => Short(((IFormattable) value).ToString(null, CultureInfo.InvariantCulture), SqlCellKind.Number),
        DateTime moment => Short(
            typeName == "DATE" ? moment.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : FirebirdValues.Timestamp(moment), SqlCellKind.Timestamp),
        TimeSpan time => Short(FirebirdValues.TimeText(time), SqlCellKind.Timestamp),
        Guid id => Short(FirebirdValues.UuidText(id), SqlCellKind.Uuid),
        _ => Text(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, caps.MaxCellLength),
    };

    private static SqlCell Short(string text, SqlCellKind kind) => new(text, kind, false, text.Length);

    /// <summary>A text cut at the cap, never inside a surrogate pair.</summary>
    private static SqlCell Text(string text, int cap) => text.Length <= cap
        ? new SqlCell(text, SqlCellKind.Text, false, text.Length)
        : new SqlCell(Cut(text, cap) + "…", SqlCellKind.Text, true, text.Length);

    private static string Cut(string text, int cap) => text[..(cap > 0 && char.IsHighSurrogate(text[cap - 1]) ? cap - 1 : cap)];

    private static async Task<SqlCell> BinaryBlobAsync(DbDataReader reader, int ordinal, ConsoleCellCaps caps)
    {
        Stream blob = reader.GetStream(ordinal);

        await using (blob.ConfigureAwait(false))
        {
            long length = blob.Length;
            byte[] start = await StartAsync(blob, (int) Math.Min(length, caps.MaxBinaryBytes)).ConfigureAwait(false);

            return FirebirdValues.BinaryCell(start, (int) Math.Min(length, int.MaxValue), caps.MaxBinaryBytes);
        }
    }

    /// <summary>A text blob, from its bytes: as they were stored for a <c>NONE</c> column, and as UTF-8 for every other.</summary>
    private static async Task<SqlCell> TextBlobAsync(DbDataReader reader, int ordinal, ConsoleCellCaps caps, FirebirdNoneText none)
    {
        // More bytes than the cap has characters, so the characters kept are whole even where the bytes read end inside one.
        int most = checked((caps.MaxCellLength + 1) * BytesPerCharacter);
        Stream blob = reader.GetStream(ordinal);

        await using (blob.ConfigureAwait(false))
        {
            long length = blob.Length;
            bool cut = length > most;
            byte[] bytes = await StartAsync(blob, (int) Math.Min(length, most)).ConfigureAwait(false);
            int fullBytes = (int) Math.Min(length, int.MaxValue);
            string? text = Utf8(bytes, cut) ?? none.Decode(bytes, cut);

            if (text is null)
            {
                return none.AsBytes(bytes, fullBytes, caps.MaxBinaryBytes);
            }

            return cut
                ? new SqlCell(Cut(text, Math.Min(caps.MaxCellLength, text.Length)) + "…", SqlCellKind.Text, true, fullBytes)
                : Text(text, caps.MaxCellLength);
        }
    }

    /// <summary>The bytes as UTF-8, or <see langword="null" /> where they are none; a cut value may end inside a character.</summary>
    private static string? Utf8(byte[] bytes, bool cut)
    {
        try
        {
            char[] characters = new char[StrictUtf8.GetMaxCharCount(bytes.Length)];
            int written = StrictUtf8.GetDecoder().GetChars(bytes, 0, bytes.Length, characters, 0, flush: !cut);

            return new string(characters, 0, written);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static async Task<byte[]> StartAsync(Stream blob, int count)
    {
        byte[] start = new byte[count];
        int filled = 0;

        while (filled < count)
        {
            // No token: the provider's cancel is not used (D58); the read is ended from outside, and the caller looks at its token between rows.
            int read = await blob.ReadAsync(start.AsMemory(filled), CancellationToken.None).ConfigureAwait(false);

            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        return filled == count ? start : start[..filled];
    }
}
