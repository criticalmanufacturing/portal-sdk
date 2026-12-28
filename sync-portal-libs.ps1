param(
    [string] $CustomerPortalRoot = (Join-Path $PSScriptRoot '../CustomerPortal'),
    [switch] $Update
)

$ErrorActionPreference = 'Stop'
$destination = Join-Path $PSScriptRoot 'src/Common/libs'
$sources = @(
    'Implementation/Libs/LBOs/Biz/Cmf.LightBusinessObjects.dll'
    'tools/app/Cmf.MessageBus.Client.dll'
    'tools/app/SuperSocket.ClientEngine.dll'
    'tools/app/WebSocket4Net.dll'
)

$changes = foreach ($relativePath in $sources) {
    $source = Get-Item -LiteralPath (Join-Path $CustomerPortalRoot $relativePath)
    $identity = [Reflection.AssemblyName]::GetAssemblyName($source.FullName)
    if ($identity.Name -ne $source.BaseName -or ($identity.Name -like 'Cmf.*' -and $identity.Version.Major -ne 12)) {
        throw "Unexpected portal assembly: $($identity.FullName)"
    }

    $target = Join-Path $destination $source.Name
    if (!(Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $source.FullName).Hash) {
        $source
    }
}

if ($changes -and !$Update) {
    throw "Portal libraries differ: $($changes.Name -join ', '). Review the source and rerun with -Update to synchronize."
}
foreach ($source in $changes) {
    Copy-Item -LiteralPath $source.FullName -Destination $destination
    Write-Output "Updated $($source.Name) to $($source.VersionInfo.FileVersion)"
}
