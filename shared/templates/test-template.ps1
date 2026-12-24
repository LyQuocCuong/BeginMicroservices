# Generates a service from the template inside system/, builds it, removes it again.
# Uses a private template hive: your own list of installed templates is not touched.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$hive = Join-Path ([IO.Path]::GetTempPath()) "shopflow-hive-$PID"
$name = 'ShopFlow.TemplateCheck'
$target = Join-Path $root "system\src\Services\$name"
if (Test-Path $target) { throw "$target already exists" }
try {
    dotnet new install (Join-Path $PSScriptRoot 'shopflow-service') --debug:custom-hive $hive | Out-Null
    dotnet new shopflow-service -n $name -o $target --debug:custom-hive $hive | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'dotnet new failed' }
    dotnet build $target -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw 'The generated service does not build' }
    if (Select-String -Path (Join-Path $target '*.cs') -Pattern 'NewService') { throw 'A placeholder was left behind' }
    Write-Host 'Template OK'
}
finally {
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    if (Test-Path $hive) { Remove-Item $hive -Recurse -Force }
}
