using System;
using System.Collections.Generic;
using System.Linq;

using Fallout.Common;
using Fallout.Common.CI;
using Fallout.Common.CI.GitHubActions;
using Fallout.Common.CI.GitHubActions.Configuration;
using Fallout.Common.Execution;

/// <summary>
/// A <c>[GitHubActions]</c> workflow with one job per shard of the table in <c>Build.Shards.cs</c>, side by side, each running
/// <c>dotnet fallout Test --shard &lt;name&gt;</c>.
/// </summary>
/// <remarks>
/// The shard names come from <see cref="Build.TestShards"/> and from nowhere else, so a shard added to the table is a job in the next
/// generated workflow. Every job is the base attribute's job (its steps are fresh on every <c>GetJobs</c> call) with three
/// changes: its name, which is both its id and its <c>name:</c>; the run step's target, <c>Test --shard &lt;name&gt;</c>; and its artifact's
/// name, <c>test-results-&lt;name&gt;</c>, because upload-artifact refuses two artifacts of one name in a run. The workflow-level
/// triggers, concurrency, permissions, cache step and <c>env:</c> are the base's and are the same in every job.
/// </remarks>
public sealed class ShardedGitHubActionsAttribute : GitHubActionsAttribute
{
    public ShardedGitHubActionsAttribute(string name, GitHubActionsImage image, params GitHubActionsImage[] images)
        : base(name, image, images)
    {
    }

    public override ConfigurationEntity GetConfiguration(IReadOnlyCollection<ExecutableTarget> relevantTargets)
    {
        var configuration = (GitHubActionsConfiguration)base.GetConfiguration(relevantTargets);

        Assert.True(configuration.Jobs.Length == 1, "A sharded workflow has one image: its jobs are the shards, not the images.");
        Assert.True(InvokedTargets is [nameof(Fallout.Components.ITest.Test)],
            $"A sharded workflow invokes exactly {nameof(Fallout.Components.ITest.Test)}, which is the target that takes --shard.");

        var image = configuration.Jobs[0].Image;

        configuration.Jobs = global::Build.TestShards.Select(shard =>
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
        }).ToArray();

        return configuration;
    }
}
