$ErrorActionPreference = "Stop"

$repoRoot = $PSScriptRoot
$solutionDir = Join-Path $repoRoot "tia-portal-mcp-main"
$solutionFile = Join-Path $solutionDir "TiaMcpServer.slnx"

function Invoke-DotNet {
    param(
        [Parameter(Mandatory = $true)]
        [string[]] $Arguments,

        [Parameter(Mandatory = $true)]
        [string] $Step
    )

    Write-Host "\`n> dotnet $($Arguments -join ' ')" -ForegroundColor Yellow
    & dotnet @Arguments

    if ($LASTEXITCODE -ne 0) {
        throw "$Step failed with exit code $LASTEXITCODE."
    }
}

try {
    Write-Host "========================================" -ForegroundColor Cyan
    Write-Host " TIA PORTAL MCP SERVER - RELEASE BUILD" -ForegroundColor Cyan
    Write-Host "========================================" -ForegroundColor Cyan

    if ([string]::IsNullOrWhiteSpace($repoRoot)) {
        throw "Could not determine the script folder. Save this file as Build-TiaMCP.ps1 and run the saved file."
    }

    if (-not (Test-Path -LiteralPath $solutionFile -PathType Leaf)) {
        throw "Solution file not found: $solutionFile"
    }

    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw ".NET SDK was not found. Install the .NET SDK version specified by tia-portal-mcp-main\global.json."
    }

    Push-Location $solutionDir

    Write-Host "\`nRepository: $repoRoot" -ForegroundColor Gray
    Write-Host "Solution:   $solutionFile" -ForegroundColor Gray

    Invoke-DotNet -Arguments @("--version") -Step ".NET SDK check"
    Invoke-DotNet -Arguments @("restore", $solutionFile) -Step "NuGet restore"
    Invoke-DotNet -Arguments @("build", $solutionFile, "-c", "Release", "--no-restore") -Step "Release build"

    Write-Host "\`nBUILD SUCCESSFUL" -ForegroundColor Green
    Write-Host "The Release build completed. This script does not change your TIA Portal project." -ForegroundColor Green
}
catch {
    Write-Host "\`nBUILD FAILED: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Review the errors above before connecting this build to Claude Desktop." -ForegroundColor Yellow
}
finally {
    if ((Get-Location).Path -eq $solutionDir) {
        Pop-Location
    }

    Write-Host "\`nPress Enter to close..." -ForegroundColor Cyan
    [void](Read-Host)
}
