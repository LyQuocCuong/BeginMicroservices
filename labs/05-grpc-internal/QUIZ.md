# Lab 05 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The cart page asks Catalog for 40 prices with an `await` inside a `foreach`. What dominates the time on a real network?

A) Forty round trips, one after the other  
B) Parsing forty JSON documents on the client  
C) Opening forty TCP connections to Catalog  
D) Waiting for forty threads from the thread pool  

<details><summary>Answer</summary>

**A.** Each call waits for the previous one, so the round-trip time is paid 40 times. 📖 🔍 *Vì sao*.
</details>

**A2.** The team replaces the REST calls by gRPC but keeps the `foreach`. What happened in the measurements?

A) It became roughly forty times faster than before  
B) It failed, because gRPC forbids sequential calls  
C) It stayed about as slow as one-by-one REST  
D) It became about as fast as the REST batch  

<details><summary>Answer</summary>

**C.** The protocol does not remove a single round trip. Batching does. 📖 📏 *Số đo*.
</details>

**A3.** Sending the 40 REST calls in parallel already helps a lot. What does it NOT improve?

A) The number of round trips paid one after another  
B) The number of requests Catalog has to serve  
C) The use of more than one connection at a time  
D) The time the customer waits for the page  

<details><summary>Answer</summary>

**B.** Catalog still answers 40 requests and runs 40 queries per cart. 📖 `PriceTests.Parallel_is_still_forty_calls`.
</details>

**A4.** Why did one-by-one gRPC move MORE bytes per cart than one-by-one REST?

A) HTTP/2 cannot keep a connection open between calls  
B) gRPC sends every message twice for reliability  
C) Headers, trailers and frames outweigh a tiny body  
D) Protobuf writes the field names into each message  

<details><summary>Answer</summary>

**C.** Each call has a fixed cost. With one price per call, that cost is most of the traffic. 📖 📏 *Số đo*.
</details>

**A5.** The server implements `GetPrices` as a loop that calls `Find(sku)` for each SKU. What is wrong?

A) The deadline is restarted with every iteration  
B) The N+1 moved from the network to the database  
C) The response can no longer keep the requested order  
D) gRPC does not allow loops inside a unary method  

<details><summary>Answer</summary>

**B.** One call, still 40 queries. The test expects `Queries` to be 1. 📖 TODO 1.
</details>

**A6.** One of 40 SKUs in a batch no longer exists. What does this lab's contract do?

A) Fails the call with NOT_FOUND so that the cart notices  
B) Returns a price of 0 for it, so that the count still matches  
C) Retries the unknown SKU against Inventory  
D) Returns 39 prices and names the unknown SKU  

<details><summary>Answer</summary>

**D.** One stale product must not break the whole page. 📖 `unknown_skus` in `catalog.proto`.
</details>

**A7.** Why does `GetPrices` refuse more than 200 SKUs?

A) Round-robin only works below that number  
B) HTTP/2 allows at most 200 frames per call  
C) Protobuf cannot encode longer repeated fields  
D) An unlimited batch lets one caller tie up the service  

<details><summary>Answer</summary>

**D.** A batch API always needs an upper limit; larger lists are split by the client. 📖 TODO 1.
</details>

**A8.** `GetOffersAsync(request)` is called without a deadline and Inventory hangs. When does the call end?

A) After 30 seconds, the default of Kestrel  
B) After 100 seconds, the default of HttpClient  
C) When the HTTP/2 connection becomes idle  
D) When Inventory answers or something disconnects  

<details><summary>Answer</summary>

**D.** gRPC has no default deadline. 📖 💥 Break 1.
</details>

**A9.** The cart sets a 500 ms deadline, Catalog does not hand it on, Inventory hangs. What do the counters show after two seconds?

A) Everything idle, because deadlines spread by themselves  
B) Cart free, Catalog and Inventory still busy  
C) Cart waiting, Catalog and Inventory idle  
D) Cart and Catalog free, only the network still busy  

<details><summary>Answer</summary>

**B.** The customer got an answer, but two services still work for nobody. 📖 💥 Break 1.
</details>

**A10.** What does `EnableCallContextPropagation()` do for a gRPC client used inside a gRPC service?

A) It retries the outgoing call until the deadline  
B) It copies all request headers to the outgoing call  
C) It hands on the caller's deadline and cancellation  
D) It shares one connection between all services  

<details><summary>Answer</summary>

**C.** Every child call then ends together with its parent. 📖 TODO 4.
</details>

**A11.** The deadline has passed, but `GetStock` waits with `CancellationToken.None`. What happens on the server?

A) The method ends with DEADLINE_EXCEEDED at the next await  
B) The method keeps running although nobody waits  
C) The runtime stops the method with a thread abort  
D) Kestrel restarts the service instance  

<details><summary>Answer</summary>

**B.** The runtime can only raise a token; the method must listen to it. 📖 TODO 4.
</details>

**A12.** What ends the `WatchStock` stream in this lab?

A) The server closes it after the first full picture  
B) A default deadline of five minutes ends it  
C) The client cancels or disposes the call  
D) The server closes it when no stock has changed for a minute  

<details><summary>Answer</summary>

**C.** It has no end of its own, so the server must notice cancellation and remove the watcher. 📖 TODO 3.
</details>

**A13.** A watcher reads slowly while one SKU changes 10,000 times. What does it receive?

A) All 10,000 levels, as fast as it can read them  
B) An error, because its queue has overflowed  
C) The latest level, without the ones in between  
D) The first level, then nothing until it reconnects  

<details><summary>Answer</summary>

**C.** The watch remembers which SKUs changed, not every value. 📖 `StockWatch`.
</details>

**A14.** `double price = 2` was removed. An old client reads a new message. What price does it see?

A) An exception while parsing the message  
B) 0, without any error  
C) The last price it had read before  
D) The value of `price_cents`, converted  

<details><summary>Answer</summary>

**B.** A missing field gets its default value. Remove a field only after the last old client is gone. 📖 `ContractTests`.
</details>

**A15.** Why is `price_cents` declared `optional`?

A) Because proto3 rejects int64 fields without it  
B) Because Catalog may leave out prices to save bytes  
C) To tell "not sent" from "the price is 0"  
D) Because old servers need it to parse the message  

<details><summary>Answer</summary>

**C.** Without presence, a missing price would look like a free product. 📖 `CartPrices.ToCartPrice`.
</details>

**A16.** Field number 2 was a `double`. Somebody reuses it as `fixed64`. What does a new client read from an old message?

A) The old value, rounded to a whole number  
B) A huge wrong number and no error  
C) 0, because the types do not match  
D) A parse error that names field 2  

<details><summary>Answer</summary>

**B.** Both types use the same 64-bit wire type, so the bits are reinterpreted. 📖 `ContractTests`.
</details>

**A17.** Three replicas stand behind an L4 load balancer and 30 calls run at a time over one channel. How is the load split?

A) Two replicas share it, one is spare  
B) By CPU load, the idle replica first  
C) One third each, call by call  
D) One replica gets everything  

<details><summary>Answer</summary>

**D.** The balancer places connections, and there is only one. 📖 💥 Break 2.
</details>

**A18.** With 300 calls at a time, the same setup suddenly reached all replicas. Why?

A) The balancer noticed the load and moved the connection  
B) The channel switches from pick_first to round_robin  
C) The client opened more connections beyond 100 streams  
D) gRPC falls back to HTTP/1.1 under heavy load  

<details><summary>Answer</summary>

**C.** Kestrel allows 100 concurrent streams per connection; the .NET client then opens another. The split is still luck, not balancing. 📖 💥 Break 2.
</details>

## Part B — From the 📚 links

**B1.** According to the performance article, what should an app do with a `GrpcChannel`?

A) Create it once and reuse it for many calls  
B) Create one per call and dispose it afterwards  
C) Create one per thread to avoid contention  
D) Create one per service method and keep it  

<details><summary>Answer</summary>

**A.** A new channel means new socket, TCP, TLS and HTTP/2 setup. 📖 gRPC performance, *Reuse gRPC channels*.
</details>

**B2.** Why does the article advise against raising the server's limit of concurrent streams per connection?

A) The HTTP/2 specification forbids more than 100 streams  
B) Streams contend for writing, and packet loss blocks all of them  
C) Kestrel would silently fall back to HTTP/1.1  
D) Clients would then ignore their deadlines  

<details><summary>Answer</summary>

**B.** More connections are the better answer. 📖 gRPC performance, *Connection concurrency*.
</details>

**B3.** Which side can end a server streaming call early, and how?

A) The client, by cancelling the call  
B) Only the server, by returning from the method  
C) The client, by sending an empty message  
D) The client, by completing its request stream  

<details><summary>Answer</summary>

**A.** A server streaming call has no request stream to complete. 📖 gRPC performance, *Gracefully complete streaming calls*.
</details>

**B4.** What does the performance article say about large binary payloads in gRPC messages?

A) The whole message is loaded into memory first  
B) They must be encoded as base64 strings  
C) They are always compressed, so size hardly matters  
D) They are streamed from disk without being buffered  

<details><summary>Answer</summary>

**A.** Prefer chunks over a stream, or a plain HTTP endpoint. 📖 gRPC performance, *Binary payloads*.
</details>

**B5.** In .NET, which value does the `deadline` argument expect?

A) A UTC time at which the call expires  
B) A TimeSpan counted from the start of the call  
C) A local time in the time zone of the server  
D) A number of milliseconds, at most 30,000  

<details><summary>Answer</summary>

**A.** For example `DateTime.UtcNow.AddSeconds(5)`. 📖 Deadlines and cancellation, *Deadlines*.
</details>

**B6.** A call has retries configured and a deadline of 5 seconds. How do they combine?

A) The 5 seconds cover all attempts together  
B) The deadline only applies to the last attempt  
C) Each attempt gets its own 5 seconds  
D) Retries are switched off when a deadline is set  

<details><summary>Answer</summary>

**A.** When it passes, remaining retries are skipped. 📖 Deadlines and cancellation, *Deadlines and retries*.
</details>

**B7.** The propagated deadline leaves 10 seconds, and the child call sets its own of 5 seconds. Which one counts?

A) Neither: the conflict raises an exception  
B) The sum of both, 15 seconds  
C) The propagated one, because the parent decides  
D) The smaller one, 5 seconds  

<details><summary>Answer</summary>

**D.** The smallest deadline is used. 📖 Deadlines and cancellation, *Propagating deadlines*.
</details>

**B8.** Which balancer does a .NET channel use when no service config is given?

A) None: every call opens its own connection  
B) `round_robin`: all connections take turns  
C) `least_request`: the least busy connection is next  
D) `pick_first`: one successful connection takes all calls  

<details><summary>Answer</summary>

**D.** That is why a resolver alone does not spread the load. 📖 Client-side load balancing, *Configure load balancer*.
</details>

**B9.** When does the DNS resolver look up the addresses again by default?

A) When a connection is interrupted  
B) Every 30 seconds  
C) Before every gRPC call  
D) Only when the process restarts  

<details><summary>Answer</summary>

**A.** To find new pods sooner, set a refresh interval. 📖 Client-side load balancing, *DNS address caching*.
</details>

**B10.** Which change to a gRPC service gives existing clients an UNIMPLEMENTED status?

A) Changing `csharp_namespace`  
B) Renaming the package or a method  
C) Adding a second service to the same server  
D) Adding a field to a response message  

<details><summary>Answer</summary>

**B.** Package, service and method names form the URL. 📖 Versioning gRPC services, *Protocol breaking changes*.
</details>

**B11.** Why does the Protobuf guide suggest field numbers 1 to 15 for fields that are set often?

A) Their tag takes one byte instead of two  
B) They keep their value when a client is outdated  
C) They are the only numbers that can be reserved  
D) They are parsed before all other fields  

<details><summary>Answer</summary>

**A.** Numbers 16 to 2047 need two bytes. 📖 Protobuf proto3 guide, *Assigning field numbers*.
</details>

**B12.** How can a browser app use a gRPC service, according to the documentation?

A) Directly, if the page is served from the same origin  
B) Only through a WebSocket that carries Protobuf  
C) Directly, once the server offers HTTP/2 over TLS  
D) Through gRPC-Web or JSON transcoding  

<details><summary>Answer</summary>

**D.** Browsers do not give enough control over HTTP/2 requests. 📖 Use gRPC in browser apps.
</details>
