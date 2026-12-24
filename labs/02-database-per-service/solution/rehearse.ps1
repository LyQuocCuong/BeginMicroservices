# Starts the shop, runs the whole migration under order load, stops the shop. Needs: docker compose up -d --wait
#   .\rehearse.ps1
#   .\rehearse.ps1 -Break read-early
param([ValidateSet('', 'read-early')] [string] $Break = '', [int] $Port = 5120)
$ErrorActionPreference = 'Stop'
foreach ($project in 'ShopFlow.Api', 'ShopFlow.Migrator') {
    dotnet build (Join-Path $PSScriptRoot "src\$project") -c Release -v q --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "build of $project failed" }
}
if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) { throw "port $Port is in use" }
$dll = Join-Path $PSScriptRoot 'src\{0}\bin\Release\net10.0\{0}.dll'
$api = Start-Process dotnet "`"$($dll -f 'ShopFlow.Api')`" --urls http://localhost:$Port" -PassThru -WindowStyle Hidden
try {
    Start-Sleep -Seconds 2
    $arguments = @('rehearse', '--url', "http://localhost:$Port")
    if ($Break) { $arguments += @('--break', $Break) }
    dotnet ($dll -f 'ShopFlow.Migrator') @arguments
    exit $LASTEXITCODE
}
finally { if (-not $api.HasExited) { Stop-Process -Id $api.Id } }
