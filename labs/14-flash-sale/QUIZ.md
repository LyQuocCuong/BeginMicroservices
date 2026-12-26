# Lab 14 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The old code sold far more than 100 phones, yet the `stock` column looked normal. Why?

A) The two replicas used different databases, so each of them sold 100 phones  
B) PostgreSQL applied the updates in memory and lost some of them on commit  
C) The purchases were stored twice, because the browser sent every click again  
D) Many customers read the same number, and each wrote that number minus one  

<details><summary>Answer</summary>

**D.** A lost update: 50 readers of "7" all write "6". Stock drops by one, 50 phones are sold. 📖 🔍 *Vì sao*.
</details>

**A2.** Why does a C# `lock` around the read and the write not solve the problem in this shop?

A) A `lock` is released automatically after two seconds in ASP.NET Core  
B) PostgreSQL ignores locks that were taken before the connection opened  
C) There are two processes, and the lock works in only one  
D) A `lock` protects reading but not writing, unless it is static  

<details><summary>Answer</summary>

**C.** The other replica never sees it. Put the protection where both meet: in the data store. 📖 `Shop.cs`.
</details>

**A3.** In `RowLockDesk`, why must the transaction begin before `SELECT ... FOR UPDATE`?

A) The row lock ends together with its transaction  
B) The snapshot of the transaction hides the locks of the others  
C) `FOR UPDATE` is a syntax error outside of a transaction block  
D) Otherwise PostgreSQL locks the whole table instead of a row  

<details><summary>Answer</summary>

**A.** Without a transaction around it, the statement is its own transaction and the lock is gone when it returns. 📖 TODO 1.
</details>

**A4.** During the rush with the row lock, an unrelated product page became slow. What did it wait for?

A) A free database connection  
B) The row lock on the phone, because both tables share one index  
C) The CPU of the web server, which was busy with JSON  
D) Redis, because the page is cached together with the sale  

<details><summary>Answer</summary>

**A.** 80 of 80 connections were standing in line for one row. The page needs one for a query of a millisecond. 📖 📏 *Số đo*.
</details>

**A5.** An optimistic `UPDATE ... WHERE version = 7` changes 0 rows. What should the code do?

A) Report "sold out", since the row no longer exists  
B) Read again and decide again, a limited number of times  
C) Commit anyway: the purchase is protected by its primary key  
D) Repeat the same UPDATE until it finally changes one row  

<details><summary>Answer</summary>

**B.** Someone else was faster. The new stock may be 0, so the decision itself has to be made again. 📖 TODO 2.
</details>

**A6.** What makes the single conditional statement (`SET stock = stock - 1 WHERE stock > 0`) simpler than the version check?

A) It runs in memory first and is written to the disk only after the sale  
B) It takes no lock on the row at all, so the customers never wait for each other  
C) The database computes with the current value, so there is nothing to retry  
D) It is executed by Redis, and PostgreSQL only receives the final number  

<details><summary>Answer</summary>

**C.** It still takes the row lock for a moment, but there is no gap between reading and writing. 📖 `ConditionalDesk`.
</details>

**A7.** Why does the acquire script use `SET key owner NX PX 2000` and not `SETNX` followed by `EXPIRE`?

A) `EXPIRE` works only for keys that already have an owner  
B) Two commands would give two different owners to one key  
C) A crash between the two would leave a lock that never ends  
D) `SETNX` and `EXPIRE` cannot be used on the same key  

<details><summary>Answer</summary>

**C.** Taking the lock and giving it an end must be one step. 📖 TODO 3a.
</details>

**A8.** Customer A's lease is over, B has the lock, and now A runs a plain `DEL` on it. What happens?

A) B's lock is gone, and C can walk in  
B) A gets the lock back for another two seconds  
C) Redis refuses, because the key belongs to B  
D) Nothing: the key of A had already expired  

<details><summary>Answer</summary>

**A.** That is why the release compares the owner first, in the same script. 📖 TODO 3b.
</details>

**A9.** Process A holds the lock, stops for 4 seconds, and its lease is 1 second. Fencing is off, one phone is left. What did we measure?

A) One purchase, because A notices the lost lock when it wakes up  
B) One purchase and an error 500 for the second customer  
C) No purchase at all, because both transactions were rolled back  
D) Two purchases for one phone, and the stock says 0  

<details><summary>Answer</summary>

**D.** B bought during the pause; A woke up and wrote what it had decided earlier. 📖 💥 Break 1.
</details>

**A10.** Who has to check the fencing token?

A) Redis, when the lock is released  
B) The load balancer in front of the replicas  
C) The store that receives the write  
D) The process that holds the lock, right before it writes  

<details><summary>Answer</summary>

**C.** A paused process cannot check anything reliably: it can stop between its check and its write. 📖 💥 Break 1.
</details>

**A11.** Why does `BuyFencedAsync` store the token already when it READS the stock?

A) To give the lock a longer lease while the transaction is running  
B) Otherwise an old holder could still write between our read and our write  
C) So that Redis can skip the token when the phone is sold out  
D) Because PostgreSQL can return the stock only from an UPDATE statement  

<details><summary>Answer</summary>

**B.** Checked on write only, token 33 is accepted until 34 has written; 34 then writes a decision based on an old read. 📖 last test of T3.
</details>

**A12.** If PostgreSQL checks the token anyway, what is the Redis lock still good for?

A) Durability: it keeps the purchase until the commit is done  
B) Correctness: without it, the token could be used twice  
C) Nothing: with fencing, the lock must be removed  
D) Efficiency: fewer people do work that will be thrown away  

<details><summary>Answer</summary>

**D.** The check in the database gives correctness, the lock only reduces wasted work. 📖 ⚖️.
</details>

**A13.** The Lua script does DECR, SADD and XADD together. Which failure does the XADD inside the script remove?

A) A process dies after taking the phone and before telling anybody  
B) A customer clicks twice within the same millisecond  
C) Redis loses the last second of writes after a power failure  
D) PostgreSQL is away for some minutes during the sale  

<details><summary>Answer</summary>

**A.** With two steps the phone was gone and no purchase existed. In one script, both happen or neither. 📖 💥 Break 2.
</details>

**A14.** In which order does the worker confirm (XACK) and store, and what does that order require?

A) Both at once, in one transaction that covers both systems  
B) The order is free, as long as there is only one worker  
C) XACK first, then store; the stream must keep old entries  
D) Store first, then XACK; storing must be safe to repeat  

<details><summary>Answer</summary>

**D.** XACK first can lose a purchase. Store first can repeat one, and `ON CONFLICT DO NOTHING` makes that harmless. 📖 TODO 5.
</details>

**A15.** A worker died with three messages. Why does another worker not get them from a normal read of new messages?

A) Redis delivers them again only after the dead worker is back  
B) They were delivered already and are pending; someone must claim them  
C) The stream removes an entry in the moment in which it is read  
D) The consumer group is deleted together with its last consumer  

<details><summary>Answer</summary>

**B.** `XREADGROUP >` returns only what nobody has received. `XAUTOCLAIM` takes over what has been idle too long. 📖 TODO 5b.
</details>

**A16.** Redis comes back empty in the middle of the sale. What must a script on startup NOT do?

A) Set the stock to the full number of phones again  
B) Read the purchases from PostgreSQL first  
C) Keep the sale closed until the stock is known  
D) Create the consumer group before the workers start  

<details><summary>Answer</summary>

**A.** It sells the same phones a second time. The stock is total minus purchases. 📖 💥 Break 3.
</details>

**A17.** We killed the Redis container with AOF `everysec` and lost nothing. What does this prove?

A) That `everysec` is as safe as `always` in every kind of failure  
B) That Redis waits for the disk before it answers each command  
C) That a replica had received all writes before the process died  
D) Only that a killed process loses nothing; the kernel still had the data  

<details><summary>Answer</summary>

**D.** The file was written, just not yet flushed. A power failure or a dead kernel can still take about a second. 📖 💥 Break 3.
</details>

**A18.** What does the waiting room protect that the Lua script alone does not?

A) The passes from being used by more than one browser tab  
B) The customers from losing their place when Redis restarts  
C) Everything behind the click: login, payment, slower desks  
D) The number of phones, which Lua alone could oversell  

<details><summary>Answer</summary>

**C.** With Lua the desk itself was not the bottleneck. The rest of the way to a paid order still is. 📖 🛠️ step 6 and ⚖️.
</details>

## Part B — From the 📚 links

**B1.** According to Kleppmann, what separates a lock for efficiency from a lock for correctness?

A) Who takes it: a background job, or a request of a user  
B) What happens if it fails: a bit of extra work, or damaged data  
C) Where it is stored: in one node, or in a majority of five  
D) How long it is held: a few milliseconds, or several minutes  

<details><summary>Answer</summary>

**B.** Ask what a failure of the lock would cost, and choose the tool by the answer. 📖 How to do distributed locking.
</details>

**B2.** Why does Kleppmann say that checking the lease right before writing is not a fix?

A) The check itself makes the lease shorter by one round trip  
B) The pause can happen between the check and the write  
C) Only the lock service is allowed to see the remaining time  
D) Redis rounds the remaining time up to full seconds  

<details><summary>Answer</summary>

**B.** A process can stop at any point, also at the worst one. 📖 How to do distributed locking.
</details>

**B3.** Which pause or delay does he name besides garbage collection?

A) A write request that is held up in the network for a long time  
B) A Lua script that blocks all the other clients of Redis  
C) A DNS record that is cached longer than the lease lasts  
D) An index that PostgreSQL rebuilds while the table is locked  

<details><summary>Answer</summary>

**A.** Packets can arrive long after the lease is over, so even a process that never stops is not safe. 📖 How to do distributed locking.
</details>

**B4.** What does he say Redlock lacks for use where correctness matters?

A) A random value that identifies the owner of a lock  
B) A way to release a lock on nodes that did not answer  
C) A limit for the time in which a lock may be held  
D) A number that grows with every lock that is granted  

<details><summary>Answer</summary>

**D.** Its random value is unique but has no order, so a store cannot tell old from new. 📖 How to do distributed locking.
</details>

**B5.** What does he recommend when a lock is needed for correctness?

A) Redlock with seven nodes and a much longer lease  
B) Two different lock services that must both agree  
C) A consensus system such as ZooKeeper, plus fencing tokens  
D) One Redis node with an fsync after every command  

<details><summary>Answer</summary>

**C.** At the very least a database with proper transactions, and tokens on every access. 📖 How to do distributed locking.
</details>

**B6.** What is antirez's main objection to fencing tokens?

A) Clients could invent a high token and lock everybody else out of the shared resource  
B) Checking a token makes each write twice as slow as it would be with Redlock alone  
C) Tokens grow without a limit and will not fit into a Redis integer after some years  
D) A store that can check the order of tokens could prevent the race without a strong lock  

<details><summary>Answer</summary>

**D.** He says locks are most useful where the resource offers no other control. 📖 Is Redlock safe?
</details>

**B7.** On which point does antirez agree with the criticism?

A) Clients should never retry a lock that they missed  
B) Redis should measure expiry with a monotonic clock  
C) Five nodes are not enough for a reliable majority  
D) Redlock should always be used with fencing tokens  

<details><summary>Answer</summary>

**B.** He accepts the problem of system clocks that jump, and rejects the other conclusions. 📖 Is Redlock safe?
</details>

**B8.** Why does the Redis page call "one master with a replica" unsafe for mutual exclusion?

A) The master can die before the replica has heard about the lock  
B) Both nodes start their own counter for the random value  
C) The replica accepts writes while the master is still alive  
D) A replica answers read commands with expired keys  

<details><summary>Answer</summary>

**A.** Replication is asynchronous; after the failover a second client gets the same lock. 📖 Distributed Locks with Redis.
</details>

**B9.** What does the Redis page advise for work that may take a significant time?

A) Implement fencing tokens, and do not assume that a lock is kept while its owner lives  
B) Leave out the expiry, and let a second process watch whether the first is still alive  
C) Split the lock into several keys, and hold only half of them during the longest step  
D) Use a lease of at least one hour, and delete the lock by hand if the owner should die  

<details><summary>Answer</summary>

**A.** From its disclaimer about consistency. Extending a lock is possible, but it is no guarantee. 📖 Distributed Locks with Redis.
</details>

**B10.** Redis persistence: what may you lose with `appendfsync everysec` in a disaster?

A) Nothing, because the file is written before each answer  
B) Everything since the last snapshot of the dataset  
C) About one second of writes  
D) Only the keys that have an expiry time  

<details><summary>Answer</summary>

**C.** `always` syncs before the replies are sent, and is much slower. 📖 Redis persistence.
</details>

**B11.** What does the Redis Streams page say about pending messages after a restart with AOF?

A) They are moved back and count as new messages  
B) The state of the consumer groups is restored as well  
C) Pending messages are deleted and must be sent again  
D) Only the names of the consumers are restored  

<details><summary>Answer</summary>

**B.** The state of a group goes to AOF, RDB and replicas. How much survives depends on the fsync policy. 📖 Redis Streams.
</details>

**B12.** k6: why can a closed-model test make an overloaded system look better than it is?

A) It counts only the successful requests and leaves the failed ones out of the report  
B) New iterations wait for the old ones, so the load drops when the system slows down  
C) It starts its virtual users slowly, so the caches are always warm before the peak  
D) It sends all requests over one connection, so the server never has to accept others  

<details><summary>Answer</summary>

**B.** This is known as coordinated omission. Buyers do not wait for each other, so this lab uses the open model. 📖 Open and closed models.
</details>
