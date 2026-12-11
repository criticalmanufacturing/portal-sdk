using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cmf.CustomerPortal.BusinessObjects;
using Cmf.MessageBus.Messages;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

internal sealed class UndeployLogStream(ISession session)
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _writeLock = new();
    private bool _closed;
    private int _activeWrites;
    private TaskCompletionSource? _writesDrained;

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
