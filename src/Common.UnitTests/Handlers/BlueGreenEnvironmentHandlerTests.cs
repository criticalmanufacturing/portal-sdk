using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Orchestration.CustomerEnvironmentManagement.OutputObjects;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Handlers;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.Foundation.Common.Base;
using Cmf.Foundation.Common.Licenses.Enums;
using Moq;
using System.IO.Abstractions.TestingHelpers;

namespace Common.UnitTests.Handlers;

public class BlueGreenEnvironmentHandlerTests
{
    private readonly Mock<ICustomerEnvironmentServices> services = new();
    private readonly Mock<IEnvironmentDeploymentHandler> monitor = new();
    private readonly CustomerEnvironment blue = new() { Id = 10, Name = "blue", Parameters = "original" };
    private readonly CustomerEnvironment green = new()
    {
        Id = 20, Name = "blue", DeploymentTarget = "KubernetesRemoteTarget", Status = DeploymentStatus.NotDeployed,
        Parameters = "inherited"
    };
    private readonly FileInfo file = new("greenparams.json");
    private readonly NewEnvironmentHandler handler;

    public BlueGreenEnvironmentHandlerTests()
    {
        var session = Mock.Of<ISession>();
        var client = new Mock<ICustomerPortalClient>();
        var files = new MockFileSystem();
        files.AddFile(file.FullName, new MockFileData("""{"DATABASE_ONLINE_MSSQL_ADDRESS":"#{server}#"}"""));
        services.Setup(service => service.GetCustomerEnvironment("blue")).ReturnsAsync(blue);
        services.Setup(service => service.PreviewBlueGreenInstallation(10))
            .ReturnsAsync(new PreviewBlueGreenInstallationOutput { SourceVersionId = "10" });
        services.Setup(service => service.PrepareBlueGreenInstallation(10, 10, It.IsAny<Guid>()))
            .ReturnsAsync(new PrepareBlueGreenInstallationOutput { VersionId = "20" });
        client.Setup(portal => portal.GetCustomerEnvironmentById(20, 0)).ReturnsAsync(green);
        monitor.Setup(deployment => deployment.Handle(false, It.IsAny<CustomerEnvironment>(),
                DeploymentTarget.KubernetesRemoteTarget, null!, 60, 5, It.IsAny<Func<Task>>(), It.IsAny<Func<Task<bool>>>()))
            .Returns((bool interactive, CustomerEnvironment environment, DeploymentTarget? target, DirectoryInfo output,
                double? timeout, double? idleTimeout, Func<Task> start, Func<Task<bool>> ready) => start());
        var staging = new BlueGreenEnvironmentHandler(session, client.Object, services.Object, monitor.Object);
        handler = new NewEnvironmentHandler(client.Object, session, files, Mock.Of<IEnvironmentUtilities>(),
            monitor.Object, services.Object, Mock.Of<ILicenseServices>(), staging);
    }

    private Task Deploy(FileInfo? parameters) => handler.Run("blue", parameters!, EnvironmentType.Development,
        null!, [], null!, null, null!, ["server=green-sql"], false, null!, null!, false, false, 60, 5, false, false, blueGreen: true);

    [Fact]
    public async Task Deploy_WhenNameResolvesToDraft_UsesPreviewedBlueAndDeploysOnlyNewCandidate()
    {
        var draft = new CustomerEnvironment { Id = 15, Name = "blue", Status = DeploymentStatus.NotDeployed };
        services.Setup(service => service.GetCustomerEnvironment("blue")).ReturnsAsync(draft);
        services.Setup(service => service.PreviewBlueGreenInstallation(15))
            .ReturnsAsync(new PreviewBlueGreenInstallationOutput { SourceVersionId = "2612220000010000021" });
        services.Setup(service => service.PrepareBlueGreenInstallation(15, 2612220000010000021, It.IsAny<Guid>()))
            .ReturnsAsync(new PrepareBlueGreenInstallationOutput { VersionId = "20" });

        await Deploy(null);

        services.Verify(service => service.DeployBlueGreenCandidate(green), Times.Once);
        services.Verify(service => service.UpdateEnvironment(draft), Times.Never);
    }

    [Theory]
    [InlineData(null, "Wait for the current deployment to finish.")]
    [InlineData("invalid", null)]
    [InlineData("0", null)]
    public async Task Deploy_WhenPreviewUnavailable_DoesNotPrepare(string? source, string? reason)
    {
        services.Setup(service => service.PreviewBlueGreenInstallation(10))
            .ReturnsAsync(new PreviewBlueGreenInstallationOutput { SourceVersionId = source, UnavailableReason = reason });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Deploy(file));

        Assert.Contains(reason ?? "active Blue version", error.Message);
        services.Verify(service => service.PrepareBlueGreenInstallation(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task Deploy_WithParameters_MergesTokensIntoGreenAndDeploysSavedVersion()
    {
        var saved = new CustomerEnvironment { Id = green.Id, DeploymentTarget = green.DeploymentTarget };
        services.Setup(service => service.UpdateEnvironment(green)).ReturnsAsync(saved);

        await Deploy(file);

        Assert.Equal("original", blue.Parameters);
        Assert.Equal("""{"DATABASE_ONLINE_MSSQL_ADDRESS":"green-sql"}""", green.Parameters);
        services.Verify(service => service.UpdateEnvironment(green), Times.Once);
        services.Verify(service => service.DeployBlueGreenCandidate(saved), Times.Once);
        services.Verify(service => service.StartBlueGreenSwitch(It.IsAny<long>(), It.IsAny<Guid>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task Deploy_WithoutParameters_PreservesPreparedSettings()
    {
        await Deploy(null);

        Assert.Equal("inherited", green.Parameters);
        services.Verify(service => service.UpdateEnvironment(It.IsAny<CustomerEnvironment>()), Times.Never);
        services.Verify(service => service.DeployBlueGreenCandidate(green), Times.Once);
    }

    [Fact]
    public async Task Deploy_WhenMergeFails_DoesNotQueueGreen()
    {
        services.Setup(service => service.UpdateEnvironment(green)).ThrowsAsync(new InvalidOperationException("Invalid settings"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Deploy(file));

        Assert.Equal("Invalid settings", error.Message);
        services.Verify(service => service.DeployBlueGreenCandidate(It.IsAny<CustomerEnvironment>()), Times.Never);
    }
}
