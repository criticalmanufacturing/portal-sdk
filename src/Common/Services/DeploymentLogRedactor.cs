using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

internal static partial class DeploymentLogRedactor
{
    private const string UnformattableDiagnostic = "Diagnostic omitted because it could not be formatted safely.";
    private const string RedactedValue = "[REDACTED]";

    private static readonly HashSet<string> CredentialFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "token", "accesstoken", "refreshtoken", "idtoken", "securitytoken", "messagebustoken",
        "datagroupstoken", "messagebusdatagroupstoken", "personalaccesstoken", "pat", "authorization",
        "password", "clientsecret", "apikey", "accesskey", "secretaccesskey", "secretkey"
    };

    [GeneratedRegex("""
        (?ix)
        (?<prefix> (?<![\w-]) --token (?: [ \t]* = [ \t]* | (?: [ \t] | \\(?:t|u0009|u0020) )+ ) )
        (?:
            (?<quote> \\+ (?: u0022 | ["'] ) | ["'] )
            [^\r\n]*? (?: \k<quote> | (?=[\r\n]|\z) )
            | [^\s"']+
        )
        """)]
    private static partial Regex TokenOption();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+")]
    private static partial Regex JsonWebToken();

    [GeneratedRegex(@"^\[(?:trace|debug|info|information|warn|warning|error|fatal|critical)\](?=\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlainTextLogLevel();

    private static string Redact(string log)
    {
        string redactedOptions = TokenOption().Replace(log, "${prefix}${quote}[REDACTED]${quote}");
        return JsonWebToken().Replace(redactedOptions, RedactedValue);
    }

    public static JsonNode? ParseStoredLog(string? log)
    {
        if (string.IsNullOrWhiteSpace(log))
        {
            return null;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(log);
        }
        catch (JsonException)
        {
            ReadOnlySpan<char> content = log.AsSpan().TrimStart();
            bool looksLikeJson = content[0] is '{' or '"' || (content[0] == '[' && !PlainTextLogLevel().IsMatch(content));
            return JsonValue.Create(looksLikeJson ? UnformattableDiagnostic : Redact(log));
        }
        catch (ArgumentException)
        {
            return JsonValue.Create(UnformattableDiagnostic);
        }

        try
        {
            using (document)
            {
                var buffer = new ArrayBufferWriter<byte>();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    WriteRedactedValue(writer, document.RootElement);
                }

                return JsonNode.Parse(buffer.WrittenSpan);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or JsonException)
        {
            // JSON can parse successfully while still containing an invalid Unicode escape in a string.
            return JsonValue.Create(UnformattableDiagnostic);
        }
    }

    public static string FormatStoredLog(string? log)
    {
        JsonNode? node = ParseStoredLog(log);
        return node is JsonValue value && value.TryGetValue<string>(out string? text)
            ? text
            : node?.ToJsonString() ?? string.Empty;
    }

    private static void WriteRedactedValue(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                // Enumerating properties preserves repeated fields and their original order.
                writer.WriteStartObject();
                foreach (JsonProperty property in value.EnumerateObject())
                {
                    string name = property.Name;
                    writer.WritePropertyName(name);
                    if (property.Value.ValueKind != JsonValueKind.Null &&
                        CredentialFields.Contains(name.Replace("_", string.Empty).Replace("-", string.Empty)))
                    {
                        writer.WriteStringValue(RedactedValue);
                    }
                    else
                    {
                        WriteRedactedValue(writer, property.Value);
                    }
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement element in value.EnumerateArray())
                {
                    WriteRedactedValue(writer, element);
                }
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(Redact(value.GetString()!));
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }
}
