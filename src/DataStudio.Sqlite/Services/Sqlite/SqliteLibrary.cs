using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using SQLitePCL;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// What the module knows of the SQLite library the application loaded - one per process, the same for every source: its version compared as a version, never as a string, and the name of the
/// native library SQLitePCLRaw loaded.
/// </summary>
internal static class SqliteLibrary
{
    /// <summary>The first release that fixes CVE-2025-6965 (memory corruption through a query with more aggregate terms than the columns available).</summary>
    internal static readonly Version Cve20256965FixedIn = new(3, 50, 2);

    /// <summary>
    /// Whether <paramref name="version" /> is older than 3.50.2, which fixes CVE-2025-6965. Expressed on a parsed version so that the Connection page and the SQL console ask the one question.
    /// </summary>
    /// <param name="version">The library's version.</param>
    public static bool IsBelowCve20256965Fix(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);

        return version < Cve20256965FixedIn;
    }

    /// <summary>
    /// Whether the library whose <c>sqlite_version()</c> is <paramref name="text" /> is older than 3.50.2. A version that cannot be parsed is <see langword="false" />: the page says nothing of
    /// what it cannot read.
    /// </summary>
    /// <param name="text">What <c>sqlite_version()</c> answered.</param>
    public static bool IsBelowCve20256965Fix(string? text) =>
        TryParseVersion(text, out Version? version) && IsBelowCve20256965Fix(version);

    /// <summary>
    /// Parses <c>sqlite_version()</c>: <c>3.50.4</c>, or a vendor's <c>3.46.1.4</c> or <c>3.45.1-sqlcipher</c>. Only the leading dotted numbers count, so "3.9" is older than "3.50", which a string
    /// comparison would get wrong.
    /// </summary>
    /// <param name="text">The version text.</param>
    /// <param name="version">The parsed version, with at least a major and a minor part.</param>
    public static bool TryParseVersion(string? text, [NotNullWhen(true)] out Version? version)
    {
        version = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        int end = 0;
        string trimmed = text.Trim();

        while (end < trimmed.Length && (char.IsAsciiDigit(trimmed[end]) || trimmed[end] == '.'))
        {
            end++;
        }

        string leading = trimmed[..end].TrimEnd('.');

        if (!Version.TryParse(leading, out Version? parsed) || parsed.Major < 0 || parsed.Minor < 0)
        {
            return false;
        }

        version = parsed;
        return true;
    }

    /// <summary>The name of the native library SQLitePCLRaw loaded, or <see langword="null" /> when it says none.</summary>
    public static string? NativeLibraryName()
    {
        try
        {
            // The provider is set by SqliteConnection's static initialization: run it first, so that a page that is the process's first SQLite use names the library it will load.
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Microsoft.Data.Sqlite.SqliteConnection).TypeHandle);

            string? name = raw.GetNativeLibraryName();
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (Exception)
        {
            // No provider could be set, or SQLitePCLRaw says so in an exception type of its own (at 2.1.6 a plain System.Exception): there is nothing to name.
            return null;
        }
    }

    /// <summary>A number in the invariant culture.</summary>
    internal static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
