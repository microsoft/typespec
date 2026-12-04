#Requires -Version 7.0

param(
    # Skip rebuilding the emitter and generator, e.g. when the caller has already built them.
    [switch] $SkipBuild,
    # Maximum number of concurrent generation jobs; 0 uses the default of Invoke-ParallelGeneration.
    [int] $GenerationParallelism = 0
)

Import-Module "$PSScriptRoot\Generation.psm1" -DisableNameChecking -Force;
Import-Module "$PSScriptRoot\Spector-Helper.psm1" -DisableNameChecking -Force;

if (-not $SkipBuild) {
    Refresh-Build
}

$packageRoot = Resolve-Path (Join-Path $PSScriptRoot '..' '..')
$spectorCsproj = Join-Path $packageRoot 'generator' 'TestProjects' 'Spector.Tests' 'TestProjects.Spector.Tests.csproj'
$spectorRoot = Join-Path $packageRoot 'generator' 'TestProjects' 'Spector'
$artifactsDir = Join-Path $packageRoot 'generator' 'artifacts'
$coverageDir = Join-Path $artifactsDir 'coverage'

if (-not (Test-Path $coverageDir)) {
    New-Item -ItemType Directory -Path $coverageDir | Out-Null
}

$specs = Get-Sorted-Specs

# generate all
$generationJobs = @()
$projectDirs = @()
foreach ($specFile in $specs) {
    $subPath = Get-SubPath $specFile
    $folders = $subPath.Split([System.IO.Path]::DirectorySeparatorChar)
    $outputDir = Join-Path $spectorRoot $subPath

    $generationJobs += @{
        Name = $subPath
        OutputDir = $outputDir
        Commands = @(Get-SpecGenerationCommands $specFile $subPath $outputDir -createOutputDirIfNotExist $false)
    }

    # versioning and srv-driven projects are built through their references from the Spector test project
    if (-not ($folders.Contains("versioning") -or $folders.Contains("srv-driven"))) {
        $projectDirs += $outputDir
    }
}

Invoke-ParallelGeneration $generationJobs -ThrottleLimit $GenerationParallelism

# collect projects after generation since generation deletes and recreates the project files
$projectsToBuild = @($spectorCsproj)
foreach ($projectDir in $projectDirs) {
    $projectsToBuild += Get-ChildItem -Path $projectDir -Recurse -Filter '*.csproj' | ForEach-Object FullName
}

# build all generated projects and the test project in a single parallel build
Write-Host "Building generated Spector projects" -ForegroundColor Cyan
$solutionPath = Join-Path $artifactsDir 'spector-coverage.slnx'
$solutionProjects = $projectsToBuild | Sort-Object -Unique | ForEach-Object {
    "  <Project Path=`"$([System.Security.SecurityElement]::Escape([System.IO.Path]::GetRelativePath($artifactsDir, $_).Replace('\', '/')))`" />"
}
Set-Content -Path $solutionPath -Value (@('<Solution>') + $solutionProjects + @('</Solution>'))
Invoke "dotnet build $solutionPath"
# exit if the build failed
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

# test all
Write-Host "Generating Spector coverage" -ForegroundColor Cyan
$command  = "dotnet test $spectorCsproj --no-build"
Invoke $command
# exit if the testing failed
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
# restore all
foreach ($specFile in $specs) {
    $subPath = Get-SubPath $specFile
   
    Write-Host "Restoring $subPath" -ForegroundColor Cyan
    
    $outputDir = Join-Path $spectorRoot $subPath
    $command = "git clean -xfd $outputDir"
    Invoke $command
    # exit if the restore failed
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    # Only restore if git tracks files in this directory (new specs won't have tracked files)
    $trackedFiles = & git ls-files $outputDir
    if ($trackedFiles) {
        $command = "git restore $outputDir"
        Invoke $command
        # exit if the restore failed
        if ($LASTEXITCODE -ne 0) {
            exit $LASTEXITCODE
        }
    }
}
