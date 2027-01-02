# Lab 32: break the shop on purpose, and find out whether it holds.
# Everything runs in the cluster "sf32" on your machine.
#   .\lab.ps1 up              cluster, Chaos Mesh, the shop (about 3 minutes the first time)
#   .\lab.ps1 deploy          bring your changes to the cluster
#   .\lab.ps1 run 2           experiment 2: 100 customers per second, chaos for 20 seconds, verdict (about a minute)
#   .\lab.ps1 run all         all six, one after the other
#   .\lab.ps1 run my.yaml     an experiment of your own
#   .\lab.ps1 order           one customer
#   .\lab.ps1 look            while an experiment runs: which rules are in the network of the pods, and has any packet met them?
#   .\lab.ps1 stop            the big red button: end every experiment now
#   .\lab.ps1 down            delete the cluster of this lab, and nothing else
param([Parameter(Mandatory)][ValidateSet("up", "deploy", "run", "order", "look", "stop", "down")][string]$Command, [string]$What)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
$chaosMesh = "2.8.11"
$kinds = "podchaos,networkchaos,iochaos,timechaos,stresschaos,schedule"

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }

function Publish-Shop {
    # A tag of its own for every build. With the same tag Kubernetes sees no difference and starts nothing.
    $tag = Get-Date -Format "yyyyMMdd-HHmmss"
    foreach ($service in "Checkout", "Payment") {
        $image = "sf32-$($service.ToLower()):$tag"
        Invoke-Checked { docker build -q --build-arg SERVICE=$service -t $image $root | Out-Null }
        Invoke-Checked { & $kind load docker-image $image --name sf32 | Out-Null }
    }
    Invoke-Checked { kubectl create namespace shop --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
    if (-not (kubectl get secret postgres -n shop --ignore-not-found -o name)) { Invoke-Checked { kubectl create secret generic postgres -n shop "--from-literal=password=$([Guid]::NewGuid().ToString('N'))" | Out-Null } }
    Invoke-Checked { (Get-Content "$root\k8s\shop.yaml" -Raw -Encoding UTF8) -replace "(image: sf32-\w+):1", "`$1:$tag" | kubectl apply -f - | Out-Null }
    Wait-Shop
}

function Wait-Shop { foreach ($name in "orders-db", "payments-db", "redis", "payment", "checkout") { Invoke-Checked { kubectl rollout status "deployment/$name" -n shop --timeout=180s | Out-Null } } }

function Start-Experiment([string]$file) {
    Wait-Shop
    dotnet run --project "$root\src\ShopFlow.GameDay" -c Release -v quiet -- $file "$root\predictions.txt"
    if ($LASTEXITCODE -notin 0, 1, 2, 3, 4) { throw "The game day has ended with an error. Is anything still broken? .\lab.ps1 stop" }
}

switch ($Command) {
    "up" {
        if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+" -and $_ -notmatch "^sf32-" })
        if ($others.Count -gt 0) { throw "The cluster of another lab is running. Stop it first: docker stop $others" }
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf32")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf32 --kubeconfig $env:KUBECONFIG } }
        # enableFilterNamespace: Chaos Mesh may only touch namespaces that carry its annotation. See the top of shop.yaml.
        Invoke-Checked { helm upgrade --install chaos-mesh chaos-mesh --repo https://charts.chaos-mesh.org --version $chaosMesh -n chaos-mesh --create-namespace --set chaosDaemon.runtime=containerd --set chaosDaemon.socketPath=/run/containerd/containerd.sock --set controllerManager.replicaCount=1 --set controllerManager.enableFilterNamespace=true --set dashboard.create=false --set dnsServer.create=false --wait --timeout 6m | Out-Null }
        Publish-Shop
        Write-Host "Shop: http://127.0.0.1:5420/orders"
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
    }
    "deploy" { Publish-Shop }
    "run" {
        if (-not $What) { throw "Which one? .\lab.ps1 run 1, or run all" }
        $files = if ($What -eq "all") { Get-ChildItem "$root\k8s\experiments\?-*.yaml" } elseif (Test-Path $What -PathType Leaf) { Get-Item $What } else { Get-ChildItem "$root\k8s\experiments\$What-*.yaml" }
        if (-not $files) { throw "There is no experiment $What" }
        foreach ($file in $files) { Start-Experiment $file.FullName }
    }
    "order" {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $status = try { (Invoke-RestMethod "http://127.0.0.1:5420/orders" -Method Post -ContentType "application/json" -Body '{"customer":"lan","product":"p1","card":"tok_4242"}' -TimeoutSec 30).status } catch { $_.Exception.Message }
        "The customer waited {0:0} ms and got: {1}" -f $watch.Elapsed.TotalMilliseconds, $status
    }
    "look" {
        kubectl get $kinds -A --ignore-not-found -o custom-columns="EXPERIMENT:.metadata.name,INJECTED:.status.conditions[?(@.type=='AllInjected')].status"
        Invoke-Checked { docker cp "$root\k8s\look.sh" sf32-control-plane:/look.sh 2>$null }
        Invoke-Checked { docker exec sf32-control-plane sh -c "tr -d '\r' < /look.sh | sh" }
    }
    "stop" { Invoke-Checked { kubectl delete $kinds --all -A --timeout=60s } }
    "down" { Invoke-Checked { & $kind delete cluster --name sf32 --kubeconfig $env:KUBECONFIG } }
}
