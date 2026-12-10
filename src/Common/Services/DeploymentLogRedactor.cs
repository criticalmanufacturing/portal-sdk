using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

internal static partial class DeploymentLogRedactor
{
    [GeneratedRegex("""(?ix)(?<prefix>(?<![\w-])--token(?:[ \t]*=[ \t]*|[ \t]+))(?:(?<quote>"|')[^\r\n]*?\k<quote>|[^\s"']+)""")]
    private static partial Regex TokenOption();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+")]
    private static partial Regex JsonWebToken();

    public static string Redact(string log)
    {
        string redactedOptions = TokenOption().Replace(log, "${prefix}${quote}[REDACTED]${quote}");
        return JsonWebToken().Replace(redactedOptions, "[REDACTED]");
    }

    public static JsonNode? ParseStoredLog(string? log)
    {
        if (string.IsNullOrWhiteSpace(log))
        {
            return null;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(log);
        }
        catch (JsonException)
        {
            return JsonValue.Create(Redact(log));
        }

        return RedactValues(node);
    }

    public static string FormatStoredLog(string? log)
    {
        JsonNode? node = ParseStoredLog(log);
        return node is JsonValue value && value.TryGetValue<string>(out string? text)
            ? text
            : node?.ToJsonString() ?? string.Empty;
    }

    private static JsonNode? RedactValues(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj.ToArray())
                {
                    JsonNode? redactedValue = RedactValues(value);
                    if (!ReferenceEquals(value, redactedValue))
                    {
                        obj[name] = redactedValue;
                    }
                }
                break;
            case JsonArray array:
                for (int index = 0; index < array.Count; index++)
                {
                    JsonNode? value = array[index];
                    JsonNode? redactedValue = RedactValues(value);
                    if (!ReferenceEquals(value, redactedValue))
                    {
                        array[index] = redactedValue;
                    }
                }
                break;
            case JsonValue value when value.TryGetValue<string>(out string? text):
                return JsonValue.Create(Redact(text));
        }

        return node;
    }
}
