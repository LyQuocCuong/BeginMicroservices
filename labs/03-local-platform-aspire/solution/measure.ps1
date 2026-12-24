# How long from "dotnet run" to the first order? Starts the AppHost, places one order, stops everything it started.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$appHost = Join-Path $PSScriptRoot 'src\ShopFlow.AppHost'
if (Get-NetTCPConnection -LocalPort 5133 -State Listen -ErrorAction SilentlyContinue) {
    throw 'Port 5133 is in use: an old service would answer, and the measurement would be a lie. Stop it first.'
}
dotnet build $appHost -v q --nologo
if ($LASTEXITCODE -ne 0) { exit 1 }

# The variables of launchSettings.json, without opening a browser.
$env:DOTNET_ENVIRONMENT = 'Development'; $env:ASPNETCORE_URLS = 'http://localhost:5135'
$env:ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL = 'http://localhost:5136'
$env:ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL = 'http://localhost:5137'
$env:ASPIRE_ALLOW_UNSECURED_TRANSPORT = 'true'

# Containers of Aspire carry this label. A killed AppHost (unlike Ctrl+C) may leave its container behind.
function Get-AspireContainer { @(docker ps -aq --filter 'label=com.microsoft.developer.usvc-dev.name') }
$before = Get-AspireContainer

$clock = [Diagnostics.Stopwatch]::StartNew()
$log = Join-Path ([IO.Path]::GetTempPath()) 'shopflow-apphost.log'
$process = Start-Process dotnet "run --no-build --no-launch-profile --project `"$appHost`"" -PassThru -WindowStyle Hidden -RedirectStandardOutput $log
try {
    $placed = $false
    while (-not $placed -and $clock.Elapsed.TotalSeconds -lt 180) {
        try {
            $reply = Invoke-WebRequest 'http://localhost:5133/orders' -Method Post -Body '{"sku":"CASE","quantity":1}' `
                -ContentType 'application/json' -UseBasicParsing -TimeoutSec 5
            $placed = $reply.StatusCode -eq 201
        }
        catch { Start-Sleep -Milliseconds 300 }
    }
    if ($placed) { 'First order placed after {0:N1} s' -f $clock.Elapsed.TotalSeconds } else { "No order within 180 s, see $log" }
}
finally {
    # dotnet run starts the AppHost as a child: stop both. Aspire then removes its container and the services.
    Get-CimInstance Win32_Process -Filter "ParentProcessId = $($process.Id)" | ForEach-Object { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }
    if (-not $process.HasExited) { Stop-Process -Id $process.Id }
    Start-Sleep -Seconds 5
    Get-AspireContainer | Where-Object { $_ -notin $before } | ForEach-Object { docker rm -f -v $_ | Out-Null }
}
