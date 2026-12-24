#Requires -Version 7.0

param(
    [switch] $UnitTests,
    [switch] $GenerationChecks,
    [ValidateSet('Checkstyle', 'SpotBugs')]
    [string] $Analyzer,
    [string] $Filter = "."
)

$ErrorActionPreference = 'Stop'

Set-StrictMode -Version 3.0
$packageRoot = (Resolve-Path "$PSScriptRoot/../..").Path.Replace('\', '/')
. "$packageRoot/../../eng/emitters/scripts/CommandInvocation-Helpers.ps1"
Set-ConsoleEncoding

Write-Host "PATH: $env:PATH"
Invoke-LoggedCommand "java -version"

Push-Location $packageRoot
try {
    if ($UnitTests) {
        Invoke-LoggedCommand "npm run typecheck"
        Invoke-LoggedCommand "npm run test"
        Write-Host "Emitter unit tests passed"

        Write-Host "Current PATH: $env:PATH"
        Write-Host "Current JAVA_HOME: $Env:JAVA_HOME"
        $env:JAVA_HOME = $env:JAVA_HOME_21_X64
        Write-Host "Updated JAVA_HOME: $Env:JAVA_HOME"

        $env:PATH = "$env:JAVA_HOME\bin;$env:PATH"

        Write-Host "Updated PATH: $env:PATH"
        
        # Run Spector tests (unit tests included in java/typescript package build)
        try {
            $generatorTestDir = Join-Path $packageRoot 'generator/http-client-generator-test'
            Push-Location $generatorTestDir
            try {
                & ./Setup.ps1
                & ./Spector-Tests.ps1
            }
            finally {
                Pop-Location
            }

            $generatorTestDir = Join-Path $packageRoot 'generator/http-client-generator-clientcore-test'
            Push-Location $generatorTestDir
            try {
                & ./Setup.ps1
                & ./Spector-Tests.ps1
            }
            finally {
                Pop-Location
            }

            Write-Host "Spector tests passed"
        } 
        catch {
            Write-Error "Spector tests failed: $_"
        }
        # Copy coverage report to artifacts directory
        try {
            $coverageReportDir = Join-Path $packageRoot 'generator/artifacts/coverage'
            if (!(Test-Path $coverageReportDir)) {
                New-Item -ItemType Directory -Path $coverageReportDir

                $sourceFile = Join-Path $packageRoot 'generator/http-client-generator-clientcore-test/tsp-spector-coverage-java-standard.json'
                $targetFile = Join-Path $coverageReportDir 'tsp-spector-coverage-java-standard.json'
                Copy-Item $sourceFile -Destination $targetFile
            }
        } catch {
            Write-Error "Failed to copy coverage report file: $_"
        }
    }
    if ($GenerationChecks) {
        try {
            # Generate code for Spector tests
            Write-Host "Generating test projects ..."
            & "$packageRoot/eng/scripts/Generate.ps1"
            Write-Host "Code generation is completed."
        }
        catch {
            Write-Error "Code generation failed: $_"
        }

        # Check difference between code in branch, and code just generated
        try {
            Write-Host 'Checking for differences in generated code...'
            & "$packageRoot/eng/scripts/Check-GitChanges.ps1"
            Write-Host 'Done. No code generation differences detected.'
        }
        catch {
            Write-Error 'Generated code is not up to date. Please run: eng/scripts/Generate.ps1'
        }
    }
    if ($Analyzer) {
        if ($env:JAVA_HOME_21_X64) {
            $env:JAVA_HOME = $env:JAVA_HOME_21_X64
            $env:PATH = "$(Join-Path $env:JAVA_HOME 'bin')$([IO.Path]::PathSeparator)$env:PATH"
        }

        $generatorTestDir = Join-Path $packageRoot 'generator/http-client-generator-test'
        Push-Location $generatorTestDir
        try {
            Write-Host "Running $Analyzer on generated Azure clients"
            if ($Analyzer -eq 'Checkstyle') {
                $goals = @('checkstyle:check')
                $report = 'checkstyle-result.xml'
            }
            else {
                $goals = @('compile', 'spotbugs:spotbugs')
                $report = 'spotbugsXml.xml'
            }
            $reportPath = Join-Path $generatorTestDir "target/$report"
            if (Test-Path -LiteralPath $reportPath) {
                Remove-Item -LiteralPath $reportPath
            }
            mvn --no-transfer-progress -T 1C @goals
            if ($LASTEXITCODE -ne 0) {
                throw "$Analyzer failed (Maven exit code $LASTEXITCODE)"
            }
            if (!(Test-Path -LiteralPath $reportPath -PathType Leaf)) {
                throw "$Analyzer did not produce $report"
            }
            $reportPath = (Get-Item -LiteralPath $reportPath).FullName
            Write-Host "$Analyzer report: $reportPath"
            if ($env:TF_BUILD -eq 'True') {
                Write-Host "##vso[task.uploadfile]$reportPath"
            }
        }
        finally {
            Pop-Location
        }
    }
}
finally {
    Pop-Location
}
