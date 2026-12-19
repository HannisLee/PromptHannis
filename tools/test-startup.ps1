# Isolated registry test. Never writes to the Windows Run key.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$test = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([Guid]::NewGuid().ToString()))
Copy-Item -LiteralPath (Join-Path $root 'Source/Settings/LoginStartup.cs') -Destination $test
@'
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
</Project>
'@ | Set-Content (Join-Path $test 'Test.csproj')
@'
using Microsoft.Win32;
using PromptHannis;

string path = @"Software\PromptHannis-Test-" + Guid.NewGuid().ToString("N");
var startup = new LoginStartup(path);
void Check(bool result) { if (!result) throw new Exception("Login startup test failed"); }
try
{
    Check(startup.Read() == LoginStartup.Registration.Off);
    startup.Set(true);
    Check(startup.Read() == LoginStartup.Registration.Current);
    using var key = Registry.CurrentUser.OpenSubKey(path, true)!;
    Check((string?)key.GetValue("PromptHannis") == $"\"{Environment.ProcessPath}\" --startup");
    key.SetValue("PromptHannis", "another version");
    startup.Set(false);
    Check(startup.Read() == LoginStartup.Registration.Other);
    startup.Set(true);
    startup.Set(false);
    Check(key.GetValue("PromptHannis") == null);
    Console.WriteLine("PASS opt-in, quoted executable, other versions, disable");
}
finally { Registry.CurrentUser.DeleteSubKey(path, false); }
'@ | Set-Content (Join-Path $test 'Program.cs')
dotnet run --project (Join-Path $test 'Test.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Login startup test failed.' }
