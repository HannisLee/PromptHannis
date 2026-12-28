# Check the native configuration contract and import behavior without registering global hotkeys.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$vendor = Join-Path $root 'Vendor\FancyZones\src'
$ui = Get-Content "$root\Source\Settings\VoiceSettingsWindow.Zones.cs" -Raw
$native = Get-Content "$vendor\modules\fancyzones\FancyZonesLib\Settings.cpp" -Raw
$names = [regex]::Matches($native, 'L"((?:use_cursorpos_|fancyzones_)[^"]+)"')
if ($names.Count -lt 46) { throw "Unexpected native settings schema" }
foreach ($entry in $names) {
    $key = $entry.Groups[1].Value -replace '^fancyzones_', ''
    if (!$ui.Contains('"' + $key + '"')) { throw "Missing UI control for $key" }
}
$hostCode = Get-Content "$root\Source\Settings\FancyZonesHost.cs" -Raw
$events = (Get-Content "$vendor\common\interop\shared_constants.h" -Raw).Replace('\\','\')
foreach ($name in 'EditorEvent','ExitEvent') {
    $eventName = [regex]::Match($hostCode, $name + ' = @"([^"]+)"').Groups[1].Value
    if (!$eventName -or !$events.Contains($eventName)) { throw "Mismatched $name" }
}
$test = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([Guid]::NewGuid().ToString()))
try {
    # Run the same file operations under a private root. Fail closed if the source changes.
    $local = 'Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)'
    if (!$hostCode.Contains($local)) { throw 'Test root could not be substituted' }
    $hostCode.Replace($local, 'AppContext.BaseDirectory').Replace('PromptHannis-FZE-ExitEvent-', "Fixture-$($test.Name)-") | Set-Content "$test\FancyZonesHost.cs" -Encoding UTF8
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework>
    <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>
'@ | Set-Content "$test\Test.csproj"
    @'
using PromptHannis;

void Check(bool result) { if (!result) throw new Exception("Zone configuration check failed"); }
using var host = new FancyZonesHost();
Check(FancyZonesHost.Home.StartsWith(AppContext.BaseDirectory));
var source = Directory.CreateDirectory(Path.Combine(FancyZonesHost.Original, "FancyZones")).FullName;
var settings = Path.Combine(source, "settings.json");
const string sample = """{"properties":{"fancyzones_windowSwitching":{"value":true},"unknown":{"value":7}}}""";
File.WriteAllText(settings, sample);
File.WriteAllText(Path.Combine(source, "custom-layouts.json"), """{"custom-layouts":[]}""");
File.WriteAllText(Path.Combine(source, "editor-parameters.json"), "{}");
Check(host.CanImport && !host.HasData && !host.Enabled);
host.Import();
Check(host.HasData && !File.Exists(Path.Combine(FancyZonesHost.Home,"FancyZones","editor-parameters.json")));
Check(!host.BlankLayout);
var zones = Path.Combine(FancyZonesHost.Home, "FancyZones");
void Applied(string type) => File.WriteAllText(Path.Combine(zones, "applied-layouts.json"),
    $$$"""{"applied-layouts":[{"device":{"virtual-desktop":"{A}"},"applied-layout":{"type":"{{{type}}}"}},{"device":{"virtual-desktop":"{B}"},"applied-layout":{"type":"blank"}}]}""");
File.WriteAllText(Path.Combine(zones, "last-used-virtual-desktop.json"), """{"last-used-virtual-desktop":"{A}"}""");
Applied("blank");
Check(host.BlankLayout);
Applied("custom");
Check(!host.BlankLayout);
var root = FancyZonesHost.Read();
root["properties"]!["fancyzones_windowSwitching"]!["value"] = false;
FancyZonesHost.Save(root);
Check(File.ReadAllText(settings) == sample);
Check(FancyZonesHost.Read()["properties"]!["unknown"]!["value"]!.GetValue<int>() == 7);
File.WriteAllText(settings, "{");
try { host.Import(); throw new Exception("Malformed JSON accepted"); } catch (System.Text.Json.JsonException) { }
Check(!FancyZonesHost.Read()["properties"]!["fancyzones_windowSwitching"]!["value"]!.GetValue<bool>());
File.WriteAllText(settings, sample);
host.Import();
Check(Directory.GetDirectories(FancyZonesHost.Home, "*.backup").Length == 1);
Console.WriteLine("FancyZones configuration checks passed.");

// Only the unused engine launch path references WinUI.
namespace Microsoft.UI.Dispatching
{
    public class DispatcherQueue
    {
        public static DispatcherQueue GetForCurrentThread() => throw new NotSupportedException();
        public bool TryEnqueue(Action action) => throw new NotSupportedException();
    }
}
'@ | Set-Content "$test\Program.cs"
    dotnet run --project "$test\Test.csproj"
    if ($LASTEXITCODE) { throw "FancyZones test failed" }
} finally {
    if ($test.Parent.FullName -eq [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') -and $test.Name -match '^[a-f0-9-]{36}$') {
        Remove-Item -LiteralPath $test.FullName -Recurse -Force
    }
}
