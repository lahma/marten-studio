// Linked into a module's compilation by its project (<Compile Include="../Shared/..." />); no project compiles this folder by itself.

namespace Microsoft.CodeAnalysis;

/// <summary>
/// Marks a type as its own assembly's alone: the compiler does not show it to another compilation, whatever <c>InternalsVisibleTo</c> says. It is what lets one source file be compiled
/// into two modules of which one sees the other's internals, without the two types clashing.
/// </summary>
[Embedded]
[AttributeUsage(AttributeTargets.All, Inherited = false)]
internal sealed partial class EmbeddedAttribute : Attribute;
