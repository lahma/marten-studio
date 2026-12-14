using DataStudio.Fisher.Services;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Services;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// #205: Fisher shows the SQLite module's table rows and the store kit's documents list, so its shortcut sheet lists their row groups, and each lists exactly the keys its Razor handler answers to plus the
/// shell's <c>rowKeys</c> listener's (Space, the arrows, Home and End), both ways: a key added to one side alone fails.
/// </summary>
public sealed class FisherShortcutSheetTests
{
    private static HashSet<string> Listed(string title)
    {
        IEnumerable<StudioShortcutGroup> sheet = [.. FisherDescriptor.Instance.Shortcuts, .. FisherDescriptor.Instance.ExtraShortcuts];

        return [.. sheet.Single(x => x.Title == title).Shortcuts.SelectMany(static x => x.Chords)];
    }

    [Theory]
    [InlineData("Table rows (a row has focus)", "src/DataStudio.Database/Components/Pages/Database/RowGrid.razor")]
    [InlineData("Document lists (a row has focus)", "src/DataStudio.JasperFx/Components/Pages/Documents/DocumentTable.razor")]
    public void The_sheet_lists_a_row_groups_handler_keys_and_the_scripts_and_no_other(string group, string handler)
    {
        HashSet<string> expected = RowKeysScript.HandlerKeys(handler, "private async Task OnRowKeyAsync");
        expected.UnionWith(RowKeysScript.Keys());

        Listed(group).Should().BeEquivalentTo(expected, $"'{group}' on Fisher's sheet and {handler} are one list");
    }

    [Fact]
    public void Fishers_sheet_names_no_other_product()
    {
        IEnumerable<StudioShortcutGroup> sheet = [.. FisherDescriptor.Instance.Shortcuts, .. FisherDescriptor.Instance.ExtraShortcuts];
        string text = string.Join('\n', sheet.SelectMany(static x => x.Shortcuts.Select(static y => y.Does).Append(x.Title)));

        text.Should().NotMatchRegex("(?i)marten|postgres");
    }
}
