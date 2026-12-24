using System.Buffers.Binary;

namespace DataStudio.Sample.Firebird;

/// <summary>
/// What the first page of a database file says of its generation: the on-disk structure's version, which says which server reads it. The sample reads it to choose the image a
/// <c>--file</c> is opened on; nothing is written.
/// </summary>
/// <param name="Major">The on-disk structure's major version: 12 on 3.0, 13 on 4.0 and 5.0.</param>
/// <param name="Minor">Its minor version: 1 on a database 5.0 made.</param>
internal sealed record DatabaseFileHeader(int Major, int Minor)
{
    // Page 1: the page's type at offset 0, the version at 18 with its top bit set for Firebird, the minor version at 64; both little-endian.
    private const int Length = 66;
    private const byte HeaderPage = 1;
    private const int FirebirdFlag = 0x8000;
    private const int VersionOffset = 18;
    private const int MinorOffset = 64;

    /// <summary>The image whose server reads this file as it is, or <see langword="null" /> for a structure no image of the sample's reads.</summary>
    public string? Image => (Major, Minor) switch
    {
        (12, _) => "firebirdsql/firebird:3.0.14",
        (13, 0) => "firebirdsql/firebird:4.0.7",
        (13, 1) => EphemeralFirebird.DefaultImage,
        _ => null,
    };

    /// <summary>Reads the header of the file at <paramref name="path" />.</summary>
    /// <param name="path">The database file.</param>
    /// <exception cref="InvalidOperationException">The file cannot be read, or is no Firebird database.</exception>
    public static DatabaseFileHeader Read(string path)
    {
        byte[] page = new byte[Length];
        int read;

        try
        {
            // Shared with readers only, as the copy into the container opens it: a file something is writing to is refused, for its copy would not be a whole database.
            using FileStream file = File.OpenRead(path);
            read = file.ReadAtLeast(page, Length, throwOnEndOfStream: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The Data Studio Firebird sample could not read the database file: " + exception.Message, exception);
        }

        int version = BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(VersionOffset));

        if (read < Length || page[0] != HeaderPage || (version & FirebirdFlag) == 0)
        {
            throw new InvalidOperationException(path + " is not a Firebird database: its first page is not a Firebird database's header.");
        }

        return new DatabaseFileHeader(version & ~FirebirdFlag, BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(MinorOffset)));
    }
}
