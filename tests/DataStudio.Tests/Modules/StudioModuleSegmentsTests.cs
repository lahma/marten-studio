using System.Reflection;

using DataStudio.Services;
using DataStudio.Services.Settings;

namespace DataStudio.Tests.Modules;

/// <summary>
/// The composition's rules for the segments a module's pages are served at: a segment and an assembly each belong to one module, a module's own page
/// assemblies may share a segment, and a served segment is judged like a root (one segment, none the shell keeps).
/// </summary>
public class StudioModuleSegmentsTests
{
    private static readonly Assembly KitAssembly = typeof(StudioModuleSegmentsTests).Assembly;

    private static readonly Assembly ModuleAssembly = typeof(StudioShellDescriptor).Assembly;

    private static readonly Assembly OtherAssembly = typeof(Uri).Assembly;

    private sealed class FakeModule(string key, params StudioPageAssembly[] pages) : IStudioModule
    {
        public string Key => key;

        public string ProductName => "Fake " + key;

        public IReadOnlyList<StudioPageAssembly> PageAssemblies => pages;

        public IReadOnlyList<StudioNavSection> Navigation => [];

        public Type? ScopeSelector => null;

        public Type? HeaderSearch => null;

        public Type? CircuitHost => null;

        public Type? ScopeGate => null;

        public string HomeRoute => key;

        public string Summary => "A fake.";

        public string ExposedSentence => "Fake sentence.";

        public IReadOnlyList<StudioModuleCapabilityGroup> CapabilityGroups => [];

        public string? AllCapabilitiesOption => null;

        public IReadOnlyList<StudioShortcutGroup> Shortcuts => [];

        public string AuditEventIds => string.Empty;
    }

    [Fact]
    public void The_page_assemblies_of_one_module_may_share_a_segment()
    {
        FakeModule one = new("one", new StudioPageAssembly(KitAssembly, "/kit", "one"), new StudioPageAssembly(ModuleAssembly, "/one"));

        StudioShellDescriptor shell = StudioModuleComposition.Compose([one]);

        shell.ModuleOf(typeof(StudioModuleSegmentsTests)).Should().BeSameAs(one);
    }

    [Fact]
    public void The_same_kit_is_served_at_the_segment_of_whichever_module_brings_it()
    {
        StudioShellDescriptor first = StudioModuleComposition.Compose([new FakeModule("first", new StudioPageAssembly(KitAssembly, "/kit", "first"))]);
        StudioShellDescriptor second = StudioModuleComposition.Compose([new FakeModule("second", new StudioPageAssembly(KitAssembly, "/kit", "second"))]);

        first.PageAssemblies.Select(static x => x.Segment).Should().Contain("first").And.NotContain("kit");
        second.PageAssemblies.Select(static x => x.Segment).Should().Contain("second").And.NotContain("kit");
    }

    [Fact]
    public void Two_modules_may_not_serve_one_segment()
    {
        FakeModule one = new("one", new StudioPageAssembly(KitAssembly, "/kit", "shared"));
        FakeModule two = new("two", new StudioPageAssembly(ModuleAssembly, "/shared"));

        foreach (IStudioModule[] order in new[] { new IStudioModule[] { one, two }, [two, one] })
        {
            Action compose = () => StudioModuleComposition.Compose(order);

            compose.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("'one'").And.Contain("'two'").And.Contain("segment 'shared'");
        }
    }

    [Fact]
    public void Two_modules_may_not_serve_one_segment_ignoring_case()
    {
        Action compose = () => StudioModuleComposition.Compose(
        [
            new FakeModule("one", new StudioPageAssembly(KitAssembly, "/kit", "Shared")),
            new FakeModule("two", new StudioPageAssembly(ModuleAssembly, "/other", "SHARED")),
        ]);

        compose.Should().Throw<InvalidOperationException>().WithMessage("*'one' and 'two'*segment 'Shared'*");
    }

    [Fact]
    public void An_assembly_is_one_modules_and_two_that_list_it_are_refused()
    {
        Action compose = () => StudioModuleComposition.Compose(
        [
            new FakeModule("one", new StudioPageAssembly(KitAssembly, "/kit", "one")),
            new FakeModule("two", new StudioPageAssembly(KitAssembly, "/kit2", "two")),
        ]);

        compose.Should().Throw<InvalidOperationException>().WithMessage($"*'{KitAssembly.GetName().Name}'*'one' and 'two'*belongs to one module*");
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("/one")]
    [InlineData("one/")]
    public void A_served_segment_of_more_than_one_segment_is_refused(string servedAt)
    {
        Action compose = () => StudioModuleComposition.Compose([new FakeModule("one", new StudioPageAssembly(KitAssembly, "/kit", servedAt))]);

        compose.Should().Throw<InvalidOperationException>().WithMessage("*'one' are rooted at '/kit' and served at*which is more than one segment*inside another's*");
    }

    [Theory]
    [InlineData("activity")]
    [InlineData("ACTIVITY")]
    [InlineData("_blazor")]
    [InlineData("_framework")]
    [InlineData("_content")]
    [InlineData("opaque-redirect")]
    [InlineData("")]
    public void A_served_segment_the_shell_keeps_for_itself_is_refused(string servedAt)
    {
        Action compose = () => StudioModuleComposition.Compose([new FakeModule("one", new StudioPageAssembly(KitAssembly, "/kit", servedAt))]);

        compose.Should().Throw<InvalidOperationException>().WithMessage("*'one' are rooted at '/kit' and served at*which the shell keeps for itself*");
    }

    [Fact]
    public void A_compile_time_root_of_more_than_one_segment_is_refused_even_when_it_is_served_elsewhere()
    {
        Action nested = () => StudioModuleComposition.Compose([new FakeModule("one", new StudioPageAssembly(KitAssembly, "/kit/sub", "one"))]);

        nested.Should().Throw<InvalidOperationException>().WithMessage("*'one' are rooted at '/kit/sub'*which is more than one segment*");
    }

    [Theory]
    [InlineData("/activity")]
    [InlineData("/ACTIVITY")]
    [InlineData("/_blazor")]
    [InlineData("/_framework")]
    [InlineData("/_content")]
    [InlineData("/opaque-redirect")]
    public void A_compile_time_root_the_shell_keeps_for_itself_is_refused_when_it_is_served_there(string root)
    {
        Action compose = () => StudioModuleComposition.Compose([new FakeModule("one", new StudioPageAssembly(KitAssembly, root))]);

        compose.Should().Throw<InvalidOperationException>().WithMessage($"*'one' are rooted at '{root}'*which the shell keeps for itself*");
    }

    [Fact]
    public void A_root_two_assemblies_of_one_module_share_is_still_refused()
    {
        Action compose = () => StudioModuleComposition.Compose(
        [
            new FakeModule("one", new StudioPageAssembly(KitAssembly, "/kit", "one"), new StudioPageAssembly(OtherAssembly, "/KIT", "one")),
        ]);

        compose.Should().Throw<InvalidOperationException>().WithMessage("*which the pages of 'one' already use*");
    }

    [Fact]
    public void A_segment_is_not_taken_by_a_compile_time_root_that_is_served_elsewhere()
    {
        // The kit is compiled at /kit but served at "one": a module may use the segment "kit" for pages of its own.
        StudioShellDescriptor shell = StudioModuleComposition.Compose(
        [
            new FakeModule("one", new StudioPageAssembly(KitAssembly, "/kit", "one")),
            new FakeModule("two", new StudioPageAssembly(ModuleAssembly, "/two", "kit")),
        ]);

        shell.Modules.Select(static x => x.Key).Should().Equal("one", "two");
    }
}
