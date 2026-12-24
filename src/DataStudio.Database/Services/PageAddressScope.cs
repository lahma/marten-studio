namespace DataStudio.Database.Services;

/// <summary>
/// The scope a page's address names, applied to the studio when the address is opened and at no other time: what a page that reads <c>?store=&amp;db=&amp;tenant=</c>
/// does with them. One per page.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two directions, one at a time.</b> An address somebody opened (a link, Back or Forward, a pasted address, a page's own navigation) decides the scope. A choice
/// made in the header decides the address: the shell writes it (<c>DatabaseScopeHost</c>), and until the browser has reported that write the page's parameters still
/// name the scope the visitor has just left. Neither direction may answer its own echo. A page that applied its address again on a scope change undid the choice, the
/// shell wrote the undone scope back, and the two addresses in flight were answered one by the other without end.
/// </para>
/// <para>
/// So an address is applied once, when it differs from the one this page last saw: a scope change, a redraw or a parameter set for another reason finds the same
/// address and applies nothing. And an address the shell wrote is never applied (<see cref="StudioState.TakeAddressWrite" />): it says what the scope already was, and
/// by the time it arrives the visitor may have chosen again.
/// </para>
/// <para>
/// An address that names a source or a database names its tenant too, by leaving it out: all of them. A tenant kept from the page before would show other data than the
/// same address does in a new tab, and the shell would write it into the history entry the visitor went back to.
/// </para>
/// <para>
/// That holds for a page already on screen. <b>The address a page is first given is applied whatever its history entry carries</b>: the shell never opens a page, it
/// only rewrites the address of one. A page that applies its address once, at its start, takes no mark of what the shell writes while it is on screen, and a later
/// Back to such an entry opens it again with that mark still on it.
/// </para>
/// </remarks>
internal sealed class PageAddressScope
{
    /// <summary>The scope part of the address this page last saw.</summary>
    private (string? StoreKey, string? DatabaseId, string? TenantId)? seen;

    /// <summary>
    /// Points the studio at the scope the address names, when the address is newly opened and names one. The listing validates it, so a pasted link to a source
    /// the visitor may not see quietly stays on the one they are allowed.
    /// </summary>
    /// <param name="state">The circuit's scope.</param>
    /// <param name="historyEntryState">What the current history entry carries, which is how the shell's own write is known.</param>
    /// <param name="storeKey">The address's source, or <see langword="null" />.</param>
    /// <param name="databaseId">The address's database, or <see langword="null" />. As the address gave it: a tenant named with no database is looked for in the source's databases.</param>
    /// <param name="tenantId">The address's tenant, or <see langword="null" />.</param>
    /// <param name="cancellationToken">The page's.</param>
    public async Task ApplyAsync(
        StudioState state,
        string? historyEntryState,
        string? storeKey,
        string? databaseId,
        string? tenantId,
        CancellationToken cancellationToken = default)
    {
        // Taken before anything else, so that no write stays marked after the page it was written for has seen it.
        bool shellsOwn = state.TakeAddressWrite(historyEntryState) && seen is not null;

        (string?, string?, string?) address = (storeKey, databaseId, tenantId);
        if (seen == address)
        {
            return;
        }

        // Noted before the first await, so that a second parameter set which lands while the scope is read starts no second reading.
        seen = address;

        // A blank part names nothing, as the shell reads an address (StudioScopeQuery).
        if (shellsOwn || (string.IsNullOrWhiteSpace(storeKey) && string.IsNullOrWhiteSpace(databaseId) && string.IsNullOrWhiteSpace(tenantId)))
        {
            return;
        }

        StudioScope? active = state.ActiveScope;

        bool differs = (storeKey is not null && !string.Equals(storeKey, active?.StoreKey, StringComparison.OrdinalIgnoreCase))
            || (databaseId is not null && !string.Equals(databaseId, active?.DatabaseId, StringComparison.OrdinalIgnoreCase))
            || !string.Equals(string.IsNullOrWhiteSpace(tenantId) ? null : tenantId, active?.TenantId, StringComparison.Ordinal);

        if (differs)
        {
            await state.SetScopeAsync(storeKey ?? active?.StoreKey, databaseId, tenantId, cancellationToken);
        }
    }
}
