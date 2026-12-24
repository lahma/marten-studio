using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Marten.Tests.Support;

/// <summary>
/// The neutral catalog facts, built from the characters a Postgres catalog spells them with: what a test writes when it is describing a
/// database and not a decoder, so a row reads <c>Kind("r")</c> as it reads in <c>pg_class</c>.
/// </summary>
internal static class CatalogTestFacts
{
    /// <summary>A relation's kind from its <c>relkind</c>.</summary>
    public static DatabaseObjectKind Relkind(string relkind) => CatalogDecoders.RelationKind(relkind);

    /// <summary>A routine's kind from its <c>prokind</c>.</summary>
    public static DatabaseObjectKind Prokind(string prokind) => CatalogDecoders.RoutineKind(prokind);

    /// <summary>A type's kind from its <c>typtype</c>.</summary>
    public static DatabaseObjectKind Typtype(string typtype) => CatalogDecoders.TypeKind(typtype);

    /// <summary>A valid index of an access method over columns, as the catalog read decodes it.</summary>
    public static CatalogIndex IndexOf(string accessMethod, string name, params string?[] columns) =>
        new(name, "create index " + name, false, false, true, false, false, columns, accessMethod) { Use = CatalogDecoders.IndexUse(accessMethod) };

    /// <summary>A constraint, by its <c>contype</c>.</summary>
    public static CatalogConstraint Constraint(string name, string contype, string definition, bool temporal = false) =>
        new(name, CatalogDecoders.ConstraintKind(contype), definition, temporal);

    /// <summary>A view's reference, by the dependency kind character.</summary>
    public static CatalogViewReference Reference(
        string viewSchema,
        string viewName,
        string kind,
        string schema,
        string name,
        bool userCode,
        int depth,
        bool securityDefiner = false) =>
        new(viewSchema, viewName, CatalogDecoders.ReferenceKind(kind), schema, name, userCode, depth, securityDefiner);

    /// <summary>A view's dependency, by the <c>relkind</c> of what it reads.</summary>
    public static CatalogViewDependency Dependency(
        string viewSchema,
        string viewName,
        string schema,
        string name,
        string relkind,
        int depth,
        bool foreignDescendant = false,
        IReadOnlyList<string>? descendantSchemas = null,
        bool throughMaterializedView = false) =>
        new(viewSchema, viewName, schema, name, CatalogDecoders.RelationKind(relkind), depth, foreignDescendant, descendantSchemas, throughMaterializedView);

    /// <summary>A trigger, by its <c>tgtype</c> bits and <c>tgenabled</c> letter.</summary>
    public static CatalogTrigger Trigger(
        string schema,
        string table,
        string name,
        int tgtype,
        string enabled,
        string functionSchema,
        string functionName,
        bool isConstraintTrigger) =>
        new(
            schema,
            table,
            name,
            CatalogDecoders.TriggerTiming(tgtype),
            CatalogDecoders.TriggerEvents(tgtype),
            CatalogDecoders.TriggerForEachRow(tgtype),
            CatalogDecoders.TriggerState(enabled),
            functionSchema,
            functionName,
            isConstraintTrigger);

    /// <summary>A foreign key with the <c>confdeltype</c> / <c>confupdtype</c> codes a catalog spells its actions with.</summary>
    public static CatalogForeignKey ForeignKey(
        string schema,
        string table,
        IReadOnlyList<string> columns,
        string linkedSchema,
        string linkedTable,
        IReadOnlyList<string> linkedColumns,
        string name,
        bool validated,
        string onDelete,
        string onUpdate) =>
        new(
            schema,
            table,
            columns,
            linkedSchema,
            linkedTable,
            linkedColumns,
            name,
            validated,
            CatalogDecoders.ForeignKeyAction(onDelete),
            CatalogDecoders.ForeignKeyAction(onUpdate));
}
