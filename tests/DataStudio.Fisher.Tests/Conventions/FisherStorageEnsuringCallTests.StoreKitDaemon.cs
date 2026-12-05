namespace DataStudio.Fisher.Tests.Conventions;

public partial class FisherStorageEnsuringCallTests
{
    /// <summary>
    /// The calls the store kit (<c>DataStudio.JasperFx</c>) makes on the daemon (<c>IProjectionDaemon</c>) and the coordinator (<c>IProjectionCoordinator</c>), which every store module's projections
    /// page goes through: the one question whether the daemon here is rebuilding a shard (<c>DaemonLightUp.IsRebuilding</c>), which the Fisher module reaches only from its start and rebuild guards
    /// and the daemon card, after its scope has resolved. This fence reads the kit's assembly as well as the module's, as the document-diagnostics one does, because the kit's call is the one the module's
    /// own IL does not contain: a kit that learned to start, stop or rebuild through the daemon by itself would be a write the module's allow-list never saw.
    /// </summary>
    internal static readonly (string Type, string Member, string Target, string Needs)[] AllowedKitDaemonCalls =
    [
        ("DataStudio.StoreKit.Services.Projections.DaemonLightUp", "IsRebuilding", "IProjectionDaemon",
            "nothing: asks the daemon the application's coordinator already holds whether it is rebuilding one shard, and treats a daemon that does not say as not rebuilding; it starts, stops and builds nothing"),
    ];

    [Fact]
    public void The_store_kit_calls_nothing_on_the_daemon_or_the_coordinator_but_the_one_question_and_makes_it()
    {
        IlScan.Result kit = IlScan.Scan(
            typeof(DataStudio.StoreKit.StoreKitAssembly).Assembly,
            static target => Provisions(target) && target.DeclaringType!.Name.Split('`')[0] is "IProjectionDaemon" or "IProjectionCoordinator");

        kit.Unresolved.Should().BeEmpty("a call the scan cannot judge is a failure, never a skip");
        kit.Calls.Keys.Where(x => !AllowedKitDaemonCalls.Any(a => a.Type == x.Type && a.Member == x.Member && a.Target == x.Target)).Should().BeEmpty("the kit's own calls into the daemon are named here, with what gates them");
        AllowedKitDaemonCalls.Should().OnlyContain(static x => !string.IsNullOrWhiteSpace(x.Needs));
        Stale(AllowedKitDaemonCalls, kit.Calls.Keys).Should().BeEmpty("an entry no kit call uses is stale");
    }
}
