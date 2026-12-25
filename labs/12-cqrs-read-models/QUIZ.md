# Lab 12 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The history page made 82 calls for 20 orders. Which change alone brought it down to 5?

A) Caching the answers of the Catalog service  
B) Running the 82 calls in parallel threads  
C) Replacing JSON over HTTP with gRPC calls  
D) Asking each service once, with a list of ids  

<details><summary>Answer</summary>

**D.** N+1 is the first thing to fix. Two rounds of batched calls are enough for this page. 📖 🛠️ step 1.
</details>

**A2.** Batched composition already answers in about a tenth of a second. What still justifies the read model here?

A) The composed page shows prices that are out of date  
B) Composition over HTTP cannot return more than one hundred rows  
C) Filtering, sorting and counting over data of several services  
D) HTTP calls between services are forbidden by CQRS  

<details><summary>Answer</summary>

**C.** Speed alone is not the argument. The grid needs every shipment of a carrier to know the total. 📖 🛠️ step 1, ⚖️.
</details>

**A3.** Payment knows "card", Fulfilment knows "GHN" and the shipping date. Why does the composed grid read thousands of rows for a page of 20?

A) Kafka delivers each shipment at least once to the composer  
B) The gateway sends the same request to every replica  
C) Each service returns every column of all its tables, whatever the caller asks for  
D) The total and the sort need all matches, and no service can filter on both  

<details><summary>Answer</summary>

**D.** A join in memory needs one complete side first. 📖 `HistoryComposer.GridAsync`.
</details>

**A4.** What does `Version` of an `OrderView` say, and what does `Revision` say?

A) How often the document was written; how far the order has come  
B) The Kafka offset of the last event; the partition number  
C) Which generation it belongs to; who wrote it last  
D) How far the order is; how often the document was written  

<details><summary>Answer</summary>

**D.** Version is business (the token for the customer), Revision is technical (lock and external version). 📖 `OrderView`.
</details>

**A5.** `OrderShipped` (3) arrives while the document is at version 1. What does the projection do?

A) Shows "Shipped" at once and ignores `OrderPaid` when it comes later  
B) Throws, so that Kafka delivers the event again later  
C) Keeps the event in `Pending` and leaves the status alone  
D) Stops the partition until `OrderPaid` has arrived  

<details><summary>Answer</summary>

**C.** The gap stays visible and the document catches up when 2 arrives. 📖 TODO 1.
</details>

**A6.** "Take the event if its number is higher, ignore it otherwise." Why is that not enough for our events?

A) Two different orders could have the same number at the very same moment  
B) They carry only what changed, so the late `OrderPaid` data would be lost  
C) MongoDB cannot compare numbers inside a replace command  
D) Kafka renumbers events when a partition gets a new leader  

<details><summary>Answer</summary>

**B.** Highest wins is fine for events with the full state. With deltas the payment method disappears. 📖 `ProjectionTests`.
</details>

**A7.** Who may give an order its sequence number?

A) Ordering, the single owner of the order  
B) The consumer, when it reads the event  
C) Kafka, because an offset only ever grows  
D) Each service for the events it publishes  

<details><summary>Answer</summary>

**A.** Only the owner knows the real order of facts. Offsets show arrival, not order. 📖 `OrderEvent`.
</details>

**A8.** `SaveAsync` also returns documents that it did not change. Why?

A) After a crash the index may still miss what MongoDB already has  
B) The revision of those documents has to be raised as well  
C) MongoDB needs them to calculate the size of the batch  
D) The caller compares them with the live generation before it commits  

<details><summary>Answer</summary>

**A.** The repeated batch is a no-op for MongoDB but may be the first one for Elasticsearch. 📖 `OrderHistoryStore.SaveAsync`.
</details>

**A9.** When does the feed commit its offsets?

A) After MongoDB has the batch; Elasticsearch gets a second commit of its own  
B) After MongoDB and Elasticsearch have both accepted the batch  
C) Before writing, so that no batch is ever handled twice  
D) Every five seconds, whatever the state of the stores  

<details><summary>Answer</summary>

**B.** Save, save, then commit. A crash repeats the batch and both stores can take it. 📖 `OrderFeed.TryFinishBatch`.
</details>

**A10.** A bulk request returns HTTP 200, but one item has status 409. What does it mean in this lab?

A) The mapping rejects the document, the feed has to stop  
B) The alias points to two indexes at the same moment  
C) This or a newer revision is there already, nothing to do  
D) The document is locked by a running search and must be sent again later  

<details><summary>Answer</summary>

**C.** External versioning refuses the late write. Other item errors do stop the batch. 📖 `SupportIndex.SaveAsync`.
</details>

**A11.** Why did "nguyen" need a new index instead of a changed setting?

A) Existing terms were written by the old analyzer, and it cannot be swapped in place  
B) MongoDB would have to be changed in the same transaction  
C) An alias cannot point to an index that has a custom analyzer, so it had to be recreated  
D) Elasticsearch allows only one analyzer per cluster  

<details><summary>Answer</summary>

**A.** The analyzer decides what is stored in the index, so the documents must be indexed again. 📖 🛠️ step 4.
</details>

**A12.** A name typed on some devices has "ễ" as a letter plus two separate accents. What makes the search work?

A) Storing the name in a `keyword` field, which has no analyzer at all  
B) Sending the query in UTF-16 instead of UTF-8 encoding  
C) Normalizing the text to NFC before it is indexed and searched  
D) Adding a second `asciifolding` filter after the first one  

<details><summary>Answer</summary>

**C.** The filter knows the single character, not the loose accents. 📖 `SupportIndex.SearchAsync`.
</details>

**A13.** A customer places an order and opens the history page at once. In the measurement, how often was the order missing without a token?

A) Only while a new generation was being built  
B) Practically always: the page was faster than the event  
C) About half of the time, depending on the partition  
D) Never, because both stores run on the same machine  

<details><summary>Answer</summary>

**B.** Tens of milliseconds of lag are enough. "Usually fast" is not a design. 📖 📏.
</details>

**A14.** What does the client send to get "read your own writes" from the read model?

A) A header that forces the query to go to Ordering  
B) The Kafka partition and offset of the event that was published  
C) The time on its own clock when the button was pressed  
D) The order id and the version from the answer of the write  

<details><summary>Answer</summary>

**D.** The read side waits until this order is at that version, at most half a second. 📖 TODO 5.
</details>

**A15.** Both generations are the same and v2 goes live. Why does v1 keep consuming?

A) So that the two generations share the load of the searches  
B) So that going back is only another switch, without missing orders  
C) Because v2 copies its documents from v1 in the background  
D) Because Kafka allows a consumer group to stop only when its lag is exactly 0  

<details><summary>Answer</summary>

**B.** A stopped v1 is outdated after one minute. 📖 🛠️ step 4.
</details>

**A16.** The topic keeps 30 days. A new generation is built "from the beginning" and its lag is 0. What is wrong?

A) It holds every order twice, once per generation  
B) Nothing, a lag of 0 proves that it is complete  
C) All orders are there, but the status of the old ones is outdated  
D) Orders older than 30 days are missing or incomplete  

<details><summary>Answer</summary>

**D.** Lag 0 only means "read what is left". The comparison refuses the switch. 📖 💥 Break 2.
</details>

**A17.** What is destroyed FIRST when a customer asks for erasure, and why?

A) The key, so that a replay cannot bring the data back  
B) The MongoDB documents, because customers see them  
C) The Kafka events, because every other copy was made from them  
D) The alias, so that nobody can search meanwhile  

<details><summary>Answer</summary>

**A.** Then the readable copies in every generation are cleaned. 📖 TODO 7.
</details>

**A18.** Which situation does NOT need a read model like this one?

A) One page, a few dozen orders, data from two services  
B) A support grid with filters owned by three services  
C) A search by name without accents over all the orders  
D) A page that must survive the outage of other services  

<details><summary>Answer</summary>

**A.** Batch the calls and stop there. A read model is one more system to run. 📖 ⚖️.
</details>

## Part B — From the 📚 links

**B1.** According to the CQRS page of microservices.io, what is the "view database"?

A) A backup of the write database that is restored into a second server every night  
B) A shared database that all the services may write to  
C) A read-only replica designed for one query or a group of related queries  
D) The database of the service with the most tables  

<details><summary>Answer</summary>

**C.** 📖 [CQRS](https://microservices.io/patterns/data/cqrs.html), *Solution*.
</details>

**B2.** Which drawbacks does that page list for CQRS?

A) Weaker security, larger images, and longer deployments  
B) More complexity, possible code duplication, and replication lag  
C) Higher licence costs, slower writes, and vendor lock-in  
D) Lost events, blocked readers, and no way to scale  

<details><summary>Answer</summary>

**B.** 📖 [CQRS](https://microservices.io/patterns/data/cqrs.html), *Resulting context*.
</details>

**B3.** What drawback does the API Composition page name?

A) Some queries need inefficient in-memory joins of large datasets  
B) The composer must be written in the language of the services  
C) Queries stop working as soon as an API gateway is added  
D) The composer has to know the tables of every service  

<details><summary>Answer</summary>

**A.** 📖 [API composition](https://microservices.io/patterns/data/api-composition.html), *Resulting context*.
</details>

**B4.** Azure's Materialized View page calls a view "completely disposable". Why?

A) It is deleted after each query to save storage costs  
B) Its data is always small enough to be typed in again by hand  
C) It is kept only in memory and never written to disk  
D) It can be rebuilt entirely from the source data  

<details><summary>Answer</summary>

**D.** 📖 [Materialized View](https://learn.microsoft.com/en-us/azure/architecture/patterns/materialized-view), *Solution*.
</details>

**B5.** What does the same page call the safest way to publish a regenerated view?

A) Keep serving the last complete one, validate the new one, then swap  
B) Empty the current view first and then fill it again as fast as possible  
C) Serve the new view at once and repair the differences later  
D) Update the current view in place, row by row, at night  

<details><summary>Answer</summary>

**A.** 📖 [Materialized View](https://learn.microsoft.com/en-us/azure/architecture/patterns/materialized-view), *Problems and considerations*.
</details>

**B6.** A signal that should refresh a view gets lost. What happens according to that page?

A) The view notices the gap and rebuilds itself completely  
B) The database rolls the source data back to the last refresh  
C) The view silently serves stale results, so monitor its age  
D) Readers get an error until somebody starts a refresh  

<details><summary>Answer</summary>

**C.** 📖 [Materialized View](https://learn.microsoft.com/en-us/azure/architecture/patterns/materialized-view), *Refresh signal reliability*.
</details>

**B7.** When does Azure advise against CQRS?

A) When there are many more reads than writes in the system  
B) When several teams work on the same product  
C) When the domain or its rules are simple and CRUD is enough  
D) When the read side needs a schema of its own  

<details><summary>Answer</summary>

**C.** 📖 [CQRS, Azure](https://learn.microsoft.com/en-us/azure/architecture/patterns/cqrs), *When to use this pattern*.
</details>

**B8.** What does Elasticsearch guarantee when one `_aliases` request removes an alias from one index and adds it to another?

A) The old index is deleted when the last search is done  
B) Both indexes answer for one refresh interval  
C) New searches wait until all the open requests on the old index have finished  
D) The swap is atomic: the alias never points to both or to none  

<details><summary>Answer</summary>

**D.** 📖 [Aliases](https://www.elastic.co/docs/manage-data/data-store/aliases), *Multiple actions*.
</details>

**B9.** What is `must_exist: true` on a remove action good for?

A) The whole request fails when the alias is not where you expect it  
B) The index is created automatically when it does not exist  
C) Only administrators are allowed to remove the alias  
D) The alias is kept until a new index has taken it over  

<details><summary>Answer</summary>

**A.** Without it the list may succeed partly. 📖 [Aliases](https://www.elastic.co/docs/manage-data/data-store/aliases), *Make the action list fail as a whole*.
</details>

**B10.** With `version_type=external`, when does Elasticsearch accept a document?

A) When its version is exactly one higher than the stored one  
B) When its version is higher than the stored one, or none is stored  
C) When the request also carries the current sequence number  
D) When its version is equal to the one of the last search  

<details><summary>Answer</summary>

**B.** 📖 [Index API](https://www.elastic.co/docs/api/doc/elasticsearch/operation/operation-index), *version_type*.
</details>

**B11.** GDPR Article 17: when may a company keep data although the person asks for erasure?

A) When the data is stored in an append-only system  
B) When a legal obligation requires the processing  
C) When the erasure would take more than one month  
D) When the customer has placed more than one order  

<details><summary>Answer</summary>

**B.** Paragraph 3 lists the exceptions; append-only storage is not one of them. 📖 [Art. 17 GDPR](https://gdpr-info.eu/art-17-gdpr/).
</details>

**B12.** According to the Conduktor article, when are tombstones useless for erasing a user from a compacted topic?

A) When the topic has more than one partition  
B) When the records are not keyed by the user id  
C) When the retention is shorter than 28 days  
D) When consumers use a schema registry  

<details><summary>Answer</summary>

**B.** A tombstone deletes one key. Our topic is keyed by order, hence the encryption keys. 📖 [GDPR and Kafka](https://www.conduktor.io/blog/gdpr-kafka-right-to-erasure).
</details>
