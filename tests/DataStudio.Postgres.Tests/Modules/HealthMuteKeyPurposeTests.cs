using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Postgres.Tests.Modules;

/// <summary>
/// The purpose a browser's mute key is protected under is a value browsers already hold blobs of: another one would open none of
/// them, and every visitor's mutes would be lost at an upgrade. So it is pinned as a literal, against the registered service.
/// </summary>
public class HealthMuteKeyPurposeTests
{
    [Fact]
    public void The_registered_mute_keys_open_what_was_protected_under_the_purpose_browsers_hold()
    {
        EphemeralDataProtectionProvider protection = new();
        ServiceCollection services = new();
        services.AddSingleton<IDataProtectionProvider>(protection);
        services.AddDataStudio().AddPostgres();

        using ServiceProvider host = services.BuildServiceProvider();
        byte[] key = [.. Enumerable.Range(0, 32).Select(static x => (byte) x)];
        string held = Convert.ToBase64String(protection.CreateProtector("PostgresStudio.Health.MuteKeys.v1").Protect(key));

        host.GetRequiredService<HealthMuteKeys>().Open(held).Should().Equal(key);
    }
}
