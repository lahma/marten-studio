using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>The SQLite library's version, compared as a version and never as a string, and what the module says of one older than 3.50.2 (CVE-2025-6965).</summary>
public class SqliteLibraryTests
{
    [Theory]
    [InlineData("3.50.1", true)]
    [InlineData("3.50.2", false)]
    [InlineData("3.50.4", false)]
    [InlineData("3.9.0", true)]
    [InlineData("3.100.0", false)]
    [InlineData("3.46.1.4", true)]
    [InlineData("3.45.1-sqlcipher", true)]
    [InlineData("4.0.0", false)]
    public void The_fix_is_asked_of_the_parsed_version(string version, bool below)
    {
        SqliteLibrary.IsBelowCve20256965Fix(version).Should().Be(below);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("three")]
    [InlineData("v3.50")]
    [InlineData("3")]
    public void A_version_that_cannot_be_parsed_says_nothing(string version)
    {
        SqliteLibrary.TryParseVersion(version, out _).Should().BeFalse();
        SqliteLibrary.IsBelowCve20256965Fix(version).Should().BeFalse();
    }

    [Fact]
    public void A_null_version_says_nothing()
    {
        SqliteLibrary.IsBelowCve20256965Fix((string?) null).Should().BeFalse();
    }

    [Fact]
    public void The_version_overload_is_the_one_the_text_overload_asks()
    {
        SqliteLibrary.IsBelowCve20256965Fix(new Version(3, 50, 1)).Should().BeTrue();
        SqliteLibrary.IsBelowCve20256965Fix(new Version(3, 50, 2)).Should().BeFalse();
    }

    [Fact]
    public void The_old_library_notice_names_the_version_and_the_cve_and_where_it_is_updated()
    {
        IReadOnlyList<SqliteNotice> notices = SqliteConnectionNotices.For("3.50.1", sharedMemory: false, "30");

        SqliteNotice notice = notices.Should().ContainSingle().Which;
        notice.Id.Should().Be(SqliteConnectionNotices.OldLibraryId);
        notice.Text.Should().Contain("SQLite 3.50.1").And.Contain("3.50.2").And.Contain("CVE-2025-6965").And.Contain("SQLitePCLRaw bundle");
    }

    [Fact]
    public void A_current_or_unreadable_library_has_no_notice()
    {
        SqliteConnectionNotices.For("3.50.2", sharedMemory: false, "30").Should().BeEmpty();
        SqliteConnectionNotices.For(null, sharedMemory: false, "30").Should().BeEmpty();
        SqliteConnectionNotices.For("garbage", sharedMemory: false, "30").Should().BeEmpty();
    }

    [Fact]
    public void A_shared_memory_database_has_the_locking_notice_naming_the_timeout()
    {
        SqliteNotice notice = SqliteConnectionNotices.For("3.50.4", sharedMemory: true, "12.5").Should().ContainSingle().Which;

        notice.Id.Should().Be(SqliteConnectionNotices.SharedMemoryId);
        notice.Text.Should().Contain("shared cache").And.Contain("SQLITE_LOCKED").And.Contain("QueryTimeout (12.5 s)");
    }
}
