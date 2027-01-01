# Lab 31: encrypt everything between the services, and decide who may talk to whom, without a change to their code.
# Everything runs in the cluster "sf31" on your machine.
#   .\lab.ps1 up              cluster, Istio (ambient), three services and a database (about 4 minutes the first time)
#   .\lab.ps1 apply           bring your changes in k8s/ to the cluster
#   .\lab.ps1 deploy          ... and build the services again
#   .\lab.ps1 sniff           three customers pay. What does somebody see who listens on the network?
#   .\lab.ps1 who             who gets an answer from whom?
#   .\lab.ps1 order           one customer pays. How often was Payment called?
#   .\lab.ps1 order down      ... while the bank does not answer
#   .\lab.ps1 load 30         200 customers per second for 30 seconds
#   .\lab.ps1 measure         what does the mesh cost? Time, memory and CPU (about 3 minutes)
#   .\lab.ps1 look            what ztunnel has seen, and what runs for the mesh
#   .\lab.ps1 down            delete the cluster of this lab, and nothing else
param([Parameter(Mandatory)][ValidateSet("up", "apply", "deploy", "sniff", "who", "order", "load", "measure", "look", "down")][string]$Command, [string]$What, [int]$Rate = 200)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
$istio = "1.32.2"
$shop = "http://127.0.0.1:5410"

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }

# Without output, and without an error when there is nothing to do.
function Invoke-Quietly([string]$line) { cmd /c "$line >nul 2>&1" }

function Publish-Images {
    # A tag of its own for every build. With the same tag Kubernetes sees no difference and starts nothing.
    $tag = Get-Date -Format "yyyyMMdd-HHmmss"
    foreach ($service in "Ordering", "Payment") {
        $image = "sf31-$($service.ToLower()):$tag"
        Invoke-Checked { docker build -q --build-arg SERVICE=$service -t $image $root | Out-Null }
        Invoke-Checked { & $kind load docker-image $image --name sf31 --nodes sf31-control-plane | Out-Null }
    }
    $tag
}

function Publish-Manifests([string]$tag) {
    if (-not $tag) { $tag = (Invoke-Checked { kubectl get deployment ordering -n shop -o "jsonpath={.spec.template.spec.containers[0].image}" }) -replace "^.*:" }
    Invoke-Checked { kubectl apply -f "$root\k8s\mesh.yaml" | Out-Null }
    foreach ($name in "legacy", "entrance") { Invoke-Checked { kubectl create namespace $name --dry-run=client -o yaml | kubectl apply -f - | Out-Null } }
    if (-not (kubectl get secret postgres -n shop --ignore-not-found -o name)) { Invoke-Checked { kubectl create secret generic postgres -n shop "--from-literal=password=$([Guid]::NewGuid().ToString('N'))" | Out-Null } }
    foreach ($name in "shop", "legacy") { Invoke-Checked { kubectl create configmap ask -n $name --from-file="$root\k8s\ask.py" --dry-run=client -o yaml | kubectl apply -f - | Out-Null } }
    Invoke-Checked { (Get-Content "$root\k8s\apps.yaml" -Raw -Encoding UTF8) -replace "(image: sf31-\w+):1", "`$1:$tag" | kubectl apply -f - | Out-Null }
    Invoke-Checked { kubectl apply -f "$root\k8s\gateway.yaml" | Out-Null }
    if (Get-Documents "access.yaml") { Invoke-Checked { kubectl apply -f "$root\k8s\access.yaml" | Out-Null } }
    Remove-Forgotten
    foreach ($name in "postgres", "ordering", "payment", "reports") { Invoke-Checked { kubectl rollout status "deployment/$name" -n shop --timeout=180s | Out-Null } }
    Invoke-Checked { kubectl rollout status deployment/stranger -n legacy --timeout=120s | Out-Null }
    Invoke-Checked { kubectl wait gateway --all -A --for=condition=Programmed --timeout=120s | Out-Null }
}

# "Kind name" of everything in a file of k8s/.
function Get-Documents([string]$file) {
    foreach ($document in (Get-Content "$root\k8s\$file" -Raw) -split "(?m)^---\s*$") {
        if ($document -match "(?m)^kind: (\w+)") { $type = $Matches[1]; if ($document -match "(?m)^\s*(?:metadata: \{ )?name: ([\w-]+)") { "$type $($Matches[1])" } }
    }
}

# A rule that you have taken out of the files, or an experiment, has to leave the cluster too.
function Remove-Forgotten {
    $wanted = "mesh.yaml", "access.yaml", "gateway.yaml" | ForEach-Object { Get-Documents $_ }
    foreach ($type in "AuthorizationPolicy", "PeerAuthentication", "VirtualService", "Gateway") {
        foreach ($line in kubectl get "$type".ToLower() -A --no-headers -o custom-columns=NS:.metadata.namespace,NAME:.metadata.name --ignore-not-found) {
            $namespace, $name = -split $line
            if ("$type $name" -notin $wanted -and $name) { Write-Host "Removed: $type $name"; Invoke-Checked { kubectl delete $type.ToLower() $name -n $namespace | Out-Null } }
        }
    }
}

# A question from inside a pod. The answer is one line.
function Get-Answer([string]$namespace, [string]$from, [string]$method, [string]$url) { kubectl exec -n $namespace $from -- python /lab/ask.py $method $url }

function New-Order([string]$card = "4111111111111111") {
    $body = @{ customer = "lan@example.com"; card = $card; amount = 250 } | ConvertTo-Json
    try { $answer = Invoke-RestMethod "$shop/orders" -Method Post -ContentType "application/json" -Body $body -TimeoutSec 20 }
    catch {
        # PowerShell 5.1 keeps the body of a 503 in a stream.
        $text = if ($_.Exception.Response) { $stream = $_.Exception.Response.GetResponseStream(); $stream.Position = 0; (New-Object IO.StreamReader $stream).ReadToEnd() }
        $answer = if ($text -match "^\{") { $text | ConvertFrom-Json } else { [pscustomobject]@{ id = ""; status = $_.Exception.Message } }
    }
    $answer
}

function Show-Wire {
    # tcpdump listens on the machine where the pods run. The health checks of this machine itself (10.244.0.1) are left out.
    Invoke-Quietly "docker rm -f sf31-listener"
    Invoke-Checked { docker run -d --name sf31-listener --network container:sf31-control-plane nicolaka/netshoot:v0.17 timeout 8 tcpdump -i any -nn -l -A -s 0 "not host 10.244.0.1 and not host 169.254.7.127 and (tcp port 8080 or tcp port 5432 or tcp port 15008)" | Out-Null }
    try {
        Start-Sleep 3
        1..3 | ForEach-Object { Write-Host "Customer ${_}: $((New-Order).status)" }
        Invoke-Quietly "docker wait sf31-listener"
        $lines = cmd /c "docker logs sf31-listener 2>nul"
    } finally { Invoke-Quietly "docker rm -f sf31-listener" }
    $packets = $lines | Where-Object { $_ -match "^\d\d:\d\d.* IP .*length [1-9]" }
    foreach ($port in @("8080", "HTTP"), @("5432", "PostgreSQL"), @("15008", "the tunnel of the mesh")) {
        "{0,5} packets with data on port {1,-5} ({2})" -f @($packets | Where-Object { $_ -match "\.$($port[0])[ :]" }).Count, $port[0], $port[1]
    }
    $secrets = $lines | ForEach-Object { [regex]::Matches($_, '\{"customer".*?\}|INSERT INTO [^$]*|lan@example\.com') } | ForEach-Object { $_.Value }
    Write-Host "Readable for everybody on this network:"
    if ($secrets) { $secrets | Group-Object | ForEach-Object { "{0,3} x  {1}" -f $_.Count, $_.Name } } else { "  nothing" }
}

function Show-Who {
    $order = New-Order
    $pod = kubectl get pod -n shop -l app=payment -o "jsonpath={.items[0].status.podIP}"
    $questions = @(
        @("reports", "shop", "deployment/reports", "GET", "http://payment/charges/summary", $true, "the sum of the day"),
        @("reports", "shop", "deployment/reports", "POST", "http://payment/refunds/$($order.id)", $false, "a refund"),
        @("reports", "shop", "deployment/reports", "GET", "http://${pod}:8080/charges/summary", $false, "the same sum, from the address of the pod"),
        @("reports", "shop", "deployment/reports", "GET", "http://ordering/health", $false, "Ordering"),
        @("reports", "shop", "deployment/reports", "POSTGRES", "postgres", $false, "the database"),
        @("stranger", "legacy", "deployment/stranger", "GET", "http://payment.shop/charges/summary", $false, "the sum, from outside of the mesh"),
        @("stranger", "legacy", "deployment/stranger", "POSTGRES", "postgres.shop", $false, "the database"))
    "{0,-9} {1,-42} {2,-7} {3}" -f "who", "wants", "should", "gets"
    "{0,-9} {1,-42} {2,-7} {3}{4}" -f "customer", "to pay", "yes", $order.status, $(if ($order.status -ne "paid") { "   <-- WRONG" })
    foreach ($q in $questions) {
        $answer = Get-Answer $q[1] $q[2] $q[3] $q[4]
        $allowed = $answer -match "^(2|404|the database)"
        "{0,-9} {1,-42} {2,-7} {3}{4}" -f $q[0], $q[6], $(if ($q[5]) { "yes" } else { "no" }), $answer, $(if ($allowed -ne $q[5]) { "   <-- WRONG" })
    }
}

function Show-Order([string]$card) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $order = New-Order $card
    $time = $watch.Elapsed.TotalMilliseconds
    Start-Sleep 1
    $calls = @(kubectl logs -n shop -l app=payment --since=60s --tail=-1 | Where-Object { $order.id -and $_ -match $order.id }).Count
    "The customer waited {0:0} ms and got: {1}. Payment was called {2} times." -f $time, $order.status, $calls
}

function Invoke-Load([int]$seconds) {
    Invoke-Quietly "docker rm -f sf31-load"
    $lines = cmd /c "docker run --rm --name sf31-load --network kind -v `"$root\k6:/k6:ro`" -e SHOP=http://sf31-control-plane:30080 -e RATE=$Rate -e SECONDS=$seconds grafana/k6:2.4.0 run --quiet /k6/orders.js 2>&1"
    $n = -split ($lines | Where-Object { $_ -match "^SUMMARY" })
    if ($n.Count -ne 11) { throw "k6 did not finish: $($lines | Select-Object -Last 3)" }
    [pscustomobject]@{ Paid = [int]$n[1]; Failed = [int]$n[2]; OrderP50 = $n[3]; OrderP95 = $n[4]; OrderP99 = $n[5]; OrderMax = $n[6]; CallP50 = $n[7]; CallP95 = $n[8]; CallP99 = $n[9]; CallMax = $n[10] }
}

# Memory and CPU seconds of every container of the mesh, as the node counts them.
function Get-Usage {
    $stats = (docker exec sf31-control-plane crictl stats -a -o json | Out-String | ConvertFrom-Json).stats
    foreach ($s in $stats) {
        if ($s.attributes.labels."io.kubernetes.pod.name" -match "^(istiod|ztunnel|istio-cni|payment-waypoint|shop-istio)") {
            [pscustomobject]@{ Name = $Matches[1]; MB = [double]$s.memory.workingSetBytes.value / 1MB; Cpu = [double]$s.cpu.usageCoreNanoSeconds.value / 1e9 }
        }
    }
}

# A laptop slows itself down when it gets warm, and then every number below is about the laptop. So look at the speed of the machine too.
function Get-Slowness { $watch = [Diagnostics.Stopwatch]::StartNew(); for ($i = 0; $i -lt 300000; $i++) { }; $watch.Elapsed.TotalMilliseconds }

function Measure-Mesh {
    if (-not (kubectl get gateway payment-waypoint -n shop --ignore-not-found -o name)) { throw "First finish access.yaml: there is no waypoint yet." }
    $normal = (1..5 | ForEach-Object { Get-Slowness } | Measure-Object -Minimum).Minimum
    try {
        # The rules would refuse the calls of the first two rounds.
        Invoke-Checked { kubectl delete authorizationpolicy --all -n shop | Out-Null }
        Invoke-Checked { kubectl delete peerauthentication --all -n istio-system | Out-Null }
        "{0,-22} {1,8} {2,8} {3,8}   {4,8} {5,8} {6,8}   {7}" -f "ms", "call p50", "p95", "p99", "order p50", "p95", "p99", "CPU of the mesh"
        foreach ($mode in @("without the mesh", "none", "none"), @("ztunnel", "ambient", "none"), @("ztunnel and waypoint", "ambient", "payment-waypoint")) {
            Invoke-Checked { kubectl label namespace shop "istio.io/dataplane-mode=$($mode[1])" --overwrite | Out-Null }
            Invoke-Checked { kubectl label service payment -n shop "istio.io/use-waypoint=$($mode[2])" --overwrite | Out-Null }
            # Open connections stay what they are, so everybody has to open new ones.
            Invoke-Checked { kubectl rollout restart deployment/ordering deployment/payment -n shop | Out-Null }
            foreach ($name in "ordering", "payment") { Invoke-Checked { kubectl rollout status "deployment/$name" -n shop --timeout=120s | Out-Null } }
            Invoke-Load 8 | Out-Null                       # warm up
            $before = Get-Usage
            $slowness = Get-Slowness
            $r = Invoke-Load 25
            $slowness = [Math]::Max($slowness, (Get-Slowness))
            $after = Get-Usage
            $cpu = foreach ($name in "ztunnel", "payment-waypoint") { $used = ($after | Where-Object { $_.Name -eq $name } | Measure-Object Cpu -Sum).Sum - ($before | Where-Object { $_.Name -eq $name } | Measure-Object Cpu -Sum).Sum; "{0} {1:0.00}" -f $name, ($used / 25) }
            "{0,-22} {1,8} {2,8} {3,8}   {4,8} {5,8} {6,8}   {7}{8}" -f $mode[0], $r.CallP50, $r.CallP95, $r.CallP99, $r.OrderP50, $r.OrderP95, $r.OrderP99, ($cpu -join ", "), $(if ($r.Failed) { "   $($r.Failed) FAILED" })
            if ($slowness -gt 2 * $normal) { Write-Host "    ^ Forget this line: the machine ran at $([int](100 * $normal / $slowness))% of its speed. Measure again later." }
        }
        Show-Usage
    } finally { Publish-Manifests }
}

function Show-Usage { Get-Usage | Where-Object { $_.MB -gt 0 } | Sort-Object Name | ForEach-Object { "{0,-18} {1,7:0.0} MB" -f $_.Name, $_.MB } }

switch ($Command) {
    "up" {
        if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+" -and $_ -notmatch "^sf31-" })
        if ($others.Count -gt 0) { throw "The cluster of another lab is running. Stop it first: docker stop $others" }
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf31")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf31 --kubeconfig $env:KUBECONFIG } }
        Invoke-Checked { kubectl apply --server-side -f https://github.com/kubernetes-sigs/gateway-api/releases/download/v1.6.1/standard-install.yaml | Out-Null }
        foreach ($part in "base", "istiod", "cni", "ztunnel") {
            $name = if ($part -in "base", "cni") { "istio-$part" } else { $part }
            Invoke-Checked { helm upgrade --install $name $part --repo https://blob.istio.io/istio-release/charts --version $istio -n istio-system --create-namespace --set profile=ambient --set global.variant=distroless --wait --timeout 5m | Out-Null }
        }
        Publish-Manifests (Publish-Images)
        Write-Host "Shop: $shop/orders"
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
    }
    "apply" { Publish-Manifests }
    "deploy" { Publish-Manifests (Publish-Images) }
    "sniff" { Show-Wire }
    "who" { Show-Who }
    "order" { Show-Order $(if ($What -eq "down") { "4000000000000503" } else { "4111111111111111" }) }
    "load" {
        $r = Invoke-Load $(if ($What) { [int]$What } else { 30 })
        "{0} orders paid, {1} failed. An order took {2} ms (p50), {3} (p95), {4} (p99), {5} (the slowest)." -f $r.Paid, $r.Failed, $r.OrderP50, $r.OrderP95, $r.OrderP99, $r.OrderMax
    }
    "measure" { Measure-Mesh }
    "look" {
        Show-Usage
        Write-Host "The last connections that ztunnel has seen:"
        $log = kubectl logs -n istio-system -l app=ztunnel --since=10m --tail=400 | Where-Object { $_ -match "access" -and $_ -match "src\.workload" }
        $log | ForEach-Object {
            $from = [regex]::Match($_, 'src\.identity="spiffe://cluster\.local/([^"]+)"').Groups[1].Value; if (-not $from) { $from = "(nobody: plain text)" }
            $to = [regex]::Match($_, 'dst\.identity="spiffe://cluster\.local/([^"]+)"').Groups[1].Value
            $problem = [regex]::Match($_, 'error="([^"]+)"').Groups[1].Value
            "$from -> $to$(if ($problem -match "policy rejection|401") { "   REFUSED" } elseif ($problem) { "   closed early" })"
        } | Group-Object | Sort-Object Name | ForEach-Object { "{0,4} x {1}" -f $_.Count, $_.Name }
    }
    "down" { Invoke-Checked { & $kind delete cluster --name sf31 --kubeconfig $env:KUBECONFIG } }
}
