using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Handlers;
using Cmf.LightBusinessObjects.Infrastructure.Security.Providers;
using Moq;

namespace Common.UnitTests.Handlers;

/// <summary>Verifies credential persistence for PAT and interactive logins.</summary>
public class LoginHandlerTests
{
    private readonly Mock<ISession> _session = new();
    private readonly Mock<IAuthProvider> _provider = new();

    private LoginHandler CreateHandler()
    {
        var configuration = PortalConfiguration.Create();
        configuration["ClientConfiguration:ClientId"] = "client";
        _session.SetupGet(session => session.Configuration).Returns(configuration);
        return new LoginHandler(_session.Object, (_, _, _) => Task.FromResult(_provider.Object));
    }

    /// <summary>PAT login does not perform interactive discovery.</summary>
    [Fact]
    public async Task Pat_SavesSuppliedTokenWithoutDiscovery()
    {
        await new LoginHandler(_session.Object).Run("supplied");

        _session.Verify(session => session.ConfigureSession("supplied"), Times.Once);
        _session.VerifyGet(session => session.Configuration, Times.Never);
    }

    /// <summary>Only the refresh token should be saved after browser login.</summary>
    [Fact]
    public async Task Interactive_SavesRefreshToken()
    {
        _provider.SetupGet(provider => provider.RefreshToken).Returns("refresh");

        await CreateHandler().Run("");

        _provider.Verify(provider => provider.Authenticate(It.IsAny<CancellationToken>()), Times.Once);
        _session.Verify(session => session.ConfigureSession("refresh"), Times.Once);
    }

    /// <summary>Do not overwrite a saved credential when authentication fails.</summary>
    /// <param name="throws">Whether the provider throws instead of returning an empty token.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Interactive_FailureDoesNotSave(bool throws)
    {
        if (throws)
        {
            _provider.Setup(provider => provider.Authenticate(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException());
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateHandler().Run(" "));

        _session.Verify(session => session.ConfigureSession(It.IsAny<string>()), Times.Never);
        _session.Verify(session => session.LogInformation(It.IsAny<string>()), Times.Never);
    }

    /// <summary>Login requires a session and a provider factory.</summary>
    [Fact]
    public void Constructor_RejectsMissingDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new LoginHandler(null!));
        Assert.Throws<ArgumentNullException>(() => new LoginHandler(_session.Object, null!));
    }
}
