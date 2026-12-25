# Lab 06 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Renaming a service used to break the web shop. What changes after this lab?

A) The service keeps answering on both names from then on  
B) The web team ships a new bundle with the new address  
C) Only the DNS cache of the browsers has to be cleared  
D) Only one cluster address in the gateway configuration  

<details><summary>Answer</summary>

**D.** The browser knows one address. Routes map the public path to a cluster. 📖 TODO 1.
</details>

**A2.** `"Transforms": [ { "PathRemovePrefix": "/api" } ]` on the route `orders` means that Ordering receives…

A) a redirect from `/api/orders/1` to `/orders/1`  
B) `/api/orders/1`, plus a header with the prefix  
C) `/1`, because the matched part is removed  
D) `/orders/1` for a request to `/api/orders/1`  

<details><summary>Answer</summary>

**D.** The public URL space and the internal one are independent. 📖 `appsettings.json`.
</details>

**A3.** A caller sends `X-Client-Id: globex` together with the key of acme. What does Ordering see?

A) `globex`, because YARP copies headers unchanged  
B) nothing, because the request ends with a 401  
C) `acme`, because the gateway replaces the header  
D) both values, in the order in which they were set  

<details><summary>Answer</summary>

**C.** Services trust this header, so the gateway must never let a caller fill it. 📖 `ClientHeaders.ForwardAsync`.
</details>

**A4.** Why does the identity middleware run before `UseRateLimiter`?

A) The limiter removes the API key from the request  
B) Middleware that can answer 401 must always be first  
C) The limiter needs the client to choose the counter  
D) YARP reads the key only when no limiter ran before it  

<details><summary>Answer</summary>

**C.** Partitioning is per client. Without an identity there is only the IP address. 📖 `GatewayApp`.
</details>

**A5.** What is the partition key of the rate limiter good for?

A) Each replica gets its own share of the total permits  
B) Each client uses up its own permits, not those of others  
C) Each request gets a permit in the order of its arrival  
D) Each route gets a counter, however many clients call it  

<details><summary>Answer</summary>

**B.** One shared counter would let acme lock out every shop customer. 📖 🛠️ step 3.
</details>

**A6.** Which status does the ASP.NET Core middleware send for a refused request if you configure nothing?

A) 403  
B) 503  
C) 429  
D) 408  

<details><summary>Answer</summary>

**B.** `RejectionStatusCode` defaults to 503, which tells the partner that WE are broken. 📖 TODO 3.
</details>

**A7.** Three gateway replicas, each with an in-memory limit of 100 per second. acme sends 500 per second, spread evenly. How much gets through?

A) About 100 per second  
B) All 500 per second  
C) About 300 per second  
D) About 167 per second  

<details><summary>Answer</summary>

**C.** Every replica counts only what it sees itself. 📖 💥 Break 1.
</details>

**A8.** Someone sets the in-memory limit to `100 / 3` per replica instead of using a shared store. When does this go wrong?

A) When two clients send their requests in the same second  
B) When replicas are added or traffic is spread unevenly  
C) When a client stays below its limit for a long time  
D) When the gateway handles more than one route per client  

<details><summary>Answer</summary>

**B.** Autoscaling changes the divisor, sticky connections skew the split. It is fine as a fallback. 📖 ⚖️.
</details>

**A9.** Why do `INCR` and `PEXPIRE` sit in one Lua script?

A) No crash or other replica can come between the two  
B) A script is stored in memory and needs no network call  
C) Redis does not accept `PEXPIRE` outside of a script  
D) Two commands could be sent to two different Redis nodes  

<details><summary>Answer</summary>

**A.** A crash in between would leave a counter that never expires. 📖 `RedisCounter`.
</details>

**A10.** The script checks `PTTL < 0` instead of `count == 1`. What does it gain?

A) It also repairs a counter that has lost its expiry  
B) It saves one of the commands on every request  
C) It avoids counting the requests that are refused  
D) It lets the window slide with each new request  

<details><summary>Answer</summary>

**A.** With `count == 1` a leaked key at 1000 would refuse its client forever. 📖 test `A_counter_left_without_expiry…`.
</details>

**A11.** Why does `RedisFixedWindowLimiter.AttemptAcquireCore` always refuse?

A) The middleware then calls the async method, which may await  
B) A refusal there is how the 429 response gets its body  
C) The middleware needs one refusal to start a new window  
D) Redis allows only one permit per request in sync mode  

<details><summary>Answer</summary>

**A.** The first attempt is synchronous; asking Redis there would block a thread. 📖 `RedisFixedWindowLimiter`.
</details>

**A12.** Redis stops answering. What does this gateway do with a request of acme?

A) It holds the request until Redis answers or 5 s are over  
B) It lets the request pass without counting it at all  
C) It answers 503 until the shared counter is back  
D) It counts in memory, with a third of the limit per replica  

<details><summary>Answer</summary>

**D.** Roughly right beats "no limit" and "shop closed". 📖 TODO 7, ADR-007.
</details>

**A13.** For which endpoint would you rather refuse requests while the counter is unavailable?

A) A login that is protected against guessing passwords  
B) The health endpoint that the load balancer calls  
C) The product list that is shown on the home page  
D) The order page that customers open after paying  

<details><summary>Answer</summary>

**A.** Fail closed where an unlimited caller does more harm than a refused one. 📖 🛠️ step 7.
</details>

**A14.** Redis hangs: connections stay open, nothing answers. What protects the latency of the gateway?

A) The health check of the container, which restarts Redis at once  
B) An own short deadline, then a pause before Redis is tried again  
C) The Lua script, which stops itself when it runs for too long  
D) The connection pool, which opens another connection for each call  

<details><summary>Answer</summary>

**B.** Without them each request waits for the 5 s default of the client library. 📖 `TryCountAsync`.
</details>

**A15.** Shipping answers 500 while a customer opens the order page. What should the BFF send?

A) 502, because one of the three services has failed  
B) 503 with a `Retry-After`, so the browser tries again  
C) 200 with an empty shipment, as if nothing had been sent  
D) 200 with the order and a note that the shipment is missing  

<details><summary>Answer</summary>

**D.** A silent gap looks like "not shipped yet". `missing` says what is unknown and why. 📖 TODO 4.
</details>

**A16.** Shipping answers 404 for order 4. Why is this NOT listed in `missing`?

A) The BFF ignores every status code of optional services  
B) A 404 is cached, so the section will be filled later on  
C) It is a valid answer: the order has not been shipped yet  
D) The order service already reported it with its status  

<details><summary>Answer</summary>

**C.** "There is none" and "I could not find out" are different facts. 📖 `ShippingClient`.
</details>

**A17.** Why does an incomplete page carry `Cache-Control: no-store`?

A) Otherwise the BFF keeps the failed request open in the background  
B) Otherwise the browser refuses to show a page without a shipment  
C) Otherwise the gap may still be shown after the service recovered  
D) Otherwise the gateway counts the page twice for the rate limit  

<details><summary>Answer</summary>

**C.** A cached hole outlives the outage. 📖 `BffApp`.
</details>

**A18.** A free-shipping promotion was built into the gateway. Partners saw a fee of 0, the web shop 30,000 for the same order. Why?

A) The gateway cached the old fee for the requests of the web shop  
B) The rule rounded the total before it was compared with the limit  
C) The web shop has a different rate limit from the partner's API  
D) The BFF calls Ordering directly and never passes the gateway rule  

<details><summary>Answer</summary>

**D.** A rule belongs to the service that owns the data, so every door gives the same answer. 📖 💥 Break 2.
</details>

## Part B — From the 📚 links

**B1.** According to the YARP overview, what does a reverse proxy do with the connection of a client?

A) It ends it and uses a new one towards the destination  
B) It keeps it and copies the packets to the destination  
C) It hands it over to the destination after routing it  
D) It upgrades it to HTTP/3 before it is forwarded  

<details><summary>Answer</summary>

**A.** Inbound connections are terminated, outbound ones are pooled. 📖 YARP overview, *How a reverse proxy handles HTTP*.
</details>

**B2.** Which strength does the YARP overview name for teams that already work with .NET?

A) It runs without a server process inside each service  
B) It is configured with the same files as IIS  
C) It is built on ASP.NET Core and extended with C# code  
D) It generates typed clients for the services behind it  

<details><summary>Answer</summary>

**C.** Customization and extensibility in familiar C#. 📖 YARP overview, *Why choose YARP*.
</details>

**B3.** Why can a proxy hold long-lived connections to the backend while clients come and go, according to the YARP overview?

A) Inbound and outbound connections are independent  
B) HTTP/1.1 requires that connections stay open  
C) The backend opens the connections to the proxy  
D) Clients share one inbound connection between them  

<details><summary>Answer</summary>

**A.** Connection lifetimes and even HTTP versions may differ on both sides. 📖 YARP overview, *Connection abstraction*.
</details>

**B4.** How does a YARP route select a rate limiter?

A) By a header that the destination returns with its answer  
B) By the order in which the routes are written in the file  
C) By the name of an ASP.NET Core policy in the route config  
D) By a limiter that YARP implements for each cluster  

<details><summary>Answer</summary>

**C.** YARP names the policy, the ASP.NET Core middleware does the rest. 📖 YARP rate limiting, *Configuration*.
</details>

**B5.** A YARP route has `"RateLimiterPolicy": "disable"`. What applies to it?

A) Only the default limiter of the application  
B) A limiter that refuses all its requests  
C) The limiter of the cluster it belongs to  
D) No limiter at all, not even the default one  

<details><summary>Answer</summary>

**D.** The value switches off every policy for the route. 📖 YARP rate limiting, *Disable Rate Limiting*.
</details>

**B6.** What does the ASP.NET Core documentation say about a *global* limiter in an app with three instances?

A) It covers all requests to one instance, not the whole app  
B) It is applied only to the instance that started first  
C) It is shared by the instances through data protection  
D) It is divided evenly between the instances at start-up  

<details><summary>Answer</summary>

**A.** The effective limit is the configured one times the number of instances. 📖 ASP.NET Core rate limiting, *multiple app instances*.
</details>

**B7.** Which limiter in ASP.NET Core does NOT cap the number of requests in a period of time?

A) The sliding window limiter  
B) The concurrency limiter  
C) The token bucket limiter  
D) The fixed window limiter  

<details><summary>Answer</summary>

**B.** It limits only how many run at the same moment. 📖 ASP.NET Core rate limiting, *algorithms*.
</details>

**B8.** How far does rate limiting help against distributed denial of service, according to the ASP.NET Core documentation?

A) It has no effect, because attackers never reach the app  
B) It mitigates some load but does not replace a DDoS service  
C) It is enough as long as the queue limit is set to zero  
D) It is enough as soon as requests are partitioned by IP  

<details><summary>Answer</summary>

**B.** Many sources flood the app; use a dedicated protection in addition. 📖 ASP.NET Core rate limiting, *Prevent DDoS attacks*.
</details>

**B9.** Who should own a BFF, according to the Azure pattern?

A) A separate team that serves all interfaces  
B) The backend team with the most endpoints  
C) The platform team that runs the gateway  
D) The frontend team whose interface it serves  

<details><summary>Answer</summary>

**D.** Then language, release rhythm and priorities follow the interface. 📖 Backends for Frontends, *Solution*.
</details>

**B10.** When might the Backends for Frontends pattern NOT be suitable?

A) When the mobile app and the desktop differ a lot  
B) When all interfaces make the same or similar requests  
C) When a shared backend is expensive to maintain  
D) When one interface needs another programming language  

<details><summary>Answer</summary>

**B.** Then separate BFFs mostly duplicate code. 📖 Backends for Frontends, *When to use this pattern*.
</details>

**B11.** Which price of a BFF does the Azure pattern name for latency?

A) A slower TLS handshake for each mobile client  
B) An extra network hop between client and services  
C) A lock that serializes calls to the same service  
D) A queue in front of each interface's requests  

<details><summary>Answer</summary>

**B.** Check your service-level objectives before adding the service. 📖 Backends for Frontends, *Problems and considerations*.
</details>

**B12.** What does the Gateway Offloading pattern say about business logic?

A) It never belongs in the gateway  
B) It belongs there if it needs no database  
C) It belongs there only while a promotion runs  
D) It belongs there if two services share it  

<details><summary>Answer</summary>

**A.** Offload what services share technically, such as TLS or throttling. 📖 Gateway Offloading, *Problems and considerations*.
</details>
