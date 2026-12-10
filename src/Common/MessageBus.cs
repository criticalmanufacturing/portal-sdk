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

    /// <summary>
    /// Removes a message callback from a subject.
    /// </summary>
    /// <param name="subject">The subject that the callback subscribed to.</param>
    /// <param name="handler">The callback to remove.</param>
    void Unsubscribe(string subject, OnMbMessageCallback handler);
}

public class MessageBusTransportAdapter(Transport transport) : IMessageBusTransport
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

            // Register events
            messageBus.Connected += () => { session.LogDebug("Message Bus Connect!"); };

            messageBus.Disconnected += () => { session.LogDebug("Message Bus Disconnected!"); };

            messageBus.InformationMessage += session.LogDebug;

            messageBus.Exception += message =>
            {
                session.LogError(new Exception(message));
                tokenRefresher.OnTransportException(message);
            };

            // start the message bus and wait up to 15s for connection
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Connection.ConnectHandler onConnected = () => tcs.TrySetResult(true);
            messageBus.Connected += onConnected;

            bool connected;
            try
            {
                messageBus.Start();
                if (!messageBus.IsConnected)
                {
                    await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(15)));
                }

                connected = messageBus.IsConnected;
            }
            finally
            {
                messageBus.Connected -= onConnected;
            }

            // if we failed to setup the message bus, throw error
            if (!connected)
            {
                var error = new TimeoutException("Timed out waiting for client to connect to MessageBus");
                session.LogError(error);
                throw error;
            }

            session.LogDebug("Message Bus connected with success!");

            _transport = new MessageBusTransportAdapter(messageBus);
        }
        finally
        {
            _transportLock.Release();
        }

        return _transport;
    }

    private static async Task<MessageBusTokens> FetchMessageBusTokens()
    {
        var applicationBootInformation =
            await new GetApplicationBootInformationInput().GetApplicationBootInformationAsync(true);
        return new MessageBusTokens(applicationBootInformation.MessageBusToken, applicationBootInformation.MessageBusDataGroupsToken);
    }
}
