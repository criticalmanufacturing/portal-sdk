using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Handlers;
using Cmf.CustomerPortal.Sdk.Console.Base;
using System.CommandLine;
using System.Threading.Tasks;

namespace Cmf.CustomerPortal.Sdk.Console.Commands.Switch;

class SwitchEnvironmentCommand : BaseCommand
{
    private readonly Argument<string> nameArgument = new("name") { Description = Resources.ArgExistingEnvironmentNameHelp };
    private readonly Option<bool> resumeOption = new("--resume") { Description = Resources.BlueGreenSwitchResumeHelp };

    public SwitchEnvironmentCommand() : base("env", Resources.NounSwitchEnvironmentHelp)
    {
        Aliases.Add("environment");
        Arguments.Add(nameArgument);
        Options.Add(resumeOption);
        SetAction(SwitchEnvironment);
    }

    public override string PreviewMessage => Resources.SwitchEnvironmentPreview;

    private async Task SwitchEnvironment(ParseResult parseResult)
    {
        CreateSession(parseResult);
        BlueGreenSwitchHandler handler = ServiceLocator.Get<BlueGreenSwitchHandler>();
        await handler.Run(parseResult.GetValue(nameArgument), parseResult.GetValue(resumeOption));
    }
}
