# Lab 34 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** What does GraphQL change for the team that builds a new screen?

A) It gets every page in a shorter time than from REST  
B) It picks the fields itself and waits for no endpoint  
C) It gets its data directly from the three databases  
D) It no longer needs a review before each release  

<details><summary>Answer</summary>

**B.** In the lab the graph was 1-2 ms slower at p50 than the BFF. The gain is in who has to wait for whom.
</details>

**A2.** The list of orders caused 30 SELECTs in Catalog. Where was the loop?

A) In the gateway, which sent a request for each product  
B) In the phone, which asked for the products one by one  
C) In PostgreSQL, which splits a query with many ids  
D) In the engine, which runs the resolver for each product  

<details><summary>Answer</summary>

**D.** The gateway sent one request with 30 ids. Nobody wrote a loop, and that is why nobody saw it.
</details>

**A3.** What does a DataLoader do?

A) It keeps products in Redis until somebody changes one  
B) It collects the ids of a request and asks once for all  
C) It opens one database connection for each of the ids  
D) It loads the next page before the customer asks for it  

<details><summary>Answer</summary>

**B.** It lives as long as one request. 30 statements became 1.
</details>

**A4.** Why does the lookup of Inventory have [Internal]?

A) Only the gateway needs it, and it believes every id  
B) It works only while Catalog is not reachable  
C) It is slower than the lookup that Catalog offers  
D) It returns data that only the warehouse may read  

<details><summary>Answer</summary>

**A.** It builds a Product from any number. As a door for customers that would be wrong, for the gateway it is enough.
</details>

**A5.** Ordering returns new Product(42) for a line of an order. What does it know about product 42?

A) Its price on the day of the order  
B) That it exists in Catalog  
C) Only that it has this id  
D) Its name, from a local copy  

<details><summary>Answer</summary>

**C.** The gateway takes the id to the services that own the other fields.
</details>

**A6.** Catalog is down, and the schema says product: Product! on a line. What does the customer see?

A) Orders with old product names  
B) Orders without product names  
C) Only orders without errors  
D) No orders at all  

<details><summary>Answer</summary>

**D.** Null is not allowed there, so the parent becomes null, and its parent, up to data: null.
</details>

**A7.** Which fields should be nullable in a federated graph?

A) All of them, so that nothing can ever fail  
B) Those that are stored as NULL in the table  
C) Those that need another service to answer  
D) Those that customers see only now and then  

<details><summary>Answer</summary>

**C.** It is a decision about availability and not about types.
</details>

**A8.** Where does the check "is this your order?" belong?

A) In the gateway, before the query is planned  
B) In the client, before the query is sent  
C) In Ordering, where the order is read  
D) In the schema, by leaving out orderById  

<details><summary>Answer</summary>

**C.** An order can be reached on several paths, and tomorrow there will be one more.
</details>

**A9.** What does a client of ShopFlow send when it uses a trusted document?

A) The id of the document, and the variables  
B) The text of the query, signed with a key  
C) The name of the screen, and a token  
D) The text of the query, and its cost  

<details><summary>Answer</summary>

**A.** The id is the hash of a file in operations/. A new screen is a new file.
</details>

**A10.** Somebody switched the limits off, because the order page was refused. What was the real reason?

A) The limits are meant for development machines only  
B) A list without a known size counts as endless  
C) The limits count the requests of all customers together  
D) The page asked for more than 1,000 orders at once  

<details><summary>Answer</summary>

**B.** fieldCost was Infinity. [ListSize] gives the gateway a number, and then the page costs 660.
</details>

**A11.** products(first: 50) with one level of boughtTogether(first: 10) costs 510. What does a second level do?

A) It makes the cost about ten times higher  
B) It adds ten, one for each of the new items  
C) It adds another 510 to the cost of the query  
D) It changes nothing, because products repeat  

<details><summary>Answer</summary>

**A.** 510, 6,010, 61,010. That is why 180 characters were enough to kill Ordering.
</details>

**A12.** The gateway gives up after 5 seconds. Why did Ordering die all the same?

A) The gateway sent the query again after each timeout  
B) The timeout was longer than the one of PostgreSQL  
C) The timeout applies only to queries without an error  
D) It had filled its memory before the timeout helped  

<details><summary>Answer</summary>

**D.** A timeout limits how long the caller waits. It does not limit what the work costs before that.
</details>

**A13.** The "cheap" attack passes the limits on cost and depth. What does it use up?

A) The connection pool of the Catalog service  
B) The gateway, which looks for the best plan  
C) The memory of PostgreSQL, because of large joins  
D) The network between the gateway and the services  

<details><summary>Answer</summary>

**B.** Not one SQL statement ran, and customers waited 3.4 seconds at p95.
</details>

**A14.** Which setting stops that attack?

A) A bigger cache for query plans  
B) MaxFieldCost of the cost analyzer  
C) A lower maximum execution depth  
D) MaxExpandedNodes of the planner  

<details><summary>Answer</summary>

**D.** By default it has no limit. A bigger cache does not help: the attacker changes a number in each query.
</details>

**A15.** OnlyAllowPersistedDocuments was true, and an unknown query still ran. What is the lesson?

A) A setting works only after a second restart  
B) A rule needs a test that tries to break it  
C) A gateway should never be updated in place  
D) A query should be checked by the services too  

<details><summary>Answer</summary>

**B.** Nothing in the pipeline read the setting. Only a test with an unknown query shows this.
</details>

**A16.** Deduplication was switched on, and customers saw the orders of others. Why?

A) The key did not contain the header that says who asks  
B) Two customers had received the same id in the database  
C) The DataLoader was shared between all of the requests  
D) The gateway answered from a cache that was a day old  

<details><summary>Answer</summary>

**A.** 46 to 48 of 50 customers, when they asked at the same moment. With one tester you never see it.
</details>

**A17.** Catalog removes Product.name. Composition is green. What tells you that four pages will break?

A) A second composition with the schemas in another order  
B) The unit tests of Catalog, which still use the old name  
C) A check of every file in operations/ against the new graph  
D) The health checks of the gateway after the deployment  

<details><summary>Answer</summary>

**C.** A graph without the field is a valid graph. Only the documents know who uses it.
</details>

**A18.** For which of these is the federated graph of this lab too much?

A) Partners who want to choose the fields themselves  
B) Four clients that need different parts of an order  
C) Five teams that release at different times of the week  
D) One website, and one team that owns everything  

<details><summary>Answer</summary>

**D.** Federation splits work between teams. With one team there is nothing to split.
</details>

## Part B — From the 📚 links

**B1.** (GraphQL.org: Security) For which kind of API does the page say that trusted documents cannot be used?

A) Mobile APIs, because old versions of an app stay in use  
B) Internal APIs, because the services have no build step  
C) Public APIs, because the operations are not known before  
D) Federated APIs, because there are many schemas in them  

<details><summary>Answer</summary>

**C.** For these, the page recommends the other kinds of demand control.
</details>

**B2.** (GraphQL.org: Security) What can depth, breadth and batch limits not express?

A) That a query contains a cycle  
B) That one field is expensive to compute  
C) That many queries come at once  
D) That an alias is used 100 times  

<details><summary>Answer</summary>

**B.** For this, the page goes on to rate limiting and query complexity analysis.
</details>

**B3.** (GraphQL.org: Security) What does the page say about switching introspection off?

A) It should be avoided, because tools stop working  
B) It may be one part, but it is not enough on its own  
C) It is required for every API that is in production  
D) It makes authorization of single fields unnecessary  

<details><summary>Answer</summary>

**B.** It calls this a form of security through obscurity. Errors can still reveal the schema.
</details>

**B4.** (GraphQL.org: Federation) What does the page say about a single GraphQL server?

A) It has to be split before it can grow  
B) It cannot be used with several clients  
C) It can remain an excellent choice  
D) It is meant for prototypes and tests  

<details><summary>Answer</summary>

**C.** When services do not need to be deployed independently, also as a modular monolith.
</details>

**B5.** (GraphQL.org: Federation) How can a team with an existing GraphQL server begin with federation?

A) Write a new schema without the old one  
B) Use that server as the first subgraph  
C) Put a BFF in front of each service  
D) Move all services at the same time  

<details><summary>Answer</summary>

**B.** Adopting it does not mean moving everything at once.
</details>

**B6.** (Fusion: Entities and Lookups) Why must a lookup return Product and not Product!?

A) So that an unknown key gives null and failures do not spread  
B) So that two subgraphs can use the same name for the lookup  
C) So that the lookup can be left out of the composed schema  
D) So that the gateway can tell a public from an internal one  

<details><summary>Answer</summary>

**A.** The page asks for nullable entity types for exactly this reason.
</details>

**B7.** (Fusion: Field Ownership) When is @shareable the right choice?

A) When only some paths of a subgraph can give the field  
B) When composition fails and the release cannot wait  
C) When the field means the same in each of the subgraphs  
D) When two fields have the same name by coincidence  

<details><summary>Answer</summary>

**C.** The page calls it a contract and not just a way to silence a conflict. The last answer describes @provides.
</details>

**B8.** (Fusion: Cost Analysis) When is the cost of an operation estimated?

A) Once a day, from the request log  
B) After the first service has answered  
C) While the answer is being written  
D) Before the gateway plans the operation  

<details><summary>Answer</summary>

**D.** So a refused query costs the services nothing.
</details>

**B9.** (Fusion: Cost Analysis) What does the header GraphQL-Cost: validate do?

A) It reports the cost and does not run the operation  
B) It runs the operation and adds the cost to the answer  
C) It raises the limit for the length of a single request  
D) It checks the syntax only, without needing variables  

<details><summary>Answer</summary>

**A.** report runs it. validate needs the variables too, and answers 200 even when the cost is over the limit.
</details>

**B10.** (Fusion: Performance Tuning) Which headers are in the deduplication hash by default?

A) None, only URL and body  
B) Accept and Content-Type  
C) Authorization and Cookie  
D) All headers of the request  

<details><summary>Answer</summary>

**C.** If you know the caller by another header, the page tells you to add it to HashHeaders.
</details>

**B11.** (GraphQL.org: Authorization) Why does the page advise against rules inside resolvers?

A) Resolvers run in parallel, and a rule could be skipped  
B) Each rule would make the schema larger for the clients  
C) Resolvers do not know which user has sent the request  
D) Each way into the service would need its own copy of the rule  

<details><summary>Answer</summary>

**D.** Copies drift apart. The page wants one source of truth, in the business logic layer.
</details>

**B12.** (OWASP: GraphQL Cheat Sheet) What does it say about timeouts?

A) They may act only after much has been used up  
B) They are the most thorough protection there is  
C) They should be set to ten seconds everywhere  
D) They make limits on depth and amount needless  

<details><summary>Answer</summary>

**A.** You have seen it: Ordering was out of memory first. The sheet calls cost analysis the most thorough approach.
</details>
