# Lab 33: lose data on purpose, and get it back.
# Everything runs in the cluster "sf33" on your machine.
#   .\lab.ps1 up                     cluster, operator, databases, the shop (about 5 minutes the first time)
#   .\lab.ps1 deploy                 bring your changes to the cluster
#   .\lab.ps1 trade 60               50 customers per second, for 60 seconds
#   .\lab.ps1 receive p3 500         a delivery arrives in the warehouse
#   .\lab.ps1 stock p3               how many are there?
#   .\lab.ps1 accident               a developer forgets the WHERE
#   .\lab.ps1 when                   what have people done in the database, and when?
#   .\lab.ps1 restore "<time>"       a new database next to the old one, as it was at that time (without a time: everything there is)
#   .\lab.ps1 switch                 Inventory uses the restored database from now on
#   .\lab.ps1 rescue "<time>"        bring the deliveries that only the broken database knows to the new one
#   .\lab.ps1 reconcile              compare the books of Ordering, Inventory and Payment
#   .\lab.ps1 repair --ticket SF-4331 --by khoa [--apply]
#   .\lab.ps1 expire                 Kafka deletes all events, as if the seven days were over
#   .\lab.ps1 skip --ticket SF-4331 --by khoa             go on behind events that are lost for good
#   .\lab.ps1 backup                 a full backup now
#   .\lab.ps1 drill                  restore the newest backup, check it, measure it, throw it away
#   .\lab.ps1 dump                   the old way: what is in the nightly pg_dump?
#   .\lab.ps1 sql "SELECT ..."       ask the database that Inventory uses now
#   .\lab.ps1 down                   delete the cluster of this lab, and nothing else
param([Parameter(Mandatory)][ValidateSet("up", "deploy", "trade", "receive", "stock", "accident", "when", "restore", "switch", "rescue", "reconcile", "repair", "expire", "skip", "backup", "drill", "dump", "sql", "down")][string]$Command,
    [Parameter(ValueFromRemainingArguments)][string[]]$Rest)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }
function Get-Database { Invoke-Checked { kubectl get configmap inventory-db -n shop -o "jsonpath={.data.name}" } }
function Get-Primary([string]$cluster) { Invoke-Checked { kubectl get cluster.postgresql.cnpg.io $cluster -n shop -o "jsonpath={.status.currentPrimary}" } }
# The SQL goes through standard input, because PowerShell 5.1 loses quotation marks in arguments.
function Invoke-Sql([string]$cluster, [string]$sql, [string]$database = "inventory") { $pod = Get-Primary $cluster; Invoke-Checked { $sql | kubectl exec -i $pod -n shop -c postgres -- psql -d $database -v ON_ERROR_STOP=1 -q -At -F " | " } }

function Initialize-Secret([string]$namespace, [string]$name, [string[]]$literals) {
    if (kubectl get secret $name -n $namespace --ignore-not-found -o name) { return }
    $values = $literals | ForEach-Object { "--from-literal=$_" }
    Invoke-Checked { kubectl create secret generic $name -n $namespace $values | Out-Null }
}

function Wait-Database([string]$name) {
    for ($n = 0; $n -lt 300; $n++) {
        if ((kubectl get cluster.postgresql.cnpg.io $name -n shop -o "jsonpath={.status.conditions[?(@.type=='Ready')].status}") -eq "True") { return }
        # A restore that fails is tried again for ever. Say why, and stop after the third time.
        $restarts = kubectl get pods -n shop -l "cnpg.io/cluster=$name" -o "jsonpath={.items[0].status.initContainerStatuses[?(@.name=='bootstrap-instance')].restartCount}" --ignore-not-found
        if ([int]"0$restarts" -ge 2) {
            kubectl logs "$name-1" -n shop -c bootstrap-instance --previous | Where-Object { $_ -match '"error_severity":"FATAL"' -and $_ -notmatch "not yet accepting|starting up" } | ForEach-Object { "  PostgreSQL says: " + ($_ | ConvertFrom-Json).record.message } | Select-Object -Unique -Last 2 | Write-Host
            kubectl delete cluster.postgresql.cnpg.io $name -n shop | Out-Null
            throw "$name does not start, so it is gone again. The old database is untouched."
        }
        Start-Sleep 2
    }
    throw "$name is not ready after ten minutes: kubectl describe cluster.postgresql.cnpg.io $name -n shop"
}

function Publish-Shop {
    # A tag of its own for every build. With the same tag Kubernetes sees no difference and starts nothing.
    $tag = Get-Date -Format "yyyyMMdd-HHmmss"
    foreach ($service in "Ordering", "Inventory", "Payment") {
        $image = "sf33-$($service.ToLower()):$tag"
        Invoke-Checked { docker build -q --build-arg SERVICE=$service -t $image $root | Out-Null }
        Invoke-Checked { & $kind load docker-image $image --name sf33 | Out-Null }
    }
    Invoke-Checked { (Get-Content "$root\k8s\shop.yaml" -Raw -Encoding UTF8) -replace "(image: sf33-\w+):1", "`$1:$tag" | kubectl apply -f - | Out-Null }
    foreach ($name in "books-db", "kafka") { Invoke-Checked { kubectl rollout status "deployment/$name" -n shop --timeout=300s | Out-Null } }
    # Seven days. A restore can go back thirty days, so remember this number when you get to Break & Fix 4.
    Invoke-Checked { kubectl exec deployment/kafka -n shop -- /opt/kafka/bin/kafka-topics.sh --bootstrap-server kafka:9092 --create --if-not-exists --topic orders --partitions 3 --config retention.ms=604800000 2>$null | Out-Null }
    foreach ($name in "ordering", "inventory", "payment") { Invoke-Checked { kubectl rollout status "deployment/$name" -n shop --timeout=180s | Out-Null } }
}

function Publish-Database {
    Invoke-Checked { kubectl apply -f "$root\k8s\inventory-db.yaml" | Out-Null }
    Wait-Database "inventory-db"
    if (-not (kubectl get cluster.postgresql.cnpg.io inventory-db -n shop -o "jsonpath={.spec.plugins}")) { Write-Warning "inventory-db has no backup."; return }
    # When backups are switched on for a running database, its pods start again with the plugin, and the first backup comes too early and fails.
    # The next one would be at night. Until then there is nothing to restore, so insist.
    for ($n = 0; $n -lt 6; $n++) {
        $phases = kubectl get backup.postgresql.cnpg.io -n shop -o "jsonpath={range .items[?(@.spec.cluster.name=='inventory-db')]}{.status.phase} {end}"
        if ($phases -match "completed") { return }
        if ($phases -notmatch "started|running|pending|finalizing") { if (Wait-Backup (Start-Backup "inventory-db")) { return } }
        Start-Sleep 10
    }
    Write-Warning "There is no complete backup yet: kubectl get backup.postgresql.cnpg.io -n shop"
}

function Wait-Backup([string]$name) {
    for ($n = 0; $n -lt 150; $n++) {
        $phase = kubectl get backup.postgresql.cnpg.io $name -n shop -o "jsonpath={.status.phase}"
        if ($phase -eq "completed") { return $true }
        if ($phase -eq "failed") { Write-Warning "$name has failed: $(kubectl get backup.postgresql.cnpg.io $name -n shop -o 'jsonpath={.status.error}')"; return $false }
        Start-Sleep 2
    }
    return $false
}

# A log segment goes to the archive when it is full, or after five minutes. This closes it now, and waits until it has arrived.
function Complete-Archive([string]$cluster) {
    $segment = Invoke-Sql $cluster "SELECT pg_walfile_name(pg_current_wal_lsn());"
    Invoke-Sql $cluster "SELECT pg_switch_wal();" | Out-Null
    for ($n = 0; $n -lt 60; $n++) {
        if ((Invoke-Sql $cluster "SELECT last_archived_wal >= '$segment' FROM pg_stat_archiver;") -eq "t") { return }
        Start-Sleep 1
    }
    Write-Warning "The archive does not get the log of the last minutes. Without it you can only go back to the last piece that has arrived."
}

function Start-Backup([string]$cluster) {
    $name = "$cluster-" + (Get-Date -Format "HHmmss")
    $yaml = "apiVersion: postgresql.cnpg.io/v1`nkind: Backup`nmetadata: { name: $name, namespace: shop }`nspec: { cluster: { name: $cluster }, method: plugin, pluginConfiguration: { name: barman-cloud.cloudnative-pg.io } }"
    Invoke-Checked { $yaml | kubectl apply -f - | Out-Null }
    $name
}

function Start-Restore([string]$name, [string]$source, [string]$target, [switch]$ForDrill) {
    $yaml = (Get-Content "$root\k8s\restore.yaml" -Raw -Encoding UTF8).Replace("NAME", $name).Replace("SOURCE", $source)
    $yaml = if ($target) { $yaml.Replace("TARGET", $target) } else { $yaml -replace "(?m)^\s+recoveryTarget:.*$", "" }
    # A database for a drill writes no archive. The next drill would find it, and refuse to write over it.
    if ($ForDrill) { $yaml = $yaml -replace "(?ms)^  plugins:.*\z", "" }
    Invoke-Checked { $yaml | kubectl apply -f - | Out-Null }
}

function Get-UtcTime([string]$text) {
    if (-not $text) { throw 'When? Look with .\lab.ps1 when, and copy the time.' }
    [DateTimeOffset]::Parse($text, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeLocal).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ")
}

function Invoke-Recovery([string[]]$arguments) { dotnet run --project "$root\src\ShopFlow.Recovery" -c Release -v quiet -- $arguments }

switch ($Command) {
    "up" {
        if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+" -and $_ -notmatch "^sf33-" })
        if ($others.Count -gt 0) { throw "The cluster of another lab is running. Stop it first: docker stop $others" }
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf33")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf33 --kubeconfig $env:KUBECONFIG } }
        # The backup plugin and the operator talk with certificates, and cert-manager makes them.
        Invoke-Checked { helm upgrade --install cert-manager cert-manager --repo https://charts.jetstack.io --version v1.22.0 -n cert-manager --create-namespace --set crds.enabled=true --wait --timeout 6m | Out-Null }
        Invoke-Checked { helm upgrade --install cnpg cloudnative-pg --repo https://cloudnative-pg.github.io/charts --version 0.30.0 -n cnpg-system --create-namespace --wait --timeout 6m | Out-Null }
        Invoke-Checked { helm upgrade --install plugin-barman-cloud plugin-barman-cloud --repo https://cloudnative-pg.github.io/charts --version 0.9.0 -n cnpg-system --wait --timeout 6m | Out-Null }
        foreach ($namespace in "shop", "backup") { Invoke-Checked { kubectl create namespace $namespace --dry-run=client -o yaml | kubectl apply -f - | Out-Null } }
        if (-not (kubectl get secret s3 -n backup --ignore-not-found -o name)) {
            $key = [Guid]::NewGuid().ToString("N")
            Initialize-Secret "backup" "s3" "ROOT_ACCESS_KEY=inventory", "ROOT_SECRET_KEY=$key"
            Initialize-Secret "shop" "backup" "ROOT_ACCESS_KEY=inventory", "ROOT_SECRET_KEY=$key"
        }
        Initialize-Secret "shop" "inventory-app" "username=inventory", "password=$([Guid]::NewGuid().ToString('N'))"
        Initialize-Secret "shop" "inventory-developer" "username=developer", "password=$([Guid]::NewGuid().ToString('N'))"
        Initialize-Secret "shop" "books-db" "password=$([Guid]::NewGuid().ToString('N'))"
        if (-not (kubectl get configmap inventory-db -n shop --ignore-not-found -o name)) { Invoke-Checked { kubectl create configmap inventory-db -n shop --from-literal=name=inventory-db --save-config | Out-Null } }
        Invoke-Checked { kubectl apply -f "$root\k8s\backup-store.yaml" | Out-Null }
        Invoke-Checked { kubectl rollout status deployment/s3 -n backup --timeout=180s | Out-Null }
        Publish-Database
        Publish-Shop
        # A million old orders, so that a restore has something to carry.
        for ($n = 0; $n -lt 60 -and (Invoke-Sql "inventory-db" "SELECT count(*) FROM pg_tables WHERE tablename = 'corrections';") -ne "1"; $n++) { Start-Sleep 1 }
        if ((Invoke-Sql (Get-Database) "SELECT count(*) FROM reservations;") -eq "0") {
            Invoke-Sql "inventory-db" "INSERT INTO reservations SELECT gen_random_uuid(), 'p' || 1 + n % 20, 1, now() - interval '2 days' - n * interval '30 seconds' FROM generate_series(1, 1000000) n; ANALYZE;"
        }
        Write-Host "Ordering http://127.0.0.1:5440   Inventory http://127.0.0.1:5441   Payment http://127.0.0.1:5442"
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
    }
    "deploy" { Publish-Database; Publish-Shop }
    "trade" { Invoke-Recovery (@("trade") + $Rest) }
    "receive" {
        $body = @{ product = $Rest[0]; quantity = [int]$Rest[1]; by = "ha" } | ConvertTo-Json
        Invoke-RestMethod "http://127.0.0.1:5441/receipts/$([Guid]::NewGuid())" -Method Put -ContentType "application/json" -Body $body | Out-Null
        "$($Rest[1]) pieces of $($Rest[0]) are in the warehouse."
    }
    "stock" { Invoke-Sql (Get-Database) "SELECT on_hand FROM products WHERE id = '$($Rest[0])';" }
    "accident" {
        $pod = Get-Primary (Get-Database)
        $password = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String((Invoke-Checked { kubectl get secret inventory-developer -n shop -o "jsonpath={.data.password}" })))
        Write-Host "developer> DELETE FROM products; -- WHERE id = 'test-1'"
        Invoke-Checked { "DELETE FROM products; -- WHERE id = 'test-1'" | kubectl exec -i $pod -n shop -c postgres -- psql "host=127.0.0.1 dbname=inventory user=developer password=$password" }
        Invoke-Sql (Get-Database) "SELECT 'left: ' || (SELECT count(*) FROM products) || ' products, ' || (SELECT count(*) FROM reservations) || ' reservations, ' || (SELECT count(*) FROM receipts) || ' receipts';"
    }
    "when" {
        $pod = Get-Primary (Get-Database)
        Invoke-Checked { kubectl logs $pod -n shop -c postgres --since=24h } | Where-Object { $_ -match '"user_name":"developer"' -and $_ -match '"message":"statement: ' } | ForEach-Object { $line = $_ | ConvertFrom-Json; "$($line.record.log_time -replace " UTC$", "Z" -replace " ", "T")   $($line.record.message)" }
    }
    "restore" {
        $source = Get-Database
        $target = if ($Rest) { Get-UtcTime $Rest[0] } else { "" }
        $name = "inventory-db-" + (Get-Date -Format "HHmmss")
        $watch = [Diagnostics.Stopwatch]::StartNew()
        Complete-Archive $source
        Start-Restore $name $source $target
        Wait-Database $name
        Invoke-Checked { kubectl annotate configmap inventory-db -n shop "restored=$name" "broken=$source" --overwrite | Out-Null }
        "{0} is ready after {1:0} seconds. Nobody uses it yet. Look into it before you switch:" -f $name, $watch.Elapsed.TotalSeconds
        Invoke-Sql $name "SELECT (SELECT count(*) FROM products) || ' products, ' || (SELECT count(*) FROM reservations) || ' reservations, the newest from ' || coalesce((SELECT max(ordered_at) FROM reservations)::text, 'never');"
    }
    "switch" {
        $name = Invoke-Checked { kubectl get configmap inventory-db -n shop -o "jsonpath={.metadata.annotations.restored}" }
        if (-not $name) { throw "There is no restored database. .\lab.ps1 restore" }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        Invoke-Checked { kubectl create configmap inventory-db -n shop "--from-literal=name=$name" --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
        Invoke-Checked { kubectl rollout restart deployment/inventory -n shop | Out-Null }
        Invoke-Checked { kubectl rollout status deployment/inventory -n shop --timeout=180s | Out-Null }
        "Inventory uses {0}, after {1:0} seconds. Now it reads what it has missed:" -f $name, $watch.Elapsed.TotalSeconds
        for ($n = 0; $n -lt 120; $n++) {
            $lag = try { Invoke-RestMethod "http://127.0.0.1:5441/lag" -TimeoutSec 5 } catch { $null }
            if ($lag.problem) { Write-Warning $lag.problem; break }
            if ($null -ne $lag.waiting) { "  {0,5:0.0} s: {1} events wait" -f $watch.Elapsed.TotalSeconds, $lag.waiting; if ($lag.waiting -eq 0) { break } }
            Start-Sleep -Milliseconds 500
        }
        # A restored database has no backup yet. The old ones belong to the old database.
        "A new backup has started: $(Start-Backup $name)"
    }
    "rescue" {
        $broken = Invoke-Checked { kubectl get configmap inventory-db -n shop -o "jsonpath={.metadata.annotations.broken}" }
        if (-not $broken -or $broken -eq (Get-Database)) { throw "First .\lab.ps1 switch: Inventory still uses the broken database." }
        $since = Get-UtcTime $Rest[0]
        $receipts = @(Invoke-Sql $broken "SELECT json_build_object('id', id, 'product', product, 'quantity', quantity, 'by', received_by, 'at', received_at) FROM receipts WHERE received_at > '$since' ORDER BY received_at;")
        foreach ($line in $receipts) {
            $receipt = $line | ConvertFrom-Json
            Invoke-RestMethod "http://127.0.0.1:5441/receipts/$($receipt.id)" -Method Put -ContentType "application/json" -Body $line | Out-Null
            "$($receipt.quantity) pieces of $($receipt.product), received by $($receipt.by) at $($receipt.at)"
        }
        "$($receipts.Count) deliveries from $broken."
    }
    "reconcile" { Invoke-Recovery (@("reconcile") + $Rest) }
    "repair" { Invoke-Recovery (@("repair") + $Rest) }
    "expire" {
        $offsets = '{"partitions":[{"topic":"orders","partition":0,"offset":-1},{"topic":"orders","partition":1,"offset":-1},{"topic":"orders","partition":2,"offset":-1}],"version":1}'
        Invoke-Checked { $offsets | kubectl exec -i deployment/kafka -n shop -- sh -c "cat > /tmp/all.json && /opt/kafka/bin/kafka-delete-records.sh --bootstrap-server kafka:9092 --offset-json-file /tmp/all.json" }
    }
    "skip" { Invoke-Recovery (@("skip") + $Rest) }
    "backup" {
        $name = Start-Backup (Get-Database)
        if (Wait-Backup $name) { "$name is complete." } else { throw "$name is not complete." }
    }
    "drill" {
        $source = Get-Database
        $name = "inventory-drill"
        $tables = "SELECT string_agg(tablename, ', ' ORDER BY tablename) FROM pg_tables WHERE schemaname = 'public';"
        $newest = Invoke-Sql $source "SELECT max(ordered_at) FROM reservations;"
        $watch = [Diagnostics.Stopwatch]::StartNew()
        try {
            Start-Restore $name $source "" -ForDrill
            Wait-Database $name
            $seconds = $watch.Elapsed.TotalSeconds
            "Restored in {0:0} seconds. With a million rows this is your RTO, before anybody has thought about anything." -f $seconds
            "  would have been lost:        the last $(Invoke-Sql $name "SELECT to_char('$newest' - max(ordered_at), 'HH24:MI:SS') FROM reservations;") (your RPO)"
            "  tables that are missing:     $(if ((Invoke-Sql $name $tables) -eq (Invoke-Sql $source $tables)) { 'none' } else { "the backup has $(Invoke-Sql $name $tables)" })"
            "  reservations:                $(Invoke-Sql $name 'SELECT count(*) FROM reservations;') in the backup, $(Invoke-Sql $source 'SELECT count(*) FROM reservations;') alive"
        } finally { kubectl delete cluster.postgresql.cnpg.io $name -n shop --ignore-not-found | Out-Null }
    }
    "dump" {
        $pod = Get-Primary (Get-Database)
        Invoke-Checked { (Get-Content "$root\k8s\old-dump.sh" -Raw -Encoding UTF8).Replace("`r", "").TrimEnd() + "`n#" | kubectl exec -i $pod -n shop -c postgres -- bash }
    }
    "sql" { Invoke-Sql (Get-Database) $Rest[0] }
    "down" { Invoke-Checked { & $kind delete cluster --name sf33 --kubeconfig $env:KUBECONFIG } }
}
