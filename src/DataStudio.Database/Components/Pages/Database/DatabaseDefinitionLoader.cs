using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;

namespace DataStudio.Database.Components.Pages.Database;

/// <summary>
/// The rows a grid has expanded and their definitions, fetched once each and on demand: the one flow of every grid with a definition under its rows.
/// </summary>
/// <remarks>
/// <para>
/// On demand because a definition is a read the gate may refuse - and audit - and a function body can be
/// thousands of lines: a grid of two hundred functions must not ask for two hundred bodies to draw two
/// hundred names. Once each because collapsing and reopening a row is a person looking again, not a
/// reason to ask again.
/// </para>
/// <para>
/// A failed read is not remembered as an answer, so opening the row again tries again. Every failure is a
/// value here - the grid draws it - because an exception escaping a click handler ends the circuit
/// (AGENTS.md hard rule 6).
/// </para>
/// </remarks>
internal sealed class DatabaseDefinitionLoader : IDisposable
{
    private readonly Dictionary<DatabaseObjectRef, DatabaseObjectDefinition> loaded = [];
    private readonly Dictionary<DatabaseObjectRef, string> failures = [];
    private readonly HashSet<DatabaseObjectRef> loading = [];
    private readonly HashSet<DatabaseObjectRef> open = [];
    private CancellationTokenSource cancellation = new();
    private object? list;

    /// <summary>The <c>id</c> of the row a definition is drawn in, for the expander's <c>aria-controls</c>.</summary>
    public static string RowId(string rowKey) =>
        "ms-db-def-" + Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(rowKey)).ToLowerInvariant();

    /// <summary>Takes the list the grid is showing. A new list is a new question: what was open, and what was read for it, belonged to the old one.</summary>
    public void Show(object? model)
    {
        if (!ReferenceEquals(list, model))
        {
            list = model;
            open.Clear();
            Reset();
        }
    }

    /// <summary>Whether the row of <paramref name="reference" /> is open.</summary>
    public bool IsOpen(DatabaseObjectRef reference) => open.Contains(reference);

    /// <summary>
    /// Opens or closes the row of <paramref name="reference" />, and reads its definition on opening. Never for one the list says is not
    /// available: the open row draws the reason instead, and asking would be a refused read, audited and logged as a security Warning.
    /// </summary>
    public async Task ToggleAsync(
        IDatabaseObjectService service,
        PageFailures pageFailures,
        StudioScope? scope,
        DatabaseObjectRef reference,
        bool available,
        Action changed)
    {
        if (open.Remove(reference))
        {
            return;
        }

        open.Add(reference);

        if (available)
        {
            // Drawn open with its spinner first, then filled.
            changed();
            await LoadAsync(service, pageFailures, scope, reference);
        }
    }

    /// <summary>The definition read for <paramref name="reference" />, when there is one.</summary>
    public DatabaseObjectDefinition? Find(DatabaseObjectRef reference) =>
        loaded.TryGetValue(reference, out DatabaseObjectDefinition? definition) ? definition : null;

    /// <summary>Whether a read for <paramref name="reference" /> is in flight.</summary>
    public bool IsLoading(DatabaseObjectRef reference) => loading.Contains(reference);

    /// <summary>Why the last read for <paramref name="reference" /> failed, when it did.</summary>
    public string? FailureOf(DatabaseObjectRef reference) =>
        failures.TryGetValue(reference, out string? failure) ? failure : null;

    /// <summary>Reads <paramref name="reference" />'s definition, unless it has been read or is being read.</summary>
    public async Task LoadAsync(IDatabaseObjectService service, PageFailures pageFailures, StudioScope? scope, DatabaseObjectRef reference)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(pageFailures);
        ArgumentNullException.ThrowIfNull(reference);

        if (scope is null || loaded.ContainsKey(reference) || !loading.Add(reference))
        {
            return;
        }

        failures.Remove(reference);
        CancellationToken token = cancellation.Token;

        try
        {
            DatabaseObjectDefinition definition = await service.GetDefinitionAsync(scope, reference, token);

            if (!token.IsCancellationRequested)
            {
                loaded[reference] = definition;
            }
        }
        catch (OperationCanceledException)
        {
            // The grid moved on to another list; this answer belongs to the old one.
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
            {
                failures[reference] = pageFailures.Words(nameof(DatabaseDefinitionRow), exception);
            }
        }
        finally
        {
            loading.Remove(reference);
        }
    }

    /// <summary>Forgets everything, and abandons reads in flight - the list they were for is gone.</summary>
    public void Reset()
    {
        CancellationTokenSource previous = cancellation;
        cancellation = new CancellationTokenSource();
        previous.Cancel();
        previous.Dispose();

        loaded.Clear();
        failures.Clear();
        loading.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        cancellation.Cancel();
        cancellation.Dispose();
    }
}
