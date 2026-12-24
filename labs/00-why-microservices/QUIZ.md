# Lab 00 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** What is the one benefit that justifies the cost of microservices?

A) Lower latency, because each service is smaller than the monolith was  
B) Independence: teams deploy, scale and change their part without waiting for the others  
C) Cleaner code, because a network call between modules forces every team into good design  
D) Less memory, because each process loads only what it needs  

<details><summary>Answer</summary>

**B.** Everything else is available in a monolith too. 📖 🔍 first paragraph and table.
</details>

**A2.** A system has eight services, one shared database, and a release train that deploys all eight together. What is it?

A) A microservice architecture whose release process is mature enough to be automated  
B) A distributed monolith  
C) A service-oriented architecture done right  
D) A modular monolith  

<details><summary>Answer</summary>

**B.** It pays the network's price and has no independence. 📖 🔍 table, last column.
</details>

**A3.** In the lab, what differs between the monolith and the four-service version?

A) The database engine  
B) The checkout runs in parallel in one version and serially in the other  
C) The checkout logic, which had to be rewritten to be asynchronous and to handle the network  
D) Three registrations: in-process objects or HTTP clients behind the same interfaces  

<details><summary>Answer</summary>

**D.** Same business code, so the numbers compare the architecture only. 📖 🛠️; `Program.cs`.
</details>

**A4.** Why do the lab's modules keep their data in memory?

A) Because microservices should not have databases  
B) So the load test measures the cost of crossing processes, not the speed of a database  
C) Because SQLite cannot be used from several processes  
D) To leave enough disk bandwidth for k6, which writes its results during the test  

<details><summary>Answer</summary>

**B.** One variable at a time. 📖 🛠️ and `InMemoryModules.cs`.
</details>

**A5.** Inventory answers 409 to a reservation. What must `HttpInventory.ReserveAsync` do?

A) Retry a few times before giving up  
B) Return true and let Payment reject the order later  
C) Throw, because 409 is not a success status code and only 2xx means the call worked  
D) Return false: the service answered, and the answer is "not enough stock"  

<details><summary>Answer</summary>

**D.** A business "no" is not a failure. Failures are 5xx, timeouts, refused connections. 📖 🛠️ TODO 1.
</details>

**A6.** The payment service cannot be reached after stock was reserved. What has to happen?

A) The checkout releases the stock itself and reports the failure  
B) Nothing: the database transaction of the checkout rolls the reservation back by itself  
C) The stock is released when the customer retries  
D) Payment releases the stock once it is up again  

<details><summary>Answer</summary>

**A.** There is no shared transaction any more. 📖 🛠️ TODO 2.
</details>

**A7.** Why does the release use `CancellationToken.None`?

A) Passing the request token would make the HTTP client dispose the connection too early  
B) A customer who closes the browser cancels the request token, and the undo must still run  
C) Cancellation tokens cannot cross HTTP calls  
D) `ReleaseAsync` ignores its token anyway  

<details><summary>Answer</summary>

**B.** The undo belongs to us, not to the caller's patience. 📖 `Checkout.cs`; 🧯.
</details>

**A8.** What does the test `When_the_undo_fails_too_stock_is_lost_without_an_order` document?

A) A limit of the design: the compensating call can fail as well, leaving stock taken for no order  
B) That Inventory must never be stopped  
C) That payments should be charged before stock is reserved  
D) A bug the learner has to fix in this lab by calling the release a second time after a failure  

<details><summary>Answer</summary>

**A.** It motivates outbox, sagas and durable workflows (Lab 11, 15). 📖 🛠️.
</details>

**A9.** Four services, each 99.9% available and failing independently, are all needed for a checkout. The checkout is available about…

A) 96%  
B) 99.6%  
C) 99.9%  
D) 99.99%  

<details><summary>Answer</summary>

**B.** Multiply: 0.999⁴ ≈ 0.996, roughly 173 minutes of downtime a month instead of 43. 📖 🔍.
</details>

**A10.** Which change raises the availability of that checkout the most?

A) Making some of the calls unnecessary for the answer, for example by using events  
B) Moving all four services to a faster machine  
C) Splitting the least reliable of the four services in two, so that each half is simpler to run  
D) Adding a health endpoint to each service  

<details><summary>Answer</summary>

**A.** Fewer factors in the product. Splitting further adds one. 📖 🎤 question 4.
</details>

**A11.** What did splitting do to median latency in the lab's measurement (three extra calls, one machine)?

A) It halved it, because the work was spread over four processes  
B) It added about 40 ms  
C) It did not change it measurably  
D) It added a few tenths of a millisecond  

<details><summary>Answer</summary>

**D.** 0.62 ms → 1.01 ms. A best case: same machine, no TLS, no load balancer. 📖 📏.
</details>

**A12.** Memory went from 71 MB to 269 MB. Why?

A) HTTP bodies are cached in memory  
B) The same stock and price data is now stored four times, once per service  
C) Each process carries its own .NET runtime and web server  
D) k6 runs inside the services  

<details><summary>Answer</summary>

**C.** Fixed cost per process, before any business code. 📖 📏 and 🔭.
</details>

**A13.** Payment is not running. What did customers experience in the lab?

A) They got an error within a few milliseconds  
B) They waited 100 seconds, which is the default timeout of HttpClient  
C) They waited about four seconds, then got an error  
D) Their order was accepted and charged later  

<details><summary>Answer</summary>

**C.** On this Windows machine a refused connection takes ~2 s per address, and localhost has two. 📖 💥 2.
</details>

**A14.** What is the general lesson of those four seconds?

A) Windows cannot run microservices  
B) Localhost must never be used in configuration  
C) "Down" is not "fails fast": the caller has to set its own time limit  
D) Critical services such as Payment should run on the same machine as their callers  

<details><summary>Answer</summary>

**C.** Lab 07 builds on this. 📖 💥 2.
</details>

**A15.** Catalog renames a column in the shared database and deploys. Which services break?

A) Only Catalog  
B) None of them, because each service runs in its own process with its own pipeline  
C) All four, including Catalog  
D) Every other service whose queries mention the old column  

<details><summary>Answer</summary>

**D.** Three of four in the demo. A shared schema is a contract nobody signed. 📖 💥 1.
</details>

**A16.** In the fixed version, how does Reporting still know prices?

A) It keeps its own copy, fed through a contract with Catalog  
B) It reads Catalog's table through a database view that Catalog's team maintains  
C) It asks Catalog's team for a read-only login  
D) It joins across the two databases  

<details><summary>Answer</summary>

**A.** The rename then stays inside Catalog. 📖 💥 1; `DatabasePerService`.
</details>

**A17.** "Our code is a mess, so let's split it into services." What is wrong with this reason?

A) It is only wrong for teams larger than 50 people  
B) Splitting is only allowed after rewriting in another language  
C) Nothing: services enforce clean boundaries, so the mess disappears during the split  
D) The unclear boundaries stay, and now every wrong one is a network call  

<details><summary>Answer</summary>

**D.** Fix the boundaries where moving them is cheap: inside the monolith. 📖 ⚖️, 🧯.
</details>

**A18.** What does a non-zero `dropped_iterations` in k6 mean here?

A) The network lost packets  
B) The responses failed the `check`  
C) Requests arrived faster than the system freed users to send them  
D) The test finished early because every check had already passed often enough  

<details><summary>Answer</summary>

**C.** The open model shows a queue that averages can hide. 📖 🔭; more in Lab 22.
</details>

## Part B — From the 📚 links

**B1.** According to *Microservices*, how do its authors define a component?

A) A unit of software that can be replaced and upgraded independently  
B) Any process that exposes an HTTP API  
C) A module that is owned, tested and documented by exactly one developer  
D) A class with a single public method  

<details><summary>Answer</summary>

**A.** Source: [Microservices](https://martinfowler.com/articles/microservices.html), "Componentization via Services".
</details>

**B2.** In the same article, what separates a library from a service?

A) Libraries are open source; services are proprietary  
B) Libraries are linked in and called in memory; services run out of process and are called remotely  
C) Libraries hold data; services do not  
D) Libraries are written in one language; services in several  

<details><summary>Answer</summary>

**B.** Source: [Microservices](https://martinfowler.com/articles/microservices.html), "Componentization via Services".
</details>

**B3.** Why do remote APIs need to be coarser-grained, according to the article?

A) Because HTTP limits the number of endpoints  
B) Because fine-grained APIs cannot be versioned or documented properly  
C) Because remote calls cost more than in-process calls  
D) Because coarse APIs are easier to document  

<details><summary>Answer</summary>

**C.** Source: [Microservices](https://martinfowler.com/articles/microservices.html), "Componentization via Services". It adds that they are often more awkward to use.
</details>

**B4.** What does "smart endpoints and dumb pipes" recommend?

A) Use binary protocols everywhere  
B) Put message routing, transformation and business rules in the message bus, not in services  
C) Let the gateway transform every message  
D) Keep the logic in the services and use simple transport such as HTTP or a lightweight bus  

<details><summary>Answer</summary>

**D.** The article contrasts this with ESB products. Source: [Microservices](https://martinfowler.com/articles/microservices.html), "Smart endpoints and dumb pipes".
</details>

**B5.** What happens when in-memory calls are naively converted to RPC?

A) The transactions of the monolith keep working, only a little slower than before  
B) Coupling disappears  
C) The services become easier to test  
D) The services become chatty and perform poorly  

<details><summary>Answer</summary>

**D.** Fine-grained communication has to be replaced by a coarser one. Source: [Microservices](https://martinfowler.com/articles/microservices.html), "Smart endpoints and dumb pipes".
</details>

**B6.** How do microservices usually keep data consistent across services, according to the article?

A) By locking the records in every service involved for the duration of the update  
B) Without distributed transactions: eventual consistency plus compensating operations  
C) By sharing one database  
D) With two-phase commit  

<details><summary>Answer</summary>

**B.** Source: [Microservices](https://martinfowler.com/articles/microservices.html), "Decentralized Data Management".
</details>

**B7.** Which pattern did Fowler notice in most successful microservice stories?

A) They began with a message broker  
B) They were first rewritten in a language better suited to distributed systems  
C) They started as a monolith that grew too big and was broken up  
D) They were built as microservices from the first day  

<details><summary>Answer</summary>

**C.** Source: [MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html).
</details>

**B8.** What is the second reason in *MonolithFirst* for not starting with microservices?

A) Most developers have no experience with small services, and hiring people who do is slow and expensive  
B) Good, stable boundaries are hard to get right at the start, and moving functionality between services is costly  
C) Cloud providers charge per service  
D) Monoliths are always faster  

<details><summary>Answer</summary>

**B.** The first reason is YAGNI and speed. Source: [MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html).
</details>

**B9.** Which counter-argument does the same page report?

A) It takes much discipline to keep a monolith modular enough to split later  
B) Monoliths cannot have more than one team  
C) Monoliths cannot be deployed continuously, so feedback from users always arrives late  
D) Microservices need no experience  

<details><summary>Answer</summary>

**A.** Fowler calls advice on the topic tentative. Source: [MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html).
</details>

**B10.** What does *MicroservicePremium* call the main factor in the decision?

A) The complexity of the system  
B) The number of users the system has to serve at peak time  
C) The programming language  
D) The age of the code base  

<details><summary>Answer</summary>

**A.** The premium pays off only when the system is too complex to manage as a monolith. Source: [MicroservicePremium](https://martinfowler.com/bliki/MicroservicePremium.html).
</details>

**B11.** How does that page answer "a monolith makes continuous delivery impossible"?

A) It disagrees: many organizations deploy a monolith continuously  
B) It agrees, and recommends splitting the monolith before investing in a pipeline  
C) It says a message broker is required  
D) It says only small monoliths can do it  

<details><summary>Answer</summary>

**A.** It names Facebook and Etsy. Source: [MicroservicePremium](https://martinfowler.com/bliki/MicroservicePremium.html).
</details>

**B12.** Which three capabilities does *MicroservicePrerequisites* ask for first?

A) A service mesh for security, a message broker for events, an API gateway for clients  
B) Contract tests, a data warehouse, feature flags  
C) Rapid provisioning, basic monitoring, rapid application deployment  
D) Kubernetes, tracing, GraphQL  

<details><summary>Answer</summary>

**C.** It adds that monolithic systems should have them as well. Source: [MicroservicePrerequisites](https://martinfowler.com/bliki/MicroservicePrerequisites.html).
</details>
