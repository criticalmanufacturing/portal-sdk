using System.IO.Abstractions.TestingHelpers;
using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.Foundation.Common.Base;
using Moq;

namespace Common.UnitTests.Services;

public class EnvironmentDeploymentHandlerTests
{
    [Fact]
    public async Task WaitForEnvironmentsToBeTerminated_WhenAllVersionsAreTerminal_ReturnsWithoutAnotherDelay()
    {
        var client = new Mock<ICustomerPortalClient>();
        var session = new Mock<ISession>();
        var handler = new EnvironmentDeploymentHandler(
            session.Object, new MockFileSystem(), client.Object,
            Mock.Of<IArtifactsDownloaderHandler>(), Mock.Of<IDeploymentProgressTrackerFactory>());
        CustomerEnvironmentCollection versions = [new() { Id = 10 }, new() { Id = 20 }];
        client.Setup(c => c.GetCustomerEnvironmentsById(It.Is<long[]>(ids => ids.SequenceEqual(new long[] { 10, 20 }))))
            .ReturnsAsync([
                new() { Id = 10, Status = DeploymentStatus.Terminated, UniversalState = UniversalState.Terminated },
                new() { Id = 20, Status = DeploymentStatus.TerminationFailed, UniversalState = UniversalState.Terminated }
            ]);

        Task<List<long>> result = handler.WaitForEnvironmentsToBeTerminated(versions);

        Assert.True(result.IsCompletedSuccessfully);
        Assert.Equal(new long[] { 20 }, await result);
        session.Verify(s => s.LogPendingMessages(), Times.Once);
    }
}
