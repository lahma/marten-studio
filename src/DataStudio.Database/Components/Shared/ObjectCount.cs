using DataStudio.Database.Services.Database;

namespace DataStudio.Database.Components.Shared;

/// <summary>One count of a database's objects, as an overview's line at a glance says it (<c>ObjectCounts</c>). The words are the module's.</summary>
/// <param name="Count">How many there are.</param>
/// <param name="Singular">What one is called.</param>
/// <param name="Plural">What any other number is called.</param>
/// <param name="Category">The browser's list of them, when it has one to link to.</param>
internal sealed record ObjectCount(long Count, string Singular, string Plural, DatabaseObjectCategory? Category = null);
