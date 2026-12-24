# Starts the shop in one architecture, loads it with k6, prints memory per process, stops what it started.
#   .\load\run.ps1 -Architecture monolith
#   .\load\run.ps1 -Architecture services -Rate 1000
#   .\load\run.ps1 -Architecture services -Down Payment      (one service is not running)
param(
    [ValidateSet('monolith', 'services')] [string] $Architecture = 'monolith',
    [int] $Rate = 500,
    [string] $Duration = '20s',
    [ValidateSet('', 'Catalog', 'Inventory', 'Payment')] [string] $Down = ''
)
$ErrorActionPreference = 'Stop'
$lab = Split-Path $PSScriptRoot -Parent
$dll = Join-Path $lab 'src\ShopFlow.Host\bin\Release\net10.0\ShopFlow.Host.dll'
dotnet build (Join-Path $lab 'src\ShopFlow.Host') -c Release -v q --nologo
if ($LASTEXITCODE -ne 0) { exit 1 }

$roles = if ($Architecture -eq 'monolith') { @{ Monolith = 5100 } }
         else { [ordered]@{ Catalog = 5101; Inventory = 5102; Payment = 5103; Checkout = 5100 } }
$running = @()
try {
    foreach ($role in $roles.Keys) {
        if ($role -eq $Down) { Write-Host "$role is DOWN on purpose"; continue }
        $arguments = "`"$dll`" --Role $role --urls http://localhost:$($roles[$role])"
        $process = Start-Process dotnet $arguments -PassThru -WindowStyle Hidden
        $running += [pscustomobject]@{ Role = $role; Process = $process; Port = $roles[$role] }
    }
    foreach ($r in $running) {
        for ($i = 0; $i -lt 50; $i++) {
            try { Invoke-WebRequest "http://localhost:$($r.Port)/health" -UseBasicParsing -TimeoutSec 1 | Out-Null; break }
            catch { Start-Sleep -Milliseconds 200 }
        }
    }
    # Warm up the JIT so the numbers are about the architecture.
    $body = '{"sku":"PHONE","quantity":1}'
    # (Three calls are enough when a service is down: on Windows a refused connection takes about 2 s per address.)
    1..$(if ($Down) { 3 } else { 300 }) | ForEach-Object {
        try { Invoke-WebRequest 'http://localhost:5100/checkout' -Method Post -Body $body -ContentType 'application/json' -UseBasicParsing | Out-Null } catch { }
    }

    if (Get-Command k6 -ErrorAction SilentlyContinue) {
        $env:TARGET = 'http://localhost:5100'; $env:RATE = $Rate; $env:DURATION = $Duration
        k6 run --quiet (Join-Path $PSScriptRoot 'checkout.js')
    }
    else {
        Get-Content (Join-Path $PSScriptRoot 'checkout.js') -Raw |
            docker run --rm -i -e TARGET=http://host.docker.internal:5100 -e RATE=$Rate -e DURATION=$Duration grafana/k6:2.4.0 run --quiet -
    }

    Write-Host "`nMemory (working set):"
    $total = 0
    foreach ($r in $running) {
        $r.Process.Refresh(); $mb = [math]::Round($r.Process.WorkingSet64 / 1MB); $total += $mb
        Write-Host ("  {0,-10} {1,5} MB" -f $r.Role, $mb)
    }
    Write-Host ("  {0,-10} {1,5} MB" -f 'TOTAL', $total)
}
finally {
    foreach ($r in $running) { if (-not $r.Process.HasExited) { Stop-Process -Id $r.Process.Id } }
}
