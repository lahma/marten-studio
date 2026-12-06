using System.Reflection;

using Fisher;
using Fisher.Storage;

using JasperFx.MultiTenancy;

using DataStudio.Fisher.Internal.Sql;

namespace DataStudio.Fisher.Services.Documents;

/// <summary>One document row as a write reads it: the raw columns Fisher's version and the studio's preview are made of.</summary>
/// <param name="Id">The id's text as stored.</param>
/// <param name="TenantId">The tenant, where the table is conjoined.</param>
/// <param name="Json">The <c>data</c> column's raw text.</param>
/// <param name="DocType">The hierarchy's type alias, where the table is a hierarchy.</param>
/// <param name="DotnetType">The assembly-qualified type the row was written as.</param>
/// <param name="IsDeleted">Whether the row is soft-deleted.</param>
/// <param name="GuidVersion">The <c>guid_version</c> column's raw text.</param>
/// <param name="Revision">The <c>revision</c> column.</param>
/// <param name="LastModified">The <c>last_modified</c> column's raw text, which Fisher's content version is made of.</param>
/// <param name="DeletedAt">The <c>deleted_at</c> column's raw text.</param>
internal sealed record FisherWriteRow(
    string Id,
    string? TenantId,
    string Json,
    string? DocType,
    string? DotnetType,
    bool IsDeleted,
    string? GuidVersion,
    long? Revision,
    string? LastModified,
    string? DeletedAt)
{
    /// <summary>Maps a row of <c>FisherDocumentQueries.BuildOne</c>.</summary>
    /// <param name="record">The row.</param>
    public static FisherWriteRow Read(FisherRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new FisherWriteRow(
            record.Text("id") ?? string.Empty,
            record.Text("tenant_id"),
            record.Text("data") ?? string.Empty,
            record.Text("doc_type"),
            record.Text("dotnet_type"),
            record.Flag("is_deleted") == true,
            record.Text("guid_version"),
            record.Long("revision"),
            record.Text("last_modified"),
            record.Text("deleted_at"));
    }
}

/// <summary>
/// What a write needs to know of one document collection: its mapping's public facts, how an id typed in a URL becomes the id the table holds, and which type a row is.
/// </summary>
/// <remarks>
/// Found by alias among <c>Options.Schema.AllMappings()</c>, which is pure: never <c>MappingFor</c>, which registers a type (D54). A hierarchy's sub-classes are not public, so a row's own type is
/// found from its <c>dotnet_type</c> among the assemblies the application has already loaded - nothing is loaded for a name a row holds - and only if it is a concrete type that is assignable to the
/// collection's.
/// </remarks>
internal sealed class FisherWriteTarget
{
    private static readonly Type[] IdTypes = [typeof(Guid), typeof(string), typeof(int), typeof(long)];

    private readonly Type? idKind;

    private FisherWriteTarget(DocumentMapping mapping)
    {
        Mapping = mapping;
        Alias = mapping.Alias;
        RootType = mapping.DocumentType;
        Kind = FisherVersionToken.KindOf(mapping.UseOptimisticConcurrency, mapping.UseNumericRevisions);
        SoftDeleted = mapping.DeleteStyle == JasperFx.DeleteStyle.SoftDelete;
        Conjoined = mapping.TenancyStyle == TenancyStyle.Conjoined;
        idKind = Unwrap(mapping.IdType);
    }

    /// <summary>The mapping.</summary>
    public DocumentMapping Mapping { get; }

    /// <summary>The collection's alias.</summary>
    public string Alias { get; }

    /// <summary>The mapped type: the root of a hierarchy.</summary>
    public Type RootType { get; }

    /// <summary>Where the collection keeps a document's version.</summary>
    public FisherVersionKind Kind { get; }

    /// <summary>Whether a delete keeps the row.</summary>
    public bool SoftDeleted { get; }

    /// <summary>Whether the collection keeps a document of each id for each tenant.</summary>
    public bool Conjoined { get; }

    /// <summary>The column a version of this collection is kept in, or <c>last_modified</c> for a content version.</summary>
    public string VersionColumn => Kind switch
    {
        FisherVersionKind.GuidColumn => "guid_version",
        FisherVersionKind.Revision => "revision",
        _ => "last_modified",
    };

    /// <summary>The collection of an alias, or <see langword="null" /> when the store has none.</summary>
    /// <param name="store">The store; only its options are read.</param>
    /// <param name="alias">The alias.</param>
    public static FisherWriteTarget? Find(IDocumentStore store, string alias)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(alias);

        DocumentMapping? mapping = store.Options.Schema.AllMappings().FirstOrDefault(x => string.Equals(x.Alias, alias, StringComparison.OrdinalIgnoreCase));

        return mapping is null ? null : new FisherWriteTarget(mapping);
    }

    /// <summary>An id typed in a URL as the value the id column holds, or <see langword="null" /> when it is not one the collection can have.</summary>
    /// <param name="text">The id's text.</param>
    public object? TypedId(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (idKind == typeof(Guid))
        {
            return Guid.TryParse(text, out Guid guid) ? guid : null;
        }

        if (idKind == typeof(int) || idKind == typeof(long))
        {
            return long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long whole) ? whole : null;
        }

        return idKind == typeof(string) && text.Length > 0 ? text : null;
    }

    /// <summary>The CLR type a row is: the mapped type, or the hierarchy's sub-class the row names.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The type, or <see langword="null" /> with the sentence that says why not.</returns>
    public (Type? Type, string? Refusal) RuntimeType(FisherWriteRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        bool root = string.IsNullOrEmpty(row.DocType) || string.Equals(row.DocType, Alias, StringComparison.OrdinalIgnoreCase);

        if (root)
        {
            return Concrete(RootType)
                ? (RootType, null)
                : (null, FisherWords.WriteRowTypeUnknown(RootType.Name, StudioLogText(row.DocType ?? Alias)));
        }

        Type? found = Loaded(row.DotnetType);

        return found is not null
            ? (found, null)
            : (null, FisherWords.WriteRowTypeUnknown(RootType.Name, StudioLogText(row.DocType!)));
    }

    private static string StudioLogText(string value) => DataStudio.Database.Services.StudioLogValue.Cap(value) ?? string.Empty;

    private static bool Concrete(Type type) => !type.IsAbstract && !type.IsInterface;

    /// <summary>The type a row's <c>dotnet_type</c> names, found only among the assemblies already loaded.</summary>
    private Type? Loaded(string? assemblyQualifiedName)
    {
        if (string.IsNullOrWhiteSpace(assemblyQualifiedName) || assemblyQualifiedName.Contains('[', StringComparison.Ordinal))
        {
            return null;
        }

        int comma = assemblyQualifiedName.IndexOf(',', StringComparison.Ordinal);
        string typeName = (comma < 0 ? assemblyQualifiedName : assemblyQualifiedName[..comma]).Trim();
        string? assemblyName = comma < 0 ? null : assemblyQualifiedName[(comma + 1)..].Split(',')[0].Trim();

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assemblyName is not null && !string.Equals(assembly.GetName().Name, assemblyName, StringComparison.Ordinal))
            {
                continue;
            }

            Type? type = assembly.GetType(typeName, throwOnError: false);

            if (type is not null && Concrete(type) && RootType.IsAssignableFrom(type))
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>The primitive an id type is stored as: itself, or the one member of a strong-typed wrapper.</summary>
    private static Type? Unwrap(Type idType)
    {
        if (IdTypes.Contains(idType))
        {
            return idType;
        }

        Type[] members =
        [
            .. idType.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(static x => x.PropertyType),
            .. idType.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(static x => x.FieldType),
        ];

        return members.Length == 1 && IdTypes.Contains(members[0]) ? members[0] : null;
    }
}
