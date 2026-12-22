# Inspect the installed TIA Portal V21 Unified Openness API for the native Text screen item.
# Read-only diagnostic: this script does not connect to TIA Portal or modify any project.

$ErrorActionPreference = "Stop"

$apiDir = "C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
if (-not (Test-Path -LiteralPath $apiDir -PathType Container)) {
    throw "TIA Portal V21 PublicAPI directory not found: $apiDir"
}

$reportPath = Join-Path $PSScriptRoot "tia-v21-text-api-report.txt"
$lines = [System.Collections.Generic.List[string]]::new()

function Add-Line([string]$Value) {
    $lines.Add($Value)
    Write-Host $Value
}

Add-Line "TIA Portal V21 Unified Text API diagnostic"
Add-Line "API directory: $apiDir"
Add-Line "Generated: $(Get-Date -Format o)"
Add-Line ""

$assemblies = [System.Collections.Generic.List[System.Reflection.Assembly]]::new()
Get-ChildItem -LiteralPath $apiDir -Filter "Siemens.Engineering*.dll" -File |
    Sort-Object Name |
    ForEach-Object {
        try {
            $assembly = [System.Reflection.Assembly]::LoadFrom($_.FullName)
            if (-not ($assemblies | Where-Object { $_.FullName -eq $assembly.FullName })) {
                $assemblies.Add($assembly)
            }
        }
        catch {
            Add-Line "LOAD-FAILED: $($_.Name): $($_.Exception.Message)"
        }
    }

$allTypes = [System.Collections.Generic.List[Type]]::new()
foreach ($assembly in $assemblies) {
    try {
        foreach ($type in $assembly.GetTypes()) {
            if ($null -ne $type) { $allTypes.Add($type) }
        }
    }
    catch [System.Reflection.ReflectionTypeLoadException] {
        foreach ($type in $_.Exception.Types) {
            if ($null -ne $type) { $allTypes.Add($type) }
        }
        Add-Line "PARTIAL-TYPES: $($assembly.GetName().Name)"
    }
    catch {
        Add-Line "TYPE-SCAN-FAILED: $($assembly.GetName().Name): $($_.Exception.Message)"
    }
}

Add-Line ""
Add-Line "=== Candidate screen item types ==="
$candidates = $allTypes | Where-Object {
    $_.Name -match "Hmi(Text|ScreenItemBase)" -or
    $_.FullName -match "HmiUnified.*Text"
} | Sort-Object FullName -Unique

foreach ($type in $candidates) {
    Add-Line ""
    Add-Line "TYPE: $($type.FullName)"
    Add-Line "ASSEMBLY: $($type.Assembly.GetName().Name)"
    Add-Line "BASE: $($type.BaseType.FullName)"
    Add-Line "ABSTRACT: $($type.IsAbstract)"
    Add-Line "PUBLIC: $($type.IsPublic)"
    Add-Line "INTERFACES: $((@($type.GetInterfaces() | ForEach-Object FullName) -join ', '))"

    $props = $type.GetProperties([System.Reflection.BindingFlags] "Public,Instance,DeclaredOnly") |
        Sort-Object Name
    foreach ($property in $props) {
        $getter = if ($property.GetMethod) { "R" } else { "" }
        $setter = if ($property.SetMethod) { "W" } else { "" }
        Add-Line "  PROPERTY: $($property.Name) : $($property.PropertyType.FullName) [$getter$setter]"
    }

    foreach ($method in ($type.GetMethods([System.Reflection.BindingFlags] "Public,Instance,DeclaredOnly") | Sort-Object Name)) {
        if ($method.Name -match "Create|Font|Text") {
            $parameters = ($method.GetParameters() | ForEach-Object { "$($_.ParameterType.FullName) $($_.Name)" }) -join ", "
            Add-Line "  METHOD: $($method.ReturnType.FullName) $($method.Name)($parameters)"
        }
    }
}

Add-Line ""
Add-Line "=== Screen item composition Create methods ==="
$compositionTypes = $allTypes | Where-Object { $_.Name -eq "HmiScreenItemBaseComposition" }
foreach ($compositionType in $compositionTypes) {
    Add-Line "COMPOSITION: $($compositionType.FullName)"
    foreach ($method in ($compositionType.GetMethods([System.Reflection.BindingFlags] "Public,Instance") | Where-Object Name -eq "Create")) {
        $generic = if ($method.IsGenericMethodDefinition) { "GENERIC" } else { "NON-GENERIC" }
        $parameters = ($method.GetParameters() | ForEach-Object { "$($_.ParameterType.FullName) $($_.Name)" }) -join ", "
        Add-Line "  $generic $($method.ReturnType.FullName) Create($parameters)"
        if ($method.IsGenericMethodDefinition) {
            Add-Line "  GENERIC PARAMETERS: $((@($method.GetGenericArguments() | ForEach-Object Name)) -join ', ')"
        }
    }
}

Add-Line ""
Add-Line "=== Exact-name summary ==="
foreach ($name in @("HmiText", "HmiTextBox", "HmiScreenItemBase", "HmiScreenItemBaseComposition")) {
    $matches = @($allTypes | Where-Object Name -eq $name | ForEach-Object FullName | Sort-Object -Unique)
    Add-Line "$name : $($matches -join '; ')"
}

$lines | Set-Content -LiteralPath $reportPath -Encoding UTF8
Write-Host ""
Write-Host "Report saved to: $reportPath" -ForegroundColor Green
Write-Host "This diagnostic is read-only; no TIA project was opened or modified."
