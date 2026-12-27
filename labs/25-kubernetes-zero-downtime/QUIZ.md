# Lab 25 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** A pod is deleted during a rollout. In which order do the load balancers and the app hear about it?

A) First the app, and the load balancers after the grace period  
B) First the load balancers, and SIGTERM only when all have confirmed  
C) First the app, and the load balancers when its process has ended  
D) At about the same time; nobody waits for the other  

<details><summary>Answer</summary>

**D.** Endpoint removal and the shutdown of the pod start side by side. That is why customers still arrive after SIGTERM.
</details>

**A2.** What is `preStop: sleep 10` for?

A) The new pod gets ten seconds to load its price list  
B) The pod goes on serving until everybody has stopped sending to it  
C) The kubelet waits ten seconds before it reports the pod as deleted  
D) The app gets ten more seconds to finish the orders it has begun  

<details><summary>Answer</summary>

**B.** SIGTERM comes after preStop. During the sleep the app still works normally, and the load balancers have time to hear the news.
</details>

**A3.** An app needs 15 s to finish its work and has a preStop of 10 s. What is the smallest sensible `terminationGracePeriodSeconds`?

A) More than 25 seconds  
B) 10 seconds, since the app has its own timeout  
C) 15 seconds, since preStop is not counted  
D) 5 seconds, the difference of the two  

<details><summary>Answer</summary>

**A.** The grace period includes preStop. When it is over, the kernel kills whatever is still running.
</details>

**A4.** With readiness probe and graceful shutdown but without preStop, 38 orders were lost per release. Which error did they show?

A) `connection refused`  
B) `connection reset by peer`  
C) `500 The price list is not loaded yet`  
D) `OOMKilled`  

<details><summary>Answer</summary>

**A.** The app had already closed its door, but kube-proxy had not yet removed the pod. "Reset" is what an order gets that was cut in the middle.
</details>

**A5.** Customers see `connection reset by peer` for orders that had already begun. What is missing?

A) A higher `maxSurge`  
B) A graceful shutdown that finishes them  
C) A readiness probe  
D) A PodDisruptionBudget  

<details><summary>Answer</summary>

**B.** The process ended while the orders were waiting for the payment provider.
</details>

**A6.** New pods answer `500 The price list is not loaded yet` for a few seconds in every release. What is missing?

A) A retry in Envoy for status 500  
B) A longer grace period for the old pods  
C) A readiness probe that asks whether the price list is loaded  
D) A liveness probe that asks whether the price list is loaded  

<details><summary>Answer</summary>

**C.** Without a readiness probe a pod counts as ready as soon as its container runs.
</details>

**A7.** The liveness probe calls `/health/ready`. Loading the prices takes 6 s, the probe gives up after 3 s. What happens?

A) The pod is moved to another node  
B) The rollout waits 6 s longer for every pod  
C) The container is restarted again and again and never gets ready  
D) The pod gets no traffic for 6 s and then works normally  

<details><summary>Answer</summary>

**C.** Liveness means "restart me". A slow start needs a readiness probe, or a startup probe.
</details>

**A8.** Why should `/health/live` not check the database?

A) A short outage of the database would restart every pod at once  
B) The database cannot answer the kubelet in time  
C) Kubernetes allows only one check per probe  
D) The kubelet has no access to the network of the pod  

<details><summary>Answer</summary>

**A.** A restart repairs nothing in the database, and afterwards all pods start cold at the same moment.
</details>

**A9.** With `minReadySeconds: 5` and a preStop of 10 s, a release with a wrong liveness probe replaced all good pods. Why?

A) A container that was being killed looked ready during preStop  
B) `minReadySeconds` is ignored when a liveness probe exists  
C) The old pods had failed the same liveness probe  
D) `maxUnavailable: 0` allows all pods to be replaced at once  

<details><summary>Answer</summary>

**A.** The kill waits for preStop. In that time the price list was loaded and the pod counted as available. `minReadySeconds` must not be shorter than preStop.
</details>

**A10.** What does `maxUnavailable: 0, maxSurge: 1` mean for a release?

A) One pod at a time is restarted in place  
B) All new pods start, then all old pods go  
C) First one old pod less, then one new pod more  
D) First one new pod more, then one old pod less  

<details><summary>Answer</summary>

**D.** It needs room for one more pod in the cluster, and the capacity never falls below the wanted number.
</details>

**A11.** Three pods run on one node, there is no PodDisruptionBudget, and somebody runs `kubectl drain`. What happens?

A) The drain is refused because the service would be down  
B) All three are evicted together  
C) They are evicted one after the other, as in a rollout  
D) New pods start elsewhere first, then the three leave  

<details><summary>Answer</summary>

**B.** A drain does not know rollouts. Only the budget makes it wait until a replacement is ready.
</details>

**A12.** A service has one replica and a PodDisruptionBudget with `minAvailable: 1`. What is the effect?

A) The node can never be drained  
B) The budget is ignored because there is only one replica  
C) The pod is restarted without downtime  
D) Kubernetes starts a second replica during the drain  

<details><summary>Answer</summary>

**A.** The eviction would always break the budget, so it is always refused. Run two replicas, or accept a short outage.
</details>

**A13.** A container ends with exit code 137. What do you know for sure?

A) The app threw an exception  
B) It was killed with SIGKILL  
C) Its liveness probe failed  
D) It used more memory than its limit  

<details><summary>Answer</summary>

**B.** 137 = 128 + 9. Memory is the most common reason, but the end of the grace period looks the same. The kernel log or the memory metric tells them apart.
</details>

**A14.** In this lab the pod with a limit of 64 MiB showed reason `Error` with 137 instead of `OOMKilled`. What proved that memory was the reason?

A) The event `FailedScheduling`  
B) The log of the app  
C) The log of the kernel on the node  
D) The status of the readiness probe  

<details><summary>Answer</summary>

**C.** SIGKILL leaves the app no time to write anything. `dmesg` on the node named the cgroup and the process.
</details>

**A15.** Which problem does a CPU limit bring that a memory limit does not?

A) It prevents the pod from being evicted  
B) It slows the pod down even when the node is idle  
C) It hides the pod from the scheduler  
D) It kills the container when it is exceeded  

<details><summary>Answer</summary>

**B.** CPU above the limit is throttled. The request is what guarantees a share when the node is busy.
</details>

**A16.** Envoy retries only on `connect-failure`. Why not also on 5xx?

A) Envoy cannot read the status of a POST  
B) Retries on 5xx are not supported by the Gateway API  
C) A 5xx always means that the pod is gone  
D) The order may already have been taken  

<details><summary>Answer</summary>

**D.** When no connection was made, the order never left Envoy. After any other error nobody knows, and a second try may be a second order.
</details>

**A17.** The lab gives every build its own image tag. What goes wrong when the tag stays the same?

A) All pods are deleted at once and started again  
B) Kubernetes sees no change and starts no new pods  
C) Kubernetes refuses the manifest because the tag exists  
D) The old image is deleted from the nodes  

<details><summary>Answer</summary>

**B.** A Deployment reacts to a change of its pod template. The same text is no change.
</details>

**A18.** Envoy Gateway ran with one controller. During a drain, 160 orders were lost although ordering had its budget. Why?

A) The budget of ordering does not count during a drain  
B) The controller forwards the orders, and nobody else could  
C) Envoy stops accepting connections as soon as it loses its controller  
D) It was evicted too, and Envoy worked with an old list of pods  

<details><summary>Answer</summary>

**D.** The controller tells Envoy which pods exist. Traffic goes on without it, but with old news. Everything on the way needs two copies.
</details>

## Part B — From the 📚 links

**B1.** (Pod termination) What can you see in the EndpointSlice for a pod that is terminating but still answers?

A) `ready: false`, `serving: true`, `terminating: true`  
B) The endpoint is removed at once  
C) `ready: false`, `serving: false`, `terminating: true`  
D) `ready: true`, `serving: true`, `terminating: true`  

<details><summary>Answer</summary>

**A.** The tutorial shows exactly this. `ready` is false for a terminating endpoint, and `serving` says whether it still answers.
</details>

**B2.** (Pod lifecycle) What is the default grace period of a pod?

A) 60 seconds  
B) There is none  
C) 30 seconds  
D) 10 seconds  

<details><summary>Answer</summary>

**C.** `terminationGracePeriodSeconds` is 30 unless you change it. 10 seconds is the default of `docker stop`.
</details>

**B3.** (Pod lifecycle) preStop is still running when the grace period ends. What does the kubelet do?

A) It starts the grace period again from zero  
B) It skips SIGKILL for this container  
C) It waits until the hook has finished  
D) It grants a small one-off extension of 2 seconds  

<details><summary>Answer</summary>

**D.** The hook counts against the grace period. For a longer hook you must raise the period itself.
</details>

**B4.** (Deployment) How are the percentages of `maxUnavailable` and `maxSurge` turned into numbers of pods?

A) `maxUnavailable` is rounded up and `maxSurge` down  
B) `maxUnavailable` is rounded down and `maxSurge` up  
C) Both are rounded up  
D) Both are rounded down  

<details><summary>Answer</summary>

**B.** With the default of 25% and three replicas this gives 0 and 1.
</details>

**B5.** (Deployment) What does the controller do when `progressDeadlineSeconds` is exceeded?

A) It reports the condition `ProgressDeadlineExceeded`  
B) It scales the Deployment to zero  
C) It deletes the pods of the new release  
D) It rolls back to the last release  

<details><summary>Answer</summary>

**A.** It only reports. A pipeline or a tool like Argo Rollouts has to act on it.
</details>

**B6.** (Probes) What is a startup probe for?

A) Starting a container only when another one is ready  
B) Replacing the readiness probe during a rollout  
C) Checking the image before the container is started  
D) Containers with a slow first start  

<details><summary>Answer</summary>

**D.** Liveness begins only after the startup probe has succeeded once.
</details>

**B7.** (Disruptions) Which of these does a PodDisruptionBudget limit?

A) The rolling update of a Deployment  
B) The crash of a node  
C) A pod removed with `kubectl delete pod`  
D) An eviction by `kubectl drain`  

<details><summary>Answer</summary>

**D.** Deleting pods bypasses the budget, Deployments use their own strategy, and involuntary disruptions cannot be prevented.
</details>

**B8.** (Manage resources) How are CPU and memory limits enforced?

A) Both by evicting the pod  
B) CPU by restarts, memory by throttling  
C) CPU by throttling, memory by OOM kills  
D) Both by throttling  

<details><summary>Answer</summary>

**C.** The memory limit is enforced reactively: the kernel may kill a container that has exceeded it.
</details>

**B9.** (Virtual IPs) What is the price of a larger `minSyncPeriod` in kube-proxy?

A) Terminating endpoints are never removed  
B) The rules stay out of date for longer  
C) Every single change costs more CPU  
D) Services lose their cluster IP  

<details><summary>Answer</summary>

**B.** More changes are combined, but each one may wait for the full period. The default is 1 s.
</details>

**B10.** (Gateway API) Who typically owns an `HTTPRoute`?

A) The application developer  
B) The infrastructure provider  
C) The cluster operator  
D) The kubelet  

<details><summary>Answer</summary>

**A.** The API is role-oriented: the platform side has GatewayClass and Gateway, the team of the app has the routes.
</details>

**B11.** (Ingress NGINX retirement) What happens to an existing installation after March 2026?

A) It stops accepting traffic  
B) It gets security fixes for one more year  
C) It keeps working but gets no more security fixes  
D) It is converted to the Gateway API automatically  

<details><summary>Answer</summary>

**C.** No releases, no bugfixes, no security updates. That is why this lab starts with the Gateway API.
</details>

**B12.** (Container Apps comparison) When does Microsoft point you to AKS instead of Azure Container Apps?

A) When you want to split traffic between revisions  
B) When you need to scale to zero  
C) When you need the Kubernetes APIs and the control plane  
D) When you have more than one microservice  

<details><summary>Answer</summary>

**C.** Container Apps runs on Kubernetes but gives no direct access to its API. The other three are features of Container Apps.
</details>
