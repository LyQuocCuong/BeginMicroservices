# Lab 27: a pipeline that proves where an image comes from, and a cluster that asks for the proof.
# Everything runs on your machine: cluster "sf27", a registry, and a small monorepo in ..\.lab (ignored by git).
#   .\lab.ps1 up                     cluster, registry, Kyverno, keys, and the first release (about 5 minutes the first time)
#   .\lab.ps1 push "message"         commit src/ and the rest to the monorepo, and run the pipeline
#   .\lab.ps1 policy                 bring policy/images.yaml to the cluster
#   .\lab.ps1 who                    which commit is running, from which branch, and who built it?
#   .\lab.ps1 find Humanizer         which running image contains this package?
#   .\lab.ps1 forge laptop           try to deploy an image that was built on a laptop
#   .\lab.ps1 forge own-key                     ... signed with a key of one's own
#   .\lab.ps1 forge branch                      ... built by the pipeline, from a branch that nobody has reviewed
#   .\lab.ps1 forge elsewhere                   ... from another registry
#   .\lab.ps1 forge init                        ... hidden in an init container of a good pod
#   .\lab.ps1 latest                 what the tag "latest" does, in a namespace without a policy
#   .\lab.ps1 down                   delete cluster, registry and ..\.lab of this lab, and nothing else
param([Parameter(Mandatory)][ValidateSet("up", "push", "policy", "who", "find", "forge", "latest", "down")][string]$Command, [string]$Argument)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
$lab = [IO.Path]::GetFullPath("$root\..\.lab")
$monorepo = "$lab\monorepo"; $keys = "$lab\keys"; $work = "$lab\work"; $deployed = "$lab\deployed"
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
# The tools of a pipeline see its keys. So they are named by digest: a tag can be moved to another image, and has been (README).
$cosign = "ghcr.io/sigstore/cosign/cosign@sha256:14c59b6bf8c81a92558aef3628978860e0ca4997797cff8d1bb363d61266134d"
$trivy = "ghcr.io/aquasecurity/trivy@sha256:6c905f47039ccead7e05e9c452b9a880e02d5a410d7eb6b70fa71fd9f7f54a36"
$registryImage = "registry:3.1.5@sha256:b16f50434f3fc0f545c4b340b166b0d80f229c027859729bff1407396d006586"
$outside = "localhost:22701/shopflow"                 # the registry, seen from your machine
$inside = "registry.localhost:5000/shopflow"          # the same registry, seen from the cluster and the tools

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }

# Windows PowerShell 5.1 turns every line on stderr into an error. The tools write their progress there.
function Invoke-Quiet([scriptblock]$quietBlock) {
    $ErrorActionPreference = "Continue"
    $lines = @(& $quietBlock 2>&1 | ForEach-Object { "$_" })
    if ($LASTEXITCODE -ne 0) { throw ($lines -join "`n") }
}

function Invoke-Cosign([string[]]$arguments) { docker run --rm --network kind -u 0 -v "${keys}:/keys" -v "${work}:/work" -w /keys -e "COSIGN_PASSWORD=$(Get-Content "$keys\password")" $cosign @arguments }

function Write-Text([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text) }

function Sync-Monorepo([string]$message) {
    robocopy $root $monorepo /MIR /XD .git bin obj /NJH /NJS /NDL /NFL /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed" }
    Invoke-Checked { git -C $monorepo add -A }
    git -C $monorepo diff --cached --quiet
    if ($LASTEXITCODE -ne 0) { Invoke-Checked { git -C $monorepo commit -q -m $message } }
}

# Builds from the commit, not from the folder: what is not committed cannot get into the image. Returns the digest.
function New-Image([string]$service, [string]$commit) {
    Invoke-Checked { git -C $monorepo archive --format=tar -o "$work\source.tar" $commit }
    $name = "$outside/${service}:$commit"
    Invoke-Checked { cmd /c "docker build -q --build-arg SERVICE=$service --build-arg COMMIT=$commit -t $name - < ""$work\source.tar""" | Out-Null }
    Push-Image $name
}

function Push-Image([string]$name) {
    Invoke-Quiet { docker push -q $name }
    $digest = Invoke-Checked { docker image inspect $name --format "{{range .RepoDigests}}{{println .}}{{end}}" } | Where-Object { $_ -like "$($name -replace ':[^:/]*$', '')@*" } | Select-Object -First 1
    if (-not $digest) { throw "No digest for $name" }
    ($digest -split "@")[1]
}

function Add-Proof([string]$service, [string]$digest, [string]$repository = $monorepo, [string]$key = "pipeline.key") {
    $image = "$inside/$service@$digest"
    $run = "local-" + (Get-Date -Format "yyyyMMddHHmmss")
    $provenance = Invoke-Checked { dotnet run --no-build --project "$root\src\ShopFlow.Pipeline" -- provenance $repository $service "https://shopflow.example/pipelines/lab.ps1" $run }
    Write-Text "$work\provenance.json" ($provenance -join "`n")
    Invoke-Quiet { docker run --rm --network kind -v "sf24-trivy-cache:/root/.cache" -v "${work}:/work" $trivy image --quiet --insecure --format cyclonedx --output /work/sbom.json $image }
    Invoke-Quiet { Invoke-Cosign "sign", "--key", $key, "--signing-config", "offline.json", $image }
    Invoke-Quiet { Invoke-Cosign "attest", "--key", $key, "--signing-config", "offline.json", "--type", "cyclonedx", "--predicate", "/work/sbom.json", $image }
    Invoke-Quiet { Invoke-Cosign "attest", "--key", $key, "--signing-config", "offline.json", "--type", "slsaprovenance1", "--predicate", "/work/provenance.json", $image }
}

function Get-Manifest([string]$service, [string]$image) { (Get-Content "$root\k8s\service.yaml" -Raw).Replace("__SERVICE__", $service).Replace("__IMAGE__", $image) }

function Invoke-Pipeline {
    Invoke-Checked { dotnet build "$root\src\ShopFlow.Pipeline" -v q | Out-Null }
    $commit = Invoke-Checked { git -C $monorepo rev-parse HEAD }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $ErrorActionPreference = "Continue"
    $answer = dotnet run --no-build --project "$root\src\ShopFlow.Pipeline" -- affected $monorepo $deployed 2>&1 | ForEach-Object { if ($_ -is [Management.Automation.ErrorRecord]) { Write-Host "  $_" } else { $_ } }
    $ErrorActionPreference = "Stop"
    if ($LASTEXITCODE -ne 0) { throw "Could not find out what has changed." }
    foreach ($service in @($answer | ConvertFrom-Json | ForEach-Object { $_ })) {
        $digest = New-Image $service $commit
        # Scanned after the push and before the signature. An image that fails stays in the registry, and no cluster takes it.
        Invoke-Quiet { docker run --rm --network kind -v "sf24-trivy-cache:/root/.cache" $trivy image --quiet --insecure --exit-code 1 --severity "HIGH,CRITICAL" --ignore-unfixed "$inside/$service@$digest" }
        Add-Proof $service $digest
        Write-Text "$work\deploy.yaml" (Get-Manifest $service "$inside/$service@$digest")
        Invoke-Checked { kubectl apply -f "$work\deploy.yaml" | Out-Null }
        Invoke-Checked { kubectl rollout status -n shop "deployment/$service" --timeout=90s | Select-Object -Last 1 }
        # Only now: if something has failed above, the next run compares with the last good release and builds this service again.
        Write-Text "$deployed\$service.json" (@{ image = "$inside/$service@$digest"; commit = $commit } | ConvertTo-Json -Compress)
        Write-Host ("  {0}: commit {1} is running as {2}" -f $service, $commit.Substring(0, 7), $digest.Substring(0, 19))
    }
    Write-Host ("Pipeline: {0:0} s" -f $watch.Elapsed.TotalSeconds)
}

function Set-Policy {
    $key = (Get-Content "$keys\pipeline.pub") -join "`n            "
    Write-Text "$work\policy.yaml" (Get-Content "$root\policy\images.yaml" -Raw).Replace("__PUBLIC_KEY__", $key)
    Invoke-Checked { kubectl apply -f "$work\policy.yaml" }
    # Accepted is not active yet: Kyverno has to compile the policy and to register its webhook.
    Invoke-Checked { kubectl wait imagevalidatingpolicy/shop-images "--for=jsonpath={.status.conditionStatus.ready}=true" --timeout=60s | Out-Null }
    Start-Sleep 3
}

# What the pipeline has said about an image. Only statements with a valid signature come back.
function Get-Statement([string]$image, [string]$type) {
    $ErrorActionPreference = "Continue"
    $lines = @(Invoke-Cosign "verify-attestation", "--key", "pipeline.pub", "--rekor-threshold=0", "--type", $type, $image 2>$null)
    if ($LASTEXITCODE -ne 0) { return $null }
    $payload = ($lines | Where-Object { $_ -like "{*" } | Select-Object -Last 1 | ConvertFrom-Json).payload
    ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($payload)) | ConvertFrom-Json).predicate
}

function Get-RunningImages {
    $pods = (Invoke-Checked { kubectl get pods -n shop -o json }) -join "`n" | ConvertFrom-Json
    # imageID says what is really running. The image in the spec is what somebody has asked for.
    @($pods.items | Where-Object { $_.status.containerStatuses -and -not $_.metadata.deletionTimestamp } | ForEach-Object { $_.status.containerStatuses[0].imageID } | Sort-Object -Unique)
}

# "--dry-run=server" goes through every check of the cluster, and changes nothing.
function Test-Deploy([string]$manifest, [string]$what) {
    Write-Text "$work\forged.yaml" $manifest
    $ErrorActionPreference = "Continue"
    $answer = @(kubectl apply --dry-run=server -f "$work\forged.yaml" 2>&1 | ForEach-Object { "$_" }) -join " "
    if ($LASTEXITCODE -eq 0) { Write-Host "ACCEPTED: $what would be running now."; exit 1 }
    if ($answer -notmatch "Policy shop-images failed: ([^;]*)") { throw $answer }
    Write-Host "Rejected: $($Matches[1])"
}

switch ($Command) {
    "up" {
        if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+-" -and $_ -notmatch "^sf27-" })
        if ($others.Count -gt 0) { throw "The cluster of another lab is running. Stop it first: docker stop $others" }
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf27")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf27 --kubeconfig $env:KUBECONFIG } }
        if (-not (docker ps -aq --filter "name=^sf27-registry$")) {
            # Names that end in ".localhost" may be used without TLS, here and in the tools. A real registry has a certificate.
            Invoke-Checked { docker run -d --name sf27-registry --network kind --network-alias registry.localhost -p 127.0.0.1:22701:5000 $registryImage | Out-Null }
        }
        $hosts = "/etc/containerd/certs.d/registry.localhost:5000"
        Invoke-Checked { docker exec sf27-control-plane mkdir -p $hosts }
        Invoke-Quiet { docker cp "$root\k8s\hosts.toml" "sf27-control-plane:$hosts/hosts.toml" }
        Invoke-Checked { helm upgrade --install kyverno kyverno --repo https://kyverno.github.io/kyverno/ --version 3.10.0 -n kyverno --create-namespace --set backgroundController.enabled=false --set cleanupController.enabled=false --set reportsController.enabled=false --wait --timeout 300s | Out-Null }

        foreach ($folder in $keys, $work, $deployed) { New-Item -ItemType Directory -Force $folder | Out-Null }
        if (-not (Test-Path "$keys\pipeline.key")) {
            # In real life the key is made in a key vault and never leaves it.
            Write-Text "$keys\password" ([Guid]::NewGuid().ToString("N"))
            Invoke-Quiet { Invoke-Cosign "generate-key-pair", "--output-key-prefix", "pipeline" }
            Invoke-Quiet { Invoke-Cosign "signing-config", "create", "--output-file", "/keys/offline.json" }
        }
        if (-not (Test-Path "$monorepo\.git")) {
            Invoke-Checked { git init -q --initial-branch=main $monorepo }
            foreach ($setting in @("user.name", "ShopFlow developer"), @("user.email", "dev@shopflow.example"), @("core.autocrlf", "false"), @("remote.origin.url", "https://git.shopflow.example/shop")) { Invoke-Checked { git -C $monorepo config $setting[0] $setting[1] } }
        }
        Invoke-Checked { kubectl create namespace shop --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
        Invoke-Checked { kubectl label namespace shop images=signed --overwrite | Out-Null }
        Set-Policy
        Sync-Monorepo "First commit"
        Invoke-Pipeline
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
    }
    "push" {
        if (-not $Argument) { throw 'Say what you have changed: .\lab.ps1 push "message"' }
        Sync-Monorepo $Argument
        Invoke-Pipeline
    }
    "policy" { Set-Policy }
    "who" {
        foreach ($image in Get-RunningImages) {
            $provenance = Get-Statement $image slsaprovenance1
            if (-not $provenance) { Write-Host "$image`n  nobody knows"; continue }
            $commit = $provenance.buildDefinition.resolvedDependencies | Select-Object -First 1 | ForEach-Object { $_.digest.gitCommit }
            $workflow = $provenance.buildDefinition.externalParameters.workflow
            Write-Host $image
            Write-Host "  commit : $(if ($commit) { git -C $monorepo log -1 --format='%h "%s", %an' $commit } else { 'not said' })"
            Write-Host "  branch : $(if ($workflow.ref) { "$($workflow.ref) of $($workflow.repository)" } else { 'not said' })"
            Write-Host "  builder: $($provenance.runDetails.builder.id), run $($provenance.runDetails.metadata.invocationId), $($provenance.runDetails.metadata.finishedOn)"
        }
    }
    "find" {
        if (-not $Argument) { throw "Say which package." }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        foreach ($image in Get-RunningImages) {
            $sbom = Get-Statement $image cyclonedx
            if (-not $sbom) { Write-Host "$($image): no list of contents"; continue }
            $found = @($sbom.components | Where-Object { $_.name -like "*$Argument*" } | ForEach-Object { "$($_.name) $($_.version)" } | Sort-Object -Unique)
            Write-Host "$(($image -split '/')[-1].Substring(0, 24)): $(if ($found) { $found -join ', ' } else { '-' })  ($($sbom.components.Count) components)"
        }
        Write-Host ("{0:0.0} s" -f $watch.Elapsed.TotalSeconds)
    }
    "forge" {
        Invoke-Checked { dotnet build "$root\src\ShopFlow.Pipeline" -v q | Out-Null }
        $good = (Get-Content "$deployed\catalog.json" | ConvertFrom-Json).image
        switch ($Argument) {
            { $_ -in "laptop", "own-key" } {
                # From the folder, with whatever happens to be in it.
                Invoke-Checked { docker build -q --build-arg SERVICE=catalog --build-arg COMMIT=hotfix -t "$outside/catalog:$Argument" --label "forged=$Argument" $root | Out-Null }
                $digest = Push-Image "$outside/catalog:$Argument"
                if ($Argument -eq "own-key") {
                    if (-not (Test-Path "$keys\mine.key")) { Invoke-Quiet { Invoke-Cosign "generate-key-pair", "--output-key-prefix", "mine" } }
                    Add-Proof catalog $digest $monorepo mine.key
                }
                Test-Deploy (Get-Manifest catalog "$inside/catalog:$Argument") "An image from a laptop"
            }
            "branch" {
                if (-not (Test-Path "$lab\branch\.git")) { Invoke-Checked { git clone -q $monorepo "$lab\branch" } }
                Invoke-Checked { git -C "$lab\branch" config remote.origin.url https://git.shopflow.example/shop }
                Invoke-Checked { git -C "$lab\branch" checkout -q -B quick-fix }
                Invoke-Checked { docker build -q --build-arg SERVICE=catalog --build-arg COMMIT=quickfix -t "$outside/catalog:branch" --label forged=branch "$lab\branch" | Out-Null }
                Add-Proof catalog (Push-Image "$outside/catalog:branch") "$lab\branch"
                Test-Deploy (Get-Manifest catalog "$inside/catalog:branch") "An image from a branch without a review"
            }
            "elsewhere" { Test-Deploy (Get-Manifest catalog "grafana/k6:2.4.0") "An image from anywhere" }
            "init" { Test-Deploy ((Get-Manifest catalog $good).Replace("      containers:", "      initContainers: [{ name: setup, image: `"grafana/k6:2.4.0`" }]`n      containers:")) "An unsigned init container" }
            default { throw "Say what: laptop, own-key, branch, elsewhere or init." }
        }
    }
    "latest" {
        Invoke-Checked { kubectl create namespace sandbox --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
        foreach ($build in "first", "second") {
            Invoke-Checked { docker build -q --build-arg SERVICE=catalog --build-arg "COMMIT=$build" -t "$outside/latest-demo:latest" $root | Out-Null }
            Push-Image "$outside/latest-demo:latest" | Out-Null
            Invoke-Checked { kubectl run $build -n sandbox --image="$inside/latest-demo:latest" --overrides='{\"spec\":{\"terminationGracePeriodSeconds\":1}}' | Out-Null }
            Invoke-Checked { kubectl wait -n sandbox "pod/$build" --for=condition=Ready --timeout=60s | Out-Null }
        }
        Invoke-Checked { kubectl get pods -n sandbox -o "custom-columns=POD:.metadata.name,ASKED FOR:.spec.containers[0].image,RUNNING:.status.containerStatuses[0].imageID" }
        Invoke-Checked { kubectl delete pods -n sandbox first second --wait=true | Out-Null }
    }
    "down" {
        & $kind delete cluster --name sf27 --kubeconfig $env:KUBECONFIG
        if (docker ps -aq --filter "name=^sf27-registry$") { Invoke-Checked { docker rm -f -v sf27-registry | Out-Null } }
        if (Test-Path $lab) { Remove-Item $lab -Recurse -Force }
    }
}
