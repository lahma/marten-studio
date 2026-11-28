using DataStudio.Kafka.Confluent;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Registration;

/// <summary>
/// <c>UseConfluent</c> and <c>AddCluster</c> refuse Confluent.Kafka 3 and later with one sentence that names the way out (#103). The refusal is driven through the guard's seam,
/// because this test host runs the one Confluent.Kafka the build restored, which is 2.
/// </summary>
public class ConfluentClientGuardTests
{
    private const string Own = "2.0.2";

    [Fact]
    public void The_Confluent_Kafka_this_build_restored_passes_and_so_does_the_registration()
    {
        typeof(global::Confluent.Kafka.IProducer<,>).Assembly.GetName().Version!.Major.Should().BeLessThan(ConfluentClientGuard.FirstUnsupportedMajor);

        FluentActions.Invoking(ConfluentClientGuard.Ensure).Should().NotThrow();
        FluentActions.Invoking(() => new ServiceCollection().AddDataStudio().AddKafka()).Should().NotThrow();
    }

    [Theory]
    [InlineData("2.14.0.0")]
    [InlineData("2.16.0.0")]
    [InlineData("2.99.0.0")]
    [InlineData("1.9.2.0")]
    public void Confluent_Kafka_2_and_below_pass(string loaded)
    {
        FluentActions.Invoking(() => ConfluentClientGuard.Ensure(Version.Parse(loaded), Own)).Should().NotThrow();
    }

    [Fact]
    public void An_assembly_with_no_version_is_not_refused()
    {
        FluentActions.Invoking(() => ConfluentClientGuard.Ensure(null, Own)).Should().NotThrow();
    }

    [Theory]
    [InlineData("3.0.0.0", "3.0.0")]
    [InlineData("4.4.0.0", "4.4.0")]
    [InlineData("4.4.1.2", "4.4.1")]
    public void Confluent_Kafka_3_and_later_are_refused_with_the_sentence(string loaded, string shown)
    {
        FluentActions.Invoking(() => ConfluentClientGuard.Ensure(Version.Parse(loaded), Own))
            .Should().Throw<InvalidOperationException>()
            .WithMessage(
                $"Data Studio {Own} reads Kafka with Confluent.Kafka 2, and this application uses Confluent.Kafka {shown}, a different client under the same package id. " +
                "Keep Confluent.Kafka 2 for this Data Studio.");
    }

    /// <summary>Every public method that chooses the driver (<c>UseConfluent</c> and both <c>AddCluster</c> overloads); <c>OAuthBearerTokenRefresh</c> chooses nothing and runs the version guard only.</summary>
    public static TheoryData<System.Reflection.MethodInfo> DriverChoosingEntryPoints()
    {
        System.Reflection.MethodInfo[] all = [.. typeof(KafkaConfluentExtensions).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)];
        System.Reflection.MethodInfo[] choosing = [.. all.Where(static x => x.Name != nameof(KafkaConfluentExtensions.OAuthBearerTokenRefresh))];

        choosing.Should().HaveCount(3, "UseConfluent and both AddCluster overloads");

        TheoryData<System.Reflection.MethodInfo> data = [];

        foreach (System.Reflection.MethodInfo method in choosing)
        {
            data.Add(method);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(DriverChoosingEntryPoints))]
    public void Both_guards_run_before_the_body_that_names_the_engines_internals(System.Reflection.MethodInfo entry)
    {
        List<System.Reflection.MethodBase> calls = Calls(entry);
        int version = calls.FindIndex(static x => x.DeclaringType == typeof(KafkaConfluentVersionGuard) && x.Name == nameof(KafkaConfluentVersionGuard.Ensure));
        int client = calls.FindIndex(static x => x.DeclaringType == typeof(ConfluentClientGuard) && x.Name == nameof(ConfluentClientGuard.Ensure));
        int body = calls.FindIndex(static x => x.DeclaringType == typeof(KafkaConfluentExtensions));

        version.Should().BeGreaterThanOrEqualTo(0, "the engine's own build is checked first");
        client.Should().BeGreaterThan(version, "and then the client's");
        body.Should().BeGreaterThan(client, "before the body that names the engine's internals runs");
    }

    /// <summary>The methods an entry point calls, in IL order: a <c>call</c> (0x28) and its token, resolved or skipped when the byte is no instruction.</summary>
    private static List<System.Reflection.MethodBase> Calls(System.Reflection.MethodInfo method)
    {
        byte[] il = method.GetMethodBody()!.GetILAsByteArray()!;
        List<System.Reflection.MethodBase> calls = [];

        for (int i = 0; i < il.Length - 4; i++)
        {
            if (il[i] != 0x28)
            {
                continue;
            }

            try
            {
                calls.Add(method.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1))!);
                i += 4;
            }
            catch (ArgumentException)
            {
            }
        }

        return calls;
    }
}
