# Summary
[![Build](https://github.com/criticalmanufacturing/portal-sdk/actions/workflows/build.yml/badge.svg)](https://github.com/criticalmanufacturing/portal-sdk/actions/workflows/build.yml?query=branch%3Amain)

# portal-sdk
Customer Portal SDK that allows the creation of automation script for integration with CM DevOps Center.

# Pre-Requisites
Make sure to run the Powershell Cmdlets from in Powershell Core 7.1.3 or above.

# Documentation

The Customer Portal SDK has 2 versions that can be used:
 - <a href="#console">`Console`</a> - this version works as a standalone executable. To use it run the executable in a console or powershell with the appropriate commands.
 - <a href="#powershell">`Powershell`</a> - this version compiles into a DLL with a cmdlet for each command. To use it, import the DLL into a powershell and then call the desired cmdlet. 

**Important:** You need to authenticate before running other commands/cmdlets. There are two ways to achieve this:
1. Provide a `CM_PORTAL_TOKEN` environment variable - variable read from the system where the application is run.
1. Explicit login operation - login using a PAT as a parameter or in an interactive way if none is provided. **This alternative caches the Auth Token in a file** on the host filesystem, under _{AppDataFolder}/cmfportal/cmfportaltoken_. The command is `login` and the cmdlet is `Set-Login`.

You can get the tool from the Releases section in GitHub, from npm using `npm install @criticalmanufacturing/portal --global` or by compiling the source code manually.

Below we will provide documentation on each version's usage and commands. This documentation provides the same information as the documentation built-in to the tools themselves. The way to access it depends on the version used but will be explained appropriately below. Since the information is the same here in this README and on the tools themselves you can decide to use whichever you prefer without the fear of missing out on any information.

### Portal 12 connection settings

Both entry points use `ClientConfiguration:EnvironmentUrl` and `ClientConfiguration:ClientId`. The SDK discovers the API, sign-in and MessageBus endpoints at `/.well-known/criticalmanufacturing-configuration`. For LocalDev, set `$env:ClientConfiguration__EnvironmentUrl = 'http://localhost:8080'` before starting the CLI or importing the PowerShell module. Use credentials for that environment. Start a fresh PowerShell process when switching portals because the LBO client caches its connection.

Existing `ClientConfiguration__HostAddress` overrides take precedence over `EnvironmentUrl` and use `ClientConfiguration__UseSsl` (default `true`). Remove both legacy overrides before switching to `EnvironmentUrl`. Tenant, security portal and load balancer settings are no longer used. No separate MessageBus URL is needed.

### Updating the bundled portal clients

From a trusted CustomerPortal checkout with the v12 host built and LBOs generated, run `./sync-portal-libs.ps1 -CustomerPortalRoot ../CustomerPortal` in PowerShell 7. The default is a read-only comparison. Add `-Update` to copy only changed client DLLs from `Implementation/Libs/LBOs/Biz` and `tools/app`. Run the comparison again, check the dependency changes in `src/Common/Common.csproj`, then build and test the solution before committing the binaries together.

After restoring the solution, run `pwsh -NoProfile -File .github/scripts/test-portal-packages.ps1` to publish both entry points, verify the client dependencies and smoke-test CLI help and module import without signing in.

## Console

- If you downloaded the zip from the Releases section, you just need to run the executable `cmf-portal.exe` with a valid command and/or option(s).

- If you installed from npm using `npm install @criticalmanufacturing/portal --global` you can use the tool from any console on any directory. 

- If you're not using the Release published on GitHub you'll have to first compile the solution and then run the output executable with a valid command and/or option(s). Note that some commands require certain options in order to execute.

Commands follow a `verb noun [name] [options]` convention:

Usage: 
  - Executable from Release or manually compiled:
    - `.\cmf-portal.exe [options]`
    - `.\cmf-portal.exe <verb> <noun> [name] [options]`
  - Installed from npm:  
    - `cmf-portal [options]`
    - `cmf-portal <verb> <noun> [name] [options]`

Options:
  - `--version`         Show version information
  - `-?, -h, --help`    Show help and usage information. Works on every verb and noun, e.g. `cmf-portal deploy -h` or `cmf-portal deploy env -h`

Commands:

| Command | Description | Replaces |
|---|---|---|
| <a href="#login">`login`</a> | Log in to the CM Portal | |
| <a href="#deploy-env">`deploy env [name]`</a> | Creates and deploys a new Customer Environment, or a new version of an existing one | `deploy` |
| <a href="#deploy-agent">`deploy agent [name]`</a> | Creates and deploys a new Infrastructure Agent | `deployagent` |
| <a href="#deploy-app">`deploy app <name>`</a> | Installs an App in a previously deployed Customer Environment | `install-app` |
| <a href="#undeploy-env">`undeploy env <name>`</a> | Creates a new Customer Environment version and terminates the other versions, removing deployments | `undeploy` |
| <a href="#undeploy-app">`undeploy app <name>`</a> | Uninstalls an App from a Customer Environment | `uninstall-app` |
| <a href="#cancel-env">`cancel env <name>`</a> | Cancels the in-progress deployment of a Customer Environment | |
| <a href="#cancel-app">`cancel app <name>`</a> | Cancels the in-progress installation of an App in a Customer Environment | |
| <a href="#create-infrastructure">`create infrastructure [name]`</a> | Creates a Customer Infrastructure | `createinfrastructure` |
| <a href="#healthcheck-agent">`healthcheck agent [agent-name]`</a> | Checks if an Infrastructure Agent is connected | `checkagentconnection` |
| <a href="#publish-deploymentpackage">`publish deploymentpackage <path>`</a> | Publishes one or more Deployment Package manifests into the Customer Portal | `publish` |
| <a href="#publish-installationpackage">`publish installationpackage <path>`</a> | Publishes one or more Installation Packages into the Customer Portal | `publish-package` |
| <a href="#download-artifacts-name">`download artifacts <name>`</a> | Downloads all artifacts of a Customer Environment | `download-artifacts` |
| <a href="#get-env">`get env <name>`</a> | **[Preview]** Shows the details of a Customer Environment, or of one of its versions | |
| <a href="#get-deploymentpackage">`get deploymentpackage <name>`</a> | **[Preview]** Shows the details of a Deployment Package | |
| <a href="#logs-env">`logs env <name>`</a> | **[Preview]** Shows the installation and termination logs of a Customer Environment, or of one of its versions | |

`<name>` is a required argument and `[name]` an optional one. For example, `deploy env` generates a name when it is omitted.

Nouns have aliases: `env`/`environment`, `app`/`application` and `infrastructure`/`infra`.

Put the name right after the noun, e.g. `deploy env my-env --replace-tokens A=1 B=2`, so it isn't read as one more value of a multi-value option.

Examples:
  - `cmf-portal -h` - displays help about the tool's usage, available flags and commands.
  - `cmf-portal deploy env my-env -params parameters.json -lic "License 1,License 2" -s "My Site" --package=@criticalmanufacturing\mes:11.0.0 -trg dockerswarm` - Creates and deploys the Customer Environment `my-env`
  - `cmf-portal deploy app my-app -ce my-env -av 1.0.0 -lic "My License"` - Installs version 1.0.0 of `my-app` in `my-env`
  - `cmf-portal healthcheck agent <agent-name>` - Check if the Infrastructure Agent named <agent-name> is connected
  - `cmf-portal healthcheck agent -ce <customer-environment>` - Check if the Infrastructure Agent associated with <customer-environment> is connected
  - `cmf-portal get env my-env -ver 3 -f json` - Shows the details of version 3 of `my-env` as JSON
  - `cmf-portal get deploymentpackage '@criticalmanufacturing\mes:12.0.0'` - Shows the details of the Deployment Package `@criticalmanufacturing\mes:12.0.0`
  - `cmf-portal logs env my-env --type termination -f json -o termination.json` - Saves the termination logs of the current version of `my-env` as JSON
  - `cmf-portal healthcheck agent -h` - Displays help about the command, including a brief description of its function, how to use it and what arguments and options are available and/or required.

**Note:** an argument that starts with `@` is read as a response file only when that file exists, so npm package names such as `@criticalmanufacturing\mes:12.0.0` can be passed as they are. In PowerShell, quote them (`'@criticalmanufacturing\mes:12.0.0'`) so `@` isn't read as splatting.

### login

Log in to the CM Portal. This command will cache the Auth Token to a file in the host filesystem. 

Equivalent to powershell cmdlet <a href="#set-login">Set-Login</a>

Usage: `cmf-portal login [options]`

Options:
  - `-v, --verbose` - Show detailed logging
  - `-t, --pat, --token <token>` - Personal Access Token used to access the Customer Portal
  - `-?, -h, --help` - Show help and usage information

### deploy env

Creates and deploys a new Customer Environment, or a new version of an existing one.

Equivalent to powershell cmdlet <a href="#new-environment">New-Environment</a>

Usage: `cmf-portal deploy env [name] [options]` (alias: `deploy environment`)

Arguments:
  - `name` - Name of the Customer Environment. A name is generated when omitted

Options:
  - `-v, --verbose` - Show detailed logging
  - `--replace-tokens <MyToken=value MyToken2=value2>` - Replace the tokens specified in the input files using the proper syntax (e.g. #{MyToken}#) with the specified values. E.g. MyToken=value MyToken2=value2.
  - `-ci, --customer-infrastructure-name <customer-infrastructure-name>` - Name of the existing Customer Infrastructure
  - `-a, --alias <alias>` - Command Alias
  - `-d, --description <description>` - Description of the new Customer Environment
  - `-params, --parameters <parameters>` - Path to parameters file that describes the Customer Environment
  - `-type <Development|Production|Staging|Testing>` - Type of the Customer Environment to deploy [default: Development]
  - `-trg, --target <AzureKubernetesServiceTarget|dockerswarm|KubernetesOnPremisesTarget|KubernetesRemoteTarget|OpenShiftOnPremisesTarget|OpenShiftRemoteTarget|portainer>` - Name of the Deployment Target to use for the Customer Environment. **Required** when creating a new environment or customer infrastructure environment; optional when updating an existing environment.
  - `-o, --output <output>` - Directory to place any artifacts generated by the deployment
  - `-i, --interactive` - Flag that controls if the user should be prompted to go to the portal to initialize the installation manually
  - `-s, --site <site>` - Name of the Site associated with the Customer **Required** when creating a new environment or infrastructure; optional when updating an existing environment.
  - `-pck, --package <package>` - Name of the Deployment Package to use for the Customer Environment **Required** when creating a new environment or customer infrastructure environment; optional when updating an existing environment.
  - `-lic, --license <License 1,License 2>` - Comma-separated names of the Licenses' Unique Name
  - `-tov, --terminateOtherVersions` - Flag that controls if all the other versions of the Customer Environment should be terminated
  - `-to, --deploymentTimeoutMinutes <deploymentTimeoutMinutes>` - Number of minutes that are allowed to wait for the deployment to succeed. The default is 360 minutes.
  - `-tombm, --deploymentTimeoutMinutesToGetSomeMBMsg <deploymentTimeoutMinutesToGetSomeMBMsg>` - Timeout, in minutes, that the SDK client waits to receive any message from the portal via Message Bus. The default is 30 minutes.
  - `-tovr, --terminateOtherVersionsRemove` - Flag that controls if the deployments of the versions of the Customer Environment that will be terminated should be removed. Requires the terminateOtherVersions flag.
  - `-tovrv, --terminateOtherVersionsRemoveVolumes` - Flag that controls if the volumes of the versions of the Customer Environment that will be terminated should be removed. Requires the terminateOtherVersions and terminateOtherVersionsRemove flags.
  - `-?, -h, --help` - Show help and usage information

### deploy agent

Creates and deploys a new Infrastructure Agent.

Equivalent to the Powershell cmdlet <a href="#new-infrastructureagent">New-InfrastructureAgent</a>

Usage: `cmf-portal deploy agent [name] [options]`

Arguments:
  - `name` - Name of the Infrastructure Agent. A name is generated when omitted

Options:
  - `-v, --verbose` - Show detailed logging
  - `--replace-tokens <MyToken=value MyToken2=value2>` - Replace the tokens specified in the input files using the proper syntax (e.g. #{MyToken}#) with the specified values. E.g. MyToken=value MyToken2=value2.
  - `-ci, --customer-infrastructure-name <customer-infrastructure-name>` - Name of the existing Customer Infrastructure
  - `-a, --alias <alias>` - Command Alias
  - `-d, --description <description>` - Description of the new Infrastructure Agent
  - `-params, --parameters <parameters>` - Path to parameters file that describes the Infrastructure Agent
  - `-type <Development|Production|Staging|Testing>` - Type of the Infrastructure Agent to deploy [default: Development]
  - `-trg, --target <AzureKubernetesServiceTarget|dockerswarm|KubernetesOnPremisesTarget|KubernetesRemoteTarget|OpenShiftOnPremisesTarget|OpenShiftRemoteTarget|portainer>` - Name of the Deployment Target to use for the Infrastructure Agent. **Required** when creating a new environment or infrastructure; optional when updating an existing environment.
  - `-o, --output <output>` - Directory to place any artifacts generated by the deployment
  - `-i, --interactive` - Flag that controls if the user should be prompted to go to the portal to initialize the installation manually
  - `-tov, --terminateOtherVersions` - Flag that controls if all the other versions of the Infrastructure Agent should be terminated
  - `-to, --deploymentTimeoutMinutes <deploymentTimeoutMinutes>` - Number of minutes that are allowed to wait for the deployment to succeed. The default is 360 minutes.
  - `-tombm, --deploymentTimeoutMinutesToGetSomeMBMsg <deploymentTimeoutMinutesToGetSomeMBMsg>` - Timeout, in minutes, that the SDK client waits to receive any message from the portal via Message Bus. The default is 30 minutes.
  - `-tovr, --terminateOtherVersionsRemove` - Flag that controls if the deployments of the versions that will be terminated should be removed. Requires the terminateOtherVersions flag.
  - `-tovrv, --terminateOtherVersionsRemoveVolumes` - Flag that controls if the volumes of the versions that will be terminated should be removed. Requires the terminateOtherVersions and terminateOtherVersionsRemove flags.
  - `-?, -h, --help` - Show help and usage information

### deploy app

Installs an App in a previously deployed Convergence Customer Environment.

Usage: `cmf-portal deploy app <name> -ce <customer-environment> -av <app-version> -lic <license> [options]` (alias: `deploy application`)

Arguments:
  - `name` - **REQUIRED** - The name of the App to install.

Options:
  - `-v, --verbose` - Show detailed logging.
  - `--replace-tokens <MyToken=value MyToken2=value2>` - Replace the tokens specified in the input files using the proper syntax (e.g. #{MyToken}#) with the specified values. E.g. MyToken=value MyToken2=value2.
  - `-av, --app-version <app-version>` - **REQUIRED** - The version of the App to install.
  - `-ce, --customer-environment <customer-environment>` - **REQUIRED** - The name of a Convergence Customer Environment to install the App on.
  - `-lic, --license <license>` - **REQUIRED** - Name of the License to use for the App.
  - `-params, --parameters <parameters>` - Path to parameters file that describes the App in a Convergence Customer Environment.
  - `-o, --output <output>` - Directory to place any artifacts generated by the deployment.
  - `-to, --timeout <timeout>` - Timeout, in minutes, to wait for an App to install. The default is 360 minutes.
  - `-tombm, --timeoutToGetSomeMBMsg <timeoutToGetSomeMBMsg>` - Timeout, in minutes, that the SDK client waits to receive any message from the portal via Message Bus. The default is 30 minutes.
  - `-?, -h, --help` - Show help and usage information.

### undeploy env

Creates a new Customer Environment version and terminates the other versions, removing deployments. This feature is in preview and may change.

During undeploy, the command shows live logs from the latest version eligible for deployment removal, including versions whose deployment failed. It waits for all selected versions to finish. If live logs are unavailable, the command reports that and continues waiting for termination.

RING progress messages appear as they are published. For Kubernetes targets, RING collects undeploy job output after waiting for the job pods to finish, so that output can take several minutes to appear.

Equivalent to powershell cmdlet <a href="#undeploy-environment">Undeploy-Environment</a>

Usage: `cmf-portal undeploy env <name> [options]` (alias: `undeploy environment`)

Arguments:
  - `name` - **REQUIRED** - Name of the Customer Environment

Options:
  - `-v, --verbose` - Show detailed logging
  - `-f, --force` - Flag that controls if the confirmation message on whether to proceed with undeployment is skipped.
  - `-?, -h, --help` - Show help and usage information

### undeploy app

Uninstalls an App from a previously deployed Customer Environment.

Equivalent to powershell cmdlet <a href="#uninstall-app-1">Uninstall-App</a>

Usage: `cmf-portal undeploy app <name> -ce <customer-environment> [options]` (alias: `undeploy application`)

Arguments:
  - `name` - **REQUIRED** - The name of the App to uninstall.

Options:
  - `-v, --verbose` - Show detailed logging.
  - `-ce, --customer-environment <customer-environment>` - **REQUIRED** - The name of a Customer Environment where the App is installed on.
  - `-tovr, --terminateOtherVersionsRemove` - Deprecated, always enabled. Flag that controls if the app deployments installed in the cluster should be removed.
  - `-tovrv, --removeVolumes, --terminateOtherVersionsRemoveVolumes` - Flag that controls if the volumes of the App that will be uninstalled should be removed.
  - `--undeploy` - Flag that controls if the app's undeploy procedures will be executed. Implies volume removal.
  - `-to, --timeout <timeout>` - Timeout, in minutes, to wait for an App to uninstall. The default is 360 minutes.
  - `-tombm, --timeoutToGetSomeMBMsg <timeoutToGetSomeMBMsg>` - Timeout, in minutes, that the SDK client waits to receive any message from the portal via Message Bus. The default is 30 minutes.
  - `-?, -h, --help` - Show help and usage information.

### cancel env

Cancels the in-progress deployment of a Customer Environment. Fails if the Customer Environment does not exist.

Usage: `cmf-portal cancel env <name> [options]` (alias: `cancel environment`)

Arguments:
  - `name` - **REQUIRED** - Name of the Customer Environment

Options:
  - `-v, --verbose` - Show detailed logging
  - `-?, -h, --help` - Show help and usage information

### cancel app

Cancels the in-progress installation of an App in a Customer Environment. Fails if the Customer Environment does not exist or the App is not installed in it.

Usage: `cmf-portal cancel app <name> -ce <customer-environment> [options]` (alias: `cancel application`)

Arguments:
  - `name` - **REQUIRED** - Name of the App

Options:
  - `-v, --verbose` - Show detailed logging
  - `-ce, --customer-environment <customer-environment>` - **REQUIRED** - Name of the Customer Environment where the App is installed.
  - `-?, -h, --help` - Show help and usage information

### create infrastructure

Creates a Customer Infrastructure.

Equivalent to the Powershell cmdlet <a href="#new-infrastructure">New-Infrastructure</a>

Usage: `cmf-portal create infrastructure [name] [options]` (alias: `create infra`)

Arguments:
  - `name` - The name of the Customer Infrastructure to be created

Options:
  - `-v, --verbose` - Show detailed logging
  - `-s, --site <site>` - **deprecated** - Name of a Site used to match a Customer with the Customer Infrastructure
  - `-c, --customer <customer>` - Name of the Customer associated with the Customer Infrastructure
  - `--ignore-if-exists` - Flag that ignores a throw if an error of type 'Customer Infrastructure already exist' occurs
  - `-params, --parameters <filePath>` - Path to parameters json file that includes parameters for the Customer Infrastructure
  - `-?, -h, --help` - Show help and usage information

### healthcheck agent

Checks if an Infrastructure Agent is connected.

Equivalent to the Powershell cmdlet <a href="#get-agentconnection">Get-AgentConnection</a>

Usage: `cmf-portal healthcheck agent [agent-name] [options]`

Arguments:
  - `agent-name` - The name of the Infrastructure Agent

Options:
  - `-v, --verbose` - Show detailed logging
  - `-ce, --customer-environment <customer-environment>` - The name of the Customer Environment associated with the Infrastructure Agent
  - Provide exactly one of `agent-name` or `--customer-environment`
  - `-?, -h, --help` - Show help and usage information

### publish deploymentpackage

Publishes one or more Deployment Package manifests into the Customer Portal.

Equivalent to powershell cmdlet <a href="#add-manifests">Add-Manifests</a>

Usage: `cmf-portal publish deploymentpackage <path> [options]`

Arguments:
  - `path` - **REQUIRED** - Path to the manifest file or path to a folder containing multiple manifest files

Options:
  - `-v, --verbose` - Show detailed logging
  - `--replace-tokens <MyToken=value MyToken2=value2>` - Replace the tokens specified in the input files using the proper syntax (e.g. #{MyToken}#) with the specified values. E.g. MyToken=value MyToken2=value2.
  - `-dg, --datagroup <datagroup>` - Name of the existing datagroup to assign to the published manifests
  - `-?, -h, --help` - Show help and usage information

### publish installationpackage

Publishes one or more Installation Packages (zip) into the Customer Portal.

Equivalent to powershell cmdlet <a href="#add-package">Add-Package</a>

Usage: `cmf-portal publish installationpackage <path> [options]`

Arguments:
  - `path` - **REQUIRED** - Path to the package zip file or folder containing multiple package files

Options:
  - `-v, --verbose` - Show detailed logging
  - `-dg, --datagroup <datagroup>` - Name of the existing datagroup to assign to the published packages
  - `-?, -h, --help` - Show help and usage information

### download artifacts \<name\>

Downloads all Deployment Artifacts of a specific Customer Environment from the Customer Portal.

Usage: `cmf-portal download artifacts <name> [options]`

Arguments:
  - `name` - **REQUIRED** - Name of the Customer Environment

Options:
  - `-v, --verbose` - Show detailed logging
  - `-o, --output <output>` - Directory to place all artifacts downloaded from the Customer Portal.
  - `-?, -h, --help` - Show help and usage information

### get env

Shows the details of a Customer Environment, or of one of its versions.

> **Preview:** this command is a preview, so its options and output may change in a future version. When it runs, it says so on standard error, so its output is unchanged for scripts.

Usage: `cmf-portal get env <name> [options]` (alias: `get environment`)

Arguments:
  - `name` - **REQUIRED** - Name of the Customer Environment

Options:
  - `-v, --verbose` - Show detailed logging
  - `-ver, --version <version>` - Version number of the Customer Environment version to use. The current version is used when omitted
  - `-f, --format <Json|Table>` - Format of the output: a readable table, or JSON for scripts. Defaults to `Table`
  - `-?, -h, --help` - Show help and usage information

### get deploymentpackage

Shows the details of a Deployment Package as a readable table, with `-` for empty values, or only its manifest XML with `--manifest`.

> **Preview:** this command is a preview, so its options and output may change in a future version. When it runs, it says so on standard error, so its output is unchanged for scripts.

Usage: `cmf-portal get deploymentpackage <name> [options]`

Arguments:
  - `name` - **REQUIRED** - Full name of the Deployment Package: its name and version, e.g. `@criticalmanufacturing\mes:12.0.0`

Options:
  - `-v, --verbose` - Show detailed logging
  - `--manifest` - Show only the manifest XML of the Deployment Package, instead of its details
  - `-?, -h, --help` - Show help and usage information

Examples:
  - `cmf-portal get deploymentpackage '@criticalmanufacturing\mes:12.0.0'` - Shows the details of the Deployment Package
  - `cmf-portal get deploymentpackage '@criticalmanufacturing\mes:12.0.0' --manifest > mes.xml` - Saves its manifest XML to `mes.xml`

### logs env

Shows the installation and termination logs of a Customer Environment, or of one of its versions.

By default each type of logs is a section of `LogLevel | StepId | Data` rows, where an entry without a log level is `INFO`:

```
Installation logs:
LogLevel | StepId | Data
INFO     | Pre    | Infrastructure Agent configured. Checking connection status.
ERROR    | Post   | Failed to deploy the CustomerEnvironment.
         |        |  Object reference not set to an instance of an object.

Termination logs: -
```

With `-f json`, the logs are written as one JSON object keyed by log type (`installation`, `termination`), so they can be piped to `jq`. A log that doesn't exist is `null`.

> **Preview:** this command is a preview, so its options and output may change in a future version. When it runs, it says so on standard error, so its output is unchanged for scripts.

Usage: `cmf-portal logs env <name> [options]` (alias: `logs environment`)

Arguments:
  - `name` - **REQUIRED** - Name of the Customer Environment

Options:
  - `-v, --verbose` - Show detailed logging
  - `-ver, --version <version>` - Version number of the Customer Environment version to use. The current version is used when omitted
  - `--type <All|Installation|Termination>` - Type of logs to get. Defaults to `All`
  - `-f, --format <Json|Table>` - Format of the output: a readable table, or JSON for scripts. Defaults to `Table`
  - `-o, --output <path>` - File to write the logs to, in the chosen format, or a directory to write them to as `<name>-logs.log`, or `<name>-logs.json` with `-f json` (`<name>-v<version>-logs.*` with `--version`). Missing directories are created. The logs are written to the standard output when omitted
  - `-?, -h, --help` - Show help and usage information

### Legacy commands (deprecated, still supported)

> **Deprecated:** the commands below are the original flat commands and **will be removed in a future major version**. Migrate to the replacement listed for each one.

They keep working as before. Both `cmf-portal -h` and their own `-h` list them marked `[Deprecated]`, together with the command to use instead. Each one takes the same options as its replacement, except that the name (or path) is an option instead of a positional argument.

| Legacy command | Use instead | Difference |
|---|---|---|
| <a href="#checkagentconnection">`checkagentconnection`</a> | <a href="#healthcheck-agent">`healthcheck agent`</a> | `-n, --agent-name, --name <agent-name>` instead of `[agent-name]` |
| <a href="#createinfrastructure">`createinfrastructure`</a> | <a href="#create-infrastructure">`create infrastructure`</a> | `-n, --name <name>` instead of `[name]` |
| <a href="#deployagent">`deployagent`</a> | <a href="#deploy-agent">`deploy agent`</a> | `-n, --name <name>` instead of `[name]` |
| <a href="#deploy">`deploy`</a> | <a href="#deploy-env">`deploy env`</a> | `-n, --name <name>` instead of `[name]` |
| <a href="#download-artifacts">`download-artifacts`</a> | <a href="#download-artifacts-name">`download artifacts`</a> | `-n, --name <name>` (**REQUIRED**) instead of `<name>` |
| <a href="#install-app">`install-app`</a> | <a href="#deploy-app">`deploy app`</a> | `-n, --name <name>` (**REQUIRED**) instead of `<name>` |
| <a href="#publish">`publish`</a> | <a href="#publish-deploymentpackage">`publish deploymentpackage`</a> | `-p, --path <path>` (**REQUIRED**) instead of `<path>` |
| <a href="#publish-package">`publish-package`</a> | <a href="#publish-installationpackage">`publish installationpackage`</a> | `-p, --path <path>` (**REQUIRED**) instead of `<path>` |
| <a href="#undeploy">`undeploy`</a> | <a href="#undeploy-env">`undeploy env`</a> | `-n, --name <name>` (**REQUIRED**) instead of `<name>` |
| <a href="#uninstall-app">`uninstall-app`</a> | <a href="#undeploy-app">`undeploy app`</a> | `-n, --name <name>` (**REQUIRED**) instead of `<name>` |

`deploy`, `undeploy` and `publish` are also the verbs of the new commands, so only running them **without a subcommand** is deprecated (e.g. `deploy -n my-env`, instead of `deploy env my-env`). `cmf-portal deploy -h` shows the verb help; the legacy options are hidden there but still accepted.

### checkagentconnection

Usage: `cmf-portal checkagentconnection [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#healthcheck-agent">`healthcheck agent`</a> instead. This command takes the same options, except that the agent name is given by `-n, --agent-name, --name <agent-name>`. Provide exactly one of `--agent-name` or `--customer-environment`.

### createinfrastructure

Usage: `cmf-portal createinfrastructure [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#create-infrastructure">`create infrastructure`</a> instead. This command takes the same options, except that the name is given by `-n, --name <name>`.

### deployagent

Usage: `cmf-portal deployagent [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#deploy-agent">`deploy agent`</a> instead. This command takes the same options, except that the name is given by `-n, --name <name>`.

### deploy

Usage: `cmf-portal deploy [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#deploy-env">`deploy env`</a> instead. This command takes the same options, except that the name is given by `-n, --name <name>`.

### download-artifacts

Usage: `cmf-portal download-artifacts [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#download-artifacts-name">`download artifacts`</a> instead. This command takes the same options, except that the name is given by `-n, --name <name>` (**REQUIRED**).

### install-app

Usage: `cmf-portal install-app [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#deploy-app">`deploy app`</a> instead. This command takes the same options, except that the name is given by `-n, --name <name>` (**REQUIRED**).

### publish

Usage: `cmf-portal publish [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#publish-deploymentpackage">`publish deploymentpackage`</a> instead. This command takes the same options, except that the path is given by `-p, --path <path>` (**REQUIRED**).

### publish-package

Usage: `cmf-portal publish-package [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#publish-installationpackage">`publish installationpackage`</a> instead. This command takes the same options, except that the path is given by `-p, --path <path>` (**REQUIRED**).

### undeploy

Usage: `cmf-portal undeploy [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#undeploy-env">`undeploy env`</a> instead. This command takes the same options, except that the name is given by `-n, --name <name>` (**REQUIRED**).

### uninstall-app

Usage: `cmf-portal uninstall-app [options]`

**Deprecated**, will be removed in a future major version. Use <a href="#undeploy-app">`undeploy app`</a> instead. This command takes the same options, except that the name is given by `-n, --name <name>` (**REQUIRED**).

## Powershell

- If you downloaded the zip from the Releases section, you just need to import the dll using  
`Import-Module .\Cmf.CustomerPortal.Sdk.Powershell.dll` 

- If you're not using the Release published on GitHub you'll have to first compile the solution and then import the DLL with the cmdlets. 
  - If the solution hasn't been compiled you can simply run the `run.ps1` script found in the root of repository.  
  Simply running `.\run.ps1` is enough and no other parameters are necessary. Optionally you can use the `Configuration` parameter but it is set to `Release` by default which should be the use case for most users.
  This will compile the Powershell version and automatically import the module in a new powershell window. It is important to note that imported cmdlets only work on the powershell where the import is called and will not be recognized on other powershell windows.
  - If the project has already been compiled and you only wish to import the cmdlets you can run  
  `Import-Module .\src\Powershell\bin\Release\net10.0\publish\Cmf.CustomerPortal.Sdk.Powershell.dll` 

After this the cmdlets can be called to execute the desired operations. Note that some cmdlets require certain options in order to execute. These options can be passed directly in the cmdlet call or if none is provided the cmdlet will ask for the parameters one by one.

Usage: `[cmdlet] [options]`

Cmdlets:
  - <a href="#add-manifests">`Add-Manifests`</a> - Publishes one or more Deployment Manifests into Customer Portal
  - <a href="#add-package">`Add-Package`</a> - Publishes one or more Customization Packages into Customer Portal
  - <a href="#get-agentconnection">`Get-AgentConnection`</a> - Check if an Infrastructure Agent is connected
  - <a href="#new-environment">`New-Environment`</a> - Creates and deploys a new Customer Environment
  - <a href="#new-infrastructure">`New-Infrastructure`</a> - Creates a customer Infrastructure
  - <a href="#new-infrastructureagent">`New-InfrastructureAgent`</a> - Creates and deploys a new Infrastructure Agent
  - <a href="#set-login">`Set-Login`</a> - Log in to the CM Portal
  - <a href="#undeploy-environment">`Undeploy-Environment`</a> - Creates a new CustomerEnvironment's version and terminates the other versions, removing deployments
    - <a href="#uninstall-app-1">`Uninstall-App`</a> - Uninstalls an app installed in a CustomerEnvironment's version


Examples:
- `Get-AgentConnection <agent-name>` - Check if the Infrastructure Agent named <agent-name> is connected
- `Get-AgentConnection -CustomerEnvironment <customer-environment>` - Check if the Infrastructure Agent associated with <customer-environment> is connected
- `Get-AgentConnection` - Same as before but instead of inputting all the parameters upfront, the cmdlet will ask you to fill each parameter one by one. At any time you can type `!?` to get help for that parameter

Below we will show the documentation for each cmdlet.

### Add-Manifests

Publishes one or more Deployment Manifests into Customer Portal

Equivalent to the console command <a href="#publish-deploymentpackage">publish deploymentpackage</a>

Usage: `Add-Manifests [options]`

Options:
  - `-ReplaceTokens <MyToken=value MyToken2=value2>` - Replace the tokens specified in the input files using the proper syntax (e.g. #{MyToken}#) with the specified values. E.g. MyToken=value MyToken2=value2.
  - `-Path <path>` - **REQUIRED** - Path to the manifest file or path to a folder containing multiple manifest files
  - `-Datagroup <datagroup>` - Name of the existing datagroup to assign to the published deployment manifests

### Add-Package

Publishes one or more Customization Packages into Customer Portal

Equivalent to the console command <a href="#publish-installationpackage">publish installationpackage</a>

Usage: `Add-Package [options]`

Options:
  - `-Path <path>` - **REQUIRED** - Path to the package zip file or folder containing multiple package files
  - `-Datagroup <datagroup>` - Name of the existing datagroup to assign to the published packages

### Get-AgentConnection

Check if an Infrastructure Agent is connected

Equivalent to the console command <a href="#healthcheck-agent">healthcheck agent</a>

Usage: `Get-AgentConnection [options]`

Options:  
  - `-Name <agent-name>` - The name of the Infrastructure Agent
  - `-CustomerEnvironment <customer-environment>` - The name of the Customer Environment associated with the Infrastructure Agent
  - Provide exactly one of `-Name` or `-CustomerEnvironment`

### New-Environment

Creates and deploys a new Customer Environment

Equivalent to the console command <a href="#deploy-env">deploy env</a>

Usage: `New-Environment [options]`

Options:
  - `-Interactive` - **Position 1** - Flag that controls if the user should be prompted to go to the portal to initialize the installation manually
  - `-TerminateOtherVersions` - **Position 2** - Flag that controls if all the other versions of the Customer Environment should be terminated
  - `-TerminateOtherVersionsRemove` - **Position 3** - Flag that controls if the deployments of the versions of the Customer Environment that will be terminated should be removed. Requires the terminateOtherVersions flag.
  - `-TerminateOtherVersionsRemoveVolumes` - **Position 4** - Flag that controls if the volumes of the versions of the Customer Environment that will be terminated should be removed. Requires the terminateOtherVersions and terminateOtherVersionsRemove flags.
  - `-ReplaceTokens <MyToken=value MyToken2=value2>` - Replace the tokens specified in the input files using the proper syntax (e.g. #{MyToken}#) with the specified values. E.g. MyToken=value MyToken2=value2.
  - `-CustomerInfrastructureName <customer-infrastructure-name>` - Name of the existing Customer Infrastructure
  - `-Name <name>` - Name of the new Customer Environment. --name is also supported
  - `-Description <description>` - Description of the new Customer Environment
  - `-ParametersPath <parameters>` - Path to parameters file that describes the Customer Environment
  - `-EnvironmentType <Development|Production|Staging|Testing>` - Type of the Customer Environment to deploy [default: Development]
  - `-DeploymentTargetName <AzureKubernetesServiceTarget|dockerswarm|KubernetesOnPremisesTarget|KubernetesRemoteTarget|OpenShiftOnPremisesTarget|OpenShiftRemoteTarget|portainer>` - **REQUIRED** - Name of the Deployment Target to use for the Customer Environment [default: dockerswarm]
  - `-OutputDir <output>` - Directory to place any artifacts generated by the deployment
  - `-SiteName <site>` - Name of the Site associated with the Customer. **Required** when creating a new environment or customer infrastructure environment; optional when updating an existing environment.
  - `-DeploymentPackageName <package>` - Name of the Deployment Package to use for the Customer Environment. **Required** when creating a new environment or customer infrastructure environment; optional when updating an existing environment.
  - `-LicenseName <license>` - Comma-separated names of the Licenses' Unique Name.
  - `-DeploymentTimeoutMinutes <deploymentTimeoutMinutes>` - Number of minutes that are allowed to wait for the deployment to succeed. The default is 360 minutes.
  - `-DeploymentTimeoutMinutesToGetSomeMBMsg <DeploymentTimeoutMinutesToGetSomeMBMsg>` - Timeout, in minutes, that the SDK client waits to receive any message from the portal via Message Bus. The default is 30 minutes.

### New-Infrastructure

Creates a customer Infrastructure

Equivalent to the console command <a href="#create-infrastructure">create infrastructure</a>

Usage: `New-Infrastructure [options]`

Options:
  - `-Name <name>` - The name of the Customer Infrastructure to be created
  - `-SiteName <site>` - **deprecated** - Name of a Site used to match a Customer with the Customer Infrastructure
  - `-CustomerName <customer>` - Name of the Customer associated with the Customer Infrastructure
  - `-IgnoreIfExists` - Flag that ignores a throw if an error of type 'Customer Infrastructure already exist' occurs
  - `-ParametersPath <parameters>` - Path to parameters json file that includes parameters for the Customer Infrastructure

### New-InfrastructureAgent

Creates and deploys a new Infrastructure Agent

Equivalent to the console command <a href="#deploy-agent">deploy agent</a>

Usage: `New-InfrastructureAgent [options]`

Options:
  - `-Interactive` - **Position 1** - Flag that controls if the user should be prompted to go to the portal to initialize the installation manually
  - `-TerminateOtherVersions` - **Position 2** - Flag that controls if all the other versions of the Customer Environment should be terminated
  - `-TerminateOtherVersionsRemove` - **Position 3** - Flag that controls if the deployments of the versions of the Customer Environment that will be terminated should be removed. Requires the terminateOtherVersions flag.
  - `-TerminateOtherVersionsRemoveVolumes` - **Position 4** - Flag that controls if the volumes of the versions of the Customer Environment that will be terminated should be removed. Requires the terminateOtherVersions and terminateOtherVersionsRemove flags.
  - `-ReplaceTokens <MyToken=value MyToken2=value2>` - Replace the tokens specified in the input files using the proper syntax (e.g. #{MyToken}#) with the specified values. E.g. MyToken=value MyToken2=value2.
  - `-CustomerInfrastructureName <customer-infrastructure-name>` - Name of the existing Customer Infrastructure
  - `-Name <name>` - Name of the new Customer Environment. --name is also supported
  - `-Description <description>` - Description of the new Customer Environment
  - `-ParametersPath <parameters>` - Path to parameters file that describes the Customer Environment
  - `-EnvironmentType <Development|Production|Staging|Testing>` - Type of the Customer Environment to deploy [default: Development]
  - `-DeploymentTargetName <AzureKubernetesServiceTarget|dockerswarm|KubernetesOnPremisesTarget|KubernetesRemoteTarget|OpenShiftOnPremisesTarget|OpenShiftRemoteTarget|portainer>` - **REQUIRED** - Name of the Deployment Target to use for the Customer Environment [default: dockerswarm]
  - `-OutputDir <output>` - Directory to place any artifacts generated by the deployment
  - `-DeploymentTimeoutMinutes <deploymentTimeoutMinutes>` - Number of minutes that are allowed to wait for the deployment to succeed. The default is 360 minutes.
  - `-DeploymentTimeoutMinutesToGetSomeMBMsg <DeploymentTimeoutMinutesToGetSomeMBMsg>` - Timeout, in minutes, that the SDK client waits to receive any message from the portal via Message Bus. The default is 30 minutes.

### Set-Login

Log in to the CM Portal. This command will cache the Auth Token to a file in the host filesystem. 

Equivalent to the console command <a href="#login">login</a>

Usage: `Set-Login [options]`

Options:
  - `-PAT <token>` - Personal Access Token used to access the Customer Portal

### Undeploy-Environment

Creates a new CustomerEnvironment's version and terminates the other versions, removing deployments.

During undeploy, the cmdlet shows live logs from the latest version eligible for deployment removal, including versions whose deployment failed. It waits for all selected versions to finish.

RING progress messages appear as they are published. For Kubernetes targets, RING collects undeploy job output after waiting for the job pods to finish, so that output can take several minutes to appear.

Equivalent to the console command <a href="#undeploy-env">undeploy env</a>

Usage: `Undeploy-Environment [options]`

Options:
  - `-TerminateOtherVersionsRemoveVolumes` - **Position 2** - Flag that controls if the volumes of the versions of the Customer Environment that will be terminated should be removed.
  - `-Name <name>` - Name of the Customer Environment to be used



### Uninstall-App
Uninstalls an app installed in a CustomerEnvironment's version

Equivalent to the console command <a href="#undeploy-app">undeploy app</a>

Usage: `Uninstall-App [options]`

Options:
  - `-Name <name>` - Name of the App to be uninstalled.
  - `-CustomerEnvironment <name>` - Name of the customer environment where the app is installed.
  - `-TerminateOtherVersionsRemove` - Flag that controls if the deployments of the versions of the App that will be uninstalled should be removed.
  - `-TerminateOtherVersionsRemoveVolumes` - Flag that controls if the volumes of the versions of the App that will be uninstalled should be removed.
  - `-Undeploy` - Flag that controls if the app's undeploy procedures will be executed.
  - `-DeploymentTimeoutMinutes <deploymentTimeoutMinutes>` - Number of minutes that are allowed to wait for the uninstall to succeed. The default is 360 minutes.
  - `-DeploymentTimeoutMinutesToGetSomeMBMsg <DeploymentTimeoutMinutesToGetSomeMBMsg>` - Timeout, in minutes, that the SDK client waits to receive any message from the portal via Message Bus. The default is 30 minutes. 
