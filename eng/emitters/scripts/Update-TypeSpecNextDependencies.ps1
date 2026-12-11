#Requires -Version 7.0

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

# Keep the package selection of typespec-bump-deps, but resolve versions through
# the npm CLI so that the pipeline's authenticated .npmrc is used.
$packages = @(
    '@typespec/compiler'
    '@typespec/http'
    '@typespec/openapi'
    '@typespec/rest'
    '@typespec/versioning'
    '@typespec/xml'
    '@typespec/events'
    '@typespec/sse'
    '@typespec/streams'
    '@typespec/http-specs'
    '@typespec/spector'
    '@typespec/spec-api'
    '@azure-tools/typespec-client-generator-core'
    '@azure-tools/typespec-azure-core'
    '@azure-tools/typespec-azure-resource-manager'
    '@azure-tools/typespec-azure-rulesets'
    '@azure-tools/typespec-autorest'
    '@azure-tools/azure-http-specs'
    '@typespec/eslint-config-typespec'
    '@typespec/library-linter'
)

$packageJson = Get-Content -LiteralPath 'package.json' -Raw | ConvertFrom-Json -AsHashtable
foreach ($name in $packages) {
    $sections = @('dependencies', 'devDependencies', 'peerDependencies') | Where-Object {
        $packageJson[$_] -and $packageJson[$_].Contains($name)
    }
    if (-not $sections) {
        continue
    }

    $version = npm view "$name@next" version --json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or -not $version) {
        throw "Failed to resolve $name@next."
    }
    Write-Host "Resolved $name@next to $version"

    if ('peerDependencies' -in $sections) {
        if ('dependencies' -in $sections) {
            throw "$name is both a dependency and peer dependency."
        }

        $peerRange = $packageJson['peerDependencies'][$name]
        $matchingVersions = npm view "$name@$peerRange" version --json --prefer-offline 2>$null | ConvertFrom-Json -AsHashtable
        if ($LASTEXITCODE -ne 0 -and $matchingVersions.error.code -ne 'E404') {
            throw "Failed to check the peer range for ${name}: $($matchingVersions.error.summary)"
        }
        if ($version -notin $matchingVersions) {
            $parsed = [semver]$version
            $baseVersion = "$($parsed.Major).$($parsed.Minor).$($parsed.Patch)"
            $nextRange = if ($parsed.PreReleaseLabel) { ">=$baseVersion-0 <$baseVersion" } else { $version }
            $packageJson['peerDependencies'][$name] = "$peerRange || $nextRange"
        }
        $packageJson['devDependencies'] ??= [ordered]@{}
        $packageJson['devDependencies'][$name] = $version
    }
    else {
        foreach ($section in $sections) {
            $packageJson[$section][$name] = $version
        }
    }
}

$packageJson | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath 'package.json'
exit 0
