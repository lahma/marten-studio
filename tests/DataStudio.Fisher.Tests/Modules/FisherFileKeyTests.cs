using DataStudio.Fisher.Services;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>Task gc8z: what makes two connection strings one physical file, which every comparison of files in the listing uses.</summary>
public class FisherFileKeyTests
{
    private static bool Same(string left, string right) => FisherFileKey.Comparer.Equals(FisherFileKey.Of(left), FisherFileKey.Of(right));

    [Fact]
    public void One_file_spelled_two_ways_is_one_key_and_a_relative_path_is_resolved_against_the_current_directory()
    {
        Same("Data Source=a.db", "Data Source=./a.db;Pooling=False").Should().BeTrue();
        Same("Data Source=a.db", "Data Source=sub/../a.db").Should().BeTrue();
        FisherFileKey.Of("Data Source=a.db").Should().Be(Path.GetFullPath("a.db"));
        Same("Data Source=a.db", "Data Source=b.db").Should().BeFalse();
    }

    [Fact]
    public void A_file_URI_of_the_same_path_is_the_same_key()
    {
        Same("Data Source=a.db", "Data Source=file:a.db").Should().BeTrue();
        Same("Data Source=a.db", "Data Source=file:a.db?mode=rwc").Should().BeTrue();
    }

    [Fact]
    public void On_a_file_system_that_ignores_case_the_same_path_in_another_case_is_one_key_and_elsewhere_it_is_two()
    {
        string upper = Path.Combine(Path.GetTempPath(), "X", "A.db");
        string lower = upper.ToLowerInvariant();

        Same("Data Source=" + upper, "Data Source=" + lower).Should().Be(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS());

        if (OperatingSystem.IsWindows())
        {
            Same(@"Data Source=C:\x\a.db", @"Data Source=c:\X\A.db").Should().BeTrue();
        }
    }

    [Fact]
    public void Two_memory_databases_of_different_names_are_two_keys_and_a_string_that_does_not_parse_is_its_own_key()
    {
        Same("Data Source=file:one?mode=memory&cache=shared", "Data Source=file:two?mode=memory&cache=shared").Should().BeFalse();
        Same("Data Source=file:one?mode=memory&cache=shared", "Data Source=file:one?mode=memory&cache=shared").Should().BeTrue();
        Same("Data Source=:memory:", "Data Source=a.db").Should().BeFalse();
        FisherFileKey.Of("this is not a connection string").Should().Be("this is not a connection string");
        Same("this is not a connection string", "another one that is not").Should().BeFalse();
    }
}
