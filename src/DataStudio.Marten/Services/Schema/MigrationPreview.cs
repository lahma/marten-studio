namespace DataStudio.Marten.Services.Schema;

/// <summary>
/// The SQL Marten would run to bring this database up to its configuration.
/// </summary>
/// <remarks>
/// Rendering a migration is <c>SchemaMigration.WriteAllUpdates(TextWriter, Migrator, AutoCreate)</c> into
/// a <see cref="StringWriter" /> and nothing else: Weasel 9.32's <c>SchemaMigration</c> has neither
/// <c>ToSql()</c> nor <c>UpdateSql()</c>, whatever the plan's Appendix A said. Producing this <em>never
/// applies anything</em> - it opens a connection to read the current shape of the database and writes the
/// difference to a string.
/// </remarks>
/// <param name="Sql">The migration script, exactly as it would be executed.</param>
/// <param name="ObjectCount">How many schema objects the script touches.</param>
/// <param name="Deltas">Which objects, and how each of them differs.</param>
/// <param name="Difference">Weasel's overall verdict for the migration.</param>
/// <param name="Notice">
/// What could not be rendered, or <see langword="null" />. A migration whose verdict is <c>Invalid</c>
/// cannot be written as an update script at all - Weasel refuses, because running it would mean dropping
/// something - and saying so is more use than an empty code block.
/// </param>
internal sealed record MigrationPreview(
    string Sql,
    int ObjectCount,
    IReadOnlyList<SchemaObjectDifference> Deltas,
    string Difference,
    string? Notice)
{
    /// <summary>Nobody has asked for a preview yet.</summary>
    public static MigrationPreview None { get; } = new(string.Empty, 0, [], "None", null);

    /// <summary>The preview was not rendered for this visitor, and this is why.</summary>
    public static MigrationPreview Refused(SchemaScriptRefusal refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        return None with { Withheld = refusal };
    }

    /// <summary>
    /// Why this visitor may not see the migration, or <see langword="null" /> when they may. The script spans
    /// every tenant and every document type (<see cref="SchemaScriptGate" />), so a refused preview carries no
    /// SQL, no deltas and no notice at all.
    /// </summary>
    public SchemaScriptRefusal? Withheld { get; init; }

    /// <summary>Whether there is any SQL to copy or download.</summary>
    public bool HasSql => Sql.Trim().Length > 0;

    /// <summary>How large the script is, for the download button's label.</summary>
    public int Bytes => System.Text.Encoding.UTF8.GetByteCount(Sql);

    /// <summary>
    /// The statements in this script that remove or rewrite something.
    /// </summary>
    /// <remarks>
    /// Computed rather than stored, so it can never disagree with <see cref="Sql" />. See
    /// <see cref="MigrationRisk" /> for why <c>AutoCreate.CreateOrUpdate</c> needs this at all.
    /// </remarks>
    public IReadOnlyList<DestructiveStatement> DestructiveStatements => MigrationRisk.Find(Sql);

    /// <summary>Whether running this would remove or rewrite an object.</summary>
    public bool IsDestructive => DestructiveStatements.Count > 0;

    /// <summary>
    /// The statements in this script that remove nothing but are worth reading before it runs: an index build that makes
    /// writers wait, and Weasel 9.46's partition-index rebuild (<see cref="MigrationRisk.Notes" />). Computed, like
    /// <see cref="DestructiveStatements" />, so it cannot disagree with <see cref="Sql" />.
    /// </summary>
    public IReadOnlyList<MigrationNote> Notes => MigrationRisk.Notes(Sql);

    /// <summary>
    /// What running this will lock and rewrite, table by table, with each table's estimated rows and size from <c>pg_class</c>
    /// statistics and - only for a visitor who passes the Activity gate - the sessions locking it now. Read by the service when the
    /// preview is rendered (<c>SchemaDataService.PreviewAsync</c>), so unlike <see cref="Notes" /> it is a value the service sets;
    /// <see cref="MigrationImpact.None" /> everywhere else.
    /// </summary>
    public MigrationImpact Impact { get; init; } = MigrationImpact.None;
}
