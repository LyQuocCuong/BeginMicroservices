# Break & Fix with real concurrency: starts the API in one mode after the other, taps twice, stops it. About two minutes.
# Needs: docker compose up -d --wait
#   .\measure.ps1
#   .\measure.ps1 -Only crash          tap | latency | crash | pages
param([ValidateSet('', 'tap', 'latency', 'crash', 'pages')] [string] $Only = '', [int] $Port = 5140)
$ErrorActionPreference = 'Stop'
foreach ($project in 'ShopFlow.Ordering.Api', 'ShopFlow.DoubleTap') {
    dotnet build (Join-Path $PSScriptRoot "src\$project") -c Release -v q --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "build of $project failed" }
}
if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) { throw "port $Port is in use" }
$dll = Join-Path $PSScriptRoot 'src\{0}\bin\Release\net10.0\{0}.dll'
$url = "http://localhost:$Port"

function Invoke-WithApi([string[]] $Settings, [scriptblock] $Work) {
    $log = Join-Path $env:TEMP 'sf04-api.log'
    $project = Join-Path $PSScriptRoot 'src\ShopFlow.Ordering.Api'
    $arguments = @("`"$($dll -f 'ShopFlow.Ordering.Api')`"", '--urls', $url, '--Logging:LogLevel:Default=Warning') + $Settings
    $api = Start-Process dotnet $arguments -WorkingDirectory $project -PassThru -WindowStyle Hidden -RedirectStandardOutput $log
    try {
        $up = $false
        for ($i = 0; $i -lt 60 -and -not $up; $i++) {
            if ($api.HasExited) { throw "the API stopped, see $log" }
            try { $up = (Invoke-WebRequest "$url/health" -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { Start-Sleep -Milliseconds 250 }
        }
        if (-not $up) { throw "the API did not start, see $log" }
        & $Work
    }
    finally { if (-not $api.HasExited) { Stop-Process -Id $api.Id; $api.WaitForExit() } }
}
function Invoke-Tool { dotnet ($dll -f 'ShopFlow.DoubleTap') @args --url $url; if ($LASTEXITCODE -ne 0) { throw 'the tool failed' } }

$modes = 'CheckThenWrite', 'OneTransaction'
if ($Only -in '', 'tap') {
    foreach ($mode in $modes) {
        foreach ($work in 0, 50) {
            Write-Host "`n$mode, handler does $work ms of other work" -ForegroundColor Cyan
            Invoke-WithApi "--Idempotency:Mode=$mode", "--Faults:WorkMs=$work" { Invoke-Tool tap }
        }
    }
}
if ($Only -in '', 'crash') {
    foreach ($mode in $modes) {
        Write-Host "`n${mode}: the API dies right after the INSERT of the order, the customer retries with the same key" -ForegroundColor Cyan
        $key = [guid]::NewGuid().ToString(); $customer = "crash-$key"
        Invoke-WithApi "--Idempotency:Mode=$mode", '--Faults:CrashAfterInsert=true' { Invoke-Tool crash --key $key --customer $customer }
        Invoke-WithApi "--Idempotency:Mode=$mode" { Invoke-Tool crash --key $key --customer $customer }
    }
}
if ($Only -in '', 'latency') {
    foreach ($mode in $modes) {
        Write-Host "`n${mode}: cost of the key" -ForegroundColor Cyan
        Invoke-WithApi "--Idempotency:Mode=$mode" { Invoke-Tool latency }
    }
}
if ($Only -in '', 'pages') {
    Write-Host "`nPages of 100 in a list of 200,000 orders" -ForegroundColor Cyan
    Invoke-WithApi "--Idempotency:Mode=OneTransaction" { Invoke-Tool pages }
}
