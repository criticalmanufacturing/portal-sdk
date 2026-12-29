using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Orchestration.CustomerEnvironmentManagement.OutputObjects;
using Cmf.Foundation.BusinessObjects;
using System;
using System.Threading.Tasks;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

public interface ICustomerEnvironmentServices
{
    /// <summary>
    /// Gets a customer environment.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="name">The customer environment name.</param>
    /// <returns>The customer environ</returns>
    Task<CustomerEnvironment> GetCustomerEnvironment(string name);

    /// <summary>
    /// Gets a version of a customer environment, with its parameters loaded.
    /// </summary>
    /// <param name="name">The customer environment name.</param>
    /// <param name="version">The version number of the version to get, or <c>null</c> for the current version.</param>
    /// <param name="levelsToLoad">Levels of related objects to load, defaulting to 0. Load 1 level to read the names of related objects, such as the Site or the Customer Infrastructure.</param>
    /// <returns>The customer environment version.</returns>
    /// <exception cref="NotFoundException">The customer environment, or the requested version, does not exist.</exception>
    Task<CustomerEnvironment> GetCustomerEnvironmentVersion(string name, int? version, int levelsToLoad = 0);

    /// <summary>
    /// Creates the environment or a new version if it already exists.
    /// </summary>
    /// <param name="customerEnvironment">The customer environment.</param>
    /// <returns>The created environment.</returns>
    Task<CustomerEnvironment> CreateEnvironment(CustomerEnvironment customerEnvironment);

    /// <summary>
    /// Creates new customer environment entity or a new customer environment version.
    /// A new entity (entityType = Entity) of a customer environment makes sense when the customer environment doesn't exists and we want to create a new customer environment entity with the first version.
    /// To create a new customer environment version (entityType = Version) makes sense when the entity (with the first version) already exists.
    /// </summary>
    /// <param name="customerEnvironment">customer environment to create new entity</param>
    /// <param name="entityType">entityType for operation target (Entity -> for first version and entity creation | Version -> for a new version)</param>
    /// <returns>new customer environment with the first version</returns>
    Task<CustomerEnvironment> CreateNewEnvironmentEntityOrVersion(CustomerEnvironment customerEnvironment, EntityTypeSource entityType);

    /// <summary>
    /// Update a customer environment.
    /// </summary>
    /// <param name="customerEnvironment">customer environment</param>
    /// <returns></returns>
    Task<CustomerEnvironment> UpdateEnvironment(CustomerEnvironment customerEnvironment);

    /// <summary>
    /// Creates the customer environment for customer infrastructure.
    /// </summary>
    /// <param name="environment">The environment.</param>
    /// <param name="customerInfrastructureName">Name of the customer infrastructure.</param>
    /// <param name="isInfrastructureAgent">if set to <c>true</c> [is infrastructure agent].</param>
    /// <returns></returns>
    Task<CustomerEnvironment> CreateCustomerEnvironmentForCustomerInfrastructure(CustomerEnvironment environment, string customerInfrastructureName, bool isInfrastructureAgent);

    /// <summary>
    /// Update a customer environment's deployment package.
    /// </summary>
    /// <param name="customerEnvironment">Customer Environment to update.</param>
    /// <param name="deploymentPackage">Deployment Package to set as the Customer Environment's root Deployment Package.</param>
    /// <param name="softwareLicensesIds">Array of license ids required by the <paramref name="deploymentPackage"/>.</param>
    /// <returns>The environment with the updated package.</returns>
    Task<CustomerEnvironment> UpdateDeploymentPackage(CustomerEnvironment customerEnvironment, DeploymentPackage deploymentPackage, long[] softwareLicensesIds);

    /// <summary>
    /// Terminates other versions of the <paramref name="customerEnvironment"/>.
    /// </summary>
    /// <param name="session">The ISession to use.</param>
    /// <param name="newEnvironmentUtilities">The IEnvironmentUtilities to use.</param>
    /// <param name="customerPortalClient">The ICustomerPortalClient to use.</param>
    /// <param name="environmentDeploymentHandler">The IEnvironmentDeploymentHandler to use.</param>
    /// <param name="customerEnvironment">Customer Environment to be used.</param>
    /// <param name="terminateOtherVersionsRemove">Controls if the deployments of the versions of the <paramref name="customerEnvironment"/> that will be terminated should be removed.</param>
    /// <param name="terminateOtherVersionsRemoveVolumes">Controls if the volumes of the versions of the <paramref name="customerEnvironment"/> that will be terminated should be removed.</param>
    /// <param name="undeploy">Controls if the undeploy operation should be performed.</param>
    /// <returns></returns>
    Task TerminateOtherVersions(CustomerEnvironment customerEnvironment, bool terminateOtherVersionsRemove, bool terminateOtherVersionsRemoveVolumes, bool undeploy);

    /// <summary>Resolves the deployed Blue source and checks whether Green can be prepared.</summary>
    /// <param name="customerEnvironmentId">The environment version used to locate the pair.</param>
    /// <returns>The active source version ID or the reason preparation is unavailable.</returns>
    Task<PreviewBlueGreenInstallationOutput> PreviewBlueGreenInstallation(long customerEnvironmentId);

    Task<PrepareBlueGreenInstallationOutput> PrepareBlueGreenInstallation(long customerEnvironmentId, long sourceVersionId, Guid requestId);

    Task<DeployBlueGreenCandidateOutput> DeployBlueGreenCandidate(CustomerEnvironment customerEnvironment);

    Task<GetBlueGreenSwitchStatusOutput> GetBlueGreenSwitchStatus(long customerEnvironmentId);

    Task<StartBlueGreenSwitchOutput> StartBlueGreenSwitch(long customerEnvironmentId, Guid requestId, bool resume);

    Task<GetBlueGreenInstallationStateOutput> GetBlueGreenInstallationState(long customerEnvironmentId, bool includeCandidates);
}
