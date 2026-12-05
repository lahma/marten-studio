namespace DataStudio.Database.Services.Settings;

/// <summary>
/// What the database kit and the engines under it read from a host's options, behind one interface - so that no shared type names an
/// options type, and so that each module answers it from its own.
/// </summary>
/// <remarks>
/// <b>Live, never a copy,</b> as every member of a settings object is: an implementation reads its options object on every access. It
/// never connects, never resolves a source and never throws for a value the host set - options validation has already refused an invalid
/// configuration - and it is a singleton: nothing on it is about a visitor.
/// </remarks>
internal interface IDatabaseCoreSettings
{
    /// <summary>The public options type's name, as a host's registration spells it.</summary>
    string OptionsTypeName { get; }

    /// <summary>
    /// Every sentence the shared studio says in this module's own words (<see cref="DatabaseText" />). This member has no default
    /// implementation, so a module's settings must say, and no shared code falls back to one module's words when it is given none:
    /// every service reads the registered settings' words.
    /// </summary>
    DatabaseText Text { get; }

    /// <summary>The statement timeout every studio statement runs under.</summary>
    TimeSpan QueryTimeout { get; }

    /// <summary>The schemas the database browser may show beyond a source's own: exact names, or <c>"*"</c> (D27).</summary>
    IReadOnlyList<string> BrowsableSchemas { get; }

    /// <summary>
    /// The host's document-type filter, or <see langword="null" /> when every type is visible - which is always the
    /// answer of a studio that has no document types. Every rule that exists only to protect a hidden type is off
    /// while this is <see langword="null" />, which under D27 is correct when no hidden type can exist.
    /// </summary>
    Func<Type, bool>? IsDocumentTypeVisible { get; }

    /// <summary>
    /// The source picker's label for this configuration, or <see langword="null" /> for the descriptor's own
    /// (<see cref="DiagnosticsDescriptor.SourceLabel" />).
    /// </summary>
    string? SourceLabel => null;

    /// <summary>
    /// The home page of the module that owns the databases, below the mount, with no leading slash - the page a
    /// link to "the Overview" ends on. This member has no default: each module says its own.
    /// </summary>
    string DatabaseHomeRoute { get; }

    /// <summary>
    /// The SQL the JSON viewer's copy menu offers on this module's pages (<see cref="JsonCopyDialect" />). This member has no default: each module says
    /// the syntax of the database it reads, so a page never offers another database's expressions.
    /// </summary>
    JsonCopyDialect JsonCopyDialect { get; }

    /// <summary>
    /// <paramref name="member" /> spelled the way a host's registration spells it: <c>ModuleOptions.ReadOnly</c>,
    /// <c>ModuleOptions.Capabilities.RunSql</c>.
    /// </summary>
    /// <param name="member">The member path below the options type, such as <c>ReadOnly</c> or <c>Capabilities.RunSql</c>.</param>
    string OptionName(string member) => OptionsTypeName + "." + member;
}
