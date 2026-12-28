# Lab 28: database accounts that live for two minutes, and customers who do not notice.
# Everything runs in the cluster "sf28" on your machine.
#   .\lab.ps1 up                 cluster, OpenBao, External Secrets, PostgreSQL, both services (about 4 minutes the first time)
#   .\lab.ps1 deploy             bring your changes to the cluster: code, openbao/ and k8s/
#   .\lab.ps1 who                which accounts does the database know, and who is connected?
#   .\lab.ps1 load 150           customers for 150 seconds. How many of them see an error?
#   .\lab.ps1 by-hand            change the shared password the old way, while customers are ordering
#   .\lab.ps1 leak panic         an account has leaked: revoke all accounts of Ordering at once
#   .\lab.ps1 leak calm          ... first a new one, then revoke the old ones
#   .\lab.ps1 thief              what can somebody do who has the account of Ordering?
#   .\lab.ps1 peek               read a Kubernetes Secret straight from the disk of the cluster
#   .\lab.ps1 seal               OpenBao is out of order for 3 minutes. How long does the shop live?
#   .\lab.ps1 down               delete the cluster of this lab, and nothing else
param([Parameter(Mandatory)][ValidateSet("up", "deploy", "who", "load", "by-hand", "leak", "thief", "peek", "seal", "down")][string]$Command, [string]$Argument)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kind = [IO.Path]::GetFullPath("$root\..\..\..\.tools\kind.exe")
$lab = [IO.Path]::GetFullPath("$root\..\.lab")
$env:KUBECONFIG = [IO.Path]::GetFullPath("$root\..\.kubeconfig")
$node = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
$services = "ordering", "catalog"
$leaked = "Summer2019!"                 # the password of the ticket. Half of the company knows it.

# The parameter has an odd name because the block sees it instead of a variable of the caller with the same name.
function Invoke-Checked([scriptblock]$checkedBlock) { & $checkedBlock; if ($LASTEXITCODE -ne 0) { throw "Failed: $checkedBlock" } }

function Write-Text([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text.Replace("`r`n", "`n")) }

function Invoke-Sql([string]$sql) { Invoke-Checked { kubectl exec -n shop deployment/postgres -- psql -U postgres -d shop -q -v ON_ERROR_STOP=1 -c $sql } }

# Runs a script inside of the OpenBao pod. The root token goes there in a file, because arguments are visible in the list of processes.
function Invoke-Bao([string]$script) {
    $token = (Get-Content "$lab\openbao.json" -Raw | ConvertFrom-Json).root_token
    Write-Text "$lab\bao.sh" "set -e`nexport BAO_TOKEN=$token BAO_ADDR=http://127.0.0.1:8200`ncd /tmp`n$script`n"
    Invoke-Checked { cmd /c "kubectl exec -i -n openbao openbao-0 -- sh < ""$lab\bao.sh""" }
}

function Get-SealStatus {
    # Exit code 2 means "sealed", so the text decides.
    $answer = (cmd /c "kubectl exec -n openbao openbao-0 -- bao status -format=json 2>&1") -join "`n"
    if ($answer -match '(?s)\{.*?\n\}') { return $Matches[0] | ConvertFrom-Json }
    return $null
}

function Open-Bao {
    $status = $null
    for ($i = 0; $i -lt 60 -and -not $status; $i++) { $status = Get-SealStatus; if (-not $status) { Start-Sleep 2 } }
    if (-not $status) { throw "OpenBao does not answer." }
    if (-not $status.initialized) {
        # In real life five people get a part of the key each, or a cloud key unseals it (see README).
        $keys = Invoke-Checked { kubectl exec -n openbao openbao-0 -- bao operator init -key-shares=1 -key-threshold=1 -format=json }
        Write-Text "$lab\openbao.json" ($keys -join "`n")
    }
    if (-not $status.initialized -or $status.sealed) {
        $key = (Get-Content "$lab\openbao.json" -Raw | ConvertFrom-Json).unseal_keys_b64[0]
        Invoke-Checked { kubectl exec -n openbao openbao-0 -- bao operator unseal $key | Out-Null }
    }
    Invoke-Checked { kubectl wait -n openbao pod/openbao-0 --for=condition=Ready --timeout=60s | Out-Null }
}

function Publish-Bao {
    # The files of openbao/ go into the pod as one script.
    $script = "mkdir -p /tmp/lab && cd /tmp/lab`n"
    foreach ($file in Get-ChildItem "$root\openbao") { $script += "cat > $($file.Name) <<'END_OF_FILE'`n$((Get-Content $file.FullName -Raw).TrimEnd())`nEND_OF_FILE`n" }
    Invoke-Bao ($script + "sh configure.sh > configure.log 2>&1 || { cat configure.log; exit 1; }")
}

# After an outage External Secrets waits longer and longer before it tries again. This pushes it.
function Update-Accounts {
    foreach ($name in @(Invoke-Checked { kubectl get externalsecret -n shop -o name })) { Invoke-Checked { kubectl annotate $name -n shop "force-sync=$([Guid]::NewGuid())" --overwrite | Out-Null } }
}

function Publish-Shop {
    foreach ($service in $services) {
        Invoke-Checked { docker build -q --build-arg "SERVICE=$((Get-Culture).TextInfo.ToTitleCase($service))" -t "sf28-${service}:local" $root | Out-Null }
    }
    Invoke-Checked { & $kind load docker-image sf28-ordering:local sf28-catalog:local --name sf28 | Out-Null }
    # The shared account is open only as long as somebody still uses it.
    $shared = @(Select-String -Path "$root\k8s\*.yaml" -Pattern '"username":"shop"' -SimpleMatch).Count -gt 0
    if ($shared) { Invoke-Sql "ALTER ROLE shop LOGIN PASSWORD '$leaked'" }
    foreach ($service in $services) { Invoke-Checked { kubectl apply -f "$root\k8s\$service.yaml" | Out-Null } }
    foreach ($service in $services) { Invoke-Checked { kubectl rollout restart -n shop "deployment/$service" | Out-Null } }
    foreach ($service in $services) { Invoke-Checked { kubectl rollout status -n shop "deployment/$service" --timeout=120s | Select-Object -Last 1 } }
    if (-not $shared) {
        Invoke-Sql "ALTER ROLE shop NOLOGIN"
        Write-Host "Nobody uses the shared account any more. It is closed."
    }
}

# Sends customers, does something meanwhile, and counts who has seen an error.
function Measure-Shop([int]$seconds, [int]$burst, [scriptblock]$meanwhile) {
    docker rm -f sf28-load 2>&1 | Out-Null
    $started = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    Invoke-Checked { docker run -d --name sf28-load --network kind -v "$root\k6:/k6:ro" -e "SECONDS=$seconds" -e "BURST=$burst" -e "STARTED=$started" -e ORDERING=http://sf28-control-plane:30001 -e CATALOG=http://sf28-control-plane:30002 grafana/k6:2.4.0 run --quiet /k6/shop.js | Out-Null }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    if ($meanwhile) { & $meanwhile }
    Invoke-Checked { docker wait sf28-load | Out-Null }
    $lines = @(cmd /c "docker logs sf28-load 2>&1")
    docker rm sf28-load | Out-Null
    $summary = $lines | Select-String "SUMMARY (\d+)" | Select-Object -First 1
    if (-not $summary) { $lines | Select-Object -Last 10; throw "k6 did not finish." }
    $requests = [int]$summary.Matches[0].Groups[1].Value
    $failed = @($lines | Select-String 'FAILED (\w+) (\d+) after (\d+)' | ForEach-Object { [pscustomobject]@{ What = $_.Matches[0].Groups[1].Value; Second = [int]$_.Matches[0].Groups[3].Value } })
    Write-Host ("{0} requests, {1} failed ({2:0.0}%)" -f $requests, $failed.Count, (100 * $failed.Count / $requests))
    foreach ($slot in $failed | Group-Object { [math]::Floor($_.Second / 10) * 10 } | Sort-Object { [int]$_.Name }) {
        $what = ($slot.Group | Group-Object What | ForEach-Object { "$($_.Count) $($_.Name)" }) -join ", "
        Write-Host ("  second {0,3} to {1,3}: {2}" -f [int]$slot.Name, ([int]$slot.Name + 9), $what)
    }
}

function Wait-Until([Diagnostics.Stopwatch]$watch, [int]$second) { $left = $second - $watch.Elapsed.TotalSeconds; if ($left -gt 0) { Start-Sleep -Milliseconds ([int](1000 * $left)) } }

function Get-SecretName([string]$service) { Invoke-Checked { kubectl get deployment -n shop $service -o "jsonpath={.spec.template.spec.volumes[0].secret.secretName}" } }

# The account as a thief would find it: in the file system of the service, a log, a crash dump.
function Get-Account([string]$service) {
    $secret = (Invoke-Checked { kubectl get secret -n shop (Get-SecretName $service) -o json }) -join "`n" | ConvertFrom-Json
    [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($secret.data.'account.json')) | ConvertFrom-Json
}

# Tries an account from outside, as a new connection. Nothing stays: it ends with a rollback. Returns the first line of the answer.
function Use-Account($account, [string]$sql) {
    $answer = cmd /c "kubectl exec -n shop deployment/postgres -- psql ""postgresql://$($account.username):$($account.password)@postgres/shop"" -qtA -c ""BEGIN; $sql; ROLLBACK;"" 2>&1"
    "$(@($answer)[0])" -replace '^.*FATAL:\s*', 'refused: ' -replace '^ERROR:\s*', 'refused: '
}

switch ($Command) {
    "up" {
        if (-not (Test-Path $kind)) { throw "Run scripts\get-kind.ps1 first." }
        # Two kind clusters at once use up the inotify instances of the Docker machine, and kube-proxy dies with "too many open files".
        $others = @(docker ps --filter "label=io.x-k8s.kind.cluster" --format "{{.Names}}" | Where-Object { $_ -match "^sf\d+" -and $_ -notmatch "^sf28-" })
        if ($others.Count -gt 0) { throw "The cluster of another lab is running. Stop it first: docker stop $others" }
        New-Item -ItemType Directory -Force $lab | Out-Null
        if (-not (docker ps -aq --filter "label=io.x-k8s.kind.cluster=sf28")) {
            Invoke-Checked { & $kind create cluster --config "$root\k8s\cluster.yaml" --image $node --kubeconfig $env:KUBECONFIG --wait 120s }
        } else { Invoke-Checked { & $kind export kubeconfig --name sf28 --kubeconfig $env:KUBECONFIG } }
        Invoke-Checked { helm upgrade --install openbao openbao --repo https://openbao.github.io/openbao-helm --version 0.30.9 -n openbao --create-namespace --set injector.enabled=false --set server.standalone.enabled=true | Out-Null }
        Invoke-Checked { helm upgrade --install external-secrets external-secrets --repo https://charts.external-secrets.io --version 3.0.0 -n external-secrets --create-namespace --wait --timeout 300s | Out-Null }

        Invoke-Checked { kubectl create namespace shop --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
        if (-not (kubectl get secret -n shop postgres-admin --ignore-not-found)) {
            Invoke-Checked { kubectl create secret generic postgres-admin -n shop "--from-literal=password=$([Guid]::NewGuid().ToString('N'))" | Out-Null }
        }
        Invoke-Checked { kubectl create configmap postgres-init -n shop "--from-file=$root\database\init.sql" --dry-run=client -o yaml | kubectl apply -f - | Out-Null }
        Invoke-Checked { kubectl apply -f "$root\k8s\postgres.yaml" | Out-Null }
        Invoke-Checked { kubectl rollout status -n shop deployment/postgres --timeout=180s | Out-Null }
        Open-Bao
        Publish-Bao
        Update-Accounts
        Publish-Shop
        Write-Host 'For kubectl in this window:  $env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)'
    }
    "deploy" { Publish-Bao; Publish-Shop }
    "who" {
        Invoke-Sql "SELECT r.rolname AS account, to_char(r.rolvaliduntil - now(), 'MI:SS') AS valid_for, count(a.pid) AS connections, string_agg(DISTINCT a.application_name, ', ') AS used_by FROM pg_roles r LEFT JOIN pg_stat_activity a ON a.usename = r.rolname WHERE r.rolcanlogin AND r.rolname <> 'postgres' GROUP BY 1, r.rolvaliduntil ORDER BY r.rolvaliduntil NULLS FIRST"
    }
    "load" { Measure-Shop $(if ($Argument) { [int]$Argument } else { 60 }) 0 }
    "by-hand" {
        # Customers come, the password changes after 10 seconds, and after 30 seconds there is a crowd.
        Measure-Shop 50 30 {
            Wait-Until $watch 10
            Invoke-Sql "ALTER ROLE shop PASSWORD '$([Guid]::NewGuid().ToString('N'))'"
            Write-Host "Second 10: the shared password has been changed."
        }
        Write-Host "Your services do not know the new password. '.\lab.ps1 deploy' brings the old one back."
    }
    "leak" {
        if ($Argument -notin "panic", "calm") { throw "Say how: panic or calm." }
        $stolen = Get-Account ordering
        if ($stolen.username -eq "shop") { throw "Ordering still uses the shared account. OpenBao cannot revoke that one. Try: .\lab.ps1 by-hand" }
        Measure-Shop 75 0 {
            Wait-Until $watch 10
            Write-Host "Second $([int]$watch.Elapsed.TotalSeconds): $($stolen.username) has leaked."
            $refresh = { Invoke-Checked { kubectl annotate externalsecret ordering-database -n shop "force-sync=$([Guid]::NewGuid())" --overwrite | Out-Null } }
            if ($Argument -eq "calm") {
                # Write down what exists now. "-prefix" would also hit the account that comes next.
                Invoke-Bao "bao list -format=yaml sys/leases/lookup/database/creds/ordering | sed 's/^- //' > /tmp/leaked"
                & $refresh
                # Wait until every pod works with a new account. The database knows it best.
                do { Start-Sleep 1; $still = (Invoke-Sql "COPY (SELECT count(*) FROM pg_stat_activity WHERE usename = '$($stolen.username)') TO STDOUT") } while ([int]$still -gt 0 -and $watch.Elapsed.TotalSeconds -lt 60)
                Write-Host "Second $([int]$watch.Elapsed.TotalSeconds): no pod uses it any more."
                Invoke-Bao "while read -r lease; do bao lease revoke -sync database/creds/ordering/`$lease > /dev/null; done < /tmp/leaked"
            } else { Invoke-Bao "bao lease revoke -sync -prefix database/creds/ordering > /dev/null" }
            Write-Host "Second $([int]$watch.Elapsed.TotalSeconds): revoked. The thief gets: $(Use-Account $stolen 'SELECT 1')"
            & $refresh
        }
    }
    "thief" {
        $stolen = Get-Account ordering
        Write-Host "The thief has $($stolen.username)."
        $wishes = [ordered]@{
            "read the orders"        = "SELECT 'yes, ' || count(*) FROM ordering.orders"
            "delete the orders"      = "DELETE FROM ordering.orders; SELECT 'yes'"
            "read the catalog"       = "SELECT 'yes, ' || count(*) FROM catalog.products"
            "make a new superuser"   = "CREATE ROLE thief LOGIN SUPERUSER; SELECT 'yes'"
        }
        foreach ($wish in $wishes.Keys) { Write-Host ("  {0,-22} {1}" -f $wish, (Use-Account $stolen $wishes[$wish])) }
    }
    "peek" {
        # etcd is the database of the cluster. Whoever has its disk or a backup reads this.
        $name = Get-SecretName ordering
        $raw = (cmd /c "kubectl exec -n kube-system etcd-sf28-control-plane -- etcdctl --endpoints=https://127.0.0.1:2379 --cacert=/etc/kubernetes/pki/etcd/ca.crt --cert=/etc/kubernetes/pki/etcd/server.crt --key=/etc/kubernetes/pki/etcd/server.key get --print-value-only /registry/secrets/shop/$name") -join " "
        if ($raw -match '(account\.json|password)[^\x20-\x7E]+([\x20-\x7E]+)') { Write-Host "$name, as it lies on the disk: $($Matches[2])" } else { Write-Host "Nothing readable in $name." }
    }
    "seal" {
        Measure-Shop 170 150 {
            Invoke-Bao "bao operator seal > /dev/null 2>&1"
            Write-Host "Second $([int]$watch.Elapsed.TotalSeconds): OpenBao is sealed. A crowd of customers comes at second 150."
        }
        Open-Bao
        $watch = [Diagnostics.Stopwatch]::StartNew()
        # An account that is still valid and has connections: the shop is out of danger.
        do { Start-Sleep 2; $good = (Invoke-Sql "COPY (SELECT count(DISTINCT application_name) FROM pg_stat_activity a JOIN pg_roles r ON r.rolname = a.usename WHERE r.rolvaliduntil > now()) TO STDOUT") } while ([int]$good -lt 2 -and $watch.Elapsed.TotalSeconds -lt 400)
        Write-Host "OpenBao works again. Both services have a new account after $([int]$watch.Elapsed.TotalSeconds) seconds."
    }
    "down" {
        & $kind delete cluster --name sf28 --kubeconfig $env:KUBECONFIG
        if (Test-Path $lab) { Remove-Item $lab -Recurse -Force }
    }
}
