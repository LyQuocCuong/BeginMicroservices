# Checks the machine for what the labs need. Read-only: changes nothing.
# Usage: powershell -ExecutionPolicy Bypass -File scripts/check-env.ps1
$ErrorActionPreference = 'Continue'
$missing = 0

function Write-Check([string]$Name, [bool]$Pass, [string]$Detail, [string]$From) {
    $mark = if ($Pass) { '[OK]  ' } else { '[MISS]' }
    $color = if ($Pass) { 'Green' } else { 'Yellow' }
    Write-Host ("{0} {1,-22} {2,-34} {3}" -f $mark, $Name, $Detail, $From) -ForegroundColor $color
    if (-not $Pass) { $script:missing++ }
}

$sdk = & dotnet --list-sdks 2>$null | Where-Object { $_ -match '^10\.' } | Select-Object -Last 1
Write-Check '.NET 10 SDK' ([bool]$sdk) $(if ($sdk) { $sdk.Split(' ')[0] } else { 'https://dot.net' }) 'all labs'

$docker = & docker info --format '{{.ServerVersion}} {{.MemTotal}}' 2>$null
if ($LASTEXITCODE -eq 0 -and $docker) {
    $parts = "$docker".Split(' ')
    $gb = [math]::Round([double]$parts[1] / 1GB, 1)
    Write-Check 'Docker engine' $true "$($parts[0]), $gb GB RAM" 'Lab 00 (load test), Lab 02+'
    Write-Check 'Docker RAM >= 12 GB' ($gb -ge 12) "$gb GB" 'Lab 09+'
}
else { Write-Check 'Docker engine' $false 'start Rancher/Docker Desktop' 'Lab 00 (load test), Lab 02+' }

foreach ($tool in @(
        @{ Name = 'git'; From = 'Lab 01' },
        @{ Name = 'kubectl'; From = 'Lab 25' }, @{ Name = 'helm'; From = 'Lab 26' }, @{ Name = 'kind'; From = 'Lab 25' })) {
    $found = Get-Command $tool.Name -ErrorAction SilentlyContinue
    Write-Check $tool.Name ([bool]$found) $(if ($found) { 'found' } else { 'install when you get there' }) $tool.From
}
$k6 = Get-Command k6 -ErrorAction SilentlyContinue
Write-Host ("[INFO] {0,-22} {1}" -f 'k6', $(if ($k6) { 'found' } else { 'not installed: the scripts use the Docker image instead' }))

Write-Host "`n$missing item(s) missing. Only the ones needed by your current lab matter."
