# ============================================
# TIA Portal MCP Server
# SingleBit Color Allocation - Pull and Build
# Branch: feature/singlebit-color-allocation
# ============================================

$ErrorActionPreference = "Stop"

$RepoPath = "C:\Users\keystonev21\Documents\Tia-portal-MCP-server-FinalFix"
$Branch = "feature/singlebit-color-allocation"
$SolutionPath = Join-Path $RepoPath "tia-portal-mcp-main\TiaMcpServer.slnx"
$TiaPortalV21Dir = "C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"

function Invoke-Git {
    param([Parameter(Mandatory = $true)][string[]]$GitArgs)
    & git @GitArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Git command failed: git $($GitArgs -join ' ')"
    }
}

Write-Host ([Environment]::NewLine + "=== STEP 1: Validate repository ===") -ForegroundColor Cyan
if (!(Test-Path $RepoPath)) { throw "Repository not found: $RepoPath" }

Set-Location $RepoPath
Invoke-Git -GitArgs @("rev-parse", "--is-inside-work-tree")

Write-Host ([Environment]::NewLine + "=== STEP 2: Protect local changes ===") -ForegroundColor Cyan
Invoke-Git -GitArgs @("status", "--short")
$status = & git status --porcelain
if ($LASTEXITCODE -ne 0) { throw "Unable to inspect Git working tree." }
if ($status) {
    throw "Uncommitted or untracked changes detected. Commit or safely back them up before continuing. Nothing was changed."
}

Write-Host ([Environment]::NewLine + "=== STEP 3: Fetch latest remote branch ===") -ForegroundColor Cyan
Invoke-Git -GitArgs @("fetch", "origin", $Branch)

Write-Host ([Environment]::NewLine + "=== STEP 4: Switch to isolated feature branch ===") -ForegroundColor Cyan
$localBranch = & git branch --list $Branch
if ($LASTEXITCODE -ne 0) { throw "Unable to inspect local branches." }

if ($localBranch) {
    Invoke-Git -GitArgs @("switch", $Branch)
} else {
    Invoke-Git -GitArgs @("switch", "--track", "-c", $Branch, "origin/$Branch")
}

$activeBranch = (& git branch --show-current).Trim()
if ($LASTEXITCODE -ne 0 -or $activeBranch -ne $Branch) {
    throw "Expected branch '$Branch' but active branch is '$activeBranch'."
}

Write-Host ([Environment]::NewLine + "=== STEP 5: Fast-forward pull ===") -ForegroundColor Cyan
Invoke-Git -GitArgs @("pull", "--ff-only", "origin", $Branch)

Write-Host ([Environment]::NewLine + "=== STEP 6: Verify branch and commit ===") -ForegroundColor Cyan
Invoke-Git -GitArgs @("branch", "--show-current")
Invoke-Git -GitArgs @("log", "-1", "--oneline")

Write-Host ([Environment]::NewLine + "=== STEP 7: Verify .NET SDK and TIA Portal V21 API ===") -ForegroundColor Cyan
dotnet --version
if ($LASTEXITCODE -ne 0) { throw ".NET SDK is unavailable." }
if (!(Test-Path $TiaPortalV21Dir)) {
    throw "TIA Portal V21 Openness API directory not found: $TiaPortalV21Dir"
}
if (!(Test-Path $SolutionPath)) { throw "Solution file not found: $SolutionPath" }

Write-Host ([Environment]::NewLine + "=== STEP 8: Restore NuGet packages ===") -ForegroundColor Cyan
dotnet restore $SolutionPath
if ($LASTEXITCODE -ne 0) { throw "NuGet restore failed." }

Write-Host ([Environment]::NewLine + "=== STEP 9: Build Release ===") -ForegroundColor Cyan
dotnet build $SolutionPath -m:1 -c Release --no-restore /p:UseTiaPortalReferenceStubs=false "/p:TiaPortalV21Dir=$TiaPortalV21Dir"
if ($LASTEXITCODE -ne 0) { throw "BUILD FAILED. Review compiler errors above." }

Write-Host ([Environment]::NewLine + "=== BUILD SUCCESSFUL ===") -ForegroundColor Green
Write-Host "Branch: $Branch"
Write-Host "Solution: $SolutionPath"
Write-Host "Configuration: Release"
Write-Host "This script only fetches, switches, pulls, restores, and builds."
Write-Host "It does not change SingleBit color-allocation source code."
