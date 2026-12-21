param([ValidateSet('x64', 'ARM64')] [string]$Platform = 'x64')
$ErrorActionPreference = 'Stop'
$root = Join-Path (Split-Path $PSScriptRoot -Parent) 'Vendor\FancyZones'
Push-Location $root
try {
    $out = "$root\bin\$Platform"
    New-Item -ItemType Directory -Force $out | Out-Null
    $inputs = Get-ChildItem src,deps,tools -File -Recurse | Where-Object {
        $_.FullName -notmatch '\\(x64|ARM64|obj|bin|Generated Files)\\'
    }
    $latest = @($inputs) + @(Get-ChildItem *.props,*.targets,$PSCommandPath) |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    $stamp = "$out\built.stamp"
    if ((Test-Path $stamp) -and (Get-Item $stamp).LastWriteTimeUtc -ge $latest.LastWriteTimeUtc -and
        (Test-Path "$out\PowerToys.FancyZones.exe") -and (Test-Path "$out\PowerToys.FancyZonesEditor.exe")) { return }

    $vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { throw 'Install Visual Studio C++ desktop tools and Windows SDK 10.0.26100.' }
    $hashes = @{
        'Microsoft.Windows.CppWinRT.2.0.250303.1' = '955E3051B35DB1C00177ED14AB6B7B995C3B32A53FDB6C184EA53B1DBA66E439'
        'Microsoft.Windows.ImplementationLibrary.1.0.260126.7' = '7D67BC71DD0EDC342DB44EA0334AC9B6A1776514F81694B0B5B3C7AC9D608E42'
    }
    foreach ($p in ([xml](Get-Content src\modules\fancyzones\FancyZonesLib\packages.config -Raw)).packages.package) {
        $id = $p.id.ToLowerInvariant()
        $ver = $p.version
        $name = "$($p.id).$ver"
        if (Test-Path "packages\$name\build\native\$($p.id).targets") { continue }
        $zip = Join-Path $env:TEMP "ph-$([guid]::NewGuid()).zip"
        try {
            curl.exe -fsSL --retry 2 "https://api.nuget.org/v3-flatcontainer/$id/$ver/$id.$ver.nupkg" -o $zip
            if ($LASTEXITCODE) { throw "Cannot download $name" }
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $digest = [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($zip))).Replace('-', '') }
            finally { $sha.Dispose() }
            if ($digest -ne $hashes[$name]) { throw "Cannot verify $name" }
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [IO.Compression.ZipFile]::ExtractToDirectory($zip, "$root\packages\$name")
        } finally { Remove-Item -LiteralPath $zip -ErrorAction SilentlyContinue }
    }
    # Do not inherit dotnet's MSBuild SDK selection in the native build.
    foreach ($key in 'MSBuildSDKsPath','MSBuildExtensionsPath','MSBUILD_EXE_PATH','MSBuildLoadMicrosoftTargetsReadOnly') {
        [Environment]::SetEnvironmentVariable($key, $null, 'Process')
    }
    & "$vs\MSBuild\Current\Bin\amd64\MSBuild.exe" src\modules\fancyzones\FancyZones\FancyZones.vcxproj /p:Configuration=Release "/p:Platform=$Platform" "/p:SolutionDir=$root\\" /p:VcpkgEnabled=false /p:RunCodeAnalysis=false /p:MultiProcessorCompilation=true /m:3 /v:minimal
    if ($LASTEXITCODE) { throw 'FancyZones engine build failed.' }
    Copy-Item "$Platform\Release\PowerToys.FancyZones.exe" $out -Force
    dotnet publish src\modules\fancyzones\editor\FancyZonesEditor -c Release -r "win-$($Platform.ToLowerInvariant())" --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $out
    if ($LASTEXITCODE) { throw 'FancyZones editor build failed.' }
    Set-Content $stamp 'ok'
} finally { Pop-Location }
