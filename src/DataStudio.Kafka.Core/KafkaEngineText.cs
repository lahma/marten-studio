using System.Globalization;

using DataStudio.Kafka.Core.Clusters;

namespace DataStudio.Kafka.Core;

/// <summary>
/// The Kafka engine's own words (D49): every sentence it says to a host that registers it (the driver refusals, the options' problems, the
/// cluster registry's refusals), every note the Settings page shows about a cluster a source did not list, and every text it renders for a page or a host's code (a record read's
/// texts, a scan's refusals and stops, the export's refusals, the record-index, correlation, estimate, pruning and window notes, and a member place's detail). A sentence is a constant, or a method
/// that composes it from values; nothing else in this assembly spells one, which <c>KafkaEngineWordsScanTests</c> holds. The type is partial, one file for each area
/// (<c>KafkaEngineText.Records.cs</c> and the others), and one baseline pins it all: <c>WordsTests_DataStudioKafkaCore</c>, beside <see cref="Catalog.KafkaAccessText" />, which words what a visitor is told of an engine error.
/// </summary>
internal static partial class KafkaEngineText
{
    /// <summary>The startup problem of a cluster with no driver.</summary>
    public const string NoDriver = "No Kafka driver is configured: call UseConfluent() (package DataStudio.Kafka.Confluent) or UseDekaf() (package DataStudio.Kafka.Dekaf).";

    /// <summary>The startup problem of options that name no cluster and no source.</summary>
    public const string ClusterRequired = "At least one Kafka cluster is required: call AddCluster.";

    /// <summary>The refusal of a registry built over a cluster source with no container to run it in.</summary>
    public const string ClusterSourceNeedsServices = "Data Studio's Kafka options name a cluster source, which needs the application's services to run.";

    /// <summary>What the Settings page says of a source that gave no sentence of its own for an answer it will complete.</summary>
    public const string SomeClustersListedAfterStart = "Some clusters are listed once the application has started.";

    /// <summary>The refusal of a second, different driver.</summary>
    /// <param name="existing">The driver already chosen.</param>
    /// <param name="requested">The driver asked for.</param>
    public static string TwoDrivers(string existing, string requested) =>
        $"Data Studio's Kafka engine already uses the {existing} driver, and {requested} was asked for as well: an application uses one Kafka driver.";

    /// <summary>The refusal of a registry whose options have problems.</summary>
    /// <param name="problems">The problems, each a sentence.</param>
    public static string OptionsNotValid(IReadOnlyList<string> problems) => "Data Studio's Kafka options are not valid: " + string.Join(" ", problems);

    /// <summary>The problem of a timeout or an interval outside its bounds.</summary>
    /// <param name="name">The option.</param>
    /// <param name="value">What the host set.</param>
    /// <param name="min">The lowest value accepted.</param>
    /// <param name="max">The highest value accepted.</param>
    public static string OptionOutOfRange(string name, TimeSpan value, TimeSpan min, TimeSpan max) =>
        string.Create(CultureInfo.InvariantCulture, $"{name} must be between {min} and {max}, but is {value}.");

    /// <summary>The problem of a scan limit that is a number outside its bounds.</summary>
    /// <param name="prefix">What precedes the name: <c>Limits.</c>.</param>
    /// <param name="name">The limit.</param>
    /// <param name="value">What the host set.</param>
    /// <param name="min">The lowest value accepted.</param>
    /// <param name="max">The highest value accepted.</param>
    public static string LimitOutOfRange(string prefix, string name, long value, long min, long max) =>
        string.Create(CultureInfo.InvariantCulture, $"{prefix}{name} must be between {min:N0} and {max:N0}, but is {value:N0}.");

    /// <summary>The problem of a scan limit that is a duration outside its bounds.</summary>
    /// <param name="prefix">What precedes the name: <c>Limits.</c>.</param>
    /// <param name="name">The limit.</param>
    /// <param name="value">What the host set.</param>
    /// <param name="min">The lowest value accepted.</param>
    /// <param name="max">The highest value accepted.</param>
    public static string LimitDurationOutOfRange(string prefix, string name, TimeSpan value, TimeSpan min, TimeSpan max) =>
        string.Create(CultureInfo.InvariantCulture, $"{prefix}{name} must be between {min} and {max}, but is {value}.");

    /// <summary>The problem of a cluster key that is not a valid one.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string ClusterKeyInvalid(string label) =>
        label + ": the key must be lower-case letters, digits and hyphens, starting with a letter or digit, at most 63 characters.";

    /// <summary>The problem of a cluster key two clusters share.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string ClusterKeyDuplicate(string label) => label + ": the key is used by more than one cluster.";

    /// <summary>The problem of a tenant id that is not a valid one.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    /// <param name="most">The most characters.</param>
    public static string TenantIdInvalid(string label, int most) =>
        label + ": a tenant id must be 1 to " + most.ToString(CultureInfo.InvariantCulture) + " characters with no control character.";

    /// <summary>The problem of a cluster whose connection names no bootstrap servers.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string NoBootstrapServers(string label) => label + ": the configuration has no bootstrap.servers.";

    /// <summary>The problem of a display name of the wrong length.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string DisplayNameLength(string label) => label + ": DisplayName must be 1 to 100 characters.";

    /// <summary>The problem of an environment name of the wrong length.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string EnvironmentLength(string label) => label + ": Environment must be 1 to 40 characters.";

    /// <summary>The problem of a cluster that declares too many consumer groups.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    /// <param name="most">The most groups.</param>
    public static string TooManyConsumerGroups(string label, int most) =>
        label + ": at most " + most.ToString(CultureInfo.InvariantCulture) + " consumer groups can be declared.";

    /// <summary>The problem of a consumer group id of the wrong length.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string ConsumerGroupIdLength(string label) => label + ": a consumer group id must be 1 to 255 characters.";

    /// <summary>The problem of a topic name that is not a valid one.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="name">The name, as a message shows it.</param>
    public static string TopicNameInvalid(string label, string name) =>
        label + " '" + name + "': the name must be 1 to 249 characters of letters, digits, '.', '_' and '-', and not '.' or '..'.";

    /// <summary>The problem of a topic description of the wrong length.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="name">The name, as a message shows it.</param>
    public static string TopicDescriptionLength(string label, string name) => label + " '" + name + "': Description must be 1 to 500 characters.";

    /// <summary>The problem of a redaction rule on the key declared twice.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    public static string RedactionKeyTwice(string label) => label + " declares a redaction rule on the key twice.";

    /// <summary>The problem of a redaction rule on a header whose name is of the wrong length.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    public static string RedactionHeaderNameLength(string label) => label + ": a redaction rule's header name must be 1 to 256 characters with no control character.";

    /// <summary>The problem of a redaction rule on one header declared twice.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="header">The header, as a message shows it.</param>
    public static string RedactionHeaderTwice(string label, string header) =>
        label + " declares a redaction rule on header '" + header + "' twice (names are compared ignoring case).";

    /// <summary>The problem of a searchable rule on a header the built-in deny-list covers.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="header">The header, as a message shows it.</param>
    public static string RedactionHeaderDenied(string label, string header) =>
        label + ": header '" + header + "' is on the built-in deny-list, which can never be searched. Remove Searchable().";

    /// <summary>The problem of a redaction path the search cannot read.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="path">The path, as a message shows it.</param>
    public static string RedactionPathInvalid(string label, string path) =>
        label + ": the redaction path '" + path + "' is not a JSON path the search can read ($.name, $.name[0], $.name[*]).";

    /// <summary>The problem of a redaction rule on one path declared twice.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="path">The path, as a message shows it.</param>
    public static string RedactionPathTwice(string label, string path) =>
        label + " declares a redaction rule on '" + path + "' twice (member names are compared ignoring case).";

    /// <summary>The problem of a redaction rule on a CloudEvents attribute whose name is not valid.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    public static string RedactionAttributeNameInvalid(string label) =>
        label + ": a redaction rule's CloudEvents attribute name must be 1 to 64 lower-case letters and digits.";

    /// <summary>The problem of a redaction rule on one CloudEvents attribute declared twice.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="attribute">The attribute, as a message shows it.</param>
    public static string RedactionAttributeTwice(string label, string attribute) =>
        label + " declares a redaction rule on CloudEvents attribute '" + attribute + "' twice.";

    /// <summary>The problem of a topic that declares too many JSON-path rules.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="count">What it declares.</param>
    /// <param name="most">The most.</param>
    public static string TooManyPathRules(string label, int count, int most) =>
        label + " declares " + count.ToString(CultureInfo.InvariantCulture) + " JSON-path redaction rules; the most is " + most.ToString(CultureInfo.InvariantCulture) + ".";

    /// <summary>The problem of a topic that declares too many patterns.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    /// <param name="count">What it declares.</param>
    /// <param name="most">The most.</param>
    public static string TooManyPatterns(string label, int count, int most) =>
        label + " declares " + count.ToString(CultureInfo.InvariantCulture) + " redaction patterns; the most is " + most.ToString(CultureInfo.InvariantCulture) + ".";

    /// <summary>The problem of a pattern whose name is not valid.</summary>
    /// <param name="label">The topic as a message labels it.</param>
    public static string PatternNameInvalid(string label) => label + ": a pattern name is 1 to 64 letters, digits, '-' or '_'.";

    /// <summary>The problem of a pattern that is too long.</summary>
    /// <param name="shown">The pattern as a message labels it.</param>
    /// <param name="length">Its length.</param>
    /// <param name="most">The most characters.</param>
    public static string PatternTooLong(string shown, int length, int most) =>
        shown + " is " + length.ToString(CultureInfo.InvariantCulture) + " characters long; the most is " + most.ToString(CultureInfo.InvariantCulture) + ".";

    /// <summary>The problem of a pattern .NET cannot read.</summary>
    /// <param name="shown">The pattern as a message labels it.</param>
    public static string PatternNotARegularExpression(string shown) => shown + " is not a regular expression .NET can read.";

    /// <summary>The problem of a pattern that cannot run without backtracking.</summary>
    /// <param name="shown">The pattern as a message labels it.</param>
    public static string PatternNeedsBacktracking(string shown) =>
        shown + " uses a construct that cannot run without backtracking (backreferences, lookarounds, atomic groups and conditionals are refused).";

    /// <summary>The problem of a pattern that matches an empty text.</summary>
    /// <param name="shown">The pattern as a message labels it.</param>
    public static string PatternMatchesEmpty(string shown) => shown + " matches an empty text, so it would mask nothing and run on every value.";

    /// <summary>The problem of a field a topic declares twice for correlation.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    public static string CorrelationFieldTwice(string where, string field) => where + " " + field + " is declared twice (names are compared ignoring case).";

    /// <summary>The problem of a topic that declares more correlation fields than the engine reads.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="total">The fields it has, the defaults included.</param>
    /// <param name="most">The most.</param>
    public static string CorrelationTooManyFields(string where, int total, int most) =>
        where + " has " + total.ToString(CultureInfo.InvariantCulture) + " fields, the defaults included; the most is " + most.ToString(CultureInfo.InvariantCulture) + ". Call WithoutDefaults() to drop the defaults.";

    /// <summary>The problem of the kind <c>trace</c> on a field that is not a header.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="grammar">The field, as a message shows it.</param>
    public static string CorrelationTraceNeedsHeader(string where, string grammar) =>
        where + " " + grammar + ": the kind 'trace' is for headers that carry a W3C trace context.";

    /// <summary>The problem of a correlation header whose name is not valid.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    public static string CorrelationHeaderNameInvalid(string where, string field) =>
        where + " " + field + ": a header name is 1 to 256 letters, digits, '.', '_' and '-'.";

    /// <summary>The problem of a correlation field on a header of the deny-list.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    public static string CorrelationHeaderDenied(string where, string field) =>
        where + " " + field + " is on the header deny-list and is never a correlation field.";

    /// <summary>The problem of a correlation CloudEvents attribute whose name is not valid.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    public static string CorrelationAttributeNameInvalid(string where, string field) =>
        where + " " + field + ": a CloudEvents attribute name is 1 to 20 lower-case letters and digits.";

    /// <summary>The problem of a correlation path the search cannot read.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    /// <param name="steps">The most steps.</param>
    public static string CorrelationPathInvalid(string where, string field, int steps) =>
        where + " " + field + ": not a JSON path the search can read ($.name, $.name[0], $.name[*], at most " + steps.ToString(CultureInfo.InvariantCulture) + " steps).";

    /// <summary>The problem of a correlation kind that is not valid.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    public static string CorrelationKindInvalid(string where, string field) =>
        where + " " + field + ": a kind is a lower-case letter then up to 39 lower-case letters, digits and '-', or 'document:' and a document type.";

    /// <summary>The problem of a correlation document type that is not valid.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    /// <param name="most">The most characters.</param>
    public static string CorrelationDocumentTypeInvalid(string where, string field, int most) =>
        where + " " + field + ": a document type is 1 to " + most.ToString(CultureInfo.InvariantCulture) + " characters with no control character.";

    /// <summary>The problem of a correlation store name of the wrong length.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    /// <param name="most">The most characters.</param>
    public static string CorrelationStoreInvalid(string where, string field, int most) =>
        where + " " + field + ": a store is 1 to " + most.ToString(CultureInfo.InvariantCulture) + " characters.";

    /// <summary>The problem of a correlation field that names both a document and a stream.</summary>
    /// <param name="where">The topic's correlation as a message labels it.</param>
    /// <param name="field">The field, as a message describes it.</param>
    public static string CorrelationDocumentAndStream(string where, string field) => where + " " + field + ": Document and Stream cannot both be called on one field.";

    /// <summary>The note of a source that threw when the registry was built.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static KafkaSourceNote SourceFailed(string exceptionType) =>
        new("clusters", "the source failed (" + exceptionType + ")", "The source failed and listed nothing (" + exceptionType + ").");

    /// <summary>The note of a source that threw when it was asked again, after the application started.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static KafkaSourceNote SourceFailedAgain(string exceptionType) =>
        new("tenant clusters", "the source failed (" + exceptionType + ")", "The source failed when it was asked again, so its tenant clusters were not listed (" + exceptionType + ").");

    /// <summary>The note of a contributed cluster that breaks a rule for clusters.</summary>
    /// <param name="problems">The problems, each a sentence.</param>
    public static KafkaSourceNote ContributedClusterBreaksRule(IReadOnlyList<string> problems) =>
        new("a cluster", "it breaks a rule for clusters", string.Join(" ", problems));

    /// <summary>The note of a tenant whose cluster was not listed.</summary>
    /// <param name="key">The cluster's key.</param>
    public static KafkaSourceNote TenantParentNotListed(string key) =>
        new("a tenant cluster", "its cluster was not listed", "Tenant clusters of '" + key + "' were not listed because that cluster was not.");

    /// <summary>The note of a contributed cluster whose key is already registered.</summary>
    /// <param name="entryKey">The entry key.</param>
    public static KafkaSourceNote ClusterKeyAlreadyRegistered(string entryKey) =>
        new("a cluster", "its key is already used", "A cluster keyed '" + entryKey + "' is already registered, so the one found was not listed.");

    /// <summary>The note a source that will complete its answer shows until it has.</summary>
    /// <param name="source">The source's name.</param>
    /// <param name="text">The source's sentence.</param>
    public static KafkaRegistryNote SourceIncomplete(string source, string text) => new(source, text, "some clusters", "the application had not started");

    /// <summary>The sentence the Settings page shows for a note, from its general words only.</summary>
    /// <param name="what">What was not listed, in general terms.</param>
    /// <param name="reason">Why, in general terms.</param>
    public static string NotListed(string what, string reason) => "Not listed: " + what + ", because " + reason + ".";
}
