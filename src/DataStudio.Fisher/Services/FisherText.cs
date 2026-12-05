using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's words: every sentence the shared studio says in the module's own (<see cref="DatabaseText" />). The pages the module brings are the SQLite module's, so the words
/// are SQLite's, spelled with this module's options type and the name of its store policy, which is what a host reads to set an option, and with the store's name: Fisher's objects have
/// owners, and its configuration declares its tables (<see cref="SqliteStoreFacts" />).
/// </summary>
/// <remarks>
/// The actor of a sentence is Data Studio, never a module, and no sentence names another module's product or driver (<c>ProductNamesTests</c>, <c>FisherWordsTests</c>).
/// </remarks>
internal static class FisherText
{
    /// <summary>The options type's name, as a host's registration spells it.</summary>
    public const string OptionsName = "FisherOptions";

    /// <summary>The name of the option that holds the policy which decides which store a visitor may reach.</summary>
    public const string ScopePolicyOptionName = "StoreAuthorizationPolicy";

    /// <summary>The Fisher module's words: the one instance.</summary>
    public static DatabaseText Instance { get; } = SqliteText.Create(
        OptionsName,
        ScopePolicyOptionName,
        new SqliteStoreFacts("Fisher", HasObjectOwners: true, ConfigurationDeclaresTables: true));
}

/// <summary>
/// The sentences the Fisher module itself says to a host or a visitor - a store that is not there, a file that has not been created, a tenant registry the studio could not read - as one
/// place for them to be read, pinned and reworded (<c>FisherWordsTests</c>), beside <see cref="FisherText" />, which holds the words the shared studio says in this module's name.
/// No sentence names another module's product or driver, and none carries a connection string: a file is named by its path's file name, never by its path.
/// </summary>
internal static partial class FisherWords
{
    /// <summary>A store that could not be built, or whose databases could not be listed, said of a sweep with no visitor.</summary>
    /// <param name="key">The store's key.</param>
    public static string StoreNotReached(string key) =>
        "Fisher store '" + key + "' could not be built, or its databases listed; the server log says why (event 9210 or 9213).";

    /// <summary>A store key the registry does not hold.</summary>
    /// <param name="key">The key, already bounded by the caller where a visitor chose it.</param>
    public static string NoStoreRegistered(string key) => "No Fisher store is registered under '" + key + "'.";

    /// <summary>A store that would not build; the exception's type, never its words, which may be the host's own.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string StoreCouldNotBeBuilt(string exceptionType) =>
        "the store could not be built (" + exceptionType + "): the application's own log and its Fisher configuration say why.";

    /// <summary>A database whose file is not there, which the studio shows and never opens.</summary>
    /// <param name="database">The database's name, escaped and bounded.</param>
    /// <param name="file">The file's name, without its directory.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string DatabaseNotCreated(string database, string file, string storeKey) =>
        "The database '" + database + "' of store '" + storeKey + "' has not been created: its file '" + file + "' does not exist yet, and Data Studio never creates one.";

    /// <summary>A scope that names a tenant the database does not hold.</summary>
    /// <param name="tenant">The tenant, escaped and bounded.</param>
    /// <param name="database">The database's name, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string NotATenant(string tenant, string database, string storeKey) =>
        "'" + tenant + "' is not a tenant of database '" + database + "' in Fisher store '" + storeKey + "'.";

    /// <summary>A scope that names a database the store does not hold.</summary>
    /// <param name="database">The database's name, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string NoDatabase(string database, string storeKey) =>
        "Fisher store '" + storeKey + "' has no database with the identity '" + database + "'.";

    /// <summary>The tenant registry's file is not there, so no tenant of it is listed.</summary>
    /// <param name="file">The registry file's name, without its directory.</param>
    public static string RegistryNotCreated(string file) =>
        "The tenant registry has not been created: its file '" + file + "' or its tenants table does not exist yet, and Data Studio never creates one.";

    /// <summary>The tenant registry was handed to Fisher as a data source, so there is no connection string for the studio to read it with.</summary>
    public static string RegistryNotReadable =>
        "The tenant registry is not readable by Data Studio: the application gave it to Fisher as a data source and not as a connection string, so its tenants are not listed.";

    /// <summary>The tenant registry could not be read this time.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string RegistryReadFailed(string exceptionType) =>
        "The tenant registry could not be read (" + exceptionType + "), so its tenants are not listed.";

    /// <summary>The tenants of a database found in its tenant columns are only some of them: the database has more tenanted tables than the studio reads.</summary>
    /// <param name="tables">How many tables are read.</param>
    public static string TenantListIncomplete(int tables) =>
        "Only the tenants in the first " + tables.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + " tables that carry a tenant are listed, so the list may be incomplete: type the tenant to use one that is not in it.";

    /// <summary>A listing of a store's databases cut at the studio's bound.</summary>
    /// <param name="count">How many databases are listed.</param>
    public static string DatabasesListingCapped(int count) =>
        "Only the first " + count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " databases of the store are listed.";

    /// <summary>
    /// A stream read asked for no tenant where the streams are keyed by tenant. A programmer's refusal, never a visitor's sentence: a service asks which tenant first
    /// (<c>FisherStreamQueries.BuildTenantsOfStream</c>) and passes the one it was told.
    /// </summary>
    public static string StreamNeedsOneTenant => "A stream of a conjoined store is read for one tenant: two tenants may use one stream id.";

    /// <summary>
    /// A one-document read asked for no tenant where the table is keyed by tenant. A programmer's refusal, never a visitor's sentence: the caller passes the tenant of the row it was told,
    /// because the same id is one document of each tenant.
    /// </summary>
    public static string DocumentNeedsOneTenant => "A document of a conjoined store is read for one tenant: two tenants may use one document id.";

    /// <summary>
    /// What a table with Fisher's own prefix is called when no registered store declares it any more: the configuration that made it is gone, and the table is not the application's.
    /// </summary>
    public const string LeftOverByRemovedType = "left over by a removed Fisher type";

    /// <summary>What a table of another registered Fisher store, found in a file, is refused with: it is that store's, and its rows are read where that store's own scope applies.</summary>
    public const string OtherStoreTable = "It is another Fisher store's table in this file: Data Studio shows its rows when you browse that store, never from here.";

    /// <summary>The reason a store gives when it will not say why it could not be built.</summary>
    public const string UnknownReason = "unknown reason";

    /// <summary>The module's declarations are asked about something that is not a Fisher store.</summary>
    public const string NotAFisherSource = "Data Studio's Fisher module declares the objects of a Fisher store only.";

    /// <summary>What every sentence about a classification that could not be made adds: the studio shows nothing rather than a guess.</summary>
    public const string NoClassificationConsequence = "The studio cannot tell its tables from anybody else's, so it shows no classification until it can.";

    /// <summary>A store's configuration that could not be read, named: the visitor's own store, or another that its store policy admits. The exception's type, never its words.</summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string DeclarationsUnreadable(string storeKey, string exceptionType) =>
        "The configuration of Fisher store '" + storeKey + "' could not be read (" + exceptionType + "). " + NoClassificationConsequence;

    /// <summary>Another store's configuration that could not be read, unnamed: its key is not everybody's to learn.</summary>
    public static string OtherDeclarationsUnreadable =>
        "The configuration of a registered Fisher store could not be read. " + NoClassificationConsequence;

    /// <summary>Another store that would not build, unnamed: its key is not everybody's to learn.</summary>
    public static string OtherStoreNotBuilt =>
        "A registered Fisher store could not be built. " + NoClassificationConsequence;

    /// <summary>Another store that would not build, named, and why in the registry's own words.</summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="reason">The registry's sentence.</param>
    public static string OtherStoreNotBuiltNamed(string storeKey, string reason) =>
        "Fisher store '" + storeKey + "': " + reason + " " + NoClassificationConsequence;

    /// <summary>The store's tenant source is the application's own, which Data Studio does not ask to list its tenants.</summary>
    public static string SourceNotListed =>
        "The store's tenants come from a source of the application's own, which Data Studio does not ask to list: only the default tenant is shown.";

    // ---- The Schema page (this file against this host's Fisher options) ----

    /// <summary>The audit entry's name for an apply.</summary>
    public static string ApplySchemaAction => "Apply schema changes";

    /// <summary>What the Schema page says to a visitor the store policy refused.</summary>
    public static string SchemaNotAuthorized =>
        "Your account may not see this database's schema. The source policy (FisherOptions.StoreAuthorizationPolicy) refused it, and the schema of a database belongs to no tenant.";

    /// <summary>What the Schema page says it compares.</summary>
    public static string SchemaLead =>
        "This file against this application's Fisher options: what the options declare for the store (its event store, its document types and its projections' tables) and what the file holds. "
        + "Checking reads the file's catalog on Data Studio's own read-only connection and changes nothing; a file that does not exist is not created.";

    /// <summary>The note above the check's button.</summary>
    public static string SchemaCheckNote =>
        "Nothing on this page runs until you press a button. Check schema compares the file with the options; Preview migration renders the SQL Fisher's own migration would run, without running it.";

    /// <summary>A file the check was asked about that does not exist.</summary>
    /// <param name="file">The file's name, without its directory.</param>
    public static string SchemaNotCreated(string file) =>
        "The file '" + file + "' does not exist yet: nothing was opened, and Data Studio never creates one. Fisher creates it when the application first writes to it or applies its schema.";

    /// <summary>The file matches.</summary>
    public static string SchemaMatches => "Every object the options declare is in the file as declared.";

    /// <summary>The file differs.</summary>
    /// <param name="count">How many declared objects differ.</param>
    public static string SchemaDiffers(int count) =>
        count + " of the objects the options declare " + (count == 1 ? "is" : "are") + " missing from the file or differ" + (count == 1 ? "s" : string.Empty) + " from it.";

    /// <summary>One difference: the declared object is not in the file.</summary>
    public static string SchemaObjectMissing => "missing from the file";

    /// <summary>One difference: the file has the object, not as declared.</summary>
    public static string SchemaObjectDiffers => "differs from the file";

    /// <summary>One difference: Fisher's migration will not change the object under the mode Data Studio applies with.</summary>
    public static string SchemaObjectInvalid => "differs, and Fisher's migration will refuse to change it";

    /// <summary>One difference: the table exists and differs in a way Weasel's SQLite migrator mends by rebuilding it in place.</summary>
    public static string SchemaObjectRebuilt => "differs, and Fisher's migration will rebuild it in place (create it again and copy its rows across)";

    /// <summary>The check could not complete.</summary>
    /// <param name="reason">Why, already bounded.</param>
    public static string SchemaCheckFailed(string reason) => "The schema could not be checked: " + reason;

    /// <summary>The check ran out of its budget.</summary>
    /// <param name="seconds">The budget in seconds.</param>
    public static string SchemaCheckStopped(string seconds) =>
        "The check was stopped after " + seconds + " seconds (FisherOptions.QueryTimeout); the file was not changed.";

    /// <summary>Nothing could be previewed for a file that does not exist.</summary>
    public static string SchemaPreviewNotCreated =>
        "There is no file to compare, so there is nothing to preview: Data Studio never creates one.";

    /// <summary>The note over a rendered preview.</summary>
    public static string SchemaPreviewNote =>
        "None of it has been run: producing this reads the file's catalog and writes to a string.";

    /// <summary>What an apply is, said plainly.</summary>
    public static string SchemaApplyNote =>
        "Applying runs Fisher's own migration for this one file, with AutoCreate.CreateOrUpdate, the mode the preview was rendered in. It never uses AutoCreate.All. The SQL above is what the migration plans for the file as it is now: "
        + "Fisher works the migration out again on its own connection when you apply, and that connection also sets the file's own settings, so a journal mode of WAL may be written to a file that was not using it.";

    /// <summary>What an apply can do to a file, said plainly (never that it is safe).</summary>
    public static string SchemaApplyCaution =>
        "The migration rewrites the file. Fisher's migration for SQLite can rebuild a table - create it again, copy its rows across and replace the old one, with foreign keys switched off meanwhile - "
        + "and it can drop a column or an index the options do not declare. Read the SQL above: a rebuild is wrapped in a transaction with a foreign-key check that the preview does not list statement by statement. Take a copy of the file first if you cannot afford to lose it.";

    /// <summary>What an apply on a file of a runtime tenant also does.</summary>
    /// <param name="tenant">The tenant's id, escaped and bounded.</param>
    public static string SchemaDynamicTenantNote(string tenant) =>
        "This file belongs to the runtime tenant '" + tenant + "'. Applying asks Fisher for that tenant's database, and Fisher keeps the tenant registered in the running process afterwards.";

    /// <summary>The apply is not offered for a file that has no name on disk.</summary>
    public static string SchemaNoFileToApply =>
        "This database has no file on disk (it is a memory database), so there is no file for Fisher's migration to change here.";

    /// <summary>A runtime tenant whose file its source does not report as existing.</summary>
    /// <param name="tenant">The tenant's id, escaped and bounded.</param>
    public static string SchemaTenantNotExisting(string tenant) =>
        "The tenant source does not report a file for the tenant '" + tenant + "', so Data Studio will not ask Fisher for its database: that would register it.";

    /// <summary>Data Studio could not find the Fisher database behind the file.</summary>
    /// <param name="file">The file's name, without its directory.</param>
    public static string SchemaNoFisherDatabase(string file) =>
        "The store has no database for the file '" + file + "' that Data Studio can ask Fisher to change.";

    /// <summary>The typed confirmation did not match.</summary>
    public static string SchemaConfirmationMismatch => "The typed confirmation did not match the file, the store and the database it was asked for.";

    /// <summary>
    /// What the visitor types to confirm an apply: the file's name and the store and database it belongs to, so that a confirmation read for one file cannot apply another's, whatever the two are called.
    /// </summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="database">The database's identity.</param>
    /// <param name="file">The file's name, without its directory.</param>
    public static string SchemaConfirmationPhrase(string storeKey, string database, string file) => file + " in " + storeKey + "/" + database;

    /// <summary>A runtime tenant of the file is suspended: Fisher will not give out its database.</summary>
    /// <param name="tenant">The tenant's id, escaped and bounded.</param>
    public static string SchemaTenantSuspended(string tenant) =>
        "The tenant '" + tenant + "' of this file is suspended, so Fisher will not give out its database and nothing was changed. Resume the tenant in the application first.";

    /// <summary>Fisher could not give out the database for the file.</summary>
    /// <param name="exceptionType">The exception's type name; its words are never shown.</param>
    public static string SchemaLookupFailed(string exceptionType) =>
        "Fisher could not give out the database for this file (" + exceptionType + "), so nothing was changed.";

    /// <summary>Fisher's tenancy holds another file for the tenant than the one that was confirmed.</summary>
    /// <param name="file">The file the visitor confirmed, without its directory.</param>
    public static string SchemaFisherOtherFile(string file) =>
        "Fisher's tenancy names another file for this tenant than '" + file + "' (it keeps the databases it has already resolved), so nothing was changed. Restart the application or refresh its tenants, then check again.";

    /// <summary>The apply found nothing to change.</summary>
    /// <param name="file">The file's name, without its directory.</param>
    public static string SchemaNothingToApply(string file) => "'" + file + "' already matches the options: there was nothing to apply, and Fisher was not asked to change it.";

    /// <summary>The apply succeeded.</summary>
    /// <param name="file">The file's name, without its directory.</param>
    /// <param name="difference">What Fisher's migration reported.</param>
    public static string SchemaApplied(string file, string difference) => "Applied to '" + file + "'. Fisher reported " + difference + ".";

    /// <summary>The apply failed.</summary>
    /// <param name="reason">Why, already bounded.</param>
    public static string SchemaApplyFailed(string reason) =>
        "The migration failed: " + reason + " Part of it may have been applied; check the schema again.";

    /// <summary>The audit entry's message for a failed apply: the kind of failure, never its words.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string SchemaApplyFailedAudit(string exceptionType) => "Failed (" + exceptionType + ").";

    /// <summary>The audit entry's message for an apply that was cancelled half way.</summary>
    public static string SchemaApplyCancelledAudit =>
        "Cancelled while applying; the migration runs as separate statements, so part of it may have been applied.";
}
