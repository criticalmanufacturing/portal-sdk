using Cmf.CustomerPortal.Sdk.Common;
using Cmf.LightBusinessObjects.Infrastructure.Security.Providers;
using Moq;

namespace Common.UnitTests;

/// <summary>Checks gateway selection and credentials for the v12 transport.</summary>
public class MessageBusTests
{
    /// <summary>Preserves the advertised endpoint and gets fresh credentials on reconnect.</summary>
    /// <param name="address">WebSocket URL from portal discovery.</param>
    /// <param name="useSsl">Whether the portal uses HTTPS.</param>
    [Theory]
    [InlineData("ws://localhost:8080/messagebus", false)]
    [InlineData("wss://gateway.example.com:8443/portal/messagebus", true)]
    [InlineData("wss://gateway.example.com/messagebus", false)]
    public async Task Transport_UsesDiscoveredAddressAndRenewsAccessTokenForEachReconnect(string address, bool useSsl)
    {
        using var cancellation = new CancellationTokenSource();
        var provider = new Mock<IAuthProvider>(MockBehavior.Strict);
        var generation = 0;
        provider.Setup(auth => auth.RenewAuthentication(cancellation.Token))
            .Callback(() => generation++).Returns(Task.CompletedTask);
        provider.SetupGet(auth => auth.AccessToken).Returns(() => $"access-{generation}");

        var config = CustomerPortalClient.CreateTransportConfig(address, useSsl, provider.Object);

        Assert.Equal(address, config.MessageBusUrl);
        Assert.Equal("access-1", await config.AccessTokenCallback(cancellation.Token));
        Assert.Equal("access-2", await config.AccessTokenCallback(cancellation.Token));
        provider.Verify(auth => auth.RenewAuthentication(cancellation.Token), Times.Exactly(2));
    }

    /// <summary>Rejects missing, invalid or downgraded URLs before disclosing credentials.</summary>
    /// <param name="address">Invalid endpoint from discovery.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/messagebus")]
    [InlineData("https://portal.example.com/messagebus")]
    [InlineData("ws://portal.example.com/messagebus")]
    public void SecurePortal_RejectsInvalidGateway(string? address)
    {
        var provider = new Mock<IAuthProvider>(MockBehavior.Strict);

        Assert.Throws<InvalidOperationException>(() =>
            CustomerPortalClient.CreateTransportConfig(address, true, provider.Object));
    }

    /// <summary>Missing authentication must fail before starting the transport.</summary>
    [Fact]
    public void Transport_RequiresAuthProvider()
    {
        Assert.Throws<ArgumentNullException>(() =>
            CustomerPortalClient.CreateTransportConfig("wss://portal.example.com/messagebus", true, null!));
    }
}
