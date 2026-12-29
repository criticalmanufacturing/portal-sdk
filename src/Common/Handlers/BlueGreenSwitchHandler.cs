using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Orchestration.CustomerEnvironmentManagement.OutputObjects;
using Cmf.CustomerPortal.Sdk.Common.Extensions;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.Foundation.Common.Base;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Cmf.CustomerPortal.Sdk.Common.Handlers;

public class BlueGreenSwitchHandler(
    ISession session,
    ICustomerEnvironmentServices customerEnvironmentServices)
    : AbstractHandler(session, true)
{
    public async Task Run(string name, bool resume)
    {
        await EnsureLogin();

        CustomerEnvironment environment = await customerEnvironmentServices.GetCustomerEnvironment(name)
            ?? throw new NotFoundException(string.Format(Resources.EnvironmentNotFoundMessage, name));
        GetBlueGreenInstallationStateOutput installationState = await customerEnvironmentServices.GetBlueGreenInstallationState(environment.Id, true);
        CustomerEnvironment candidate = installationState?.Candidates?
            .OfType<CustomerEnvironment>()
            .FirstOrDefault(candidate => candidate.Status == DeploymentStatus.Deploying)
            ?? throw new InvalidOperationException("The Customer Environment has no deployed Blue/Green candidate.");

        GetBlueGreenSwitchStatusOutput status = await customerEnvironmentServices.GetBlueGreenSwitchStatus(candidate.Id)
            ?? throw new InvalidOperationException("The Customer Environment has no Blue/Green switch available.");

        if (resume && !status.CanResume)
        {
            throw new InvalidOperationException("The Blue/Green switch cannot be resumed in its current state.");
        }

        if (!resume && !status.CanStart)
        {
            throw new InvalidOperationException("The Blue/Green switch cannot be started in its current state.");
        }

        StartBlueGreenSwitchOutput started = await customerEnvironmentServices.StartBlueGreenSwitch(
            candidate.Id,
            Guid.NewGuid(),
            resume);

        if (!string.IsNullOrWhiteSpace(started.Error))
        {
            throw new InvalidOperationException($"Blue/Green switch failed: {started.Error}");
        }

        Session.LogInformation($"Blue/Green switch {(resume ? "resumed" : "requested")} for {candidate.Name} {candidate.DescribeVersion()} (phase: {started.Phase}).");
    }
}
