using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Query;

namespace DataStudio.Marten.Services.Documents;

/// <summary>
/// The Postgres-only what-if of an index candidate under the documents list (hypopg): the Marten module's own seam beside the kit's <see cref="IDocumentDataService" />, which has no what-if (a store that
/// is not Postgres has none; the kit's page draws it through the <c>DocumentsWhatIf</c> slot).
/// </summary>
internal interface IDocumentWhatIfService
{
    /// <summary>
    /// X2: the list's own statement planned now and under the index Marten would create for one of the advice's lines - behind
    /// the plan gate of the Query page's advisor (<c>RunLinqQueries</c>, for the database as a whole), composed again from the
    /// request, planned twice and never run, audited. Every refusal is a value; nothing is thrown but for cancellation.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="alias">The collection.</param>
    /// <param name="request">The list the advice was about.</param>
    /// <param name="index">The index to imagine: one <see cref="DocumentPage.WhatIf" /> offered.</param>
    /// <param name="cancellationToken">Cancels the what-if; never the reset after it.</param>
    Task<WhatIfResult> WhatIfAsync(
        StudioScope scope,
        string alias,
        DocumentListRequest request,
        HypotheticalIndex index,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The what-if as the documents page has always called it, on the data service it holds: answered by the service when it is the Marten module's (<see cref="IDocumentWhatIfService" />), and "not compared"
/// by any other. The bridge until the page reads the slot.
/// </summary>
internal static class DocumentWhatIfExtensions
{
    extension(IDocumentDataService data)
    {
        /// <summary>See <see cref="IDocumentWhatIfService.WhatIfAsync" />.</summary>
        public Task<WhatIfResult> WhatIfAsync(
            StudioScope scope,
            string alias,
            DocumentListRequest request,
            HypotheticalIndex index,
            CancellationToken cancellationToken = default) =>
            data is IDocumentWhatIfService service
                ? service.WhatIfAsync(scope, alias, request, index, cancellationToken)
                : Task.FromResult(WhatIfResult.NotCompared(index, "Not compared: this store has no what-if."));
    }

    /// <summary>The indexes a page of the list offers to imagine.</summary>
    /// <param name="page">The page.</param>
    public static IReadOnlyList<HypotheticalIndex> WhatIfIndexesOf(DocumentPage page) => [.. page.WhatIf.OfType<HypotheticalIndex>()];
}
