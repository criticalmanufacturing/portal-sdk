using System;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cmf.Foundation.BusinessOrchestration.ApplicationSettingManagement.InputObjects;
using Cmf.MessageBus;
using Cmf.MessageBus.Client;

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

public partial class CustomerPortalClient
{
    private readonly SemaphoreSlim _transportLock = new(1, 1);
    private const string jwtTenantNameKey = "tenantName";

    private IMessageBusTransport? _transport;


    public async Task<IMessageBusTransport> GetMessageBusTransport()
    {
        if (_transport != null)
        {
            return _transport;
        }

        if (!await _transportLock.WaitAsync(TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("Timed out waiting to configure MessageBus transport.");
        }

        try
        {
            if (_transport != null)
            {
                return _transport;
            }

            session.LogDebug($"Configuring message bus...");

            // create new transport using the config
            var applicationBootInformation =
                await new GetApplicationBootInformationInput().GetApplicationBootInformationAsync(true);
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
            });

            await ConnectMessageBusAsync(messageBus, tokenRefresher, TimeSpan.FromSeconds(15));
            _transport = new MessageBusTransportAdapter(messageBus);
        }
        finally
        {
            _transportLock.Release();
        }

        return _transport;
    }

    internal async Task ConnectMessageBusAsync(Transport messageBus, MessageBusTokenRefresher tokenRefresher, TimeSpan timeout)
    {
        var connection = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool connectionEstablished = false;
        Connection.ConnectHandler onConnected = () => connection.TrySetResult();

        messageBus.Connected += onConnected;
        messageBus.Connected += () => session.LogDebug("Message Bus Connect!");
        messageBus.Disconnected += () => session.LogDebug("Message Bus Disconnected!");
        messageBus.InformationMessage += session.LogDebug;
        messageBus.Exception += message =>
        {
            if (Volatile.Read(ref connectionEstablished))
            {
                session.LogError(new Exception(message));
            }
            else
            {
                // The caller decides how to report startup failures, including an optional live-log connection.
                session.LogDebug(message);
            }

            tokenRefresher.OnTransportException(message);
        };

        try
        {
            messageBus.Start();
            if (!messageBus.IsConnected)
            {
                await Task.WhenAny(connection.Task, Task.Delay(timeout));
            }

            if (!messageBus.IsConnected)
            {
                throw new TimeoutException("Timed out waiting for client to connect to MessageBus");
            }
        }
        catch
        {
            messageBus.Stop();
            throw;
        }
        finally
        {
            messageBus.Connected -= onConnected;
        }

        Volatile.Write(ref connectionEstablished, true);
        session.LogDebug("Message Bus connected with success!");
    }

    private static async Task<MessageBusTokens> FetchMessageBusTokens()
    {
        var applicationBootInformation =
            await new GetApplicationBootInformationInput().GetApplicationBootInformationAsync(true);
        return new MessageBusTokens(applicationBootInformation.MessageBusToken, applicationBootInformation.MessageBusDataGroupsToken);
    }
}
