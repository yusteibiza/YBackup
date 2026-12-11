param(
    [ValidateSet('Release')]
    [string] $Configuration = 'Release',
    [ValidateSet('x64', 'ARM64')]
    [string] $Platform = 'x64',
    [switch] $NoRestore,
    [switch] $SkipNuGetAudit,
    [string] $InstallerPayloadDirectory
)

$ErrorActionPreference = 'Stop'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) {
    throw 'No se encontró Visual Studio Installer (vswhere.exe). Instala Visual Studio con las herramientas de WinUI 3.'
}

$appxToolsPath = $null
foreach ($installation in (& $vswhere -all -products '*' -property installationPath)) {
    $visualStudioTargets = Join-Path $installation 'MSBuild\Microsoft\VisualStudio'
    if (-not (Test-Path -LiteralPath $visualStudioTargets)) { continue }

    $appxToolsPath = Get-ChildItem -LiteralPath $visualStudioTargets -Directory -Filter 'v*' |
        ForEach-Object { Join-Path $_.FullName 'AppxPackage' } |
        Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Microsoft.Build.Packaging.Pri.Tasks.dll') } |
        Select-Object -First 1

    if ($appxToolsPath) { break }
}

if (-not $appxToolsPath) {
    throw 'No se encontraron las tareas MSBuild de PRI de WinUI. Repara Visual Studio e instala el componente de desarrollo de aplicaciones de Windows.'
}

$projectRoot = $PSScriptRoot
$distributionDirectory = if ($InstallerPayloadDirectory) {
    [IO.Path]::GetFullPath($InstallerPayloadDirectory).TrimEnd('\') + '\'
} else {
    Join-Path $projectRoot "artifacts\$Platform\$Configuration\"
}
$arguments = @(
    'build',
    (Join-Path $projectRoot 'YBackup.TaskRunner\YBackup.TaskRunner.csproj'),
    '--configuration', $Configuration,
    ('--property:Platform=' + $Platform),
    ('--property:RuntimeIdentifiers=win-' + $Platform.ToLowerInvariant()),
    ('--property:AppxMSBuildToolsPath=' + ($appxToolsPath.TrimEnd('\') + '\')),
    ('--property:OutDir=' + $distributionDirectory),
    '--disable-build-servers',
    '--verbosity:minimal'
)
if ($InstallerPayloadDirectory) {
    $runtimeId = 'win-' + $Platform.ToLowerInvariant()
    $arguments += @('--runtime', $runtimeId, '--self-contained', 'true', '--property:WindowsAppSDKSelfContained=true')
}
if ($NoRestore) { $arguments += '--no-restore' }
if ($SkipNuGetAudit) { $arguments += '--property:NuGetAudit=false' }

Push-Location $projectRoot
$previousTelemetryOptOut = $env:DOTNET_CLI_TELEMETRY_OPTOUT
if ([string]::IsNullOrWhiteSpace($previousTelemetryOptOut)) { $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1' }
$buildExitCode = 1
try {
    & dotnet @arguments
    $buildExitCode = $LASTEXITCODE
}
finally {
    if ([string]::IsNullOrWhiteSpace($previousTelemetryOptOut)) { Remove-Item Env:DOTNET_CLI_TELEMETRY_OPTOUT -ErrorAction SilentlyContinue }
    Pop-Location
}
if ($Configuration -eq 'Release') {
    $releaseRoot = [System.IO.Path]::GetFullPath($distributionDirectory).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    # SqlClient's satellite assemblies are optional here: YBackup supplies its
    # own translations and falls back to the neutral resource for these errors.
    # Clean after every Release attempt so stale language folders do not remain
    # even when an apphost is temporarily locked and the build fails.
    $unusedWinUiLanguages = @('cs', 'de', 'ja', 'ko', 'pl', 'ru', 'tr', 'zh-Hans', 'zh-Hant')
    foreach ($languageFolder in Get-ChildItem -LiteralPath $releaseRoot -Directory -ErrorAction SilentlyContinue) {
        if ($languageFolder.Name -in $unusedWinUiLanguages -and
            [System.IO.Path]::GetFullPath($languageFolder.Parent.FullName) -eq $releaseRoot) {
            Remove-Item -LiteralPath $languageFolder.FullName -Recurse -Force
        }
    }
}
exit $buildExitCode
