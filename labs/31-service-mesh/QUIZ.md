# Lab 31 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The auditors show a card number that they have read on the network. Why did the login of the services (Lab 16) not prevent it?

A) HTTP/2 sends the body before the headers with the token  
B) A token proves who is asking; it does not hide what is said  
C) Tokens of Keycloak are only checked at the gateway of the shop  
D) The token was older than five minutes, so it was not used  

<details><summary>Answer</summary>

**B.** Identity of the caller and encryption of the line are two different things. Lab 16 gave the first one.
</details>

**A2.** What has to change in the C# code of Ordering to encrypt its calls to Payment with Istio ambient?

A) One NuGet package and one line in Program.cs  
B) Nothing  
C) The HttpClient needs a client certificate  
D) The address, from http to https  

<details><summary>Answer</summary>

**B.** ztunnel takes the connection inside the network of the pod. That is the reason to use a mesh for many services in several languages.
</details>

**A3.** A namespace gets the label istio.io/dataplane-mode=ambient. What do you have to restart?

A) All pods of the namespace, so that they get a second container  
B) istiod, because it reads the labels only when it starts  
C) The nodes, one after the other, because of the new network rules  
D) No pod, but the connections that were open before will break  

<details><summary>Answer</summary>

**D.** The pods stay. Their old connections end without a word, so PostgreSQL has to find out by itself (keepalive).
</details>

**A4.** Only the label is there, without a PeerAuthentication. A pod from outside of the mesh calls Payment in plain text. What happens?

A) The call waits until the pod has joined  
B) It gets its answer  
C) ztunnel encrypts the call for it  
D) It is refused, because the label means STRICT  

<details><summary>Answer</summary>

**B.** The default is PERMISSIVE: good for moving in, wrong for an audit. STRICT refuses it.
</details>

**A5.** Where does the mesh take the identity of a service from?

A) From the IP address of its pod  
B) From the service account of its pod  
C) From the name of its Kubernetes service  
D) From the label app of its pod  

<details><summary>Answer</summary>

**B.** The name in the certificate is spiffe://cluster.local/ns/shop/sa/ordering. So each service needs an account of its own.
</details>

**A6.** Which component can decide that Reports may GET /charges/summary, but not POST /refunds?

A) The waypoint, because it reads HTTP  
B) istio-cni, because it sees each packet first  
C) ztunnel, because it runs on every node  
D) istiod, because it knows all of the rules  

<details><summary>Answer</summary>

**A.** ztunnel knows who is connected to whom, and nothing about methods and paths.
</details>

**A7.** A DENY policy for the path /refunds/* is written with a selector for the pods of Payment. What does ztunnel do with it?

A) It sends these calls to the next waypoint in the namespace  
B) It denies every call to Payment, orders too  
C) It rejects the file, and kubectl shows an error  
D) It skips the rule, because it has found nothing to compare  

<details><summary>Answer</summary>

**B.** ztunnel cannot read paths, so "DENY /refunds/*" becomes "DENY". Rules about HTTP need targetRefs and a waypoint.
</details>

**A8.** Payment has a waypoint with good rules. Reports calls the IP address of a pod of Payment. What keeps it out?

A) STRICT, because calls to an address are never encrypted  
B) The waypoint, because all traffic of the namespace goes through it  
C) A policy on the pods that accepts only the identity of the waypoint  
D) The label istio.io/use-waypoint on the service of Payment  

<details><summary>Answer</summary>

**C.** The waypoint works for calls to the service. The address of a pod is a way around it, and ztunnel has to close it.
</details>

**A9.** What does ztunnel in front of Payment see as the caller, after Payment got a waypoint?

A) The gateway of the shop  
B) Nobody, the call is anonymous  
C) The waypoint  
D) Ordering  

<details><summary>Answer</summary>

**C.** A waypoint does not play the role of the caller. So rules about the caller belong to the waypoint.
</details>

**A10.** Ordering tries a call up to 3 times. Somebody adds "attempts: 2" in the mesh. The bank is down. How many calls does Payment get for one order?

A) 6  
B) 3  
C) 9  
D) 5  

<details><summary>Answer</summary>

**C.** One call and two repeats in the mesh are 3, for each of the 3 attempts of Ordering. Repeat in one place only.
</details>

**A11.** Why does the lab keep the retry in Ordering and not in the mesh?

A) Ordering knows that this call has an id and may be repeated  
B) The mesh would need a new certificate for each attempt  
C) Polly needs less CPU time for a retry than Envoy does  
D) A waypoint can only repeat calls that were made with GET  

<details><summary>Answer</summary>

**A.** A proxy sees a PUT or a POST. Whether a second one costs the customer money is knowledge of the application.
</details>

**A12.** A pod of another team is started with serviceAccountName: ordering. What does Payment think?

A) That it is Ordering  
B) That it is Ordering only if it runs on the same node  
C) That it is a stranger, because the image is different  
D) That it is a stranger, because the label app is missing  

<details><summary>Answer</summary>

**A.** The service account is the identity. Who may create pods in the namespace may be anybody in it. That is a matter of RBAC.
</details>

**A13.** istiod is down for ten minutes. What stops working first?

A) Only calls through a waypoint are refused  
B) Encryption goes off, and calls go on in plain text  
C) New pods, because they have no network  
D) All calls between the services stop at once  

<details><summary>Answer</summary>

**C.** The proxies keep their certificates and rules. A new pod gets no identity, and still says Ready, because health checks go around the mesh.
</details>

**A14.** What is the price of the ambient mode compared with sidecars when something breaks?

A) Every pod has a proxy of its own that has to be restarted  
B) A broken waypoint takes down all of the nodes in the cluster  
C) One ztunnel serves all pods of a node, so all of them notice it  
D) Without istiod no ztunnel can hold an open connection  

<details><summary>Answer</summary>

**C.** Fewer proxies, but each one matters more. Updating ztunnel is work on a node, not on one service.
</details>

**A15.** Why are PostgreSQL connections encrypted too, although nobody has touched the database?

A) PostgreSQL gets its certificate from istiod  
B) The waypoint translates SQL into HTTP/2  
C) ztunnel carries any TCP connection  
D) Npgsql asks for TLS when it sees a mesh  

<details><summary>Answer</summary>

**C.** A library for HTTP calls would leave the database, Kafka and Redis in plain text.
</details>

**A16.** After STRICT the front door of the shop is closed: customers get no answer. What was forgotten?

A) The gateway must run in the same namespace as Ordering  
B) The customers need a client certificate from istiod  
C) The gateway has to speak the language of the mesh too  
D) STRICT does not work together with the Gateway API  

<details><summary>Answer</summary>

**C.** A gateway outside of the mesh is a stranger with plain text. In the lab the gateway of Istio has an identity, and Ordering accepts it.
</details>

**A17.** A rule contains the principal .../sa/orderng, without the second e. What does Istio say?

A) The rule is used for all accounts that look like it  
B) kubectl refuses the file with an error  
C) istiod restarts and ignores the whole file  
D) Nothing, and Ordering is locked out  

<details><summary>Answer</summary>

**D.** A name that does not exist is a valid name. That is why the lab has a test that compares the rules with the accounts.
</details>

**A18.** Three services, all C#, one team, and the auditors want encryption. What is the better first step?

A) A mesh with sidecars, because it is older and better known  
B) Nothing, because a private network counts as encrypted  
C) A mesh with a waypoint for each of the three services  
D) TLS in the app or in the platform below, and no mesh yet  

<details><summary>Answer</summary>

**D.** A mesh is one more system to upgrade every few months. It pays off with many services, several languages, or rules about who may call whom.
</details>

## Part B — From the 📚 links

**B1.** (Sidecar or ambient?) Which statement about keys is right?

A) In ambient mode each pod stores the keys of all pods on its node  
B) With sidecars the node agent has the keys of all workloads  
C) In both modes the keys are stored as a Kubernetes secret of the namespace  
D) A taken over app container with a sidecar gives access to the keys of the mesh, with ambient it does not  

<details><summary>Answer</summary>

**D.** With a sidecar the keys are in the same pod. In ambient mode ztunnel has them, for the workloads on its node.
</details>

**B2.** (Sidecar or ambient?) What is listed as not yet implemented in ambient mode?

A) Authorization by identity  
B) Multi-cluster installations  
C) Services that speak first, like MySQL  
D) Kubernetes jobs  

<details><summary>Answer</summary>

**B.** Multi-cluster, multi-network, virtual machines and sidecar-to-waypoint are on that list.
</details>

**B3.** (Layer 4 policy) Which mode of PeerAuthentication is ignored in ambient mode?

A) STRICT  
B) UNSET  
C) PERMISSIVE  
D) DISABLE  

<details><summary>Answer</summary>

**D.** HBONE implies mTLS, so it cannot be switched off for a workload in the mesh.
</details>

**B4.** (Layer 4 policy) An ALLOW policy with a method is given to ztunnel. What is the result?

A) Only the method is ignored  
B) The policy is moved to a waypoint  
C) The traffic is denied  
D) The traffic is allowed  

<details><summary>Answer</summary>

**C.** The rule is skipped, so nothing matches, and an ALLOW policy without a match denies.
</details>

**B5.** (Waypoint proxies) The label istio.io/use-waypoint names a waypoint that does not exist. What does ztunnel do?

A) It sends the traffic to the gateway of the cluster  
B) It sends the traffic directly to the destination  
C) It refuses the traffic until the waypoint is there  
D) It creates a waypoint with the default settings  

<details><summary>Answer</summary>

**B.** The label is an intention, no guarantee. If the rules of the waypoint matter, allow only the identity of the waypoint.
</details>

**B6.** (Waypoint proxies) Which traffic does a waypoint handle by default?

A) Traffic to pod addresses  
B) Traffic to services  
C) Traffic to both of them  
D) Traffic that leaves the cluster  

<details><summary>Answer</summary>

**B.** The label istio.io/waypoint-for can change it to workload, all or none.
</details>

**B7.** (Security best practices) What does mutual TLS alone not give you?

A) Authorization: anybody with a valid certificate still gets in  
B) Encryption: only the headers are hidden from others  
C) Rotation: the certificates have to be renewed by hand  
D) Authentication: you do not know who is on the other side  

<details><summary>Answer</summary>

**A.** That is why STRICT and a list of who may call whom belong together.
</details>

**B8.** (Security best practices) Which pattern for authorization policies is called safer?

A) ALLOW with positive matches such as paths  
B) ALLOW with negative matches such as notPaths  
C) AUDIT first, and DENY after a week without findings  
D) DENY with positive matches such as paths  

<details><summary>Answer</summary>

**A.** When something does not match as expected, the result is a 403 and not a bypass.
</details>

**B9.** (Security best practices) A DENY rule names /data/secret. How may somebody get around it?

A) With /data//secret, if the app treats it as the same path  
B) With a request that is longer than 64 KB in the body  
C) With HTTP/1.1, because policies are made for HTTP/2  
D) With a second header that is called Host  

<details><summary>Answer</summary>

**A.** The proxy and the application may understand a path differently. This is the subject of path normalization.
</details>

**B10.** (HBONE) Which three standards does HBONE put together?

A) gRPC, WebSocket and JSON Web Tokens  
B) HTTP/3, QUIC and mutual TLS  
C) IPsec, VXLAN and HTTP CONNECT  
D) HTTP/2, HTTP CONNECT and mutual TLS  

<details><summary>Answer</summary>

**D.** CONNECT opens the tunnel, TLS protects it, HTTP/2 carries many connections in it. The port is 15008.
</details>

**B11.** (Traffic management) The app has a timeout of 2 seconds, the mesh 3 seconds and one retry. What happens?

A) The mesh changes the timeout of the app to 3 seconds  
B) The app waits 6 seconds, because both timeouts are added  
C) Istio refuses the configuration with a warning  
D) The app gives up first, so the settings of the mesh have no effect  

<details><summary>Answer</summary>

**D.** Both work independently and do not know about each other. Decide in which place a rule lives.
</details>

**B12.** (What is a service mesh? by Buoyant) Who does not need to care much about the mesh, according to the author?

A) A developer who writes only business logic  
B) A platform team that runs Kubernetes  
C) A team that owns the security of the cluster  
D) A platform team with many microservices  

<details><summary>Answer</summary>

**A.** The mesh is a tool for the platform. For the developer it should, in the best case, change nothing.
</details>
