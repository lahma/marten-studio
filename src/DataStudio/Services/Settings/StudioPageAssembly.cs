using System.Reflection;

namespace DataStudio.Services.Settings;

/// <summary>One assembly whose routable components are studio pages, the compile-time root its <c>@page</c> directives use, and the segment it is served at.</summary>
/// <param name="Assembly">The assembly.</param>
/// <param name="CompileTimeRoot">
/// The rooted prefix every page template in <paramref name="Assembly" /> starts with - <c>/marten</c>, or <c>/</c> for the shell's own pages. A page's
/// address below the mount is its <c>@page</c> template without the leading slash, with this root replaced by the segment the assembly is served at
/// (<see cref="Segment" />, which is the root's own unless <paramref name="ServedAt" /> says otherwise): <c>@page "/marten/documents"</c> is served at
/// <c>{mount}/marten/documents</c>.
/// </param>
/// <param name="ServedAt">
/// The one segment below the mount where the assembly's pages are served, when it is not the compile-time root's: a page assembly that more than one
/// module brings is compiled once, at a root of its own (<c>/database</c>), and served at the segment of the module that brings it (<c>postgres</c>), so
/// <c>@page "/database/objects"</c> is served at <c>{mount}/postgres/objects</c>. <see langword="null" /> serves it at the compile-time root's.
/// </param>
internal sealed record StudioPageAssembly(Assembly Assembly, string CompileTimeRoot, string? ServedAt = null)
{
    /// <summary>
    /// The one segment below the mount where the assembly's pages are served: <see cref="ServedAt" /> when given, else the compile-time root's, as
    /// written (<c>marten</c> for <c>/marten</c>, and the empty string for the shell's own <c>/</c>). The composition refuses a segment of more than
    /// one segment, and judges segments by this one (<see cref="StudioModuleComposition" />).
    /// </summary>
    public string Segment => ServedAt ?? CompileTimeRoot.Trim('/');

    /// <summary>
    /// The address, rooted at the mount, where the page whose <c>@page</c> template is <paramref name="template" /> is served: the template with its
    /// compile-time root replaced by <c>/</c> and the served segment. <c>/</c> is the mount itself.
    /// </summary>
    /// <remarks>The template is already known to start with the compile-time root; the caller checked.</remarks>
    /// <param name="template">A page's route template, rooted at <paramref name="compileTimeRoot" />.</param>
    /// <param name="compileTimeRoot">The assembly's compile-time root.</param>
    /// <param name="segment">The segment the assembly is served at.</param>
    internal static string AddressOf(string template, string compileTimeRoot, string segment)
    {
        // The shell's own root is "/", which is no prefix of a segment: every template is below it.
        string prefix = compileTimeRoot.TrimEnd('/');

        if (segment.Length == 0 || string.Equals(prefix, "/" + segment, StringComparison.OrdinalIgnoreCase))
        {
            return template;
        }

        return "/" + segment + template[prefix.Length..];
    }

    /// <inheritdoc cref="AddressOf(string, string, string)" />
    public string AddressOf(string template) => AddressOf(template, CompileTimeRoot, Segment);
}
