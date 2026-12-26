# Lab 13 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** 300 pages were stored at 11:55 with a TTL of 5 minutes. Why was the database hit at exactly 12:00?

A) They all expired in the same moment  
B) A TTL of 5 minutes is rounded to a full hour  
C) The replicas restarted at noon and lost Redis  
D) Redis evicts its keys in blocks of 300  

<details><summary>Answer</summary>

**A.** Same start, same TTL, same end. Jitter spreads the end. 📖 🔍 and TODO 1.
</details>

**A2.** ONE hot product expires while 2,000 people per second look at it. Why does jitter not help here?

A) The random time is always longer than the normal TTL of the key  
B) Jitter is ignored for keys that are read more than once a second  
C) There is only one expiry moment, and everybody misses in it  
D) Redis applies jitter by itself, so it would be applied twice  

<details><summary>Answer</summary>

**C.** Jitter separates many keys from each other. One key needs a single flight. 📖 🛠️ steps 1 and 2.
</details>

**A3.** About how many requests join a stampede on one key with plain cache-aside?

A) Exactly one per replica, because Redis serializes the readers  
B) As many as there are keys that expire in the same minute  
C) The size of the connection pool, no matter what the traffic is  
D) Arrival rate multiplied by the time one load takes  

<details><summary>Answer</summary>

**D.** Everybody who arrives until the first result is stored misses too. A slower query makes it bigger. 📖 🔍.
</details>

**A4.** 50 requests ask one replica for the same missing key through `HybridCache`. How often does the factory run?

A) Twice, once for memory and once for Redis  
B) Once per CPU core that handles one of the requests  
C) Once  
D) 50 times, but only the first result is stored  

<details><summary>Answer</summary>

**C.** One caller loads, the others wait for that result. 📖 `T2_HybridCacheTests`.
</details>

**A5.** Three replicas miss the same key at the same time through `HybridCache` with Redis behind it. How many loads are possible?

A) 0  
B) 9  
C) 1  
D) 3  

<details><summary>Answer</summary>

**D.** Coordination ends at the process. Redis shares results, not the knowledge that somebody is already loading. 📖 🛠️ step 2.
</details>

**A6.** What does `RemoveByTagAsync` do to the page that is stored in Redis?

A) It overwrites the page with an empty value for each tag  
B) Nothing: it stores a time, and older entries count as invalid  
C) It shortens the TTL of the page to one second  
D) It deletes the page at once and publishes a keyspace event  

<details><summary>Answer</summary>

**B.** Tag invalidation is logical. The old bytes stay until their TTL. 📖 🛠️ step 3.
</details>

**A7.** Replica 1 changes a price and invalidates the tag. No message is sent and nobody reads the page on replica 1 again. When does replica 2 show the new price?

A) When the entry in Redis has expired  
B) When its own memory entry has expired  
C) At its next request, because tags live in Redis  
D) Never, until replica 2 is restarted  

<details><summary>Answer</summary>

**A.** Replica 2 read the tag's time once and keeps it, so it accepts the old page from Redis again. Measured: 17 to 19 s with a memory TTL of 3 s. 📖 📏 price table.
</details>

**A8.** How does the lab make the other replicas show the new price quickly?

A) The changed page is written into the memory of all replicas over HTTP  
B) `HybridCache` is registered with a shared `IMemoryCache`  
C) Each replica hears a message and invalidates the tag itself  
D) The memory TTL is set to zero whenever a price has changed  

<details><summary>Answer</summary>

**C.** Only a replica can reach its own memory. Redis pub/sub is just the messenger. 📖 TODO 3.
</details>

**A9.** You replace pub/sub by Kafka and put all Catalog replicas into ONE consumer group. What goes wrong?

A) Messages are lost whenever a replica is slow  
B) Only one replica receives each invalidation  
C) The consumer group blocks until all replicas have answered  
D) Every replica receives each invalidation three times  

<details><summary>Answer</summary>

**B.** A group shares the work. Invalidation needs fan-out: a group (or queue) per replica. 📖 ⚖️ invalidation table.
</details>

**A10.** Why does `PriceChanges` commit to the database BEFORE it invalidates the cache?

A) It is faster, because the commit warms the page in Redis  
B) The cache needs the transaction id of the update as its tag  
C) PostgreSQL refuses updates while a tag is being invalidated  
D) Otherwise a reader in between stores the old price again  

<details><summary>Answer</summary>

**D.** After the invalidation the next reader loads. It must find the new price. 📖 `PriceChanges.ChangeAsync`.
</details>

**A11.** A query reads the old price, then the price changes and the tag is invalidated, then the query finishes. What does the cache hold?

A) Nothing, because results of old queries are thrown away  
B) The old price, until its TTL is over  
C) The new price, because the tag is newer than the query  
D) Both prices, one in memory and one in Redis  

<details><summary>Answer</summary>

**B.** The result counts as created after the invalidation. That is why a TTL stays necessary even with invalidation. 📖 `T3_InvalidationTests`.
</details>

**A12.** What does checkout do when the price in the database differs from the price the customer saw?

A) It charges the new price and mentions the difference on the invoice  
B) It invalidates the cache and repeats the order automatically  
C) It charges nothing and returns the current price to confirm  
D) It charges the price from the cache, since the customer saw it  

<details><summary>Answer</summary>

**C.** The cache may show a price, only the database may charge one, and the customer decides. 📖 TODO 4.
</details>

**A13.** The first version cached the page together with "your price" under `product:7:view`. What happened?

A) Dealers saw the public price only after a second click  
B) Each customer got an own copy, and Redis ran out of memory  
C) The key became too long and was not cached at all  
D) Everybody saw the price of whoever came first  

<details><summary>Answer</summary>

**D.** Personal data under a shared key is a data leak. 📖 `T4_MoneyTests`.
</details>

**A14.** Redis dies and the Redis client keeps its default settings. What do requests that miss in memory do?

A) They fail at once, and the page is loaded without any delay  
B) They wait up to 5 seconds before they turn to the database  
C) They are answered from the replica that still has the page  
D) They restart the connection and lose their place in the pool  

<details><summary>Answer</summary>

**B.** Commands wait in a backlog until the timeout (5,000 ms by default). `BacklogPolicy.FailFast` ends that. 📖 💥 Break 1.
</details>

**A15.** In the README tables (database near its limit), with the Redis guard alone (level 4), fewer pages failed than at level 3, but most ORDERS failed. Why?

A) Checkout waited for the invalidation messages of the pages  
B) The circuit breaker also stopped the calls to PostgreSQL  
C) Page queries took all database connections of the replica  
D) Orders are stored in Redis first and could not be written  

<details><summary>Answer</summary>

**C.** The guard removed the delay, so the full load reached the database at once. The gate limits it. 📖 💥 Break 1.
</details>

**A16.** Why is the timeout placed INSIDE the circuit breaker in `GuardedRedis`?

A) So that the breaker can cancel the timeout of other calls  
B) So that a slow answer is counted as a failure  
C) Because Polly runs the last strategy that was added first  
D) Because a timeout outside would also apply to PostgreSQL  

<details><summary>Answer</summary>

**B.** The breaker only sees outcomes. Without the inner timeout "slow" is never a failure. 📖 TODO 5.
</details>

**A17.** The database gate is full and the queue is full. What does the next page request get at level 5?

A) A `503` with `Retry-After`, at once  
B) An empty page with status 200, at once  
C) The page, after waiting for a free place  
D) A `504` after the customer's patience is over  

<details><summary>Answer</summary>

**A.** Turning a few away quickly keeps the rest fast. At level 6 most of them get an old page instead. 📖 TODO 6.
</details>

**A18.** At level 6 a page has passed its TTL. What does the request get, and what else happens?

A) An error, unless the refresh finishes within the timeout  
B) The old page at once; one background task fetches the new one  
C) The old page at once; each request starts its own refresh  
D) The new page, after waiting for the database like everybody else  

<details><summary>Answer</summary>

**B.** Stale-while-revalidate: nobody waits, and one refresh per key and replica is enough. 📖 TODO 7.
</details>

## Part B — From the 📚 links

**B1.** (HybridCache docs) `RemoveAsync` or `RemoveByTagAsync` was called on one server. What is NOT affected?

A) The in-memory cache of the current server  
B) The secondary cache that all servers share  
C) The in-memory cache of the other servers  
D) Entries that were stored with more than one tag  

<details><summary>Answer</summary>

**C.** The page says so in a note under "Cache storage". 📖 HybridCache.
</details>

**B2.** (HybridCache docs) What does the tag `*` mean in `RemoveByTagAsync("*")`?

A) Use the text before the star as a prefix filter  
B) Nothing: the star is rejected with an exception  
C) Invalidate all entries, even those without tags  
D) Invalidate every entry that has at least one tag  

<details><summary>Answer</summary>

**C.** It is a reserved wildcard for everything. Patterns such as `foo*` are not supported. 📖 HybridCache, "Removing all cache entries".
</details>

**B3.** (HybridCache docs) A value is larger than `MaximumPayloadBytes` (1 MB by default). What happens?

A) It is split over several keys with the same tag  
B) It is compressed until it fits the limit  
C) It is stored in memory only, without a log entry  
D) It is logged and not stored in the cache  

<details><summary>Answer</summary>

**D.** Same behaviour for keys longer than 1024 characters. 📖 HybridCache, "Limits".
</details>

**B4.** (HybridCache docs) When may `HybridCache` hand the same object instance to several callers?

A) The type is sealed and marked `[ImmutableObject(true)]`  
B) The entry option `ReuseInstances` is switched on  
C) The type is a record, no matter how it is declared  
D) The value came from Redis and not from the factory  

<details><summary>Answer</summary>

**A.** Otherwise every caller gets an own deserialized copy, to be safe. 📖 HybridCache, "Reuse objects".
</details>

**B5.** (HybridCache docs) Why should raw user input not be used as a cache key?

A) Redis cannot store keys that contain Unicode characters  
B) Keys from users are always longer than the key limit  
C) The hash of such a key is not stable between servers  
D) Attackers could flood the cache or reach data of others  

<details><summary>Answer</summary>

**D.** The page names unauthorized access and denial of service. 📖 HybridCache, "Cache key guidance".
</details>

**B6.** (AWS Builders' Library) What does "addicted to its cache" mean for a service?

A) It can no longer work when the cache is cold or gone  
B) It uses more than one cache technology at the same time  
C) It caches data that is never read a second time  
D) It writes to the cache more often than to its database  

<details><summary>Answer</summary>

**A.** The helper has silently become a critical part, and the systems behind it were scaled down. 📖 Caching challenges and strategies.
</details>

**B7.** (AWS Builders' Library) What is the idea of a soft TTL and a hard TTL?

A) Refresh after the soft one, but keep using the data until the hard one if the source fails  
B) Apply the soft one to readers and the hard one to writers of the same cached item  
C) Start with the soft one and switch to the hard one as soon as the hit ratio is high enough  
D) Use the soft one for memory and the hard one for Redis, so that both levels expire in turn  

<details><summary>Answer</summary>

**A.** The lab's `FreshUntil` and `KeepStale` are exactly these two. 📖 Caching challenges and strategies, "Cache expiration".
</details>

**B8.** (AWS Builders' Library) How does the load on the source behave with purely in-memory caches?

A) It grows with the number of servers  
B) It depends only on the number of keys  
C) It falls with the number of servers  
D) It is the same as with an external cache  

<details><summary>Answer</summary>

**A.** Every server fills its own cache. 📖 Caching challenges and strategies, "Local caches".
</details>

**B9.** (AWS Builders' Library) What do the authors do about an outage of the external cache?

A) Start a second external cache and copy the data from the first one  
B) Fall back to an in-memory cache, or cap the requests sent to the source  
C) Send all requests to the source, because that is what it was built for  
D) Return errors for all requests until the cache fleet is completely back  

<details><summary>Answer</summary>

**B.** Sending everything to the source causes the next outage. They also test with caching disabled. 📖 Caching challenges and strategies, "External caches".
</details>

**B10.** (FusionCache, Fail-Safe) `FailSafeThrottleDuration` is 1 minute and the database is down. What happens within that minute?

A) The entry is removed, and callers receive the default value  
B) The expired value is reused without asking the database again  
C) All callers wait, and get the new value when the minute is over  
D) The database is asked once per request, but errors are hidden  

<details><summary>Answer</summary>

**B.** It spares the database that is in trouble. `FailSafeMaxDuration` is the overall limit. 📖 FusionCache Fail-Safe.
</details>

**B11.** (FusionCache, Backplane) What does a backplane notification contain?

A) The list of nodes that have the entry in memory  
B) The full entry, but only when it is smaller than 1 KB  
C) The new value, so that nobody has to read Redis  
D) The key and the action, but not the value  

<details><summary>Answer</summary>

**D.** Small messages; a node that has the entry fetches the value itself. 📖 FusionCache Backplane.
</details>

**B12.** (RFC 5861) A response has `Cache-Control: max-age=600, stale-while-revalidate=30`. The copy is 615 seconds old. What may a cache do?

A) Serve it and revalidate in the background  
B) Serve it without contacting the origin for 600 more seconds  
C) Wait for the origin, because 600 seconds are over  
D) Serve it only when the origin returns an error  

<details><summary>Answer</summary>

**A.** Fresh until 600, usable while revalidating until 630. The error case is `stale-if-error`. 📖 RFC 5861, section 3.
</details>
