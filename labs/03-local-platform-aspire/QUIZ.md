# Lab 03 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** An orchestrator sees a failing **liveness** probe. What does it do?

A) It removes the instance from the load balancer and leaves it running  
B) It scales the service out by one more instance  
C) It alerts the on-call engineer and waits for a decision  
D) It restarts the instance  

<details><summary>Answer</summary>

**D.** Liveness means "this process is beyond repair". Taking the instance out of the load balancer is the reaction to a failing readiness probe.
</details>

**A2.** PostgreSQL is down for two minutes. What should Ordering answer in this lab?

A) live 503, ready 503  
B) live 200, ready 503  
C) live 503, ready 200  
D) live 200, ready 200  

<details><summary>Answer</summary>

**B.** The process is fine (restarting it repairs nothing), but it cannot do its work. Measured in the lab with a stopped container.
</details>

**A3.** What does `Predicate = _ => false` do on the live endpoint?

A) It runs every check but hides the failed ones from the reply  
B) It disables the endpoint outside Development  
C) It runs no check, so answering at all means healthy  
D) It makes the endpoint always report Unhealthy  

<details><summary>Answer</summary>

**C.** The predicate selects which registered checks run. With none selected the result is Healthy as long as the process can respond.
</details>

**A4.** Catalog's liveness asks Inventory; Ordering's liveness asks Catalog. Inventory dies. How many of the three services are restarted?

A) 3  
B) 0  
C) 2  
D) 1  

<details><summary>Answer</summary>

**A.** The failure travels transitively: Inventory, then Catalog, then Ordering. With process-only liveness it is 1.
</details>

**A5.** Why does Ordering's **readiness** not check Inventory either?

A) Ordering can still serve requests that do not need Inventory  
B) Readiness checks may only contain synchronous code  
C) Inventory's address is unknown until the first order arrives  
D) ASP.NET Core forbids HTTP calls inside a health check  

<details><summary>Answer</summary>

**A.** Existing orders can still be read. "Not ready" would switch off the part that works; the failing request gets a 503 instead.
</details>

**A6.** Which question best decides whether a check belongs in liveness?

A) Does the check finish in under one second?  
B) Would restarting this process fix it?  
C) Has this dependency failed in the last month?  
D) Is this dependency important to the business?  

<details><summary>Answer</summary>

**B.** A restart is the only thing a failed liveness probe causes, so it must be a cure for the condition being checked.
</details>

**A7.** The database is not reachable when a service starts. What does the ShopFlow standard do?

A) The service starts and reports "ready", because the process is fine  
B) The service blocks in `Program.cs` until the database answers  
C) The service exits with an error, so that the orchestrator restarts it  
D) The service starts, reports "not ready" and keeps retrying  

<details><summary>Answer</summary>

**D.** Exiting produces a restart loop for a fault that is not the service's own.
</details>

**A8.** Which of these belongs in `ShopFlow.ServiceDefaults`?

A) The OpenTelemetry set-up  
B) A generic repository over every service's tables  
C) The rule that a quantity must be positive  
D) The `Order` record, since three services mention orders  

<details><summary>Answer</summary>

**A.** Only technical, cross-cutting and slowly changing code. Domain types and rules couple the teams that share them.
</details>

**A9.** Ordering declares its own `ProductReply(decimal Price)` instead of referencing a `Catalog.Models` package. Why?

A) Records cannot be shared between two assemblies in .NET  
B) JSON deserialization needs a private type  
C) A few repeated lines are cheaper than releasing in lockstep  
D) It makes the HTTP call to Catalog faster  

<details><summary>Answer</summary>

**C.** Ordering depends only on the field it reads. A shared model package would make both teams upgrade together.
</details>

**A10.** What is a clear sign that a shared library has become a burden?

A) It contains extension methods for the host builder  
B) It is referenced by more than three services  
C) It has more than one hundred lines of code  
D) Changing it means redeploying every service together  

<details><summary>Answer</summary>

**D.** Size and number of users are not the problem. Losing independent deployment is.
</details>

**A11.** Where does the real address behind `http://catalog` come from in this lab?

A) Configuration: `services__catalog__http__0`  
B) A DNS record that Aspire adds to the Windows hosts file  
C) A constant in the `CatalogClient` class  
D) A broadcast on the local network at start-up  

<details><summary>Answer</summary>

**A.** The AppHost injects the variable through `WithReference(catalog)`, and the service discovery handler replaces the name.
</details>

**A12.** What does `WithReference(database, connectionName: "database")` give the service?

A) A project reference to Npgsql  
B) A guarantee that the database is up before the service starts  
C) A database user limited to its own tables  
D) The environment variable `ConnectionStrings__database`  

<details><summary>Answer</summary>

**D.** It injects configuration only. Waiting is `WaitFor`; separate database accounts come in Lab 28.
</details>

**A13.** Why does Ordering not `WaitFor(inventory)` in the AppHost?

A) Inventory has no health endpoint that the AppHost could use  
B) It would make Inventory wait for Ordering in return  
C) `WaitFor` works with containers but not with projects  
D) Production gives no such order, so order bugs should show up locally  

<details><summary>Answer</summary>

**D.** Services must survive a neighbour that starts late. Hiding that on the laptop postpones the surprise.
</details>

**A14.** In the lab's measurements, how did the AppHost compare with a hand-written script?

A) It was equally fast, but needed Docker  
B) It was faster to start, and needed 1 command instead of 7  
C) It was slower to start and needed more configuration values  
D) It was slower to start, but needed 1 command instead of 7  

<details><summary>Answer</summary>

**D.** 10.8–17.8 s against 3.4–4.1 s. The gain is fewer steps that people can get wrong, not machine time.
</details>

**A15.** Why are `/health/*` requests left out of the request log?

A) The orchestrator reads the log and would react twice  
B) Probes arrive every few seconds and bury the useful lines  
C) HTTP logging cannot handle responses without a body  
D) Health responses may contain connection strings  

<details><summary>Answer</summary>

**B.** Noise costs money and attention. The probe result is visible to the orchestrator anyway.
</details>

**A16.** The call that reserves stock **times out**. What does Ordering know?

A) The stock was taken, because the request was sent  
B) Inventory has rolled its transaction back  
C) Nothing certain: the stock may or may not be taken  
D) The stock was not taken, because no reply arrived  

<details><summary>Answer</summary>

**C.** A timeout means "unknown". Lab 07 (safe retries) and Labs 11 and 15 (compensation) deal with it.
</details>

**A17.** Saving the order fails, and then releasing the stock fails too. Which exception should the caller see?

A) A new exception without details, for security reasons  
B) The first one, from saving the order  
C) Neither: the endpoint should return 201 and log both  
D) The second one, because it is the most recent  

<details><summary>Answer</summary>

**B.** The release is best effort. Letting its exception escape would hide the real cause.
</details>

**A18.** Why does the lab have 15 fast tests and only one whole-system test?

A) The slow one proves only the wiring, which the others cannot see  
B) Fast tests already start PostgreSQL in a container  
C) Aspire allows a single test per AppHost project  
D) The whole-system test needs a paid license to run in parallel  

<details><summary>Answer</summary>

**A.** About 45 s against about 1 s. Use the expensive test for connection strings, names and health wiring only.
</details>

## Part B — From the 📚 links

**B1.** How does the Aspire documentation describe Aspire?

A) A code-first orchestration and observability layer  
B) A replacement for ASP.NET Core in distributed applications  
C) A managed cloud platform for .NET containers  
D) A production runtime that competes with Kubernetes  

<details><summary>Answer</summary>

**A.** It also says what Aspire is not: an application framework replacement, a cloud provider or a production runtime. 📖 [What is Aspire?](https://aspire.dev/get-started/what-is-aspire/)
</details>

**B2.** Which languages can an AppHost be written in, according to the page?

A) C#, Python and Go  
B) C# and TypeScript  
C) Any language with a container image  
D) C# only  

<details><summary>Answer</summary>

**B.** Workloads can be written in many more languages; the AppHost itself in these two. 📖 [What is Aspire?](https://aspire.dev/get-started/what-is-aspire/)
</details>

**B3.** What does the page call "the real win" of the AppHost?

A) One source of truth for the architecture, readable in one file  
B) Shorter build times, because projects are compiled in parallel  
C) Lower cloud costs, because unused services are stopped  
D) Automatic conversion of a monolith into services  

<details><summary>Answer</summary>

**A.** New team members can understand the system from the AppHost. 📖 [What is Aspire?](https://aspire.dev/get-started/what-is-aspire/)
</details>

**B4.** What is the twelve-factor litmus test for correctly separated config?

A) All settings fit into one file per environment  
B) The application starts without any environment variable being set  
C) The code could be made open source right now without leaking credentials  
D) Operations can change a setting without telling the developers  

<details><summary>Answer</summary>

**C.** Config is what varies between deploys; code does not. 📖 [Config](https://12factor.net/config)
</details>

**B5.** Why does the Config factor advise against named groups such as "staging" or "production"?

A) Named groups are slower to read at start-up  
B) Frameworks disagree on how the names are spelled  
C) The number of groups explodes as deploys are added  
D) Environment variables cannot hold more than one group  

<details><summary>Answer</summary>

**C.** Env vars should be independent, granular controls, managed per deploy. 📖 [Config](https://12factor.net/config)
</details>

**B6.** What may a twelve-factor process keep in memory or on its local disk?

A) Nothing at all, not even during a request  
B) The session of a user, if sticky sessions are enabled  
C) A brief cache for a single transaction  
D) Anything, as long as only one process is running  

<details><summary>Answer</summary>

**C.** Persistent data goes to a backing service. Sticky sessions are called a violation. 📖 [Processes](https://12factor.net/processes)
</details>

**B7.** How does a twelve-factor **web** process shut down gracefully on SIGTERM?

A) It stops listening, finishes current requests, then exits  
B) It waits until the load balancer reports zero users  
C) It exits at once, because processes are disposable  
D) It writes its memory to disk, so that the next process can continue  

<details><summary>Answer</summary>

**A.** The model implies short requests. 📖 [Disposability](https://12factor.net/disposability)
</details>

**B8.** Who decides where a twelve-factor app's logs are stored?

A) The app, through a rolling log file  
B) The execution environment  
C) The developer, with a path in the config  
D) The logging library's default settings  

<details><summary>Answer</summary>

**B.** The app writes its event stream, unbuffered, to stdout and does not manage log files. 📖 [Logs](https://12factor.net/logs)
</details>

**B9.** A team uses SQLite locally and PostgreSQL in production. What does the dev/prod parity factor say?

A) Accept it for development, but never for staging  
B) Accept it, if an adapter hides the differences  
C) Prefer it, because lightweight services speed developers up  
D) Avoid it: small differences break code that passed its tests  

<details><summary>Answer</summary>

**D.** All deploys should use the same type and version of each backing service. 📖 [Dev/prod parity](https://12factor.net/dev-prod-parity)
</details>

**B10.** With the default settings, which HTTP status does a **Degraded** health result return in ASP.NET Core?

A) 503  
B) 200  
C) 429  
D) 500  

<details><summary>Answer</summary>

**B.** A probe that only looks at the status code therefore treats the app as available; `ResultStatusCodes` changes the mapping. 📖 [Health checks](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks)
</details>

**B11.** When do ASP.NET Core health checks run by default?

A) Once at start-up, after which the result is cached  
B) On every request to the health endpoint  
C) Whenever a dependency raises an error  
D) Every 30 seconds, on a background timer  

<details><summary>Answer</summary>

**B.** So every probe pays for every check in that endpoint. A schedule needs a health check publisher. 📖 [Health checks](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks)
</details>

**B12.** What does the ASP.NET Core page advise about checking a database with a query?

A) Write and delete a test row, to prove that both directions work  
B) Count the rows of the largest table to detect data loss  
C) Often a successful connection is enough; otherwise keep it as simple as `SELECT 1`  
D) Run a typical business query, so that the check is realistic  

<details><summary>Answer</summary>

**C.** A heavy query can overload the database it is meant to watch. 📖 [Health checks](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks)
</details>
