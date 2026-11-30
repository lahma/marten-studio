using System.Text.RegularExpressions;

using DataStudio.Kafka.Core.Correlation;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Predicates;
using DataStudio.Kafka.Core.Redaction;

namespace DataStudio.Kafka.Core.Clusters;

/// <summary>
/// The engine options' bounds (decision 2.5): at least one cluster, valid and unique keys, and every number inside its range. The Kafka module's
/// own <c>AddKafka</c> runs it with validate-on-start; the registry runs it again so that no cluster is ever built from options it
/// would refuse. Each message names the property.
/// </summary>
internal static partial class KafkaEngineOptionsValidation
{
    private const int MaxConsumerGroups = 50;
    private const int MaxPathRules = 32;
    private const int MaxPatternRules = 8;

    /// <summary>The problems with <paramref name="options" />; empty when there are none.</summary>
    /// <param name="options">The options.</param>
    public static IReadOnlyList<string> Validate(KafkaEngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return Validate(options, KafkaEngineSnapshot.Take(options));
    }

    /// <summary>
    /// The problems with <paramref name="options" />' clusters and topics and with <paramref name="settings" />' values. The registry takes
    /// the snapshot first and validates that same snapshot, so a write to the options between the two cannot skip a bound
    /// (REVIEW-ENG-A-FIX 5).
    /// </summary>
    /// <param name="options">The options, for their clusters and topics.</param>
    /// <param name="settings">The snapshot of the options' other values.</param>
    public static IReadOnlyList<string> Validate(KafkaEngineOptions options, KafkaEngineSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);

        List<string> problems = [];

        if (options.Clusters.Count == 0 && options.ClusterSources.Count == 0)
        {
            problems.Add(KafkaEngineText.ClusterRequired);
        }

        Range(problems, nameof(options.RequestTimeout), settings.RequestTimeout, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(2));
        Range(problems, nameof(options.AdminIdleTimeout), settings.AdminIdleTimeout, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1));
        problems.AddRange(settings.Limits.Validate());

        // The driver's own options, and a driver at all once there is a cluster to read (D36).
        if (options.Driver is { } driver)
        {
            driver.ValidateOptions(problems);
        }
        else if (options.Clusters.Count > 0 || options.ClusterSources.Count > 0)
        {
            problems.Add(KafkaEngineText.NoDriver);
        }

        HashSet<string> keys = new(StringComparer.Ordinal);

        foreach (KafkaEngineOptions.ClusterRegistration cluster in options.Clusters)
        {
            ValidateCluster(problems, options.Driver, cluster, keys);
        }

        foreach (KeyValuePair<string, KafkaTopicBuilder> topic in options.Topics)
        {
            ValidateTopic(problems, "Topic", topic.Key, topic.Value);
        }

        return problems;
    }

    private static void ValidateCluster(List<string> problems, IKafkaDriver? driver, KafkaEngineOptions.ClusterRegistration cluster, HashSet<string> keys)
    {
        string label = "Cluster '" + Display(cluster.Key) + "'";

        if (!KafkaClusterKey.IsValid(cluster.Key))
        {
            problems.Add(KafkaEngineText.ClusterKeyInvalid(label));
        }
        else if (!keys.Add(cluster.Key))
        {
            problems.Add(KafkaEngineText.ClusterKeyDuplicate(label));
        }

        if (!cluster.Connection.NamesBootstrapServers)
        {
            problems.Add(KafkaEngineText.NoBootstrapServers(label));
        }

        driver?.Validate(label, cluster.Connection, problems);

        string? displayName = cluster.Builder.DisplayNameText;

        if (displayName is not null && (displayName.Length is < 1 or > 100))
        {
            problems.Add(KafkaEngineText.DisplayNameLength(label));
        }

        string? environment = cluster.Builder.EnvironmentText;

        if (environment is not null && (environment.Length is < 1 or > 40))
        {
            problems.Add(KafkaEngineText.EnvironmentLength(label));
        }

        if (cluster.Builder.ConsumerGroups.Count > MaxConsumerGroups)
        {
            problems.Add(KafkaEngineText.TooManyConsumerGroups(label, MaxConsumerGroups));
        }

        if (cluster.Builder.ConsumerGroups.Any(static x => string.IsNullOrWhiteSpace(x) || x.Length > 255))
        {
            problems.Add(KafkaEngineText.ConsumerGroupIdLength(label));
        }

        foreach (KeyValuePair<string, KafkaTopicBuilder> topic in cluster.Builder.Topics)
        {
            ValidateTopic(problems, label + ": topic", topic.Key, topic.Value);
        }
    }

    private static void ValidateTopic(List<string> problems, string label, string name, KafkaTopicBuilder topic)
    {
        if (!KafkaTopicName.IsValid(name))
        {
            problems.Add(KafkaEngineText.TopicNameInvalid(label, Display(name)));
        }

        string? description = topic.DescriptionText;

        if (description is not null && (description.Length is < 1 or > 500))
        {
            problems.Add(KafkaEngineText.TopicDescriptionLength(label, Display(name)));
        }

        if (topic.Rules is { } rules)
        {
            ValidateRules(problems, name, rules);
        }

        CorrelationValidation.Validate(problems, "Data Studio: topic '" + Display(name) + "'", topic.Correlations);
    }

    /// <summary>
    /// The redaction rules of a topic (decision 4): names inside their bounds, no rule declared twice (names are compared ignoring case,
    /// because redaction fails closed), and no searchable rule on a header of the built-in deny-list, whatever its case and whether or not
    /// the host opted it out of masking.
    /// </summary>
    private static void ValidateRules(List<string> problems, string topic, KafkaRedactionRules rules)
    {
        string label = "Data Studio: topic '" + Display(topic) + "'";
        HashSet<string> seenHeaders = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenAttributes = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenPaths = new(StringComparer.OrdinalIgnoreCase);
        bool seenKey = false;
        int paths = 0;
        int patterns = 0;

        foreach ((RedactionTarget target, string field, string ruleName, bool searchable) in rules.Declared)
        {
            switch (target)
            {
                case RedactionTarget.Key:
                    if (seenKey)
                    {
                        problems.Add(KafkaEngineText.RedactionKeyTwice(label));
                    }

                    seenKey = true;
                    break;

                case RedactionTarget.Header:
                    if (field.Length is < 1 or > 256 || field.Any(char.IsControl))
                    {
                        problems.Add(KafkaEngineText.RedactionHeaderNameLength(label));
                    }
                    else if (!seenHeaders.Add(field))
                    {
                        problems.Add(KafkaEngineText.RedactionHeaderTwice(label, Display(field)));
                    }

                    if (searchable && HeaderDenyList.Contains(field))
                    {
                        problems.Add(KafkaEngineText.RedactionHeaderDenied(label, Display(field)));
                    }

                    break;

                case RedactionTarget.JsonPath:
                    paths++;

                    if (!JsonPathExpression.TryParse(field, 0, out JsonPathExpression? path, out _))
                    {
                        problems.Add(KafkaEngineText.RedactionPathInvalid(label, Display(field)));
                    }
                    else if (!seenPaths.Add(path!.Text))
                    {
                        problems.Add(KafkaEngineText.RedactionPathTwice(label, Display(path.Text)));
                    }

                    break;

                case RedactionTarget.Pattern:
                    patterns++;
                    ValidatePattern(problems, label, ruleName, field);
                    break;

                default:
                    if (!AttributeNamePattern().IsMatch(field))
                    {
                        problems.Add(KafkaEngineText.RedactionAttributeNameInvalid(label));
                    }
                    else if (!seenAttributes.Add(field))
                    {
                        problems.Add(KafkaEngineText.RedactionAttributeTwice(label, Display(field)));
                    }

                    break;
            }
        }

        if (paths > MaxPathRules)
        {
            problems.Add(KafkaEngineText.TooManyPathRules(label, paths, MaxPathRules));
        }

        if (patterns > MaxPatternRules)
        {
            problems.Add(KafkaEngineText.TooManyPatterns(label, patterns, MaxPatternRules));
        }
    }

    private static void ValidatePattern(List<string> problems, string label, string ruleName, string pattern)
    {
        // The rule is named "pattern {name}"; a name the host gave is checked, and so is the number it got otherwise (which always passes).
        string name = ruleName.StartsWith("pattern ", StringComparison.Ordinal) ? ruleName["pattern ".Length..] : ruleName;

        if (!PatternNamePattern().IsMatch(name))
        {
            problems.Add(KafkaEngineText.PatternNameInvalid(label));
            return;
        }

        string shown = label + ": pattern " + name;

        switch (PayloadPatterns.TryCompile(pattern, out _))
        {
            case PayloadPatternProblem.TooLong:
                problems.Add(KafkaEngineText.PatternTooLong(shown, pattern.Length, PayloadPatterns.MaxLength));
                break;
            case PayloadPatternProblem.NotARegularExpression:
                problems.Add(KafkaEngineText.PatternNotARegularExpression(shown));
                break;
            case PayloadPatternProblem.NeedsBacktracking:
                problems.Add(KafkaEngineText.PatternNeedsBacktracking(shown));
                break;
            case PayloadPatternProblem.MatchesEmpty:
                problems.Add(KafkaEngineText.PatternMatchesEmpty(shown));
                break;
        }
    }

    private static void Range(List<string> problems, string name, TimeSpan value, TimeSpan min, TimeSpan max)
    {
        if (value < min || value > max)
        {
            problems.Add(KafkaEngineText.OptionOutOfRange(name, value, min, max));
        }
    }

    /// <summary>A name as a message shows it: bounded, so a very long one cannot flood a log.</summary>
    private static string Display(string? value) =>
        value is null ? string.Empty : value.Length > 64 ? value[..64] + "…" : value;

    [GeneratedRegex(@"\A[a-z0-9]{1,64}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AttributeNamePattern();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PatternNamePattern();
}
