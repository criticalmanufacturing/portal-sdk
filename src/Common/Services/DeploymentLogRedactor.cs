using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

internal static partial class DeploymentLogRedactor
{
    private const string UnformattableDiagnostic = "Diagnostic omitted because it could not be formatted safely.";
    private const string RedactedValue = "[REDACTED]";
    private const int MaxEmbeddedJsonDepth = 8;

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
            (?<quote> \\+ (?: u0022 | ["'] ) )
            (?:(?!(?<!\\)\k<quote>)[^\r\n])*
            (?: (?<!\\)\k<quote> | (?=[\r\n]|\z) )
            | (?<quote> ["'] )
            (?:(?!\k<quote>)(?>\\[^\r\n]|[^\r\n]))*
            (?: \k<quote> | (?=[\r\n]|\z) )
            | [^\s"']+
        )
        """)]
    private static partial Regex TokenOption();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+")]
    private static partial Regex JsonWebToken();

    [GeneratedRegex(@"^(?:\[[A-Za-z0-9][A-Za-z0-9_.:/@+, -]*\][ \t]*)+(?=\s|:|$)")]
    private static partial Regex PlainTextLogPrefix();

    [GeneratedRegex("""
        (?x)
        \{ (?=\s*(?:"|\}|\z))
        | \[ (?=\s*(?:[\[\]{"0-9-]|true\b|false\b|null\b|\z))
        | " (?=\s*(?:[\{\[]|\\+u00(?:7b|5b)))
        """, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JsonFragmentStart();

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

        try
        {
            return JsonNode.Parse(RedactJson(log, embeddedDepth: 0).WrittenSpan);
        }
        catch (JsonException)
        {
            return JsonValue.Create(RedactPlainText(log, embeddedDepth: 0));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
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

    private static bool LooksLikeJson(string log)
    {
        ReadOnlySpan<char> content = log.AsSpan().TrimStart();
        if (!content.IsEmpty && content[0] == '\uFEFF')
        {
            content = content[1..].TrimStart();
        }

        return !content.IsEmpty && (content[0] is '{' or '"' || (content[0] == '[' && !PlainTextLogPrefix().IsMatch(content)));
    }

    private static ArrayBufferWriter<byte> RedactJson(string log, int embeddedDepth)
    {
        using JsonDocument document = JsonDocument.Parse(log);
        return RedactJson(document.RootElement, embeddedDepth);
    }

    private static ArrayBufferWriter<byte> RedactJson(JsonElement value, int embeddedDepth)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteRedactedValue(writer, value, embeddedDepth);
        }

        return buffer;
    }

    private static string RedactTextValue(string text, int embeddedDepth)
    {
        if (!LooksLikeJson(text))
        {
            return RedactPlainText(text, embeddedDepth);
        }

        if (embeddedDepth >= MaxEmbeddedJsonDepth)
        {
            return UnformattableDiagnostic;
        }

        try
        {
            return Encoding.UTF8.GetString(RedactJson(text, embeddedDepth + 1).WrittenSpan);
        }
        catch (JsonException)
        {
            return RedactPlainText(text, embeddedDepth);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return UnformattableDiagnostic;
        }
    }

    private static string RedactPlainText(string text, int embeddedDepth)
    {
        StringBuilder? result = null;
        byte[]? utf8 = null;
        int textOffset = 0;
        int byteOffset = 0;
        int searchOffset = 0;
        bool startsWithJson = LooksLikeJson(text);
        int contentOffset = text.Length - text.AsSpan().TrimStart().Length;
        Match token = TokenOption().Match(text);
        while (searchOffset < text.Length)
        {
            Match match = JsonFragmentStart().Match(text, searchOffset);
            if (!match.Success)
            {
                break;
            }

            if (text[match.Index] == '[' && PlainTextLogPrefix().IsMatch(text.AsSpan(match.Index)))
            {
                searchOffset = match.Index + 1;
                continue;
            }

            while (token.Success && token.Index + token.Length <= match.Index)
            {
                token = token.NextMatch();
            }

            if (token.Success && token.Index < match.Index)
            {
                // Keep the entire argument together for redaction, even when its value contains JSON.
                searchOffset = token.Index + token.Length;
                continue;
            }

            bool isLeadingJson = result is null && startsWithJson;
            if (isLeadingJson && match.Index != contentOffset)
            {
                return UnformattableDiagnostic;
            }

            result ??= new StringBuilder(text.Length);
            result.Append(Redact(text[textOffset..match.Index]));
            if (embeddedDepth >= MaxEmbeddedJsonDepth)
            {
                return isLeadingJson ? UnformattableDiagnostic : result.Append(UnformattableDiagnostic).ToString();
            }

            utf8 ??= Encoding.UTF8.GetBytes(text);
            int fragmentOffset = byteOffset + Encoding.UTF8.GetByteCount(text.AsSpan(textOffset, match.Index - textOffset));
            var reader = new Utf8JsonReader(utf8.AsSpan(fragmentOffset));
            try
            {
                using JsonDocument fragment = JsonDocument.ParseValue(ref reader);
                result.Append(Encoding.UTF8.GetString(RedactJson(fragment.RootElement, embeddedDepth + 1).WrittenSpan));
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
            {
                // A truncated fragment can still contain a credential after the last complete token.
                return isLeadingJson ? UnformattableDiagnostic : result.Append(UnformattableDiagnostic).ToString();
            }

            int fragmentLength = (int)reader.BytesConsumed;
            textOffset = match.Index + Encoding.UTF8.GetCharCount(utf8.AsSpan(fragmentOffset, fragmentLength));
            searchOffset = textOffset;
            byteOffset = fragmentOffset + fragmentLength;
            if (token.Success && token.Index < textOffset)
            {
                token = TokenOption().Match(text, textOffset);
            }
        }

        if (result is not null)
        {
            return result.Append(Redact(text[textOffset..])).ToString();
        }

        return startsWithJson ? UnformattableDiagnostic : Redact(text);
    }

    private static void WriteRedactedValue(Utf8JsonWriter writer, JsonElement value, int embeddedDepth)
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
                        WriteRedactedValue(writer, property.Value, embeddedDepth);
                    }
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement element in value.EnumerateArray())
                {
                    WriteRedactedValue(writer, element, embeddedDepth);
                }
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(RedactTextValue(value.GetString()!, embeddedDepth));
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }
}
