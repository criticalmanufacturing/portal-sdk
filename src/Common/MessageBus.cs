using System;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cmf.Foundation.BusinessOrchestration.ApplicationSettingManagement.InputObjects;
using Cmf.MessageBus;
using Cmf.MessageBus.Client;
using Cmf.CustomerPortal.Sdk.Common.Services;

namespace Cmf.CustomerPortal.Sdk.Common;

public interface IMessageBusTransport
{
    void Subscribe(string subject, OnMbMessageCallback handler);
}

/// <summary>
/// A MessageBus transport that can remove individual subscriptions.
/// </summary>
public interface IUnsubscribableMessageBusTransport : IMessageBusTransport
{
    /// <summary>
    /// Removes a message callback from a subject.
    /// </summary>
    /// <param name="subject">The subject that the callback subscribed to.</param>
    /// <param name="handler">The callback to remove.</param>
    void Unsubscribe(string subject, OnMbMessageCallback handler);
}

public class MessageBusTransportAdapter(Transport transport) : IUnsubscribableMessageBusTransport
{
    public void Subscribe(string subject, OnMbMessageCallback handler)
    {
        transport.Subscribe(subject, handler);
    }

    /// <inheritdoc/>
    public void Unsubscribe(string subject, OnMbMessageCallback handler)
    {
        transport.Unsubscribe(subject, handler);
    }
}

/// <summary>
/// Provides a MessageBus transport for optional live undeploy logs.
/// </summary>
internal interface IUndeployMessageBusClient
{
    /// <summary>
    /// Gets the transport configured to redact diagnostics and report connection failures at debug level.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait for transport setup.</param>
    /// <returns>The connected MessageBus transport.</returns>
    Task<IMessageBusTransport> GetUndeployMessageBusTransport(CancellationToken cancellationToken);
}

public partial class CustomerPortalClient : IUndeployMessageBusClient
{
    private readonly SemaphoreSlim _transportLock = new(1, 1);
    private const string jwtTenantNameKey = "tenantName";

    private IMessageBusTransport? _transport;
    private IMessageBusTransport? _undeployTransport;

    /// <summary>
    /// Gets the standard MessageBus transport for the client.
    /// </summary>
    /// <returns>The connected MessageBus transport.</returns>
    public Task<IMessageBusTransport> GetMessageBusTransport() => GetMessageBusTransport(forUndeploy: false);

    /// <inheritdoc/>
    Task<IMessageBusTransport> IUndeployMessageBusClient.GetUndeployMessageBusTransport(CancellationToken cancellationToken) =>
        GetMessageBusTransport(forUndeploy: true, cancellationToken);

    /// <summary>
    /// Reuses or connects the transport for the requested diagnostic mode.
    /// </summary>
    /// <param name="forUndeploy">Selects the transport that redacts diagnostics for undeploy.</param>
    /// <param name="cancellationToken">Cancels the wait for transport setup.</param>
    /// <returns>The connected MessageBus transport for the requested mode.</returns>
    private async Task<IMessageBusTransport> GetMessageBusTransport(bool forUndeploy, CancellationToken cancellationToken = default)
    {
        var cachedTransport = forUndeploy ? _undeployTransport : _transport;
        if (cachedTransport != null)
        {
            return cachedTransport;
        }

        if (!await _transportLock.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken))
        {
            throw new TimeoutException("Timed out waiting to configure MessageBus transport.");
        }

        try
        {
            cachedTransport = forUndeploy ? _undeployTransport : _transport;
            if (cachedTransport != null)
            {
                return cachedTransport;
            }

            session.LogDebug($"Configuring message bus...");

            // create new transport using the config
            cancellationToken.ThrowIfCancellationRequested();
            var applicationBootInformation =
                await new GetApplicationBootInformationInput().GetApplicationBootInformationAsync(true).WaitAsync(cancellationToken);
            var transportConfig = JsonSerializer.Deserialize<TransportConfig>(applicationBootInformation.TransportConfig);
            if (transportConfig == null)
            {
                throw new InvalidOperationException("Failed to deserialize MessageBus transport configuration.");
            }
            
            transportConfig.ApplicationName = "Customer Portal Client (PortalSDK)";
            transportConfig.TenantName = new JwtSecurityTokenHandler()
                .ReadJwtToken(applicationBootInformation.MessageBusToken).Payload[jwtTenantNameKey].ToString();
            transportConfig.SecurityToken = applicationBootInformation.MessageBusToken;
            Transport messageBus = new Transport(transportConfig);
            messageBus.SetDataGroupToken(applicationBootInformation.MessageBusDataGroupsToken);

            // The transport reuses its security token on every reconnect, so refresh it when the MessageBus rejects it
            // TODO: once DevOps Center is updated to v12, the MessageBus uses the same access token as the LBOs, so it is
            // enough to update the MessageBus security token with that same value, and MessageBusTokenRefresher can be dropped.
            var tokenRefresher = new MessageBusTokenRefresher(session, FetchMessageBusTokens, tokens =>
            {
                messageBus.SetSecurityToken(tokens.SecurityToken);
                messageBus.SetDataGroupToken(tokens.DataGroupsToken);
            }, formatDiagnostic: forUndeploy ? UndeployLogRedactor.FormatStoredLog : null);

            await ConnectMessageBusAsync(messageBus, tokenRefresher, TimeSpan.FromSeconds(15), forUndeploy, cancellationToken);
            var adapter = new MessageBusTransportAdapter(messageBus);
            if (forUndeploy)
            {
                _undeployTransport = adapter;
            }
            else
            {
                _transport = adapter;
            }
            return adapter;
        }
        finally
        {
            _transportLock.Release();
        }

    }

    /// <summary>
    /// Registers transport diagnostics and token refresh, then starts the MessageBus connection.
    /// </summary>
    /// <param name="messageBus">The transport to start.</param>
    /// <param name="tokenRefresher">Refreshes credentials when the transport rejects its token.</param>
    /// <param name="timeout">The maximum time to wait for the connection.</param>
    /// <param name="forUndeploy">Redacts diagnostics and reports transport exceptions at debug level.</param>
    /// <param name="cancellationToken">Cancels the wait for the connection.</param>
    /// <returns>A task that completes once the transport is connected.</returns>
    /// <exception cref="TimeoutException">The transport did not connect within <paramref name="timeout"/>.</exception>
    /// <exception cref="OperationCanceledException">The connection wait was canceled.</exception>
    internal async Task ConnectMessageBusAsync(
        Transport messageBus, MessageBusTokenRefresher tokenRefresher, TimeSpan timeout,
        bool forUndeploy, CancellationToken cancellationToken = default)
    {
        var connection = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Connection.ConnectHandler onConnected = () => connection.TrySetResult();
        void LogDiagnostic(string message) => session.LogDebug(forUndeploy ? UndeployLogRedactor.FormatStoredLog(message) : message);

        messageBus.Connected += onConnected;
        messageBus.Connected += () => session.LogDebug("Message Bus Connect!");
        messageBus.Disconnected += () => session.LogDebug("Message Bus Disconnected!");
        messageBus.InformationMessage += LogDiagnostic;
        messageBus.Exception += message =>
        {
            if (forUndeploy)
            {
                // Live logs are optional during undeploy. The caller reports terminal operation errors.
                LogDiagnostic(message);
            }
            else
            {
                session.LogError(new Exception(message));
            }
            tokenRefresher.OnTransportException(message);
        };

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            messageBus.Start();
            if (!messageBus.IsConnected)
            {
                await Task.WhenAny(connection.Task, Task.Delay(timeout, cancellationToken));
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!messageBus.IsConnected)
            {
                var error = new TimeoutException("Timed out waiting for client to connect to MessageBus");
                if (!forUndeploy)
                {
                    session.LogError(error);
                }
                throw error;
            }
        }
        catch when (forUndeploy)
        {
            messageBus.Stop();
            throw;
        }
        finally
        {
            messageBus.Connected -= onConnected;
        }

        session.LogDebug("Message Bus connected with success!");
    }

    private static async Task<MessageBusTokens> FetchMessageBusTokens()
    {
        var applicationBootInformation =
            await new GetApplicationBootInformationInput().GetApplicationBootInformationAsync(true);
        return new MessageBusTokens(applicationBootInformation.MessageBusToken, applicationBootInformation.MessageBusDataGroupsToken);
    }
}
