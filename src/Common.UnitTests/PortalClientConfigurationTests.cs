using Cmf.CustomerPortal.Sdk.Common;
using Cmf.LightBusinessObjects.Infrastructure.Configuration.Authentication;
using Cmf.LightBusinessObjects.Infrastructure.Configuration.Connection;
using Microsoft.Extensions.Configuration;

namespace Common.UnitTests;

/// <summary>Checks the connection and authentication modes consumed by the v12 client.</summary>
public class PortalClientConfigurationTests
{
    private readonly IConfiguration _settings = new ConfigurationManager
    {
        ["ClientConfiguration:EnvironmentUrl"] = "https://dev.example.com",
        ["ClientConfiguration:ClientId"] = "client"
    };

    /// <summary>Saved credentials select PAT authentication without manual OIDC settings.</summary>
    [Fact]
    public void SavedToken_UsesDiscoveryAndPat()
    {
        var client = CmfPortalSession.CreateClientConfiguration(_settings, "saved-token");

        Assert.Equal("https://dev.example.com/", Assert.IsType<DiscoveryConnection>(client.Connection).EnvironmentAddress);
        var authentication = Assert.IsType<PersonalAccessTokenAuthentication>(client.Authentication);
        Assert.Equal("client", authentication.ClientId);
        Assert.Equal("saved-token", authentication.SecurityAccessToken);
    }

    /// <summary>Absent credentials select interactive sign-in.</summary>
    /// <param name="token">An absent or blank login token.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void MissingToken_UsesInteractiveAuthentication(string? token)
    {
        var client = CmfPortalSession.CreateClientConfiguration(_settings, token);

        Assert.Equal("client", Assert.IsType<InteractiveAuthentication>(client.Authentication).ClientId);
    }

    /// <summary>Invalid configuration fails before authentication.</summary>
    [Fact]
    public void MissingSettings_RejectConfiguration()
    {
        _settings["ClientConfiguration:ClientId"] = null;

        Assert.Throws<ArgumentNullException>(() => CmfPortalSession.CreateClientConfiguration(null!, null));
        Assert.Throws<InvalidOperationException>(() => CmfPortalSession.CreateClientConfiguration(_settings, null));
    }
}
