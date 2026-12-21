param(
    [string]$PublicApiDirectory = "C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48",
    [string]$OutputPath = (Join-Path $env:TEMP "TiaPortalMcpDiagnostics\openness-button-event-api.json")
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $PublicApiDirectory -PathType Container)) {
    throw "TIA Portal PublicAPI directory was not found: $PublicApiDirectory"
}

# This probe deliberately loads only TIA Openness / WinCC assemblies.
# Siemens.Engineering.Sivarc.dll is explicitly excluded so the result answers
# whether Openness itself exposes native function-list composition APIs.
$assemblyFiles = Get-ChildItem -LiteralPath $PublicApiDirectory -Filter "Siemens.Engineering*.dll" -File |
    Where-Object {
        $_.Name -match "(?i)(WinCC|HmiUnified)" -and
        $_.Name -notmatch "(?i)Sivarc"
    } |
    Sort-Object Name

$assemblies = @()
$assemblyErrors = @()

foreach ($file in $assemblyFiles) {
    try {
        $assembly = [Reflection.Assembly]::LoadFrom($file.FullName)
        $assemblies += $assembly
    }
    catch {
        $assemblyErrors += [pscustomobject]@{
            Assembly = $file.Name
            Error = $_.Exception.ToString()
        }
    }
}

function Get-LoadableTypes([Reflection.Assembly]$Assembly) {
    try {
        return $Assembly.GetTypes()
    }
    catch [Reflection.ReflectionTypeLoadException] {
        return @($_.Exception.Types | Where-Object { $null -ne $_ })
    }
}

$allTypes = @()
foreach ($assembly in $assemblies) {
    $allTypes += Get-LoadableTypes $assembly
}

$keywordPattern = "(?i)(event|handler|function|composition|action|systemfunction|tagvalue|press)"
$relevantTypes = foreach ($type in $allTypes) {
    if (-not ($type.IsPublic -or $type.IsNestedPublic)) { continue }

    $properties = @($type.GetProperties([Reflection.BindingFlags]"Public,Instance,Static,DeclaredOnly") |
        ForEach-Object {
            [pscustomobject]@{
                Name = $_.Name
                PropertyType = $_.PropertyType.FullName
                CanRead = $_.CanRead
                CanWrite = $_.CanWrite
                DeclaringType = $_.DeclaringType.FullName
            }
        })

    $methods = @($type.GetMethods([Reflection.BindingFlags]"Public,Instance,Static,DeclaredOnly") |
        Where-Object { -not $_.IsSpecialName } |
        ForEach-Object {
            [pscustomobject]@{
                Name = $_.Name
                Signature = $_.ToString()
                DeclaringType = $_.DeclaringType.FullName
            }
        })

    $enumValues = @()
    if ($type.IsEnum) {
        $enumValues = @([Enum]::GetNames($type))
    }

    $memberText = ($properties.Name -join " ") + " " +
        (($methods | ForEach-Object { $_.Name + " " + $_.Signature }) -join " ")
    if (($type.Name -match $keywordPattern) -or
        ($type.FullName -match $keywordPattern) -or
        ($memberText -match $keywordPattern) -or
        (($enumValues -join " ") -match $keywordPattern)) {
        [pscustomobject]@{
            TypeName = $type.FullName
            Assembly = $type.Assembly.GetName().Name
            BaseType = if ($type.BaseType) { $type.BaseType.FullName } else { $null }
            Interfaces = @($type.GetInterfaces() | ForEach-Object { $_.FullName })
            Constructors = @($type.GetConstructors([Reflection.BindingFlags]"Public,Instance") |
                ForEach-Object { $_.ToString() })
            Properties = $properties
            Methods = $methods
            EnumValues = $enumValues
        }
    }
}

$buttonTypes = @($allTypes | Where-Object { $_.Name -eq "HmiButton" })
$buttonDetails = foreach ($buttonType in $buttonTypes) {
    [pscustomobject]@{
        TypeName = $buttonType.FullName
        Assembly = $buttonType.Assembly.GetName().Name
        Properties = @($buttonType.GetProperties([Reflection.BindingFlags]"Public,Instance") |
            Where-Object { $_.Name -match "(?i)(event|function|action)" } |
            ForEach-Object {
                [pscustomobject]@{
                    Name = $_.Name
                    PropertyType = $_.PropertyType.FullName
                    CanRead = $_.CanRead
                    CanWrite = $_.CanWrite
                }
            })
        Methods = @($buttonType.GetMethods([Reflection.BindingFlags]"Public,Instance") |
            Where-Object { $_.Name -match "(?i)(event|function|action|service)" } |
            ForEach-Object { $_.ToString() })
    }
}

$result = [pscustomobject]@{
    Scope = "TIA Openness WinCC / HmiUnified assemblies only; SiVArc excluded"
    PublicApiDirectory = $PublicApiDirectory
    AssembliesScanned = @($assemblies | ForEach-Object {
        $_.GetName().Name + " | " + $_.GetName().Version
    })
    AssemblyLoadErrors = $assemblyErrors
    HmiButtonTypes = @($buttonDetails)
    RelevantPublicTypes = @($relevantTypes)
    RelevantPublicTypeCount = @($relevantTypes).Count
    Interpretation = "Metadata inventory only. No TIA project object was opened or modified. Presence of event handlers alone does not prove native function-list assignment is supported."
}

$outputDirectory = Split-Path -Parent $OutputPath
if (-not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}
$result | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $OutputPath -Encoding UTF8

Write-Host "Openness-only button event API inspection completed."
Write-Host "Assemblies scanned: $($assemblies.Count)"
Write-Host "Relevant public types: $(@($relevantTypes).Count)"
Write-Host "Report: $OutputPath"
Write-Host "SiVArc was excluded from this inspection."
