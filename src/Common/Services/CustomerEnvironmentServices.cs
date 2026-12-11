using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Orchestration.CustomerEnvironmentManagement.InputObjects;
using Cmf.CustomerPortal.Sdk.Common.Extensions;
using Cmf.Foundation.BusinessObjects;
using Cmf.Foundation.BusinessObjects.QueryObject;
using Cmf.Foundation.BusinessOrchestration.GenericServiceManagement.InputObjects;
using Cmf.LightBusinessObjects.Infrastructure.Errors;
using Cmf.MessageBus.Client;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

[assembly: InternalsVisibleTo("Common.UnitTests")]
namespace Cmf.CustomerPortal.Sdk.Common.Services;

internal class CustomerEnvironmentServices(
    ICustomerPortalClient customerPortalClient,
    ISession session,
    IEnvironmentUtilities newEnvironmentUtilities,
    IEnvironmentDeploymentHandler environmentDeploymentHandler,
    TimeSpan? undeployLogCompletionTimeout = null,
    TimeSpan? undeployLogPreparationTimeout = null) : ICustomerEnvironmentServices
{
    private static readonly TimeSpan DefaultUndeployLogCompletionTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DefaultUndeployLogPreparationTimeout = TimeSpan.FromSeconds(20);

    public async Task<CustomerEnvironment> GetCustomerEnvironment(string name)
    {
        CustomerEnvironment environment = null;
        try
        {
            environment = await customerPortalClient.GetObjectByName<CustomerEnvironment>(name);
            environment = await customerPortalClient.GetCustomerEnvironmentById(environment.Id);

            session.LogInformation($"Customer environment {name} exists, current {environment.DescribeVersion()}...");
        }
        catch (CmfFaultException ex) when (ex.Code?.Name == Foundation.Common.CmfExceptionType.Db20001.ToString())
        {
            session.LogInformation($"Customer environment {name} doesn't exist...");
        }

        return environment;
    }

    public async Task<CustomerEnvironment> GetCustomerEnvironmentVersion(string name, int? version, int levelsToLoad = 0)
    {
        long id;
        if (version is null)
        {
            try
            {
                id = (await customerPortalClient.GetObjectByName<CustomerEnvironment>(name)).Id;
            }
            catch (CmfFaultException ex) when (ex.Code?.Name == Foundation.Common.CmfExceptionType.Db20001.ToString())
            {
                throw new NotFoundException(string.Format(Resources.EnvironmentNotFoundMessage, name));
            }
        }
        else
        {
            id = await GetCustomerEnvironmentVersionId(name, version.Value)
                ?? throw new NotFoundException(string.Format(Resources.EnvironmentVersionNotFoundMessage, name, version));
        }

        session.LogDebug($"Loading customer environment {name} (Id {id})");
        return await customerPortalClient.GetCustomerEnvironmentById(id, levelsToLoad);
    }

    /// <summary>
    /// Queries the Id of the given version of a customer environment.
    /// </summary>
    /// <returns>The Id of the version, or <c>null</c> when there is no such version.</returns>
    private async Task<long?> GetCustomerEnvironmentVersionId(string name, int version)
    {
        QueryObject query = new QueryObject
        {
            EntityTypeName = "CustomerEnvironment",
            Name = "GetCustomerEnvironmentVersion",
            Query = new Query()
        };
        query.Query.Distinct = false;
        query.Query.Filters = new FilterCollection() {
            new Filter()
            {
                Name = "Name",
                ObjectName = "CustomerEnvironment",
                ObjectAlias = "CustomerEnvironment_1",
                Operator = Foundation.Common.FieldOperator.IsEqualTo,
                Value = name,
                LogicalOperator = Foundation.Common.LogicalOperator.AND,
                FilterType = Foundation.BusinessObjects.QueryObject.Enums.FilterType.Normal,
            },
            new Filter()
            {
                Name = "Version",
                ObjectName = "CustomerEnvironment",
                ObjectAlias = "CustomerEnvironment_1",
                Operator = Foundation.Common.FieldOperator.IsEqualTo,
                Value = version,
                LogicalOperator = Foundation.Common.LogicalOperator.Nothing,
                FilterType = Foundation.BusinessObjects.QueryObject.Enums.FilterType.Normal,
            }
        };
        query.Query.Fields = new FieldCollection() {
            new Field()
            {
                Alias = "Id",
                ObjectName = "CustomerEnvironment",
                ObjectAlias = "CustomerEnvironment_1",
                IsUserAttribute = false,
                Name = "Id",
                Position = 0,
                Sort = Foundation.Common.FieldSort.NoSort
            }
        };
        query.Query.Relations = new RelationCollection();

        DataSet dataSet = await customerPortalClient.ExecuteQuery(query);

        return dataSet?.Tables?.Count > 0 && dataSet.Tables[0].Rows.Count > 0
            ? (long)dataSet.Tables[0].Rows[0]["Id"]
            : null;
    }

    public async Task<CustomerEnvironment> CreateEnvironment(CustomerEnvironment customerEnvironment)
    {
        try
        {
            CustomerEnvironment ceFound = await customerPortalClient.GetObjectByName<CustomerEnvironment>(customerEnvironment.Name);

            // was found on GetObjectByName, so let's create a new version
            return await CreateNewEnvironmentEntityOrVersion(customerEnvironment, EntityTypeSource.Version);
        }
        catch (CmfFaultException exception) when (exception.Code?.Name == "Db20001")
        {
            // was not found on GetObjectByName, so let's create a new Entity
            return await CreateNewEnvironmentEntityOrVersion(customerEnvironment, EntityTypeSource.Entity);
        }
    }

    public async Task<CustomerEnvironment> CreateNewEnvironmentEntityOrVersion(CustomerEnvironment customerEnvironment, EntityTypeSource entityType)
    {
        customerEnvironment.ChangeSet = null;
        customerEnvironment = (await new CreateObjectVersionInput
        {
            Object = customerEnvironment,
            OperationTarget = entityType
        }.CreateObjectVersionAsync(true)).Object as CustomerEnvironment;
        return customerEnvironment;
    }

    /// <summary>
    /// Update a customer environment.
    /// </summary>
    /// <param name="customerEnvironment">customer environment</param>
    /// <returns></returns>
    public async Task<CustomerEnvironment> UpdateEnvironment(CustomerEnvironment customerEnvironment)
    {
        return await customerPortalClient.UpdateEnvironment(customerEnvironment);
    }

    /// <inheritdoc/>
    public async Task<CustomerEnvironment> CreateCustomerEnvironmentForCustomerInfrastructure(CustomerEnvironment environment, string customerInfrastructureName, bool isInfrastructureAgent)
        => (await new CreateCustomerEnvironmentForCustomerInfrastructureInput
        {
            CustomerInfrastructureName = customerInfrastructureName,
            CustomerEnvironment = environment,
            IsInfrastructureAgent = isInfrastructureAgent
        }.CreateCustomerEnvironmentForCustomerInfrastructureAsync(true)).CustomerEnvironment;

    /// <inheritdoc/>
    public async Task UpdateDeploymentPackage(CustomerEnvironment customerEnvironment, DeploymentPackage deploymentPackage, long[] softwareLicensesIds)
        => await new UpdateCustomerEnvironmentDeploymentPackageInput
        {
            CustomerEnvironmentId = customerEnvironment.Id,
            DeploymentPackageId = deploymentPackage.Id,
            SoftwareLicenseIds = softwareLicensesIds
        }.UpdateCustomerEnvironmentDeploymentPackageAsync(true);

    /// <inheritdoc/>
    public async Task TerminateOtherVersions(CustomerEnvironment customerEnvironment, bool terminateOtherVersionsRemove, bool terminateOtherVersionsRemoveVolumes, bool undeploy)
    {
        var customerEnvironmentsToTerminate = await newEnvironmentUtilities.GetOtherVersionToTerminate(customerEnvironment);
        OperationAttributeCollection terminateOperationAttributes = [];

        // create a light ce et, because GetEntityTypeByName returns a huge object
        EntityType ceET = await customerPortalClient.GetEntityTypeByName("CustomerEnvironment");
        ceET = new EntityType
        {
            Id = ceET.Id,
            Name = ceET.Name
        };

        foreach (var ce in customerEnvironmentsToTerminate)
        {
            OperationAttribute attributeRemove = new()
            {
                EntityId = ce.Id,
                EntityType = ceET,
                Name = "RemoveDeployments",
                OperationName = "TerminateVersion",
                Value = terminateOtherVersionsRemove ? 1 : 0
            };

            OperationAttribute attributeRemoveVolumes = new()
            {
                EntityId = ce.Id,
                EntityType = ceET,
                Name = "RemoveVolumes",
                OperationName = "TerminateVersion",
                Value = (terminateOtherVersionsRemove && terminateOtherVersionsRemoveVolumes) ? 1 : 0
            };

            OperationAttribute attributeUndeploy = new()
            {
                EntityId = ce.Id,
                EntityType = ceET,
                Name = "Undeploy",
                OperationName = "TerminateVersion",
                Value = undeploy ? 1 : 0
            };

            terminateOperationAttributes.Add(attributeRemove);
            terminateOperationAttributes.Add(attributeRemoveVolumes);
            terminateOperationAttributes.Add(attributeUndeploy);
        }

        if (customerEnvironmentsToTerminate.Count > 0)
        {
            string versionsToTerminate = string.Join(", ", customerEnvironmentsToTerminate.Select(ce => ce.DescribeVersion()));
            session.LogInformation($"Terminating {versionsToTerminate} of customer environment {customerEnvironment.Name}; keeping {customerEnvironment.DescribeVersion()}...");

            var subscription = undeploy
                ? await PrepareUndeployLogs(customerEnvironment.Name, customerEnvironmentsToTerminate)
                : null;

            List<long> ceTerminationFailedIds;
            try
            {
                await customerPortalClient.TerminateCustomerEnvironments([.. customerEnvironmentsToTerminate.Select(ce => ce.Id)], terminateOperationAttributes);
                ceTerminationFailedIds = await environmentDeploymentHandler.WaitForEnvironmentsToBeTerminated(customerEnvironmentsToTerminate);
                if (subscription is { } activeSubscription)
                {
                    await activeSubscription.Stream.WaitForCompletionAsync(
                        undeployLogCompletionTimeout ?? DefaultUndeployLogCompletionTimeout);
                }
            }
            finally
            {
                if (subscription is { } activeSubscription)
                {
                    Task writesDrained = activeSubscription.Stream.CloseAsync();
                    activeSubscription.Unsubscribe();
                    await writesDrained;
                }
                session.LogPendingMessages();
            }

            if (ceTerminationFailedIds?.Count > 0)
            {
                string failedIdsString = string.Join(", ", ceTerminationFailedIds.Select(x => x.ToString()));
                string operation = undeploy ? "undeploy" : "deploy";
                string errorMessage = $"Stopping {operation} process because termination of other environment versions failed. Environment Ids of failed terminations: {failedIdsString}.";
                Exception ex = new(errorMessage);
                session.LogError(ex);

                foreach (CustomerEnvironment ce in customerEnvironmentsToTerminate.Where(ce => ceTerminationFailedIds.Contains(ce.Id)))
                {
                    string? logs;
                    try
                    {
                        logs = await customerPortalClient.GetCustomerEnvironmentTerminationLogs(ce.Id);
                        if (undeploy)
                        {
                            logs = UndeployLogRedactor.FormatStoredLog(logs);
                        }
                    }
                    catch (Exception logError) when (undeploy)
                    {
                        session.LogError($"Could not retrieve termination logs for Customer Environment {ce.Name} {ce.DescribeVersion()}: {UndeployLogRedactor.FormatStoredLog(logError.Message)}");
                        continue;
                    }

                    session.LogError($"\nCustomer Environment {ce.Name} {ce.DescribeVersion()} did not terminate successfully. Termination logs:\n {logs}\n");
                }

                throw ex;
            }

            session.LogInformation("Other versions terminated!");
        }
        else
        {
            session.LogInformation("There are no versions with an eligible status to be terminated.");
        }
    }

    /// <summary>
    /// Selects the log source and subscribes using a shared time limit for both steps.
    /// </summary>
    /// <param name="environmentName">The environment name to use in diagnostics.</param>
    /// <param name="versions">The environment versions scheduled for termination.</param>
    /// <returns>The log stream and its unsubscribe action, or <see langword="null"/> if live logs are unavailable.</returns>
    private async Task<(UndeployLogStream Stream, Action Unsubscribe)?> PrepareUndeployLogs(
        string environmentName, CustomerEnvironmentCollection versions)
    {
        using var preparation = new CancellationTokenSource(undeployLogPreparationTimeout ?? DefaultUndeployLogPreparationTimeout);
        try
        {
            var version = await SelectUndeployLogVersion(versions, preparation.Token);
            return version is not null ? await SubscribeToUndeployLogs(version, preparation.Token) : null;
        }
        catch (OperationCanceledException) when (preparation.IsCancellationRequested)
        {
            session.LogInformation($"Live undeploy logs are unavailable for customer environment {environmentName} because log setup timed out.");
            return null;
        }
    }

    /// <summary>
    /// Selects the version to follow using deployment status and the version-specific artifact on failed deployments.
    /// </summary>
    /// <param name="versions">The environment versions scheduled for termination.</param>
    /// <param name="cancellationToken">Cancels preparation and the wait for artifact lookups.</param>
    /// <returns>The selected version, or <see langword="null"/> if an artifact lookup fails or the collection is empty.</returns>
    private async Task<CustomerEnvironment?> SelectUndeployLogVersion(
        CustomerEnvironmentCollection versions, CancellationToken cancellationToken)
    {
        var candidates = versions
            .Where(version => version.Status != DeploymentStatus.NotDeployed)
            .OrderByDescending(version => version.Version)
            .ToArray();

        if (candidates.Length < 2)
        {
            return candidates.FirstOrDefault() ?? versions.MaxBy(version => version.Version);
        }

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (candidate.Status != DeploymentStatus.DeploymentFailed)
            {
                return candidate;
            }

            try
            {
                // Match the exact versioned artifact name looked up by the deployment engine for removal.
                string artifactName = $"CustomerEnvironment_{candidate.Name}_{candidate.Version}.zip";
                var attachments = await customerPortalClient.GetAttachmentsForEntity(candidate).WaitAsync(cancellationToken);
                if (attachments?.Any(attachment => string.Equals(attachment.Filename, artifactName, StringComparison.OrdinalIgnoreCase)) == true)
                {
                    return candidate;
                }
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                session.LogInformation($"Live undeploy logs are unavailable for customer environment {candidate.Name}. Could not determine which version to follow because the deployment artifact check failed for {candidate.DescribeVersion()}: {UndeployLogRedactor.FormatStoredLog(ex.Message)}");
                return null;
            }
        }

        // The engine also supports legacy removal without an artifact.
        return candidates[0];
    }

    /// <summary>
    /// Subscribes to the deployment topic for the selected version before termination starts.
    /// </summary>
    /// <param name="environment">The version whose deployment topic to follow.</param>
    /// <param name="cancellationToken">Cancels the wait for the transport and prevents a late subscription.</param>
    /// <returns>The log stream and its unsubscribe action, or <see langword="null"/> if subscription setup fails.</returns>
    private async Task<(UndeployLogStream Stream, Action Unsubscribe)?> SubscribeToUndeployLogs(
        CustomerEnvironment environment, CancellationToken cancellationToken)
    {
        var subject = $"CUSTOMERPORTAL.DEPLOYMENT.{environment.Id}";
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var transport = customerPortalClient is IUndeployMessageBusClient undeployClient
                ? undeployClient.GetUndeployMessageBusTransport(cancellationToken)
                : customerPortalClient.GetMessageBusTransport();
            var messageBus = await transport.WaitAsync(cancellationToken);
            var logStream = new UndeployLogStream(session);
            OnMbMessageCallback callback = (_, message) => logStream.Write(message);

            cancellationToken.ThrowIfCancellationRequested();
            session.LogInformation($"Showing live undeploy logs for customer environment {environment.Name} {environment.DescribeVersion()}...");
            session.LogDebug($"Subscribing messagebus subject {subject}");
            messageBus.Subscribe(subject, callback);
            return (logStream, () =>
            {
                if (messageBus is IUnsubscribableMessageBusTransport unsubscribable)
                {
                    try
                    {
                        unsubscribable.Unsubscribe(subject, callback);
                    }
                    catch (Exception ex)
                    {
                        session.LogDebug($"Could not unsubscribe from MessageBus subject {subject}: {UndeployLogRedactor.FormatStoredLog(ex.Message)}");
                    }
                }
            });
        }
        catch (Exception ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            session.LogInformation($"Live undeploy logs are unavailable for customer environment {environment.Name} {environment.DescribeVersion()}: {UndeployLogRedactor.FormatStoredLog(ex.Message)}");
            return null;
        }
    }
}
