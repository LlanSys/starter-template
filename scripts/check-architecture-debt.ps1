<#
.SYNOPSIS
    Fails when docs/architecture/architecture-debt.json adds an entry compared with the pull request base.
.DESCRIPTION
    The register of known architecture violations may shrink and never grows. An entry is identified by rule, path,
    symbol and detail; the reason and owner may change. CI runs this on pull requests with the base commit.
.PARAMETER BaseRef
    The base commit or ref to compare with, for example origin/main or the pull request base SHA.
#>
param([Parameter(Mandatory)][string]$BaseRef)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$register = 'docs/architecture/architecture-debt.json'

function Get-Identity($entry) { "$($entry.rule)|$($entry.path)|$($entry.symbol)|$($entry.detail)" }

$baseTree = git ls-tree --name-only $BaseRef -- $register
if ($LASTEXITCODE -ne 0) { throw "Cannot inspect the base '$BaseRef'." }
if (-not $baseTree)
{
    Write-Host 'The base has no debt register: review every entry of this bootstrap pull request.'
    exit 0
}

$previousJson = git show "${BaseRef}:$register"
if ($LASTEXITCODE -ne 0) { throw 'Cannot read the base debt register.' }
$previous = @(($previousJson -join "`n") | ConvertFrom-Json)
$current = @(Get-Content $register -Raw | ConvertFrom-Json)

$known = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($entry in $previous) { [void]$known.Add((Get-Identity $entry)) }

$added = @($current | Where-Object { -not $known.Contains((Get-Identity $_)) })
if ($added.Count -gt 0)
{
    $added | Select-Object rule, path, symbol | Format-Table | Out-String | Write-Host
    throw 'The architecture debt register cannot grow. Fix the new violations; do not add them to the register.'
}

Write-Host "Architecture debt does not grow against $BaseRef ($($current.Count) entries, was $($previous.Count))."
