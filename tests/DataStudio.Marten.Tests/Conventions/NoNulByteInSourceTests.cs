namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// No source file holds a NUL byte (hard rule 9, beside LF and no BOM). A NUL makes git treat the file as binary: <c>git diff</c> says "Bin", a pull request says "Binary file not shown",
/// <c>git grep</c> skips it and the default merge driver will not merge it - and the way it gets in is a NUL written for the escape <c>'\0'</c>, in the very builders a reviewer must be able to
/// read. A character that must be a NUL is spelled <c>'\0'</c>.
/// </summary>
public class NoNulByteInSourceTests
{
    private static readonly string[] Roots = ["src", "tests", "samples", "build", "analyzers"];

    private static readonly string[] Extensions = [".cs", ".razor", ".csproj", ".props", ".targets", ".md", ".css", ".js", ".json", ".txt", ".slnx", ".yml"];

    private static IEnumerable<string> TextFiles() =>
        Roots
            .Select(static root => RepositoryRoot.Combine(root))
            .Where(Directory.Exists)
            .SelectMany(static root => Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            .Where(static x => Extensions.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase))
            .Where(static x => !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "node_modules" + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    [Fact]
    public void No_text_file_of_the_repository_holds_a_NUL_byte()
    {
        string[] files = [.. TextFiles()];

        files.Should().HaveCountGreaterThan(500, "a scan of a fraction of the repository passes for the wrong reason");

        string[] offenders = [.. files.Where(static x => File.ReadAllBytes(x).Contains((byte) 0)).Select(SourceScanner.Relative)];

        offenders.Should().BeEmpty("a NUL byte makes git treat the file as binary; write the escape '\\0' instead: " + string.Join(", ", offenders));
    }

    [Fact]
    public void The_scan_sees_a_nul_where_there_is_one()
    {
        byte[] withNul = [(byte) 'a', 0, (byte) 'b'];
        byte[] without = [(byte) 'a', (byte) '\\', (byte) '0'];

        withNul.Contains((byte) 0).Should().BeTrue();
        without.Contains((byte) 0).Should().BeFalse("the escape is two ordinary characters");
    }
}
