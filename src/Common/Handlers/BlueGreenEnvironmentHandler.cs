using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Orchestration.CustomerEnvironmentManagement.OutputObjects;
using Cmf.CustomerPortal.Sdk.Common.Extensions;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.Foundation.Common.Base;
using System;
using System.Threading.Tasks;

namespace Cmf.CustomerPortal.Sdk.Common.Handlers;

public class BlueGreenEnvironmentHandler(
    ISession session,
    ICustomerPortalClient customerPortalClient,
    ICustomerEnvironmentServices customerEnvironmentServices,
    IEnvironmentDeploymentHandler environmentDeploymentHandler)
    : AbstractHandler(session, true)
{
    public async Task Run(string name, double? minutesTimeoutMainTask, double? minutesTimeoutToGetSomeMBMsg)
    {
        await EnsureLogin();

        CustomerEnvironment blue = await customerEnvironmentServices.GetCustomerEnvironment(name)
            ?? throw new NotFoundException(string.Format(Resources.EnvironmentNotFoundMessage, name));

        Session.LogInformation($"Preparing a Blue/Green candidate for {blue.Name} {blue.DescribeVersion()}...");
        PrepareBlueGreenInstallationOutput prepared = await customerEnvironmentServices.PrepareBlueGreenInstallation(
            blue.Id,
            blue.Id,
            Guid.NewGuid());

        CustomerEnvironment green = await customerPortalClient.GetCustomerEnvironmentById(long.Parse(prepared.VersionId));
        await environmentDeploymentHandler.Handle(
            false,
            green,
            EnvironmentUtilities.GetAbbreviatedDeploymentTargetFromDeploymentTargetValue(green.DeploymentTarget),
            null,
            minutesTimeoutMainTask,
            minutesTimeoutToGetSomeMBMsg,
            async () => await customerEnvironmentServices.DeployBlueGreenCandidate(green),
            async () =>
            {
                GetBlueGreenSwitchStatusOutput status = await customerEnvironmentServices.GetBlueGreenSwitchStatus(green.Id);
                if (!string.IsNullOrWhiteSpace(status?.Error))
                {
                    throw new InvalidOperationException($"Blue/Green switch is unavailable: {status.Error}");
                }

                return status?.CanStart == true || status?.CanResume == true;
            });
    }
}
