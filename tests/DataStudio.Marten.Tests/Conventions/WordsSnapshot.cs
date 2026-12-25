using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Every sentence a module's words hold, as one text a baseline pins, so that a reviewer reads a change of wording as a diff (v2 step 6).
/// </summary>
/// <remarks>
/// <para>
/// A member is written as <c>[Name]</c> and its value on the lines below, in alphabetical order. A sentence composed over a parameter - a refusal
/// that names the switch that is on - is written once for each sample the caller gives, and a method that takes only plain values and returns a
/// sentence is called with every value of an enum parameter, so that each arm of its <c>switch</c> is a line of the baseline. A member whose parameters
/// are objects the scan cannot make is listed by its signature at the end, so that it cannot be missed. A plain parameter is sampled by its own name and
/// position, never by its type alone (a string is <c>&lt;label&gt;</c>, the second int of a method is not the first), so that a sentence that swaps, repeats
/// or drops an argument shows it in the baseline.
/// </para>
/// <para>
/// Linked into every fast test project that owns words, so each suite pins its own module and all of them read the same way.
/// </para>
/// </remarks>
internal static class WordsSnapshot
{
    /// <summary>
    /// The words held by an instance: the public string, bool and dictionary members, and the string methods the caller has samples for. A
    /// public member of any other kind, or a method that returns anything but a string, fails the snapshot rather than being skipped.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="samples">The arguments to call each string method with, by method name: one call per argument list.</param>
    /// <returns>The snapshot text, ending with a line feed.</returns>
    public static string OfInstance(object words, IReadOnlyDictionary<string, object?[][]> samples)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(samples);

        List<(string Name, string Value)> entries = [];

        foreach (PropertyInfo property in words.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(static x => x.Name, StringComparer.Ordinal))
        {
            object? value = property.GetValue(words);

            if (property.PropertyType == typeof(string))
            {
                entries.Add((property.Name, (string?) value ?? "(null)"));
            }
            else if (property.PropertyType == typeof(bool))
            {
                entries.Add((property.Name, ((bool) value!) ? "true" : "false"));
            }
            else if (value is IReadOnlyDictionary<string, string> dictionary)
            {
                entries.Add((property.Name, dictionary.Count == 0
                    ? "(none)"
                    : string.Join('\n', dictionary.OrderBy(static x => x.Key, StringComparer.Ordinal).Select(static x => x.Key + " = " + x.Value))));
            }
            else
            {
                throw new InvalidOperationException(
                    "The words have a property, " + property.Name + " (" + property.PropertyType.Name + "), the snapshot cannot write: a baseline that skips it would let "
                    + "a sentence move unseen. Make it a string, a bool or a dictionary of strings, or teach the snapshot to write it.");
            }
        }

        foreach (MethodInfo method in words.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                     .Where(static x => !x.IsSpecialName && x.DeclaringType != typeof(object))
                     .OrderBy(static x => x.Name, StringComparer.Ordinal))
        {
            if (method.ReturnType != typeof(string))
            {
                throw new InvalidOperationException(
                    "The words have a method, " + method.Name + ", that returns " + method.ReturnType.Name + ", which the snapshot cannot write: "
                    + "a baseline that skips it would let a sentence move unseen. Make it return the sentence, or teach the snapshot to write it.");
            }

            if (!samples.TryGetValue(method.Name, out object?[][]? calls))
            {
                throw new InvalidOperationException(
                    "The words have a method, " + method.Name + ", the snapshot has no sample for: say what to call it with, so that its sentence is pinned.");
            }

            foreach (object?[] arguments in calls)
            {
                entries.Add((
                    Signature(method.Name, arguments),
                    (string?) method.Invoke(words, arguments)
                    ?? throw new InvalidOperationException(
                        "The words have a method, " + method.Name + ", that returned null for " + Signature(method.Name, arguments) + ": a sentence is never null. "
                        + "Make it return the sentence, or the snapshot cannot pin it.")));
            }
        }

        return Write(entries, []);
    }

    /// <summary>The words of a <c>StudioText</c>: every member, and each sentence composed over a switch's name said for the module's own switch and the shell's.</summary>
    /// <param name="words">The module's <c>StudioText</c>.</param>
    /// <param name="ownReadOnlyOption">The module's own switch as a host spells it, <c>MartenOptions.ReadOnly</c>.</param>
    /// <returns>The snapshot text, ending with a line feed.</returns>
    public static string OfStudioText(object words, string ownReadOnlyOption)
    {
        object?[][] switches = [[ownReadOnlyOption], ["DataStudioOptions.ReadOnly"]];

        return OfInstance(words, new Dictionary<string, object?[][]>(StringComparer.Ordinal)
        {
            ["BrowseReadOnlyDenial"] = switches,
            ["DefinitionReadOnlyDenial"] = switches,
            ["SessionsReadOnlyDenial"] = switches,
            ["StatementsReadOnlyDenial"] = switches,
            ["EveryCapabilityOff"] = switches,
            ["ScopePolicyRefused"] = [[null], ["a thing belongs to no tenant"]],
            ["WritePolicyRefused"] = [["Example", null], ["Example", "a thing belongs to no tenant"]],
            ["DefinitionWritePolicyDenialFor"] = [["ViewDefinitions"], ["BrowseDatabase"], ["ViewDefinitions and BrowseDatabase"]],
            ["OptionName"] = [["Example"]],
            ["HostRefusedRead"] = [["42P01"]],
            ["CapabilityOption"] = [["Example"]],
            ["NoSelectPrivilegeForRole"] = [["example_role"]],
            ["SequenceNoPrivilegeForRole"] = [["example_role"]],
            ["ScopeReadRefused"] = [["42501"]],
            ["RelationshipsReadRefusedWithheld"] = [["42501"]],
            ["ForeignTableRowsDenial"] = [["fdw_server"], [null]],
            ["PartitionedPagingNote"] = [["ctid"]],
            ["CheckTitle"] = [["S02", "Title of the check"], ["T01", "Title of the check"]],
        });
    }

    /// <summary>The words held by a static class: its string constants and properties, and the string methods that take plain values.</summary>
    /// <param name="type">The class.</param>
    /// <param name="objects">The values to call a method with for a parameter that is an object, by its type, or <see langword="null" /> for one the caller cannot make.</param>
    /// <param name="render">
    /// How to write what a method returns when it is not a string (a note a page shows is a record of three sentences), or <see langword="null" />
    /// for a result the caller cannot write, which fails the snapshot as any other member it cannot write.
    /// </param>
    /// <returns>The snapshot text, ending with a line feed.</returns>
    public static string OfStatic(Type type, Func<Type, object?[]?>? objects = null, Func<object, string?>? render = null)
    {
        ArgumentNullException.ThrowIfNull(type);

        List<(string Name, string Value)> entries = [];
        List<string> skipped = [];

        foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Static).OrderBy(static x => x.Name, StringComparer.Ordinal))
        {
            if (field.FieldType == typeof(string))
            {
                entries.Add((field.Name, (string) (field.IsLiteral ? field.GetRawConstantValue()! : field.GetValue(null)!)));
            }
            else if (!(field.IsLiteral && field.FieldType == typeof(int)))
            {
                // A numeric constant is a limit the sentences are built over, not a sentence; anything else is a member the snapshot cannot write.
                throw new InvalidOperationException(
                    "The words have a field, " + field.Name + " (" + field.FieldType.Name + "), the snapshot cannot write: a baseline that skips it would let "
                    + "a sentence move unseen. Make it a string, or teach the snapshot to write it.");
            }
        }

        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Static).OrderBy(static x => x.Name, StringComparer.Ordinal))
        {
            if (property.PropertyType != typeof(string))
            {
                throw new InvalidOperationException(
                    "The words have a property, " + property.Name + " (" + property.PropertyType.Name + "), the snapshot cannot write: a baseline that skips it "
                    + "would let a sentence move unseen. Make it a string, or teach the snapshot to write it.");
            }

            entries.Add((property.Name, (string) property.GetValue(null)!));
        }

        foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .Where(static x => !x.IsSpecialName)
                     .OrderBy(static x => x.Name, StringComparer.Ordinal).ThenBy(static x => x.GetParameters().Length))
        {
            if (method.ReturnType != typeof(string) && render is null)
            {
                throw new InvalidOperationException(
                    "The words have a method, " + method.Name + ", that returns " + method.ReturnType.Name + ", which the snapshot cannot write: "
                    + "a baseline that skips it would let a sentence move unseen. Make it return the sentence, or teach the snapshot to write it.");
            }

            IReadOnlyList<object?[]>? calls = CallsFor(method, objects);

            if (calls is null)
            {
                skipped.Add(method.Name + "(" + string.Join(", ", method.GetParameters().Select(static x => x.ParameterType.Name + " " + x.Name)) + ")");
                continue;
            }

            foreach (object?[] arguments in calls)
            {
                string value;

                try
                {
                    object result = method.Invoke(null, arguments)
                        ?? throw new InvalidOperationException(
                            "The words have a method, " + method.Name + ", that returned null for " + Signature(method.Name, arguments) + ": a sentence is never null. "
                            + "Make it return the sentence, or the snapshot cannot pin it.");

                    value = result as string
                        ?? render?.Invoke(result)
                        ?? throw new InvalidOperationException(
                            "The words have a method, " + method.Name + ", that returns " + method.ReturnType.Name + ", which the snapshot cannot write: "
                            + "a baseline that skips it would let a sentence move unseen. Make it return the sentence, or teach the snapshot to write it.");
                }
                catch (TargetInvocationException exception)
                {
                    value = "(throws " + exception.InnerException?.GetType().Name + ")";
                }

                entries.Add((Signature(method.Name, arguments), value));
            }
        }

        return Write(entries, skipped);
    }

    private static string Signature(string name, object?[] arguments) =>
        arguments.Length == 0 ? name : name + "(" + string.Join(", ", arguments.Select(Show)) + ")";

    private static string Show(object? argument) => argument switch
    {
        null => "null",
        string text => "\"" + text + "\"",
        bool flag => flag ? "true" : "false",
        IEnumerable list when argument is not string => "[" + string.Join(", ", list.Cast<object?>().Select(Show)) + "]",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => argument.ToString() ?? string.Empty,
    };

    /// <summary>
    /// What to call a method with, or <see langword="null" /> when a parameter is an object the snapshot cannot make: the plain values of each
    /// parameter, and for an enum each of its values, one call per combination of the enum's.
    /// </summary>
    private static List<object?[]>? CallsFor(MethodInfo method, Func<Type, object?[]?>? objects)
    {
        List<object?[]> calls = [[]];
        ParameterInfo[] parameters = method.GetParameters();

        for (int index = 0; index < parameters.Length; index++)
        {
            ParameterInfo parameter = parameters[index];

            // The position of this parameter among the method's parameters of its own type (a nullable counts as its underlying type), so that the
            // second int of a method is not the first one's sample: a sentence that says one where it means the other shows in the baseline.
            Type own = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
            int position = parameters.Take(index).Count(x => (Nullable.GetUnderlyingType(x.ParameterType) ?? x.ParameterType) == own);

            object?[]? values = ValuesOf(parameter, position, objects);

            if (values is null)
            {
                return null;
            }

            calls = [.. calls.SelectMany(prefix => values.Select(value => (object?[]) [.. prefix, value]))];
        }

        return calls;
    }

    private static object?[]? ValuesOf(ParameterInfo parameter, int position, Func<Type, object?[]?>? objects)
    {
        Type type = parameter.ParameterType;
        Type? underlying = Nullable.GetUnderlyingType(type);

        if (underlying is not null)
        {
            return ValuesOf(parameter, underlying, position, objects) is { } inner ? [null, .. inner] : null;
        }

        return ValuesOf(parameter, type, position, objects);
    }

    private static object?[]? ValuesOf(ParameterInfo parameter, Type type, int position, Func<Type, object?[]?>? objects)
    {
        if (type.IsEnum)
        {
            return [.. Enum.GetValues(type).Cast<object?>()];
        }

        if (type == typeof(string))
        {
            return ["<" + parameter.Name + ">"];
        }

        if (type == typeof(int))
        {
            return [Nth(position, 3, 5, 7, 11, 13, 17)];
        }

        if (type == typeof(long))
        {
            return [Nth(position, 1234L, 5678L, 9012L, 3456L)];
        }

        if (type == typeof(bool))
        {
            return [false, true];
        }

        if (type == typeof(DateTimeOffset))
        {
            return [Nth(position, new DateTimeOffset(2026, 11, 2, 6, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 2, 7, 30, 0, TimeSpan.Zero))];
        }

        if (type == typeof(TimeSpan))
        {
            return [Nth(position, TimeSpan.FromMinutes(90), TimeSpan.FromSeconds(45), TimeSpan.FromHours(2))];
        }

        if (type == typeof(IReadOnlyList<string>) || type == typeof(IEnumerable<string>))
        {
            return [new[] { "<" + parameter.Name + "> 1", "<" + parameter.Name + "> 2" }];
        }

        return objects?.Invoke(type);
    }

    /// <summary>The sample for the parameter at <paramref name="position" /> among those of its type; a method with more of a type than there are samples must be given one.</summary>
    private static T Nth<T>(int position, params T[] samples) =>
        position < samples.Length
            ? samples[position]
            : throw new InvalidOperationException(
                "A words method has more parameters of type " + typeof(T).Name + " than the snapshot has distinct samples (" + samples.Length + "): add one, so that the "
                + "sentence's placeholders stay told apart.");

    private static string Write(List<(string Name, string Value)> entries, List<string> skipped)
    {
        StringBuilder text = new();

        foreach ((string name, string value) in entries)
        {
            text.Append('[').Append(name).Append("]\n").Append(value.Replace("\r\n", "\n", StringComparison.Ordinal)).Append("\n\n");
        }

        if (skipped.Count > 0)
        {
            text.Append("[Not snapshotted: parameters that are objects]\n").Append(string.Join('\n', skipped)).Append("\n\n");
        }

        return text.ToString().TrimEnd('\n') + "\n";
    }
}
