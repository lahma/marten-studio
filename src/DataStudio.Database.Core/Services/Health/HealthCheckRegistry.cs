using System.Reflection;
using System.Text.RegularExpressions;

using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services.Health;

/// <summary>One check, ready to run: its metadata, its single, stateless instance, and the sources it runs against.</summary>
/// <param name="Info">What its attribute says.</param>
/// <param name="Check">The instance every sweep uses.</param>
/// <param name="SourceKinds">
/// The kinds of source it runs against, or <see langword="null" /> for every kind - from the descriptor's
/// <see cref="DiagnosticsDescriptor.HealthCheckAssemblies" /> entry that found it.
/// </param>
internal sealed record HealthCheckDescriptor(HealthCheckInfo Info, IHealthCheck Check, IReadOnlySet<StudioSourceKind>? SourceKinds = null)
{
    /// <summary>
    /// Whether it runs against a source of <paramref name="kind" />. A check that does not is not run and has no row - it
    /// reads a kind of source this one is not, and a sweep of it would only ever be a "could not check".
    /// </summary>
    /// <param name="kind">The swept source's kind.</param>
    public bool RunsAgainst(StudioSourceKind kind) => SourceKinds is null || SourceKinds.Contains(kind);
}

/// <summary>
/// Every health check of one module, found by reflection: adding a check is adding its class. A module derives its own registry, which
/// names its <see cref="HealthAreaTable" />.
/// </summary>
/// <remarks>
/// <para>
/// A check is a concrete class implementing <see cref="IHealthCheck" /> - in practice deriving from
/// <see cref="HealthCheck{TFacts,TContext,TEvaluation}" /> - with an attribute derived from <see cref="HealthCheckAttributeBase" /> and a
/// parameterless constructor. Nothing lists them, so there is nothing a later packet edits to add one; the conventions
/// tests and <see cref="Problems(IReadOnlyList{Type}, HealthAreaTable, IStudioRuntime?)" /> hold every one to the same rules instead: a
/// well-formed code whose letter is its area's, unique, a title, no instance state, and a required feature that is in the probe
/// table.
/// </para>
/// <para>
/// Singleton, and built on first use. A registry that finds a problem refuses to build rather than running
/// some of the checks - a duplicate code would make one check's findings mute the other's - and the
/// conventions test is what makes sure that never reaches a host.
/// </para>
/// <para>
/// <b>Where the checks come from is the module's.</b> A module builds its registry from the descriptor's
/// <see cref="DiagnosticsDescriptor.HealthCheckAssemblies" /> and resolves a check's <c>RequiresFeature</c> against its runtime
/// (<see cref="IStudioRuntime" />). A check found in a module's own assembly reads its sources through that module's extension members,
/// so the module offers it only its own.
/// </para>
/// <para>
/// <b>Which sources a check runs against is the descriptor's too.</b> Each entry of
/// <see cref="DiagnosticsDescriptor.HealthCheckAssemblies" /> names the source kinds its checks are offered
/// (<see cref="HealthCheckDescriptor.SourceKinds" />), and the sweep runs a check only against a source of one of them: a
/// module's own check, which reads the source through that module's types, never meets another module's source - no row,
/// rather than a "could not check" one. A check found by several entries - while a shared engine and a module share an
/// assembly - runs only against a kind every one of them admits.
/// </para>
/// </remarks>
internal partial class HealthRegistry
{
    /// <summary>A registry of exactly these checks, whose codes and areas are those of <paramref name="areas" />.</summary>
    /// <param name="areas">The module's areas.</param>
    /// <param name="checks">The check classes, each with the kinds of source it runs against.</param>
    /// <param name="runtime">The runtime their <c>RequiresFeature</c> is resolved against.</param>
    /// <param name="titleOf">
    /// The module's own title of a check, given its code and its attribute's title, or <see langword="null" /> for the attributes' titles.
    /// </param>
    /// <exception cref="InvalidOperationException">One of the checks breaks a rule; the message lists every problem.</exception>
    protected HealthRegistry(
        HealthAreaTable areas,
        IReadOnlyList<(Type Type, IReadOnlySet<StudioSourceKind>? SourceKinds)> checks,
        IStudioRuntime runtime,
        Func<string, string, string>? titleOf = null)
    {
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(checks);

        IReadOnlyList<string> problems = Problems([.. checks.Select(static x => x.Type)], areas, runtime);

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "Data Studio's health checks are not well-formed: " + string.Join(" | ", problems));
        }

        All =
        [
            .. checks
                .Select(check => new HealthCheckDescriptor(
                    Describe(check.Type, runtime, titleOf), (IHealthCheck) Activator.CreateInstance(check.Type)!, check.SourceKinds))
                .OrderBy(static x => x.Info.AreaInfo.Order)
                .ThenBy(static x => x.Info.Code, StringComparer.Ordinal),
        ];
    }

    /// <summary>Every check, by area and then code.</summary>
    public IReadOnlyList<HealthCheckDescriptor> All { get; }

    /// <summary>
    /// Every concrete check class in <paramref name="entries" />' assemblies, each once, with the source kinds every entry
    /// that found it admits (<see langword="null" /> when every one admits every kind).
    /// </summary>
    /// <param name="entries">A descriptor's <see cref="DiagnosticsDescriptor.HealthCheckAssemblies" />.</param>
    internal static IReadOnlyList<(Type Type, IReadOnlySet<StudioSourceKind>? SourceKinds)> DiscoverAll(
        IEnumerable<StudioHealthCheckAssembly> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        Dictionary<Type, IReadOnlySet<StudioSourceKind>?> found = [];
        List<Type> order = [];

        foreach (StudioHealthCheckAssembly entry in entries)
        {
            foreach (Type type in Discover(entry.Assembly))
            {
                if (!found.TryGetValue(type, out IReadOnlySet<StudioSourceKind>? kinds))
                {
                    order.Add(type);
                    found[type] = entry.SourceKinds;
                }
                else if (entry.SourceKinds is { } narrower)
                {
                    found[type] = kinds is null ? narrower : kinds.Where(narrower.Contains).ToHashSet();
                }
            }
        }

        return [.. order.Select(type => (type, found[type]))];
    }

    /// <summary>The check with <paramref name="code" />, or <see langword="null" />.</summary>
    public HealthCheckDescriptor? Find(string code) =>
        All.FirstOrDefault(x => string.Equals(x.Info.Code, code, StringComparison.Ordinal));

    /// <summary>
    /// Whether any check of <paramref name="tier" /> runs against a source of <paramref name="sourceKind" /> - what decides
    /// whether a button is offered.
    /// </summary>
    /// <param name="tier">The tier.</param>
    /// <param name="sourceKind">The kind of source the page is about.</param>
    public bool HasTier(HealthCostTier tier, StudioSourceKind sourceKind) =>
        All.Any(x => x.Info.Tier == tier && x.RunsAgainst(sourceKind));

    /// <summary>Every concrete check class in <paramref name="assembly" />.</summary>
    internal static IReadOnlyList<Type> Discover(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        return
        [
            .. assembly.GetTypes()
                .Where(static x => x is { IsClass: true, IsAbstract: false } && typeof(IHealthCheck).IsAssignableFrom(x))
                .OrderBy(static x => x.FullName, StringComparer.Ordinal),
        ];
    }

    /// <summary>The metadata of one check class. It must carry the attribute.</summary>
    /// <param name="checkType">The check class.</param>
    /// <param name="runtime">The runtime its <c>RequiresFeature</c> is resolved against, or <see langword="null" /> for none.</param>
    /// <param name="titleOf">
    /// The module's own title of a check, or <see langword="null" /> for the attribute's. The docs heading is the attribute's title
    /// either way (<see cref="HealthCheckInfo.DocsTitle" />).
    /// </param>
    internal static HealthCheckInfo Describe(Type checkType, IStudioRuntime? runtime, Func<string, string, string>? titleOf)
    {
        ArgumentNullException.ThrowIfNull(checkType);
        runtime ??= NoStudioRuntime.Instance;

        HealthCheckAttributeBase attribute = checkType.GetCustomAttribute<HealthCheckAttributeBase>()
            ?? throw new InvalidOperationException(checkType.FullName + " has no [HealthCheck] attribute.");

        return new HealthCheckInfo(
            attribute.Code,
            attribute.AreaInfo,
            attribute.Tier,
            attribute.Gate,
            titleOf?.Invoke(attribute.Code, attribute.Title) ?? attribute.Title,
            attribute.RequiresFeature is { } feature ? runtime.FindFeature(feature) : null,
            checkType)
        {
            Variants = [.. attribute.Variants ?? []],
            Reads = attribute.Reads,
            DocsTitle = attribute.Title,
        };
    }

    /// <summary>
    /// What is wrong with one finding of a check, one sentence each - empty when it is fine: a variant the check does not
    /// list (<see cref="HealthCheckAttributeBase.Variants" />), which a host keying its wording on the code and the variant
    /// would have no row for; or no variant from a check that lists some, so that a variant is <see langword="null" />
    /// exactly for a check with one kind of finding (API design §1.10, the diagnostics API's finding variant).
    /// </summary>
    /// <remarks>
    /// The sweep refuses a verdict that has one - that check's "could not check" row, like any broken verdict - and an
    /// evaluator test asserts it over every finding it makes, so a check cannot be born speaking a variant it never
    /// declared.
    /// </remarks>
    /// <param name="info">The check's metadata.</param>
    /// <param name="finding">One of its findings.</param>
    internal static IReadOnlyList<string> FindingProblems(HealthCheckInfo info, HealthFinding finding)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(finding);

        if (finding.Variant is not { } variant)
        {
            return info.Variants.Count == 0
                ? []
                : [info.Code + " made a finding with no variant, but lists its kinds of finding (" + string.Join(", ", info.Variants) + "); every finding of such a check names its kind."];
        }

        if (info.Variants.Count == 0)
        {
            return [info.Code + " made a finding of variant '" + variant + "', but lists no variants; a check with fixed kinds of finding lists them in [HealthCheck(Variants = ...)]."];
        }

        return info.Variants.Contains(variant, StringComparer.Ordinal)
            ? []
            : [info.Code + " made a finding of variant '" + variant + "', which is not one of its variants (" + string.Join(", ", info.Variants) + "); a variant is frozen per code."];
    }

    /// <summary>
    /// Everything wrong with a set of check classes, one sentence each - empty when they are fine.
    /// </summary>
    /// <remarks>
    /// The rules the registry refuses to build without, and the conventions test asserts over the real
    /// assembly with an anti-vacuity theory over made-up ones: each one names a mistake that would otherwise be
    /// silent - a duplicate code muting another check, a check whose area and code disagree landing in the
    /// wrong docs file, a field carrying one sweep's state into another's.
    /// </remarks>
    /// <param name="checkTypes">The check classes.</param>
    /// <param name="areas">The module's areas, which a code's letter and its attribute's area must agree with.</param>
    /// <param name="runtime">
    /// The runtime whose probe table a required feature must be in, or <see langword="null" /> for none - in which no
    /// feature is, so a check that requires one is a problem.
    /// </param>
    internal static IReadOnlyList<string> Problems(IReadOnlyList<Type> checkTypes, HealthAreaTable areas, IStudioRuntime? runtime)
    {
        ArgumentNullException.ThrowIfNull(checkTypes);
        ArgumentNullException.ThrowIfNull(areas);
        runtime ??= NoStudioRuntime.Instance;

        List<string> problems = [];
        Dictionary<string, string> codes = new(StringComparer.Ordinal);

        foreach (Type type in checkTypes)
        {
            string name = type.FullName ?? type.Name;

            if (!typeof(IHealthCheck).IsAssignableFrom(type) || type.IsAbstract)
            {
                problems.Add(name + " is not a concrete IHealthCheck.");
                continue;
            }

            if (!IsHealthCheckOfFacts(type))
            {
                problems.Add(name + " implements IHealthCheck without deriving from HealthCheck<TFacts>, which is what keeps its gatherer and its evaluator apart.");
            }

            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                problems.Add(name + " has no parameterless constructor; a check takes what it needs from its context, never from a constructor.");
            }

            FieldInfo[] state = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (state.Length > 0)
            {
                problems.Add(name + " holds instance state (" + string.Join(", ", state.Select(static x => x.Name))
                    + "); one instance serves every sweep, so a check is stateless and remembers through its samples.");
            }

            HealthCheckAttributeBase? attribute = type.GetCustomAttribute<HealthCheckAttributeBase>();
            if (attribute is null)
            {
                problems.Add(name + " has no [HealthCheck] attribute.");
                continue;
            }

            string code = attribute.Code;

            if (!areas.IsCode(code))
            {
                problems.Add(name + "'s code '" + code + "' is not a letter and two digits.");
            }
            else if (areas.Of(code[0]) != attribute.AreaInfo)
            {
                problems.Add(name + "'s code " + code + " is in area " + areas.Of(code[0])!.Name
                    + " but the attribute says " + attribute.AreaInfo.Name + ".");
            }

            if (codes.TryGetValue(code, out string? first))
            {
                problems.Add("The code " + code + " is used by both " + first + " and " + name + ".");
            }
            else
            {
                codes[code] = name;
            }

            if (string.IsNullOrWhiteSpace(attribute.Title))
            {
                problems.Add(name + " has no title, which is also its docs heading.");
            }

            if (attribute.RequiresFeature is { } feature && runtime.FindFeature(feature) is null)
            {
                problems.Add(name + " requires feature '" + feature + "', which is not in the probe table of the studio's runtime.");
            }

            if (attribute.Tier == HealthCostTier.Statements && attribute.Gate != HealthGate.Activity)
            {
                problems.Add(name + " reads statements (tier 3) and is not behind the activity gate.");
            }

            string[] variants = attribute.Variants ?? [];

            foreach (string variant in variants.Where(static x => x is null || !VariantShape().IsMatch(x)))
            {
                problems.Add(name + "'s variant '" + variant + "' is not lower-case words joined by hyphens.");
            }

            foreach (string twice in variants.Where(static x => x is not null).GroupBy(static x => x, StringComparer.Ordinal).Where(static x => x.Count() > 1).Select(static x => x.Key))
            {
                problems.Add(name + " lists the variant '" + twice + "' twice; each kind of finding is one variant.");
            }
        }

        return problems;
    }

    private static bool IsHealthCheckOfFacts(Type type)
    {
        for (Type? current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(HealthCheck<,,>))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex VariantShape();
}
