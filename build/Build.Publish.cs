using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Xml.Linq;

using DataStudio.Ci;
using static DataStudio.Ci.VersionSwitches;

using Fallout.Common;
using Fallout.Common.CI.GitHubActions;
using Fallout.Common.IO;
using Fallout.Common.Tooling;
using Fallout.Common.Tools.DotNet;
using Fallout.Common.Utilities.Collections;
using Fallout.Common.Utilities.Net;

using Serilog;

using static Fallout.Common.Tools.DotNet.DotNetTasks;

/// <summary>
/// The NuGet distribution channel (D17): <c>Pack</c> builds the sixteen packages - DataStudio.Database.Core, the database-neutral core under the
/// database modules (no ASP.NET Core, no driver); DataStudio.Postgres.Diagnostics, the engine, which depends on exactly the core packed beside it; DataStudio, the shell (v2 step 3); DataStudio.Database, the database kit (the pages and services every database module shares), which depends on exactly the shell and the core packed beside it; DataStudio.Postgres, a Razor Class Library which depends on exactly the engine, the shell and the kit packed beside it; DataStudio.Marten,
/// which depends on exactly the DataStudio.Postgres packed beside it; DataStudio.Sqlite, the SQLite module, which depends on exactly the shell, the core and the kit packed beside it; DataStudio.Fisher, the Fisher module, which depends on exactly the shell, the core, the kit, the SQLite module and the store kit packed beside it; DataStudio.Firebird, the Firebird module, which depends on exactly the shell, the core and the kit packed beside it; and, since K8, DataStudio.Kafka.Core (the Kafka engine, which references no Kafka client), DataStudio.Kafka.Confluent (the Confluent.Kafka driver, exactly the DataStudio.Kafka.Core
/// packed beside it), DataStudio.Kafka.Dekaf (the Dekaf driver, exactly the DataStudio.Kafka.Core packed beside it), DataStudio.Kafka
/// (which depends on exactly the DataStudio and DataStudio.Kafka.Core packed beside it) and DataStudio.Kafka.Wolverine (exactly the
/// DataStudio.Kafka.Core) and DataStudio.Wolverine (the Wolverine module, which depends on exactly the shell packed beside it and takes WolverineFx at its range) - and <c>Publish</c> pushes all sixteen to nuget.org with one short-lived API key minted from the
/// workflow's GitHub OIDC token (trusted publishing - no stored NuGet API key anywhere).
/// </summary>
/// <remarks>
/// nuget.org is the <em>only</em> distribution channel. Each package is a Razor Class Library consumed
/// through a <c>PackageReference</c>; there are no binaries to run, nothing to download and unpack, and
/// therefore no assets on the GitHub Release either - <c>ICreateGitHubRelease.AssetFiles</c> in
/// <c>Build.cs</c> is deliberately empty and the release carries only the changelog notes. There is no
/// feed for untagged builds: every tagged version is published from <c>publish.yml</c> by trusted publishing, which
/// is why <c>Publish</c> is a single-source target gated on <see cref="Build.IsTaggedBuild"/> rather than
/// a two-way switch between a release feed and a development one. A prerelease of the family (a hyphen in the CHANGELOG's version, such as
/// <c>2.0.0-beta.1</c>) is all sixteen packages at that version, pushed to the same feed by the same tag.
/// </remarks>
partial class Build
{
    const string NuGetSource = "https://api.nuget.org/v3/index.json";

    /// <summary>The OIDC audience nuget.org expects. Not <c>nuget</c>, whatever the design doc says.</summary>
    const string NuGetAudience = "https://www.nuget.org";

    const string NuGetTokenServiceUrl = "https://www.nuget.org/api/v2/token";

    /// <summary>
    /// Any non-empty User-Agent will do, but there must be one - see
    /// <see cref="GetTrustedPublishingApiKey"/>.
    /// </summary>
    const string NuGetUserAgent = "marten-studio-build/1.0";

    /// <summary>The workflow file the nuget.org trusted publishing policy is scoped to.</summary>
    /// <remarks>
    /// Only used in the error message, but it is the field people get wrong, so it is worth naming
    /// the actual value rather than describing it.
    /// </remarks>
    const string PublishWorkflowFile = "publish.yml";

    [Parameter("nuget.org profile name of the account that owns the trusted publishing policy " +
               "(env: NUGET_USER). Public information, not a secret.")]
    readonly string NuGetUser;

    AbsolutePath PackagesDirectory => ArtifactsDirectory / "packages";

    const string DatabaseCorePackageId = "DataStudio.Database.Core";
    const string DiagnosticsPackageId = "DataStudio.Postgres.Diagnostics";
    const string ShellPackageId = "DataStudio";
    const string DatabaseKitPackageId = "DataStudio.Database";
    const string PostgresPackageId = "DataStudio.Postgres";
    const string StoreKitPackageId = "DataStudio.JasperFx";
    const string MartenPackageId = "DataStudio.Marten";
    const string SqlitePackageId = "DataStudio.Sqlite";
    const string FisherPackageId = "DataStudio.Fisher";
    const string FirebirdPackageId = "DataStudio.Firebird";
    const string KafkaCorePackageId = "DataStudio.Kafka.Core";
    const string KafkaConfluentPackageId = "DataStudio.Kafka.Confluent";
    const string KafkaDekafPackageId = "DataStudio.Kafka.Dekaf";
    const string KafkaPackageId = "DataStudio.Kafka";
    const string KafkaWolverinePackageId = "DataStudio.Kafka.Wolverine";
    const string WolverinePackageId = "DataStudio.Wolverine";

    AbsolutePath DatabaseCoreProject => SourceDirectory / "DataStudio.Database.Core" / "DataStudio.Database.Core.csproj";
    AbsolutePath ShellProject => SourceDirectory / "DataStudio" / "DataStudio.csproj";
    AbsolutePath DatabaseKitProject => SourceDirectory / "DataStudio.Database" / "DataStudio.Database.csproj";
    AbsolutePath StoreKitProject => SourceDirectory / "DataStudio.JasperFx" / "DataStudio.JasperFx.csproj";
    AbsolutePath SqliteProject => SourceDirectory / "DataStudio.Sqlite" / "DataStudio.Sqlite.csproj";
    /// <summary><c>DataStudioFisherFloor</c> from <c>Directory.Packages.props</c>: the Fisher version the module depends on from, and the one it is built against unless <c>DataStudioFisherVersion</c> says another.</summary>
    string FisherFloor => ReadPackagesProperty(XDocument.Load(PackagesPropsFile), "DataStudioFisherFloor");

    AbsolutePath FisherProject => SourceDirectory / "DataStudio.Fisher" / "DataStudio.Fisher.csproj";
    AbsolutePath FirebirdProject => SourceDirectory / "DataStudio.Firebird" / "DataStudio.Firebird.csproj";
    AbsolutePath KafkaCoreProject => SourceDirectory / "DataStudio.Kafka.Core" / "DataStudio.Kafka.Core.csproj";
    AbsolutePath KafkaConfluentProject => SourceDirectory / "DataStudio.Kafka.Confluent" / "DataStudio.Kafka.Confluent.csproj";
    AbsolutePath KafkaDekafProject => SourceDirectory / "DataStudio.Kafka.Dekaf" / "DataStudio.Kafka.Dekaf.csproj";
    AbsolutePath KafkaProject => SourceDirectory / "DataStudio.Kafka" / "DataStudio.Kafka.csproj";
    AbsolutePath KafkaWolverineProject => SourceDirectory / "DataStudio.Kafka.Wolverine" / "DataStudio.Kafka.Wolverine.csproj";
    AbsolutePath WolverineProject => SourceDirectory / "DataStudio.Wolverine" / "DataStudio.Wolverine.csproj";

    /// <summary>
    /// The sixteen packages a release consists of, in the order they are packed and pushed, each below the one that
    /// depends on exactly it: DataStudio.Database.Core, then DataStudio.Postgres.Diagnostics (which needs it), then DataStudio (the shell), then DataStudio.Database (the kit, which needs the shell and the core), then DataStudio.Postgres (which needs the engine, the shell and the kit), then
    /// DataStudio.JasperFx (the store kit, which needs the shell, the core and the database kit), then DataStudio.Marten (which needs the Postgres module and the store kit), then DataStudio.Sqlite (which needs the shell, the core and the kit, all pushed before it), then DataStudio.Fisher (which needs the shell, the core, the kit, the SQLite module and the store kit, all pushed before it), then DataStudio.Firebird (which needs the shell, the core and the kit, all pushed before it), then DataStudio.Kafka.Core, then DataStudio.Kafka.Confluent and DataStudio.Kafka.Dekaf (each of which needs DataStudio.Kafka.Core), then DataStudio.Kafka (which needs DataStudio and DataStudio.Kafka.Core), then
    /// DataStudio.Kafka.Wolverine (which needs DataStudio.Kafka.Core), then DataStudio.Wolverine (which needs the shell, pushed before it; nothing depends on it, so it goes last). Pushing in
    /// this order means a failed push stops the run before any package that needs it is uploaded. It does not make
    /// the sixteen appear together: nuget.org validates and indexes each package on its own, so for a few minutes DataStudio.Postgres.Diagnostics
    /// can be listed while its DataStudio.Database.Core is not yet restorable, and DataStudio.Postgres
    /// while its DataStudio.Postgres.Diagnostics or DataStudio is not yet restorable (and DataStudio.Marten while its
    /// DataStudio.Postgres or DataStudio.JasperFx is not, and DataStudio.Fisher while its DataStudio.Sqlite or DataStudio.JasperFx is not, and DataStudio.Firebird while its DataStudio.Database is not, and DataStudio.JasperFx while its DataStudio, DataStudio.Database.Core or DataStudio.Database is not, and DataStudio.Kafka while its DataStudio.Kafka.Core is not, and DataStudio.Wolverine while its DataStudio is not), and a host restoring in that window gets NU1102
    /// until it is.
    /// </summary>
    AbsolutePath[] ReleasePackages =>
    [
        PackagesDirectory / $"{DatabaseCorePackageId}.{Version}.nupkg",
        PackagesDirectory / $"{DiagnosticsPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{ShellPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{DatabaseKitPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{PostgresPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{StoreKitPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{MartenPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{SqlitePackageId}.{Version}.nupkg",
        PackagesDirectory / $"{FisherPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{FirebirdPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{KafkaCorePackageId}.{Version}.nupkg",
        PackagesDirectory / $"{KafkaConfluentPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{KafkaDekafPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{KafkaPackageId}.{Version}.nupkg",
        PackagesDirectory / $"{KafkaWolverinePackageId}.{Version}.nupkg",
        PackagesDirectory / $"{WolverinePackageId}.{Version}.nupkg",
    ];

    Target Pack => _ => _
        .Description("Packs the DataStudio.Database.Core, DataStudio.Postgres.Diagnostics, DataStudio, DataStudio.Database, DataStudio.Postgres, DataStudio.JasperFx, DataStudio.Marten, DataStudio.Sqlite, DataStudio.Fisher, DataStudio.Firebird, DataStudio.Kafka.Core, DataStudio.Kafka.Confluent, DataStudio.Kafka.Dekaf, DataStudio.Kafka, DataStudio.Kafka.Wolverine and DataStudio.Wolverine NuGet packages into artifacts/packages")
        .Produces(PackagesDirectory / "*.nupkg")
        .Executes(() =>
        {
            // At every floor or not at all (Build.Switches.cs, Build.Npgsql.cs): a package packed against a newer
            // Marten, Npgsql, Microsoft.Data.Sqlite.Core or FirebirdSql.Data.FirebirdClient would depend on it and raise every host's floor.
            AssertPackingAtTheFloor("Marten");
            AssertPackingAtTheNpgsqlFloor();
            AssertPackingAtTheFloor("Sqlite");
            AssertPackingAtTheFloor("Firebird");
            AssertPackingAtTheFloor("Confluent");
            AssertPackingAtTheFloor("Dekaf");
            AssertPackingAtTheFloor("Wolverine");

            // Independent of Compile for the same reason PublishAot is: this is a Release build of
            // sixteen projects, and `dotnet pack` runs its own build anyway.
            PackagesDirectory.CreateOrCleanDirectory();

            // One project at a time, the core first and then the engine, in a plain loop rather than the combinatorial overload
            // (PLINQ, no order promised): each pack builds the projects below it again through its ProjectReference,
            // and two packs writing one obj/ folder at once is a race.
            foreach (var project in new[]
                     {
                         DatabaseCoreProject, DiagnosticsProject, ShellProject, DatabaseKitProject, PostgresProject, StoreKitProject, MartenProject, SqliteProject, FisherProject, FirebirdProject,
                         KafkaCoreProject, KafkaConfluentProject, KafkaDekafProject, KafkaProject, KafkaWolverineProject, WolverineProject,
                     })
            {
                DotNetPack(_ => _
                    .SetProject(project)
                    .SetConfiguration(Configuration.Release)
                    .SetOutputDirectory(PackagesDirectory)
                    .SetProperty("Version", Version)
                    // Both said explicitly, so that MSBuild's environment-as-properties rule cannot pack at
                    // anything else either.
                    .SetProperty(MartenVersionProperty, MartenFloor)
                    .SetProperty(NpgsqlVersionProperty, NpgsqlFloor)
                    .SetProperty(ExtensionsVersionProperty, ExtensionsFloor)
                    .SetProperty(ConfluentVersionProperty, ConfluentFloor)
                    // The Dekaf driver is packed at the Dekaf floor only (DataStudioFloorGuard in its project); said explicitly, like the others.
                    .SetProperty(DekafVersionProperty, DekafFloor)
                    // The SQLite module is packed at the Microsoft.Data.Sqlite.Core floor only (DataStudioFloorGuard in its project); said explicitly, like the others.
                    .SetProperty(SqliteVersionProperty, SqliteFloor)
                    // The Firebird module is packed at the FirebirdSql.Data.FirebirdClient floor only (DataStudioFloorGuard in its project); said explicitly, like the others.
                    .SetProperty(FirebirdVersionProperty, FirebirdFloor)
                    // The Fisher module's range starts at the Fisher floor, which Pack asserts in its nuspec; said explicitly, like the others.
                    .SetProperty("DataStudioFisherVersion", FisherFloor)
                    // The Wolverine module is packed at the WolverineFx floor only (DataStudioFloorGuard in its project); said explicitly, like the others.
                    .SetProperty(WolverineVersionProperty, WolverineFloor));
            }

            AssertTheReleasePackagesAndNothingElse();

            foreach (var package in ReleasePackages)
            {
                Log.Information("Packed {Package}", package.Name);
            }

            // Before the exact sets below, so that the sentence a maintainer reads when the Kafka module grows a database dependency is the one that says what
            // is wrong, and not "must depend on exactly [...]": the shell and the five Kafka packages depend on no database module, no database core, no Npgsql, no SQLite driver, no Firebird provider and no part of
            // the Marten family, so a Kafka-only host restores none of them (KafkaOnlyHostTests holds the same line on the built output). The exact sets
            // would refuse the same dependency a second time if this check were ever loosened.
            foreach (var package in new[]
                     {
                         PackagesDirectory / $"{ShellPackageId}.{Version}.nupkg",
                         PackagesDirectory / $"{KafkaCorePackageId}.{Version}.nupkg",
                         PackagesDirectory / $"{KafkaConfluentPackageId}.{Version}.nupkg",
                         PackagesDirectory / $"{KafkaDekafPackageId}.{Version}.nupkg",
                         PackagesDirectory / $"{KafkaPackageId}.{Version}.nupkg",
                         PackagesDirectory / $"{KafkaWolverinePackageId}.{Version}.nupkg",
                     })
            {
                AssertNuspecDependsOnNoneOf(package, PostgresPackageId, DiagnosticsPackageId, DatabaseCorePackageId, DatabaseKitPackageId, StoreKitPackageId, MartenPackageId, FirebirdPackageId, SqlitePackageId, FisherPackageId, WolverinePackageId, "Npgsql", "Marten", "JasperFx", "Weasel", "Microsoft.Data.Sqlite", "SQLitePCLRaw", "Fisher", "FirebirdSql");
            }

            // The client is a driver package's (D36): neither the shell, the engine, the Kafka module nor the Wolverine adapter depends on Confluent.Kafka, on Dekaf or on either driver, and a
            // host that reads Kafka with Confluent.Kafka adds DataStudio.Kafka.Confluent itself, and one that reads it with Dekaf adds DataStudio.Kafka.Dekaf. (The adapter's WolverineFx.Kafka brings Dekaf
            // as Wolverine's own client, which is not a dependency of the adapter's nuspec and is asserted below.)
            foreach (var package in new[]
                     {
                         PackagesDirectory / $"{ShellPackageId}.{Version}.nupkg",
                         PackagesDirectory / $"{KafkaCorePackageId}.{Version}.nupkg",
                         PackagesDirectory / $"{KafkaPackageId}.{Version}.nupkg",
                         PackagesDirectory / $"{KafkaWolverinePackageId}.{Version}.nupkg",
                     })
            {
                AssertNuspecDependsOnNoneOf(package, KafkaConfluentPackageId, KafkaDekafPackageId, "Confluent", "Dekaf");
            }

            // DataStudio.Marten depends on exactly its own DataStudio.Postgres and on Marten from its floor up to, and not including, 11.0.0 (#103). The exact range comes
            // from the DataStudioExactPin items of DataStudio.Marten.csproj (src/Directory.Build.targets), which work through two NuGet-private
            // names; this is what turns a NuGet that renamed them into a failed build rather than a shipped `>=`.
            // The assets pack is there too without DataStudio.Marten referencing it: under transitive pinning NuGet writes
            // a centrally pinned transitive package (project.assets.json's centralTransitiveDependencyGroups) into the
            // nuspec - the same line MartenStudio 0.4.0 carried when it referenced the pack directly. Npgsql is not,
            // because its central row applies only to projects that set DataStudioPostgresPinsNpgsql, and neither is
            // DataStudio.Postgres.Diagnostics: it reaches a Marten host through DataStudio.Postgres's own exact pin.
            var assetsPack = CentralPackageVersion("Microsoft.AspNetCore.App.Internal.Assets");

            AssertNuspecDependencies(PackagesDirectory / $"{MartenPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    ["Marten"] = $"[{MartenFloor}, 11.0.0)",
                    [PostgresPackageId] = $"[{Version}]",
                    [StoreKitPackageId] = $"[{Version}]",
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.JasperFx, the store kit, depends on exactly its own DataStudio, exactly its own DataStudio.Database.Core and exactly its own DataStudio.Database (the exact ranges come from
            // its DataStudioExactPin items), on JasperFx.Events at its floor (a minimum, as NuGet reads a bare version: the row is the kit's alone, selected by DataStudioStoreKitPinsJasperFx) and
            // on the assets pack that carries blazor.web.js (D22), which reaches it through the shell as a centrally pinned transitive line. No store library (Marten, Fisher), no Weasel, no driver, no Kafka
            // client and no other module: the fence is StoreKitFenceTests.
            AssertNuspecDependencies(PackagesDirectory / $"{StoreKitPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [ShellPackageId] = $"[{Version}]",
                    [DatabaseCorePackageId] = $"[{Version}]",
                    [DatabaseKitPackageId] = $"[{Version}]",
                    ["JasperFx.Events"] = CentralPackageVersion("JasperFx.Events", "DataStudioStoreKitPinsJasperFx"),
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // The shell depends on the assets pack that carries blazor.web.js (D22) and on nothing else: no driver, no Marten, no Kafka
            // client and no project of the family (ShellFenceTests holds the same line at the project file and the restore graph). It
            // references the pack itself since v2 step 3, so this is its one declared dependency.
            AssertNuspecDependencies(PackagesDirectory / $"{ShellPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.Postgres depends on exactly its own DataStudio.Postgres.Diagnostics, exactly its own DataStudio and exactly its own DataStudio.Database (the exact ranges come from
            // its DataStudioExactPin items), on the assets pack that carries blazor.web.js (D22), which reaches it through the shell and is a
            // centrally pinned transitive line, and on Npgsql at its floor: DataStudio.Postgres no longer
            // references Npgsql itself, but it still sets DataStudioPostgresPinsNpgsql, so the central row pins the Npgsql
            // that arrives through the engine and NuGet writes that pinned transitive package into the nuspec, the same
            // way it writes the assets pack into DataStudio.Marten's. It names no part of the Marten family: a host without
            // Marten must not get it through this package.
            AssertNuspecDependencies(PackagesDirectory / $"{PostgresPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [DiagnosticsPackageId] = $"[{Version}]",
                    [ShellPackageId] = $"[{Version}]",
                    [DatabaseKitPackageId] = $"[{Version}]",
                    ["Npgsql"] = NpgsqlFloor,
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.Sqlite depends on exactly its own DataStudio, exactly its own DataStudio.Database.Core and exactly its own DataStudio.Database (its
            // DataStudioExactPin items), on
            // Microsoft.Data.Sqlite.Core at its floor (a minimum, as NuGet reads a bare version: its DataStudioFloorGuard holds the pack at it) and on the assets pack that carries
            // blazor.web.js (D22), which reaches it through the shell as a centrally pinned transitive line. Never a native SQLite bundle (no Microsoft.Data.Sqlite, no SQLitePCLRaw.bundle_*:
            // it would replace the host's own SQLite, and the exact set refuses it), no Npgsql and no part of the Marten family.
            AssertNuspecDependencies(PackagesDirectory / $"{SqlitePackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [ShellPackageId] = $"[{Version}]",
                    [DatabaseCorePackageId] = $"[{Version}]",
                    [DatabaseKitPackageId] = $"[{Version}]",
                    ["Microsoft.Data.Sqlite.Core"] = SqliteFloor,
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.Fisher depends on exactly its own DataStudio, DataStudio.Database.Core, DataStudio.Database, DataStudio.Sqlite and DataStudio.JasperFx (its DataStudioExactPin items),
            // on Fisher at its central range, [DataStudioFisherFloor, 3.0.0) (D3: one build cannot run on two
            // majors; the row says $(DataStudioFisherVersion) and the nuspec its value, so a Pack run with that variable set to another version fails here, as one off the Marten floor does), and on the assets pack that carries blazor.web.js (D22), which reaches it through the shell as a centrally pinned transitive line. Fisher brings Weasel.Sqlite, JasperFx,
            // Microsoft.Data.Sqlite and its native bundle itself, so the nuspec names none of them (and no Microsoft.Data.Sqlite.Core, whose central row is the SQLite module's alone) and adds no
            // bundle of its own: the exact set refuses any line more. No Npgsql, Marten, Weasel.Postgresql, Kafka client or other module: the fence is FisherFenceTests.
            AssertNuspecDependencies(PackagesDirectory / $"{FisherPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [ShellPackageId] = $"[{Version}]",
                    [DatabaseCorePackageId] = $"[{Version}]",
                    [DatabaseKitPackageId] = $"[{Version}]",
                    [SqlitePackageId] = $"[{Version}]",
                    [StoreKitPackageId] = $"[{Version}]",
                    ["Fisher"] = $"[{FisherFloor}, 3.0.0)",
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.Firebird depends on exactly its own DataStudio, exactly its own DataStudio.Database.Core and exactly its own DataStudio.Database (DataStudioExactPin items in
            // DataStudio.Firebird.csproj, pinned as the SQLite module's are), on
            // FirebirdSql.Data.FirebirdClient at its floor (a minimum, as NuGet reads a bare version: the project's DataStudioFloorGuard holds the pack at it; the provider's net8.0 asset declares no
            // dependency of its own) and on the assets pack that carries blazor.web.js (D22), which reaches it through the shell as a centrally pinned transitive line. No Npgsql, no SQLite, no part
            // of the Marten family, no Kafka client and no other module: the fence is FirebirdFenceTests.
            AssertNuspecDependencies(PackagesDirectory / $"{FirebirdPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [ShellPackageId] = $"[{Version}]",
                    [DatabaseCorePackageId] = $"[{Version}]",
                    [DatabaseKitPackageId] = $"[{Version}]",
                    ["FirebirdSql.Data.FirebirdClient"] = FirebirdFloor,
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.Wolverine depends on exactly its own DataStudio (its DataStudioExactPin item), on WolverineFx
            // at its central range, [DataStudioWolverineFloor, 8.0.0) (D3: one build cannot run on two majors; the row says $(DataStudioWolverineVersion) and the nuspec its value, so a Pack run with that variable set to another
            // version fails here, as one off the Marten floor does), and on the assets pack that carries blazor.web.js (D22), which reaches it through the shell as a centrally pinned transitive line. Nothing else
            // of Wolverine's (no WolverineFx.* package, no JasperFx, no source generator or analyzer package), no Microsoft.Extensions.* line and no other module, kit or driver: the exact set refuses any line more, and
            // the fence is WolverineFenceTests. The shell, the database packages and the Kafka family take none of it.
            AssertNuspecDependencies(PackagesDirectory / $"{WolverinePackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [ShellPackageId] = $"[{Version}]",
                    ["WolverineFx"] = $"[{WolverineFloor}, 8.0.0)",
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.Database, the kit, depends on exactly its own DataStudio and exactly its own DataStudio.Database.Core (its
            // DataStudioExactPin items) and on the assets pack that carries blazor.web.js (D22), which
            // reaches it through the shell as a centrally pinned transitive line. No driver, no store library, no Kafka client and no other module: the fence is DatabaseFenceTests.
            AssertNuspecDependencies(PackagesDirectory / $"{DatabaseKitPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [ShellPackageId] = $"[{Version}]",
                    [DatabaseCorePackageId] = $"[{Version}]",
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.Database.Core references Microsoft.Extensions.Logging.Abstractions (for LogLevel, at the engine's central floor: the same conditional
            // DataStudioDiagnosticsPinsExtensions row) and nothing else: no ASP.NET Core package, no database driver, no project of the family
            // (DatabaseCoreFenceTests holds the same line at the project file, the restore graph and the built references). Its nuspec has one line more, which is CPM's transitive
            // pinning (as the assets line of DataStudio.Marten's is, measured when the core was packed): the DependencyInjection.Abstractions that Logging.Abstractions itself
            // depends on, at the same central floor, because the same group has a row for it. It is no reference of this project, and nothing else may appear.
            AssertNuspecDependencies(PackagesDirectory / $"{DatabaseCorePackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    ["Microsoft.Extensions.Logging.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.Logging.Abstractions", "DataStudioDiagnosticsPinsExtensions"),
                    ["Microsoft.Extensions.DependencyInjection.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.DependencyInjection.Abstractions", "DataStudioDiagnosticsPinsExtensions"),
                });

            // DataStudio.Postgres.Diagnostics depends on exactly its own DataStudio.Database.Core (its DataStudioExactPin
            // item), on Npgsql at its floor and on the four Microsoft.Extensions.*
            // abstractions it registers into, logs through and exports a health check with, at their central floors;
            // and on no ASP.NET Core package and no part of the Marten family: a worker host must not need either
            // through it.
            AssertNuspecDependencies(PackagesDirectory / $"{DiagnosticsPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [DatabaseCorePackageId] = $"[{Version}]",
                    ["Npgsql"] = NpgsqlFloor,
                    ["Microsoft.Extensions.DependencyInjection.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.DependencyInjection.Abstractions", "DataStudioDiagnosticsPinsExtensions"),
                    ["Microsoft.Extensions.Logging.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.Logging.Abstractions", "DataStudioDiagnosticsPinsExtensions"),
                    ["Microsoft.Extensions.Options"] = CentralPackageVersion("Microsoft.Extensions.Options", "DataStudioDiagnosticsPinsExtensions"),
                    ["Microsoft.Extensions.Diagnostics.HealthChecks"] = CentralPackageVersion("Microsoft.Extensions.Diagnostics.HealthChecks", "DataStudioDiagnosticsPinsExtensions"),
                });

            // DataStudio.Kafka.Core depends on the three Microsoft.Extensions.* abstractions it registers into, logs through and binds options with, at the Kafka engine's own
            // central floors (DataStudioKafkaCorePinsExtensions, DataStudioExtensionsFloor, 10.0.0: nothing it takes raises them, AGENTS.md D3): no Kafka client of any kind (the client is a driver package's, D36), no ASP.NET Core and no part of the
            // Marten family.
            AssertNuspecDependencies(PackagesDirectory / $"{KafkaCorePackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    ["Microsoft.Extensions.DependencyInjection.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.DependencyInjection.Abstractions", "DataStudioKafkaCorePinsExtensions"),
                    ["Microsoft.Extensions.Logging.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.Logging.Abstractions", "DataStudioKafkaCorePinsExtensions"),
                    ["Microsoft.Extensions.Options"] = CentralPackageVersion("Microsoft.Extensions.Options", "DataStudioKafkaCorePinsExtensions"),
                });

            // DataStudio.Kafka.Confluent depends on exactly its own DataStudio.Kafka.Core (its DataStudioExactPin item) and on Confluent.Kafka from its floor up to, and not
            // including, 3.0.0 (#103). The three abstractions are CPM's transitive pinning, because the project sets DataStudioKafkaCorePinsExtensions (10.0.0), as DataStudio.Kafka.Core's own
            // lines. No shell, no Kafka module, no Wolverine and no database package: the fence is KafkaConfluentFenceTests.
            AssertNuspecDependencies(PackagesDirectory / $"{KafkaConfluentPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [KafkaCorePackageId] = $"[{Version}]",
                    ["Confluent.Kafka"] = $"[{ConfluentFloor}, 3.0.0)",
                    ["Microsoft.Extensions.DependencyInjection.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.DependencyInjection.Abstractions", "DataStudioKafkaCorePinsExtensions"),
                    ["Microsoft.Extensions.Logging.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.Logging.Abstractions", "DataStudioKafkaCorePinsExtensions"),
                    ["Microsoft.Extensions.Options"] = CentralPackageVersion("Microsoft.Extensions.Options", "DataStudioKafkaCorePinsExtensions"),
                });

            // DataStudio.Kafka.Dekaf depends on exactly its own DataStudio.Kafka.Core (its DataStudioExactPin item) and on Dekaf and its three codec packages at the Dekaf floor (a minimum, as
            // NuGet reads a bare version: its DataStudioFloorGuard holds the pack at it). The three Microsoft.Extensions.* abstractions are CPM's transitive pinning at the driver's own
            // rows (DataStudioKafkaDekafDriver, 10.0.16: what Dekaf's net10.0 asset asks for, a dependency's raise under the rule for floors), so DataStudio.Kafka.Core's and the Confluent driver's stay at 10.0.0 and the adapter's has its own. No shell, no
            // Kafka module, no Confluent, no Wolverine and no database package: the fence is KafkaDekafFenceTests.
            AssertNuspecDependencies(PackagesDirectory / $"{KafkaDekafPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [KafkaCorePackageId] = $"[{Version}]",
                    ["Dekaf"] = CentralPackageVersion("Dekaf", "DataStudioKafkaDekafDriver"),
                    ["Dekaf.Compression.Lz4"] = CentralPackageVersion("Dekaf.Compression.Lz4", "DataStudioKafkaDekafDriver"),
                    ["Dekaf.Compression.Zstd"] = CentralPackageVersion("Dekaf.Compression.Zstd", "DataStudioKafkaDekafDriver"),
                    ["Dekaf.Compression.Snappy"] = CentralPackageVersion("Dekaf.Compression.Snappy", "DataStudioKafkaDekafDriver"),
                    ["Microsoft.Extensions.DependencyInjection.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.DependencyInjection.Abstractions", "DataStudioKafkaDekafDriver"),
                    ["Microsoft.Extensions.Logging.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.Logging.Abstractions", "DataStudioKafkaDekafDriver"),
                    ["Microsoft.Extensions.Options"] = CentralPackageVersion("Microsoft.Extensions.Options", "DataStudioKafkaDekafDriver"),
                });

            // DataStudio.Kafka depends on exactly its own DataStudio and exactly its own DataStudio.Kafka.Core
            // (both the family version): its DataStudioExactPin items, which take each range from the referenced
            // project's PackageVersion. It depends on no database module, no Npgsql, no driver and no Kafka client (KafkaFenceTests holds the same on the
            // built assembly and the restore graph). One more line is CPM's transitive pinning, as DataStudio.Marten's assets line is (measured by K8): the assets pack that
            // carries blazor.web.js (D22), which reaches it through the shell.
            AssertNuspecDependencies(PackagesDirectory / $"{KafkaPackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [ShellPackageId] = $"[{Version}]",
                    [KafkaCorePackageId] = $"[{Version}]",
                    ["Microsoft.AspNetCore.App.Internal.Assets"] = assetsPack,
                });

            // DataStudio.Kafka.Wolverine depends on exactly its own DataStudio.Kafka.Core (its DataStudioExactPin item) and on
            // WolverineFx.Kafka at its central range, [7.0.0, 8.0.0) (#103): Wolverine 7 uses Dekaf and brings no Confluent.Kafka, and neither does this package.
            // The rest is CPM's transitive pinning (measured by K8), because the project sets DataStudioKafkaWolverinePinsExtensions: the
            // three abstractions at DataStudioKafkaWolverineExtensionsVersion (10.0.15: the Dekaf that WolverineFx.Kafka 7.0.0 brings asks for it, so the rule for floors makes it
            // the adapter's, and Core's are 10.0.0), and Microsoft.Extensions.Hosting, which WolverineFx brings and the same conditional group (Directory.Packages.props) has a row for.
            // All are floors a host can raise and none is a reference of this project.
            AssertNuspecDependencies(PackagesDirectory / $"{KafkaWolverinePackageId}.{Version}.nupkg",
                new Dictionary<string, string>
                {
                    [KafkaCorePackageId] = $"[{Version}]",
                    ["WolverineFx.Kafka"] = CentralPackageVersion("WolverineFx.Kafka"),
                    ["Microsoft.Extensions.DependencyInjection.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.DependencyInjection.Abstractions", "DataStudioKafkaWolverinePinsExtensions"),
                    ["Microsoft.Extensions.Logging.Abstractions"] = CentralPackageVersion("Microsoft.Extensions.Logging.Abstractions", "DataStudioKafkaWolverinePinsExtensions"),
                    ["Microsoft.Extensions.Options"] = CentralPackageVersion("Microsoft.Extensions.Options", "DataStudioKafkaWolverinePinsExtensions"),
                    ["Microsoft.Extensions.Hosting"] = CentralPackageVersion("Microsoft.Extensions.Hosting", "DataStudioKafkaWolverinePinsExtensions"),
                });

            ReportSummary(_ => _
                .AddPair("Version", Version)
                .AddPair("Marten floor", MartenFloor)
                .AddPair("Npgsql floor", NpgsqlFloor)
                .AddPair("Confluent.Kafka floor", ConfluentFloor)
                .AddPair("Dekaf floor", DekafFloor)
                .AddPair("Microsoft.Data.Sqlite.Core floor", SqliteFloor)
                .AddPair("Fisher floor", FisherFloor)
                .AddPair("FirebirdSql.Data.FirebirdClient floor", FirebirdFloor)
                .AddPair("WolverineFx floor", WolverineFloor)
                .AddPair("Packages", ReleasePackages.Length.ToString()));
        });

    Target Publish => _ => _
        .Description("Pushes artifacts/packages to nuget.org using a trusted-publishing (OIDC) key")
        .DependsOn(Pack)
        .OnlyWhenDynamic(() => ShouldPublish())
        .Executes(() =>
        {
            AssertPublishContext();

            // All sixteen packages or none: a DataStudio.Wolverine on nuget.org whose exact DataStudio is not there,a DataStudio.Postgres.Diagnostics on nuget.org whose exact DataStudio.Database.Core is not there, a DataStudio.Postgres on nuget.org whose exact DataStudio.Postgres.Diagnostics or DataStudio is not
            // there, a DataStudio.Marten whose exact DataStudio.Postgres or DataStudio.JasperFx is not, a DataStudio.JasperFx whose exact DataStudio, DataStudio.Database.Core or DataStudio.Database is not, a DataStudio.Sqlite whose exact DataStudio, DataStudio.Database.Core or DataStudio.Database is not, a DataStudio.Fisher whose exact DataStudio, DataStudio.Database.Core, DataStudio.Database, DataStudio.Sqlite or DataStudio.JasperFx is not, a DataStudio.Firebird whose exact DataStudio, DataStudio.Database.Core or DataStudio.Database is not, or a DataStudio.Kafka whose exact DataStudio or DataStudio.Kafka.Core
            // is not, cannot be restored by anybody. Checked
            // before the key is minted, so a wrong set wastes nothing that expires.
            AssertTheReleasePackagesAndNothingElse();
            var packages = ReleasePackages;

            // Minted here rather than in an earlier target or job: the key lives 15-60 minutes and
            // one OIDC token mints exactly one key - which pushes all sixteen packages, in ReleasePackages' order.
            var apiKey = GetTrustedPublishingApiKey();

            // One push per package, in order, and the first failure ends the run: a single DotNetNuGetPush throws
            // on a non-zero exit, so a push that fails never reaches the packages after it: a DataStudio.Database.Core failure never uploads
            // DataStudio.Postgres.Diagnostics, a DataStudio.Postgres.Diagnostics
            // failure never uploads DataStudio.Postgres, a DataStudio.Postgres failure never uploads DataStudio.JasperFx or DataStudio.Marten, a DataStudio.JasperFx failure never uploads DataStudio.Marten, and a DataStudio.Kafka.Core
            // failure never uploads DataStudio.Kafka or DataStudio.Kafka.Wolverine - each of which would be on nuget.org and nobody could
            // restore it, because it depends on exactly the one before.
            // Deliberately not the combinatorial overload: it runs its items through PLINQ, which promises no order
            // even at a degree of parallelism of 1, and with completeOnFailure it pushes the rest after a failure.
            // --skip-duplicate keeps a re-run after a partial failure safe: the package that did land is skipped,
            // the one that did not is pushed. ReleasePushOrderTests pins all of this.
            var pushed = 0;

            foreach (var package in packages)
            {
                DotNetNuGetPush(_ => _
                    .SetSource(NuGetSource)
                    .SetApiKey(apiKey)
                    .EnableSkipDuplicate()
                    .SetTargetPath(package));

                pushed++;
                Log.Information("Pushed {Package} ({Pushed} of {Count})", package.Name, pushed, packages.Length);
            }

            ReportSummary(_ => _
                .AddPair("Pushed", pushed.ToString())
                .AddPair("Version", Version));
        });

    /// <summary>
    /// <c>artifacts/packages</c> holds exactly the sixteen release packages - all at the CHANGELOG version - no seventeenth package, no stale version left behind,
    /// none of the sixteen missing.
    /// </summary>
    void AssertTheReleasePackagesAndNothingElse()
    {
        var found = PackagesDirectory.GlobFiles("*.nupkg").Select(x => x.Name).Order(StringComparer.Ordinal).ToList();
        var expected = ReleasePackages.Select(x => x.Name).Order(StringComparer.Ordinal).ToList();

        Assert.True(found.SequenceEqual(expected),
            $"'{PackagesDirectory}' must hold exactly {string.Join(", ", expected)}; it holds " +
            $"[{string.Join(", ", found)}]. Run Pack, which packs all sixteen at the CHANGELOG version {Version} " +
            $"(the Kafka packages as {Version}).");
    }

    /// <summary>
    /// The dependencies a packed nuspec declares are exactly <paramref name="expected" /> - each id at exactly that
    /// version string as NuGet wrote it (<c>9.39.0</c> means <c>&gt;= 9.39.0</c>, <c>[0.5.0]</c> means exactly 0.5.0),
    /// in every dependency group, and no other id.
    /// </summary>
    static void AssertNuspecDependencies(AbsolutePath package, IReadOnlyDictionary<string, string> expected)
    {
        Assert.True(package.FileExists(), $"'{package}' does not exist");

        using var archive = ZipFile.OpenRead(package);
        var entry = archive.Entries.SingleOrDefault(x => !x.FullName.Contains('/') && x.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
            .NotNull($"{package.Name} has no .nuspec at its root");

        XDocument nuspec;
        using (var stream = entry.Open())
        {
            nuspec = XDocument.Load(stream);
        }

        var groups = nuspec.Descendants().Where(x => x.Name.LocalName == "group" && x.Parent?.Name.LocalName == "dependencies").ToList();
        Assert.NotEmpty(groups, $"{package.Name}'s nuspec declares no dependency group");

        foreach (var group in groups)
        {
            var declared = group.Elements().Where(x => x.Name.LocalName == "dependency")
                .Select(x => $"{(string) x.Attribute("id")} {(string) x.Attribute("version")}")
                .Order(StringComparer.Ordinal)
                .ToList();
            var wanted = expected.Select(x => $"{x.Key} {x.Value}").Order(StringComparer.Ordinal).ToList();
            var framework = (string) group.Attribute("targetFramework") ?? "(any)";

            Assert.True(declared.SequenceEqual(wanted),
                $"{package.Name} ({framework}) must depend on exactly [{string.Join(", ", wanted)}], and its nuspec says " +
                $"[{string.Join(", ", declared)}]");

            foreach (var line in declared)
            {
                Log.Information("{Package} ({Framework}) depends on {Dependency}", package.Name, framework, line);
            }
        }
    }

    /// <summary>
    /// Asserts that no dependency of <paramref name="package" />, in any target-framework group, is one of <paramref name="idPrefixes" /> or below it
    /// (<c>DataStudio.Postgres</c> is itself and <c>DataStudio.Postgres.Diagnostics</c>; <c>Marten</c> is every package whose id starts with it).
    /// </summary>
    static void AssertNuspecDependsOnNoneOf(AbsolutePath package, params string[] idPrefixes)
    {
        Assert.True(package.FileExists(), $"'{package}' does not exist");

        using var archive = ZipFile.OpenRead(package);
        var entry = archive.Entries.SingleOrDefault(x => !x.FullName.Contains('/') && x.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
            .NotNull($"{package.Name} has no .nuspec at its root");

        XDocument nuspec;
        using (var stream = entry.Open())
        {
            nuspec = XDocument.Load(stream);
        }

        var forbidden = nuspec.Descendants()
            .Where(x => x.Name.LocalName == "dependency")
            .Select(x => (string) x.Attribute("id"))
            .Where(id => idPrefixes.Any(prefix => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.True(forbidden.Count == 0,
            $"{package.Name} must depend on no database module, no Npgsql and no part of the Marten family, and its nuspec names [{string.Join(", ", forbidden)}]");
    }

    /// <summary>
    /// A package's version from its <c>PackageVersion</c> row in <c>Directory.Packages.props</c>. The Microsoft.Extensions.* rows
    /// say <c>$(DataStudioExtensionsVersion)</c> (the Postgres engine's group), <c>$(DataStudioExtensionsFloor)</c> (the Kafka engine's and the Confluent driver's group, and the adapter's
    /// Hosting row), <c>$(DataStudioKafkaWolverineExtensionsVersion)</c> (the adapter's own) or <c>$(DataStudioDekafExtensionsVersion)</c> (the Dekaf driver's, which Pack reads as <c>DataStudioDekafExtensionsFloor</c>: the driver is packed only at the Dekaf floor, and <c>DataStudioDekafExtensionsVersion</c> is what a latest-Dekaf pass restores), which this reads as text and never evaluates: Pack packs at
    /// <see cref="ExtensionsFloor" /> for the first two, and at the property's own value for the others (the same way the Npgsql expectation is <see cref="NpgsqlFloor" />).
    /// The same id has a row in each of the groups, so the group the row is in - named by a word of its <c>Condition</c> - says which one is meant.
    /// </summary>
    string CentralPackageVersion(string id, string group = null)
    {
        var rows = XDocument.Load(PackagesPropsFile).Descendants()
            .Where(x => x.Name.LocalName == "PackageVersion" && (string) x.Attribute("Include") == id
                && (group is null || ((string) x.Parent?.Attribute("Condition") ?? string.Empty).Contains(group, StringComparison.Ordinal)))
            .Select(x => (string) x.Attribute("Version"))
            .ToList();

        Assert.True(rows.Count == 1, $"Directory.Packages.props must have exactly one PackageVersion row for {id}{(group is null ? string.Empty : " in the group of " + group)}; found {rows.Count}");

        return rows[0] switch
        {
            "$(" + ExtensionsVersionProperty + ")" or "$(DataStudioExtensionsFloor)" => ExtensionsFloor,
            "$(DataStudioKafkaWolverineExtensionsVersion)" => ReadPackagesProperty(XDocument.Load(PackagesPropsFile), "DataStudioKafkaWolverineExtensionsVersion"),
            "$(DataStudioDekafVersion)" => DekafFloor,
            "$(DataStudioJasperFxFloor)" => ReadPackagesProperty(XDocument.Load(PackagesPropsFile), "DataStudioJasperFxFloor"),
            "$(DataStudioDekafExtensionsVersion)" => ReadPackagesProperty(XDocument.Load(PackagesPropsFile), "DataStudioDekafExtensionsFloor"),
            var other => other,
        };
    }

    /// <summary>
    /// The tag gate. There is exactly one thing a <c>Publish</c> run can legitimately be - a v* tag
    /// build pushing to nuget.org - so anything else is skipped rather than failed, which keeps
    /// <c>Compile Test Pack Publish</c> a safe line to run anywhere. Skipping is never silent.
    /// </summary>
    bool ShouldPublish()
    {
        if (IsTaggedBuild)
        {
            return true;
        }

        Log.Warning(
            "Skipping Publish: this build is not a v* tag build, and nothing is pushed to nuget.org from " +
            "anything else (there is no feed for untagged builds). Run `Pack` to build and inspect the package locally; " +
            "push tag v{Version} - the version CHANGELOG.md declares - to publish it.", Version);

        return false;
    }

    /// <summary>
    /// Refuses to run anywhere the OIDC exchange cannot possibly succeed, with the reason spelled
    /// out. Same tag-versus-CHANGELOG rule as <c>CreateGitHubRelease</c>: CHANGELOG.md is the
    /// version authority, so the tag has to agree with it or the package version and the release
    /// name would tell different stories.
    /// </summary>
    void AssertPublishContext()
    {
        Assert.True(GitHubActions.Instance != null,
            "Publish only runs on GitHub Actions: the nuget.org API key is minted from the workflow's " +
            "OIDC token, which exists nowhere else. Run `.\\build.ps1 Pack` locally to inspect the package, " +
            "and push a v* tag to publish.");

        Assert.NotNullOrWhiteSpace(NuGetUser,
            "The nuget.org profile name of the trusted publishing policy's creator is required. Set it as " +
            "NUGET_USER (env:) on the publish job, or pass --nuget-user. It is public information, " +
            "not a secret.");

        var expected = $"v{Version}";
        var actual = Environment.GetEnvironmentVariable("GITHUB_REF_NAME");

        Assert.True(actual == expected,
            $"Refusing to publish to nuget.org: the workflow ran for ref '{actual}' but CHANGELOG.md says the " +
            $"version is {Version} (tag '{expected}'). Tag the commit that carries the matching CHANGELOG entry.");
    }

    /// <summary>
    /// Exchanges the job's GitHub OIDC token for a short-lived nuget.org API key - what
    /// <c>NuGet/login@v1</c> does, without taking a dependency on a marketplace action.
    /// </summary>
    string GetTrustedPublishingApiKey()
    {
        const string MissingOidc =
            "GitHub OIDC is unavailable - the publish job needs 'permissions: id-token: write'";

        var requestUrl = Assert.NotNullOrWhiteSpace(
            Environment.GetEnvironmentVariable("ACTIONS_ID_TOKEN_REQUEST_URL"), MissingOidc);
        var requestToken = Assert.NotNullOrWhiteSpace(
            Environment.GetEnvironmentVariable("ACTIONS_ID_TOKEN_REQUEST_TOKEN"), MissingOidc);

        using var client = new HttpClient();

        // REQUIRED. nuget.org's token endpoint sits behind Azure Front Door, which answers
        // HTTP 400 "A User-Agent header is required." to a request that carries none - and a bare
        // HttpClient sends none. The check runs before the token or the policy is looked at, so the
        // symptom of forgetting this is a 400 rather than the 401 a misconfiguration would give.
        // The JS http client behind NuGet/login always sends one, which is why only in-build .NET
        // callers ever hit it.
        client.DefaultRequestHeaders.UserAgent.ParseAdd(NuGetUserAgent);

        var idToken = client
            .CreateRequest(HttpMethod.Get, $"{requestUrl}&audience={Uri.EscapeDataString(NuGetAudience)}")
            .WithBearerAuthentication(requestToken)
            .GetResponse()
            .AssertSuccessfulStatusCode()
            .GetBodyAsJsonObject().GetAwaiter().GetResult()["value"].GetValue<string>();

        var body = client
            .CreateRequest(HttpMethod.Post, NuGetTokenServiceUrl)
            .WithBearerAuthentication(idToken)
            .WithJsonContent(new { username = NuGetUser, tokenType = "ApiKey" })
            .GetResponse()
            // Surface the response body: nuget.org answers { "error": "..." } and it usually names
            // the cause outright.
            .AssertResponse(x => x.IsSuccessStatusCode
                ? null
                : $"nuget.org token exchange failed ({(int) x.StatusCode}): " +
                  $"{x.Content.ReadAsStringAsync().GetAwaiter().GetResult()}. A 400 means the request shape is " +
                  "wrong (checked before any policy lookup); a 401 means no trusted publishing policy matched " +
                  $"repository lahma/marten-studio, workflow file {PublishWorkflowFile}, environment nuget and " +
                  $"creator '{NuGetUser}'.")
            .GetBodyAsJsonObject().GetAwaiter().GetResult();

        // The action reads 'apiKey'; the original design document says 'api_key'. Accept either.
        var apiKey = (body["apiKey"] ?? body["api_key"])
            .NotNull($"nuget.org returned no API key: {body.ToJsonString()}")
            .GetValue<string>();

        GitHubActions.Instance?.WriteCommand("add-mask", apiKey);
        Log.Information("Minted a short-lived nuget.org API key, expires {Expires}",
            body["expires"]?.GetValue<string>() ?? "(not reported)");

        return apiKey;
    }
}
