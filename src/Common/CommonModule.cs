using Cmf.CustomerPortal.Sdk.Common.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Cmf.CustomerPortal.Sdk.Common
{
    public static class CommonModule
    {
        public static void RegisterCommon(this IServiceCollection serviceCollection)
        {
            // Add Services
            serviceCollection.AddSingleton<ICustomerPortalClient, CustomerPortalClient>();
            serviceCollection.AddSingleton<IEnvironmentUtilities, EnvironmentUtilities>();
            serviceCollection.AddTransient<IEnvironmentDeploymentHandler, EnvironmentDeploymentHandler>();
            serviceCollection.AddTransient<IAppInstallationHandler, AppInstallationHandler>();
            serviceCollection.AddTransient<IArtifactsDownloaderHandler, ArtifactsDownloaderHandler>();
            serviceCollection.AddTransient<ICustomerEnvironmentServices, CustomerEnvironmentServices>();
            serviceCollection.AddTransient<ILicenseServices, LicenseServices>();
            serviceCollection.AddTransient<IQueryProxyService, QueryProxyService>();
            serviceCollection.AddTransient<IAppUninstallationHandler, AppUninstallationHandler>();
            serviceCollection.AddTransient<IDeploymentProgressTrackerFactory, DeploymentProgressTrackerFactory>();

            // Add Handlers
            serviceCollection.AddTransient<Handlers.NewEnvironmentHandler>();
            serviceCollection.AddTransient<Handlers.BlueGreenEnvironmentHandler>();
            serviceCollection.AddTransient<Handlers.BlueGreenSwitchHandler>();
            serviceCollection.AddTransient<Handlers.LoginHandler>();
            serviceCollection.AddTransient<Handlers.NewInfrastructureHandler>();
            serviceCollection.AddTransient<Handlers.GetAgentConnectionHandler>();
            serviceCollection.AddTransient<Handlers.AddManifestsHandler>();
            serviceCollection.AddTransient<Handlers.PublishPackageHandler>();
            serviceCollection.AddTransient<Handlers.InstallAppHandler>();
            serviceCollection.AddTransient<Handlers.DownloadArtifactsHandler>();
            serviceCollection.AddTransient<Handlers.UndeployEnvironmentHandler>();
            serviceCollection.AddTransient<Handlers.UninstallAppHandler>();
            serviceCollection.AddTransient<Handlers.CancelEnvironmentDeploymentHandler>();
            serviceCollection.AddTransient<Handlers.CancelAppDeploymentHandler>();
            serviceCollection.AddTransient<Handlers.GetEnvironmentHandler>();
            serviceCollection.AddTransient<Handlers.GetEnvironmentLogsHandler>();
            serviceCollection.AddTransient<Handlers.GetDeploymentPackageHandler>();
        }
    }
}
