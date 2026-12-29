using System;
using Microsoft.Extensions.Configuration;

namespace Cmf.CustomerPortal.Sdk.Common;

internal static class PortalEndpoint
{
    internal static Uri Resolve(IConfiguration configuration) =>
        Find(configuration) ?? throw new InvalidOperationException("Configure ClientConfiguration:EnvironmentUrl for the portal.");

    internal static Uri? Find(IConfiguration? configuration)
    {
        var host = configuration?["ClientConfiguration:HostAddress"];
        var address = configuration?["ClientConfiguration:EnvironmentUrl"];
        if (!string.IsNullOrWhiteSpace(host))
        {
            var useSsl = bool.Parse(configuration!["ClientConfiguration:UseSsl"] ?? "true");
            address = $"{(useSsl ? "https" : "http")}://{host}";
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttps && endpoint.Scheme != Uri.UriSchemeHttp) ||
            endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
        {
            throw new InvalidOperationException("The portal URL must be an HTTP or HTTPS base address without credentials, query or fragment.");
        }

        return new Uri(endpoint.AbsoluteUri.TrimEnd('/') + "/");
    }
}
