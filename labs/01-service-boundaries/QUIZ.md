# Lab 01 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Why does splitting by entity (`ProductService`, `OrderService`, `UserService`) look natural and still work badly?

A) Entities are too small to be deployed as separate processes  
B) It mirrors the tables, while business changes cut across them  
C) Entity services cannot expose an HTTP API without an ORM in front  
D) Relational databases cannot be divided along entity lines at all  

<details><summary>Answer</summary>

**B.** One promotion ticket touches product, user and order code. 📖 🔍 *Vì sao vấn đề này xảy ra*.
</details>

**A2.** What does the `coupling` command replay against a proposed map?

A) The unit tests of each module, to see which of them would fail  
B) Every past change, to see how many services it would have touched  
C) Every past HTTP request, to see how long each one would have taken  
D) The database schema, to see which foreign keys would be cut  

<details><summary>Answer</summary>

**B.** The commit history says what had to change together. 📖 🛠️ step 1.
</details>

**A3.** A map scores 100 % single-service changes and 1.0 services per change. What do you check first?

A) Whether one service simply owns nearly everything  
B) Whether the log contains merge commits from other branches  
C) Whether the services use the same programming language  
D) Whether the circuit breakers are configured correctly  

<details><summary>Answer</summary>

**A.** That is why the report also prints the share of the largest service. 📖 🛠️ step 1.
</details>

**A4.** `src/Product/` belongs to Catalog and `src/Product/ProductPrice` to Ordering. Who owns `src/Product/ProductPrice.cs`?

A) Ordering, because the longest matching prefix wins  
B) Both, so the change is counted once for each of them  
C) Nobody, because ambiguous files are ignored by the tool  
D) Catalog, because its prefix is listed first in the file  

<details><summary>Answer</summary>

**A.** 📖 TODO 1, `ServiceMap.ServiceOf`.
</details>

**A5.** A and B changed together 5 times; A changed 20 times in total and B 10 times. What is the strength of the pair?

A) 50 %  
B) 17 %  
C) 25 %  
D) 20 %  

<details><summary>Answer</summary>

**D.** 5 / (20 + 10 − 5) = 5/25. 📖 🛠️ step 2.
</details>

**A6.** Why divide by "changes touching either" instead of just counting shared changes?

A) A busy service would otherwise top every list by sheer volume  
B) It makes the numbers add up to exactly 100 % across all pairs  
C) It hides the pairs that only one team is responsible for  
D) The raw count is not available from the output of git log  

<details><summary>Answer</summary>

**A.** 📖 🛠️ step 2.
</details>

**A7.** Why does the tool ignore commits with more than 30 files?

A) Reading them would make the analysis run for several minutes  
B) Git truncates the list of files for commits above that size  
C) Mass reformatting or renaming says nothing about the business  
D) Such commits always belong to a single service anyway  

<details><summary>Answer</summary>

**C.** 📖 🛠️ step 1; test `Huge_commits_and_files_nobody_owns_do_not_count`.
</details>

**A8.** Your repository squashes a week of work into one commit. What happens to the analysis?

A) It is unaffected, since only file names are used  
B) It becomes more accurate because there is less noise  
C) It fails, because squashed commits have no file list  
D) It becomes meaningless: unrelated work looks coupled  

<details><summary>Answer</summary>

**D.** The method needs small commits, one per ticket. 📖 🛠️ step 4.
</details>

**A9.** What did the lab find about Ordering and a separate Pricing service?

A) They were less coupled than Catalog and Inventory  
B) They were the most strongly coupled pair, at 31 %  
C) They never changed together, so the split was free  
D) They changed together in every single commit of the log  

<details><summary>Answer</summary>

**B.** On the synthetic history of the lab. 📖 💥 Break.
</details>

**A10.** Why did one cart total need 7 HTTP calls after the split?

A) Seven replicas of the Pricing service had to agree on the total  
B) The HTTP client retried each failed request up to seven times  
C) HTTP/1.1 limits the size of a request to a single cart line  
D) Each method call of the old module was turned into a remote call  

<details><summary>Answer</summary>

**D.** 3 lines + promotion + tier + coupon + shipping. 📖 💥 Break.
</details>

**A11.** With 1 ms of network per call, the chatty version took about 7.5 ms and the coarse one about 1.1 ms. What does that show?

A) JSON serialization is the dominant cost of both versions  
B) Network latency adds up with the number of round trips  
C) Network latency grows mainly with the size of the payload  
D) Kestrel can only process one request per millisecond  

<details><summary>Answer</summary>

**B.** 📖 📏 *Số đo*.
</details>

**A12.** Why is a chatty design often discovered only after leaving the developer's machine?

A) Local HTTP calls are silently merged by the operating system  
B) On loopback seven calls still finish in about a millisecond  
C) Developers' machines have fewer CPU cores than the servers do  
D) The debugger removes the calls that return the same value  

<details><summary>Answer</summary>

**B.** 📖 📏 *Số đo*.
</details>

**A13.** You replace the 7 calls with one `POST /quotes`. What remains unsolved?

A) Pricing can no longer be deployed as a separate process  
B) The request still needs seven round trips on the network  
C) Ordering and Pricing still have to change together  
D) The total is no longer calculated with the same rules  

<details><summary>Answer</summary>

**C.** A good API does not repair a wrong boundary. 📖 💥 Fix.
</details>

**A14.** Which decision does ADR-002 take about Pricing?

A) It becomes a service with seven small endpoints  
B) It moves to Catalog together with the product data  
C) It becomes a shared library used by all six services  
D) It stays a module inside Ordering for now  

<details><summary>Answer</summary>

**D.** 📖 `docs/ADR-002-service-boundaries.md`.
</details>

**A15.** Which event would justify reopening ADR-002?

A) Pricing gets its own team and rarely changes together with Ordering  
B) Ordering passes ten thousand lines of code for the first time  
C) A new version of .NET makes HTTP calls noticeably cheaper  
D) The Catalog team wants to write its next feature in Go  

<details><summary>Answer</summary>

**A.** Both conditions are written in the ADR. 📖 ADR-002, *Khi nào xem lại*.
</details>

**A16.** In the chosen design, where does "product" data live?

A) In Catalog only; every other service calls it for each request  
B) In Ordering only, because orders refer to all of the products  
C) In several services, each keeping the part it needs, linked by SKU  
D) In one shared database that all the services are allowed to read  

<details><summary>Answer</summary>

**C.** 📖 🎤 question 5.
</details>

**A17.** A checkout needs 5 services, each 99.9 % available and failing independently. About how available is the checkout?

A) 99.5 %  
B) 95.0 %  
C) 99.9 %  
D) 99.98 %  

<details><summary>Answer</summary>

**A.** 0.999⁵ ≈ 0.995. 📖 🔭 *Quan sát*.
</details>

**A18.** One team, one release every two weeks, and unclear module boundaries. What does the lab recommend?

A) One service per developer, so that nobody has to coordinate  
B) A split by technical layer, because it needs no domain knowledge  
C) One service per entity first, and merging the wrong ones later  
D) A modular monolith, using the tool to check module boundaries  

<details><summary>Answer</summary>

**D.** 📖 ⚖️ *Khi nào không cần*.
</details>

## Part B — From the 📚 links

**B1.** According to the Azure Architecture Center, how does a microservice relate to bounded contexts?

A) It should span at least two bounded contexts to be useful  
B) It should not span more than one bounded context  
C) It should match exactly one database table of a context  
D) It has no relation to bounded contexts, only to teams  

<details><summary>Answer</summary>

**B.** Source: [Identify microservice boundaries](https://learn.microsoft.com/en-us/azure/architecture/microservices/model/microservice-boundaries), *From domain model to microservices*.
</details>

**B2.** Why does that article call aggregates good candidates for microservices?

A) They are cohesive, loosely coupled and a boundary of persistence  
B) They are always the smallest classes found in the domain model  
C) They contain no business rules, so they are easy to move  
D) They map one to one to the screens of the user interface  

<details><summary>Answer</summary>

**A.** Source: [Identify microservice boundaries](https://learn.microsoft.com/en-us/azure/architecture/microservices/model/microservice-boundaries), *From domain model to microservices*.
</details>

**B3.** Besides aggregates, what does the article name as good candidates for microservices?

A) Value objects that are used by more than one aggregate  
B) Domain services, such as a workflow across several services  
C) Repositories, because they already hide the database  
D) Data transfer objects shared between the front ends  

<details><summary>Answer</summary>

**B.** Its example is the Scheduler. Source: [Identify microservice boundaries](https://learn.microsoft.com/en-us/azure/architecture/microservices/model/microservice-boundaries).
</details>

**B4.** Two functions were split and now call each other constantly. How does the article read that?

A) As normal behaviour of any well-designed architecture  
B) As a reason to introduce a faster serialization format  
C) As a symptom that they may belong in the same service  
D) As proof that both services need additional replicas  

<details><summary>Answer</summary>

**C.** Source: [Identify microservice boundaries](https://learn.microsoft.com/en-us/azure/architecture/microservices/model/microservice-boundaries), validation criteria.
</details>

**B5.** What does the article advise when you are in doubt about granularity?

A) Start with one service per table and measure for a year  
B) Start fine-grained; merging later is the easier direction  
C) Start coarse-grained; splitting later is the easier direction  
D) Start with two versions and compare them in production  

<details><summary>Answer</summary>

**C.** Source: [Identify microservice boundaries](https://learn.microsoft.com/en-us/azure/architecture/microservices/model/microservice-boundaries).
</details>

**B6.** In the drone example, why was a separate Delivery History service created?

A) The Delivery team had grown beyond the size of two pizzas  
B) Historical analysis has different storage needs from live operations  
C) Regulations did not allow both kinds of data on one server  
D) The legacy system could only be reached through a separate service  

<details><summary>Answer</summary>

**B.** Source: [Identify microservice boundaries](https://learn.microsoft.com/en-us/azure/architecture/microservices/model/microservice-boundaries), example.
</details>

**B7.** What does the Common Closure Principle say, applied to services?

A) All services should close their connections in the same way  
B) A service must be closed for modification after release  
C) Things that change for the same reason belong together  
D) A change should be released to every service at once  

<details><summary>Answer</summary>

**C.** Source: [Decompose by subdomain](https://microservices.io/patterns/decomposition/decompose-by-subdomain.html), *Context* and *Forces*.
</details>

**B8.** How does that pattern page classify subdomains?

A) Upstream, downstream and external  
B) Public, private and shared  
C) Core, supporting and generic  
D) Critical, important and optional  

<details><summary>Answer</summary>

**C.** Source: [Decompose by subdomain](https://microservices.io/patterns/decomposition/decompose-by-subdomain.html), *Solution*.
</details>

**B9.** Why does decomposing by subdomain give a stable architecture?

A) The subdomains of a business change relatively slowly  
B) Subdomains never need to exchange any data at all  
C) Subdomains are defined once by the framework that you use  
D) Each subdomain is implemented with the same technology  

<details><summary>Answer</summary>

**A.** Source: [Decompose by subdomain](https://microservices.io/patterns/decomposition/decompose-by-subdomain.html), *Resulting Context*.
</details>

**B10.** Which starting points does the page suggest for finding subdomains?

A) The organization structure and the high-level domain model  
B) The server inventory and the current network diagram  
C) The folder structure and the number of lines per folder  
D) The database schema and the list of stored procedures  

<details><summary>Answer</summary>

**A.** Source: [Decompose by subdomain](https://microservices.io/patterns/decomposition/decompose-by-subdomain.html), *Issues*.
</details>

**B11.** According to Fowler and Lewis, what happens when teams are organized by technology layer?

A) Conway's Law no longer applies to the organization  
B) Each layer can be deployed without affecting the others  
C) The user interface team ends up owning all the data  
D) Even simple changes can turn into cross-team projects  

<details><summary>Answer</summary>

**D.** Source: [Microservices](https://martinfowler.com/articles/microservices.html), *Organized around Business Capabilities*.
</details>

**B12.** What do they warn about when in-memory calls are naively converted to remote calls?

A) The message bus takes over the logic of the services  
B) The services lose their ability to use JSON payloads  
C) The compiler can no longer check the business rules  
D) Communication becomes chatty and performs badly  

<details><summary>Answer</summary>

**D.** They recommend a coarser-grained approach. Source: [Microservices](https://martinfowler.com/articles/microservices.html), *Smart endpoints and dumb pipes*.
</details>
