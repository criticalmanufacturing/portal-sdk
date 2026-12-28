using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Orchestration.CustomerEnvironmentManagement.OutputObjects;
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
    public async Task Run(string name, double? minutesTimeoutMainTask, double? minutesTimeoutToGetSomeMBMsg, string? parameters = null)
    {
        await EnsureLogin();

        CustomerEnvironment environment = await customerEnvironmentServices.GetCustomerEnvironment(name)
            ?? throw new NotFoundException(string.Format(Resources.EnvironmentNotFoundMessage, name));

        var preview = await customerEnvironmentServices.PreviewBlueGreenInstallation(environment.Id);
        if (!string.IsNullOrWhiteSpace(preview?.UnavailableReason))
        {
            throw new InvalidOperationException(preview.UnavailableReason);
        }
        if (!long.TryParse(preview?.SourceVersionId, out long sourceVersionId) || sourceVersionId <= 0)
        {
            throw new InvalidOperationException($"Portal did not return a valid active Blue version for {name}.");
        }

        Session.LogInformation($"Preparing a Green candidate for {name} from active Blue version Id {sourceVersionId}...");
        PrepareBlueGreenInstallationOutput prepared = await customerEnvironmentServices.PrepareBlueGreenInstallation(
            environment.Id,
            sourceVersionId,
            Guid.NewGuid());

        long candidateId = long.Parse(prepared.VersionId);
        CustomerEnvironment green = await customerPortalClient.GetCustomerEnvironmentById(candidateId);
        if (green.Id != candidateId || green.Id == sourceVersionId || green.Id == environment.Id || green.Status != DeploymentStatus.NotDeployed)
        {
            throw new InvalidOperationException($"Expected an undeployed Green candidate with Id {candidateId} for {name}.");
        }

        if (parameters != null)
        {
            green.Parameters = parameters;
            green = await customerEnvironmentServices.UpdateEnvironment(green);
            if (green.Id != candidateId)
            {
                throw new InvalidOperationException($"Portal returned a different version after updating Green candidate {candidateId}.");
            }
        }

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
