#Requires -Version 7.0

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

Write-Host "Running Spector tests"

Write-Host "Starting the Spector server"
npm run spector-start
if ($LASTEXITCODE -ne 0) {
    throw "Failed to start the Spector server"
}
try {
    Write-Host "Compile, run the tests, and analyze generated code"
    mvn clean verify --no-transfer-progress -T 1C
    if ($LASTEXITCODE -ne 0) {
        throw "Spector tests or generated code analysis failed"
    }

    foreach ($report in 'checkstyle-result.xml', 'spotbugsXml.xml') {
        $reportPath = (Get-Item -LiteralPath (Join-Path $PSScriptRoot "target/$report")).FullName
        Write-Host "Generated code analysis report: $reportPath"
        if ($env:TF_BUILD -eq 'True') {
            Write-Host "##vso[task.uploadfile]$reportPath"
        }
    }
}
finally {
    Write-Host "Stopping the Spector server"
    npm run spector-stop
}

Write-Host "Finished running the Spector tests"
