# Starts the shop (3 services, the BFF, N gateways), runs one scenario, stops everything it started.
#   .\run.ps1                                    stay up until Ctrl+C, gateways on http://localhost:5160, 5161, 5162
#   .\run.ps1 -Scenario limit -Store Memory      limit | noisy | partial | cost | capacity
#   .\run.ps1 -Scenario limit -PauseRedis        freezes the Redis of this lab while the scenario runs
#   .\run.ps1 -Scenario noisy -WindowMs 200      same limit per second, handed out in smaller portions
# Store Redis needs: docker compose up -d --wait
param(
    [ValidateSet('manual', 'limit', 'noisy', 'partial', 'cost', 'capacity')] [string] $Scenario = 'manual',
    [ValidateSet('Redis', 'Memory', 'Off')] [string] $Store = 'Redis',
    [ValidateRange(1, 3)] [int] $Replicas = 3,
    [ValidateSet(1000, 500, 200, 100)] [int] $WindowMs = 1000,
    [switch] $PauseRedis
)
$ErrorActionPreference = 'Stop'
foreach ($project in 'ShopFlow.Services', 'ShopFlow.Web.Bff', 'ShopFlow.Gateway', 'ShopFlow.LoadTest') {
    dotnet build (Join-Path $PSScriptRoot "src\$project") -c Release -v q --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "build of $project failed" }
}
$busy = Get-NetTCPConnection -LocalPort (5160..5166) -State Listen -ErrorAction SilentlyContinue
if ($busy) { throw "ports in use: $(($busy.LocalPort | Sort-Object -Unique) -join ', ')" }

$dll = Join-Path $PSScriptRoot 'src\{0}\bin\Release\net10.0\{0}.dll'
$logs = Join-Path $PSScriptRoot 'out'
New-Item -ItemType Directory -Force $logs | Out-Null
$started = @()
function Start-App([string] $project, [int] $port, [string] $name, [string] $arguments) {
    Start-Process dotnet "`"$($dll -f $project)`" --urls http://localhost:$port $arguments" -PassThru -WindowStyle Hidden -RedirectStandardOutput "$logs\$name.log"
}
try {
    $started += Start-App 'ShopFlow.Services' 5164 'ordering' '--service ordering'
    $started += Start-App 'ShopFlow.Services' 5165 'catalog' '--service catalog'
    $started += Start-App 'ShopFlow.Services' 5166 'shipping' '--service shipping'
    $started += Start-App 'ShopFlow.Web.Bff' 5163 'web-bff' '--Services:Ordering http://localhost:5164 --Services:Catalog http://localhost:5165 --Services:Shipping http://localhost:5166'
    $ports = 5160..(5159 + $Replicas)
    $limits = "--RateLimiting:Store $Store --RateLimiting:Replicas $Replicas --RateLimiting:WindowMs $WindowMs"
    $limits += " --Clients:demo-key-acme:PermitLimit $(100 * $WindowMs / 1000) --Clients:demo-key-storefront:PermitLimit $WindowMs"
    foreach ($port in $ports) { $started += Start-App 'ShopFlow.Gateway' $port "gateway-$port" $limits }
    foreach ($port in @(5163..5166) + $ports) {
        for ($try = 1; ; $try++) {
            try { Invoke-RestMethod "http://localhost:$port/health" -TimeoutSec 2 | Out-Null; break }
            catch { if ($try -ge 40) { throw "nothing answers on port $port, see $logs" }; Start-Sleep -Milliseconds 250 }
        }
    }

    $gateways = ($ports | ForEach-Object { "http://localhost:$_" }) -join ','
    Write-Host "store $Store, gateways $gateways"
    if ($Scenario -eq 'manual') { Write-Host "Logs in $logs. Ctrl+C stops everything."; while ($true) { Start-Sleep -Seconds 1 } }
    if ($PauseRedis) { docker pause sf06-redis | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'could not pause sf06-redis' } }
    try { dotnet ($dll -f 'ShopFlow.LoadTest') $Scenario $gateways }
    finally { if ($PauseRedis) { docker unpause sf06-redis | Out-Null } }
}
finally { foreach ($process in $started) { if (-not $process.HasExited) { Stop-Process -Id $process.Id } } }
