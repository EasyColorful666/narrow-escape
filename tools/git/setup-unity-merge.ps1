# Configures Unity SmartMerge (UnityYAMLMerge) as the git merge driver for this repo.
# Usage: powershell -ExecutionPolicy Bypass -File tools/git/setup-unity-merge.ps1 [-UnityMergeTool <path>]
param(
    [string]$UnityMergeTool = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Set-Location -LiteralPath $repoRoot

function Find-UnityMergeTool {
    param([string]$given)
    if ($given -and (Test-Path -LiteralPath $given)) { return (Resolve-Path -LiteralPath $given).Path }

    $hub = Join-Path $env:ProgramFiles "Unity\Hub\Editor"
    if (Test-Path -LiteralPath $hub) {
        $hit = @(Get-ChildItem -LiteralPath $hub -Directory -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName "Editor\Data\Tools\UnityYAMLMerge.exe" } |
            Where-Object { Test-Path -LiteralPath $_ } |
            Select-Object -First 1)
        if ($hit.Count -gt 0) { return [string]$hit[0] }
    }
    foreach ($root in @("D:\Program Files\Unity\Hub\Editor", "C:\Program Files\Unity\Editor", "C:\Program Files\Unity\Hub\Editor")) {
        if (Test-Path -LiteralPath $root) {
            $hit = @(Get-ChildItem -LiteralPath $root -Recurse -Filter UnityYAMLMerge.exe -ErrorAction SilentlyContinue | Select-Object -First 1)
            if ($hit.Count -gt 0) { return [string]$hit[0].FullName }
        }
    }
    return $null
}

$tool = Find-UnityMergeTool $UnityMergeTool
if (-not $tool) {
    Write-Host "[x] UnityYAMLMerge.exe not found. Pass -UnityMergeTool <full path to UnityYAMLMerge.exe>" -ForegroundColor Red
    exit 1
}

$exe = ([string]$tool) -replace "\\", "/"
# Windows PowerShell 5.1 strips bare embedded double quotes when passing args to native exes,
# so pass them backslash-escaped; git then stores the value with normal quotes.
$driver = '\"' + $exe + '\" merge -h -p --force %O %B %A %A'
$mergetoolCmd = '\"' + $exe + '\" merge -p \"$BASE\" \"$REMOTE\" \"$LOCAL\" \"$MERGED\"'

git config merge.unityyamlmerge.name "Unity SmartMerge"
git config merge.unityyamlmerge.driver $driver
git config merge.unityyamlmerge.recursive binary

git config merge.tool unityyamlmerge
git config "mergetool.unityyamlmerge.trustExitCode" false
git config "mergetool.unityyamlmerge.cmd" $mergetoolCmd

Write-Host "[ok] UnityYAMLMerge: $exe"
Write-Host "[ok] git merge driver 'unityyamlmerge' configured for this repository."
