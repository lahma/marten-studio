namespace DataStudio.Fisher.Services;

/// <summary>The sentences of the write gate's rule W-T: which file a write reaches (<see cref="FisherWriteGate" />).</summary>
internal static partial class FisherWords
{
    /// <summary>A file that is not the default tenant's, written to with no tenant selected: Fisher would write the default tenant's file instead.</summary>
    /// <param name="database">The file's identity, escaped and bounded.</param>
    /// <param name="file">The file's name, without its directory.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string WriteNeedsTheTenantOfThisFile(string database, string file, string storeKey) =>
        "Nothing was written: database '" + database + "' of Fisher store '" + storeKey + "' (file '" + file + "') is not the default tenant's file, and Fisher writes the file of the tenant it is given - the default tenant's when none is selected. Select the tenant whose file this is.";

    /// <summary>A tenant the file does not hold: Fisher would write that tenant's own file instead.</summary>
    /// <param name="tenant">The tenant, escaped and bounded.</param>
    /// <param name="file">The file's name, without its directory.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string WriteTenantIsNotInThisFile(string tenant, string file, string storeKey) =>
        "Nothing was written: tenant '" + tenant + "' is not a tenant of file '" + file + "' in Fisher store '" + storeKey + "', and Fisher writes the file of the tenant it is given.";

    /// <summary>Two files that hold the same tenant but for its case: Fisher resolves tenants without regard to case, and the studio cannot tell which file a write would reach.</summary>
    /// <param name="tenant">The tenant, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string WriteTenantIsAmbiguous(string tenant, string storeKey) =>
        "Nothing was written: tenant '" + tenant + "' of Fisher store '" + storeKey + "' is held by more than one file under ids that differ only in case, Fisher resolves tenants without regard to case, and Data Studio cannot tell which file a write would reach.";

    /// <summary>A store whose tenancy is the application's own: the studio cannot tell which file a write reaches.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string WriteTenancyIsNotKnown(string storeKey) =>
        "Nothing was written: Fisher store '" + storeKey + "' places its tenants with a tenancy of the application's own, and Data Studio cannot tell which file a write would reach.";
}
