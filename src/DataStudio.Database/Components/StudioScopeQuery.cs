#region License
/*
 * All content copyright Marko Lahma, unless otherwise indicated. All rights reserved.
 *
 * Licensed under the Apache License, Version 2.0 (the "License"); you may not
 * use this file except in compliance with the License. You may obtain a copy
 * of the License at
 *
 *   http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS, WITHOUT
 * WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the
 * License for the specific language governing permissions and limitations
 * under the License.
 *
 */
#endregion

using DataStudio.Database.Services;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace DataStudio.Database.Components;

/// <summary>
/// The source, database and tenant as they travel in the query string.
/// </summary>
/// <remarks>
/// <para>
/// Plan D9: scope lives in the URL for the same reason a document id does — a link someone pastes into a
/// chat has to reopen the same thing. The studio writes it on every scope change and reads it back on
/// load; anything the visitor's own listings do not carry is ignored rather than reported, because the
/// values arrive from a URL and a URL is something anyone can type.
/// </para>
/// <para>
/// The source key's parameter is the studio's own (<see cref="DataStudio.Database.Services.Settings.DiagnosticsDescriptor.SourceQueryParameter" />:
/// <c>store</c> in the Marten module); the database and the tenant are spelled the same in every studio.
/// </para>
/// </remarks>
internal static class StudioScopeQuery
{
    /// <summary>The query-string name of the database identity.</summary>
    internal const string DatabaseIdParameter = DatabasePageRoutes.DatabaseIdParameter;

    /// <summary>The query-string name of the tenant id.</summary>
    internal const string TenantIdParameter = DatabasePageRoutes.TenantIdParameter;

    /// <summary>
    /// The scope named by <paramref name="uri" />'s query string, each part <see langword="null" /> when
    /// it is absent or blank.
    /// </summary>
    /// <param name="uri">The URI to read.</param>
    /// <param name="sourceParameter">The studio's source parameter (<see cref="DataStudio.Database.Services.Settings.DiagnosticsDescriptor.SourceQueryParameter" />).</param>
    internal static (string? StoreKey, string? DatabaseId, string? TenantId) Read(string uri, string sourceParameter)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParameter);

        int queryStart = uri.IndexOf('?', StringComparison.Ordinal);
        if (queryStart < 0)
        {
            return (null, null, null);
        }

        int fragmentStart = uri.IndexOf('#', queryStart);
        string query = fragmentStart < 0 ? uri[queryStart..] : uri[queryStart..fragmentStart];

        Dictionary<string, StringValues> parsed = QueryHelpers.ParseQuery(query);
        return (Single(parsed, sourceParameter), Single(parsed, DatabaseIdParameter), Single(parsed, TenantIdParameter));
    }

    /// <summary>
    /// The current URL with <paramref name="scope" /> written into its query string, leaving every other
    /// parameter alone. A part the scope does not have is removed rather than written empty.
    /// </summary>
    /// <param name="navigation">The circuit's navigation manager.</param>
    /// <param name="scope">The scope to write, or <see langword="null" /> to remove all three.</param>
    /// <param name="sourceParameter">The studio's source parameter (<see cref="DataStudio.Database.Services.Settings.DiagnosticsDescriptor.SourceQueryParameter" />).</param>
    internal static string WithScope(NavigationManager navigation, StudioScope? scope, string sourceParameter)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParameter);

        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
        AddScope(parameters, scope, sourceParameter);
        return navigation.GetUriWithQueryParameters(parameters);
    }

    /// <summary>
    /// Sets the source, database and tenant entries of <paramref name="scope" /> in <paramref name="parameters" />, for a page that
    /// builds its own address with <c>GetUriWithQueryParameters</c>: a part the scope does not have is set to
    /// <see langword="null" />, which removes it from the address rather than writing it empty.
    /// </summary>
    /// <param name="parameters">The page's query parameters, to which the three scope entries are added or replaced.</param>
    /// <param name="scope">The scope to write, or <see langword="null" /> to remove all three.</param>
    /// <param name="sourceParameter">The studio's source parameter (<see cref="DataStudio.Database.Services.Settings.DiagnosticsDescriptor.SourceQueryParameter" />).</param>
    internal static void AddScope(IDictionary<string, object?> parameters, StudioScope? scope, string sourceParameter)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParameter);

        parameters[sourceParameter] = NullIfBlank(scope?.StoreKey);
        parameters[DatabaseIdParameter] = NullIfBlank(scope?.DatabaseId);
        parameters[TenantIdParameter] = NullIfBlank(scope?.TenantId);
    }

    /// <summary>
    /// <paramref name="url" /> with the source, database and tenant of <paramref name="scope" /> appended -
    /// each only when the scope has it - for a link built rather than navigated to.
    /// </summary>
    /// <param name="url">The link, which may already carry a query string.</param>
    /// <param name="scope">The scope to carry, or <see langword="null" /> for none.</param>
    /// <param name="sourceParameter">The studio's source parameter (<see cref="DataStudio.Database.Services.Settings.DiagnosticsDescriptor.SourceQueryParameter" />).</param>
    internal static string Append(string url, StudioScope? scope, string sourceParameter)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParameter);

        if (scope is null)
        {
            return url;
        }

        if (!string.IsNullOrEmpty(scope.StoreKey))
        {
            url = QueryHelpers.AddQueryString(url, sourceParameter, scope.StoreKey);
        }

        if (!string.IsNullOrEmpty(scope.DatabaseId))
        {
            url = QueryHelpers.AddQueryString(url, DatabaseIdParameter, scope.DatabaseId);
        }

        if (!string.IsNullOrEmpty(scope.TenantId))
        {
            url = QueryHelpers.AddQueryString(url, TenantIdParameter, scope.TenantId);
        }

        return url;
    }

    /// <summary>
    /// <paramref name="url" /> with <paramref name="scope" /> in the place of the source, database and tenant it names, and every other
    /// parameter as it was written: for a link kept from a page whose scope is no longer the one on screen.
    /// </summary>
    /// <param name="url">The link.</param>
    /// <param name="scope">The scope to carry.</param>
    /// <param name="sourceParameter">The studio's source parameter (<see cref="DataStudio.Database.Services.Settings.DiagnosticsDescriptor.SourceQueryParameter" />).</param>
    internal static string Replace(string url, StudioScope scope, string sourceParameter)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParameter);

        int queryStart = url.IndexOf('?', StringComparison.Ordinal);
        if (queryStart >= 0)
        {
            int fragmentStart = url.IndexOf('#', queryStart);
            string fragment = fragmentStart < 0 ? string.Empty : url[fragmentStart..];
            string query = fragmentStart < 0 ? url[(queryStart + 1)..] : url[(queryStart + 1)..fragmentStart];
            string kept = string.Join('&', query.Split('&', StringSplitOptions.RemoveEmptyEntries).Where(x => !NamesScope(x)));
            url = url[..queryStart] + (kept.Length == 0 ? string.Empty : "?" + kept) + fragment;
        }

        return Append(url, scope, sourceParameter);

        bool NamesScope(string parameter)
        {
            string name = Uri.UnescapeDataString(parameter.Split('=')[0]);
            return ((string[])[sourceParameter, DatabaseIdParameter, TenantIdParameter]).Contains(name, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// The value a page's <c>[SupplyParameterFromQuery]</c> binds for the same name: Blazor binds the <em>first</em> of a repeated key (.NET 10,
    /// <c>QueryParameterValueSupplier</c>: <c>values[0]</c>), so the shell, which reads the same address, must not see another value (or the
    /// comma-joined list <c>StringValues.ToString()</c> makes) than the page it sits above.
    /// </summary>
    private static string? Single(Dictionary<string, StringValues> parsed, string name) =>
        parsed.TryGetValue(name, out StringValues values) && values.Count > 0 ? NullIfBlank(values[0]) : null;

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
