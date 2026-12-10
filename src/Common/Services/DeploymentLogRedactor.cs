using System.Text.RegularExpressions;

namespace Cmf.CustomerPortal.Sdk.Common.Services;

internal static partial class DeploymentLogRedactor
{
    [GeneratedRegex("""(?ix)(?<prefix>(?<![\w-])--token(?:[ \t]*=[ \t]*|[ \t]+))(?:(?<quote>\\u0022|\\"|"|')[^\r\n]*?\k<quote>|[^\s"'\\]+)""")]
    private static partial Regex TokenOption();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+")]
    private static partial Regex JsonWebToken();

    public static string Redact(string log)
    {
        string redactedOptions = TokenOption().Replace(log, "${prefix}${quote}[REDACTED]${quote}");
        return JsonWebToken().Replace(redactedOptions, "[REDACTED]");
    }
}
