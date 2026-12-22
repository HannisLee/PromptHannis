# Build a local x64 single-file EXE. Keep the file name aligned with the WinUI resource name.
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [switch]$StableName
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$localSdk = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
if (Test-Path "$localSdk\sdk\10.*") {
    $env:DOTNET_ROOT = $localSdk
    $env:PATH = "$localSdk;$env:PATH"
}
$name = "PromptHannis-$Version"
$dest = Join-Path $root "bin\portable\$Version\win-x64"
$build = 'portable-build'
if ($StableName) {
    $name = 'PromptHannis'
    $dest = Join-Path $root 'bin\portable\current\win-x64'
    $build = 'portable-current-build'
}
dotnet publish "$root\PromptHannis.csproj" -c Release -r win-x64 -p:Platform=x64 `
    "-p:OutputPath=bin/$build/" "-p:IntermediateOutputPath=obj/$build/" `
    --self-contained true -p:EnableMsixTooling=true -p:PublishSingleFile=true `
    -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None -p:DebugSymbols=false "-p:AssemblyName=$name" "-p:Version=$Version" -o $dest
if ($LASTEXITCODE -ne 0) { throw 'Single-file publish failed.' }
$files = @(Get-ChildItem -LiteralPath $dest -File -Recurse)
if ($files.Count -ne 1 -or $files[0].Name -ne "$name.exe") { throw 'Expected one standalone executable.' }
$files[0] | Select-Object FullName, Length
