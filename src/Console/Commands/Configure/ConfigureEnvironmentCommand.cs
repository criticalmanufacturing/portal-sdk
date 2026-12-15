using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Handlers;
using Cmf.CustomerPortal.Sdk.Console.Base;
using Cmf.CustomerPortal.Sdk.Console.Extensions;
using System.CommandLine;
using System.Threading.Tasks;

namespace Cmf.CustomerPortal.Sdk.Console.Commands.Configure;

/// <summary>
/// <c>configure env &lt;name&gt;</c>: configures a new version of an existing Customer Environment, as
/// <c>deploy env</c> does, without deploying it.
/// </summary>
class ConfigureEnvironmentCommand : BaseCommand
{
    private readonly Argument<string> nameArgument = new("name") { Description = Resources.ArgExistingEnvironmentNameHelp };

    private readonly ReplaceTokensExtension replaceTokens;

    // the deploy env options that configure an existing Customer Environment, in the same order
    private readonly CommonParametersExtension commonParameters = new();
    private readonly EnvironmentPackageOptionsExtension packageOptions = new();

    public ConfigureEnvironmentCommand() : base("env", Resources.NounConfigureEnvironmentHelp)
    {
        Aliases.Add("environment");
        Arguments.Add(nameArgument);

        replaceTokens = Use(new ReplaceTokensExtension());
        Options.Add(commonParameters.Description);
        Options.Add(commonParameters.Parameters);
        Options.Add(commonParameters.Target);
        Options.Add(packageOptions.Package);
        Options.Add(packageOptions.License);

        SetAction(ConfigureHandler);
    }

    private async Task ConfigureHandler(ParseResult parseResult)
    {
        CreateSession(parseResult);
        ConfigureEnvironmentHandler configureEnvironmentHandler = ServiceLocator.Get<ConfigureEnvironmentHandler>();

        await configureEnvironmentHandler.Run(
            parseResult.GetValue(nameArgument),
            parseResult.GetValue(commonParameters.Parameters),
            parseResult.GetValue(replaceTokens.ReplaceTokens),
            parseResult.GetValue(commonParameters.Description),
            commonParameters.GetDeploymentTarget(parseResult),
            parseResult.GetValue(packageOptions.Package),
            parseResult.GetValue(packageOptions.License));
    }
}
