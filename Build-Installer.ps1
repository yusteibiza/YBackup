param(
    [string] $IsccPath,
    [switch] $NoRestore,
    [switch] $SkipNuGetAudit
)

$ErrorActionPreference = 'Stop'
$installerDirectory = Join-Path $PSScriptRoot 'artifacts\installer'
$installerName = 'YBackup-x64-Setup.exe'
$output = Join-Path $installerDirectory $installerName

if (-not $IsccPath) {
    $candidates = @(
        (Join-Path $PSScriptRoot 'artifacts\.installer-tools\InnoSetup\ISCC.exe')
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
        (Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue).Source
    )
    $IsccPath = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
    if (-not $IsccPath) {
        throw 'Instala Inno Setup 6.7 o indica la ruta de ISCC.exe con -IsccPath.'
    }
}
$IsccPath = (Resolve-Path -LiteralPath $IsccPath).Path
$launcherCompiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $launcherCompiler -PathType Leaf)) {
    throw 'No se encontró el compilador de .NET Framework para el selector de idioma.'
}

[void](New-Item -ItemType Directory -Force -Path $installerDirectory)
$artifacts = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'artifacts')).Path
$staging = Join-Path $artifacts ('.installer-stage-' + [Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $staging)
$payload = Join-Path $staging 'payload'
$stagedInstaller = Join-Path $staging $installerName
$innerInstaller = Join-Path $staging 'YBackup-Install.exe'

try {
    & (Join-Path $PSScriptRoot 'Build.ps1') -Configuration Release -Platform x64 `
        -InstallerPayloadDirectory $payload -NoRestore:$NoRestore -SkipNuGetAudit:$SkipNuGetAudit
    if ($LASTEXITCODE -ne 0) { throw "La compilación de Release falló con código $LASTEXITCODE." }

    foreach ($required in 'YBackup.exe', 'YBackup.TaskRunner.exe', 'YBackup.pri', 'hostfxr.dll', 'Microsoft.UI.Xaml.dll', 'Tools\MySQL\win-x64\mysqldump.exe') {
        if (-not (Test-Path -LiteralPath (Join-Path $payload $required) -PathType Leaf)) {
            throw "Falta un archivo necesario en la distribución: $required"
        }
    }

    $resolvedPayload = (Resolve-Path -LiteralPath $payload).Path
    foreach ($directory in Get-ChildItem -LiteralPath $resolvedPayload -Directory) {
        if ($directory.Name -notmatch '^[a-z]{2,3}(-[a-z0-9]{2,8})*$' -or
            $directory.Name -match '^(es|ca|en|fr|it|pt)(-|$)' -or
            $directory.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            continue
        }
        $contents = @(Get-ChildItem -LiteralPath $directory.FullName -Force)
        if ($contents.Count -gt 0 -and
            -not ($contents | Where-Object { $_.PSIsContainer -or $_.Name -notmatch '(\.resources\.dll|\.mui)$' }) -and
            (Resolve-Path -LiteralPath $directory.FullName).Path -eq (Join-Path $resolvedPayload $directory.Name)) {
            Remove-Item -LiteralPath $directory.FullName -Recurse -Force
        }
    }

    $version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $payload 'YBackup.dll')).Version.ToString(3)
    & $IsccPath '/Qp' "/O$staging" "/DPayloadDir=$payload" "/DProductVersion=$version" `
        (Join-Path $PSScriptRoot 'Installer\YBackup.iss')
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $innerInstaller -PathType Leaf)) {
        throw "Inno Setup no generó el instalador (código $LASTEXITCODE)."
    }

    $launcherVersion = Join-Path $staging 'InstallerVersion.cs'
    Set-Content -LiteralPath $launcherVersion -Value "[assembly: System.Reflection.AssemblyVersion(`"$version`")]"
    & $launcherCompiler '/nologo' '/target:winexe' '/platform:anycpu' '/optimize+' '/codepage:65001' `
        '/reference:System.Windows.Forms.dll' '/reference:System.Drawing.dll' `
        "/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')" "/win32icon:$(Join-Path $PSScriptRoot 'Assets\YBackup.ico')" `
        "/resource:$innerInstaller,YBackup-Install.exe" "/out:$stagedInstaller" `
        (Join-Path $PSScriptRoot 'Installer\LanguageLauncher.cs') $launcherVersion
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $stagedInstaller -PathType Leaf)) {
        throw "No se pudo compilar el selector de idioma (código $LASTEXITCODE)."
    }

    Move-Item -LiteralPath $stagedInstaller -Destination $output -Force
    Get-Item -LiteralPath $output
}
finally {
    $resolved = (Resolve-Path -LiteralPath $staging).Path
    if ($resolved -eq $staging -and [IO.Path]::GetDirectoryName($resolved) -eq $artifacts -and
        -not (Get-Item -LiteralPath $resolved).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
