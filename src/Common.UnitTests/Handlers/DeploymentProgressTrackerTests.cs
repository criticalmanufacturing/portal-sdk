using Moq;
using Newtonsoft.Json;
using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.MessageBus.Messages;

namespace Common.UnitTests.Services
{
    public class DeploymentProgressTrackerTests
    {
        [Fact]
        public void EnvironmentAdapter_IsStartedAndIsFinished_Behavior()
        {
            var adapter = new EnvironmentDeploymentStatusAdapter();

            Assert.True(adapter.IsStarted(DeploymentStatus.Deploying));
            Assert.True(adapter.IsStarted(DeploymentStatus.Terminating));
            Assert.True(adapter.IsFinished(DeploymentStatus.DeploymentSucceeded, out bool failedSucc));
            Assert.False(failedSucc);

            Assert.True(adapter.IsFinished(DeploymentStatus.DeploymentPartiallySucceeded, out bool failedPart));
            Assert.False(failedPart);

            Assert.True(adapter.IsFinished(DeploymentStatus.DeploymentFailed, out bool failedFail));
            Assert.True(failedFail);

            Assert.False(adapter.IsStarted(DeploymentStatus.NotDeployed));
            Assert.False(adapter.IsFinished(DeploymentStatus.NotDeployed, out _));
        }

        [Fact]
        public void AppInstallationAdapter_IsStartedAndIsFinished_Behavior()
        {
            var adapter = new AppInstallationStatusAdapter();
            Assert.True(adapter.IsStarted(AppInstallationStatus.Installing));
            Assert.True(adapter.IsStarted(AppInstallationStatus.Uninstalling));

            Assert.True(adapter.IsFinished(AppInstallationStatus.InstallationSucceeded, out bool failedSucc));
            Assert.False(failedSucc);
            Assert.True(adapter.IsFinished(AppInstallationStatus.InstallationFailed, out bool failedFail));
            Assert.True(failedFail);

            Assert.False(adapter.IsStarted(AppInstallationStatus.NotInstalled));
            Assert.False(adapter.IsFinished(AppInstallationStatus.NotInstalled, out _));
        }

        [Fact]
        public void AppUninstallationAdapter_IsStartedAndIsFinished_Behavior()
        {
            var adapter = new AppUninstallationStatusAdapter();

            Assert.True(adapter.IsStarted(AppInstallationStatus.Uninstalling));

            Assert.True(adapter.IsFinished(AppInstallationStatus.UninstallationSucceeded, out bool failedSucc));
            Assert.False(failedSucc);

            Assert.True(adapter.IsFinished(AppInstallationStatus.UninstallationFailed, out bool failedFail));
            Assert.True(failedFail);

            Assert.False(adapter.IsStarted(AppInstallationStatus.Installing));
            Assert.False(adapter.IsFinished(AppInstallationStatus.InstallationSucceeded, out _));
        }

        [Fact]
        public void DeploymentProgressTracker_ProcessDeploymentMessage_QueuePositionAndStateTransitions()
        {
            var sessionMock = new Mock<ISession>();
            var tracker = new DeploymentProgressTracker<DeploymentStatus>(sessionMock.Object, new EnvironmentDeploymentStatusAdapter());

            var payloadQueued = new
            {
                Data = "Queue Position: 2\n",
                DeploymentStatus = DeploymentStatus.NotDeployed
            };
            var messageQueued = new MbMessage { Data = JsonConvert.SerializeObject(payloadQueued) };

            tracker.ProcessDeploymentMessage("subject", messageQueued);

            sessionMock.Verify(s => s.LogInformation("Queue Position: 2"), Times.Once);
            Assert.False(tracker.HasStarted);
            Assert.False(tracker.HasFinished);
            Assert.NotNull(DeploymentProgressTrackerBase.UtcOfLastMessageReceived);

            var payloadStarted = new
            {
                Data = "Starting deployment...",
                DeploymentStatus = DeploymentStatus.Deploying
            };
            var messageStarted = new MbMessage { Data = JsonConvert.SerializeObject(payloadStarted) };

            tracker.ProcessDeploymentMessage("subject", messageStarted);

            sessionMock.Verify(s => s.LogInformation("Starting deployment..."), Times.Once);
            Assert.True(tracker.HasStarted);
            Assert.False(tracker.HasFinished);

            var payloadFinished = new
            {
                Data = "Deployment finished.",
                DeploymentStatus = DeploymentStatus.DeploymentSucceeded
            };
            var messageFinished = new MbMessage { Data = JsonConvert.SerializeObject(payloadFinished) };

            tracker.ProcessDeploymentMessage("subject", messageFinished);

            sessionMock.Verify(s => s.LogInformation("Deployment finished."), Times.Once);
            Assert.True(tracker.HasFinished);
            Assert.False(tracker.HasFailed);
        }

        [Theory]
        [InlineData(false, "--token=test-secret")]
        [InlineData(false, "--TOKEN \"test secret\"")]
        [InlineData(true, "--token='test secret'")]
        [InlineData(false, "--token=\\\"test-secret\\\"")]
        [InlineData(true, "--token=\\\\\\\"test secret\\\\\\\"")]
        [InlineData(true, """--token='{"value":"test-secret"}'""", "--token='[REDACTED]'")]
        [InlineData(false, "--token=\"{\\\"value\\\":\\\"test-secret\\\"}\"", "--token=\"[REDACTED]\"")]
        public void ProcessDeploymentMessage_MasksTokensInLiveLogOutput(bool wrapped, string tokenOption, string? expectedOption = null)
        {
            var sessionMock = new Mock<ISession>();
            var tracker = new DeploymentProgressTracker<DeploymentStatus>(sessionMock.Object, new EnvironmentDeploymentStatusAdapter());
            var payload = JsonConvert.SerializeObject(new
            {
                Data = $"Executing entrypoint: dotnet CmfDeploy.dll {tokenOption} --force\nCleanup completed.",
                DeploymentStatus = DeploymentStatus.Terminating
            });
            var message = new MbMessage { Data = wrapped ? JsonConvert.SerializeObject(payload) : payload };
            expectedOption ??= tokenOption.Replace("test-secret", "[REDACTED]").Replace("test secret", "[REDACTED]");

            tracker.ProcessDeploymentMessage("subject", message);

            sessionMock.Verify(s => s.LogInformation(
                $"Executing entrypoint: dotnet CmfDeploy.dll {expectedOption} --force\nCleanup completed."), Times.Once);
            Assert.True(tracker.HasStarted);
        }

        [Fact]
        public void ProcessDeploymentMessage_ReportsRepeatedDataFieldsInOrder()
        {
            var sessionMock = new Mock<ISession>();
            var logs = new List<string>();
            sessionMock.Setup(s => s.LogInformation(It.IsAny<string>())).Callback<string>(logs.Add);
            var tracker = new DeploymentProgressTracker<DeploymentStatus>(sessionMock.Object, new EnvironmentDeploymentStatusAdapter());
            var message = new MbMessage
            {
                Data = $$"""{"Data":"Queue Position: 2\n","Data":"First --token=fake-secret","Data":"Second","DeploymentStatus":{{(int)DeploymentStatus.Terminating}}}"""
            };

            tracker.ProcessDeploymentMessage("subject", message);

            Assert.Equal(["Queue Position: 2", "First --token=[REDACTED]", "Second"], logs);
            Assert.True(tracker.HasStarted);
        }

        [Fact]
        public void ProcessDeploymentMessage_ReportsStructuredAndMalformedDataBeforeLaterText()
        {
            var sessionMock = new Mock<ISession>();
            var logs = new List<string>();
            sessionMock.Setup(s => s.LogInformation(It.IsAny<string>())).Callback<string>(logs.Add);
            var tracker = new DeploymentProgressTracker<DeploymentStatus>(sessionMock.Object, new EnvironmentDeploymentStatusAdapter());
            var message = new MbMessage
            {
                Data = $$"""
                    {
                      "Data":{"Details":"First --token=fake-secret","access_token":"opaque-secret"},
                      "Data":"{\"access_token\":\"embedded-secret\",\"stage\":\"cleanup\"}",
                      "Data":"[INFO][envmanager] API response {\"access_token\":\"prefixed-secret\"} done",
                      "Data":"{\"access_token\":\"leading-secret\"} cleanup complete",
                      "Data":"[0/3]: a limpar recursos",
                      "Data":"[{\"access_token\":\"truncated-secret\"",
                      "Data":"\uD800 --token=fake-secret",
                      "Data":"[envmanager] Last",
                      "DeploymentStatus":{{(int)DeploymentStatus.Terminating}}
                    }
                    """
            };

            tracker.ProcessDeploymentMessage("subject", message);

            Assert.Equal(
                [
                    """{"Details":"First --token=[REDACTED]","access_token":"[REDACTED]"}""",
                    """{"access_token":"[REDACTED]","stage":"cleanup"}""",
                    """[INFO][envmanager] API response {"access_token":"[REDACTED]"} done""",
                    """{"access_token":"[REDACTED]"} cleanup complete""",
                    "[0/3]: a limpar recursos",
                    "Diagnostic omitted because it could not be formatted safely.",
                    "Diagnostic omitted because it could not be formatted safely.",
                    "[envmanager] Last"
                ],
                logs);
            Assert.True(tracker.HasStarted);
        }

        [Fact]
        public void DeploymentProgressTracker_ProcessDeploymentMessage_UnknownOrNullMessage_LogsUnknown()
        {
            var sessionMock = new Mock<ISession>();
            var tracker = new DeploymentProgressTracker<DeploymentStatus>(sessionMock.Object, new EnvironmentDeploymentStatusAdapter());

            var messageNull = new MbMessage { Data = null };
            tracker.ProcessDeploymentMessage("subject", messageNull);
            sessionMock.Verify(s => s.LogInformation("Unknown message received"), Times.Once);

            var messageEmpty = new MbMessage { Data = string.Empty };
            tracker.ProcessDeploymentMessage("subject", messageEmpty);
            sessionMock.Verify(s => s.LogInformation("Unknown message received"), Times.Exactly(2));
        }
    }
}
