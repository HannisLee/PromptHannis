# Feed click coordinates and times to the gate. No global hook is installed.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$test = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([Guid]::NewGuid().ToString()))
Copy-Item -LiteralPath (Join-Path $root 'Source/Editor/DoubleClickGate.cs') -Destination $test
@'
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
</Project>
'@ | Set-Content (Join-Path $test 'Test.csproj')
@'
using PromptHannis;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); }
DoubleClickGate gate = null!; int asked = 0; bool allow = true;
void New() { gate = new(6, 6, 500); asked = 0; allow = true; }
bool Down(int x, uint t) => gate.Down(x, 10, t, () => { asked++; return allow; });
bool Up(int x) => gate.Up(x, 10);

New();
Check(!Down(100, 1000) && !Up(100) && asked == 0, "First click reaches the app");
Check(Down(103, 1300) && Up(103) && asked == 1, "Second click is withheld");
Check(!Down(103, 1400) && !Up(103), "Next click is a new first click");
New();
Check(!Down(100, 1000) && !Up(100) && !Down(100, 1501) && !Up(100) && asked == 0, "Too slow");
Check(Down(100, 1700) && Up(100), "Slow click still starts a new pair");
New();
Check(!Down(100, 1000) && !Up(100) && !Down(107, 1200) && asked == 0, "Too far");
New();
Check(!Down(100, 1000) && !Up(150) && !Down(100, 1200) && asked == 0, "Drag is not a click");
New(); allow = false;
Check(!Down(100, 1000) && !Up(100) && !Down(100, 1200) && !Up(100) && asked == 1, "Excluded area keeps its double-click");
New();
Check(!Down(100, 1000) && !Up(100), "Before reset"); gate.Reset();
Check(!Down(100, 1200) && asked == 0, "Reset");
New();
Check(!Down(100, uint.MaxValue - 50) && !Up(100) && Down(100, 100) && Up(100), "Tick wraparound");
Console.WriteLine("PASS withheld second click, timing, distance, drag, exclusion, reset, wraparound");
'@ | Set-Content (Join-Path $test 'Program.cs')
dotnet run --project (Join-Path $test 'Test.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Double-click test failed.' }
