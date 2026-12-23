using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Orchestration.CustomerEnvironmentManagement.OutputObjects;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Handlers;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.Foundation.Common.Base;
using Moq;

namespace Common.UnitTests.Handlers;

public class BlueGreenSwitchHandlerTests
{
    [Fact]
    public async Task Run_UsesTheDeployingCandidateInsteadOfTheActiveVersion()
    {
        var session = new Mock<ISession>();
        var services = new Mock<ICustomerEnvironmentServices>();
        var blue = new CustomerEnvironment { Id = 10, Name = "env", Version = 1 };
        var green = new CustomerEnvironment { Id = 20, Name = "env", Version = 2, Status = DeploymentStatus.Deploying };

        services.Setup(value => value.GetCustomerEnvironment("env")).ReturnsAsync(blue);
        services.Setup(value => value.GetBlueGreenInstallationState(blue.Id, true)).ReturnsAsync(new GetBlueGreenInstallationStateOutput
        {
            Candidates = [green]
        });
        services.Setup(value => value.GetBlueGreenSwitchStatus(green.Id)).ReturnsAsync(new GetBlueGreenSwitchStatusOutput
        {
            CanStart = true
        });
        services.Setup(value => value.StartBlueGreenSwitch(green.Id, It.IsAny<Guid>(), false)).ReturnsAsync(new StartBlueGreenSwitchOutput
        {
            Phase = "Requested"
        });

        var handler = new BlueGreenSwitchHandler(session.Object, services.Object);

        await handler.Run("env", false);

        services.Verify(value => value.GetBlueGreenSwitchStatus(green.Id), Times.Once);
        services.Verify(value => value.StartBlueGreenSwitch(green.Id, It.IsAny<Guid>(), false), Times.Once);
        services.Verify(value => value.StartBlueGreenSwitch(blue.Id, It.IsAny<Guid>(), false), Times.Never);
    }

    [Fact]
    public async Task Run_RejectsStartWhenPortalDoesNotAllowIt()
    {
        var session = new Mock<ISession>();
        var services = new Mock<ICustomerEnvironmentServices>();
        var blue = new CustomerEnvironment { Id = 10, Name = "env" };
        var green = new CustomerEnvironment { Id = 20, Name = "env", Status = DeploymentStatus.Deploying };

        services.Setup(value => value.GetCustomerEnvironment("env")).ReturnsAsync(blue);
        services.Setup(value => value.GetBlueGreenInstallationState(blue.Id, true)).ReturnsAsync(new GetBlueGreenInstallationStateOutput
        {
            Candidates = [green]
        });
        services.Setup(value => value.GetBlueGreenSwitchStatus(green.Id)).ReturnsAsync(new GetBlueGreenSwitchStatusOutput());

        var handler = new BlueGreenSwitchHandler(session.Object, services.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Run("env", false));

        services.Verify(value => value.StartBlueGreenSwitch(It.IsAny<long>(), It.IsAny<Guid>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task Run_RequiresCanResumeForResumeOperation()
    {
        var session = new Mock<ISession>();
        var services = new Mock<ICustomerEnvironmentServices>();
        var blue = new CustomerEnvironment { Id = 10, Name = "env" };
        var green = new CustomerEnvironment { Id = 20, Name = "env", Status = DeploymentStatus.Deploying };

        services.Setup(value => value.GetCustomerEnvironment("env")).ReturnsAsync(blue);
        services.Setup(value => value.GetBlueGreenInstallationState(blue.Id, true)).ReturnsAsync(new GetBlueGreenInstallationStateOutput
        {
            Candidates = [green]
        });
        services.Setup(value => value.GetBlueGreenSwitchStatus(green.Id)).ReturnsAsync(new GetBlueGreenSwitchStatusOutput
        {
            CanStart = true
        });

        var handler = new BlueGreenSwitchHandler(session.Object, services.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Run("env", true));

        services.Verify(value => value.StartBlueGreenSwitch(It.IsAny<long>(), It.IsAny<Guid>(), true), Times.Never);
    }
}
