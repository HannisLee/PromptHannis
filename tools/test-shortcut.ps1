# Drive the recorder's key state directly. No global hook is installed.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$test = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([Guid]::NewGuid().ToString()))
Copy-Item -LiteralPath (Join-Path $root 'Source/Settings/ShortcutRecorder.cs') -Destination $test
@'
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
</Project>
'@ | Set-Content (Join-Path $test 'Test.csproj')
@'
using PromptHannis;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); }
var recorder = new ShortcutRecorder();
Shortcut? result = null; Shortcut preview = default; int finished = 0, rejected = 0;
void Begin(params int[] down) => Open(false, down);
void Open(bool trigger, params int[] down) { finished = rejected = 0; result = null;
    recorder.Begin(trigger, down, p => preview = p, () => rejected++, r => { result = r; finished++; }); }
bool Down(int key) => recorder.Handle(key, true);
bool Up(int key) => recorder.Handle(key, false);

Begin();
Check(Down(0xA4) && preview.Alt && Down('W') && Down('W') && finished == 0, "Alt+W held");
Check(Up('W') && finished == 0 && Up(0xA4) && finished == 1, "Finish after release");
Check(result == new Shortcut(false, false, true, false, 'W') && !Down('A'), "Alt+W result");
Begin();
Check(Down(0x5B) && Down(0xA0) && Down(0xC0) && Up(0x5B) && Up(0xA0) && Up(0xC0), "Win swallowed");
Check(result == new Shortcut(true, false, false, true, 0xC0), "Win+Shift+backtick");
Begin();
Check(Down('A') && rejected == 1 && Up('A') && Down(0xA0) && Down('A') && rejected == 2 && recorder.Active, "Needs modifier");
Check(Up('A') && Down(0x74) && Up(0x74) && Up(0xA0) && result?.Code == 0x74, "Shift+F5");
Begin();
Check(Down(0xA2) && Up(0xA2) && !preview.Ctrl && Down(0x1B) && Up(0x1B) && finished == 1 && result == null, "Esc cancels");
Begin();
Check(!Down(0x09) && finished == 1 && result == null, "Tab moves on");
Begin(0x0D, 0xA2);
Check(!Down(0x0D) && !Up(0x0D) && !Down(0xA2) && !Up(0xA2) && Down(0xA2), "Existing keys pass through");
recorder.Stop();
Check(finished == 1 && !recorder.Active && !Up(0xA2), "Stop");
Begin();
Check(Down(5) && rejected == 1 && Up(5) && recorder.Active, "Mouse button is not a hotkey");
foreach (int key in new[] { 4, 5, 6, 0x7C, 0xA6 })
{
    Open(true);
    Check(Down(key) && Up(key) && finished == 1 && result == new Shortcut(false, false, false, false, key), "Trigger " + key);
}
Open(true);
Check(Down('A') && rejected == 1 && Up('A') && Down(0xA2) && Down('A'), "Letter needs modifier");
Thread.Sleep(40);
Check(Up('A') && Up(0xA2) && result == new Shortcut(false, true, false, false, 'A') && recorder.HeldMilliseconds >= 30, "Trigger chord and hold time");
Console.WriteLine("PASS triggers, chords, Win, release, repeat, rejection, Esc, Tab, held keys, stop");
'@ | Set-Content (Join-Path $test 'Program.cs')
dotnet run --project (Join-Path $test 'Test.csproj') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Shortcut recorder test failed.' }
