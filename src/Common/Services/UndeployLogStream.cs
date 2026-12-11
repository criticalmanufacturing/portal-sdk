using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cmf.CustomerPortal.BusinessObjects;
using Cmf.MessageBus.Messages;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

/// <summary>
/// Writes live undeploy logs and tracks terminal events and callbacks that are still writing.
/// </summary>
/// <param name="session">The session that receives log lines and diagnostics.</param>
internal sealed class UndeployLogStream(ISession session)
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _writeLock = new();
    private bool _closed;
    private int _activeWrites;
    private TaskCompletionSource? _writesDrained;

    /// <summary>
    /// Waits for a termination event for at most the specified time.
    /// </summary>
    /// <param name="timeout">The maximum time to keep listening for a terminal event.</param>
    /// <returns>A task that completes when a terminal event arrives or the wait expires.</returns>
    public async Task WaitForCompletionAsync(TimeSpan timeout)
    {
        try
        {
            await _completion.Task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            // Some terminations finish without an event on the topic.
        }
    }

    /// <summary>
    /// Processes a MessageBus message while the stream accepts new callbacks.
    /// </summary>
    /// <param name="message">The message received on the deployment topic.</param>
    public void Write(MbMessage message)
    {
        lock (_writeLock)
        {
            if (_closed)
            {
                return;
            }

            _activeWrites++;
        }

        try
        {
            WriteMessage(message);
        }
        finally
        {
            lock (_writeLock)
            {
                if (--_activeWrites == 0)
                {
                    _writesDrained?.TrySetResult();
                }
            }
        }
    }

    /// <summary>
    /// Stops accepting new callbacks and waits for callbacks already writing to the session.
    /// </summary>
    /// <returns>A task that completes when the session can drain its pending log messages.</returns>
    public Task CloseAsync()
    {
        lock (_writeLock)
        {
            _closed = true;
            if (_activeWrites == 0)
            {
                return Task.CompletedTask;
            }

            _writesDrained ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _writesDrained.Task;
        }
    }

    /// <summary>
    /// Reads the message payload, writes redacted log lines, and signals a terminal deployment status.
    /// </summary>
    /// <param name="message">The message received on the deployment topic.</param>
    private void WriteMessage(MbMessage message)
    {
        if (string.IsNullOrWhiteSpace(message?.Data))
        {
            return;
        }

        try
        {
            using JsonDocument envelope = JsonDocument.Parse(message.Data);
            using JsonDocument? unwrapped = envelope.RootElement.ValueKind == JsonValueKind.String
                ? JsonDocument.Parse(envelope.RootElement.GetString()!)
                : null;
            JsonElement payload = unwrapped?.RootElement ?? envelope.RootElement;
            foreach (JsonProperty property in payload.EnumerateObject())
            {
                if (property.NameEquals("Data") && property.Value.ValueKind != JsonValueKind.Null)
                {
                    session.LogInformation(UndeployLogRedactor.FormatStoredLog(property.Value.GetRawText()));
                }
            }

            if (payload.TryGetProperty("DeploymentStatus", out JsonElement status) &&
                status.ValueKind == JsonValueKind.Number &&
                status.TryGetInt32(out int value) &&
                (DeploymentStatus)value is DeploymentStatus.Terminated or DeploymentStatus.TerminationFailed)
            {
                _completion.TrySetResult();
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            session.LogDebug("Could not read a live undeploy log message.");
        }
    }
}
