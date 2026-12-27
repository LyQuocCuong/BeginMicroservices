# Lab 22 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** A visit takes 4.9 seconds. A test runs with 100 virtual users who come back at once. How many visits per second is that?

A) About 20  
B) About 100  
C) About 490  
D) About 5  

<details><summary>Answer</summary>

**A.** Little's law: users inside = visits per second × time inside, so 100 / 4.9 = 20. 📖 README, bước 1
</details>

**A2.** What is the difference between an open and a closed model?

A) In the open one, arrivals do not wait for answers  
B) The open one runs over the internet, not on a laptop  
C) In the closed one, every user has a think time  
D) The open one never uses more users than the closed one  

<details><summary>Answer</summary>

**A.** In a closed model a new visit starts only when an old one ends. A slow shop therefore gets less load, exactly when it matters. 📖 README, bước 2
</details>

**A3.** Last year's test was green, and yet the shop broke. What had the test really shown?

A) That k6 was too slow for this shop  
B) That 100 customers per second are fine  
C) That 18 visits per second are fine  
D) That the thresholds were set too low  

<details><summary>Answer</summary>

**C.** The test was not wrong. It answered a question that nobody had asked. 📖 README, số đo
</details>

**A4.** Why does `black-friday.js` have the threshold `dropped_iterations: count==0`?

A) Dropped iterations are requests the shop has refused  
B) It keeps the number of virtual users from growing  
C) Without it, k6 would stop at the first slow answer  
D) Customers whom k6 cannot send appear in no latency  

<details><summary>Answer</summary>

**D.** When all users are stuck, k6 skips the start of new visits. The p95 of those who did get in then looks better than the truth. 📖 README, bước 2
</details>

**A5.** Both freeze tests plan 50 requests per second, and the shop stands still for 3 seconds. Why does the closed one report a good p99?

A) Its users were spread over several replicas  
B) Its 10 users recorded only 10 slow answers  
C) Its requests were sent before the pause began  
D) It removes the slowest one percent by itself  

<details><summary>Answer</summary>

**B.** 150 customers would have come in those 3 seconds. The 10 users were waiting politely and did not send them. That is coordinated omission. 📖 README, Break 2
</details>

**A6.** At 100 visits per second the product pages took seconds, although they need no invoice number. Why?

A) The row lock also stops everybody who reads products  
B) The bank was called for every product page too  
C) PostgreSQL had no CPU left for simple queries  
D) All connections were held by waiting checkouts  

<details><summary>Answer</summary>

**D.** Each waiting checkout keeps a connection of the pool. When the pool is empty, a page that only wants to read has to wait too. 📖 README, số đo
</details>

**A7.** We doubled the replicas twice, and the shop did not get faster. What is the reason?

A) All of them wait for the same row in one database  
B) New replicas need several minutes to warm up  
C) The DNS sends all visits to the first replica  
D) Half a CPU is not enough for a .NET service  

<details><summary>Answer</summary>

**A.** A replica brings its own CPU, but no second invoice counter. Work that must happen one after the other sets the limit. 📖 README, số đo
</details>

**A8.** The row lock was held for 0.3 seconds per checkout. How many checkouts per second can the whole shop do?

A) About 3 per replica  
B) About 3  
C) As many as there are connections  
D) About 30  

<details><summary>Answer</summary>

**B.** One at a time: 1 / 0.3 = 3.3. Nothing in this formula knows about replicas. 📖 README, bước 3
</details>

**A9.** Which value showed the bottleneck of this lab most clearly?

A) CPU of the PostgreSQL container  
B) Connections that wait for a lock  
C) Memory of the shop containers  
D) CPU of the shop containers  

<details><summary>Answer</summary>

**B.** Every CPU was mostly idle. A lock uses no CPU, no memory and no disk, so you have to ask PostgreSQL: `pg_stat_activity`, `wait_event_type = 'Lock'`. 📖 README, bước 3
</details>

**A10.** Why does the repaired checkout call the bank OUTSIDE a transaction?

A) Nobody else waits while the bank is thinking  
B) PostgreSQL ends each transaction after 300 ms  
C) A call inside would be sent twice by Npgsql  
D) The bank does not support database transactions  

<details><summary>Answer</summary>

**A.** The bank is as slow as before. The customer waits for it, but not for the bank calls of all the others. 📖 README, bước 4
</details>

**A11.** The order is saved as `pending` BEFORE the bank is asked. What is that good for?

A) The bank needs the row to check the amount  
B) After a crash we still know whom to ask about  
C) The invoice number can be reserved earlier  
D) The customer sees the page 300 ms sooner  

<details><summary>Answer</summary>

**B.** If the process dies after the bank has said yes, the money is gone from the customer's account. With a pending order, a job can find out. 📖 README, bước 4
</details>

**A12.** Why not use a PostgreSQL sequence for the invoice number?

A) A sequence cannot count beyond 32 bits  
B) A sequence gives each replica the same number  
C) A sequence locks its row longer than a table  
D) A rollback leaves a gap, and none are allowed  

<details><summary>Answer</summary>

**D.** `nextval` is never rolled back. That makes it fast, and wrong for this one requirement. If gaps are allowed, a sequence is the better choice. 📖 README, ⚖️
</details>

**A13.** What does the DEMAND of a visit on the shop CPU mean?

A) CPU seconds used, divided by visits  
B) The number of CPUs that a replica has  
C) The time a visit waits until a CPU is free  
D) The percentage of CPU at the highest load  

<details><summary>Answer</summary>

**A.** It is work without waiting. Response times explode near the limit, the demand does not. So it can be measured without breaking anything. 📖 README, bước 5
</details>

**A14.** A visit needs 11 ms of CPU, and a replica has 0.5 CPU. Where is the ceiling of one replica?

A) About 45 visits per second  
B) About 5 visits per second  
C) About 22 visits per second  
D) About 90 visits per second  

<details><summary>Answer</summary>

**A.** 0.5 / 0.011 = 45. It is the point of 100%, so nobody plans to go there. 📖 README, bước 5
</details>

**A15.** Why does the plan stop at 60% and not at 95%?

A) Docker takes the remaining 40% for itself  
B) Prometheus cannot measure higher values  
C) A CPU above 60% is slower per request  
D) Queues grow very fast near the end  

<details><summary>Answer</summary>

**D.** With random arrivals the response time grows like 1 / (1 − U): 2.5 times at 60%, 20 times at 95%. And the next peak is never announced. 📖 README, bước 5
</details>

**A16.** PostgreSQL seemed to need 3.4 ms per visit in a quiet test, and 1.6 ms in the test at full rate. Why?

A) k6 sends smaller requests at high rates  
B) The quiet test contained more checkouts  
C) Fixed costs were shared by more visits  
D) PostgreSQL gets more CPU when it is busy  

<details><summary>Answer</summary>

**C.** Background work goes on with or without customers. A quiet test makes the demand look too high, so measure again near the real load before you promise a number. 📖 README, bước 5
</details>

**A17.** `breakpoint.js` checks the p95 for each step of 10% by itself. What happens with one p95 for the whole test?

A) The checkouts are counted as product pages  
B) k6 refuses thresholds in a test that ramps up  
C) The good beginning hides the break for a long time  
D) The test stops too early, in the first seconds  

<details><summary>Answer</summary>

**C.** It happened in this lab: the old shop was at its limit near 44 visits per second. One p95 for everything noticed it at 73, the steps at 50. 📖 README, bước 2
</details>

**A18.** Why do all containers in this lab have a CPU limit?

A) Without one, the result is about the laptop  
B) Docker Compose refuses to scale without limits  
C) A limit makes the JIT compiler work faster  
D) k6 can only be started next to limited services  

<details><summary>Answer</summary>

**A.** A replica with all cores of your machine tells nothing about a replica in production. The limit is part of the measurement. 📖 README, bước 0
</details>

## Part B — From the 📚 links

**B1.** How does the k6 documentation estimate `preAllocatedVUs`?

A) Twice the number of CPUs of the load generator  
B) Rate × number of requests in one iteration  
C) Median iteration duration × rate, plus a reserve  
D) The rate of the scenario, rounded up to hundreds  

<details><summary>Answer</summary>

**C.** It is Little's law. The page adds that the duration grows during the test, so the allocation may turn out too small. 📖 k6, Arrival-rate VU allocation
</details>

**B2.** What does k6 advise about `maxVUs`?

A) Set it so that iterations are never dropped  
B) Always set it to ten times the pre-allocated users  
C) Use it instead of `preAllocatedVUs` in long tests  
D) Mostly avoid it; pre-allocate what you need  

<details><summary>Answer</summary>

**D.** Allocating users during the test costs CPU and memory, and that can skew the results. 📖 k6, Arrival-rate VU allocation
</details>

**B3.** Iterations are dropped late in a test, not at its beginning. What does k6 suggest as the likely reason?

A) The DNS answer of the target has run out  
B) The thresholds were evaluated too early  
C) Too few users were allocated from the start  
D) The system got slower, and iterations take longer  

<details><summary>Answer</summary>

**D.** At the beginning, the configuration is the usual reason. Later on, it is often the system under test. 📖 k6, Dropped iterations
</details>

**B4.** Why does k6 warn against breakpoint tests in an elastic cloud environment?

A) Elastic systems cannot run arrival-rate tests  
B) The cloud provider blocks fast rising traffic  
C) You may only find the limit of your bill  
D) The results cannot be compared between regions  

<details><summary>Answer</summary>

**C.** The environment grows with the test. The advice is to turn off elasticity for the test. 📖 k6, Breakpoint testing
</details>

**B5.** Which test finds memory leaks and full disks best, according to k6?

A) Smoke  
B) Soak  
C) Spike  
D) Breakpoint  

<details><summary>Answer</summary>

**B.** It holds a normal load for hours or days. Those problems need time, not height. 📖 k6, Soak testing
</details>

**B6.** What should the machine that runs k6 look like during a large test?

A) It runs next to the database it tests  
B) It has swap space for the virtual users  
C) At least 20% of its CPU stays idle  
D) Its CPU is used completely, to save money  

<details><summary>Answer</summary>

**C.** A generator without free CPU gets slow itself, and then you measure k6 and not the shop. 📖 k6, Running large tests
</details>

**B7.** From which moment does wrk2 measure the latency of a request?

A) From the time the previous answer came  
B) From the time its first byte was sent  
C) From the time it should have been sent  
D) From the time the connection was opened  

<details><summary>Answer</summary>

**C.** This corrects for coordinated omission: a request that had to wait behind a slow one shows this waiting. 📖 wrk2
</details>

**B8.** wrk2 shows a run with one pause of 1.4 seconds. How far apart are the two ways to measure the 99th percentile?

A) They are the same  
B) 200 times  
C) 10 times  
D) 2 times  

<details><summary>Answer</summary>

**B.** In the quiet run it was about 2 times. The common way hides exactly the bad moments. 📖 wrk2
</details>

**B9.** What do you need to know about the arrival process to use Little's law?

A) Practically nothing about its distribution  
B) That the customers are served in order  
C) That there is exactly one server  
D) That the arrivals follow a Poisson process  

<details><summary>Answer</summary>

**A.** It holds for averages in a stable system, whatever the distribution or the order of service. 📖 Wikipedia, Little's law
</details>

**B10.** Why does Google advise against capacity in "queries per second"?

A) The number is too large for most dashboards  
B) Queries per second cannot be measured exactly  
C) The cost of a query varies and changes with time  
D) Load balancers only understand percentages  

<details><summary>Answer</summary>

**C.** They measure capacity in resources instead, mostly CPU seconds. The lab does the same with its demand per visit. 📖 SRE book, Handling Overload
</details>

**B11.** What is goodput, in the Amazon Builders' Library?

A) All requests that are sent to the server  
B) Answers without errors that are still in time  
C) Requests that the load balancer has accepted  
D) The highest throughput ever measured  

<details><summary>Answer</summary>

**B.** Throughput counts everything that is offered. In an ideal overload test, goodput reaches a plateau and stays there. 📖 Using load shedding to avoid overload
</details>

**B12.** What does the pool sizing page of HikariCP recommend?

A) One connection for each user who is online  
B) As many connections as the database allows  
C) A pool that grows together with the traffic  
D) A small pool, and threads that wait for it  

<details><summary>Answer</summary>

**D.** The formula to start with is cores × 2 + disks. More connections than the database can work on only make it switch more. 📖 HikariCP, About Pool Sizing
</details>
