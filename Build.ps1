[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$GamePath,
    [Parameter(Mandatory=$true)][string]$BaseLibPath,
    [string]$Dotnet='dotnet'
)
$ErrorActionPreference='Stop'
& $Dotnet build (Join-Path $PSScriptRoot 'source\TerraSpire.csproj') -c Release "-p:Sts2Dir=$GamePath" "-p:BaseLibPath=$BaseLibPath"
if($LASTEXITCODE -ne 0){throw 'Build failed.'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'source\bin\Release\net9.0\TerraSpire.dll') -Destination (Join-Path $PSScriptRoot 'mods\TerraSpire\TerraSpire.dll') -Force
Write-Host 'Installable DLL updated.'
