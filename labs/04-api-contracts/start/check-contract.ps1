# The CI step: does the code still keep the promise in contracts/ ? Exit code 1 when a change breaks existing clients.
#   .\check-contract.ps1
#   .\check-contract.ps1 -Publish      after a release: the current contract becomes the new promise (refused when it breaks)
param([switch] $Publish)
$ErrorActionPreference = 'Stop'
dotnet build (Join-Path $PSScriptRoot 'src\ShopFlow.Ordering.Api') -v q --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'build of ShopFlow.Ordering.Api failed' }

$contracts = @{ 'orders-v1.json' = 'orders.json'; 'orders-v2.json' = 'orders_v2.json' }
$broken = 0
foreach ($published in $contracts.Keys | Sort-Object) {
    Write-Host "`n=== $published" -ForegroundColor Cyan
    docker run --rm --network none -v "${PSScriptRoot}:/work:ro" -w /work/contracts tufin/oasdiff:v1.46.0 changelog $published "../out/$($contracts[$published])"
    if ($LASTEXITCODE -ne 0) { $broken++ }
}
if ($broken) { Write-Host "`nBREAKING: $broken contract(s). Add instead of change, or make a new version." -ForegroundColor Red; exit 1 }
if ($Publish) {
    foreach ($published in $contracts.Keys) { Copy-Item (Join-Path $PSScriptRoot "out\$($contracts[$published])") (Join-Path $PSScriptRoot "contracts\$published") }
    Write-Host "`nPublished. Commit contracts/." -ForegroundColor Green
}
else { Write-Host "`nOK: old clients keep working." -ForegroundColor Green }
exit 0
