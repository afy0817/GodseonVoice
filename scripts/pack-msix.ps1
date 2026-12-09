[CmdletBinding()]
param(
    [string]$PublishDir = "publish/msix",
    [string]$OutDir = "artifacts",
    [string]$Version = "",
    [string]$IdentityName = $env:MSSTORE_IDENTITY_NAME,
    [string]$Publisher = $env:MSSTORE_PUBLISHER,
    [string]$PublisherDisplayName = $env:MSSTORE_PUBLISHER_DISPLAY_NAME,
    [switch]$StageOnly
)

$ErrorActionPreference = "Stop"

$Root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$CsprojPath = Join-Path $Root "src/GodseonVoice/GodseonVoice.csproj"
$ManifestTemplate = Join-Path $Root "packaging/windows/AppxManifest.xml"
$AssetsDir = Join-Path $Root "packaging/windows/assets"
$StageDir = Join-Path $Root "build/msix-stage"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content -LiteralPath $CsprojPath -Encoding UTF8
    $Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Could not read <Version> from $CsprojPath"
    }
}

$CleanVersion = ($Version -replace '^v', '')
$BaseVersion = ($CleanVersion -split '[-+]')[0]
if ($BaseVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version '$Version' must start with major.minor.patch"
}
$MsixVersion = "$BaseVersion.0"

if ([string]::IsNullOrWhiteSpace($IdentityName)) { $IdentityName = "GodSeon.GodseonVoice" }
if ([string]::IsNullOrWhiteSpace($Publisher)) { $Publisher = "CN=FDAF052C-817C-4BBA-BD93-DF5BDCD10A92" }
if ([string]::IsNullOrWhiteSpace($PublisherDisplayName)) { $PublisherDisplayName = "GodSeon" }

function Escape-XmlValue([string]$Value) {
    return [System.Security.SecurityElement]::Escape($Value)
}

function Find-MakeAppx {
    $cmd = Get-Command makeappx.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $kitsRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path -LiteralPath $kitsRoot) {
        $candidates = Get-ChildItem -LiteralPath $kitsRoot -Directory |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName "x64\makeappx.exe" } |
            Where-Object { Test-Path -LiteralPath $_ }
        if ($candidates) { return ($candidates | Select-Object -First 1) }
    }
    throw "makeappx.exe not found in PATH or Windows Kits 10"
}

$PublishPath = if ([System.IO.Path]::IsPathRooted($PublishDir)) { $PublishDir } else { Join-Path $Root $PublishDir }
$OutPath = if ([System.IO.Path]::IsPathRooted($OutDir)) { $OutDir } else { Join-Path $Root $OutDir }

if (Test-Path -LiteralPath $StageDir) {
    Remove-Item -LiteralPath $StageDir -Recurse -Force
}
New-Item -ItemType Directory -Path (Join-Path $StageDir "Assets") -Force | Out-Null

if (-not $StageOnly) {
    $ExePath = Join-Path $PublishPath "GodseonVoice.exe"
    if (-not (Test-Path -LiteralPath $ExePath)) {
        throw "Published executable not found: $ExePath"
    }
    Copy-Item -Path (Join-Path $PublishPath "*") -Destination $StageDir -Recurse -Force
    Get-ChildItem -LiteralPath $StageDir -Filter *.pdb -Recurse -File | Remove-Item -Force
}

$RequiredAssets = @(
    "StoreLogo.png",
    "Square44x44Logo.png",
    "Square71x71Logo.png",
    "Square150x150Logo.png",
    "Square310x310Logo.png",
    "Wide310x150Logo.png"
)
foreach ($asset in $RequiredAssets) {
    $src = Join-Path $AssetsDir $asset
    if (-not (Test-Path -LiteralPath $src)) {
        throw "Missing MSIX asset: $src"
    }
    Copy-Item -LiteralPath $src -Destination (Join-Path $StageDir "Assets\$asset") -Force
}

Copy-Item -LiteralPath (Join-Path $Root "LICENSE") -Destination (Join-Path $StageDir "LICENSE.txt") -Force
Copy-Item -LiteralPath (Join-Path $Root "THIRD-PARTY-NOTICES.md") -Destination (Join-Path $StageDir "THIRD-PARTY-NOTICES.md") -Force

$ManifestXml = Get-Content -LiteralPath $ManifestTemplate -Raw -Encoding UTF8
$ManifestXml = $ManifestXml.Replace("__IDENTITY_NAME__", (Escape-XmlValue $IdentityName))
$ManifestXml = $ManifestXml.Replace("__PUBLISHER__", (Escape-XmlValue $Publisher))
$ManifestXml = $ManifestXml.Replace("__PUBLISHER_DISPLAY_NAME__", (Escape-XmlValue $PublisherDisplayName))
$ManifestXml = $ManifestXml.Replace("__VERSION__", $MsixVersion)
[System.IO.File]::WriteAllText((Join-Path $StageDir "AppxManifest.xml"), $ManifestXml, [System.Text.UTF8Encoding]::new($false))

if ($StageOnly) {
    Write-Host "Staged MSIX layout at $StageDir (version $MsixVersion)"
    exit 0
}

New-Item -ItemType Directory -Path $OutPath -Force | Out-Null
$MsixFile = Join-Path $OutPath "GodseonVoice-$CleanVersion-x64.msix"
if (Test-Path -LiteralPath $MsixFile) {
    Remove-Item -LiteralPath $MsixFile -Force
}

$MakeAppx = Find-MakeAppx
& $MakeAppx pack /v /o /d $StageDir /p $MsixFile
if ($LASTEXITCODE -ne 0) {
    throw "makeappx pack failed with exit code $LASTEXITCODE"
}

Write-Host "Packed MSIX: $MsixFile"
