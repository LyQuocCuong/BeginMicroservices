# Lab 02 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Why could the Inventory team not simply change its own tables before this lab?

A) The tables had no primary key to copy them by  
B) PostgreSQL locks a schema that has foreign keys  
C) A schema can only be altered by its first owner  
D) Another team's report joined them directly  

<details><summary>Answer</summary>

**D.** A table that others read is a public contract nobody agreed to. 📖 🔍 *Vì sao*.
</details>

**A2.** In phase `DualWrite`, which database decides whether an order gets its stock?

A) Whichever of the two answers the request first  
B) The old one; the new one only receives a copy  
C) The new one; the old one only receives a copy  
D) Both, and the order fails when they disagree  

<details><summary>Answer</summary>

**B.** There is always exactly one primary. The copy never takes part in the decision. 📖 🛠️ step 1.
</details>

**A3.** The copy to the new database fails during `DualWrite`. What does the customer notice?

A) A slower order, because the copy is retried until it works  
B) An error 500, because both writes must succeed  
C) Nothing: the failure is counted and repaired later  
D) A rejected order, because the stock is released again  

<details><summary>Answer</summary>

**C.** The order is already safe in the primary. Verify and repair close the gap. 📖 `Inventory.CopyAsync`.
</details>

**A4.** A backfill page is read, then an order changes one of its rows, then the page is written. What keeps the newer row?

A) The upsert only applies a higher version  
B) The backfill holds a lock on every row of the page  
C) The order waits until the whole page has been written  
D) The new database rejects rows that already exist  

<details><summary>Answer</summary>

**A.** Dual write and backfill may arrive in any order; the version decides. 📖 TODO 1.
</details>

**A5.** Without the version check in the upsert, the rehearsal ended with a handful of differing rows. Why so few?

A) Only rows ordered between read and write of a page are hit  
B) Dual writes are always slower than the backfill pages  
C) The backfill silently skips rows with a conflict  
D) PostgreSQL repairs most of the conflicts on its own  

<details><summary>Answer</summary>

**A.** The window is a few milliseconds per page. Rare and silent is the worst kind of data bug. 📖 💥.
</details>

**A6.** Why do reservations need no version column?

A) They have a foreign key that keeps them in step  
B) They only move from active to released, never back  
C) They are written by one single thread  
D) They are never copied by the backfill at all  

<details><summary>Answer</summary>

**B.** A one-way state can be merged in any order: released wins. 📖 `StockStore.ApplyAsync`.
</details>

**A7.** Why does the backfill page with `WHERE sku > last ORDER BY sku LIMIT n` instead of `OFFSET`?

A) `OFFSET` is not allowed inside a transaction  
B) Keyset paging returns the rows without any ordering  
C) The cost of a page does not grow with its position  
D) `OFFSET` takes a write lock on the skipped rows  

<details><summary>Answer</summary>

**C.** `OFFSET` reads and throws away everything before the page, and shifts when rows are inserted. 📖 TODO 3.
</details>

**A8.** What must be running BEFORE the backfill starts?

A) The composed report  
B) The removal of the old tables  
C) The reads from the new database  
D) The dual write  

<details><summary>Answer</summary>

**D.** Otherwise rows written after their page was read never reach the new database. 📖 🛠️ step 2.
</details>

**A9.** The backfill crashes halfway. What do you do?

A) Truncate both databases and seed them from the event log  
B) Run it again from the start; applying a row twice changes nothing  
C) Restore the new database from a backup, then start over with it  
D) Continue in `ReadNew`, because the dual write fills the gaps  

<details><summary>Answer</summary>

**B.** Every copy is idempotent, so restarting is safe. 📖 🛠️ step 2.
</details>

**A10.** Under load, `verify` first finds suspects and reads them again a moment later. Why?

A) The two databases are read at slightly different moments  
B) Checksums need two passes before they are stable  
C) PostgreSQL returns stale rows from its cache  
D) The first read only compares the primary keys  

<details><summary>Answer</summary>

**A.** A row in flight looks like a difference. Only what still differs later is reported. 📖 `Migrator.VerifyAsync`.
</details>

**A11.** What is compared while all writes are held back by the switch?

A) Every row, because nothing can change at that moment  
B) A random sample of one percent of the products  
C) Totals of both databases, which takes milliseconds  
D) Nothing, because the earlier check was already complete  

<details><summary>Answer</summary>

**C.** The expensive check runs with the shop open; only a cheap one runs under the lock. 📖 TODO 4.
</details>

**A12.** Writers hold the gate shared, the switch takes it exclusively. Which error does that prevent?

A) A backfill that copies the same page of products more than once  
B) A write that starts under the old primary and ends under the new one  
C) A report that reads both databases within the same request  
D) Two customers buying the last item of a product at the same time  

<details><summary>Answer</summary>

**B.** Without the gate, one order could update the old database after the new one took over. 📖 `PhaseGate`.
</details>

**A13.** With `SELECT … FOR SHARE` as the gate, the switch timed out under constant load. Why?

A) An `UPDATE` cannot wait for a lock held by a reader  
B) Row locks are only released when the session ends  
C) `FOR SHARE` locks the whole table instead of one row  
D) New shared lockers overtake the waiting exclusive one  

<details><summary>Answer</summary>

**D.** Measured: three attempts of 3 s each failed, while the advisory lock got its turn in milliseconds. 📖 ADR-003.
</details>

**A14.** What makes going back from `NewPrimary` to `ReadNew` possible?

A) The backfill runs in both directions at night  
B) PostgreSQL keeps the old rows for 30 days  
C) The order table contains enough data to rebuild stock  
D) Each write is still copied to the old database  

<details><summary>Answer</summary>

**D.** The rollback path costs a second write and is worth it until you trust the new database. 📖 🛠️ step 4.
</details>

**A15.** After `NewOnly`, someone still runs the old JOIN report. What happens?

A) It is redirected to the new database by the phase gate  
B) It fails, because the foreign key no longer exists  
C) It answers without an error, with outdated stock  
D) It returns no rows, because the old tables are empty  

<details><summary>Answer</summary>

**C.** That is why the contract step ends with removing or renaming the old tables. 📖 💥.
</details>

**A16.** The composed report shows 20 products. How many calls does it make to Inventory?

A) One, with all SKUs in it  
B) None, because the stock is cached  
C) Two, one for each database  
D) Twenty, one for each product  

<details><summary>Answer</summary>

**A.** One call per line would be the N+1 problem over a network. 📖 TODO 5.
</details>

**A17.** Order and stock no longer share a transaction. The order insert fails after the reservation. What now?

A) The order is written to the new database instead  
B) The reservation is released again  
C) The stock stays reserved for 30 days  
D) The database rolls both of them back  

<details><summary>Answer</summary>

**B.** A compensating action replaces the rollback. If the process dies in between, Labs 11 and 15 take over. 📖 `Orders.PlaceAsync`.
</details>

**A18.** When is a separate database per service NOT worth it?

A) Whenever a service needs to show a report to its own users  
B) When the total amount of data is larger than one server can hold  
C) As soon as two services both happen to use PostgreSQL as their store  
D) One team, one release rhythm: schemas with permissions are enough  

<details><summary>Answer</summary>

**D.** 📖 ⚖️ *Khi nào không cần*.
</details>

## Part B — From the 📚 links

**B1.** What does the pattern ask of a service's persistent data?

A) It is stored in the same product that all other services use  
B) It is encrypted with a key that is unique for each service  
C) It is private and reachable only through the service's API  
D) It is replicated to every service that needs to read it often  

<details><summary>Answer</summary>

**C.** 📖 microservices.io, *Database per service*.
</details>

**B2.** Does Database per service require one database server for each service?

A) Yes, unless all of the services are read-only  
B) No, private tables or schemas also fulfil it  
C) Yes, otherwise the services share a transaction log  
D) No, but every service needs its own virtual machine  

<details><summary>Answer</summary>

**B.** Private tables, a schema, or a server per service; the first two have the least overhead. 📖 microservices.io, *Database per service*.
</details>

**B3.** Which barrier does the article recommend so that nobody bypasses the API?

A) A different database user with its own permissions for each service  
B) A code review by the owning team for every query that joins tables  
C) A nightly job that reports which service has read which tables  
D) A firewall rule that blocks the database port during the day  

<details><summary>Answer</summary>

**A.** Without a barrier, developers will be tempted to go around the API. 📖 microservices.io, *Database per service*.
</details>

**B4.** Which benefit does the article name besides loose coupling?

A) Fewer databases have to be operated and backed up  
B) Queries across several services become faster  
C) Each service can use the type of database that fits it  
D) Distributed transactions become easy to implement  

<details><summary>Answer</summary>

**C.** Text search or a social graph need a different store than orders. 📖 microservices.io, *Database per service*.
</details>

**B5.** How does the article suggest implementing a business transaction that spans several services?

A) With the Saga pattern  
B) With a global table lock  
C) With a two-phase commit  
D) With a shared database user  

<details><summary>Answer</summary>

**A.** Distributed transactions are best avoided, and many NoSQL stores do not support them. 📖 microservices.io, *Database per service*.
</details>

**B6.** Who performs the join in API Composition?

A) The browser, through a shared cookie  
B) The application, not the database  
C) A trigger in each of the databases  
D) A linked server between the databases  

<details><summary>Answer</summary>

**B.** The other option is CQRS: a view kept up to date by events. 📖 microservices.io, *Database per service*.
</details>

**B7.** What are the three phases of a parallel change, in order?

A) Freeze, copy, switch over  
B) Expand, migrate, contract  
C) Contract, expand, migrate  
D) Branch, merge, release  

<details><summary>Answer</summary>

**B.** 📖 martinfowler.com, *ParallelChange*.
</details>

**B8.** Which phase may take longest when external clients use the interface?

A) Migrate  
B) Contract  
C) Expand  
D) They take equally long  

<details><summary>Answer</summary>

**A.** You have to wait for clients you do not control. 📖 martinfowler.com, *ParallelChange*.
</details>

**B9.** Why does parallel change fit Continuous Delivery well?

A) The code can be released during any of its phases  
B) It allows breaking changes without telling the clients  
C) It keeps every change inside one single commit  
D) It removes the need for automated regression tests  

<details><summary>Answer</summary>

**A.** Each phase leaves the system working. 📖 martinfowler.com, *ParallelChange*.
</details>

**B10.** Besides APIs and method signatures, where does the article apply the idea?

A) Choosing a programming language for each new service  
B) Load testing and capacity planning of large clusters  
C) Password rotation and the management of user permissions  
D) Database refactoring and deployments such as canary releases  

<details><summary>Answer</summary>

**D.** In a database refactoring, the migrate phase lasts until all access code uses the new schema. 📖 martinfowler.com, *ParallelChange*.
</details>

**B11.** What price of transactions across components do Fowler and Lewis point out?

A) Loss of the audit trail  
B) Vendor licence costs per commit  
C) Slower local development  
D) Significant temporal coupling  

<details><summary>Answer</summary>

**D.** That is why microservices prefer coordination without distributed transactions. 📖 martinfowler.com, *Microservices*, Decentralized Data Management.
</details>

**B12.** When is it worth accepting some inconsistency, according to them?

A) Only while the data is never shown to a customer  
B) Only until a distributed transaction can be added  
C) While fixing mistakes costs less than losing business  
D) When all services are owned by the same vendor  

<details><summary>Answer</summary>

**C.** Businesses often accept it to respond quickly, and have a process to correct errors. 📖 martinfowler.com, *Microservices*, Decentralized Data Management.
</details>
