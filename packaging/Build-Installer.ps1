param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = (Get-Date -Format 'yyyy.MM.dd'),
    [switch]$SkipReleaseBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$artifactRoot = Join-Path $repo 'artifacts'
$buildRoot = Join-Path $artifactRoot 'installer-build'
$releaseExecutable = Join-Path $repo 'WtProgram\bin\Release\WindowTabs.exe'
$installer = Join-Path $artifactRoot ("WindowTabs-Workspace-Edition-$Version-Setup.exe")
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$source = Join-Path $PSScriptRoot 'WindowTabsSetup.cs'
$icon = Join-Path $repo 'WtProgram\Resources\Bemo.ico'
$license = Join-Path $repo 'LICENSE'

if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw '.NET Framework C# compiler is unavailable.' }
foreach ($required in @($source,$icon,$license)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "Missing installer input: $required" }
}

New-Item -ItemType Directory -Path $artifactRoot,$buildRoot -Force | Out-Null
if (-not $SkipReleaseBuild) {
    dotnet build (Join-Path $repo 'WindowTabs.sln') -c Release "-p:Version=$Version" -p:NuGetAudit=false -nologo
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
}
if (-not (Test-Path -LiteralPath $releaseExecutable -PathType Leaf)) { throw 'Release executable is missing.' }
& (Join-Path $repo 'tests\Check-ReleaseVersion.ps1') -Executable $releaseExecutable -ExpectedVersion $Version

$assemblyInfo = Join-Path $buildRoot 'InstallerAssemblyInfo.cs'
$assemblyVersion = "$Version.0"
[IO.File]::WriteAllText($assemblyInfo,@"
using System.Reflection;
[assembly: AssemblyTitle("WindowTabs Workspace Edition Setup")]
[assembly: AssemblyProduct("WindowTabs Workspace Edition")]
[assembly: AssemblyCompany("WindowTabs contributors")]
[assembly: AssemblyCopyright("Licensed under the terms in LICENSE")]
[assembly: AssemblyVersion("$assemblyVersion")]
[assembly: AssemblyFileVersion("$assemblyVersion")]
[assembly: AssemblyInformationalVersion("$Version")]
"@,[Text.UTF8Encoding]::new($false))

$references = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','Microsoft.CSharp.dll') | ForEach-Object { "/reference:$_" }
$arguments = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/warnaserror+',"/out:$installer","/win32icon:$icon",
               "/resource:$releaseExecutable,WindowTabs.Payload.exe","/resource:$license,WindowTabs.LICENSE") + $references + @($source,$assemblyInfo)
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }

$verifyReport = Join-Path $buildRoot 'verify.txt'
$installReport = Join-Path $buildRoot 'install.txt'
$uninstallReport = Join-Path $buildRoot 'uninstall.txt'
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('WindowTabs-installer-test-' + [guid]::NewGuid().ToString('N'))

function Invoke-InstallerProbe([string[]]$Arguments,[string]$Name) {
    $quoted = $Arguments | ForEach-Object { '"' + $_.Replace('"','\"') + '"' }
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $installer
    $start.Arguments = $quoted -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) { throw "$Name failed with exit code $($process.ExitCode)." }
    }
    finally { $process.Dispose() }
}

Remove-Item -LiteralPath $verifyReport,$installReport,$uninstallReport -Force -ErrorAction SilentlyContinue
try {
    Invoke-InstallerProbe @('--verify',$verifyReport) 'Package verification'
    Invoke-InstallerProbe @('--test-install',$testRoot,$installReport) 'Isolated installation'
    $installedExecutable = Join-Path $testRoot 'WindowTabs.exe'
    if (-not (Test-Path -LiteralPath $installedExecutable -PathType Leaf)) { throw 'Isolated installation did not create WindowTabs.exe.' }
    $releaseHash = (Get-FileHash -LiteralPath $releaseExecutable -Algorithm SHA256).Hash
    $installedHash = (Get-FileHash -LiteralPath $installedExecutable -Algorithm SHA256).Hash
    if ($releaseHash -ne $installedHash) { throw 'Installed executable differs from the verified Release payload.' }
    Invoke-InstallerProbe @('--test-uninstall',$testRoot,$uninstallReport) 'Isolated uninstall'
    if (Test-Path -LiteralPath $testRoot) { throw 'Isolated uninstall left its test directory behind.' }
}
finally {
    if (Test-Path -LiteralPath $testRoot) {
        $resolved = [IO.Path]::GetFullPath($testRoot)
        $temporary = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
        if ($resolved.StartsWith($temporary,[StringComparison]::OrdinalIgnoreCase) -and $resolved.Contains('WindowTabs-installer-test-')) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}

$manifest = [ordered]@{
    version = $Version
    installer = $installer
    installerSha256 = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
    installerBytes = (Get-Item -LiteralPath $installer).Length
    payload = $releaseExecutable
    payloadSha256 = (Get-FileHash -LiteralPath $releaseExecutable -Algorithm SHA256).Hash.ToLowerInvariant()
    payloadBytes = (Get-Item -LiteralPath $releaseExecutable).Length
    verification = [IO.File]::ReadAllLines($verifyReport)
    installProbe = [IO.File]::ReadAllLines($installReport)
    uninstallProbe = [IO.File]::ReadAllLines($uninstallReport)
}
$manifestPath = Join-Path $artifactRoot 'installer-manifest.json'
[IO.File]::WriteAllText($manifestPath,($manifest | ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
Write-Host "INSTALLER_READY=$installer"
Write-Host "INSTALLER_SHA256=$($manifest.installerSha256)"
Write-Host "INSTALLER_BYTES=$($manifest.installerBytes)"
Write-Host "MANIFEST=$manifestPath"
