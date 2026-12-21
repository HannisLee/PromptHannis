# Exercise the portable format with synthetic credentials, without touching user settings.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$test = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([Guid]::NewGuid().ToString()))
foreach ($name in 'VoiceOptions.cs','PortableConfig.cs','PortableConfig.Toml.cs') {
    Copy-Item -LiteralPath (Join-Path $root "Source/Settings/$name") -Destination $test
}
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
<ItemGroup><PackageReference Include="Tomlyn" Version="2.11.6"/><PackageReference Include="System.Security.Cryptography.ProtectedData" Version="10.0.0"/></ItemGroup>
</Project>
"@ | Set-Content (Join-Path $test 'Test.csproj')
@"
using System.Security.Cryptography;
using System.Text;
using PromptHannis;
var secret = Guid.NewGuid().ToString();
var options = new VoiceOptions("https://example.invalid", secret, true) {
    Bitrate=48, AutoCopy=3, Model="example", ChatKey=Guid.NewGuid().ToString(),
    ChatBase="https://chat.example.invalid/v1", Clean="测试换行\n标点", Brief="精简测试"
};
var config = new PortableConfig(options, 65, false);
var folder = AppContext.BaseDirectory;
var file = Path.Combine(folder, "PromptHannis.config");
var blank = PortableConfig.Defaults;
void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
blank.Save(folder);
Check(!File.Exists(file) && PortableConfig.Load(folder)==blank, "Fresh profile");
var single = blank with { Voice = blank.Voice with { PasteSeconds = 20 } };
single.Save(folder);
Check(File.ReadAllText(file).Trim()=="paste_seconds = 20", "Only changed key");
Check(PortableConfig.Load(folder)==single,"Single field");
var device = new Microphone(@"test\device","外接麦克风");
var local = config with { Voice = options with { InputDevice = device, ClickPaste = false, Clean = "引号 \"\r\n换行\\路径" } };
local.Save(folder);
Check(File.ReadAllText(file).Contains(secret) && PortableConfig.Load(folder)==local,"Local round trip");
Check(PortableConfig.Parse(config.ToToml())==config, "Export round trip");
blank.Save(folder);
Check(!File.Exists(file), "Reset");
File.WriteAllBytes(Path.Combine(folder,"voice.dat"), ProtectedData.Protect(
    System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(options),null,DataProtectionScope.CurrentUser));
File.WriteAllText(Path.Combine(folder,"opacity.txt"),"65");
File.WriteAllText(Path.Combine(folder,"pinned.txt"),"False");
Check(PortableConfig.Load(folder)==config, "Legacy profile");
config.Save(folder);
blank.Save(folder);
Check(PortableConfig.Load(folder)==blank && !File.Exists(file), "Legacy reset");
foreach(string bad in new[] { "", "paste_seconds = 121", "click_paste = 1", "oops = 2", "enabled = true",
    "bitrate = 2", "opacity = nan", "auto_copy = 1\nauto_copy = 2", "api_key = 'orphan'" }) {
    try { PortableConfig.Parse(bad); }
    catch(InvalidDataException) { continue; }
    throw new Exception("Accepted invalid TOML: "+bad);
}
Console.WriteLine("PASS sparse TOML, device, key, defaults, migration, reset, validation");
namespace PromptHannis { internal sealed record Microphone(string Id, string Name); }
"@ | Set-Content (Join-Path $test 'Program.cs')
dotnet run --project (Join-Path $test 'Test.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Portable configuration test failed.' }
