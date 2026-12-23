using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Handlers;
using Cmf.CustomerPortal.Sdk.Powershell.Base;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Cmf.CustomerPortal.Sdk.Powershell;

[Cmdlet(VerbsLifecycle.Start, "BlueGreenSwitch")]
public class StartBlueGreenSwitch : BaseCmdlet<BlueGreenSwitchHandler>
{
    [Parameter(HelpMessage = Resources.CustomerEnvironmentNameHelp, Mandatory = true)]
    public string Name { get; set; }

    [Parameter(HelpMessage = Resources.BlueGreenSwitchResumeHelp)]
    public SwitchParameter Resume;

    protected override async Task ProcessRecordAsync()
    {
        BlueGreenSwitchHandler handler = ServiceLocator.Get<BlueGreenSwitchHandler>();
        await handler.Run(Name, Resume.ToBool());
    }
}
