# Exercise retention in an isolated directory, never in the user's recording archive.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$test = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([Guid]::NewGuid().ToString()))
Copy-Item -LiteralPath (Join-Path $root 'Source/Audio/RecordingStorage.cs') -Destination $test
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
<ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
</Project>
"@ | Set-Content (Join-Path $test 'Test.csproj')
@"
using PromptHannis;
var folder = Directory.CreateTempSubdirectory();
string Add(string name, long size)
{
    var path = Path.Combine(folder.FullName, name);
    using var stream = File.Create(path);
    stream.SetLength(size);
    return path;
}
void Check(bool ok) { if (!ok) throw new Exception("Archive retention failed"); }
try
{
    const int MB = 1024 * 1024;
    var notes = Add("20261218-010101-000.txt", 10);
    var other = Add("user.wav", 10);
    var temp = Add("20261218-010101-000.opus.tmp", 10);
    var first = Add("20261218-010101-000.opus", 4 * MB);
    var second = Add("20261218-010102-000.wav", 46 * MB);
    File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddHours(1));
    RecordingStorage.Trim(folder.FullName);
    Check(File.Exists(first) && File.Exists(second));
    var third = Add("20261218-010103-000.opus", 1);
    using (File.Open(first, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        try { RecordingStorage.Trim(folder.FullName); } catch (IOException) { }
        Check(File.Exists(first) && File.Exists(second));
    }
    RecordingStorage.Trim(folder.FullName);
    Check(!File.Exists(first) && File.Exists(second) && File.Exists(third));
    var last = Add("20261218-010104-000.wav", 50 * MB + 1);
    RecordingStorage.Trim(folder.FullName);
    Check(!File.Exists(second) && !File.Exists(third) && !File.Exists(last));
    Check(File.Exists(notes) && File.Exists(other) && File.Exists(temp));
    Console.WriteLine("PASS 50 MB boundary, locked file, oldest first, oversized recording, unrelated files");
}
finally { folder.Delete(true); }
"@ | Set-Content (Join-Path $test 'Program.cs')
dotnet run --project (Join-Path $test 'Test.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Recording storage test failed.' }
