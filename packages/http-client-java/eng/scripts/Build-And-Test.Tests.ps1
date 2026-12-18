# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

function Assert-Equal($Expected, $Actual) {
    if ($Expected -cne $Actual) {
        throw "Expected '$Expected', got '$Actual'."
    }
}

$packageRoot = (Resolve-Path "$PSScriptRoot/../..").Path
$root = Join-Path ([System.IO.Path]::GetTempPath()) "java-build-tests-$([guid]::NewGuid())"
$fixture = Join-Path $root 'packages/http-client-java'
$global:JavaBuildCommands = [System.Collections.Generic.List[object]]::new()
$global:JavaBuildFailMaven = $false
$originalPath = $env:PATH
$originalJavaHome = $env:JAVA_HOME
$originalJavaHome21 = $env:JAVA_HOME_21_X64

function npm {
    $arguments = @($args)
    $global:JavaBuildCommands.Add(@{
        Tool = 'npm'
        Arguments = $arguments
        Directory = (Get-Location).Path
    })
    $global:LASTEXITCODE = 0
    if ($arguments[0] -eq 'run' -and $arguments[1] -in @('build', 'build:generator', 'build:generator:jar')) {
        $package = Get-Content (Join-Path (Get-Location) 'package.json') -Raw | ConvertFrom-Json
        Invoke-Expression $package.scripts.($arguments[1])
    }
    elseif ($arguments[0] -eq 'pack') {
        $name = 'typespec-http-client-java-0.9.0.tgz'
        Set-Content -LiteralPath $name -Value 'test package'
        Write-Output $name
    }
}

function mvn {
    $global:JavaBuildCommands.Add(@{
        Tool = 'mvn'
        Arguments = @($args)
        Directory = (Get-Location).Path
    })
    $global:LASTEXITCODE = [int]$global:JavaBuildFailMaven
    if ($LASTEXITCODE -eq 0 -and ($args -contains 'checkstyle:check' -or $args -contains 'spotbugs:spotbugs')) {
        $null = New-Item -ItemType Directory -Path 'target' -Force
        if ($args -contains 'checkstyle:check') {
            Set-Content -LiteralPath 'target/checkstyle-result.xml' -Value '<checkstyle />'
        }
        if ($args -contains 'spotbugs:spotbugs') {
            Set-Content -LiteralPath 'target/spotbugsXml.xml' -Value '<BugCollection />'
        }
    }
}

function java { $global:LASTEXITCODE = 0 }
function node {
    $global:LASTEXITCODE = 0
    Write-Output '0.9.0'
}

try {
    $files = @(
        'package.json',
        'Setup.ps1',
        'emitter/src/options.ts',
        'eng/scripts/Build-Packages.ps1',
        'eng/scripts/Test-Packages.ps1',
        'generator/http-client-generator-test/Setup.ps1',
        'generator/http-client-generator-test/Spector-Tests.ps1',
        'generator/http-client-generator-clientcore-test/Setup.ps1',
        'generator/http-client-generator-clientcore-test/Spector-Tests.ps1'
    )
    foreach ($file in $files) {
        $destination = Join-Path $fixture $file
        $null = New-Item -ItemType Directory -Path (Split-Path $destination) -Force
        Copy-Item -LiteralPath (Join-Path $packageRoot $file) -Destination $destination
    }
    $helpers = Join-Path $root 'eng/emitters/scripts'
    $null = New-Item -ItemType Directory -Path $helpers -Force
    Copy-Item -LiteralPath "$packageRoot/../../eng/emitters/scripts/CommandInvocation-Helpers.ps1" -Destination $helpers
    Set-Content -LiteralPath (Join-Path $helpers 'Generate-APIView-CodeFile.ps1') -Value '$global:LASTEXITCODE = 0'
    Set-Content -LiteralPath (Join-Path $fixture 'generator/http-client-generator-clientcore-test/tsp-spector-coverage-java-standard.json') -Value '{}'
    $env:JAVA_HOME_21_X64 = $root
    $env:PATH = $root

    Push-Location $fixture
    try {
        & './Setup.ps1'
        $builds = @($global:JavaBuildCommands | Where-Object Tool -eq 'mvn')
        Assert-Equal 1 $builds.Count
        $arguments = $builds[0].Arguments
        Assert-Equal $true ($arguments -contains 'package')
        Assert-Equal $false ($arguments -contains 'install')
        Assert-Equal $true ($arguments -contains 'maven.test.skip=true')
        Assert-Equal $true ($arguments -contains 'spotless.skip=true')

        $global:JavaBuildCommands.Clear()
        & './eng/scripts/Build-Packages.ps1' -Output (Join-Path $root 'artifacts')
        $builds = @($global:JavaBuildCommands | Where-Object Tool -eq 'mvn' | Where-Object { $_.Arguments -contains 'install' })
        Assert-Equal 1 $builds.Count
        Assert-Equal $false ($builds[0].Arguments -contains 'maven.test.skip=true')

        $global:JavaBuildCommands.Clear()
        & './eng/scripts/Test-Packages.ps1' -UnitTests
        $builds = @($global:JavaBuildCommands | Where-Object Tool -eq 'mvn' | Where-Object { $_.Arguments -contains 'install' })
        Assert-Equal 0 $builds.Count
        $spectorTests = @($global:JavaBuildCommands | Where-Object Tool -eq 'mvn' | Where-Object { $_.Arguments -contains 'test' })
        Assert-Equal 2 $spectorTests.Count
        $azureTestDir = Join-Path $fixture 'generator/http-client-generator-test'
        Assert-Equal $azureTestDir $spectorTests[0].Directory
        Assert-Equal (Join-Path $fixture 'generator/http-client-generator-clientcore-test') $spectorTests[1].Directory
        $analysis = @($global:JavaBuildCommands | Where-Object { 'verify' -in $_.Arguments -or 'checkstyle:check' -in $_.Arguments -or 'spotbugs:spotbugs' -in $_.Arguments })
        Assert-Equal 0 $analysis.Count

        foreach ($analyzer in 'Checkstyle', 'SpotBugs') {
            $global:JavaBuildCommands.Clear()
            & './eng/scripts/Test-Packages.ps1' -Analyzer $analyzer
            Assert-Equal 1 $global:JavaBuildCommands.Count
            Assert-Equal 'mvn' $global:JavaBuildCommands[0].Tool
            Assert-Equal $azureTestDir $global:JavaBuildCommands[0].Directory
            $arguments = $global:JavaBuildCommands[0].Arguments
            Assert-Equal ($analyzer -eq 'Checkstyle') ($arguments -contains 'checkstyle:check')
            Assert-Equal ($analyzer -eq 'SpotBugs') ($arguments -contains 'spotbugs:spotbugs')
            Assert-Equal ($analyzer -eq 'SpotBugs') ($arguments -contains 'compile')
            Assert-Equal $false ($arguments -contains 'test')

            $global:JavaBuildFailMaven = $true
            $failure = $null
            try {
                & './eng/scripts/Test-Packages.ps1' -Analyzer $analyzer
            }
            catch {
                $failure = $_.Exception.Message
            }
            finally {
                $global:JavaBuildFailMaven = $false
            }
            Assert-Equal "$analyzer failed (Maven exit code 1)" $failure
        }

        $global:JavaBuildCommands.Clear()
        $global:JavaBuildFailMaven = $true
        $failed = $false
        try {
            & './Setup.ps1'
        }
        catch {
            if ($_.Exception.Message -notlike '*npm run build:generator:jar*') { throw }
            $failed = $true
        }
        Assert-Equal $true $failed
        $packages = @($global:JavaBuildCommands | Where-Object Tool -eq 'npm' | Where-Object { $_.Arguments -contains 'pack' })
        Assert-Equal 0 $packages.Count
        Write-Host 'Java build and test orchestration tests passed.'
        $global:LASTEXITCODE = 0
    }
    finally {
        Pop-Location
    }
}
finally {
    $env:PATH = $originalPath
    $env:JAVA_HOME = $originalJavaHome
    $env:JAVA_HOME_21_X64 = $originalJavaHome21
    Remove-Item -LiteralPath $root -Recurse -Force
    Remove-Variable -Name JavaBuildCommands -Scope Global
    Remove-Variable -Name JavaBuildFailMaven -Scope Global
}
