# Rebuild the desktop app and relaunch it without discarding pending edits.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$localSdk = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
if (Test-Path "$localSdk\sdk\10.*") {
    $env:DOTNET_ROOT = $localSdk
    $env:PATH = "$localSdk;$env:PATH"
}
$bin = Join-Path $root 'bin\x64'
$exe = Join-Path $bin 'Release\net10.0-windows10.0.22621.0\win-x64\PromptHannis.exe'
$running = Get-Process -Name PromptHannis -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith("$bin\", [StringComparison]::OrdinalIgnoreCase) }
foreach ($process in $running) {
    if (!$process.CloseMainWindow() -or !$process.WaitForExit(120000)) {
        throw "PromptHannis is still saving or waiting for a dialog."
    }
}
dotnet build "$root\PromptHannis.csproj" -c Release -p:Platform=x64 -r win-x64
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
$app = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
if ($app.WaitForExit(2500)) { throw "PromptHannis exited with code $($app.ExitCode)" }
$app.Refresh()
$app | Select-Object Id, MainWindowTitle, Responding
