namespace DataStudio.Marten.Services.Projections;

/// <summary>
/// The sentences of the orphaned-progression-rows block that say how Marten removes a row: the module's words (<c>StoreText</c>), spelled as members of the kit's <see cref="OrphanWording" /> so the
/// pages and checks that name them read as they always did.
/// </summary>
internal static class MartenOrphanWording
{
    extension(OrphanWording)
    {
        /// <summary>Marten's own call that removes the row, as C# a person pastes into the host's code, or <see langword="null" /> for a name that would not read on screen as what it is.</summary>
        /// <param name="name">The row's name, as the table holds it.</param>
        public static string? MartenCall(string name) => MartenStoreText.Instance.OrphanRemovalCall(name);
    }
}
