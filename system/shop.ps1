# The whole of ShopFlow on Kubernetes: nine services, two pods each, in the cluster "sf55" on your machine (needs Docker and helm).
#   .\shop.ps1 up                 cluster, platform, all nine services (about 5 minutes the first time)
#   .\shop.ps1 deploy             build all services and bring them, the chart and the platform files to the cluster
#   .\shop.ps1 deploy ordering    a new release of one service. The other eight do not notice
#   .\shop.ps1 order              place an order, wait for its end, and show what happened to it
#   .\shop.ps1 rollout            customers keep ordering while ALL services are replaced
#   .\shop.ps1 drain              customers keep ordering while a node is emptied
#   .\shop.ps1 rotate ordering    customers keep ordering while the database password of a service changes
#   .\shop.ps1 crash              customers keep ordering while a node dies without a word
#   .\shop.ps1 reconcile          do Ordering, Inventory and Payment tell the same story?
#   .\shop.ps1 backup             a full copy of the databases now (there is one every day, and the log all the time)
#   .\shop.ps1 drill              restore the newest copy beside the real one, measure it, compare it, throw it away
#   .\shop.ps1 restore "2027-01-02T10:14:00Z"       the databases as they were then, beside the real ones
#   .\shop.ps1 undelete inventory reservations      bring rows that are missing now back from there
#   .\shop.ps1 look               pods, accounts, connections and the age of the backup
#   .\shop.ps1 down               delete this cluster, and nothing else
param([Parameter(Mandatory)][ValidateSet("up", "deploy", "order", "rollout", "drain", "rotate", "crash", "reconcile", "backup", "drill", "restore", "undelete", "look", "down")][string]$Command, [string]$Service, [string]$Table)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\.tools\kind.exe")
$env:KUBECONFIG = "$root\.kubeconfig"     # its own file: your current kubectl context is not touched
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
$projects = [ordered]@{ "gateway" = "Gateway"; "web-bff" = "Web.Bff"; "catalog" = "Catalog"; "inventory" = "Inventory"; "ordering" = "Ordering"
    "payment" = "Payment"; "fulfilment" = "Fulfilment"; "notification" = "Notification"; "order-history" = "OrderHistory" }
$withDatabase = "catalog", "inventory", "ordering", "payment", "notification"
$tag = Get-Date -Format "yyyyMMdd-HHmmss"
$callsOthers = "web-bff", "ordering", "fulfilment"      # these sign in at Keycloak, so they need a client secret

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }

function New-Password { $bytes = New-Object byte[] 24; $random = [Security.Cryptography.RandomNumberGenerator]::Create(); $random.GetBytes($bytes); $random.Dispose(); -join ($bytes | ForEach-Object { $_.ToString("x2") }) }

# SQL and secrets go in through stdin: arguments are visible in the list of processes.
function Invoke-Sql([string]$sql, [string]$database = "postgres", [string]$server = "deployment/postgres") {
    Invoke-Checked { $sql | kubectl exec -i -n platform $server -c postgres -- psql -U postgres -d $database -qtA -v ON_ERROR_STOP=1 }
}
function New-Secret([string]$namespace, [string]$name, $values) {
    $lines = foreach ($key in $values.Keys) { "  ${key}: " + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($values[$key])) }
    Invoke-Checked { "apiVersion: v1`nkind: Secret`nmetadata: { name: $name, namespace: $namespace }`ndata:`n$($lines -join "`n")" | kubectl create -f - | Out-Null }
}
function Test-Secret([string]$namespace, [string]$name) { [bool](Invoke-Checked { kubectl get secret $name -n $namespace --ignore-not-found -o name }) }
function Get-Secret([string]$namespace, [string]$name) {
    $data = (Invoke-Checked { kubectl get secret $name -n $namespace -o json } | Out-String | ConvertFrom-Json).data
    $values = @{}
    foreach ($entry in $data.PSObject.Properties) { $values[$entry.Name] = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($entry.Value)) }
    $values
}
function Publish-Files([string]$name, [string[]]$files) {
    $arguments = $files | ForEach-Object { "--from-file=$root\$_" }
    Invoke-Checked { kubectl create configmap $name -n platform $arguments --dry-run=client -o yaml | kubectl apply --server-side --force-conflicts -f - | Out-Null }
}

function Publish-Platform {
    Invoke-Checked { kubectl create namespace platform --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
    if (-not (Test-Secret platform platform)) {
        New-Secret platform platform @{ postgres = New-Password; rabbitmq = New-Password; redis = New-Password; mongo = New-Password; keycloak = New-Password }
    }
    if (-not (Test-Secret platform keycloak-realm)) {
        # The services get secrets of their own. The two programs for people (shop-web, back-office) keep the demo ones of the README.
        $realm = Get-Content "$root\keycloak\shopflow-realm.json" -Raw -Encoding UTF8
        foreach ($name in $projects.Keys) { $realm = $realm.Replace("""$name-dev-secret""", """$(New-Password)""") }
        New-Secret platform keycloak-realm @{ "shopflow-realm.json" = $realm }
    }
    Publish-Files postgres-init "database\1-databases.sql"
    Publish-Files postgres-scripts "deploy\backup.sh", "deploy\reconcile.sh"
    Publish-Files collector "observability\collector.yaml"
    Publish-Files tempo "observability\tempo.yaml"
    Publish-Files loki "observability\loki.yaml"
    Publish-Files alertmanager "observability\alertmanager.yaml"
    Publish-Files prometheus "observability\prometheus.yaml"
    Publish-Files prometheus-rules "observability\rules"
    Publish-Files grafana-datasources "observability\grafana\provisioning\datasources"
    Publish-Files grafana-dashboards-provider "observability\grafana\provisioning\dashboards"
    Publish-Files grafana-dashboards "observability\grafana\dashboards"
    foreach ($file in "platform", "observability", "gateway") { Invoke-Checked { kubectl apply -f "$root\deploy\$file.yaml" | Out-Null } }
}
function Wait-Platform {
    Write-Host "Waiting for databases, brokers and Keycloak..."
    Invoke-Checked { kubectl wait -n platform deployment --all --for=condition=Available --timeout=420s | Out-Null }
}

# One Secret per service, and in it only what this service needs.
function Publish-Secrets {
    Invoke-Checked { kubectl apply -f "$root\deploy\namespace.yaml" | Out-Null }
    $platform = Get-Secret platform platform
    $clients = @{}
    ((Get-Secret platform keycloak-realm)["shopflow-realm.json"] | ConvertFrom-Json).clients | ForEach-Object { $clients[$_.clientId] = $_.secret }
    foreach ($name in $projects.Keys) {
        if (Test-Secret shop $name) { continue }
        $values = @{}
        if ($name -in "gateway", "catalog") { $values["ConnectionStrings__redis"] = "redis.platform:6379,password=$($platform.redis)" }
        if ($name -in "inventory", "ordering", "payment", "notification", "fulfilment") { $values["ConnectionStrings__rabbitmq"] = "amqp://shopflow:$($platform.rabbitmq)@rabbitmq.platform:5672" }
        if ($name -eq "order-history") { $values["ConnectionStrings__database"] = "mongodb://shopflow:$($platform.mongo)@mongo.platform:27017/order-history?authSource=admin" }
        if ($name -in $callsOthers) { $values["Auth__ClientSecret"] = $clients[$name] }
        if ($name -in $withDatabase) {
            $values["DATABASE_USERNAME"] = "${name}_a"
            $values["DATABASE_PASSWORD"] = New-Password
            Invoke-Sql "ALTER ROLE ${name}_a LOGIN PASSWORD '$($values["DATABASE_PASSWORD"])'"
        }
        if ($values.Count -eq 0) { $values["NOTHING"] = "secret" }
        New-Secret shop $name $values
    }
}

# A tag of its own for every build: with the same tag Kubernetes sees no difference and starts nothing.
function Build-Images([string[]]$names, [string]$tag) {
    foreach ($name in $names) {
        Write-Host "Building $name..."
        Invoke-Checked { dotnet publish "$root\src\Services\ShopFlow.$($projects[$name])" -c Release -r linux-x64 --self-contained false -t:PublishContainer `
            "-p:ContainerFamily=noble-chiseled-extra" "-p:ContainerRepository=sf55-$name" "-p:ContainerImageTag=$tag" -v quiet --nologo }
    }
    $images = $names | ForEach-Object { "sf55-${_}:$tag" }
    Invoke-Checked { & $kind load docker-image $images --name sf55 --nodes sf55-worker,sf55-worker2 -q | Out-Null }
}

function Publish-Services([string[]]$names, [string]$tag) {
    $tags = $names | ForEach-Object { "--set-string"; "services.$_.tag=$tag" }
    # The other services keep the release they have. A release that does not become ready is taken back.
    Invoke-Checked { helm upgrade --install shop "$root\deploy\chart" -n shop --reset-then-reuse-values $tags --rollback-on-failure --timeout 5m | Out-Null }
    Write-Host "Running: $($names -join ', ') $tag"
}

function Watch-Customers([int]$seconds, [scriptblock]$action) {
    Invoke-Sql "UPDATE stock SET available = 100000 WHERE sku = 'CASE'" inventory
    $before = Invoke-Sql "SELECT now()"
    cmd /c "docker rm -f sf55-load >nul 2>&1"
    Invoke-Checked { docker run -d --name sf55-load --network kind -v "$root\deploy\k6:/k6:ro" -e "SECONDS=$seconds" -e "RUN=$([Guid]::NewGuid().ToString('N'))" grafana/k6:2.4.0 run --quiet /k6/orders.js | Out-Null }
    Write-Host "20 orders a second..."
    Start-Sleep 5
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $problem = $null
    try { & $action; Write-Host "Done after $([int]$watch.Elapsed.TotalSeconds) seconds. The customers go on for a while." } catch { $problem = $_ }
    Invoke-Checked { docker wait sf55-load | Out-Null }
    $lines = @(cmd /c "docker logs sf55-load 2>&1")
    docker rm sf55-load | Out-Null
    $summary = $lines | Select-String "SUMMARY (\d+) (\d+) (\d+) (\d+) (\d+)" | Select-Object -First 1
    if (-not $summary) { $lines | Select-Object -Last 10; throw "k6 did not finish." }
    $sent, $dropped, $median, $p95, $max = $summary.Matches[0].Groups[1..5] | ForEach-Object { [int]$_.Value }
    $lost = @($lines | Select-String 'LOST ([^"]*)' | ForEach-Object { $_.Matches[0].Groups[1].Value })
    Write-Host "$sent orders, $($lost.Count) refused, $dropped never sent. p50 $median ms, p95 $p95 ms, slowest $max ms."
    $lost | Group-Object | Sort-Object Count -Descending | Select-Object -First 5 | ForEach-Object { Write-Host ("  {0,5} x {1}" -f $_.Count, $_.Name) }
    # The other half of the promise: what we have accepted comes to an end, and nothing is charged twice or forgotten.
    for ($i = 0; $i -lt 60; $i++) {
        $open = [int](Invoke-Sql "SELECT count(*) FROM orders WHERE placed_at >= '$before' AND status = 'Pending'" ordering)
        if ($open -eq 0) { break }
        Start-Sleep 2
    }
    $accepted = Invoke-Sql "SELECT count(*) || ' accepted, ' || count(*) FILTER (WHERE status = 'Confirmed') || ' confirmed, ' || count(*) FILTER (WHERE status = 'Pending') || ' still open' FROM orders WHERE placed_at >= '$before'" ordering
    Write-Host "In the database: $accepted."
    if ($problem) { throw $problem }
}

$watchers = "alertmanager", "collector", "grafana", "loki", "prometheus", "tempo"

# kube-proxy has no readiness probe: it is "ready" for a second, and then it dies. Only ten quiet seconds count.
function Test-Network([int]$seconds) {
    $last = ""; $quiet = 0
    for ($i = 0; $i -lt $seconds / 2 -and $quiet -lt 5; $i++) {
        Start-Sleep 2
        $now = (kubectl get pods -n kube-system -l k8s-app=kube-proxy -o jsonpath="{range .items[*]}{.metadata.name} {.status.containerStatuses[0].ready} {.status.containerStatuses[0].restartCount};{end}") -join ""
        if ($now -and $now -eq $last -and $now -notmatch " false " -and $now -match " true ") { $quiet++ } else { $quiet = 0 }
        $last = $now
    }
    $quiet -ge 5
}

# A node that starts again starts everything at once, and all Linux on this machine (WSL too) shares 128 inotify instances. When other pods are faster,
# kube-proxy gets none, and without it no pod there finds another one. So that node is emptied, and the network comes first. Healthy nodes are not touched.
function Restore-Network {
    $ill = @((kubectl get pods -n kube-system -l k8s-app=kube-proxy -o json | Out-String | ConvertFrom-Json).items | Where-Object {
        # Dead now, or up for less than two minutes: that one may be between two deaths.
        -not $_.status.containerStatuses[0].ready -or ([datetime]$_.status.containerStatuses[0].state.running.startedAt).ToUniversalTime() -gt [datetime]::UtcNow.AddMinutes(-2) })
    $nodes = @($ill.spec.nodeName)
    Write-Host "kube-proxy has no room on $($nodes -join ', '). The shop and Grafana step back there for a minute..."
    Invoke-Checked { kubectl cordon $nodes | Out-Null }
    Invoke-Checked { kubectl scale deployment $watchers -n platform --replicas=0 | Out-Null }
    try {
        foreach ($name in $nodes) {
            foreach ($namespace in "shop", "envoy-gateway-system") { Invoke-Checked { kubectl delete pod -n $namespace --field-selector "spec.nodeName=$name" --grace-period=10 --timeout=120s | Out-Null } }
        }
        Invoke-Checked { kubectl wait pod -l "app in ($($watchers -join ','))" -n platform --for=delete --timeout=120s | Out-Null }
        Invoke-Checked { kubectl delete pod -n kube-system $ill.metadata.name | Out-Null }
        if (-not (Test-Network 90)) { throw "kube-proxy does not stay up. 'too many open files' in its log: stop another cluster or another WSL distribution (wsl --list --running)." }
        Invoke-Checked { kubectl delete pod -n local-path-storage --all | Out-Null }      # it died too, and would wait up to five minutes before it tries again
    } finally {
        Invoke-Checked { kubectl uncordon $nodes | Out-Null }
        Invoke-Checked { kubectl scale deployment $watchers -n platform --replicas=1 | Out-Null }
    }
}

# After a node was away, both pods of a service may be on the other one, and Kubernetes never moves them back: "two pods" that die together.
function Restore-Balance {
    $pods = @((kubectl get pods -n shop -o json | Out-String | ConvertFrom-Json).items)
    $crowded = @($pods | Group-Object { $_.metadata.labels.app } | Where-Object { $_.Count -gt 1 -and @($_.Group.spec.nodeName | Sort-Object -Unique).Count -eq 1 })
    if ($crowded.Count -eq 0) { return }
    Write-Host "Both pods on one node: $($crowded.Name -join ', '). One of each moves..."
    Invoke-Checked { kubectl delete pod -n shop --wait=false @($crowded | ForEach-Object { $_.Group[0].metadata.name }) | Out-Null }
    foreach ($name in $crowded.Name) { Invoke-Checked { kubectl rollout status "deployment/$name" -n shop --timeout=180s | Out-Null } }
}

function Compare-Books([string]$server = "deployment/postgres") { Invoke-Checked { kubectl exec -n platform $server -c postgres -- /scripts/reconcile.sh } }

# What PostgreSQL has written until now must be in the archive before we go back in time with it.
function Save-Log {
    $segment = Invoke-Sql "SELECT pg_walfile_name(pg_switch_wal())"
    for ($i = 0; $i -lt 60; $i++) {
        if ((Invoke-Sql "SELECT coalesce(last_archived_wal >= '$segment', false) FROM pg_stat_archiver") -eq "t") { return }
        Start-Sleep 1
    }
    throw "The log does not reach the archive: kubectl logs -n platform deployment/postgres -c postgres"
}

function Start-Restore([string]$name, [string]$target) {
    Invoke-Checked { kubectl delete pod $name -n platform --ignore-not-found | Out-Null }
    $yaml = (Get-Content "$root\deploy\restored.yaml" -Raw -Encoding UTF8).Replace("NAME", $name).Replace("TARGET", $target)
    Invoke-Checked { $yaml | kubectl apply -f - | Out-Null }
    for ($i = 0; $i -lt 600; $i++) {
        $pod = Invoke-Checked { kubectl get pod $name -n platform -o json } | Out-String | ConvertFrom-Json
        if ($pod.status.containerStatuses.ready) { return }
        if ($pod.status.phase -eq "Failed") {
            kubectl logs $name -n platform --all-containers | Select-String "FATAL|There is no|error" | Select-Object -Last 3 | ForEach-Object { Write-Host "  $_" }
            throw "$name does not start. The databases in use are untouched."
        }
        Start-Sleep 1
    }
    throw "$name is not ready after 10 minutes."
}

# Only names of our own databases and tables go into a statement.
function Get-Tables([string]$server) {
    foreach ($database in $withDatabase) {
        Invoke-Sql "SELECT '$database.' || relname || '=' || (xpath('/row/n/text()', query_to_xml(format('SELECT count(*) AS n FROM public.%I', relname), false, true, '')))[1] FROM pg_class WHERE relkind = 'r' AND relnamespace = 'public'::regnamespace ORDER BY relname" $database $server
    }
}

switch ($Command) {
    "up" {
        if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+" -and $_ -notmatch "^sf55-" })
        if ($others.Count -gt 0) { throw "The cluster of a lab is running. Stop it first: docker stop $others" }
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf55")) {
            Invoke-Checked { & $kind create cluster --config "$root\deploy\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else {
            Invoke-Checked { docker start sf55-control-plane sf55-worker sf55-worker2 | Out-Null }
            Invoke-Checked { & $kind export kubeconfig --name sf55 --kubeconfig $env:KUBECONFIG }
            for ($i = 0; $i -lt 60; $i++) { cmd /c "kubectl get --raw /readyz >nul 2>&1"; if ($LASTEXITCODE -eq 0) { break }; Start-Sleep 2 }
            if (-not (Test-Network 20)) { Restore-Network }
        }
        Invoke-Checked { helm upgrade --install eg oci://docker.io/envoyproxy/gateway-helm --version v1.10.1 -n envoy-gateway-system --create-namespace `
            --set deployment.replicas=2 --set podDisruptionBudget.minAvailable=1 --wait --timeout 5m | Out-Null }
        Publish-Platform
        Build-Images @($projects.Keys) $tag      # meanwhile the cluster downloads the images of the platform
        Wait-Platform
        Publish-Secrets
        Publish-Services @($projects.Keys) $tag
        Write-Host "Shop: http://127.0.0.1:5520   Sign-in: http://127.0.0.1:5521   Grafana: http://127.0.0.1:5522   Prometheus: http://127.0.0.1:5523   Alertmanager: http://127.0.0.1:5524"
        Write-Host "For kubectl in this window:  `$env:KUBECONFIG = '$env:KUBECONFIG'"
    }
    "deploy" {
        if ($Service) {
            if (-not $projects.Contains($Service)) { throw "No such service. One of: $($projects.Keys -join ', ')" }
            Build-Images @($Service) $tag
            Publish-Services @($Service) $tag
        } else {
            Publish-Platform
            Build-Images @($projects.Keys) $tag
            Wait-Platform
            Publish-Secrets
            Publish-Services @($projects.Keys) $tag
        }
    }
    "order" {
        $form = @{ grant_type = "password"; client_id = "shop-web"; client_secret = "shop-web-dev-secret"; username = "lan"; password = "demo"; scope = "openid" }
        $token = (Invoke-RestMethod http://127.0.0.1:5521/realms/shopflow/protocol/openid-connect/token -Method Post -Body $form).access_token
        $headers = @{ Authorization = "Bearer $token"; "Idempotency-Key" = [Guid]::NewGuid().ToString() }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $order = Invoke-RestMethod http://127.0.0.1:5520/api/orders -Method Post -ContentType "application/json" -Headers $headers -Body '{"lines":[{"sku":"CASE","quantity":1}]}'
        Write-Host "$($order.id) is $($order.status) after $($watch.ElapsedMilliseconds) ms."
        do { Start-Sleep -Milliseconds 200; $page = Invoke-RestMethod "http://127.0.0.1:5520/web/orders/$($order.id)" -Headers $headers } while ($page.status -eq "Pending" -and $watch.Elapsed.TotalSeconds -lt 60)
        Write-Host "It is $($page.status) after $($watch.ElapsedMilliseconds) ms."
        $mine = Invoke-RestMethod "http://127.0.0.1:5520/web/my/orders?orderId=$($order.id)&version=1" -Headers $headers
        Write-Host "'My orders' shows it: $([bool]($mine.orders | Where-Object { $_.id -eq $order.id }))."
    }
    "rollout" {
        Watch-Customers 100 {
            Invoke-Checked { kubectl rollout restart deployment -n shop | Out-Null }
            foreach ($name in $projects.Keys) { Invoke-Checked { kubectl rollout status "deployment/$name" -n shop --timeout=180s | Out-Null } }
        }
    }
    "drain" {
        # The worst evening: the node with most of our pods is the one that needs maintenance.
        $busiest = kubectl get pods -n shop -o jsonpath="{range .items[*]}{.spec.nodeName}{'\n'}{end}" | Group-Object | Sort-Object Count -Descending | Select-Object -First 1
        try {
            Watch-Customers 90 {
                Write-Host "Emptying $($busiest.Name), which carries $($busiest.Count) of our pods..."
                Invoke-Checked { cmd /c "kubectl drain $($busiest.Name) --ignore-daemonsets --delete-emptydir-data --timeout=150s >nul 2>&1" }
            }
        } finally { kubectl uncordon $busiest.Name | Out-Null }
        Restore-Balance
    }
    "rotate" {
        if ($Service -notin $withDatabase) { throw "Which service? One of: $($withDatabase -join ', ')" }
        $old = (Get-Secret shop $Service).DATABASE_USERNAME
        $new = if ($old -eq "${Service}_a") { "${Service}_b" } else { "${Service}_a" }
        Watch-Customers 75 {
            $password = New-Password
            Invoke-Sql "ALTER ROLE $new LOGIN PASSWORD '$password'"       # from now on both accounts work
            $patch = "{`"stringData`":{`"DATABASE_USERNAME`":`"$new`",`"DATABASE_PASSWORD`":`"$password`"}}"
            $file = [IO.Path]::GetTempFileName()
            try { [IO.File]::WriteAllText($file, $patch); Invoke-Checked { kubectl patch secret $Service -n shop --patch-file $file | Out-Null } } finally { Remove-Item $file }
            Invoke-Checked { kubectl rollout restart "deployment/$Service" -n shop | Out-Null }
            Invoke-Checked { kubectl rollout status "deployment/$Service" -n shop --timeout=180s | Out-Null }
            # The old pods finish their work first. The database knows best who is still there.
            for ($i = 0; $i -lt 60 -and [int](Invoke-Sql "SELECT count(*) FROM pg_stat_activity WHERE usename = '$old'") -gt 0; $i++) { Start-Sleep 1 }
            Invoke-Sql "ALTER ROLE $old NOLOGIN PASSWORD NULL"
            Write-Host "$Service works as $new now. $old is closed."
        }
    }
    "crash" {
        # No drain, no goodbye: somebody pulls the plug. Kubernetes notices after about 50 seconds (Lab 32).
        $busiest = (kubectl get pods -n shop -o jsonpath="{range .items[*]}{.spec.nodeName}{'\n'}{end}" | Group-Object | Sort-Object Count -Descending | Select-Object -First 1).Name
        try {
            Watch-Customers 120 {
                Write-Host "Killing $busiest..."
                Invoke-Checked { docker kill $busiest | Out-Null }
                $watch = [Diagnostics.Stopwatch]::StartNew()
                Invoke-Checked { kubectl wait "node/$busiest" "--for=condition=Ready=Unknown" --timeout=90s | Out-Null }
                Write-Host "Kubernetes knows it after $([int]$watch.Elapsed.TotalSeconds) seconds."
            }
        } finally {
            docker start $busiest | Out-Null
            Invoke-Checked { kubectl wait "node/$busiest" --for=condition=Ready --timeout=90s | Out-Null }
            if (-not (Test-Network 40)) { Restore-Network }
            Invoke-Checked { kubectl wait deployment --all -n shop --for=condition=Available --timeout=180s | Out-Null }
            Restore-Balance
        }
        Compare-Books
    }
    "reconcile" { Compare-Books }
    "backup" { Invoke-Checked { kubectl exec -n platform deployment/postgres -c backup -- /scripts/backup.sh full } }
    "restore" {
        if ($Service) {
            # Windows would take a time without a zone for local time, and PostgreSQL for UTC: seven hours apart.
            if ($Service -notmatch "^\d{4}-\d\d-\d\dT\d\d:\d\d(:\d\d(\.\d+)?)?Z$") { throw 'The time in UTC, like 2027-01-02T10:14:00Z' }
            $target = $Service.Replace("T", " ").Replace("Z", "+00")      # PostgreSQL does not take the Z here: to it, that is an abbreviation
        } else { $target = "latest"; Write-Warning "No time: you get everything in the archive, also the accident." }
        Save-Log
        $watch = [Diagnostics.Stopwatch]::StartNew()
        Start-Restore "postgres-restored" $target
        Write-Host "postgres-restored is ready after $([int]$watch.Elapsed.TotalSeconds) seconds. Nobody uses it. The shop goes on with the real one."
        Write-Host "Look into it:  kubectl exec -it -n platform postgres-restored -c postgres -- psql -U postgres -d inventory"
    }
    "undelete" {
        if ($Service -notin $withDatabase -or $Table -notmatch "^[a-z_]+$") { throw "Which rows? .\shop.ps1 undelete inventory reservations" }
        # The way through the client: the two servers do not know each other. Rows that exist stay as they are, so new orders are not touched.
        Invoke-Checked { kubectl exec -n platform postgres-restored -c postgres -- pg_dump -U postgres -d $Service --data-only --table "public.$Table" --column-inserts --on-conflict-do-nothing --rows-per-insert=1000 -f /tmp/rows.sql }
        $file = [IO.Path]::GetTempFileName()
        try {
            Invoke-Checked { cmd /c "kubectl exec -n platform postgres-restored -c postgres -- cat /tmp/rows.sql > ""$file""" }
            $before = [long](Invoke-Sql "SELECT count(*) FROM $Table" $Service)
            Invoke-Checked { cmd /c "kubectl exec -i -n platform deployment/postgres -c postgres -- psql -U postgres -d $Service -q -1 -v ON_ERROR_STOP=1 < ""$file""" | Out-Null }
            Write-Host "$([long](Invoke-Sql "SELECT count(*) FROM $Table" $Service) - $before) rows are back in $Service.$Table."
        } finally { Remove-Item $file }
        Compare-Books
    }
    "drill" {
        $alive = Get-Tables "deployment/postgres"
        $orders = [long](Invoke-Sql "SELECT count(*) FROM orders" ordering)
        $logAge = Invoke-Sql "SELECT date_trunc('second', now() - last_archived_time) FROM pg_stat_archiver"
        $watch = [Diagnostics.Stopwatch]::StartNew()
        try {
            Start-Restore "postgres-drill" "latest"
            Write-Host "Restored in $([int]$watch.Elapsed.TotalSeconds) seconds."
            $lost = $orders - [long](Invoke-Sql "SELECT count(*) FROM orders" ordering "postgres-drill")
            Write-Host "Were the whole database gone now, $lost of $orders orders would be lost. The last piece of the log was saved $logAge ago, at most 5 minutes."
            $restored = Get-Tables "postgres-drill"
            $missing = @($alive | ForEach-Object { $_.Split("=")[0] } | Where-Object { $_ -notin ($restored | ForEach-Object { $_.Split("=")[0] }) })
            Write-Host "Tables that are missing: $(if ($missing) { $missing -join ', ' } else { 'none' }) ($($restored.Count) are there)"
            Write-Host "The books in the copy:"
            Compare-Books "postgres-drill"
        } finally { kubectl delete pod postgres-drill -n platform --ignore-not-found | Out-Null }
    }
    "look" {
        kubectl get pods -n shop -o "custom-columns=POD:.metadata.name,READY:.status.containerStatuses[0].ready,RESTARTS:.status.containerStatuses[0].restartCount,NODE:.spec.nodeName,IMAGE:.spec.containers[0].image"
        Write-Host ""
        Write-Host "account | may sign in | connections"
        Invoke-Sql "SELECT r.rolname, r.rolcanlogin, count(a.pid) FROM pg_roles r LEFT JOIN pg_stat_activity a ON a.usename = r.rolname WHERE r.rolname ~ '_[ab]$' GROUP BY 1, 2 ORDER BY 1"
        Write-Host ""
        Write-Host "last full copy: $(Invoke-Checked { kubectl exec -n platform deployment/postgres -c backup -- sh -c 'ls /backup/full | tail -1' })"
        Write-Host "last log saved: $(Invoke-Sql "SELECT coalesce(date_trunc('second', now() - last_archived_time)::text || ' ago', 'never') || ', failures since the start: ' || failed_count FROM pg_stat_archiver")"
    }
    "down" { & $kind delete cluster --name sf55 --kubeconfig $env:KUBECONFIG }
}
