using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Microsoft.Extensions.Configuration;
using Moq;

namespace Common.UnitTests;

/// <summary>Checks portal routing for existing and discovery-based configurations.</summary>
public class PortalEndpointTests
{
    /// <summary>Existing pipeline overrides must not fall through to the packaged portal.</summary>
    [Fact]
    public void Resolve_LegacyHostOverridesPackagedUrl()
    {
        var settings = PortalConfiguration.Create(false);
        settings["ClientConfiguration:EnvironmentUrl"] = "https://production.example.com";
        settings["ClientConfiguration:HostAddress"] = "localhost:8080";

        Assert.Equal("http://localhost:8080/", PortalEndpoint.Resolve(settings).AbsoluteUri);
    }

    /// <summary>Both entity links preserve the environment path and port.</summary>
    [Fact]
    public void EntityLinks_UseTheSamePortalBase()
    {
        var settings = new ConfigurationManager { ["ClientConfiguration:EnvironmentUrl"] = "https://qa.example.com:8443/portal/" };
        var session = new Mock<ISession>();
        session.SetupGet(current => current.Configuration).Returns(settings);

        var link = InfrastructureCreationService.GetInfrastructureUrl(session.Object, new CustomerInfrastructure { Id = 42 });
        Utils.LogCustomerEnvironmentUrl("View", session.Object, new CustomerEnvironment { Id = 10 });

        Assert.Equal("https://qa.example.com:8443/portal/Entity/CustomerInfrastructure/42", link);
        session.Verify(current => current.LogInformation("View https://qa.example.com:8443/portal/Entity/CustomerEnvironment/10/View/Installation"));
    }

    /// <summary>Rejects missing or unsafe portal base addresses.</summary>
    /// <param name="address">Configured environment URL.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("relative")]
    [InlineData("file:///local")]
    [InlineData("https://user@example.com")]
    [InlineData("https://example.com?token=invalid")]
    [InlineData("https://example.com/#fragment")]
    public void Resolve_RejectsInvalidAddresses(string? address)
    {
        var settings = new ConfigurationManager { ["ClientConfiguration:EnvironmentUrl"] = address };

        Assert.Throws<InvalidOperationException>(() => PortalEndpoint.Resolve(settings));
    }
}
