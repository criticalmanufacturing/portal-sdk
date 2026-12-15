using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Sdk.Common.Extensions;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.Foundation.Common.Base;
using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading.Tasks;

namespace Cmf.CustomerPortal.Sdk.Common.Handlers;

/// <summary>
/// Configures a new version of an existing Customer Environment without deploying it. The configuration is the one
/// <see cref="NewEnvironmentHandler"/> applies, in the same order, before deploying an existing Customer Environment.
/// </summary>
public class ConfigureEnvironmentHandler(
    ISession session,
    IFileSystem fileSystem,
    ICustomerPortalClient customerPortalClient,
    IEnvironmentUtilities environmentUtilities,
    ICustomerEnvironmentServices customerEnvironmentServices,
    ILicenseServices licenseService) : AbstractHandler(session, true)
{
    /// <summary>
    /// Configures the Customer Environment named <paramref name="name"/>, creating a new version unless its latest
    /// version is still created and not deployed.
    /// </summary>
    /// <param name="name">Name of the Customer Environment.</param>
    /// <param name="parameters">Parameters file to merge into the Customer Environment parameters, or <c>null</c>.</param>
    /// <param name="replaceTokens">Tokens to replace in the parameters file, as <c>Token=value</c>.</param>
    /// <param name="description">New description, or <c>null</c> to keep the current one.</param>
    /// <param name="target">New Deployment Target, or <c>null</c> to keep the current one.</param>
    /// <param name="deploymentPackageName">Deployment Package to set, or <c>null</c> to keep the current one.</param>
    /// <param name="licensesNames">Unique names of the licenses to use with the Deployment Package.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="name"/> is empty.</exception>
    /// <exception cref="Exception">When the Customer Environment does not exist.</exception>
    public async Task Run(
        string name,
        FileInfo? parameters,
        string[] replaceTokens,
        string? description,
        DeploymentTarget? target,
        string? deploymentPackageName,
        string[] licensesNames)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentNullException(nameof(name));
        }

        await EnsureLogin();

        string? rawParameters = await ReadParameters(parameters, replaceTokens);

        Session.LogInformation($"Checking if customer environment {name} exists...");
        CustomerEnvironment environment = await customerEnvironmentServices.GetCustomerEnvironment(name)
            ?? throw new Exception($"Customer environment with name '{name}' does not exist...");

        environment = await ConfigureNewVersion(environment, rawParameters, description, target, deploymentPackageName, licensesNames, checkConnection: false);

        Session.LogInformation($"Customer environment {name} {environment.DescribeVersion()} configured...");
        Utils.LogCustomerEnvironmentUrl("Deploy it at", Session, environment);
    }

    /// <summary>
    /// Reads the parameters file, replacing its tokens.
    /// </summary>
    /// <param name="parameters">Parameters file, or <c>null</c>.</param>
    /// <param name="replaceTokens">Tokens to replace, as <c>Token=value</c>.</param>
    /// <returns>The parameters, or <c>null</c> when there is no file.</returns>
    internal async Task<string?> ReadParameters(FileInfo? parameters, string[] replaceTokens)
    {
        if (parameters == null)
        {
            return null;
        }

        string rawParameters = await fileSystem.File.ReadAllTextAsync(parameters.FullName);
        return await Utils.ReplaceTokens(Session, rawParameters, replaceTokens, true);
    }

    /// <summary>
    /// Applies the configuration to an existing Customer Environment, keeping its definition (name, type, site), in a new
    /// version unless its latest version is still created and not deployed.
    /// </summary>
    /// <param name="environment">The latest version of the Customer Environment.</param>
    /// <param name="rawParameters">Parameters to merge into the Customer Environment parameters, or <c>null</c>.</param>
    /// <param name="description">New description, or <c>null</c> to keep the current one.</param>
    /// <param name="target">New Deployment Target, or <c>null</c> to keep the current one.</param>
    /// <param name="deploymentPackageName">Deployment Package to set, or empty to keep the current one.</param>
    /// <param name="licensesNames">Unique names of the licenses to use with the Deployment Package.</param>
    /// <param name="checkConnection">Whether to check the connection to the agent before creating the version, to deploy it.</param>
    /// <returns>The configured version.</returns>
    internal async Task<CustomerEnvironment> ConfigureNewVersion(
        CustomerEnvironment environment,
        string? rawParameters,
        string? description,
        DeploymentTarget? target,
        string? deploymentPackageName,
        string[] licensesNames,
        bool checkConnection)
    {
        if (description != null)
        {
            environment.Description = description;
        }

        if (target.HasValue)
        {
            environment.DeploymentTarget = environmentUtilities.GetDeploymentTargetValue(target.Value);
        }
        environment.ChangeSet = null;

        if (checkConnection)
        {
            await environmentUtilities.CheckEnvironmentConnection(environment);
        }

        // create a new CE version if the latest isn't Created or NotDeployed
        if (environment.UniversalState != UniversalState.Created || environment.Status != DeploymentStatus.NotDeployed)
        {
            Session.LogInformation($"Creating a new version of the Customer environment {environment.Name}...");
            environment = await customerEnvironmentServices.CreateEnvironment(environment);
        }

        // Update environment with the parameters to be merged instead of overwriting
        environment.Parameters = rawParameters;
        environment = await customerEnvironmentServices.UpdateEnvironment(environment);

        if (!string.IsNullOrWhiteSpace(deploymentPackageName))
        {
            await UpdateDeploymentPackage(environment, deploymentPackageName, licensesNames);
        }

        return environment;
    }

    /// <summary>
    /// Update the Deployment Package and licenses of the environment
    /// </summary>
    /// <param name="environment">The environment version</param>
    /// <param name="deploymentPackageName">Name of the Deployment Package</param>
    /// <param name="licensesNames">Unique names of the licenses</param>
    internal async Task UpdateDeploymentPackage(CustomerEnvironment environment, string deploymentPackageName, string[] licensesNames)
    {
        // TODO: at the moment we do not allow changing the package without passing its mandatory licenses
        DeploymentPackage deploymentPackage = await customerPortalClient.GetObjectByName<DeploymentPackage>(deploymentPackageName);
        Session.LogInformation($"Setting deployment package {deploymentPackageName} (Id {deploymentPackage.Id}) on customer environment {environment.Name} {environment.DescribeVersion()}...");

        await customerEnvironmentServices.UpdateDeploymentPackage(
            environment,
            deploymentPackage,
            [.. (await licenseService.GetLicensesByUniqueName(licensesNames)).Select(l => l.Id)]);
    }
}
