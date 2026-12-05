namespace DataStudio.Sample.Fisher.Domain.Documents;

/// <summary>
/// A document with every one of Fisher's optional metadata columns turned on, so the studio's "explain
/// this document" pane has the full set to render.
/// </summary>
/// <remarks>
/// Correlation, causation, headers and last-modified-by are all off by default and all cost a column, so
/// most stores have none of them. This one has all of them - together with <see cref="MinimalNote" />,
/// which has none, it brackets the whole range the metadata pane has to survive.
/// </remarks>
public sealed class AuditNote
{
    public Guid Id { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string Severity { get; set; } = "info";
}

/// <summary>
/// A document with none of the optional metadata columns on: only the columns Fisher always writes.
/// </summary>
/// <remarks>
/// The opposite bracket to <see cref="AuditNote" />: together they bracket the metadata the studio has to render.
/// </remarks>
public sealed class MinimalNote
{
    public Guid Id { get; set; }

    public string Text { get; set; } = string.Empty;
}
