# The cluster of Lab 26: Argo CD, a small Git server, and two environments, "staging" and "production".
# It has a kubeconfig of its own; your other clusters and your current kubectl context are not touched.
#   .\lab.ps1 up                        cluster, Git server, Argo CD, both environments (about 5 minutes the first time)
#   .\lab.ps1 publish                   commit deploy/ to the deploy repository, as a merged pull request would
#   .\lab.ps1 release 2.0 staging       build ordering 2.0 and release it while customers keep ordering
#   .\lab.ps1 promote                   bring the image of staging to production, while customers keep ordering
#   .\lab.ps1 rollback staging          git revert of the last release, while customers keep ordering
#   .\lab.ps1 status                    what Argo CD thinks
#   .\lab.ps1 reset staging             back to release 1.0 and an EMPTY database, to try again
#   .\lab.ps1 down                      delete this cluster, and only this one
param([Parameter(Mandatory)][ValidateSet("up", "publish", "release", "promote", "rollback", "status", "reset", "down")][string]$Command,
    [string]$First, [string]$Second)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
$repo = [IO.Path]::GetFullPath("$root\..\.deploy-repo")
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
$argocd = "https://raw.githubusercontent.com/argoproj/argo-cd/v3.6.7/manifests/install.yaml"
$ports = @{ staging = 30003; production = 30004 }
if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }

function Assert-Environment([string]$name) { if (-not $ports.ContainsKey($name)) { throw "Say which environment: staging or production." } }

function New-Image([string]$service, [string]$release, [string]$tag) {
    Invoke-Checked { docker build -q --build-arg "SERVICE=$service" --build-arg "RELEASE=$release" -t "shopflow/$($service.ToLower()):$tag" $root | Out-Null }
    Invoke-Checked { & $kind load docker-image "shopflow/$($service.ToLower()):$tag" --name sf26 }
}

# Plays the webhook that GitHub would send. Without it Argo CD looks for new commits every two to three minutes.
function Send-Webhook([string[]]$apps) {
    foreach ($app in $apps) { Invoke-Checked { kubectl annotate application $app -n argocd argocd.argoproj.io/refresh=normal --overwrite | Out-Null } }
}

function Push-Commit([string]$message) {
    Invoke-Checked { git -C $repo add -A }
    git -C $repo diff --cached --quiet
    if ($LASTEXITCODE -eq 0) { Write-Host "Nothing has changed."; return }
    Invoke-Checked { git -C $repo commit -q -m $message }
    Invoke-Checked { git -C $repo push -q origin main }
    Write-Host "Pushed: $message"
}

function Get-App([string]$app) {
    $json = kubectl get application $app -n argocd -o json
    if ($LASTEXITCODE -ne 0) { throw "There is no application $app." }
    ($json -join "`n") | ConvertFrom-Json
}

# Waits until Argo CD has brought the newest commit to the cluster, or has given up.
function Wait-App([string]$app, [int]$seconds = 150, [switch]$letItRetry) {
    $commit = Invoke-Checked { git -C $repo rev-parse HEAD }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $seconds) {
        $now = Get-App $app
        $operation = $now.status.operationState
        if ($now.status.sync.revision -eq $commit -and $now.status.sync.status -eq "Synced" -and $now.status.health.status -eq "Healthy" -and $operation.phase -eq "Succeeded") {
            Write-Host ("{0}: Synced and Healthy after {1:0} s." -f $app, $watch.Elapsed.TotalSeconds); return
        }
        if (-not $letItRetry -and $operation.operation.sync.revision -eq $commit -and ($operation.phase -in "Failed", "Error" -or $operation.retryCount -gt 0)) { throw "${app}: $($operation.phase): $($operation.message)" }
        Start-Sleep 1
    }
    throw "${app}: not ready after $seconds s. Sync: $($now.status.sync.status), health: $($now.status.health.status), operation: $($operation.phase) $($operation.message)"
}

function Watch-Orders([string]$environment, [int]$seconds, [scriptblock]$event) {
    Invoke-Checked { kubectl get deployment ordering -n $environment | Out-Null }
    Write-Host "30 customers a second order in $environment and look at their order..."
    $load = Start-Job -ArgumentList $root, $seconds, "http://sf26-control-plane:$($ports[$environment])" {
        param($root, $seconds, $shop)
        docker run --rm --network kind -v "$root\k6:/k6:ro" -e "DURATION=${seconds}s" -e "SHOP=$shop" grafana/k6:2.4.0 run --quiet /k6/orders.js 2>&1 | ForEach-Object { "$_" }
    }
    Start-Sleep 5
    $problem = $null
    try { & $event } catch { $problem = $_ }
    $lines = @($load | Wait-Job | Receive-Job)
    Remove-Job $load
    $summary = @($lines | Where-Object { $_ -match "SUMMARY (\d+) (\d+)" })
    if ($summary.Count -eq 0) { $lines | Select-Object -Last 15; throw "k6 did not finish." }
    $null = $summary[0] -match "SUMMARY (\d+) (\d+)"
    $total = [int]$Matches[1]; $dropped = [int]$Matches[2]
    $bad = @($lines | ForEach-Object { if ($_ -match 'msg="?((order|look) \| [^"]*)') { $Matches[1].Trim() } })
    $bad | Group-Object | Sort-Object Count -Descending | ForEach-Object { "{0,6} x {1}" -f $_.Count, $_.Name }
    "Customers: $total, with an error: $($bad.Count) ({0:0.0}%), never sent: $dropped" -f (100 * $bad.Count / $total)
    if ($problem) { throw $problem }
    if ($bad.Count -gt 0 -or $dropped -gt 0) { exit 1 }
}

function Set-Release([string]$environment, [string]$tag) {
    [IO.File]::WriteAllText("$repo\envs\$environment\ordering\version.yaml", "image: { tag: `"$tag`" }`n")
}

function Publish-Deploy {
    # version.yaml belongs to the pipeline (release, promote, rollback). Everything else belongs to people.
    robocopy "$root\deploy" $repo /MIR /XD .git /XF version.yaml /NJH /NJS /NDL /NFL /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed" }
    foreach ($folder in Get-ChildItem "$root\deploy\envs\*\*" -Directory) {
        $target = Join-Path $repo $folder.FullName.Substring("$root\deploy\".Length)
        if (-not (Test-Path "$target\version.yaml")) { Copy-Item "$($folder.FullName)\version.yaml" "$target\version.yaml" }
    }
    foreach ($folder in Get-ChildItem "$repo\envs\*\*" -Directory) {
        if (-not (Test-Path (Join-Path "$root\deploy" $folder.FullName.Substring("$repo\".Length)))) { Remove-Item $folder.FullName -Recurse }
    }
    Push-Commit "Change the way we deploy"
}

switch ($Command) {
    "up" {
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+-" -and $_ -notmatch "^sf26-" })
        if ($others.Count -gt 0) { throw "The cluster of another lab is running. Stop it first: docker stop $others" }
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf26")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf26 --kubeconfig $env:KUBECONFIG } }
        New-Image Ordering 1.0 1.0
        New-Image Catalog 1.0 1.0

        foreach ($name in "git", "argocd", "staging", "production") {
            Invoke-Checked { kubectl create namespace $name --dry-run=client -o yaml | kubectl apply -f - }
        }
        foreach ($name in "staging", "production") {
            # Secrets do not belong into Git. Lab 28 finds a better home for them than this script.
            if (kubectl get secret database -n $name --ignore-not-found) { continue }
            $password = [Guid]::NewGuid().ToString("N")
            Invoke-Checked { kubectl create secret generic database -n $name "--from-literal=password=$password" "--from-literal=connection=Host=postgres;Database=shop;Username=postgres;Password=$password" }
        }
        Invoke-Checked { kubectl apply -f "$root\k8s\git-server.yaml" }
        Invoke-Checked { kubectl apply -n argocd --server-side -f $argocd | Out-Null }
        # Single sign-on and notifications are not used here. The web page comes without TLS, on your machine only.
        Invoke-Checked { kubectl scale -n argocd deployment/argocd-dex-server deployment/argocd-notifications-controller --replicas=0 }
        Invoke-Checked { kubectl apply -f "$root\k8s\argocd.yaml" --server-side --force-conflicts }
        Invoke-Checked { kubectl rollout restart -n argocd deployment/argocd-server }
        foreach ($name in "git/deployment/git-server", "argocd/deployment/argocd-repo-server", "argocd/deployment/argocd-server", "argocd/deployment/argocd-applicationset-controller", "argocd/statefulset/argocd-application-controller") {
            $namespace, $workload = $name -split "/", 2
            Invoke-Checked { kubectl rollout status -n $namespace $workload --timeout=300s | Select-Object -Last 1 }
        }

        if (-not (Test-Path "$repo\.git")) {
            Invoke-Checked { git init -q --initial-branch=main $repo }
            # sendpack.sideband: Git for Windows waits for ever when it pushes to git:// with it.
            foreach ($setting in @("user.name", "ShopFlow pipeline"), @("user.email", "pipeline@shopflow.example"), @("core.autocrlf", "false"), @("sendpack.sideband", "false")) { Invoke-Checked { git -C $repo config $setting[0] $setting[1] } }
            Invoke-Checked { git -C $repo remote add origin git://127.0.0.1:22601/deploy.git }
        }
        Publish-Deploy
        Invoke-Checked { git -C $repo push -q origin main }
        Invoke-Checked { kubectl apply -f "$root\deploy\argocd\root.yaml" }
        $apps = "database-staging", "database-production", "catalog-staging", "catalog-production", "ordering-staging", "ordering-production"
        $watch = [Diagnostics.Stopwatch]::StartNew()
        while (@(kubectl get applications -n argocd -o name).Count -lt 7) { if ($watch.Elapsed.TotalSeconds -gt 90) { throw "Argo CD did not create the applications." }; Start-Sleep 2 }
        # At the very first start ordering may be faster than its database. Argo CD tries again.
        foreach ($app in $apps) { Wait-App $app 240 -letItRetry }
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
        Write-Host "Argo CD: http://localhost:22602  (user admin, password: see the README)"
    }
    "publish" {
        Publish-Deploy
        Send-Webhook root
        Start-Sleep 5
        Invoke-Checked { kubectl annotate applicationset --all -n argocd argocd.argoproj.io/application-set-refresh=true --overwrite | Out-Null }
        Wait-App root
        $apps = @(kubectl get applications -n argocd -o name | ForEach-Object { $_ -replace ".*/", "" } | Where-Object { $_ -ne "root" })
        Send-Webhook $apps
        foreach ($app in $apps) { Wait-App $app -letItRetry }
    }
    "release" {
        if ($First -notmatch "^\d+\.\d+$") { throw "Say which release, for example: .\lab.ps1 release 2.0 staging" }
        Assert-Environment $Second
        # A new tag for every build. The same tag twice, and nobody knows what is running.
        $tag = "$First-" + (Get-Date -Format "yyyyMMddHHmmss")
        New-Image Ordering $First $tag
        Watch-Orders $Second 75 { Set-Release $Second $tag; Push-Commit "Release ordering $tag to $Second"; Send-Webhook "ordering-$Second"; Wait-App "ordering-$Second" }
    }
    "promote" {
        Watch-Orders production 75 {
            Copy-Item "$repo\envs\staging\ordering\version.yaml" "$repo\envs\production\ordering\version.yaml"
            Push-Commit "Promote ordering from staging to production"; Send-Webhook ordering-production; Wait-App ordering-production
        }
    }
    "rollback" {
        Assert-Environment $First
        $commit = Invoke-Checked { git -C $repo log -1 --format=%H -- "envs/$First/ordering/version.yaml" }
        Watch-Orders $First 75 {
            Invoke-Checked { git -C $repo revert --no-edit $commit | Out-Null }
            Invoke-Checked { git -C $repo push -q origin main }
            Invoke-Checked { git -C $repo log -1 --format="Pushed: %s" }
            Send-Webhook "ordering-$First"; Wait-App "ordering-$First"
        }
    }
    "status" {
        Invoke-Checked { kubectl get applications -n argocd }
        Invoke-Checked { kubectl get deployments -A -l app -o custom-columns=NAMESPACE:.metadata.namespace,NAME:.metadata.name,IMAGE:.spec.template.spec.containers[0].image,WANTED:.spec.replicas,READY:.status.readyReplicas }
    }
    "reset" {
        Assert-Environment $First
        foreach ($sql in "DROP DATABASE IF EXISTS shop WITH (FORCE)", "CREATE DATABASE shop") { Invoke-Checked { kubectl exec -n $First deployment/postgres -- psql -q -U postgres -c $sql } }
        Set-Release $First "1.0"
        # Even if 1.0 is running already: the empty database needs its tables.
        [IO.File]::WriteAllText("$repo\envs\$First\RESET", (Get-Date -Format o) + "`n")
        Push-Commit "Start again with 1.0 and an empty database in $First"
        Invoke-Checked { kubectl patch application "ordering-$First" -n argocd --type merge -p '{\"operation\":{\"sync\":{\"revision\":\"main\"}}}' | Out-Null }
        Start-Sleep 2
        Wait-App "ordering-$First"
    }
    "down" { & $kind delete cluster --name sf26 --kubeconfig $env:KUBECONFIG; if (Test-Path $repo) { Remove-Item $repo -Recurse -Force } }
}
