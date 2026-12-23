using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>What the browser's pages add under a policy's refusal in this module, which has no store and no Schema screen.</summary>
public class StructureStillShownTests
{
    [Theory]
    [InlineData("WritePolicy")]
    [InlineData("StorePolicy")]
    public void A_refused_policy_is_followed_by_what_is_still_shown_in_sqlites_words(string policy)
    {
        DatabaseRefusal refusal = Enum.Parse<DatabaseRefusal>(policy);

        DatabasePresentation.StructureStillShown(refusal, SqliteText.Instance).Should().Be(
            "The structure is still shown in the database browser - tables, columns, keys and indexes; rows and definitions are not.");
    }

    [Fact]
    public void Another_refusal_adds_nothing() =>
        DatabasePresentation.StructureStillShown(DatabaseRefusal.CapabilityOff, SqliteText.Instance).Should().BeNull();
}
