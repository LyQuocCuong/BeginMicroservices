# Lab 30: a release that stops itself, and a feature that you can switch off without a release.
# Everything runs in the cluster "sf30" on your machine.
#   .\lab.ps1 up                 cluster, Envoy Gateway, Argo Rollouts, Prometheus, flagd, checkout (about 3 minutes the first time)
#   .\lab.ps1 deploy             bring your changes to the cluster: code and k8s/
#   .\lab.ps1 release good       200 customers per second, and a new release. What do they notice?
#   .\lab.ps1 release crash      ... a release that fails 5% of the requests
#   .\lab.ps1 release decline    ... a release that answers 200 to everybody, and refuses good cards
#   .\lab.ps1 release good 40    ... in the night: 40 customers per second
#   .\lab.ps1 undo               back to the release that worked
#   .\lab.ps1 continue -Rate 40  a release is waiting for a human. Go on with it, with 40 customers per second
#   .\lab.ps1 flag 10            the new card check for 10% of the customers, without a release
#   .\lab.ps1 flag 0             the kill switch. How long does it take?
#   .\lab.ps1 customer 7         one customer opens the checkout 40 times. What do they get?
#   .\lab.ps1 look               the state of the release, the weights, the flags
#   .\lab.ps1 down               delete the cluster of this lab, and nothing else
param([Parameter(Mandatory)][ValidateSet("up", "deploy", "release", "undo", "continue", "flag", "customer", "look", "down")][string]$Command, [string]$What, [int]$Rate = 200)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
$shop = "http://127.0.0.1:5400"
$prometheus = "http://127.0.0.1:5401"

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }

# Without output, and without an error when there is nothing to do.
function Invoke-Quietly([string]$line) { cmd /c "$line >nul 2>&1" }

# In start/ checkout is a Deployment, later it is a Rollout.
function Test-Rollout { (Get-Content "$root\k8s\checkout.yaml" -Raw) -match "(?m)^kind: Rollout" }
function Get-Checkout { $json = kubectl get $(if (Test-Rollout) { "rollout" } else { "deployment" }) checkout -n shop --ignore-not-found -o json; if ($json) { $json | Out-String | ConvertFrom-Json } }
function Get-Setting($podTemplate, [string]$name) { ($podTemplate.spec.containers[0].env | Where-Object { $_.name -eq "Release__$name" }).value }

function Publish-Checkout([string]$image, [string]$name, [string]$replaces, [string]$crashes) {
    $manifest = (Get-Content "$root\k8s\checkout.yaml" -Raw -Encoding UTF8) -replace "sf30-checkout:1", $image `
        -replace '(name: Release__Name, value: )"[^"]*"', "`$1`"$name`"" -replace '(name: Release__ReplacesCardCheck, value: )"[^"]*"', "`$1`"$replaces`"" `
        -replace '(name: Release__Crashes, value: )"[^"]*"', "`$1`"$crashes`""
    Invoke-Checked { $manifest | kubectl apply -f - | Out-Null }
}

function Publish-All {
    # A tag of its own for every build. With the same tag Kubernetes sees no difference and starts nothing.
    $tag = "sf30-checkout:" + (Get-Date -Format "yyyyMMdd-HHmmss")
    Invoke-Checked { docker build -q -t $tag $root | Out-Null }
    Invoke-Checked { & $kind load docker-image $tag --name sf30 | Out-Null }
    foreach ($file in "route", "analysis", "flagd", "flags") {
        if (Test-Path "$root\k8s\$file.yaml") {
            if ($file -eq "flags") { Invoke-Checked { kubectl wait --for=condition=Established crd/featureflags.core.openfeature.dev --timeout=30s | Out-Null } }
            Invoke-Checked { kubectl apply -f "$root\k8s\$file.yaml" | Out-Null }
        }
    }
    Invoke-Checked { kubectl rollout status deployment/flagd -n shop --timeout=120s | Out-Null }
    # The kind has changed from Deployment to Rollout: take away the old one, or both answer.
    if (Test-Rollout) { Invoke-Checked { kubectl delete deployment checkout -n shop --ignore-not-found | Out-Null } }
    else { Invoke-Checked { kubectl delete rollout checkout -n shop --ignore-not-found | Out-Null } }
    $now = Get-Checkout
    $name = if ($now) { [string](1 + [int](Get-Setting $now.spec.template "Name")) } else { "1" }
    Publish-Checkout $tag $name "false" "false"
    if (Test-Rollout) {
        # Your own build is not the release that this lab talks about, so it goes to everybody at once.
        Wait-For 20 { (Get-Checkout).status.observedGeneration -ge (Get-Checkout).metadata.generation } "Argo Rollouts does not see the new version."
        Invoke-Rollouts promote checkout --full
        Wait-For 180 { (Get-Checkout).status.phase -eq "Healthy" } "The new version does not become healthy. See: kubectl describe rollout checkout -n shop"
    } else { Invoke-Checked { kubectl rollout status deployment/checkout -n shop --timeout=180s | Out-Null } }
    Write-Host "Release $name is running."
}

function Wait-For([int]$seconds, [scriptblock]$condition, [string]$problem) {
    $until = (Get-Date).AddSeconds($seconds)
    while (-not (& $condition)) { if ((Get-Date) -gt $until) { throw $problem }; Start-Sleep 1 }
}

# The command line tool of Argo Rollouts lives in the pod of its dashboard, so you do not have to install it.
function Invoke-Rollouts { $words = $args; Invoke-Checked { kubectl exec -n argo-rollouts deployment/argo-rollouts-dashboard -- /bin/kubectl-argo-rollouts @words -n shop | Out-Null } }

function Get-Number([string]$query) {
    $answer = Invoke-RestMethod "$prometheus/api/v1/query?query=$([Uri]::EscapeDataString($query))"
    if ($answer.data.result.Count -eq 0 -or $answer.data.result[0].value[1] -eq "NaN") { return $null }
    [double]::Parse($answer.data.result[0].value[1], [Globalization.CultureInfo]::InvariantCulture)
}
function Get-PaidPart([string]$release) { Get-Number "sum(rate(checkout_payments_total{outcome=`"paid`",release=`"$release`"}[30s]))/sum(rate(checkout_payments_total{release=`"$release`"}[30s]))" }
function Get-Percent($number) { if ($null -eq $number) { "-" } else { "{0:0.0}%" -f (100 * $number) } }

function Start-Release([string]$kindOfRelease) {
    $now = Get-Checkout
    if ((Test-Rollout) -and $now.status.phase -ne "Healthy") { throw "The last release is not finished ($($now.status.phase)). Run: .\lab.ps1 undo" }
    $old = Get-Setting $now.spec.template "Name"
    $new = [string](1 + [int]$old)
    Watch-Customers $old $new "Release $old is running, and here comes release $new." {
        Publish-Checkout $now.spec.template.spec.containers[0].image $new ($kindOfRelease -eq "decline").ToString().ToLower() ($kindOfRelease -eq "crash").ToString().ToLower()
    }
}

# Customers pay while something happens to the release, until it has come to an end.
function Watch-Customers([string]$old, [string]$new, [string]$title, [scriptblock]$action) {
    Invoke-Quietly "docker rm -f sf30-load"
    Invoke-Checked { docker run -d --name sf30-load --network kind -v "$root\k6:/k6:ro" -e SHOP=http://sf30-control-plane:30080 -e NEW=$new -e RATE=$Rate grafana/k6:2.4.0 run --quiet /k6/checkout.js | Out-Null }
    try {
        Start-Sleep 15
        Write-Host "$Rate customers per second. $title"
        & $action
        "second  to the new one  errors new  paid old  paid new  state" | Write-Host
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $doneAt = $null
        while ($true) {
            Start-Sleep -Milliseconds ([int](10000 - $watch.ElapsedMilliseconds % 10000))
            $second = [int]$watch.Elapsed.TotalSeconds
            $requests = 'sum(rate(http_server_request_duration_seconds_count{{http_route="/checkout"{0}}}[30s]))'
            $all = Get-Number ($requests -f ""); $toNew = Get-Number ($requests -f ",release=`"$new`"")
            $errors = Get-Number ($requests -f ",release=`"$new`",http_response_status_code=~`"5..`"")
            $now = Get-Checkout
            if (Test-Rollout) { $phase = $now.status.phase; $weight = [int]$now.status.canary.weights.canary.weight; if ($phase -eq "Healthy") { $weight = 100 }; $state = "$phase, weight $weight" }
            else { $phase = if ($now.status.observedGeneration -ge $now.metadata.generation -and $now.status.updatedReplicas -eq $now.spec.replicas -and $now.status.replicas -eq $now.spec.replicas) { "Healthy" } else { "Progressing" }; $state = $phase }
            $part = if ($all) { [double]$toNew / $all }
            $errorPart = if ($toNew) { [double]$errors / $toNew }
            Write-Host ("{0,6}  {1,14}  {2,10}  {3,8}  {4,8}  {5}" -f $second, (Get-Percent $part), (Get-Percent $errorPart), (Get-Percent (Get-PaidPart $old)), (Get-Percent (Get-PaidPart $new)), $state)
            if (-not $doneAt -and $phase -in "Healthy", "Degraded", "Paused" -and $second -gt 8) { $doneAt = $second }
            # A Deployment is "done" when the pods are there. Look at it a little longer.
            if ($doneAt -and $second -ge $doneAt + $(if (Test-Rollout) { 10 } else { 60 })) { break }
            if ($second -gt 600) { throw "Not finished after 10 minutes." }
        }
        if (Test-Rollout) { Show-Verdict }
    } finally {
        Invoke-Quietly "docker kill -s INT sf30-load"
        Invoke-Quietly "docker wait sf30-load"
        $summary = cmd /c "docker logs sf30-load 2>&1" | Where-Object { $_ -match "^SUMMARY" }
        Invoke-Quietly "docker rm -f sf30-load"
    }
    $n = @{}
    [regex]::Matches($summary, "(\w+)=(\d+)") | ForEach-Object { $n[$_.Groups[1].Value] = [int]$_.Groups[2].Value }
    foreach ($which in "old", "new") {
        $sum = $n["${which}_paid"] + $n["${which}_bank"] + $n["${which}_card"] + $n["${which}_error"]
        Write-Host ("Release {0} ({1}): {2} checkouts, {3} paid, {4} errors, {5} good cards refused by us." -f $(if ($which -eq "old") { $old } else { $new }), $which, $sum, $(if ($sum) { "{0:0.0}%" -f (100 * $n["${which}_paid"] / $sum) } else { "-" }), $n["${which}_error"], $n["${which}_card"])
    }
}

function Show-Verdict {
    $now = Get-Checkout
    Write-Host "Argo Rollouts: $($now.status.phase). $($now.status.message)"
    $runs = (kubectl get analysisrun -n shop -l "rollouts-pod-template-hash=$($now.status.currentPodHash)" -o json | Out-String | ConvertFrom-Json).items |
        Where-Object { $_.metadata.annotations."rollout.argoproj.io/revision" -eq $now.metadata.annotations."rollout.argoproj.io/revision" }     # the same version may have been tried before
    foreach ($run in $runs) {
        $results = foreach ($metric in $run.status.metricResults) { $values = $metric.measurements | ForEach-Object { [regex]::Match([string]$_.value, "[-\d.e]+|NaN").Value } | ForEach-Object { if ($_ -match "\d") { "{0:0.###}" -f [double]::Parse($_, [Globalization.CultureInfo]::InvariantCulture) } else { $_ } }; "$($metric.name) $($metric.phase) ($($values -join ', '))" }
        Write-Host "  $($results -join ' | ')"
    }
}

# Percent of the customers that get the new card check. Returns when all pods have heard of it.
function Set-Flag([int]$percent) {
    $patch = "[{`"op`":`"replace`",`"path`":`"/spec/flagSpec/flags/new-card-check/targeting/fractional`",`"value`":[[`"on`",$percent],[`"off`",$(100 - $percent)]]}]" -replace '"', '\"'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    # In the background, because the pods know it before kubectl has ended.
    $kubectl = Start-Process kubectl "patch featureflag checkout -n shop --type=json -p `"$patch`"" -NoNewWindow -PassThru -RedirectStandardOutput "$env:TEMP\sf30-flag.txt"
    $null = $kubectl.Handle                  # without this, PowerShell 5.1 forgets the exit code
    if ($percent -in 0, 100) {
        $wanted = if ($percent) { "new" } else { "current" }
        $lastWrong = 0; $right = 0
        while ($right -lt 60 -or -not $kubectl.HasExited) {
            if ($watch.Elapsed.TotalSeconds -gt 120) { throw "The pods still give the old answer. Does flagd run?" }
            $answer = Invoke-RestMethod "$shop/customers/c$(Get-Random 5000)/card-check"
            if ($answer -eq $wanted) { $right++ } else { $right = 0; $lastWrong = $watch.ElapsedMilliseconds }
        }
        if ($kubectl.ExitCode -ne 0) { throw "kubectl could not change the flag." }
        Write-Host ("The last customer with the old answer: {0:0.0} seconds after the command started." -f ($lastWrong / 1000))
    } else {
        $kubectl.WaitForExit(); if ($kubectl.ExitCode -ne 0) { throw "kubectl could not change the flag." }
        Start-Sleep 2
        $new = @(1..500 | Where-Object { (Invoke-RestMethod "$shop/customers/c$_/card-check") -eq "new" })
        Write-Host "$($new.Count) of the customers 1 to 500 have the new card check now. The first of them: $($new | Select-Object -First 8)"
    }
}

switch ($Command) {
    "up" {
        if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+" -and $_ -notmatch "^sf30-" })
        if ($others.Count -gt 0) { throw "The cluster of another lab is running. Stop it first: docker stop $others" }
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf30")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf30 --kubeconfig $env:KUBECONFIG } }
        Invoke-Checked { helm upgrade --install eg oci://docker.io/envoyproxy/gateway-helm --version v1.10.1 -n envoy-gateway-system --create-namespace --wait --timeout 5m | Out-Null }
        Invoke-Checked { helm upgrade --install argo-rollouts argo-rollouts --repo https://argoproj.github.io/argo-helm --version 2.44.2 -n argo-rollouts --create-namespace -f "$root\k8s\argo-rollouts.yaml" --wait --timeout 5m | Out-Null }
        Invoke-Checked { kubectl create namespace shop --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
        Invoke-Checked { kubectl apply -f "$root\k8s\gateway.yaml" -f "$root\k8s\prometheus.yaml" | Out-Null }
        Invoke-Checked { kubectl rollout status deployment/prometheus -n shop --timeout=180s | Out-Null }
        Publish-All
        Invoke-Checked { kubectl wait -n envoy-gateway-system gateway/shop --for=condition=Programmed --timeout=180s | Out-Null }
        Write-Host "Shop: $shop   Prometheus: $prometheus   Argo Rollouts: http://127.0.0.1:5402/rollouts/shop"
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
    }
    "deploy" { Publish-All }
    "release" {
        if ($What -notin "good", "crash", "decline") { throw "Which release? good, crash or decline" }
        Start-Release $What
    }
    "undo" {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        if (Test-Rollout) {
            # The same thing that a "git revert" does: the description of the old pods comes back.
            $now = Get-Checkout
            $sets = (kubectl get replicaset -n shop -l app=checkout -o json | Out-String | ConvertFrom-Json).items | Sort-Object { [int]$_.metadata.annotations."rollout.argoproj.io/revision" } -Descending
            # A release that has been stopped: back to the pods that serve the customers. One that went through: back to the one before.
            $stable = @($sets | Where-Object { $hash = $_.metadata.labels."rollouts-pod-template-hash"; if ($now.status.phase -eq "Healthy") { $hash -ne $now.status.stableRS } else { $hash -eq $now.status.stableRS } })[0].spec.template
            Publish-Checkout $stable.spec.containers[0].image (Get-Setting $stable "Name") (Get-Setting $stable "ReplacesCardCheck") (Get-Setting $stable "Crashes")
            Start-Sleep 1
            Wait-For 180 { (Get-Checkout).status.phase -eq "Healthy" } "The rollback did not finish."
        } else {
            Invoke-Checked { kubectl rollout undo deployment/checkout -n shop | Out-Null }
            Invoke-Checked { kubectl rollout status deployment/checkout -n shop --timeout=180s | Out-Null }
        }
        Write-Host ("Release {0} again, after {1:0} seconds." -f (Get-Setting (Get-Checkout).spec.template "Name"), $watch.Elapsed.TotalSeconds)
    }
    "continue" {
        $now = Get-Checkout
        if ($now.status.phase -ne "Paused") { throw "No release is waiting ($($now.status.phase))." }
        $stable = (kubectl get replicaset -n shop -l "rollouts-pod-template-hash=$($now.status.stableRS)" -o json | Out-String | ConvertFrom-Json).items[0].spec.template
        $new = Get-Setting $now.spec.template "Name"
        Watch-Customers (Get-Setting $stable "Name") $new "Somebody has decided that release $new goes on." { Invoke-Rollouts promote checkout }
    }
    "flag" {
        if ($What -notmatch "^\d+$" -or [int]$What -gt 100) { throw "How many percent of the customers? 0 to 100" }
        Set-Flag ([int]$What)
    }
    "customer" {
        if (-not $What) { throw "Which customer? For example: .\lab.ps1 customer 7" }
        1..40 | ForEach-Object { $answer = Invoke-WebRequest "$shop/customers/c$What/card-check" -UseBasicParsing; "release $($answer.Headers['X-Release']), $($answer.Content) card check" } |
            Group-Object | Sort-Object Name | ForEach-Object { "{0,3} x {1}" -f $_.Count, $_.Name }
    }
    "look" {
        kubectl get pods -n shop -l app=checkout -L rollouts-pod-template-hash
        if (Test-Rollout) {
            Show-Verdict
            Write-Host "Weights: $(kubectl get httproute checkout -n shop -o jsonpath="{range .spec.rules[0].backendRefs[*]}{.name}={.weight} {end}")"
        }
        foreach ($flag in (kubectl get featureflag checkout -n shop --ignore-not-found -o json | Out-String | ConvertFrom-Json).spec.flagSpec.flags.PSObject.Properties) {
            $on = ($flag.Value.targeting.fractional | Where-Object { $_[0] -eq "on" })[1]
            $end = if (-not $flag.Value.metadata.remove_by) { "Nobody has promised to remove it." }
                   else { $days = [int](([datetime]$flag.Value.metadata.remove_by) - (Get-Date)).TotalDays; "$($flag.Value.metadata.owner) has to remove it $(if ($days -ge 0) { "within $days days" } else { "since $(-$days) days!" })." }
            Write-Host "Flag $($flag.Name): $on% on. $end"
        }
    }
    "down" { Invoke-Checked { & $kind delete cluster --name sf30 --kubeconfig $env:KUBECONFIG } }
}
