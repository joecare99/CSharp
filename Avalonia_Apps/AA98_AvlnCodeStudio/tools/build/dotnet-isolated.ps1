[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet('build', 'test', 'run', 'restore', 'publish', 'msbuild')]
    [string]$Command,

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Arguments
)

if (@($Arguments | Where-Object { $_ -match '(?i)CustomAfterDirectoryBuildProps' }).Count -ne 0) {
    Write-Error 'CustomAfterDirectoryBuildProps is reserved by the isolation wrapper.'
    exit 2
}

$properties = @()
if (@($Arguments | Where-Object { $_ -match '(?i)(^|[;:])HostArtifactRoot\s*=' }).Count -eq 0) {
    $workspaceParent = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..\..'))
    $properties += '-p:HostArtifactRoot='
    $properties += "-p:HostOutputRoot=$(Join-Path $workspaceParent 'bin\windows')"
    $properties += "-p:HostIntermediateRoot=$(Join-Path $workspaceParent 'obj.net\windows')"
}

$isolationProps = Join-Path $PSScriptRoot 'IsolatedArtifacts.props'
& dotnet $Command @properties "-p:CustomAfterDirectoryBuildProps=$isolationProps" @Arguments
exit $LASTEXITCODE
