using System.Reflection;
using System.Runtime.CompilerServices;

namespace DataStudio.Firebird.Tests.Conventions;

/// <summary>
/// AGENTS.md hard rule 6 for the Firebird module, compiled half: an <c>async</c> lambda converted to an <c>Action</c>, an <c>async</c> local function returning <c>void</c> or one
/// added to an event is an <c>async void</c> with different spelling, which a source scan cannot see, and the compiler turns every one of them into a <c>void</c> method carrying
/// <c>[AsyncStateMachine]</c>. (<c>NoAsyncVoidTests</c> scans the module's source text; this suite does not reference the other studios' test project's assemblies, so the compiled scan is
/// its own, in the shape of <c>KafkaNoAsyncVoidTests</c>.)
/// </summary>
public class FirebirdNoAsyncVoidTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    [Fact]
    public void No_compiled_method_in_the_firebird_assembly_is_an_async_void()
    {
        Type[] types = [.. typeof(FirebirdOptions).Assembly.GetTypes()];
        types.Should().HaveCountGreaterThan(40, "scanning nothing would pass for the wrong reason");
        types.Should().Contain(static x => x.Name == "FirebirdOverview", "the module's first component, whose events are what this rule is about");

        string[] offenders = [.. VoidAsyncMethods(types)];

        offenders.Should().BeEmpty(
            "hard rule 6: a void-returning async method (an async lambda on an Action or an event handler, or an async void local function) is an async void "
            + "with different spelling, and its exception kills the circuit. Offenders: " + string.Join(", ", offenders));
    }

    /// <summary>The anti-vacuity check: the two async void shapes are found, a <c>Func&lt;Task&gt;</c> lambda and an async <c>Task</c> method are not.</summary>
    [Fact]
    public void The_compiled_scan_finds_an_async_lambda_on_an_Action_and_an_async_void_local_function_and_ignores_a_Func_of_Task()
    {
        Type[] fixture =
        [
            .. typeof(AsyncVoidFixture).Assembly.GetTypes().Where(static x => x == typeof(AsyncVoidFixture) || x.DeclaringType == typeof(AsyncVoidFixture)),
        ];

        string[] flagged = [.. VoidAsyncMethods(fixture)];

        flagged.Should().HaveCount(2, "exactly the async lambda on an Action and the async void local function: " + string.Join(", ", flagged));
        flagged.Should().NotContain(static x => x.Contains("Fine", StringComparison.Ordinal));
    }

    private static IEnumerable<string> VoidAsyncMethods(IEnumerable<Type> types)
    {
        foreach (Type type in types)
        {
            foreach (MethodInfo method in type.GetMethods(AllDeclared))
            {
                if (method.ReturnType == typeof(void) && method.GetCustomAttribute<AsyncStateMachineAttribute>() is not null)
                {
                    yield return type.FullName + "::" + method.Name;
                }
            }
        }
    }

    /// <summary>What the compiled scan has to find (and not find). Never called.</summary>
    internal static class AsyncVoidFixture
    {
        public static Action Lambda()
        {
            Action action = async () => await Task.Yield();
            return action;
        }

        public static void LocalFunction()
        {
            async void Run() => await Task.Yield();
            Run();
        }

        public static Func<Task> Fine()
        {
            Func<Task> func = async () => await Task.Yield();
            return func;
        }

        public static async Task FineToo() => await Task.Yield();
    }
}
