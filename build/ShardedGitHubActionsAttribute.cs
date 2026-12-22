using DataStudio.Ci;

using Fallout.Common;
using Fallout.Common.CI;
using Fallout.Common.CI.GitHubActions;
using Fallout.Common.CI.GitHubActions.Configuration;
using Fallout.Common.Execution;

/// <summary>
/// A <c>[GitHubActions]</c> workflow with one job per shard of the table in <c>TestShards.cs</c> that has something to run, side by side, each running
/// <c>dotnet fallout Test --shard &lt;name&gt;</c>.
/// </summary>
/// <remarks>
/// The shard names come from <see cref="TestShards.Table"/> and from nowhere else, so a shard added to the table is a job in the next
/// generated workflow. A shard has something to run when its plan, for this workflow's own <c>Env</c> (the versions it asks for and
/// <c>SKIP_FLOOR_IDENTICAL</c>) and <c>Directory.Packages.props</c>, is not empty (<see cref="VersionSwitches.ShardsWithWork"/>: the same <c>ComputeTestPlan</c> a run uses),
/// so a workflow without the flag has all of them and one with it only those a moved version reaches. Every job is the base attribute's job (its steps are fresh on every <c>GetJobs</c> call) with three
/// changes: its name, which is both its id and its <c>name:</c>; the run step's target, <c>Test --shard &lt;name&gt;</c>; and its artifact's
/// name, <c>test-results-&lt;name&gt;</c>, because upload-artifact refuses two artifacts of one name in a run. The workflow-level
/// triggers, concurrency, permissions, cache step and <c>env:</c> are the base's and are the same in every shard's job.
/// <see cref="TargetJobs"/> adds jobs that are no shard.
/// </remarks>
public sealed class ShardedGitHubActionsAttribute : GitHubActionsAttribute
{
    public ShardedGitHubActionsAttribute(string name, GitHubActionsImage image, params GitHubActionsImage[] images)
        : base(name, image, images)
    {
    }

    /// <summary>
    /// Targets with a job of their own beside the shards: named for the target in lower case, it runs <c>dotnet fallout &lt;target&gt;</c>.
    /// </summary>
    /// <remarks>
    /// Such a job has no cache step. Every job of a workflow has the same cache key and the first to finish on a miss saves it, which a job that restores
    /// no test project would nearly always be: every shard would then restore its test packages and Chromium anew. It uploads nothing either.
    /// </remarks>
    public string[] TargetJobs { get; set; } = [];

    public override ConfigurationEntity GetConfiguration(IReadOnlyCollection<ExecutableTarget> relevantTargets)
    {
        var configuration = (GitHubActionsConfiguration)base.GetConfiguration(relevantTargets);

        Assert.True(configuration.Jobs.Length == 1, "A sharded workflow has one image: its jobs are the shards, not the images.");
        Assert.True(InvokedTargets is [nameof(Fallout.Components.ITest.Test)],
            $"A sharded workflow invokes exactly {nameof(Fallout.Components.ITest.Test)}, which is the target that takes --shard.");

        var image = configuration.Jobs[0].Image;

        var shards = VersionSwitches.ShardsWithWork(Build.RootDirectory.ToString(), Env);

        Assert.True(shards.Count > 0, "A sharded workflow needs at least one shard with something to run. This one's Env moves a version off its floor that no test project is reached by (a workflow whose Env moves nothing has every shard), so every shard would be skipped: the run-time plan refuses that too.");

        var shardJobs = shards.Select(shard =>
        {
            var job = GetJobs(image, relevantTargets);

            job.Name = shard.Name;

            foreach (var step in job.Steps)
            {
                switch (step)
                {
                    case GitHubActionsRunStep run:
                        run.InvokedTargets = [$"{nameof(Fallout.Components.ITest.Test)} --shard {shard.Name}"];
                        break;
                    case GitHubActionsArtifactStep artifact:
                        artifact.Name = $"test-results-{shard.Name}";
                        break;
                }
            }

            return job;
        });

        var targetJobs = TargetJobs.Select(target =>
        {
            var job = GetJobs(image, relevantTargets);

            job.Name = target.ToLowerInvariant();
            job.Steps = job.Steps.Where(x => x is not (GitHubActionsCacheStep or GitHubActionsArtifactStep)).ToArray();

            foreach (var run in job.Steps.OfType<GitHubActionsRunStep>())
            {
                run.InvokedTargets = [target];
            }

            return job;
        });

        configuration.Jobs = [.. shardJobs, .. targetJobs];

        return configuration;
    }
}
