# Lab 07 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** On the Friday of the incident the home page never called Payment. Why was it slow?

A) Payment and Ordering shared one PostgreSQL server that ran out of CPU  
B) The load balancer removed Ordering because its health check had failed  
C) Checkouts kept all database connections of Ordering while they waited  
D) The thread pool of Web was blocked by synchronous calls to Payment  

<details><summary>Answer</summary>

**C.** A checkout held a transaction open during the HTTP call, so 30 waiting checkouts emptied the pool of 30. 📖 🔍 *Vì sao*.
</details>

**A2.** 40 checkouts per second each hold a connection for 5 seconds. How many connections would the pool need?

A) About 8, because 40 divided by 5 is 8  
B) About 40, one for each new checkout per second  
C) About 200  
D) About 45, the rate plus the seconds  

<details><summary>Answer</summary>

**C.** Little's law: in progress = arrival rate × time in the system = 40 × 5. 📖 🔍 *Vì sao*.
</details>

**A3.** Why does the header carry "milliseconds that remain" instead of the clock time of the deadline?

A) Clocks of two servers differ, a duration does not depend on them  
B) Proxies are allowed to delete headers that contain a date  
C) A duration lets every service add its own extra waiting time  
D) A clock time does not fit into an HTTP header without encoding  

<details><summary>Answer</summary>

**A.** An absolute deadline needs synchronized clocks. The price of a duration: network time is not counted. 📖 TODO 1.
</details>

**A4.** A request arrives with <code>X-Budget-Ms: 90000</code>, and the service allows itself 2 seconds. What does it use?

A) 92 seconds, because budgets of a chain are added up  
B) 2 seconds, the smaller limit  
C) 46 seconds, the average of both sides  
D) 90 seconds, since the caller always decides  

<details><summary>Answer</summary>

**B.** The caller may shorten the time, never extend what the service is willing to spend. 📖 `RequestBudget.Accept`.
</details>

**A5.** Why does the budget handler sit INSIDE the retry strategy?

A) Because the retry strategy deletes unknown headers before it repeats a call  
B) So that the header is written once and then stays the same for all attempts  
C) Because a DelegatingHandler cannot be registered in any other place  
D) So that every attempt sends the time that is left at that moment  

<details><summary>Answer</summary>

**D.** The second attempt has less time than the first. 📖 `BudgetHandler`.
</details>

**A6.** What does Polly do when a <code>TimeoutGenerator</code> returns zero?

A) It cancels the call immediately with an exception  
B) It applies no timeout at all  
C) It refuses to build the pipeline at startup  
D) It falls back to a default timeout of 30 seconds  

<details><summary>Answer</summary>

**B.** Zero or less means "do nothing", so a spent budget must be rounded up to 1 ms. 📖 `TimeLeft`.
</details>

**A7.** A circuit breaker is configured, but no attempt timeout. Payment becomes very slow. What happens to the circuit?

A) It stays closed, because nothing has failed yet  
B) It opens as soon as ten calls are in progress at once  
C) It opens, because the breaker measures the response time  
D) It goes half-open and lets one call through at a time  

<details><summary>Answer</summary>

**A.** The breaker counts failures. A slow call becomes a failure only when a timeout ends it. 📖 test `Without_a_timeout_the_circuit_never_notices_a_slow_service`.
</details>

**A8.** Why is the bulkhead the outermost strategy and has no queue?

A) The outermost strategy is the only one that can see the status code of the response  
B) A queue is only supported by the rate limiter of ASP.NET Core, never by the one of Polly  
C) It has to run before the circuit breaker so that rejected calls open the circuit sooner  
D) One permit covers a call with its retries, and a full bulkhead must answer at once  

<details><summary>Answer</summary>

**D.** A waiting room in front of a sick service only moves the queue. 📖 TODO 4.
</details>

**A9.** In the lab a retry budget has ratio 0.1 and a reserve of 10. Every one of 200 calls fails, and up to 3 tries are allowed. How many calls reach Payment?

A) Exactly 200, because the budget forbids retries  
B) About 230  
C) Exactly 600, since each call may be tried three times  
D) About 420, because every second call is retried once  

<details><summary>Answer</summary>

**B.** 200 first tries + 10 from the reserve + about 10% of 200. 📖 test `When_everything_fails_…`.
</details>

**A10.** Which answer of Payment does Ordering NOT retry?

A) 502, because the bank reported a system error  
B) 503 with a Retry-After header, "I am full"  
C) A connection that was refused during a deployment  
D) An attempt that was ended by its own timeout  

<details><summary>Answer</summary>

**B.** Asking a full service again at once makes it fuller. The order becomes "payment pending" instead. 📖 `IsOverloaded`.
</details>

**A11.** The call to Payment timed out. What does Ordering know about the money?

A) It has moved, because the bank always finishes  
B) Nothing: it may or may not have moved  
C) It will be paid back by the bank automatically  
D) It has not moved, because the call was cancelled  

<details><summary>Answer</summary>

**B.** Therefore the answer is `Unknown`, and the next attempt uses the same order id. 📖 `PaymentAnswer`.
</details>

**A12.** Two attempts for one order run at the same moment and both find no payment in the database. What prevents the second charge?

A) Both send the order id as idempotency key to the bank  
B) The second attempt waits for a lock on the payments table  
C) The bulkhead allows only one call for each customer  
D) The primary key of the payments table stops the bank  

<details><summary>Answer</summary>

**A.** The database check alone has a gap. The bank charges once per key. 📖 TODO 5.
</details>

**A13.** Payment stops listening to the caller's CancellationToken once it talks to the bank. Why?

A) A cancelled token would close the pooled connection to PostgreSQL  
B) Money may already be moving, and stopping half-way leaves the result unknown  
C) The bank's library does not accept a CancellationToken as a parameter  
D) The request budget may only be read once for every incoming request  

<details><summary>Answer</summary>

**B.** Cancel while waiting in line, never in the middle of a side effect. 📖 `ChargePayment`.
</details>

**A14.** A customer's card is declined while the fallback "accept the order, collect later" is active. What is the right answer?

A) 202, because the background worker will try the card again  
B) 200, because the order itself was saved correctly  
C) 503, because Payment did not return a success  
D) 402, because a decline is a real answer  

<details><summary>Answer</summary>

**D.** A fallback is for "unknown", never for a clear "no". 📖 `SaveFirstAsync`.
</details>

**A15.** Three tiers each try three times and the bank fails every call. How many calls does one click cause at the bank?

A) 12, the first try plus the retries of each tier  
B) 9, three tiers times three tries  
C) 27  
D) 3, because the lower tiers share one counter  

<details><summary>Answer</summary>

**C.** The attempts multiply: 3 × 3 × 3. 📖 💥 *Break 1*.
</details>

**A16.** The bank was healthy again, yet the shop stayed broken. What kept it broken?

A) Retries plus a line of expired requests used up the capacity  
B) The circuit breaker stayed open and blocked all new checkouts  
C) PostgreSQL still held the locks of the transactions that had failed  
D) The bank had locked the merchant account after too many errors  

<details><summary>Answer</summary>

**A.** The trigger was gone, but the load that it had created fed itself: a metastable state. 📖 💥 *Break 2*.
</details>

**A17.** For which request does the lab use hedging?

A) Placing an order, because checkouts matter most  
B) Charging a card, because the bank is the slowest part  
C) Reading an order, with at most one extra request  
D) Every request, since hedging replaces the timeout  

<details><summary>Answer</summary>

**C.** A second copy must be harmless, and it costs extra load. 📖 🛠️ *Hedging*.
</details>

**A18.** When would you leave out bulkhead, breaker and retry budget?

A) Several pages use the same connection pool, but only one calls it  
B) One small app calls one dependency that every page needs anyway  
C) The traffic has high peaks and the dependency has a fixed capacity  
D) The dependency belongs to another company and is reached by internet  

<details><summary>Answer</summary>

**B.** If nothing can work without the dependency, there is nothing to protect. Timeouts stay. 📖 ⚖️ *Khi nào không cần*.
</details>

## Part B — From the 📚 links

**B1.** According to the SRE chapter, what is the most common cause of cascading failures?

A) A network partition between two datacenters  
B) A wrong entry in the service discovery system  
C) Overload  
D) A bug in the health check of the load balancer  

<details><summary>Answer</summary>

**C.** Most cases are overload or a variation of it. 📖 SRE book, *Server Overload*.
</details>

**B2.** The SRE chapter describes database, backend, frontend and JavaScript, where three layers each make 4 attempts. How many attempts can reach the database?

A) 256, because the database is a layer as well  
B) 12, because the attempts are added  
C) 64  
D) 27, because only the retries multiply  

<details><summary>Answer</summary>

**C.** 4 × 4 × 4: attempts multiply over the layers. 📖 SRE book, *Retries*.
</details>

**B3.** Server A has a 30-second deadline, works for 7 seconds, then calls B. B works for 4 seconds, then calls C. Which deadline does C get with deadline propagation?

A) 23 seconds, only the time spent in A is deducted  
B) 19 seconds  
C) 26 seconds, only the time spent in B is deducted  
D) 30 seconds, every call gets the original value  

<details><summary>Answer</summary>

**B.** The whole tree shares one absolute deadline: 30 − 7 − 4. 📖 SRE book, *Deadline propagation*.
</details>

**B4.** In the bimodal latency example 5% of requests never finish and the deadline is 100 seconds. What is the result?

A) 5% of all requests fail, as one would expect  
B) No request fails, but the mean latency doubles  
C) All requests fail when the first deadline has passed  
D) About 80% of all requests fail  

<details><summary>Answer</summary>

**D.** The stuck requests would need 5,000 threads; there are 1,000. 📖 SRE book, *Bimodal latency*.
</details>

**B5.** When does the SRE chapter advise you to use the "drop traffic" step?

A) In a true cascading failure that nothing else fixes, best after the trigger is repaired  
B) Only during planned maintenance windows, since customers must never see an error page  
C) Never in production, because the load balancer can no longer measure the health of the tasks  
D) As the first reaction to any alert, because it is the cheapest and fastest measure there is  

<details><summary>Answer</summary>

**A.** It is a big hammer: cut the load hard, let servers become healthy, ramp up slowly. 📖 SRE book, *Drop Traffic*.
</details>

**B6.** How does the AWS article recommend you choose a timeout?

A) Take the mean latency of the last hour and multiply it by two for safety  
B) Start with 30 seconds and lower it each time a customer complains  
C) Use the same fixed value everywhere so that operators can remember it  
D) Pick an acceptable rate of false timeouts and take that latency percentile  

<details><summary>Answer</summary>

**D.** 0.1% false timeouts → p99.9 of the downstream service. 📖 AWS, *Timeouts*.
</details>

**B7.** Why does the AWS article call retries "selfish"?

A) The client spends more of the server's time to improve its own chance  
B) The client hides its errors from the monitoring of the server  
C) The client keeps the response in a cache and does not share it  
D) The client blocks other threads in its own process while it waits  

<details><summary>Answer</summary>

**A.** That is fine for rare failures and harmful under overload. 📖 AWS, *Retries and backoff*.
</details>

**B8.** What does the AWS article say about circuit breakers?

A) They add modes that are hard to test and can delay recovery  
B) They are the only safe protection against a retry storm  
C) They should replace timeouts in every service-to-service call  
D) They work well only together with a central configuration store  

<details><summary>Answer</summary>

**A.** Amazon limits retries locally with a token bucket instead. 📖 AWS, *Retries and backoff*.
</details>

**B9.** What is jitter for?

A) It spreads retries out, so that clients do not all come back at once  
B) It shortens the total waiting time of a single client after a failure  
C) It protects the request against changes while it is on the network  
D) It makes every client retry in the same order as the first attempts  

<details><summary>Answer</summary>

**A.** Backoff alone keeps the clients synchronized. 📖 AWS, *Jitter*.
</details>

**B10.** What is the order of strategies in the .NET standard resilience handler, from the outside to the inside?

A) Retry, rate limiter, circuit breaker, attempt timeout, total timeout  
B) Total timeout, attempt timeout, rate limiter, circuit breaker, retry  
C) Rate limiter, total timeout, retry, circuit breaker, attempt timeout  
D) Circuit breaker, retry, total timeout, rate limiter, attempt timeout  

<details><summary>Answer</summary>

**C.** The breaker is inside the retry and sees every attempt. 📖 .NET docs, *Standard resilience handler defaults*.
</details>

**B11.** Which HTTP methods does the .NET standard resilience handler retry by default?

A) Only GET, HEAD and OPTIONS  
B) None until you name them  
C) All except POST and PATCH  
D) All of them, also POST  

<details><summary>Answer</summary>

**D.** Use `DisableFor` or `DisableForUnsafeHttpMethods` when a repeated write is harmful. 📖 .NET docs, *Disable retries*.
</details>

**B12.** In "Handling Overload", which layer should retry a rejected request?

A) Only the browser, because it knows what the user wants  
B) Every layer, but with a longer waiting time further up  
C) Only the layer that rejected it, after a short pause  
D) Only the layer directly above the one that rejects it  

<details><summary>Answer</summary>

**D.** Other layers get an "overloaded; don't retry" error, which avoids a combinatorial explosion. 📖 SRE book, *Handling Overload*, *Deciding to Retry*.
</details>
