param(
    [string]$PublicApiDirectory = "C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48",
    [Nullable[int]]$ProcessId,
    [string]$OutputPath = (Join-Path $env:TEMP "TiaPortalMcpDiagnostics\live-sivarc-screen-rules.json")
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $PublicApiDirectory -PathType Container)) {
    throw "TIA Portal PublicAPI directory was not found: $PublicApiDirectory"
}

# READ-ONLY PROBE:
# - Attaches to an already-running TIA Portal process.
# - Reads the open project list and SiVArc ScreenRules.
# - Does not create, update, delete, generate, compile, or save anything.
# - Never calls Sivarc.Generate() or any engineering-object setter.

$assemblyNames = @(
    "Siemens.Engineering.Base",
    "Siemens.Engineering.Sivarc"
)

foreach ($assemblyName in $assemblyNames) {
    $assemblyPath = Join-Path $PublicApiDirectory ($assemblyName + ".dll")
    if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
        throw "Required assembly not found: $assemblyPath"
    }
    [void][Reflection.Assembly]::LoadFrom($assemblyPath)
}

# Resolve Siemens dependencies from the installed Portal folders without
# loading unrelated assemblies unless the CLR requests them.
$portalRoot = Split-Path (Split-Path $PublicApiDirectory -Parent) -Parent
$searchDirectories = @(
    $PublicApiDirectory,
    (Join-Path $portalRoot "Bin"),
    (Join-Path $portalRoot "Bin\PublicAPI"),
    (Join-Path $portalRoot "PublicAPI"),
    (Join-Path $portalRoot "PublicAPI\V21")
) | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -Unique

$script:resolvedAssemblyPaths = @{}
foreach ($directory in $searchDirectories) {
    Get-ChildItem -LiteralPath $directory -Filter "*.dll" -File -ErrorAction SilentlyContinue |
        ForEach-Object {
            if (-not $script:resolvedAssemblyPaths.ContainsKey($_.Name)) {
                $script:resolvedAssemblyPaths[$_.Name] = $_.FullName
            }
        }
}

$script:resolver = [ResolveEventHandler]{
    param($sender, $eventArgs)
    $requestedName = [Reflection.AssemblyName]::new($eventArgs.Name)
    $fileName = $requestedName.Name + ".dll"
    if ($script:resolvedAssemblyPaths.ContainsKey($fileName)) {
        try { return [Reflection.Assembly]::LoadFrom($script:resolvedAssemblyPaths[$fileName]) }
        catch { return $null }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($script:resolver)

function Get-SafePropertyValue {
    param(
        [Parameter(Mandatory)]$InputObject,
        [Parameter(Mandatory)][string]$PropertyName
    )
    try {
        $property = $InputObject.GetType().GetProperty(
            $PropertyName,
            [Reflection.BindingFlags]"Public,Instance"
        )
        if ($null -eq $property -or -not $property.CanRead) {
            return [pscustomobject]@{ Available = $false; Value = $null; Error = $null }
        }
        $value = $property.GetValue($InputObject, $null)
        return [pscustomobject]@{ Available = $true; Value = $value; Error = $null }
    }
    catch {
        return [pscustomobject]@{ Available = $true; Value = $null; Error = $_.Exception.Message }
    }
}

function Get-ObjectSummary {
    param($Object, [int]$Depth = 0)
    if ($null -eq $Object) { return $null }

    $type = $Object.GetType()
    $summary = [ordered]@{
        TypeName = $type.FullName
        Assembly = $type.Assembly.GetName().Name
        Name = $null
        Properties = @()
    }

    if ($Depth -gt 1) { return [pscustomobject]$summary }

    foreach ($property in ($type.GetProperties([Reflection.BindingFlags]"Public,Instance") |
            Sort-Object Name)) {
        if (-not $property.CanRead -or $property.GetIndexParameters().Count -gt 0) { continue }
        try {
            $value = $property.GetValue($Object, $null)
            if ($property.Name -eq "Name") { $summary.Name = [string]$value }
            $valueText = $null
            if ($null -ne $value) {
                if ($value -is [string] -or $value.GetType().IsPrimitive -or $value.GetType().IsEnum) {
                    $valueText = [string]$value
                }
                else {
                    $valueText = "<$($value.GetType().FullName)>"
                }
            }
            $summary.Properties += [pscustomobject]@{
                Name = $property.Name
                PropertyType = $property.PropertyType.FullName
                Value = $valueText
            }
        }
        catch {
            $summary.Properties += [pscustomobject]@{
                Name = $property.Name
                PropertyType = $property.PropertyType.FullName
                Value = $null
                ReadError = $_.Exception.Message
            }
        }
    }
    return [pscustomobject]$summary
}

$portalType = [type]::GetType(
    "Siemens.Engineering.TiaPortal, Siemens.Engineering.Base",
    $true
)
$getProcesses = $portalType.GetMethod(
    "GetProcesses",
    [Reflection.BindingFlags]"Public,Static",
    $null,
    [Type[]]@(),
    $null
)
if ($null -eq $getProcesses) {
    throw "Could not find the public static TiaPortal.GetProcesses() API."
}

$processes = @($getProcesses.Invoke($null, @()))
if ($PSBoundParameters.ContainsKey("ProcessId")) {
    $processes = @($processes | Where-Object { $_.Id -eq $ProcessId.Value })
}
if ($processes.Count -eq 0) {
    throw "No matching running TIA Portal process was found. Open TIA Portal and the target project, then run this probe again."
}
if ($processes.Count -gt 1) {
    $processList = $processes | ForEach-Object { "PID=$($_.Id) ProjectCount=$($_.Projects.Count)" }
    throw ("More than one TIA Portal process is running. Re-run with -ProcessId. " + ($processList -join "; "))
}

$process = $processes[0]
$portal = $null
try {
    $portal = $process.Attach()
    $projects = @($portal.Projects)
    $projectReports = @()

    $sivarcType = [type]::GetType(
        "Siemens.Engineering.SiVArc.Sivarc, Siemens.Engineering.Sivarc",
        $true
    )
    $getServiceMethods = @($projects | ForEach-Object {
        $_.GetType().GetMethods([Reflection.BindingFlags]"Public,Instance") |
            Where-Object {
                $_.Name -eq "GetService" -and $_.IsGenericMethodDefinition -and
                $_.GetGenericArguments().Count -eq 1 -and $_.GetParameters().Count -eq 0
            }
    } | Select-Object -First 1)

    foreach ($project in $projects) {
        $projectReport = [ordered]@{
            ProjectName = $project.Name
            ProjectType = $project.GetType().FullName
            SivarcServiceAvailable = $false
            SivarcServiceError = $null
            ScreenRules = @()
        }

        try {
            $getService = $project.GetType().GetMethods([Reflection.BindingFlags]"Public,Instance") |
                Where-Object {
                    $_.Name -eq "GetService" -and $_.IsGenericMethodDefinition -and
                    $_.GetGenericArguments().Count -eq 1 -and $_.GetParameters().Count -eq 0
                } | Select-Object -First 1

            if ($null -eq $getService) {
                throw "Project.GetService<T>() was not found on $($project.GetType().FullName)."
            }

            $closedGetService = $getService.MakeGenericMethod(@($sivarcType))
            $sivarc = $closedGetService.Invoke($project, @())
            if ($null -eq $sivarc) {
                throw "Project.GetService<Siemens.Engineering.SiVArc.Sivarc>() returned null."
            }

            $projectReport.SivarcServiceAvailable = $true
            $screenRulesProperty = $sivarc.GetType().GetProperty(
                "ScreenRules",
                [Reflection.BindingFlags]"Public,Instance"
            )
            if ($null -eq $screenRulesProperty -or -not $screenRulesProperty.CanRead) {
                throw "SiVArc service does not expose a readable ScreenRules property."
            }

            $screenRules = $screenRulesProperty.GetValue($sivarc, $null)
            foreach ($rule in $screenRules) {
                $ruleType = $rule.GetType()
                $ruleReport = [ordered]@{
                    RuleType = $ruleType.FullName
                    Name = $null
                    Properties = @()
                    LibraryScreen = $null
                    ProgramBlock = $null
                    Groups = @()
                }

                foreach ($propertyName in @(
                    "Name", "Enabled", "Condition", "LayoutField", "LoopCount",
                    "ProgramBlock", "LibraryScreen", "Groups"
                )) {
                    $read = Get-SafePropertyValue -InputObject $rule -PropertyName $propertyName
                    if ($read.Error) {
                        $ruleReport.Properties += [pscustomobject]@{
                            Name = $propertyName; ReadError = $read.Error
                        }
                        continue
                    }
                    if (-not $read.Available) { continue }

                    $value = $read.Value
                    if ($propertyName -eq "Name") {
                        $ruleReport.Name = [string]$value
                    }
                    elseif ($propertyName -eq "LibraryScreen" -or $propertyName -eq "ProgramBlock") {
                        $ruleReport[$propertyName] = Get-ObjectSummary -Object $value
                    }
                    elseif ($propertyName -eq "Groups" -and $null -ne $value) {
                        $groupSummaries = @()
                        foreach ($group in $value) {
                            $groupSummaries += Get-ObjectSummary -Object $group
                        }
                        $ruleReport.Groups = $groupSummaries
                    }
                    else {
                        $displayValue = if ($null -eq $value) { $null } else { [string]$value }
                        $ruleReport.Properties += [pscustomobject]@{
                            Name = $propertyName
                            Value = $displayValue
                        }
                    }
                }
                $projectReport.ScreenRules += [pscustomobject]$ruleReport
            }
        }
        catch {
            $projectReport.SivarcServiceError = $_.Exception.ToString()
        }

        $projectReports += [pscustomobject]$projectReport
    }

    $result = [pscustomobject]@{
        Scope = "Read-only inspection of SiVArc ScreenRules in already-open TIA Portal projects"
        ReadOnlyGuarantees = @(
            "No ScreenRule.Create or ScreenRule.CreateFrom calls",
            "No rule or object setters",
            "No Sivarc.Generate() call",
            "No project save, compile, or download"
        )
        TiaPortalProcessId = $process.Id
        ProjectCount = $projects.Count
        Projects = $projectReports
        Interpretation = "This report shows whether the installed SiVArc service exposes existing screen rules and what their LibraryScreen and ProgramBlock references point to. It does not prove that an existing runtime screen object can be modified by SiVArc."
    }

    $outputDirectory = Split-Path -Parent $OutputPath
    if (-not (Test-Path -LiteralPath $outputDirectory)) {
        New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
    }
    $result | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath $OutputPath -Encoding UTF8

    Write-Host "Read-only SiVArc screen-rule inspection completed."
    Write-Host "TIA Portal PID: $($process.Id)"
    Write-Host "Open projects: $($projects.Count)"
    Write-Host "Report: $OutputPath"
}
finally {
    if ($null -ne $portal) {
        # Detach only; never close TIA Portal or the user's project.
        $portal.Dispose()
    }
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($script:resolver)
}
