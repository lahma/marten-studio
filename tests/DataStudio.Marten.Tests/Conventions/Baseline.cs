using System.Text;

using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Compares a text with its reviewed baseline, a <c>*.verified.*</c> file checked in beside the tests, and fails with the changed lines when they differ.
/// </summary>
/// <remarks>
/// <para>
/// The comparison is exact but for line endings, which are LF on both sides. A failure also writes the text to the <c>*.received.*</c> file beside the baseline, byte for byte what the
/// baseline would become (UTF-8 without a byte-order mark, LF): read the diff, and if the change is the one intended, move that file over the baseline to accept it
/// (<c>tests/AGENTS.md</c>). DiffPlex only renders the diff.
/// </para>
/// <para>
/// Linked into every fast test project, so each baseline is compared, reported and accepted the same way.
/// </para>
/// </remarks>
internal static class Baseline
{
    /// <summary>Compares <paramref name="text" /> with the baseline <paramref name="path" /> names.</summary>
    /// <param name="path">The baseline in this test project, without its <c>.verified</c>: <c>Verify/X.txt</c> is the file <c>Verify/X.verified.txt</c>.</param>
    /// <param name="text">The text a test produced.</param>
    public static void Verify(string path, string text)
    {
        // The folder of a test project is named as its assembly. The path of this source file would not do: a CI build maps source paths away.
        string project = RepositoryRoot.Combine("tests", typeof(Baseline).Assembly.GetName().Name!);

        if (Compare(Path.Combine(project, path), text) is { } failure)
        {
            Assert.Fail(failure);
        }
    }

    /// <summary>What <see cref="Verify" /> does at a full path, with the failure returned: null when the text is the baseline.</summary>
    internal static string? Compare(string path, string text)
    {
        string verified = Path.ChangeExtension(path, ".verified" + Path.GetExtension(path));
        string received = Path.ChangeExtension(path, ".received" + Path.GetExtension(path));

        string actual = WithLineFeeds(text);
        string? expected = File.Exists(verified) ? WithLineFeeds(File.ReadAllText(verified)) : null;

        if (string.Equals(expected, actual, StringComparison.Ordinal))
        {
            File.Delete(received);
            return null;
        }

        File.WriteAllText(received, actual);

        return expected is null
            ? $"{Path.GetFileName(verified)} does not exist. Read {received} and, if it is right, rename it to that."
            : $"{Path.GetFileName(verified)} differs. If the change is the one intended, accept it by moving {received} over it.\n{Changes(expected, actual)}";
    }

    private static string WithLineFeeds(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The changed lines, each run of them under its line number in the received text.</summary>
    private static string Changes(string expected, string actual)
    {
        StringBuilder changes = new();
        int line = 1;
        bool inChange = false;

        // DiffPlex ignores whitespace unless told not to, and a change of whitespace alone would fail with no line to show.
        foreach (DiffPiece piece in InlineDiffBuilder.Diff(expected, actual, ignoreWhiteSpace: false).Lines)
        {
            if (piece.Type == ChangeType.Unchanged)
            {
                line++;
                inChange = false;
                continue;
            }

            if (!inChange)
            {
                changes.Append("@@ line ").Append(line).Append(" @@\n");
                inChange = true;
            }

            bool removed = piece.Type == ChangeType.Deleted;
            changes.Append(removed ? "- " : "+ ").Append(piece.Text).Append('\n');

            if (!removed)
            {
                line++;
            }
        }

        return changes.ToString();
    }
}
