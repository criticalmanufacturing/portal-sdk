using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Orchestration.CustomerEnvironmentManagement.InputObjects;
using Cmf.Foundation.Common.Base;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

public class EnvironmentDeploymentHandler(
    ISession session,
    IFileSystem fileSystem,
    ICustomerPortalClient customerPortalClient,
    IArtifactsDownloaderHandler artifactsDownloaderHandler,
    IDeploymentProgressTrackerFactory deploymentProgressTrackerFactory
)
    : IEnvironmentDeploymentHandler
{
    private bool _isDeploymentFinished = false;
    private bool _hasDeploymentFailed = false;

    #region Private Methods
    private async Task ProcessEnvironmentDeployment(CustomerEnvironment environment, DeploymentTarget? target, DirectoryInfo outputDir)
    {
        switch (target)
        {
            case DeploymentTarget.dockerswarm:
            case DeploymentTarget.KubernetesOnPremisesTarget:
            case DeploymentTarget.OpenShiftOnPremisesTarget:
                string outputPath = outputDir != null ? outputDir.FullName : fileSystem.Path.Combine(fileSystem.Directory.GetCurrentDirectory(), "out");
                bool success = await artifactsDownloaderHandler.Handle(environment, outputPath);
                if (success)
                {
                    session.LogInformation($"Customer Environment created at {outputPath}");
                }
                break;
            default:
                break;
        }
    }

    #endregion
    public async Task Handle(bool interactive, CustomerEnvironment customerEnvironment, DeploymentTarget? deploymentTarget, DirectoryInfo outputDir, double? minutesTimeoutMainTask, double? minutesTimeoutToGetSomeMBMsg = null, Func<Task> startDeployment = null, Func<Task<bool>> manualSwitchReady = null)
    {
        // assign the timeout of main task to deploy
        TimeSpan timeoutMainTask = minutesTimeoutMainTask > 0 ? TimeSpan.FromMinutes(minutesTimeoutMainTask.Value) : TimeSpan.FromHours(6); // same timeout as RING (6 hours)


        // assign the timeout of don't receive any message from portal by MB
        TimeSpan timeoutToGetSomeMBMessageTask = minutesTimeoutToGetSomeMBMsg > 0 ? TimeSpan.FromMinutes(minutesTimeoutToGetSomeMBMsg.Value) : TimeSpan.FromMinutes(30);

        var messageBus = await customerPortalClient.GetMessageBusTransport();
        var subject = $"CUSTOMERPORTAL.DEPLOYMENT.{customerEnvironment.Id}";

        session.LogDebug($"Subscribing messagebus subject {subject}");

        // initialize tracker (typed parsing built-in)
        var progressTracker = deploymentProgressTrackerFactory.CreateEnvironmentDeploymentTracker();
        messageBus.Subscribe(subject, progressTracker.ProcessDeploymentMessage);

        // start deployment
        var startDeploymentInput = new StartDeploymentInput
        {
            CustomerEnvironment = customerEnvironment
        };

        if (interactive)
        {
            Utils.LogCustomerEnvironmentUrl(
                "Configure the environment and start the installation at",
                session,
                customerEnvironment
            );
            session.LogInformation($"Waiting for user configuration...");
        }
        else
        {
            session.LogInformation($"Starting deployment of environment {customerEnvironment.Name}...");
            if (startDeployment == null)
            {
                await startDeploymentInput.StartDeploymentAsync(true);
            }
            else
            {
                await startDeployment();
            }
        }

        using (CancellationTokenSource cancellationTokenMainTask = new CancellationTokenSource(timeoutMainTask))
        {
            // The variable 'utcOfLastMessageReceived' will be set with the UTC of last message received on message bus (on ProcessDeploymentMessage()).
            // This 'cancellationTokenMBMessageReceived' will be restarted if the time past between 'utcOfLastMessageReceived' and the current datetime
            // is less than 'timeoutToGetSomeMBMessageTask'.
            CancellationTokenSource cancellationTokenMBMessageReceived = new CancellationTokenSource(timeoutToGetSomeMBMessageTask);

            // The compositeTokenSource will be a composed token between the cancellationTokenMainTask and the cancellationTokenMBMessageReceived. The first ending returns the exception.
            CancellationTokenSource compositeTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationTokenMainTask.Token, cancellationTokenMBMessageReceived.Token);

            CancellationTokenSource _cancellationTokenDeploymentQueued = new CancellationTokenSource(timeoutToGetSomeMBMessageTask);
            CancellationTokenSource compositeTokenSourceWithDeploymentQueued = CancellationTokenSource.CreateLinkedTokenSource(cancellationTokenMainTask.Token, cancellationTokenMBMessageReceived.Token, _cancellationTokenDeploymentQueued.Token);
            bool manualSwitchReadyLogged = false;
            DateTime nextManualSwitchReadinessCheck = DateTime.MinValue;

            await Task.Run(() => progressTracker.ShowLoadingIndicator(compositeTokenSourceWithDeploymentQueued.Token));

            while (!this._isDeploymentFinished)
            {
                if (progressTracker.HasStarted && _cancellationTokenDeploymentQueued != null && !_cancellationTokenDeploymentQueued.IsCancellationRequested)
                {
                    _cancellationTokenDeploymentQueued.Cancel();
                    compositeTokenSourceWithDeploymentQueued.Dispose();
                }

                session.LogPendingMessages();

                if (!manualSwitchReadyLogged && manualSwitchReady != null && DateTime.UtcNow >= nextManualSwitchReadinessCheck)
                {
                    nextManualSwitchReadinessCheck = DateTime.UtcNow.AddSeconds(2);
                    if (await manualSwitchReady())
                    {
                        session.LogInformation("Green is ready for manual Blue/Green switch; waiting for an explicit switch request...");
                        manualSwitchReadyLogged = true;
                    }
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(0.1), compositeTokenSource.Token);
                }
                catch (TaskCanceledException)
                {
                    if (cancellationTokenMainTask.Token.IsCancellationRequested)
                    {
                        cancellationTokenMBMessageReceived?.Dispose();
                        compositeTokenSource?.Dispose();
                        compositeTokenSourceWithDeploymentQueued?.Dispose();
                        _cancellationTokenDeploymentQueued?.Dispose();

                        throw new TaskCanceledException($"Deployment Failed! The deployment timed out after {timeoutMainTask.TotalMinutes} minutes waiting for deployment to be finished.");
                    }

                    if (cancellationTokenMBMessageReceived.Token.IsCancellationRequested)
                    {
                        if (DeploymentProgressTrackerBase.UtcOfLastMessageReceived == null || (DateTime.UtcNow - DeploymentProgressTrackerBase.UtcOfLastMessageReceived.Value) >= timeoutToGetSomeMBMessageTask)
                        {
                            compositeTokenSource?.Dispose();
                            cancellationTokenMBMessageReceived?.Dispose();
                            _cancellationTokenDeploymentQueued?.Dispose();
                            compositeTokenSourceWithDeploymentQueued?.Dispose();

                            throw new TaskCanceledException($"Deployment Failed! The deployment timed out after {timeoutToGetSomeMBMessageTask.TotalMinutes} minutes because the SDK client did not receive additional expected messages on MessageBus from the portal and the installation is not finished.");
                        }
                        else
                        {
                            cancellationTokenMBMessageReceived.Dispose();
                            compositeTokenSource.Dispose();
                            cancellationTokenMBMessageReceived = new CancellationTokenSource(timeoutToGetSomeMBMessageTask - (DateTime.UtcNow - DeploymentProgressTrackerBase.UtcOfLastMessageReceived.Value));
                            compositeTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationTokenMainTask.Token, cancellationTokenMBMessageReceived.Token);
                        }
                    }
                }

                if (progressTracker.HasFinished)
                {
                    if (progressTracker.HasFailed)
                    {
                        _hasDeploymentFailed = true;
                    }
                    _isDeploymentFinished = true;
                }
            }
            compositeTokenSource?.Dispose();
            cancellationTokenMBMessageReceived?.Dispose();
            _cancellationTokenDeploymentQueued?.Dispose();
            compositeTokenSourceWithDeploymentQueued?.Dispose();
        }
        if (_hasDeploymentFailed)
        {
            throw new Exception("Deployment Failed! Check the logs for more information");
        }

        await ProcessEnvironmentDeployment(customerEnvironment, deploymentTarget, outputDir);
    }

    /// <inheritdoc/>
    public async Task<List<long>> WaitForEnvironmentsToBeTerminated(CustomerEnvironmentCollection customerEnvironments)
    {
        ArgumentNullException.ThrowIfNull(customerEnvironments);

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        var waitPeriod = TimeSpan.FromSeconds(5);
        var ids = new HashSet<long>(customerEnvironments.Select(ce => ce.Id));
        List<long> failedIds = [];

        try
        {
            while (ids.Count > 0)
            {
                var checkedCustomerEnvironments = await customerPortalClient
                    .GetCustomerEnvironmentsById([.. ids])
                    .WaitAsync(timeout.Token);
                foreach (var ce in checkedCustomerEnvironments)
                {
                    // keep track of which environments have already been terminated
                    if ((ce.Status == DeploymentStatus.Terminated || ce.Status == DeploymentStatus.TerminationFailed) &&
                        ce.UniversalState == UniversalState.Terminated)
                    {
                        ids.Remove(ce.Id);

                        if (ce.Status == DeploymentStatus.TerminationFailed)
                        {
                            failedIds.Add(ce.Id);
                        }
                    }
                }

                session.LogPendingMessages();
                if (ids.Count > 0)
                {
                    await Task.Delay(waitPeriod, timeout.Token);
                }
            }
            return failedIds;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"Timeout while waiting for Customer Environment {customerEnvironments.First().Name} versions to be terminated.");
        }
    }

}
