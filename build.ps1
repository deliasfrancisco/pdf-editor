<#
.SYNOPSIS
    Local build script for PDF Editor.
.EXAMPLE
    .\build.ps1                 # restore, build, test (Debug)
    .\build.ps1 -Run            # ...then start the app
    .\build.ps1 -Publish        # single-file Release build in .\artifacts\publish
    .\build.ps1 -SkipTests -Configuration Release
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$SkipTests,
    [switch]$Run,
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) { throw "$Name failed (exit code $LASTEXITCODE)" }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10'
}

Invoke-Step 'Restore' { dotnet restore PdfEditor.slnx }
Invoke-Step 'Build'   { dotnet build PdfEditor.slnx -c $Configuration --no-restore }

if (-not $SkipTests) {
    Invoke-Step 'Test' { dotnet test --solution PdfEditor.slnx -c $Configuration --no-build }
}

if ($Publish) {
    Invoke-Step 'Publish' {
        dotnet publish src/PdfEditor.App/PdfEditor.App.csproj -c Release -r win-x64 `
            --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
            -o artifacts/publish
    }
    Write-Host "Published to $(Join-Path $PSScriptRoot 'artifacts\publish')" -ForegroundColor Green
}

if ($Run) {
    Invoke-Step 'Run' { dotnet run --project src/PdfEditor.App/PdfEditor.App.csproj -c $Configuration --no-build }
}
