# The cluster of Lab 25. Everything happens in its own kind cluster "sf25" with its own kubeconfig file in this folder;
# your other clusters and your current kubectl context are not touched.
#   .\lab.ps1 up        create the cluster and install Envoy Gateway (about 2 minutes)
#   .\lab.ps1 deploy    build the image, load it into the nodes, apply k8s/ordering.yaml
#   .\lab.ps1 rollout   customers keep ordering while a new release rolls out
#   .\lab.ps1 drain     customers keep ordering while a node is emptied for maintenance
#   .\lab.ps1 down      delete this cluster, and only this one
param([Parameter(Mandatory)][ValidateSet("up", "deploy", "rollout", "drain", "down")][string]$Command)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
# One cluster for start/ and solution/, so one kubeconfig next to both of them.
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }

function Invoke-Checked([scriptblock]$what) { & $what; if ($LASTEXITCODE -ne 0) { throw "Failed: $what" } }

function Watch-Orders([int]$seconds, [scriptblock]$event) {
    # No release, no result: "lost: 0" would mean nothing when the cluster cannot be reached.
    Invoke-Checked { kubectl get deployment ordering -n shop | Out-Null }
    Write-Host "Customers order 100 times a second, half of them through the gateway..."
    $load = Start-Job -ArgumentList $root, $seconds {
        param($root, $seconds)
        docker run --rm --network kind -v "$root\k6:/k6:ro" -e "DURATION=${seconds}s" grafana/k6:2.4.0 run --quiet /k6/orders.js 2>&1 | ForEach-Object { "$_" }
    }
    Start-Sleep 6
    $problem = $null
    try { & $event } catch { $problem = $_ }
    $lines = @($load | Wait-Job | Receive-Job)
    Remove-Job $load
    $summary = @($lines | Where-Object { $_ -match "SUMMARY (\d+) (\d+) (\d+)" })
    if ($summary.Count -eq 0) { $lines | Select-Object -Last 15; throw "k6 did not finish." }
    $null = $summary[0] -match "SUMMARY (\d+) (\d+) (\d+)"
    $total = [int]$Matches[1]; $failed = [int]$Matches[2]; $dropped = [int]$Matches[3]
    $lines | ForEach-Object { if ($_ -match 'msg="((gateway|service) \| [^"\\]*)') { $Matches[1] } } | Group-Object | Sort-Object Count -Descending |
        ForEach-Object { "{0,6} x {1}" -f $_.Count, $_.Name }
    "Orders: $total, lost: $failed ({0:0.0}%), never sent: $dropped" -f (100 * $failed / $total)
    if ($problem) { throw $problem }
    if ($failed -gt 0 -or $dropped -gt 0) { exit 1 }
}

switch ($Command) {
    "up" {
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf25")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf25 --kubeconfig $env:KUBECONFIG } }
        # Two controllers: with one, an Envoy whose controller has just been evicted keeps sending orders to pods that are gone.
        Invoke-Checked { helm upgrade --install eg oci://docker.io/envoyproxy/gateway-helm --version v1.10.1 -n envoy-gateway-system --create-namespace `
            --set deployment.replicas=2 --set podDisruptionBudget.minAvailable=1 --wait --timeout 5m }
        Invoke-Checked { kubectl apply -f "$root\k8s\gateway.yaml" }
        Invoke-Checked { kubectl wait -n envoy-gateway-system gateway/shop --for=condition=Programmed --timeout=180s }
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
    }
    "deploy" {
        # A tag of its own for every build. With the same tag Kubernetes sees no difference and starts nothing.
        $tag = "sf25-ordering:" + (Get-Date -Format "yyyyMMdd-HHmmss")
        Invoke-Checked { docker build -q -t $tag $root }
        Invoke-Checked { & $kind load docker-image $tag --name sf25 }
        $manifest = (Get-Content "$root\k8s\ordering.yaml" -Raw -Encoding UTF8) -replace "sf25-ordering:1", $tag
        # What the last version of the file had and this one has not.
        kubectl delete poddisruptionbudget,backendtrafficpolicy --all -n shop --ignore-not-found | Out-Null
        Invoke-Checked { $manifest | kubectl apply -f - }
        Invoke-Checked { kubectl apply -f "$root\k8s\inside.yaml" }
        Invoke-Checked { kubectl rollout status deployment/ordering -n shop --timeout=180s }
    }
    "rollout" {
        Watch-Orders 75 {
            Invoke-Checked { kubectl rollout restart deployment/ordering -n shop }
            Invoke-Checked { kubectl rollout status deployment/ordering -n shop --timeout=150s | Select-Object -Last 1 }
        }
    }
    "drain" {
        # The worst evening: all pods of ordering share one node, and that node is due for maintenance.
        $busiest = kubectl get pods -n shop -l app=ordering -o jsonpath="{range .items[*]}{.spec.nodeName}{'\n'}{end}" | Group-Object | Sort-Object Count -Descending | Select-Object -First 1
        if (-not $busiest) { throw "No pods of ordering found. Is the cluster running? Did you deploy?" }
        Write-Host "$($busiest.Count) pods of ordering are on $($busiest.Name)."
        try {
            Watch-Orders 75 { Invoke-Checked { kubectl drain $busiest.Name --ignore-daemonsets --delete-emptydir-data --timeout=100s | Select-Object -Last 1 } }
        } finally { kubectl uncordon $busiest.Name | Out-Null }
    }
    "down" { & $kind delete cluster --name sf25 --kubeconfig $env:KUBECONFIG }
}
