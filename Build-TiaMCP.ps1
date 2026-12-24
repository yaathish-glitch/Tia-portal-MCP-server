$ErrorActionPreference = "Stop"

$repoRoot = $PSScriptRoot
$solutionDir = Join-Path $repoRoot "tia-portal-mcp-main"
$solutionFile = Join-Path $solutionDir "TiaMcpServer.slnx"
$locationPushed = $false
$buildExitCode = 0

function Invoke-DotNet {
    param(
        [Parameter(Mandatory = $true)]
        [string[]] $Arguments,
        [Parameter(Mandatory = $true)]
        [string] $Step
    )

    Write-Host "`n> dotnet $($Arguments -join ' ')" -ForegroundColor Yellow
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
        throw "Could not determine the script folder. Run the saved Build-TiaMCP.ps1 file."
    }
    if (-not (Test-Path -LiteralPath $solutionFile -PathType Leaf)) {
        throw "Solution file not found: $solutionFile"
    }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw ".NET SDK was not found. Install the SDK specified by tia-portal-mcp-main\global.json."
    }

    Push-Location $solutionDir
    $locationPushed = $true

    Write-Host "`nRepository: $repoRoot" -ForegroundColor Gray
    Write-Host "Solution:   $solutionFile" -ForegroundColor Gray

    Invoke-DotNet -Arguments @("--version") -Step ".NET SDK check"
    Invoke-DotNet -Arguments @("restore", $solutionFile) -Step "NuGet restore"
    Invoke-DotNet -Arguments @("build", $solutionFile, "-c", "Release", "--no-restore") -Step "Release build"

    Write-Host "`nBUILD SUCCESSFUL" -ForegroundColor Green
    Write-Host "The Release build completed. Your TIA Portal project was not modified." -ForegroundColor Green
}
catch {
    $buildExitCode = 1
    Write-Host "`nBUILD FAILED: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Review the errors above. If a DLL is locked, close Claude Desktop and the running MCP server, then retry." -ForegroundColor Yellow
}
finally {
    if ($locationPushed) {
        Pop-Location
    }
}

if ($buildExitCode -ne 0) {
    exit $buildExitCode
}
