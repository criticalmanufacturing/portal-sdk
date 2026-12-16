using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.Foundation.BusinessObjects;
using Cmf.Foundation.BusinessObjects.QueryObject;
using Cmf.LightBusinessObjects.Infrastructure.Errors;
using Cmf.MessageBus.Client;
using Cmf.MessageBus.Messages;
using Moq;
using System.Data;
using System.IO.Abstractions.TestingHelpers;

namespace Common.UnitTests.Services;

public class CustomerEnvironmentServicesTests
{
    private readonly Mock<ICustomerPortalClient> _customerPortalClientMock = new();
    private readonly Mock<ISession> _sessionMock = new();
    private readonly Mock<IEnvironmentUtilities> _environmentUtilitiesMock = new();
    private readonly Mock<IEnvironmentDeploymentHandler> _environmentDeploymentHandlerMock = new();

    private readonly CustomerEnvironmentServices _services;

    public CustomerEnvironmentServicesTests()
    {
        _services = CreateServices(TimeSpan.Zero);
    }

    private CustomerEnvironmentServices CreateServices(TimeSpan logCompletionTimeout, TimeSpan? logPreparationTimeout = null) =>
        new(
            _customerPortalClientMock.Object,
            _sessionMock.Object,
            _environmentUtilitiesMock.Object,
            _environmentDeploymentHandlerMock.Object,
            logCompletionTimeout,
            logPreparationTimeout);

    [Fact]
    public async Task GetCustomerEnvironment_WhenEnvironmentExists_LogsItsCurrentVersion()
    {
        // Arrange
        var environment = new CustomerEnvironment { Id = 10, Name = "env", Version = 3 };
        _customerPortalClientMock.Setup(c => c.GetObjectByName<CustomerEnvironment>("env", 0))
            .ReturnsAsync(new CustomerEnvironment { Id = 10, Name = "env" });
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentById(10, 0))
            .ReturnsAsync(environment);

        // Act
        CustomerEnvironment result = await _services.GetCustomerEnvironment("env");

        // Assert
        Assert.Same(environment, result);
        _sessionMock.Verify(s => s.LogInformation("Customer environment env exists, current version 3 (Id 10)..."), Times.Once);
    }

    [Fact]
    public async Task TerminateOtherVersions_WhenThereAreVersionsToTerminate_LogsTheirVersions()
    {
        // Arrange
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2 },
            new CustomerEnvironment { Id = 10, Name = "env", Version = 1 });
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([]);

        // Act
        await _services.TerminateOtherVersions(currentVersion, false, false, false);

        // Assert
        _customerPortalClientMock.Verify(c => c.TerminateCustomerEnvironments(It.Is<List<long>>(ids => ids.SequenceEqual(new long[] { 20, 10 })), It.IsAny<OperationAttributeCollection>()), Times.Once);
        _sessionMock.Verify(s => s.LogInformation("Terminating version 2 (Id 20), version 1 (Id 10) of customer environment env; keeping version 3 (Id 30)..."), Times.Once);
        _customerPortalClientMock.Verify(c => c.GetMessageBusTransport(), Times.Never);
    }

    [Fact]
    public async Task TerminateOtherVersions_WhenNoVersionWasDeployed_SkipsLiveLogsAndWaitsForTermination()
    {
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        var olderVersion = new CustomerEnvironment { Id = 10, Name = "env", Version = 1, Status = DeploymentStatus.NotDeployed };
        var newerVersion = new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.NotDeployed };
        SetupVersionsToTerminate(currentVersion, olderVersion, newerVersion);
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([]);

        await _services.TerminateOtherVersions(currentVersion, true, true, true);

        _customerPortalClientMock.Verify(c => c.GetMessageBusTransport(), Times.Never);
        _sessionMock.Verify(s => s.LogInformation(It.Is<string>(message => message.StartsWith("Showing live undeploy logs"))), Times.Never);
        _customerPortalClientMock.Verify(c => c.TerminateCustomerEnvironments(
            It.Is<List<long>>(ids => ids.SequenceEqual(new long[] { 10, 20 })), It.IsAny<OperationAttributeCollection>()), Times.Once);
        _environmentDeploymentHandlerMock.Verify(h => h.WaitForEnvironmentsToBeTerminated(
            It.Is<CustomerEnvironmentCollection>(versions => versions.SequenceEqual(new[] { olderVersion, newerVersion }))), Times.Once);
        _sessionMock.Verify(s => s.LogInformation("Other versions terminated!"), Times.Once);
    }

    [Theory]
    [InlineData(false, null, null)]
    [InlineData(true, null, null)]
    [InlineData(true, "Transport disconnected.", "Transport disconnected.")]
    [InlineData(true, """{"Data":"\uD800 --token=fake-secret"}""", "Diagnostic omitted because it could not be formatted safely.")]
    public async Task TerminateOtherVersions_WhenUndeploying_StreamsTheLatestDeployedVersionWhileWaitingForAllVersions(
        bool supportsUnsubscribe, string? unsubscribeError, string? safeUnsubscribeError)
    {
        const string subject = "CUSTOMERPORTAL.DEPLOYMENT.12";
        const string progress = "Cleaning the database";
        var currentVersion = new CustomerEnvironment { Id = 40, Name = "env", Version = 4 };
        var versions = new CustomerEnvironment[]
        {
            new() { Id = 30, Name = "env", Version = 1, Status = DeploymentStatus.DeploymentSucceeded },
            new() { Id = 12, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentPartiallySucceeded },
            new() { Id = 20, Name = "env", Version = 3, Status = DeploymentStatus.NotDeployed }
        };
        SetupVersionsToTerminate(currentVersion, versions);

        var messageBus = new Mock<IMessageBusTransport>();
        var unsubscribable = supportsUnsubscribe ? messageBus.As<IUnsubscribableMessageBusTransport>() : null;
        if (unsubscribeError is not null)
        {
            unsubscribable!.Setup(m => m.Unsubscribe(subject, It.IsAny<OnMbMessageCallback>()))
                .Throws(new InvalidOperationException(unsubscribeError));
        }
        OnMbMessageCallback? callback = null;
        messageBus.Setup(m => m.Subscribe(subject, It.IsAny<OnMbMessageCallback>()))
            .Callback<string, OnMbMessageCallback>((_, handler) => callback = handler);
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport()).ReturnsAsync(messageBus.Object);

        var message = new MbMessage
        {
            Data = System.Text.Json.JsonSerializer.Serialize(new { Data = progress, DeploymentStatus = DeploymentStatus.Terminating })
        };
        _customerPortalClientMock.Setup(c => c.TerminateCustomerEnvironments(
                It.Is<List<long>>(ids => ids.SequenceEqual(new long[] { 30, 12, 20 })), It.IsAny<OperationAttributeCollection>()))
            .Callback(() => callback!(subject, message))
            .Returns(Task.CompletedTask);
        var termination = new TaskCompletionSource<List<long>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(
                It.Is<CustomerEnvironmentCollection>(items => items.SequenceEqual(versions))))
            .Returns(termination.Task);

        Task operation = _services.TerminateOtherVersions(currentVersion, true, true, true);

        Assert.False(operation.IsCompleted);
        _sessionMock.Verify(s => s.LogInformation(progress), Times.Once);
        messageBus.Verify(m => m.Subscribe(It.IsAny<string>(), It.IsAny<OnMbMessageCallback>()), Times.Once);
        unsubscribable?.Verify(m => m.Unsubscribe(It.IsAny<string>(), It.IsAny<OnMbMessageCallback>()), Times.Never);

        callback!(subject, new MbMessage { Data = $$"""{"DeploymentStatus":{{(int)DeploymentStatus.Terminated}},"Data":null}""" });
        Assert.False(operation.IsCompleted);
        termination.SetResult([]);
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        unsubscribable?.Verify(m => m.Unsubscribe(subject, callback!), Times.Once);
        _sessionMock.Verify(s => s.LogDebug($"Could not unsubscribe from MessageBus subject {subject}: {safeUnsubscribeError}"),
            unsubscribeError is null ? Times.Never() : Times.Once());
        _sessionMock.Verify(s => s.LogInformation("Other versions terminated!"), Times.Once);
        _sessionMock.Verify(s => s.LogError(It.IsAny<string>()), Times.Never);
        _sessionMock.Verify(s => s.LogError(It.IsAny<Exception>()), Times.Never);
        callback!(subject, message);
        _sessionMock.Verify(s => s.LogInformation(progress), Times.Once);
    }

    [Theory]
    [InlineData(DeploymentStatus.Terminated)]
    [InlineData(DeploymentStatus.TerminationFailed)]
    public async Task TerminateOtherVersions_WhenThePortalFinishesFirst_KeepsTheLogSubscriptionUntilTheTerminalEvent(
        DeploymentStatus terminalStatus)
    {
        const string subject = "CUSTOMERPORTAL.DEPLOYMENT.20";
        const string lateLog = "Deployment removal finished.";
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentSucceeded });
        var messageBus = new Mock<IUnsubscribableMessageBusTransport>();
        OnMbMessageCallback? callback = null;
        messageBus.Setup(m => m.Subscribe(subject, It.IsAny<OnMbMessageCallback>()))
            .Callback<string, OnMbMessageCallback>((_, handler) => callback = handler);
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport()).ReturnsAsync(messageBus.Object);
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([]);
        var services = CreateServices(TimeSpan.FromSeconds(5));

        Task operation = services.TerminateOtherVersions(currentVersion, true, true, true);

        Assert.False(operation.IsCompleted);
        Assert.NotNull(callback);
        messageBus.Verify(m => m.Unsubscribe(subject, callback), Times.Never);
        callback(subject, new MbMessage
        {
            Data = $$"""{"DeploymentStatus":{{(int)DeploymentStatus.Terminating}},"Data":"Deployment removal finished."}"""
        });
        _sessionMock.Verify(s => s.LogInformation(lateLog), Times.Once);
        Assert.False(operation.IsCompleted);

        callback(subject, new MbMessage { Data = $$"""{"DeploymentStatus":{{(int)terminalStatus}},"Data":null}""" });
        await operation.WaitAsync(TimeSpan.FromSeconds(2));

        messageBus.Verify(m => m.Unsubscribe(subject, callback), Times.Once);
        _sessionMock.Verify(s => s.LogInformation(string.Empty), Times.Never);
        _sessionMock.Verify(s => s.LogInformation("Other versions terminated!"), Times.Once);
    }

    [Fact]
    public async Task TerminateOtherVersions_WhenTheTerminalLogEventIsMissing_UnsubscribesAndReturnsThePortalResult()
    {
        const string subject = "CUSTOMERPORTAL.DEPLOYMENT.20";
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentSucceeded });
        var messageBus = new Mock<IUnsubscribableMessageBusTransport>();
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport()).ReturnsAsync(messageBus.Object);
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([]);
        var services = CreateServices(TimeSpan.FromMilliseconds(10));

        await services.TerminateOtherVersions(currentVersion, true, true, true).WaitAsync(TimeSpan.FromSeconds(2));

        messageBus.Verify(m => m.Unsubscribe(subject, It.IsAny<OnMbMessageCallback>()), Times.Once);
        _sessionMock.Verify(s => s.LogInformation("Other versions terminated!"), Times.Once);
    }

    [Theory]
    [InlineData(DeploymentStatus.DeploymentSucceeded, null, 10)]
    [InlineData(DeploymentStatus.DeploymentSucceeded, "CustomerEnvironment_env_1.zip", 10)]
    [InlineData(DeploymentStatus.DeploymentSucceeded, "customerenvironment_env_2.ZIP", 20)]
    [InlineData(DeploymentStatus.DeploymentFailed, null, 20)]
    public async Task TerminateOtherVersions_WhenTheNewestDeploymentFailed_UsesItsVersionedArtifactToChooseTheLogTopic(
        DeploymentStatus olderStatus, string? attachmentFilename, long expectedEnvironmentId)
    {
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        var olderVersion = new CustomerEnvironment { Id = 10, Name = "env", Version = 1, Status = olderStatus };
        var newerVersion = new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentFailed };
        SetupVersionsToTerminate(currentVersion, olderVersion, newerVersion);
        EntityDocumentationCollection attachments = attachmentFilename is null
            ? []
            : [new EntityDocumentation { Filename = attachmentFilename }];
        _customerPortalClientMock.Setup(c => c.GetAttachmentsForEntity(newerVersion)).ReturnsAsync(attachments);

        var messageBus = new Mock<IMessageBusTransport>();
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport()).ReturnsAsync(messageBus.Object);
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(
                It.Is<CustomerEnvironmentCollection>(versions => versions.SequenceEqual(new[] { olderVersion, newerVersion }))))
            .ReturnsAsync([]);

        await _services.TerminateOtherVersions(currentVersion, true, true, true);

        messageBus.Verify(m => m.Subscribe($"CUSTOMERPORTAL.DEPLOYMENT.{expectedEnvironmentId}", It.IsAny<OnMbMessageCallback>()), Times.Once);
        messageBus.VerifyNoOtherCalls();
        _customerPortalClientMock.Verify(c => c.TerminateCustomerEnvironments(
            It.Is<List<long>>(ids => ids.SequenceEqual(new long[] { 10, 20 })), It.IsAny<OperationAttributeCollection>()), Times.Once);
        _sessionMock.Verify(s => s.LogInformation("Other versions terminated!"), Times.Once);
    }

    [Fact]
    public async Task TerminateOtherVersions_WhenArtifactLookupFails_ContinuesUndeployWithoutLiveLogs()
    {
        var currentVersion = new CustomerEnvironment { Id = 40, Name = "env", Version = 4 };
        var deployedVersion = new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentSucceeded };
        var failedVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3, Status = DeploymentStatus.DeploymentFailed };
        SetupVersionsToTerminate(currentVersion, deployedVersion, failedVersion);
        _customerPortalClientMock.Setup(c => c.GetAttachmentsForEntity(failedVersion))
            .ThrowsAsync(new InvalidOperationException("Attachment lookup unavailable --token=fake-secret"));
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([]);

        await _services.TerminateOtherVersions(currentVersion, true, true, true);

        _sessionMock.Verify(s => s.LogInformation(
            "Live undeploy logs are unavailable for customer environment env. Could not determine which version to follow because the deployment artifact check failed for version 3 (Id 30): Attachment lookup unavailable --token=[REDACTED]"), Times.Once);
        _sessionMock.Verify(s => s.LogInformation(It.Is<string>(message => message.Contains("fake-secret"))), Times.Never);
        _sessionMock.Verify(s => s.LogError(It.IsAny<string>()), Times.Never);
        _sessionMock.Verify(s => s.LogError(It.IsAny<Exception>()), Times.Never);
        _customerPortalClientMock.Verify(c => c.GetMessageBusTransport(), Times.Never);
        _customerPortalClientMock.Verify(c => c.TerminateCustomerEnvironments(
            It.Is<List<long>>(ids => ids.SequenceEqual(new long[] { 20, 30 })), It.IsAny<OperationAttributeCollection>()), Times.Once);
        _environmentDeploymentHandlerMock.Verify(h => h.WaitForEnvironmentsToBeTerminated(
            It.Is<CustomerEnvironmentCollection>(versions => versions.SequenceEqual(new[] { deployedVersion, failedVersion }))), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TerminateOtherVersions_WhenLogPreparationTimesOut_StillUndeploysWithoutSubscribing(bool attachmentLookupPending)
    {
        var currentVersion = new CustomerEnvironment { Id = 40, Name = "env", Version = 4 };
        var deployedVersion = new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentSucceeded };
        var failedVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3, Status = DeploymentStatus.DeploymentFailed };
        SetupVersionsToTerminate(currentVersion, deployedVersion, failedVersion);

        var attachments = new TaskCompletionSource<EntityDocumentationCollection>();
        var transport = new TaskCompletionSource<IMessageBusTransport>();
        var messageBus = new Mock<IMessageBusTransport>();
        _customerPortalClientMock.Setup(c => c.GetAttachmentsForEntity(failedVersion)).Returns(attachments.Task);
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport()).Returns(transport.Task);
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([]);
        if (!attachmentLookupPending)
        {
            attachments.SetResult([]);
        }

        var services = CreateServices(TimeSpan.Zero, TimeSpan.FromMilliseconds(200));
        await services.TerminateOtherVersions(currentVersion, true, true, true).WaitAsync(TimeSpan.FromSeconds(5));

        _customerPortalClientMock.Verify(c => c.TerminateCustomerEnvironments(
            It.Is<List<long>>(ids => ids.SequenceEqual(new long[] { 20, 30 })), It.IsAny<OperationAttributeCollection>()), Times.Once);
        _environmentDeploymentHandlerMock.Verify(h => h.WaitForEnvironmentsToBeTerminated(
            It.Is<CustomerEnvironmentCollection>(versions => versions.SequenceEqual(new[] { deployedVersion, failedVersion }))), Times.Once);
        _sessionMock.Verify(s => s.LogInformation("Live undeploy logs are unavailable for customer environment env because log setup timed out."), Times.Once);
        _sessionMock.Verify(s => s.LogInformation("Other versions terminated!"), Times.Once);
        _sessionMock.Verify(s => s.LogError(It.IsAny<string>()), Times.Never);
        _sessionMock.Verify(s => s.LogError(It.IsAny<Exception>()), Times.Never);

        // Release the pending request after undeploy has finished.
        attachments.TrySetResult([new EntityDocumentation { Filename = "CustomerEnvironment_env_3.zip" }]);
        transport.SetResult(messageBus.Object);

        _customerPortalClientMock.Verify(c => c.GetAttachmentsForEntity(failedVersion), Times.Once);
        _customerPortalClientMock.Verify(c => c.GetMessageBusTransport(), attachmentLookupPending ? Times.Never() : Times.Once());
        messageBus.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminateOtherVersions_WhenUndeployCannotStart_PreservesThePortalError(bool unsubscribeFails)
    {
        const string subject = "CUSTOMERPORTAL.DEPLOYMENT.20";
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentSucceeded });
        var messageBus = new Mock<IUnsubscribableMessageBusTransport>();
        if (unsubscribeFails)
        {
            messageBus.Setup(m => m.Unsubscribe(subject, It.IsAny<OnMbMessageCallback>()))
                .Throws(new InvalidOperationException("Transport disconnected."));
        }
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport()).ReturnsAsync(messageBus.Object);
        var error = new InvalidOperationException("Could not start termination.");
        _customerPortalClientMock.Setup(c => c.TerminateCustomerEnvironments(It.IsAny<List<long>>(), It.IsAny<OperationAttributeCollection>()))
            .ThrowsAsync(error);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _services.TerminateOtherVersions(currentVersion, true, true, true));

        Assert.Same(error, exception);
        messageBus.Verify(m => m.Unsubscribe(subject, It.IsAny<OnMbMessageCallback>()), Times.Once);
    }

    [Fact]
    public async Task TerminateOtherVersions_WhenUnsubscribeFails_StillLogsTheFailedVersions()
    {
        const string subject = "CUSTOMERPORTAL.DEPLOYMENT.20";
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 10, Name = "env", Version = 1, Status = DeploymentStatus.DeploymentSucceeded },
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentSucceeded });
        var messageBus = new Mock<IUnsubscribableMessageBusTransport>();
        messageBus.Setup(m => m.Unsubscribe(subject, It.IsAny<OnMbMessageCallback>()))
            .Throws(new InvalidOperationException("Transport disconnected."));
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport()).ReturnsAsync(messageBus.Object);
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([10, 20]);
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(10)).ReturnsAsync("version one logs");
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(20)).ReturnsAsync("version two logs");

        var exception = await Assert.ThrowsAsync<Exception>(
            () => _services.TerminateOtherVersions(currentVersion, true, true, true));

        Assert.Equal("Stopping undeploy process because termination of other environment versions failed. Environment Ids of failed terminations: 10, 20.", exception.Message);
        _sessionMock.Verify(s => s.LogError(It.Is<string>(log => log.Contains("version one logs"))), Times.Once);
        _sessionMock.Verify(s => s.LogError(It.Is<string>(log => log.Contains("version two logs"))), Times.Once);
    }

    [Fact]
    public async Task TerminateOtherVersions_WhenLiveLogsAreUnavailable_StillUndeploys()
    {
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentSucceeded });
        var client = new CustomerPortalClient(_sessionMock.Object, new MockFileSystem());
        var messageBus = new Transport(new TransportConfig
        {
            ApplicationName = "Test",
            TenantName = "Test",
            UseLoadBalancing = false,
            GatewaysConfig = [new GatewayConfig { InternalAddress = "ws://127.0.0.1:65432" }]
        });
        var tokenRefresher = new MessageBusTokenRefresher(_sessionMock.Object, () => Task.FromResult(new MessageBusTokens("", "")), _ => { });
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport()).Returns(async () =>
        {
            Task connecting = client.ConnectMessageBusAsync(messageBus, tokenRefresher, TimeSpan.FromMilliseconds(50), forUndeploy: true);
            messageBus.OnException("""{"Data":"Test connection error --token\tfake\u002Btoken"}""");
            await connecting;
            return new MessageBusTransportAdapter(messageBus);
        });
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([]);

        await _services.TerminateOtherVersions(currentVersion, true, true, true);

        _sessionMock.Verify(s => s.LogDebug("""{"Data":"Test connection error --token\t[REDACTED]"}"""), Times.Once);
        _sessionMock.Verify(s => s.LogDebug(It.Is<string>(message => message.Contains("fake"))), Times.Never);
        _sessionMock.Verify(s => s.LogInformation("Live undeploy logs are unavailable for customer environment env version 2 (Id 20): Timed out waiting for client to connect to MessageBus"), Times.Once);
        _sessionMock.Verify(s => s.LogError(It.IsAny<string>()), Times.Never);
        _sessionMock.Verify(s => s.LogError(It.IsAny<Exception>()), Times.Never);
        _customerPortalClientMock.Verify(c => c.TerminateCustomerEnvironments(
            It.Is<List<long>>(ids => ids.SequenceEqual(new long[] { 20 })), It.IsAny<OperationAttributeCollection>()), Times.Once);
    }

    [Theory]
    [InlineData("Connection refused --token=fake-secret", "Connection refused --token=[REDACTED]")]
    [InlineData("""{"Data":"Connection refused --token\tfake-secret""", "Diagnostic omitted because it could not be formatted safely.")]
    [InlineData("""{"Data":"\uD800 --token=fake-secret"}""", "Diagnostic omitted because it could not be formatted safely.")]
    public async Task TerminateOtherVersions_WhenLiveLogSetupFails_RedactsTheFallbackMessage(string diagnostic, string safeDiagnostic)
    {
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.DeploymentSucceeded });
        _customerPortalClientMock.Setup(c => c.GetMessageBusTransport())
            .ThrowsAsync(new InvalidOperationException(diagnostic));
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([]);

        await _services.TerminateOtherVersions(currentVersion, true, true, true);

        _sessionMock.Verify(s => s.LogInformation(
            $"Live undeploy logs are unavailable for customer environment env version 2 (Id 20): {safeDiagnostic}"), Times.Once);
        _sessionMock.Verify(s => s.LogInformation(It.Is<string>(message => message.Contains("fake-secret"))), Times.Never);
    }

    [Theory]
    [InlineData("Log fetch failed --token=fake-secret", "Log fetch failed --token=[REDACTED]")]
    [InlineData("""{"Data":"\uD800 --token=fake-secret"}""", "Diagnostic omitted because it could not be formatted safely.")]
    public async Task TerminateOtherVersions_WhenFirstLogCannotBeRetrieved_LogsTheNextVersionAndThrowsTheTerminationError(
        string diagnostic, string safeDiagnostic)
    {
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 10, Name = "env", Version = 1 },
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2 });
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([10, 20]);
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(10))
            .ThrowsAsync(new InvalidOperationException(diagnostic));
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(20))
            .ReturnsAsync("version two logs");

        var exception = await Assert.ThrowsAsync<Exception>(
            () => _services.TerminateOtherVersions(currentVersion, true, true, true));

        Assert.Equal("Stopping undeploy process because termination of other environment versions failed. Environment Ids of failed terminations: 10, 20.", exception.Message);
        _sessionMock.Verify(s => s.LogError($"Could not retrieve termination logs for Customer Environment env version 1 (Id 10): {safeDiagnostic}"), Times.Once);
        _sessionMock.Verify(s => s.LogError("\nCustomer Environment env version 2 (Id 20) did not terminate successfully. Termination logs:\n version two logs\n"), Times.Once);
    }

    [Theory]
    [InlineData("termination logs --token=test-secret", "termination logs --token=[REDACTED]")]
    [InlineData("""[{"Data":"termination logs --token\tfake\u002Btoken --force"}]""", """[{"Data":"termination logs --token\t[REDACTED] --force"}]""")]
    [InlineData("""[{"Data":"first --token=fake-token","Data":"second --token=another-token"}]""", """[{"Data":"first --token=[REDACTED]","Data":"second --token=[REDACTED]"}]""")]
    public async Task TerminateOtherVersions_WhenTerminationFails_LogsTheTerminationLogsOfTheFailedVersionsAndThrows(
        string logs, string expectedLogs)
    {
        // Arrange
        var currentVersion = new CustomerEnvironment { Id = 30, Name = "env", Version = 3 };
        SetupVersionsToTerminate(currentVersion,
            new CustomerEnvironment { Id = 10, Name = "env", Version = 1 },
            new CustomerEnvironment { Id = 20, Name = "env", Version = 2 });
        _environmentDeploymentHandlerMock.Setup(h => h.WaitForEnvironmentsToBeTerminated(It.IsAny<CustomerEnvironmentCollection>()))
            .ReturnsAsync([20]);
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(20))
            .ReturnsAsync(logs);

        // Act
        var exception = await Assert.ThrowsAsync<Exception>(() => _services.TerminateOtherVersions(currentVersion, false, false, true));

        // Assert
        Assert.Equal("Stopping undeploy process because termination of other environment versions failed. Environment Ids of failed terminations: 20.", exception.Message);
        _sessionMock.Verify(s => s.LogError($"\nCustomer Environment env version 2 (Id 20) did not terminate successfully. Termination logs:\n {expectedLogs}\n"), Times.Once);
        _customerPortalClientMock.Verify(c => c.GetCustomerEnvironmentTerminationLogs(10), Times.Never);
    }

    [Fact]
    public async Task GetCustomerEnvironmentVersion_WithoutVersion_LoadsTheCurrentVersion()
    {
        // Arrange
        var environment = new CustomerEnvironment { Id = 10, Name = "env" };
        _customerPortalClientMock.Setup(c => c.GetObjectByName<CustomerEnvironment>("env", 0))
            .ReturnsAsync(new CustomerEnvironment { Id = 10, Name = "env" });
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentById(10, 0))
            .ReturnsAsync(environment);

        // Act
        CustomerEnvironment result = await _services.GetCustomerEnvironmentVersion("env", null);

        // Assert
        Assert.Same(environment, result);
        _customerPortalClientMock.Verify(c => c.ExecuteQuery(It.IsAny<QueryObject>()), Times.Never);
        _sessionMock.Verify(s => s.LogInformation(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GetCustomerEnvironmentVersion_WithoutVersion_WhenEnvironmentDoesNotExist_ThrowsNotFoundException()
    {
        // Arrange
        _customerPortalClientMock.Setup(c => c.GetObjectByName<CustomerEnvironment>("env", 0))
            .ThrowsAsync(new CmfFaultException("action", new CmfFaultCode("Db20001", null), null, "not found"));

        // Act
        var exception = await Assert.ThrowsAsync<NotFoundException>(() => _services.GetCustomerEnvironmentVersion("env", null));

        // Assert
        Assert.Equal("Customer Environment 'env' does not exist", exception.Message);
        _customerPortalClientMock.Verify(c => c.GetCustomerEnvironmentById(It.IsAny<long>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task GetCustomerEnvironmentVersion_WithVersion_QueriesTheVersionByNameAndLoadsIt()
    {
        // Arrange
        var environment = new CustomerEnvironment { Id = 7, Name = "env", Version = 3 };
        QueryObject? query = null;
        _customerPortalClientMock.Setup(c => c.ExecuteQuery(It.IsAny<QueryObject>()))
            .Callback<QueryObject>(q => query = q)
            .ReturnsAsync(IdsDataSet(7));
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentById(7, 0))
            .ReturnsAsync(environment);

        // Act
        CustomerEnvironment result = await _services.GetCustomerEnvironmentVersion("env", 3);

        // Assert
        Assert.Same(environment, result);
        Assert.NotNull(query);
        Assert.Equal("CustomerEnvironment", query.EntityTypeName);
        Assert.Equal("env", Assert.Single(query.Query.Filters, f => f.Name == "Name").Value);
        Assert.Equal(3, Assert.Single(query.Query.Filters, f => f.Name == "Version").Value);
        _customerPortalClientMock.Verify(c => c.GetObjectByName<CustomerEnvironment>(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        _sessionMock.Verify(s => s.LogInformation(It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    public async Task GetCustomerEnvironmentVersion_WithLevelsToLoad_LoadsTheVersionWithItsRelatedObjects(int? version)
    {
        // Arrange
        var environment = new CustomerEnvironment { Id = 7, Name = "env", Version = 3, Site = new ProductSite { Name = "site" } };
        _customerPortalClientMock.Setup(c => c.GetObjectByName<CustomerEnvironment>("env", 0))
            .ReturnsAsync(new CustomerEnvironment { Id = 7, Name = "env" });
        _customerPortalClientMock.Setup(c => c.ExecuteQuery(It.IsAny<QueryObject>()))
            .ReturnsAsync(IdsDataSet(7));
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentById(7, 1))
            .ReturnsAsync(environment);

        // Act
        CustomerEnvironment result = await _services.GetCustomerEnvironmentVersion("env", version, levelsToLoad: 1);

        // Assert
        Assert.Same(environment, result);
        _customerPortalClientMock.Verify(c => c.GetCustomerEnvironmentById(7, 1), Times.Once);
    }

    [Fact]
    public async Task GetCustomerEnvironmentVersion_WithVersion_WhenVersionDoesNotExist_ThrowsNotFoundException()
    {
        // Arrange
        _customerPortalClientMock.Setup(c => c.ExecuteQuery(It.IsAny<QueryObject>()))
            .ReturnsAsync(IdsDataSet());

        // Act
        var exception = await Assert.ThrowsAsync<NotFoundException>(() => _services.GetCustomerEnvironmentVersion("env", 3));

        // Assert
        Assert.Equal("Customer Environment 'env' has no version 3", exception.Message);
        _customerPortalClientMock.Verify(c => c.GetCustomerEnvironmentById(It.IsAny<long>(), It.IsAny<int>()), Times.Never);
    }

    private void SetupVersionsToTerminate(CustomerEnvironment currentVersion, params CustomerEnvironment[] versionsToTerminate)
    {
        _environmentUtilitiesMock.Setup(u => u.GetOtherVersionToTerminate(currentVersion))
            .ReturnsAsync([.. versionsToTerminate]);
        _customerPortalClientMock.Setup(c => c.GetEntityTypeByName("CustomerEnvironment"))
            .ReturnsAsync(new EntityType { Id = 1, Name = "CustomerEnvironment" });
    }

    private static DataSet IdsDataSet(params long[] ids)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        foreach (long id in ids)
        {
            table.Rows.Add(id);
        }

        var dataSet = new DataSet();
        dataSet.Tables.Add(table);
        return dataSet;
    }
}
