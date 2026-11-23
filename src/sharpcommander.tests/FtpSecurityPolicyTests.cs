using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFTP;
using sharpcommander.FileSystems;
using Xunit;

namespace sharpcommander.tests;

/// <summary>The rules for the security of an FTP connection: secure by default, no silent downgrade, plain FTP only on purpose.</summary>
public class FtpSecurityPolicyTests
{
    [Fact]
    public void A_new_connection_is_encrypted_by_default()
    {
        Assert.Equal(FtpSecurity.Explicit, FtpSecurityPolicy.Default);
        Assert.False(FtpSecurityPolicy.IsPlain(FtpSecurityPolicy.Default));
    }

    [Theory]
    [InlineData("Explicit", FtpEncryptionMode.Explicit)]
    [InlineData("Implicit", FtpEncryptionMode.Implicit)]
    [InlineData("None", FtpEncryptionMode.None)]
    // the legacy value saved by earlier versions: TLS is required, never "TLS if the server offers it"
    [InlineData("Auto", FtpEncryptionMode.Explicit)]
    // (the type is internal to the application, so the choice is given by name)
    public void Every_choice_maps_to_exactly_one_FluentFTP_mode(string security, FtpEncryptionMode expected)
    {
        Assert.Equal(expected, FtpSecurityPolicy.ModeFor(Enum.Parse<FtpSecurity>(security)));
    }

    [Fact]
    public void No_choice_can_lead_to_the_automatic_mode_that_falls_back_to_plain_text()
    {
        foreach (var security in Enum.GetValues<FtpSecurity>())
        {
            Assert.NotEqual(FtpEncryptionMode.Auto, FtpSecurityPolicy.ModeFor(security));
        }
    }

    [Fact]
    public void Only_the_explicit_none_choice_is_plain()
    {
        foreach (var security in Enum.GetValues<FtpSecurity>())
        {
            Assert.Equal(security == FtpSecurity.None, FtpSecurityPolicy.IsPlain(security));
        }
    }

    [Fact]
    public void The_legacy_automatic_is_normalized_to_explicit_tls_and_nothing_else_changes()
    {
        Assert.Equal(FtpSecurity.Explicit, FtpSecurityPolicy.Normalize(FtpSecurity.Auto));
        Assert.Equal(FtpSecurity.None, FtpSecurityPolicy.Normalize(FtpSecurity.None));
        Assert.Equal(FtpSecurity.Implicit, FtpSecurityPolicy.Normalize(FtpSecurity.Implicit));

        var saved = new FtpConnectionInfo("ftp.example.com", 2121, "me", FtpSecurity.Auto);
        var used = FtpSecurityPolicy.Normalize(saved);
        Assert.Equal(new FtpConnectionInfo("ftp.example.com", 2121, "me", FtpSecurity.Explicit), used);
    }

    // The settings file is JSON with enum names, as AppSettings writes it
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public void A_settings_file_of_an_earlier_version_still_loads_and_does_not_keep_the_downgrade()
    {
        const string old = """{"ftpConnections":[{"host":"old.example.com","port":21,"user":"u","security":"Auto"},{"host":"plain.example.com","port":21,"user":"v","security":"None"}]}""";
        var connections = JsonSerializer.Deserialize<Dictionary<string, List<FtpConnectionInfo>>>(old, Json)!["ftpConnections"]
            .Select(FtpSecurityPolicy.Normalize).ToList();

        Assert.Equal(FtpSecurity.Explicit, connections[0].Security);
        // a plain connection that was chosen on purpose stays plain: it asks for confirmation each time it is used
        Assert.Equal(FtpSecurity.None, connections[1].Security);
    }

    [Fact]
    public void A_saved_connection_has_no_place_for_a_password()
    {
        var names = typeof(FtpConnectionInfo).GetProperties().Select(property => property.Name.ToLowerInvariant()).ToArray();
        Assert.DoesNotContain(names, name => name.Contains("pass") || name.Contains("secret") || name.Contains("token"));

        var json = JsonSerializer.Serialize(new FtpConnectionInfo("h", 21, "u", FtpSecurity.Explicit), Json).ToLowerInvariant();
        Assert.DoesNotContain("pass", json);
    }
}
