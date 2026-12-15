using System.IO.Abstractions.TestingHelpers;
using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Handlers;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.Foundation.BusinessObjects;
using Cmf.Foundation.Common.Base;
using Moq;

namespace Common.UnitTests.Handlers;

public class ConfigureEnvironmentHandlerTests
{
    private const string ParametersPath = @"C:\parameters.json";

    private readonly Mock<ISession> _sessionMock = new();
    private readonly MockFileSystem _fileSystem = new();
    private readonly Mock<ICustomerPortalClient> _customerPortalClientMock = new();
    private readonly Mock<IEnvironmentUtilities> _environmentUtilitiesMock = new();
    private readonly Mock<ICustomerEnvironmentServices> _customerEnvironmentServicesMock = new();
    private readonly Mock<ILicenseServices> _licenseServicesMock = new();

    private readonly List<string> _calls = [];
    private (string? Description, string? DeploymentTarget, ChangeSet? ChangeSet)? _created;
    private string? _updatedParameters;

    private readonly ConfigureEnvironmentHandler _handler;

    public ConfigureEnvironmentHandlerTests()
    {
        _handler = new ConfigureEnvironmentHandler(
            _sessionMock.Object,
            _fileSystem,
            _customerPortalClientMock.Object,
            _environmentUtilitiesMock.Object,
            _customerEnvironmentServicesMock.Object,
            _licenseServicesMock.Object);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Run_WhenNameIsNullOrWhitespace_ThrowsArgumentNullException(string? name)
    {
        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => _handler.Run(name!, null, [], null, null, null, []));

        _customerEnvironmentServicesMock.Verify(s => s.GetCustomerEnvironment(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Run_WhenEnvironmentDoesNotExist_ThrowsException()
    {
        // Arrange
        _ = _customerEnvironmentServicesMock.Setup(s => s.GetCustomerEnvironment("env"))
            .ReturnsAsync((CustomerEnvironment?)null!);

        // Act
        Exception exception = await Assert.ThrowsAsync<Exception>(() => _handler.Run("env", null, [], "description", DeploymentTarget.dockerswarm, "package", ["license"]));

        // Assert
        Assert.Equal("Customer environment with name 'env' does not exist...", exception.Message);
        _customerEnvironmentServicesMock.Verify(s => s.CreateEnvironment(It.IsAny<CustomerEnvironment>()), Times.Never);
        _customerEnvironmentServicesMock.Verify(s => s.UpdateEnvironment(It.IsAny<CustomerEnvironment>()), Times.Never);
    }

    [Fact]
    public async Task Run_WhenEnvironmentExists_ConfiguresANewVersionInTheDeployOrderWithoutDeploying()
    {
        // Arrange
        var latest = new CustomerEnvironment
        {
            Id = 10, Name = "env", Version = 3, Description = "old", DeploymentTarget = "PortainerV2Target", ChangeSet = new ChangeSet(),
            UniversalState = UniversalState.Active, Status = DeploymentStatus.DeploymentSucceeded
        };
        var newVersion = new CustomerEnvironment { Id = 11, Name = "env", Version = 4 };
        var deploymentPackage = new DeploymentPackage { Id = 5, Name = "package" };
        _fileSystem.AddFile(ParametersPath, new MockFileData("{ \"host\": \"#{Host}#\" }"));
        SetupEnvironment(latest, newVersion);
        SetupDeploymentPackage(deploymentPackage, new CPSoftwareLicense { Id = 1234, Name = "license" });

        // Act
        await _handler.Run("env", new FileInfo(ParametersPath), ["Host=my-host"], "new description", DeploymentTarget.dockerswarm, "package", ["license"]);

        // Assert
        Assert.Equal(["GetDeploymentTargetValue", "CreateEnvironment", "UpdateEnvironment", "UpdateDeploymentPackage"], _calls);
        Assert.Equal(("new description", "DockerSwarmOnPremisesTarget", null), _created);
        Assert.Equal("{ \"host\": \"my-host\" }", _updatedParameters);
        _customerEnvironmentServicesMock.Verify(s => s.UpdateDeploymentPackage(newVersion, deploymentPackage, It.Is<long[]>(ids => ids.SequenceEqual(new long[] { 1234 }))), Times.Once);

        _environmentUtilitiesMock.Verify(u => u.CheckEnvironmentConnection(It.IsAny<CustomerEnvironment>()), Times.Never);
        _customerEnvironmentServicesMock.Verify(s => s.TerminateOtherVersions(It.IsAny<CustomerEnvironment>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never);
        _sessionMock.Verify(s => s.LogInformation("Setting deployment package package (Id 5) on customer environment env version 4 (Id 11)..."), Times.Once);
        _sessionMock.Verify(s => s.LogInformation("Customer environment env version 4 (Id 11) configured..."), Times.Once);
    }

    [Fact]
    public async Task Run_WhenLatestVersionIsCreatedAndNotDeployed_ConfiguresItInsteadOfCreatingANewVersion()
    {
        // Arrange
        var latest = new CustomerEnvironment
        {
            Id = 10, Name = "env", Version = 3, UniversalState = UniversalState.Created, Status = DeploymentStatus.NotDeployed
        };
        SetupEnvironment(latest, latest);

        // Act
        await _handler.Run("env", null, [], "new description", null, null, []);

        // Assert
        Assert.Equal(["UpdateEnvironment"], _calls);
        Assert.Equal("new description", latest.Description);
        _sessionMock.Verify(s => s.LogInformation("Customer environment env version 3 (Id 10) configured..."), Times.Once);
    }

    [Fact]
    public async Task Run_WithoutOptions_KeepsTheCurrentConfiguration()
    {
        // Arrange
        var latest = new CustomerEnvironment
        {
            Id = 10, Name = "env", Version = 3, Description = "old", DeploymentTarget = "PortainerV2Target",
            UniversalState = UniversalState.Active, Status = DeploymentStatus.DeploymentSucceeded
        };
        var newVersion = new CustomerEnvironment { Id = 11, Name = "env", Version = 4, Parameters = "current" };
        SetupEnvironment(latest, newVersion);

        // Act
        await _handler.Run("env", null, [], null, null, null, []);

        // Assert
        Assert.Equal(["CreateEnvironment", "UpdateEnvironment"], _calls);
        Assert.Equal(("old", "PortainerV2Target", null), _created);
        // null parameters are merged, keeping the current ones
        Assert.Null(_updatedParameters);
        _customerPortalClientMock.Verify(c => c.GetObjectByName<DeploymentPackage>(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        _customerEnvironmentServicesMock.Verify(s => s.UpdateDeploymentPackage(It.IsAny<CustomerEnvironment>(), It.IsAny<DeploymentPackage>(), It.IsAny<long[]>()), Times.Never);
    }

    private void SetupEnvironment(CustomerEnvironment latest, CustomerEnvironment newVersion)
    {
        _ = _customerEnvironmentServicesMock.Setup(s => s.GetCustomerEnvironment(latest.Name)).ReturnsAsync(latest);
        _ = _environmentUtilitiesMock.Setup(u => u.GetDeploymentTargetValue(DeploymentTarget.dockerswarm))
            .Callback(() => _calls.Add("GetDeploymentTargetValue"))
            .Returns("DockerSwarmOnPremisesTarget");
        // the values sent are copied when each call is made, as the handler keeps changing the same instances
        _ = _customerEnvironmentServicesMock.Setup(s => s.CreateEnvironment(latest))
            .Callback<CustomerEnvironment>(e =>
            {
                _calls.Add("CreateEnvironment");
                _created = (e.Description, e.DeploymentTarget, e.ChangeSet);
            })
            .ReturnsAsync(newVersion);
        _ = _customerEnvironmentServicesMock.Setup(s => s.UpdateEnvironment(newVersion))
            .Callback<CustomerEnvironment>(e =>
            {
                _calls.Add("UpdateEnvironment");
                _updatedParameters = e.Parameters;
            })
            .ReturnsAsync(newVersion);
        _ = _customerEnvironmentServicesMock.Setup(s => s.UpdateDeploymentPackage(It.IsAny<CustomerEnvironment>(), It.IsAny<DeploymentPackage>(), It.IsAny<long[]>()))
            .Callback(() => _calls.Add("UpdateDeploymentPackage"))
            .Returns(Task.CompletedTask);
    }

    private void SetupDeploymentPackage(DeploymentPackage deploymentPackage, CPSoftwareLicense license)
    {
        _ = _customerPortalClientMock.Setup(c => c.GetObjectByName<DeploymentPackage>(deploymentPackage.Name, 0)).ReturnsAsync(deploymentPackage);
        _ = _licenseServicesMock.Setup(l => l.GetLicensesByUniqueName(It.Is<string[]>(n => n.SequenceEqual(new[] { license.Name }))))
            .ReturnsAsync(new[] { license });
    }
}
