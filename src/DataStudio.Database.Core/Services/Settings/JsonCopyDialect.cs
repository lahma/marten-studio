namespace DataStudio.Database.Services.Settings;

/// <summary>
/// The SQL a database module's pages offer to copy from a JSON value: the family of expressions its own database speaks, which is the one thing the JSON
/// viewer's copy menu cannot know from the value.
/// </summary>
/// <remarks>
/// Answered by each module through <see cref="IDatabaseCoreSettings.JsonCopyDialect">its settings</see> and handed to every JSON view the kit and the modules draw. The members
/// name the syntax, never a database, because the core and the kit name none: the shell's viewer maps each onto its own switch.
/// </remarks>
internal enum JsonCopyDialect
{
    /// <summary>No database expression: "Copy value" and "Copy JSONPath" alone.</summary>
    None = 0,

    /// <summary>The arrow operators of jsonb: <c>-&gt;</c> and <c>-&gt;&gt;</c> chains, <c>#&gt;&gt;</c> over a path array, and the <c>@&gt;</c> containment filter.</summary>
    ArrowOperators = 1,

    /// <summary>The extract function and arrow of a JSON path string: <c>json_extract(column, '$.path')</c> and <c>column -&gt;&gt; '$.path'</c>.</summary>
    ExtractFunctions = 2,
}
