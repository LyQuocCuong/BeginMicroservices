# Lab 34. ASCII only, Windows PowerShell 5.1.
#   .\lab.ps1 up            build, compose, start PostgreSQL, 3 services, the graph and the BFF. Ctrl+C stops them
#   .\lab.ps1 export        write schema.graphqls of each service (commit it: a change of the graph is a change in Git)
#   .\lab.ps1 compose       put the three schemas together into gateway.far
#   .\lab.ps1 look          one page of each kind, and the SQL statements behind it
#   .\lab.ps1 page          the order page: BFF and graph, 200 a second
#   .\lab.ps1 attack deep   customers, and somebody who sends a small query that costs a lot: deep | cheap
#   .\lab.ps1 down          stop and remove the PostgreSQL of this lab
param([Parameter(Position = 0)] [ValidateSet('up', 'export', 'compose', 'look', 'page', 'attack', 'down')] [string] $Command = 'up',
      [Parameter(Position = 1)] [ValidateSet('deep', 'cheap')] [string] $Kind = 'deep')
$ErrorActionPreference = 'Stop'
$services = 'Catalog', 'Ordering', 'Inventory'
$archive = Join-Path $PSScriptRoot 'gateway.far'
$dll = Join-Path $PSScriptRoot 'src\ShopFlow.{0}\bin\Release\net10.0\ShopFlow.{0}.dll'

function Invoke-Checked([string] $what, [scriptblock] $run) { & $run; if ($LASTEXITCODE -ne 0) { throw "$what failed" } }
function Build-All { Invoke-Checked 'build' { dotnet build (Join-Path $PSScriptRoot 'ShopFlow.Lab34.slnx') -c Release -v q --nologo } | Out-Host }
function Export-Schemas {
    foreach ($name in $services) {
        Invoke-Checked "export of $name" { dotnet ($dll -f $name) schema export --output (Join-Path $PSScriptRoot "src\ShopFlow.$name\schema.graphqls") } | Out-Null
    }
}
function Join-Schemas {
    Push-Location $PSScriptRoot
    try {
        Invoke-Checked 'tool restore' { dotnet tool restore } | Out-Null
        $files = $services | ForEach-Object { '-f'; "src/ShopFlow.$_/schema.graphqls" }
        Invoke-Checked 'composition' { dotnet nitro fusion compose @files -a $archive } | Out-Host
    }
    finally { Pop-Location }
}

switch ($Command) {
    'export' { Build-All; Export-Schemas; git -C $PSScriptRoot status --short -- src }
    'compose' { Join-Schemas }
    'down' { docker compose -f (Join-Path $PSScriptRoot '..\docker-compose.yml') down -v }
    'up' {
        $busy = Get-NetTCPConnection -LocalPort (5340..5344) -State Listen -ErrorAction SilentlyContinue
        if ($busy) { throw "ports in use: $(($busy.LocalPort | Sort-Object -Unique) -join ', ')" }
        Build-All; Export-Schemas; Join-Schemas
        Invoke-Checked 'docker compose' { docker compose -f (Join-Path $PSScriptRoot '..\docker-compose.yml') up -d --wait }
        $logs = Join-Path $PSScriptRoot 'out'
        New-Item -ItemType Directory -Force $logs | Out-Null
        $started = @()
        # Each process gets what a small pod would get: 512 MB of heap (the value is hexadecimal) and 2 CPUs. Without this your PC hides the problem.
        $env:DOTNET_GCHeapHardLimit = '20000000'; $env:DOTNET_PROCESSOR_COUNT = '2'
        try {
            $port = 5340
            foreach ($name in 'Graph', 'Catalog', 'Ordering', 'Inventory', 'Web.Bff') {
                $extra = if ($name -eq 'Graph') { "--Gateway `"$archive`"" } else { '' }
                # The .exe and not "dotnet x.dll": then Task Manager shows who eats the memory.
                $exe = ($dll -f $name) -replace 'dll$', 'exe'
                $started += Start-Process $exe "--urls http://localhost:$port $extra" -WorkingDirectory (Split-Path $exe) -PassThru -WindowStyle Hidden -RedirectStandardOutput "$logs\$name.log"
                $port++
            }
            foreach ($port in 5340..5344) {
                for ($try = 1; ; $try++) {
                    try { Invoke-RestMethod "http://localhost:$port/health" -TimeoutSec 2 | Out-Null; break }
                    catch { if ($try -ge 60) { throw "nothing answers on port $port, see $logs" }; Start-Sleep -Milliseconds 250 }
                }
            }
            Write-Host "graph http://localhost:5340/graphql, BFF http://localhost:5344. Logs in $logs. Ctrl+C stops everything."
            while ($true) { Start-Sleep -Seconds 1 }
        }
        finally {
            Remove-Item Env:DOTNET_GCHeapHardLimit, Env:DOTNET_PROCESSOR_COUNT
            foreach ($process in $started) { if (-not $process.HasExited) { Stop-Process -Id $process.Id } }
        }
    }
    default { dotnet run --project (Join-Path $PSScriptRoot 'src\ShopFlow.Load') -c Release -- $Command $Kind }
}
