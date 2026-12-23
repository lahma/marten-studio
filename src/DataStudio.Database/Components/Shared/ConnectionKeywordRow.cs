namespace DataStudio.Database.Components.Shared;

/// <summary>One keyword of an application's connection string: what the host set, or that it set nothing, and what the default is.</summary>
/// <param name="Keyword">The keyword, as the driver spells it.</param>
/// <param name="Value">What the host set, as text the module has judged safe to show: a password only as set or not set, and a value it has not judged withheld.</param>
/// <param name="IsSet">Whether the host's connection string names the keyword.</param>
/// <param name="Default">What the driver does when the keyword is not set.</param>
internal sealed record ConnectionKeywordRow(string Keyword, string Value, bool IsSet, string Default);
