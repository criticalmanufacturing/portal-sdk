using System;
using System.Text.Json;
using Cmf.MessageBus.Messages;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

internal sealed class UndeployLogStream(ISession session)
{
    public void Write(MbMessage message)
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
                if (property.NameEquals("Data"))
                {
                    session.LogInformation(UndeployLogRedactor.FormatStoredLog(property.Value.GetRawText()));
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            session.LogDebug("Could not read a live undeploy log message.");
        }
    }
}
