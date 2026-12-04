[CmdletBinding()]
param(
    [ValidateSet('Both', 'Light', 'Dark')][string]$Theme = 'Both',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$OutputDirectory,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$platform = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'ARM64' } else { 'x64' }
$rid = if ($platform -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$framework = 'net11.0-windows10.0.26100.0'
$appProject = Join-Path $repo 'src/CaptureTool.Presentation.Windows.WinUI/CaptureTool.Presentation.Windows.WinUI.csproj'
$runnerProject = Join-Path $repo 'tools/CaptureTool.MarketingScreenshots/CaptureTool.MarketingScreenshots.csproj'
$appExe = Join-Path $repo "src/CaptureTool.Presentation.Windows.WinUI/bin/$platform/$Configuration/unpackaged/$framework/$rid/CaptureTool.Presentation.Windows.WinUI.exe"
$runnerExe = Join-Path $repo "tools/CaptureTool.MarketingScreenshots/bin/$Configuration/$framework/$rid/CaptureTool.MarketingScreenshots.exe"

if (!$OutputDirectory) {
    $runName = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6)
    $OutputDirectory = Join-Path $repo "artifacts/marketing-screenshots/$runName"
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $OutputDirectory) -and
    @(Get-ChildItem -LiteralPath $OutputDirectory -Force).Count -gt 0) {
    throw "Output directory must be empty: $OutputDirectory"
}

Push-Location $repo
try {
    if (!$SkipBuild) {
        & dotnet build $appProject --configuration $Configuration "-p:Platform=$platform" "-p:RuntimeIdentifier=$rid" '-p:WindowsPackageType=None' '-p:WindowsAppSDKSelfContained=true' '-p:EnableMsixTooling=false' --verbosity quiet
        if ($LASTEXITCODE -ne 0) { throw 'Capture Tool build failed.' }
        & dotnet build $runnerProject --configuration $Configuration --runtime $rid --verbosity quiet
        if ($LASTEXITCODE -ne 0) { throw 'Screenshot runner build failed.' }
    }
    if (!(Test-Path -LiteralPath $appExe) -or !(Test-Path -LiteralPath $runnerExe)) {
        throw 'Build outputs are missing. Run again without -SkipBuild.'
    }
    Write-Host 'Preparing screenshot scenes in isolated app instances. Keep the Windows desktop unlocked.'
    & $runnerExe $appExe $OutputDirectory $Theme.ToLowerInvariant() $repo
    if ($LASTEXITCODE -ne 0) { throw "Screenshot generation failed. Diagnostics: $OutputDirectory" }
    Write-Host "Contact sheet: $(Join-Path $OutputDirectory 'contact-sheet.png')"
    Write-Host "Manifest: $(Join-Path $OutputDirectory 'manifest.json')"
}
finally {
    Pop-Location
}
