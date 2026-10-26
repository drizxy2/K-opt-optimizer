param(
    [Parameter(Mandatory = $true)]
    [string]$PublishRoot
)

$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$publishPath = [System.IO.Path]::GetFullPath($PublishRoot)
$desktopAssembly = Join-Path $publishPath "KOpt.Desktop.dll"
$apiDirectory = Join-Path $publishPath "backend"
$apiAssembly = Join-Path $apiDirectory "KOpt.Api.dll"

if (-not (Test-Path -LiteralPath $desktopAssembly -PathType Leaf)) {
    throw "Published desktop assembly not found: $desktopAssembly"
}

if (-not (Test-Path -LiteralPath $apiAssembly -PathType Leaf)) {
    throw "Published API assembly not found: $apiAssembly"
}

$toolManifest = Join-Path $repositoryRoot ".config\dotnet-tools.json"
& dotnet tool restore --tool-manifest $toolManifest
if ($LASTEXITCODE -ne 0) {
    throw "Unable to restore the pinned .NET obfuscation tool."
}

$temporaryOutput = Join-Path $env:TEMP "KOptObfuscation_$([guid]::NewGuid().ToString('N'))"
$configurationPath = Join-Path $temporaryOutput "obfuscar.xml"
New-Item -ItemType Directory -Path $temporaryOutput | Out-Null

try {
    $escapedPublishPath = [System.Security.SecurityElement]::Escape($publishPath)
    $escapedOutputPath = [System.Security.SecurityElement]::Escape($temporaryOutput)
    $escapedDesktopAssembly = [System.Security.SecurityElement]::Escape($desktopAssembly)
    $escapedApiAssembly = [System.Security.SecurityElement]::Escape($apiAssembly)
    $configuration = @"
<?xml version="1.0" encoding="utf-8"?>
<Obfuscator>
  <Var name="InPath" value="$escapedPublishPath" />
  <Var name="OutPath" value="$escapedOutputPath" />
  <Var name="KeepPublicApi" value="true" />
  <Var name="HidePrivateApi" value="true" />
  <Var name="RenameProperties" value="false" />
  <Var name="RenameEvents" value="false" />
  <Var name="HideStrings" value="false" />
  <Module file="$escapedDesktopAssembly">
    <SkipType name="KOpt.Desktop.App" skipMethods="true" skipFields="true" skipProperties="true" skipEvents="true" />
    <SkipType name="KOpt.Desktop.MainWindow" skipMethods="true" skipFields="true" skipProperties="true" skipEvents="true" />
  </Module>
</Obfuscator>
"@
    Set-Content -LiteralPath $configurationPath -Value $configuration -Encoding utf8

    Push-Location $repositoryRoot
    try {
        & dotnet tool run obfuscar.console -- $configurationPath
        if ($LASTEXITCODE -ne 0) {
            throw "Obfuscar failed to transform the published assemblies."
        }
    }
    finally {
        Pop-Location
    }

    $obfuscatedDesktopAssembly = Join-Path $temporaryOutput "KOpt.Desktop.dll"
    if (-not (Test-Path -LiteralPath $obfuscatedDesktopAssembly -PathType Leaf)) {
        throw "Obfuscar did not produce the expected desktop assembly."
    }

    Copy-Item -LiteralPath $obfuscatedDesktopAssembly -Destination $desktopAssembly -Force
    Get-ChildItem -LiteralPath $publishPath -Filter "*.pdb" -File -Recurse |
        Remove-Item -Force
}
finally {
    if (Test-Path -LiteralPath $temporaryOutput) {
        Remove-Item -LiteralPath $temporaryOutput -Recurse -Force
    }
}
