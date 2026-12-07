#Requires -Version 7.0

param(
    [switch] $UnitTests,
    [switch] $GenerationChecks,
    [string] $Filter = "."
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
$packageRoot = (Resolve-Path "$PSScriptRoot/../..").Path.Replace('\', '/')
. "$packageRoot/../../eng/emitters/scripts/CommandInvocation-Helpers.ps1"
Set-ConsoleEncoding

Push-Location $packageRoot
$repoRoot = (Resolve-Path "$packageRoot/../..").Path
$nugetConfigPath = (Join-Path $repoRoot "eng/nuget.config")
$ciNugetAuditArg = $env:TF_BUILD ? "-p:NuGetAudit=false" : ""
$previousRestoreConfigFile = $env:RestoreConfigFile
$previousNuGetAudit = $env:NuGetAudit
# On CI, oversubscribe generation since each job spends much of its time on process startup and I/O.
$generationParallelism = $env:TF_BUILD ? [Environment]::ProcessorCount * 2 : 0
# On CI, Spector tests only run in jobs that set CSHARP_RUN_SPECTOR_TESTS (see eng/pipeline/templates/ci-stages.yml).
$runSpectorTests = (-not $env:TF_BUILD) -or ($env:CSHARP_RUN_SPECTOR_TESTS -eq 'true')
try {
    # Ensure all dotnet processes, including those spawned by npm scripts and generation,
    # restore through the repository's Azure DevOps feed instead of nuget.org.
    $env:RestoreConfigFile = $nugetConfigPath
    if ($env:TF_BUILD) {
        $env:NuGetAudit = "false"
    }

    if ($UnitTests) {
        Push-Location "$packageRoot"
        try {
            Invoke-LoggedCommand "dotnet nuget list source --configfile `"$nugetConfigPath`"" -GroupOutput

            # test the emitter
            Invoke-LoggedCommand "npm run build" -GroupOutput
            Invoke-LoggedCommand "npm run test:emitter" -GroupOutput

            # enforce cop static-analysis rules on the generator sources
            Invoke-LoggedCommand "./eng/scripts/Invoke-Cop.ps1" -GroupOutput

            # test the generator; it was already built by `npm run build` above
            Invoke-LoggedCommand "dotnet test ./generator --no-build -p:RestoreConfigFile=`"$nugetConfigPath`" $ciNugetAuditArg" -GroupOutput

            Invoke-LoggedCommand "dotnet test ./playground-server.Tests -p:RestoreConfigFile=`"$nugetConfigPath`" $ciNugetAuditArg" -GroupOutput

            Invoke-LoggedCommand "node --test ./playground-server.Tests/install-azure-generators.node-test.mjs ./playground-server.Tests/deploy.node-test.mjs" -GroupOutput

            if ($runSpectorTests) {
                Invoke-LoggedCommand "./eng/scripts/Get-Spector-Coverage.ps1 -SkipBuild -GenerationParallelism $generationParallelism" -GroupOutput
            }
            else {
                Write-Host "Skipping Spector tests; they run in the primary Node Linux and Windows CI jobs." -ForegroundColor Yellow
            }
        }
        finally {
            Pop-Location
        }
    }
    if ($GenerationChecks) {
        Set-StrictMode -Version 1

        $packageJson = Get-Content -Raw "..\..\package.json" | ConvertFrom-Json

        Write-Host "Installing pnpm" -ForegroundColor Cyan
        Invoke-LoggedCommand "npm install -g $($packageJson.packageManager)" -GroupOutput

        Write-Host "Setting up workspace" -ForegroundColor Cyan
        Invoke-LoggedCommand "pnpm setup:min" $packageRoot/../..

        # Generate.ps1 builds the emitter and the generator projects needed for generation, so a full build is not needed here
        Invoke-LoggedCommand "npm run regen-docs" -GroupOutput
        # run E2E Test for TypeSpec emitter
        Write-Host "Generating test projects ..."
        & "$packageRoot/eng/scripts/Generate.ps1" -GenerationParallelism $generationParallelism
        Write-Host 'Code generation is completed.'

        try {
            Write-Host 'Checking for differences in generated code...'
            & "$packageRoot/eng/scripts/Check-GitChanges.ps1"
            Write-Host 'Done. No code generation differences detected.'
        }
        catch {
            Write-Error 'Generated code is not up to date. Please run: eng/Generate.ps1'
        }
    }
}
finally {
    $env:RestoreConfigFile = $previousRestoreConfigFile
    $env:NuGetAudit = $previousNuGetAudit
    Pop-Location
}
