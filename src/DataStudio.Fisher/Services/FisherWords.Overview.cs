using System.Globalization;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The sentences of the store kit's overview pages the Fisher module says itself: the store card (how a store lays its tenants out), the Tenants page, the Configuration page and the shape check of
/// documents. No sentence names a connection string or a path: a file is named by its file name.
/// </summary>
internal static partial class FisherWords
{
    // ---- The store's names ----

    /// <summary>
    /// The label of <c>StoreOptions.StoreName</c> on the Schema and Configuration pages: not the name the header's picker shows, which the application's registration gave the store, but the one Fisher's own daemon
    /// and tooling know it by.
    /// </summary>
    public const string LibraryStoreName = "Fisher's store name";

    // ---- The store card ----

    /// <summary>What the store card says for the append mode, which Fisher has one of only.</summary>
    public const string AppendModeValue = "Fisher's";

    /// <summary>One database file, no tenants.</summary>
    public const string TenancySingle = "One database, no tenants";

    /// <summary>Tenants are values in the rows of shared tables.</summary>
    public const string TenancyConjoined = "Tenants in one database, in shared tables";

    /// <summary>The tenancy names its files at configuration.</summary>
    public const string TenancySeparate = "A database per tenant, configured";

    /// <summary>The tenants' files are listed in a registry table.</summary>
    public const string TenancyRegistry = "A database per tenant, from a registry table";

    /// <summary>The tenants' files are the files of a folder.</summary>
    public const string TenancyDirectory = "A database per tenant, one file each in a folder";

    /// <summary>The tenants' files come from a tenant source that is not one of Fisher's own.</summary>
    public const string TenancySource = "A database per tenant, from a tenant source of the application's own";

    /// <summary>A tenancy that is not one of Fisher's own, or one that could not be read.</summary>
    public const string TenancyCustom = "A tenancy of the application's own";

    /// <summary>
    /// A database whose named file does not exist yet, as the Stores page and the Overview say it beside the file's name. Fisher creates a file the first time anything opens a connection to it, a read-only
    /// session included, and the studio never opens a file that is not there.
    /// </summary>
    public const string NoFileYet = "No file yet: the application creates it the first time it opens it, to read or to write. The studio never does.";

    /// <summary>The databases of a store could not be listed; the exception's type, never its words.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string DatabasesCouldNotBeListed(string exceptionType) =>
        "The databases of this store could not be listed (" + exceptionType + "): the server log says why (event 9213).";

    // ---- The Tenants page ----

    /// <summary>The tenant's rows are the database's alone.</summary>
    public const string PlacementOwnDatabase = "Own database";

    /// <summary>The database is shared by several tenants, each with its own rows or none.</summary>
    public const string PlacementSharedDatabase = "A database shared with other tenants";

    /// <summary>The database lists this tenant alone, but the studio could not list every tenant of the store, so it cannot say that no other tenant uses it.</summary>
    public const string PlacementTenantsNotAllListed = "A database whose other tenants are not all listed";

    /// <summary>The tenant's rows are in tables every tenant of the database uses.</summary>
    public const string PlacementSharedTables = "Shared tables";

    /// <summary>Why events, streams and the last event are a dash for a tenant of a store whose event store is not kept per tenant.</summary>
    public const string EventsNotPerTenant = "The event store is not kept per tenant.";

    /// <summary>A cell the read did not fill.</summary>
    public const string VolumeNotRead = "not read";

    /// <summary>What a count of a tenant's rows is: a scan, not an estimate.</summary>
    public const string VolumeTenantTitle = "rows of this tenant, counted";

    /// <summary>What a count of a database that is one tenant's is.</summary>
    public const string VolumeDatabaseTitle = "every row of this database, counted";

    /// <summary>No collection of the store holds a tenant's rows.</summary>
    public const string NoCollectionOfTenant = "no collection holds this tenant's rows";

    /// <summary>The event tables are not there.</summary>
    public const string NoEventStorageYet = "no event storage yet";

    /// <summary>The event table holds no event.</summary>
    public const string NoEventYet = "no event yet";

    /// <summary>A database the budget ran out before.</summary>
    public const string NotReadInTime = "not read in time";

    /// <summary>The footer cell, when the budget was spent before it was read.</summary>
    /// <param name="seconds">The budget, in seconds.</param>
    public static string BudgetSpentTitle(int seconds) =>
        "the " + seconds.ToString(CultureInfo.InvariantCulture) + "-second budget for this page was spent before this was read";

    /// <summary>A database whose volumes could not be read.</summary>
    /// <param name="reason">The studio's own sentence for the failure.</param>
    public static string VolumesCouldNotBeRead(string reason) => "could not be read: " + reason;

    /// <summary>The caption for counts that include soft-deleted documents.</summary>
    public const string CaptionSoftDeleted = "includes soft-deleted documents";

    /// <summary>The caption for counts that include archived events.</summary>
    public const string CaptionArchived = "includes archived events";

    /// <summary>The title of the counted tables' footer.</summary>
    public const string SharedRowTitle = "whole-table counts of the collections no tenant owns";

    /// <summary>A volume cell's tooltip when some document tables were past the bound and not counted.</summary>
    /// <param name="count">How many were left out.</param>
    public static string TablesLeftOut(int count) =>
        "counted over the first " + Internal.Sql.FisherTenantVolumeQueries.MaxTables.ToString(CultureInfo.InvariantCulture) + " document tables; " + count.ToString(CultureInfo.InvariantCulture) + " more were not counted";

    /// <summary>A tenant of a database several tenants share: no count of the file is that tenant's.</summary>
    public const string VolumeNotSingledOut = "not singled out: this database is shared with other tenants";

    /// <summary>A tenant of a database whose tenant list is not whole: no count of the file is that tenant's, and the file is not said to be shared.</summary>
    public const string VolumeNotSingledOutNotAllListed = "not singled out: this database's other tenants are not all listed";

    /// <summary>Why the volumes are not shown while the capability is off: they compare tenants, each is a count of a whole table, and they are authorized like a write.</summary>
    /// <param name="option">The option that turns the capability on, spelled as a host sets it.</param>
    /// <param name="why">What is missing.</param>
    public static string VolumesWithheld(string option, string why) =>
        "Counts and last events compare tenants with one another, and each is a count over the whole table, so they are shown with " + option
        + " on, and your account's write policy allowing it for this database (" + why + ").";

    /// <summary>The capability is off.</summary>
    /// <param name="readOnly">Whether the master switch ReadOnly is on.</param>
    public static string VolumesCapabilityOff(bool readOnly) => "the capability is off" + (readOnly ? " while ReadOnly is on" : string.Empty);

    /// <summary>The capability is refused for this database: by the write policy, or by the store policy where the host set no write policy, so both options are named.</summary>
    public const string VolumesWritePolicyRefused =
        VolumesNotYours + "The write policy (" + FisherText.OptionsName + ".WriteAuthorizationPolicy, or " + FisherText.ScopePolicyOptionName + " when no write policy is set) refused BrowseDatabase for "
        + VolumesAsAWhole;

    /// <summary>The store policy refuses this database as a whole, which no capability or write policy changes.</summary>
    public const string VolumesStorePolicyRefused =
        VolumesNotYours + "The store policy (" + FisherText.OptionsName + "." + FisherText.ScopePolicyOptionName + ") refused " + VolumesAsAWhole;

    private const string VolumesNotYours = "Your account may not see this database's counts and last events. ";

    private const string VolumesAsAWhole = "this store and database as a whole, with no tenant selected: counts and last events compare tenants with one another.";

    /// <summary>The audit ring's name for the first read of a database's volumes.</summary>
    public const string VolumesAuditAction = "Read tenant volumes";

    /// <summary>The audit ring's target for it.</summary>
    public const string VolumesAuditTarget = "per-tenant row counts and last events";

    /// <summary>The audit ring's outcome for a read that completed.</summary>
    /// <param name="tenants">How many tenants were read.</param>
    public static string VolumesRead(int tenants) => "Tenant volumes read: " + tenants.ToString(CultureInfo.InvariantCulture) + " tenants.";

    /// <summary>The audit ring's outcome for the footer's read, when no tenant of its database was on the page.</summary>
    public const string VolumesFooterRead = "Whole-table counts of the collections no tenant owns read.";

    /// <summary>The audit ring's outcome for a read that failed.</summary>
    public const string VolumesReadFailed = "Tenant volumes could not be read.";

    // ---- The Configuration page ----

    /// <summary>The databases of the store could not be described.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string DatabasesNotDescribed(string exceptionType) =>
        "The files of this store could not be listed (" + exceptionType + "): Data Studio's Debug log says why.";

    /// <summary>The note on a command timeout.</summary>
    public const string CommandTimeoutNote = "How long Fisher lets one command run, in seconds. Data Studio's own reads run under FisherOptions.QueryTimeout instead.";

    /// <summary>The note on the SQL parameter logging row.</summary>
    public const string LogSqlParametersNote = "When on, Fisher writes the values of a statement's parameters to its log.";

    /// <summary>The note on the pool size row.</summary>
    public const string MaxPoolSizeNote = "The connection ceiling Fisher assumes when it works out how many rebuilds may run at once. It is a store option, not a connection-string setting.";

    /// <summary>A value the options do not report.</summary>
    public const string NotReported = "not reported";

    // ---- The shape check of documents ----

    /// <summary>What a check leaves out: the sample is the collection's first documents by id.</summary>
    public const string ShapeSampleIsTheFirst = "Only the first documents by id were read: a collection larger than the sample is not checked in its middle or at its end.";

    /// <summary>The check could not be made.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string ShapeCheckRefused(string exceptionType) => "Fisher or the reader refused a step (" + exceptionType + ").";
}
