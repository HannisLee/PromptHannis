# Exercise the portable format with synthetic credentials, without touching user settings.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$test = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([Guid]::NewGuid().ToString()))
foreach ($name in 'VoiceOptions.cs','VoiceOptions.Polish.cs','PortableConfig.cs') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $test
}
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
<ItemGroup><PackageReference Include="System.Security.Cryptography.ProtectedData" Version="10.0.0"/></ItemGroup>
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
var pass = Guid.NewGuid().ToString();
var data = config.Encrypt(pass);
if (data.SequenceEqual(config.Encrypt(pass)) || Encoding.UTF8.GetString(data).Contains(secret))
    throw new Exception("Encryption failed");
if (PortableConfig.Decrypt(data,pass)!=config) throw new Exception("Round trip failed");
void Reject(byte[] bytes, string password) {
    try { PortableConfig.Decrypt(bytes,password); }
    catch(CryptographicException) { return; }
    catch(InvalidDataException) { return; }
    throw new Exception("Accepted invalid configuration");
}
Reject(data,"wrong");
Reject(data[..40],pass);
data[^1]^=1;
Reject(data,pass);
var blank = new PortableConfig(new VoiceOptions("","",false),100,true);
if(blank.Voice.AutoCopy != 1 || (blank.Voice with { AutoCopy=0 }).AutoCopy != 0) throw new Exception("AutoCopy default failed");
if(PortableConfig.Decrypt(blank.Encrypt(pass),pass)!=blank) throw new Exception("Blank profile failed");
Console.WriteLine("PASS encrypted round trip, fresh profile, random salt, wrong password, truncation, tampering");
namespace PromptHannis { internal sealed record Microphone(string Id, string Name); }
"@ | Set-Content (Join-Path $test 'Program.cs')
dotnet run --project (Join-Path $test 'Test.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Portable configuration test failed.' }
