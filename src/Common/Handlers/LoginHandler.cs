using System.Threading.Tasks;

using Cmf.LightBusinessObjects.Infrastructure;
using Cmf.LightBusinessObjects.Infrastructure.Security.Providers;
using System;
using System.Net.Http;
using System.Threading;

namespace Cmf.CustomerPortal.Sdk.Common.Handlers
{
    /// <summary>Stores a supplied portal token or the refresh token from a browser login.</summary>
    public class LoginHandler : AbstractHandler
    {
        private readonly Func<ClientConfiguration, HttpClient, CancellationToken, Task<IAuthProvider>> _createProvider;

        /// <summary>Creates a login handler for the current portal.</summary>
        /// <param name="session">Session that stores the credential.</param>
        public LoginHandler(ISession session) : this(session, ClientConfigurationProvider.CreateAuthProviderAsync) { }

        internal LoginHandler(ISession session, Func<ClientConfiguration, HttpClient, CancellationToken, Task<IAuthProvider>> createProvider)
            : base(session ?? throw new ArgumentNullException(nameof(session)), false)
        {
            _createProvider = createProvider ?? throw new ArgumentNullException(nameof(createProvider));
        }

        /// <summary>Signs in interactively when no token is supplied.</summary>
        /// <param name="pat">Optional portal token. Interactive login supplies the OAuth refresh token returned by Product 12.</param>
        /// <returns>A task that completes after saving the credential.</returns>
        public async Task Run(string pat)
        {
            await EnsureLogin();

            Session.LogDebug("Logging in");

            if (string.IsNullOrWhiteSpace(pat))
            {
                var configuration = CmfPortalSession.CreateClientConfiguration(Session.Configuration, null);
                using var httpClient = new HttpClient();
                var provider = await _createProvider(configuration, httpClient, CancellationToken.None);
                await provider.Authenticate(CancellationToken.None);
                var refreshToken = provider.RefreshToken;
                if (string.IsNullOrWhiteSpace(refreshToken))
                {
                    throw new InvalidOperationException("Interactive login did not return a refresh token.");
                }

                pat = refreshToken;
            }

            Session.ConfigureSession(pat);
            Session.LogInformation("User successfully logged in");
        }
    }
}
