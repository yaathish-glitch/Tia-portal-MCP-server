param(
    [string]$PublicApiDirectory = "C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48",
    [string]$OutputPath = (Join-Path $env:TEMP "TiaPortalMcpDiagnostics\sivarc-api-inspection.json")
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $PublicApiDirectory -PathType Container)) {
    throw "TIA Portal PublicAPI directory was not found: $PublicApiDirectory"
}

$sivarcPath = Join-Path $PublicApiDirectory "Siemens.Engineering.Sivarc.dll"
if (-not (Test-Path -LiteralPath $sivarcPath -PathType Leaf)) {
    throw "SiVArc assembly was not found: $sivarcPath"
}

# Resolve Siemens dependencies from the same PublicAPI directory. The earlier
# reflection-only probe could not resolve Siemens.Engineering.Contract, which
# made its negative type results inconclusive. This probe uses normal runtime
# loading and records every resolution/load failure.
$script:AssemblyLoadLog = New-Object System.Collections.Generic.List[object]
$script:LoadedByPath = @{}

$resolveHandler = [ResolveEventHandler]{
    param($sender, $eventArgs)

    $simpleName = ([Reflection.AssemblyName]::new($eventArgs.Name)).Name
    $candidate = Join-Path $PublicApiDirectory ($simpleName + ".dll")
    if (Test-Path -LiteralPath $candidate -PathType Leaf) {
        try {
            if (-not $script:LoadedByPath.ContainsKey($candidate)) {
                $loaded = [Reflection.Assembly]::LoadFrom($candidate)
                $script:LoadedByPath[$candidate] = $loaded
                $script:AssemblyLoadLog.Add([pscustomobject]@{
                    Assembly = $simpleName
                    Path = $candidate
                    Status = "LoadedOnDemand"
                    Error = $null
                })
            }
            return $script:LoadedByPath[$candidate]
        }
        catch {
            $script:AssemblyLoadLog.Add([pscustomobject]@{
                Assembly = $simpleName
                Path = $candidate
                Status = "LoadFailed"
                Error = $_.Exception.ToString()
            })
        }
    }
    return $null
}

[AppDomain]::CurrentDomain.add_AssemblyResolve($resolveHandler)

try {
    $sivarc = [Reflection.Assembly]::LoadFrom($sivarcPath)
    $script:LoadedByPath[$sivarcPath] = $sivarc

    function Get-LoadableTypes([Reflection.Assembly]$Assembly) {
        try {
            return $Assembly.GetTypes()
        }
        catch [Reflection.ReflectionTypeLoadException] {
            foreach ($loaderException in $_.Exception.LoaderExceptions) {
                $script:AssemblyLoadLog.Add([pscustomobject]@{
                    Assembly = $Assembly.GetName().Name
                    Path = $Assembly.Location
                    Status = "TypeLoadFailure"
                    Error = $loaderException.ToString()
                })
            }
            return @($_.Exception.Types | Where-Object { $null -ne $_ })
        }
    }

    $types = @(Get-LoadableTypes $sivarc)
    $pattern = "(?i)(pluginprovider|plugin|event|handler|function|composition|systemfunction|tagvalue|expression|screen|template|generation|sivarc)"
    $publicTypes = foreach ($type in $types) {
        if (-not ($type.IsPublic -or $type.IsNestedPublic)) { continue }

        $flags = [Reflection.BindingFlags]"Public,Instance,Static,DeclaredOnly"
        $properties = @($type.GetProperties($flags) | ForEach-Object {
            [pscustomobject]@{
                Name = $_.Name
                PropertyType = $_.PropertyType.FullName
                CanRead = $_.CanRead
                CanWrite = $_.CanWrite
                DeclaringType = $_.DeclaringType.FullName
            }
        })
        $methods = @($type.GetMethods($flags) | Where-Object { -not $_.IsSpecialName } | ForEach-Object {
            [pscustomobject]@{
                Name = $_.Name
                ReturnType = $_.ReturnType.FullName
                Parameters = @($_.GetParameters() | ForEach-Object {
                    $_.ParameterType.FullName + " " + $_.Name
                })
                Signature = $_.ToString()
            }
        })
        $constructors = @($type.GetConstructors([Reflection.BindingFlags]"Public,Instance") |
            ForEach-Object { $_.ToString() })
        $enumValues = @()
        if ($type.IsEnum) { $enumValues = @([Enum]::GetNames($type)) }

        $memberText = ($properties | ForEach-Object { $_.Name + " " + $_.PropertyType }) -join " "
        $memberText += " " + (($methods | ForEach-Object { $_.Name + " " + $_.Signature }) -join " ")
        if (($type.FullName -match $pattern) -or ($memberText -match $pattern) -or
            (($enumValues -join " ") -match $pattern)) {
            [pscustomobject]@{
                TypeName = $type.FullName
                IsPublic = $type.IsPublic
                BaseType = if ($type.BaseType) { $type.BaseType.FullName } else { $null }
                Interfaces = @($type.GetInterfaces() | ForEach-Object { $_.FullName })
                Constructors = $constructors
                Properties = $properties
                Methods = $methods
                EnumValues = $enumValues
            }
        }
    }

    # Materialize collections before constructing the result. Windows PowerShell 5.1
    # can throw "Argument types do not match" when generic List<T> and pipeline
    # collections are implicitly converted inside a hashtable expression.
    $assemblyResolutionLog = $script:AssemblyLoadLog.ToArray()
    $publicTypeCount = @($types | Where-Object { $_.IsPublic -or $_.IsNestedPublic }).Count
    $relevantPublicTypeArray = @($publicTypes)
    $relevantPublicTypeCount = $relevantPublicTypeArray.Count

    $result = [pscustomobject]@{
        Scope = "Read-only runtime metadata inspection of Siemens.Engineering.Sivarc.dll and dependencies"
        PublicApiDirectory = $PublicApiDirectory
        SivarcAssembly = [pscustomobject]@{
            Name = $sivarc.GetName().Name
            AssemblyVersion = $sivarc.GetName().Version.ToString()
            FileVersion = (Get-Item -LiteralPath $sivarcPath).VersionInfo.FileVersion
            ProductVersion = (Get-Item -LiteralPath $sivarcPath).VersionInfo.ProductVersion
            Path = $sivarcPath
        }
        AssemblyResolutionLog = $assemblyResolutionLog
        PublicTypeCount = $publicTypeCount
        RelevantPublicTypes = $relevantPublicTypeArray
        RelevantPublicTypeCount = $relevantPublicTypeCount
        Safety = "No TIA Portal instance was attached. No project was opened, generated, or modified."
        Interpretation = "This report inventories available public SiVArc API metadata. It does not prove that a discovered API can safely target an existing non-generated screen object."
    }
}
finally {
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolveHandler)
}

$outputDirectory = Split-Path -Parent $OutputPath
if (-not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}
$result | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath $OutputPath -Encoding UTF8

Write-Host "SiVArc API inspection completed."
Write-Host "Assembly: $($result.SivarcAssembly.Name) $($result.SivarcAssembly.AssemblyVersion)"
Write-Host "File version: $($result.SivarcAssembly.FileVersion)"
Write-Host "Public types: $($result.PublicTypeCount)"
Write-Host "Relevant public types: $($result.RelevantPublicTypeCount)"
Write-Host "Resolution/type-load log entries: $($result.AssemblyResolutionLog.Count)"
Write-Host "Report: $OutputPath"
Write-Host "No TIA project was opened or modified."
