#Requires -Version 7.0

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
. "$PSScriptRoot/../../eng/emitters/scripts/CommandInvocation-Helpers.ps1"

Push-Location $PSScriptRoot
try {
    Invoke-LoggedCommand "npm ci --registry=https://pkgs.dev.azure.com/azure-sdk/public/_packaging/azure-sdk-for-js/npm/registry/"
    Invoke-LoggedCommand "npm run clean"
    Invoke-LoggedCommand "npm run build:generator:jar"
    Invoke-LoggedCommand "npm run build:emitter"
    Invoke-LoggedCommand "npm pack"
}
finally {
    Pop-Location
}
