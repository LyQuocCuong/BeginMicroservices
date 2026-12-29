# Lab 29: as many pods as there is work, and not more than the database can take.
# Everything runs in the cluster "sf29" on your machine.
#   .\lab.ps1 up                 cluster, metrics-server, KEDA, Kafka, PostgreSQL, both services (about 4 minutes the first time)
#   .\lab.ps1 deploy             bring your changes to the cluster: code and k8s/
#   .\lab.ps1 look               pods, autoscalers, and what is waiting in Kafka
#   .\lab.ps1 backlog            400,000 orders at once. How long until they are shipped?
#   .\lab.ps1 backlog 50000      ... or fewer
#   .\lab.ps1 crowd              the same with 60 partitions and up to 50 pods. That has to be faster, right?
#   .\lab.ps1 first              it is night, and one order comes. How long does it wait?
#   .\lab.ps1 spike 10           200 searches per second, for 10 seconds
#   .\lab.ps1 spike 90           ... for 90 seconds
#   .\lab.ps1 spike 10 prepared  ... with 8 pods that are already there
#   .\lab.ps1 down               delete the cluster of this lab, and nothing else
param([Parameter(Mandatory)][ValidateSet("up", "deploy", "look", "backlog", "crowd", "first", "spike", "down")][string]$Command, [int]$Number, [ValidateSet("", "prepared")][string]$How)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
$services = "shipping", "catalog"

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }

function Invoke-Sql([string]$sql) { Invoke-Checked { kubectl exec -n shop deployment/postgres -- psql -U postgres -d shop -qtA -F " " -v ON_ERROR_STOP=1 -c $sql } }

# Runs a line of shell inside of the Kafka pod, next to the tools of Kafka.
function Invoke-Kafka([string]$line) { Invoke-Checked { kubectl exec -n shop deployment/kafka -- sh -c "export KAFKA_HEAP_OPTS=-Xmx256m B='--bootstrap-server localhost:9092'; cd /opt/kafka/bin; $line" } }

function Test-Keda { [bool](kubectl get scaledobject shipping -n shop --ignore-not-found -o name) }

function Publish-Shop {
    foreach ($service in $services) {
        Invoke-Checked { docker build -q --build-arg "SERVICE=$((Get-Culture).TextInfo.ToTitleCase($service))" -t "sf29-${service}:local" $root | Out-Null }
    }
    Invoke-Checked { & $kind load docker-image sf29-shipping:local sf29-catalog:local --name sf29 | Out-Null }
    # Two autoscalers for one Deployment would fight, and KEDA refuses a ScaledObject as long as there is another one. So the old one goes first.
    if (Select-String -Path "$root\k8s\shipping.yaml" -Pattern "^kind: ScaledObject" -Quiet) { Invoke-Checked { kubectl delete hpa shipping -n shop --ignore-not-found | Out-Null } }
    else { Invoke-Checked { kubectl delete scaledobject shipping -n shop --ignore-not-found | Out-Null } }
    foreach ($service in $services) {
        Invoke-Checked { kubectl apply -f "$root\k8s\$service.yaml" | Out-Null }
        Invoke-Checked { kubectl rollout restart -n shop "deployment/$service" | Out-Null }
    }
    foreach ($service in $services) { Invoke-Checked { kubectl rollout status -n shop "deployment/$service" --timeout=120s | Select-Object -Last 1 } }
}

function Get-Partitions { [int](Invoke-Checked { kubectl get configmap orders-topic -n shop -o "jsonpath={.data.partitions}" }) }

# An empty topic, an empty table, a group without a past. Every measurement starts like this.
function Reset-Queue([int]$partitions) {
    $keda = Test-Keda
    if ($keda) { Invoke-Checked { kubectl annotate scaledobject shipping -n shop autoscaling.keda.sh/paused-replicas=0 --overwrite | Out-Null } }
    else { Invoke-Checked { kubectl scale deployment/shipping -n shop --replicas=0 | Out-Null } }
    while (kubectl get pods -n shop -l app=shipping -o name) { Start-Sleep 1 }
    # Kafka keeps a group as long as it believes in one of its members. A consumer that left without a word is believed in for 45 seconds.
    Invoke-Kafka "i=0; while ./kafka-consumer-groups.sh `$B --list | grep -qx shipping && ! ./kafka-consumer-groups.sh `$B --delete --group shipping > /dev/null 2>&1 && [ `$i -lt 40 ]; do i=`$((i+1)); sleep 2; done; ./kafka-topics.sh `$B --delete --topic orders --if-exists; until ./kafka-topics.sh `$B --create --topic orders --partitions $partitions > /dev/null 2>&1; do sleep 1; done"
    Invoke-Sql "TRUNCATE labels"
    if ($keda) { Invoke-Checked { kubectl annotate scaledobject shipping -n shop autoscaling.keda.sh/paused-replicas- | Out-Null } }
    else { Invoke-Checked { kubectl scale deployment/shipping -n shop --replicas=1 | Out-Null } }
}

# What the group has not committed yet, and with -WithConsumers also how many members have something to read.
function Get-Lag([switch]$WithConsumers) {
    $answer = Invoke-Kafka "./kafka-consumer-groups.sh `$B --describe --group shipping 2>&1 | awk '`$1 == \""shipping\"" { lag += `$6; if (`$7 != \""-\"") who[`$7] = 1 } END { for (w in who) n++; print lag + 0, n + 0 }'"
    if ($WithConsumers) { $answer } else { ($answer -split " ")[0] }
}

function Send-Orders([int]$count) {
    Invoke-Kafka "seq 1 $count | awk '{ print \""order-\"" `$1 \"":{}\"" }' | ./kafka-console-producer.sh `$B --topic orders --reader-property parse.key=true --reader-property key.separator=: > /dev/null"
}

# Sends the orders, and says every 10 seconds how it goes.
function Measure-Backlog([int]$count) {
    Write-Host "$count orders arrive."
    $watch = [Diagnostics.Stopwatch]::StartNew()
    Send-Orders $count
    Write-Host ("{0,6} {1,5} {2,9} {3,8} {4,8} {5,12} {6,9} {7,9}" -f "second", "pods", "CPU each", "waiting", "per sec", "connections", "restarts", "Ordering")
    $before = 0; $beforeAt = 0.0; $refused = 0; $asked = 0; $history = @()
    while ($true) {
        $done, $connections = (Invoke-Sql "SELECT (SELECT count(*) FROM labels), (SELECT count(*) FROM pg_stat_activity WHERE usename = 'shipping')") -split " " | ForEach-Object { [int]$_ }
        $second = $watch.Elapsed.TotalSeconds
        $pods = @((Invoke-Checked { kubectl get pods -n shop -l app=shipping -o json }) -join "`n" | ConvertFrom-Json | ForEach-Object { $_.items } | Where-Object { $_.status.containerStatuses })
        $restarts = ($pods | ForEach-Object { $_.status.containerStatuses[0].restartCount } | Measure-Object -Sum).Sum
        $cpu = @(cmd /c "kubectl top pod -n shop -l app=shipping --no-headers 2>&1" | Select-String '\s(\d+)m\s' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value } | Measure-Object -Average).Average
        $rate = ($done - $before) / [math]::Max(1, $second - $beforeAt)
        # Another service lives in the same database. It asks for 4 connections at once. How many does it get?
        $got = @(kubectl exec -n shop deployment/postgres -- sh -c "for i in 1 2 3 4; do psql -U ordering -d shop -qtAc 'SELECT 1 FROM pg_sleep(0.3)' 2>/dev/null & done; wait").Count
        $asked++; if ($got -lt 4) { $refused++ }
        Write-Host ("{0,6:0} {1,5} {2,9} {3,8} {4,8:0} {5,12} {6,9} {7,9}" -f $second, @($pods | Where-Object { $_.status.containerStatuses[0].ready }).Count, $(if ($cpu) { "{0:0}m" -f $cpu } else { "-" }), ($count - $done), $rate, $connections, [int]$restarts, "$got of 4")
        if ($done -ge $count) { break }
        # Nobody has to watch a queue that will take the whole night. The last minute decides.
        $history += , @($second, $done)
        $minuteAgo = $history | Where-Object { $_[0] -le $second - 60 } | Select-Object -Last 1
        if ($second -gt 120 -and $minuteAgo) {
            $recent = ($done - $minuteAgo[1]) / ($second - $minuteAgo[0])
            if ($recent -lt 1) { Write-Host "Nothing has been shipped for a minute. $($count - $done) orders are missing, and Kafka says that $(Get-Lag) are waiting."; return $false }
            if (($count - $done) / $recent -gt 900) { Write-Host ("Stopped watching. At the speed of the last minute the rest takes another {0:0} minutes." -f (($count - $done) / $recent / 60)); return $false }
        }
        $before = $done; $beforeAt = $second
        Start-Sleep -Milliseconds ([int][math]::Max(0, 1000 * (10 - ($watch.Elapsed.TotalSeconds - $second))))
    }
    Write-Host ("All shipped after {0:0} seconds. {1} orders were shipped twice. Ordering did not get its connections {2} times of {3}." -f $second, (Invoke-Sql "SELECT count(*) FROM labels WHERE times > 1"), $refused, $asked)
    return $true
}

switch ($Command) {
    "up" {
        if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+" -and $_ -notmatch "^sf29-" })
        if ($others.Count -gt 0) { throw "The cluster of another lab is running. Stop it first: docker stop $others" }
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf29")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf29 --kubeconfig $env:KUBECONFIG } }
        # metrics-server tells the HPA how much CPU a pod uses. kind signs the certificate of its kubelet itself, hence the flag.
        Invoke-Checked { helm upgrade --install metrics-server metrics-server --repo https://kubernetes-sigs.github.io/metrics-server --version 3.14.0 -n kube-system --set "args={--kubelet-insecure-tls}" | Out-Null }
        Invoke-Checked { helm upgrade --install keda keda --repo https://kedacore.github.io/charts --version 2.21.2 -n keda --create-namespace --wait --timeout 300s | Out-Null }

        Invoke-Checked { kubectl create namespace shop --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
        foreach ($name in "postgres", "shipping-database") {
            if (-not (kubectl get secret -n shop $name --ignore-not-found)) { Invoke-Checked { kubectl create secret generic $name -n shop "--from-literal=password=$([Guid]::NewGuid().ToString('N'))" | Out-Null } }
        }
        Invoke-Checked { kubectl create configmap postgres-init -n shop "--from-file=$root\database\init.sql" --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
        Invoke-Checked { kubectl apply -f "$root\k8s\postgres.yaml" -f "$root\k8s\kafka.yaml" | Out-Null }
        foreach ($name in "postgres", "kafka") { Invoke-Checked { kubectl rollout status -n shop "deployment/$name" --timeout=240s | Out-Null } }
        Invoke-Kafka "./kafka-topics.sh `$B --create --if-not-exists --topic orders --partitions $(Get-Partitions) > /dev/null 2>&1"
        Publish-Shop
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
    }
    "deploy" { Publish-Shop }
    "look" {
        kubectl get deployment,hpa -n shop
        $lag, $consumers = (Get-Lag -WithConsumers) -split " "
        Write-Host "$lag orders are waiting, $consumers consumers have partitions."
    }
    "backlog" {
        Reset-Queue (Get-Partitions)
        if (-not (Measure-Backlog $(if ($Number) { $Number } else { 400000 }))) { Reset-Queue (Get-Partitions) }
    }
    "crowd" {
        if (-not (Test-Keda)) { throw "This needs the ScaledObject of TODO 1." }
        $max = Invoke-Checked { kubectl get scaledobject shipping -n shop -o "jsonpath={.spec.maxReplicaCount}" }
        try {
            Reset-Queue 60
            Invoke-Checked { kubectl patch scaledobject shipping -n shop --type merge -p '{\"spec\":{\"maxReplicaCount\":50}}' | Out-Null }
            Measure-Backlog $(if ($Number) { $Number } else { 400000 }) | Out-Null
        } finally {
            Invoke-Checked { kubectl patch scaledobject shipping -n shop --type merge -p "{\""spec\"":{\""maxReplicaCount\"":$max}}" | Out-Null }
            Reset-Queue (Get-Partitions)
        }
    }
    "first" {
        Reset-Queue (Get-Partitions)
        if (-not (Test-Keda)) { Start-Sleep 20 }        # let the one pod find its partitions
        $watch = [Diagnostics.Stopwatch]::StartNew()
        Send-Orders 1
        Write-Host ("Second {0:0.0}: the order is in Kafka. Pods: {1}" -f $watch.Elapsed.TotalSeconds, @(kubectl get pods -n shop -l app=shipping -o name).Count)
        $sent = $watch.Elapsed.TotalSeconds
        while ([int](Invoke-Sql "SELECT count(*) FROM labels") -eq 0) { Start-Sleep -Milliseconds 200 }
        Write-Host ("Second {0:0.0}: shipped, {1:0.0} seconds later." -f $watch.Elapsed.TotalSeconds, ($watch.Elapsed.TotalSeconds - $sent))
    }
    "spike" {
        $wave = if ($Number) { $Number } else { 10 }
        $min = Invoke-Checked { kubectl get hpa catalog -n shop -o "jsonpath={.spec.minReplicas}" }
        try {
            if ($How -eq "prepared") { Invoke-Checked { kubectl patch hpa catalog -n shop --type merge -p '{\"spec\":{\"minReplicas\":8}}' | Out-Null } }
            $wanted = if ($How -eq "prepared") { 8 } else { [int]$min }
            while ([int](kubectl get deployment catalog -n shop -o "jsonpath={.status.readyReplicas}") -ne $wanted) { Write-Host "Waiting until there are $wanted pods ..."; Start-Sleep 15 }
            docker rm -f sf29-load 2>&1 | Out-Null
            $started = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
            Invoke-Checked { docker run -d --name sf29-load --network kind -v "$root\k6:/k6:ro" -e "WAVE=$wave" -e "STARTED=$started" -e CATALOG=http://sf29-control-plane:30001 grafana/k6:2.4.0 run --quiet /k6/search.js | Out-Null }
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $pods = @{}
            while (docker ps -q --filter "name=^sf29-load$") {
                $pods[[int][math]::Floor($watch.Elapsed.TotalSeconds / 5) * 5] = [int](kubectl get deployment catalog -n shop -o "jsonpath={.status.readyReplicas}")
                Start-Sleep 1
            }
            $lines = @(cmd /c "docker logs sf29-load 2>&1")
            docker rm sf29-load | Out-Null
            $summary = $lines | Select-String "SUMMARY (\d+) (\d+) (\d+)" | Select-Object -First 1
            if (-not $summary) { $lines | Select-Object -Last 10; throw "k6 did not finish." }
            $bad = @($lines | Select-String 'BAD (\w+) (\d+)' | ForEach-Object { [pscustomobject]@{ What = $_.Matches[0].Groups[1].Value; Slot = [math]::Floor([int]$_.Matches[0].Groups[2].Value / 5) * 5 } })
            Write-Host "The wave is from second 15 to second $(15 + $wave)."
            Write-Host ("{0,6} {1,5} {2,16} {3,8}" -f "second", "pods", "slower than 1 s", "failed")
            foreach ($slot in $pods.Keys | Sort-Object) {
                $here = @($bad | Where-Object { $_.Slot -eq $slot })
                Write-Host ("{0,6} {1,5} {2,16} {3,8}" -f $slot, $pods[$slot], @($here | Where-Object What -eq slow).Count, @($here | Where-Object What -eq failed).Count)
            }
            $all = [int]$summary.Matches[0].Groups[1].Value; $lost = [int]$summary.Matches[0].Groups[2].Value
            Write-Host ("{0} searches, {1} slow or failed ({2:0.0}%), {3} never sent. 95% were answered within {4} ms." -f $all, $bad.Count, (100 * $bad.Count / $all), $lost, $summary.Matches[0].Groups[3].Value)
        } finally {
            if ($How -eq "prepared") { Invoke-Checked { kubectl patch hpa catalog -n shop --type merge -p "{\""spec\"":{\""minReplicas\"":$min}}" | Out-Null } }
        }
    }
    "down" { & $kind delete cluster --name sf29 --kubeconfig $env:KUBECONFIG }
}
