$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$output = Join-Path $root "out/package-check-$([guid]::NewGuid())"

foreach ($project in 'Console', 'Powershell') {
    $folder = Join-Path $output $project
    dotnet publish (Join-Path $root "src/$project/$project.csproj") -c Release --no-restore -o $folder
    if ($LASTEXITCODE) { throw "Unable to publish $project" }

    foreach ($name in 'Cmf.LightBusinessObjects', 'Cmf.MessageBus.Client') {
        $path = Join-Path $folder "$name.dll"
        $source = Join-Path $root "src/Common/libs/$name.dll"
        if ((Get-FileHash $path).Hash -ne (Get-FileHash $source).Hash) {
            throw "$project published an unexpected $name assembly"
        }

        $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($path))
        foreach ($reference in $assembly.GetReferencedAssemblies()) {
            if ($reference.Name -in 'netstandard', 'Microsoft.CSharp', 'System.Threading.Tasks.Extensions') { continue }
            $dependency = Join-Path $folder "$($reference.Name).dll"
            $identity = [Reflection.AssemblyName]::GetAssemblyName($dependency)
            if ($identity.Name -ne $reference.Name -or $identity.Version -lt $reference.Version) {
                throw "$project has an incompatible dependency for $name`: $($reference.FullName)"
            }
        }
    }
}

dotnet (Join-Path $output 'Console/cmf-portal.dll') --help | Out-Null
if ($LASTEXITCODE) { throw 'The published CLI failed to start' }
$module = Import-Module (Join-Path $output 'Powershell/Cmf.CustomerPortal.Sdk.Powershell.dll') -PassThru
if (!$module.ExportedCmdlets.ContainsKey('Set-Login')) { throw 'The published module did not export Set-Login' }
