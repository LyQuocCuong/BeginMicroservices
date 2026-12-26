# Lab 11 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The order is committed, and then the process dies before it sends the event to Kafka. What does the outbox pattern change?

A) The event is sent before the commit, so Kafka already has it when the process dies  
B) The event is a row of the same transaction, so a relay can still send it  
C) The database and Kafka share one distributed transaction, so both roll back together  
D) The order is kept in memory until Kafka confirms the event  

<details><summary>Answer</summary>

**B.** One transaction, one database. Sending becomes the job of a relay that can always try again. 📖 🔍 *Vì sao*.
</details>

**A2.** What does Debezium read after its first snapshot?

A) The write-ahead log, through a replication slot  
B) The shared buffers of the server, through an extension  
C) A trigger table that PostgreSQL fills on every INSERT  
D) The outbox table, with a SELECT every few milliseconds  

<details><summary>Answer</summary>

**A.** Log-based CDC decodes the WAL; the table itself is only read by a snapshot. 📖 🔍 *Vì sao*.
</details>

**A3.** What is a replication slot?

A) A bookmark in the WAL that also stops PostgreSQL from deleting what comes after it  
B) A buffer in the memory of Debezium that holds unsent events  
C) A network connection that is reserved for one Kafka Connect worker at a time  
D) A copy of the outbox table that is kept on the standby server  

<details><summary>Answer</summary>

**A.** It remembers the position AND keeps the WAL. The second half is the risk. 📖 🛠️ step 3.
</details>

**A4.** What does the publication `outbox_pub` decide?
CREATE PUBLICATION outbox_pub FOR TABLE ordering.outbox WITH (publish = 'insert', publish_via_partition_root = true)

A) How long the WAL is kept for the connector  
B) Which tables and operations leave the server  
C) Which login may connect to the slot  
D) Which Kafka topic each row goes to  

<details><summary>Answer</summary>

**B.** Tables and operations. Position and retention belong to the slot, routing to the Event Router. 📖 🛠️ step 3.
</details>

**A5.** Why does the publication contain only `insert`?

A) An UPDATE would be sent to another partition than the INSERT  
B) Marking or deleting an outbox row is housekeeping, not an event  
C) Debezium would otherwise need a second slot for DELETE  
D) PostgreSQL cannot decode an UPDATE of a partitioned table  

<details><summary>Answer</summary>

**B.** With insert only, cleaning up never reaches Kafka or even the connector. 📖 `OrderingDatabase.cs` and the test *Housekeeping*.
</details>

**A6.** In the Outbox Event Router, what becomes the Kafka key by default?

A) The value of the column id, so every key is unique  
B) The primary key of the outbox row  
C) The value of the column aggregatetype  
D) The value of the column aggregateid  

<details><summary>Answer</summary>

**D.** aggregateid = order id, so all events of an order share a partition. The id column becomes a header. 📖 🛠️ step 2.
</details>

**A7.** The lab replaces a 1-second polling relay by Debezium with default settings. What happened to the median latency?

A) It was almost the same, about half a second  
B) It fell to a few milliseconds  
C) It went up to about five seconds  
D) It could not be measured, because CDC has no clock  

<details><summary>Answer</summary>

**A.** `poll.interval.ms` is 500 by default. With 50 the median fell far below that. 📖 📏 *Số đo*.
</details>

**A8.** The database is "hot" because of the relay. What did the measurement show?

A) A partial index already removes most of the load of polling  
B) Polling is always expensive, whatever index the table has  
C) Only an interval above five seconds makes polling cheap  
D) CDC uses no CPU of the database server at all  

<details><summary>Answer</summary>

**A.** Without the index every poll reads all the old rows. Fix that first; CDC may not be needed. 📖 📏 *Số đo* and ⚖️.
</details>

**A9.** The REST API says `connector.state = RUNNING`, but no events arrive. What do you look at first?

A) The heap size of the Kafka broker  
B) The number of partitions of the topic orders.v1  
C) The state of the task, which can be FAILED  
D) The retention time of the topic connect.configs  

<details><summary>Answer</summary>

**C.** The connector object stays RUNNING while its task is dead. 📖 🔭 *Quan sát*.
</details>

**A10.** You switch from the polling relay to CDC. Which order of steps loses nothing and sends nothing twice?

A) Start the connector without a snapshot, then stop the relay an hour later  
B) Stop the relay, then start the connector with snapshot.mode = no_data  
C) Stop the relay, then start the connector with a snapshot of unpublished rows  
D) Delete the outbox rows, stop the relay, then start the connector  

<details><summary>Answer</summary>

**C.** Rows wait in the table, the snapshot sends the unpublished ones, streaming goes on from there. 📖 🛠️ step 4.
</details>

**A11.** The outbox is quiet for hours while a stock count writes millions of rows in another database of the same server. The connector is RUNNING. What happens without a heartbeat query?

A) The connector fails after wal_sender_timeout  
B) Nothing: the slot only keeps the WAL of its own tables  
C) PostgreSQL moves the slot forward by itself at every checkpoint  
D) The slot stays where it is and the WAL grows  

<details><summary>Answer</summary>

**D.** The WAL is shared by the whole server, and a slot moves only when its reader confirms something. 📖 💥 Break 1.
</details>

**A12.** What does `max_slot_wal_keep_size = 64MB` do when a connector is down for too long?

A) It moves the WAL of the slot to a Kafka topic  
B) It protects the disk and sacrifices the slot  
C) It pauses writes until the connector comes back  
D) It compresses the WAL that belongs to the slot  

<details><summary>Answer</summary>

**B.** The slot becomes `lost` at a checkpoint. The shop goes on, the connector does not. 📖 💥 Break 1.
</details>

**A13.** Why does the lab keep outbox rows for some days instead of deleting them right after the INSERT?

A) PostgreSQL writes no WAL for rows that are deleted in the same transaction  
B) The Event Router needs the row to calculate the partition  
C) Debezium reads the row from the table some seconds after the commit  
D) After a lost slot, the table is the only place to send them from again  

<details><summary>Answer</summary>

**D.** With the rows deleted, 1,000 orders were lost in the drill; with the rows kept, none. 📖 💥 Break 1.
</details>

**A14.** How does the lab remove old outbox rows?

A) It detaches and drops the partition of a whole day  
B) It runs DELETE for one row after each event  
C) It lets Kafka retention delete them  
D) It runs TRUNCATE on the table every night  

<details><summary>Answer</summary>

**A.** Dropping a partition writes almost no WAL and leaves no dead rows. 📖 `OutboxPartitions.cs`.
</details>

**A15.** Why must consumers of `orders.v1` still be idempotent when Debezium sends the events?

A) After a crash or a new snapshot, events are sent again  
B) The outbox can contain two rows with the same id  
C) Kafka shuffles the events of one order during a rebalance  
D) Debezium sends every event once per partition of the topic  

<details><summary>Answer</summary>

**A.** At-least-once. The inbox table remembers the event ids. 📖 🛠️ step 5.
</details>

**A16.** The adapter reads the same row of the old warehouse table twice. Why do consumers not see two different shipments?

A) The event id is calculated from delivery number and status  
B) The adapter asks shipments.v1 whether the event already exists  
C) Kafka removes the second message because the key is equal  
D) Debezium marks the second read with the header duplicate  

<details><summary>Answer</summary>

**A.** Same row, same id, so the inbox of any consumer recognises it. 📖 🛠️ step 6.
</details>

**A17.** Ordering renames a column of its private table. The analytics team reads that table through CDC and treats missing columns as 0. What do they see?

A) The old column name, because Debezium keeps it  
B) A failed connector task and an alert  
C) Revenue of 0 for new orders and no error at all  
D) An error in PostgreSQL that blocks the rename  

<details><summary>Answer</summary>

**C.** The silent failure is worse than the loud one. The outbox event did not change. 📖 💥 Break 2.
</details>

**A18.** When is CDC on a table that is NOT an outbox a reasonable choice?

A) When the table changes its columns often and needs fast consumers  
B) When the owner's code cannot change and one adapter hides the table  
C) When many teams want to read the table without asking its owner  
D) When the events must carry the reason of a change  

<details><summary>Answer</summary>

**B.** One adapter knows the table; everybody else sees a proper event. 📖 🛠️ step 6 and ⚖️.
</details>

## Part B — From the 📚 links

**B1.** According to the Debezium documentation, which kind of table should a connector with the outbox router capture?

A) Any table with a primary key  
B) The outbox and the tables it refers to  
C) Tables without DELETE operations  
D) Outbox tables only  

<details><summary>Answer</summary>

**D.** The page says to capture changes of an outbox table only, and to apply the SMT selectively. 📖 *Outbox Event Router*.
</details>

**B2.** An application UPDATEs a row in the outbox table. What does the router do by default?

A) It stops the connector  
B) It logs a warning and goes on  
C) It sends the event again  
D) It sends a tombstone  

<details><summary>Answer</summary>

**B.** `table.op.invalid.behavior` is `warn`; `error` and `fatal` are the alternatives. 📖 *Outbox Event Router*, configuration options.
</details>

**B3.** To which topic does an event with aggregatetype `customers` go when nothing is configured?

A) customers.outbox  
B) customers.v1  
C) outbox.event.customers  
D) dbserver1.outbox.customers  

<details><summary>Answer</summary>

**C.** The default of `route.topic.replacement` is `outbox.event.${routedByValue}`. 📖 *Outbox Event Router*.
</details>

**B4.** Where does the router put the unique id of the event?

A) In a message header  
B) In the offset  
C) In the topic name  
D) In the message key  

<details><summary>Answer</summary>

**A.** The id becomes a header that consumers can use to find duplicates. 📖 *Outbox Event Router*, table columns.
</details>

**B5.** In the example of the Debezium blog post, what happens to the outbox entity right after it is persisted?

A) It is locked until Kafka confirms it  
B) It is updated with the Kafka offset  
C) It is copied to an archive table  
D) It is removed in the same transaction  

<details><summary>Answer</summary>

**D.** The log contains the INSERT, so the table can always stay empty. The lab shows what that costs after a lost slot. 📖 *Reliable Microservices Data Exchange With the Outbox Pattern*.
</details>

**B6.** Why does the blog post reject "write to Kafka first, and fill the own database from the topic"?

A) It would need a distributed transaction  
B) The order of messages would be random within a partition  
C) A service could not read its own writes right away  
D) Kafka cannot keep messages longer than seven days  

<details><summary>Answer</summary>

**C.** A customer could place an order and not find it in the next request. 📖 *Reliable Microservices Data Exchange With the Outbox Pattern*.
</details>

**B7.** How often does PostgreSQL save the position of a logical slot to disk, according to its documentation?

A) After every message sent  
B) Once per second  
C) After every transaction  
D) Only at a checkpoint  

<details><summary>Answer</summary>

**D.** So after a server crash the slot can go back, and recent changes are sent again. 📖 PostgreSQL, *Logical Decoding Concepts*.
</details>

**B8.** What does the PostgreSQL documentation say a slot knows about its consumer?

A) Its host name and version  
B) Its last heartbeat  
C) Nothing  
D) Its number of Kafka partitions  

<details><summary>Answer</summary>

**C.** That is why it keeps WAL even when no connection uses it, and why unused slots should be dropped. 📖 PostgreSQL, *Logical Decoding Concepts*.
</details>

**B9.** `max_slot_wal_keep_size` has the value -1. How much WAL may a slot hold back?

A) One segment of 16 MB  
B) As much as max_wal_size  
C) An unlimited amount  
D) Nothing at all  

<details><summary>Answer</summary>

**C.** -1 is the default and means no limit. 📖 PostgreSQL, *Replication* settings.
</details>

**B10.** Which moment does Gunnar Morling describe as especially prone to accidental WAL growth?

A) A table that has REPLICA IDENTITY FULL  
B) One idle and one busy database on the same server  
C) A connector that uses pgoutput without a snapshot  
D) Two connectors that read the same publication  

<details><summary>Answer</summary>

**B.** The WAL is shared by the instance but a slot belongs to one database, so the idle one never makes progress. 📖 *Mastering Postgres Replication Slots*.
</details>

**B11.** Which delivery guarantee does the Debezium PostgreSQL connector give while it recovers from a fault?

A) Exactly once, in every case  
B) At most once  
C) None  
D) At least once  

<details><summary>Answer</summary>

**D.** Nothing is missed, but some events may be repeated; consumers should expect that. 📖 *Debezium connector for PostgreSQL*, "Behavior when things go wrong".
</details>

**B12.** What does `snapshot.mode = when_needed` do?

A) It never takes one and fails instead  
B) It takes a snapshot when there is no offset or its position is gone  
C) It takes a snapshot when a consumer asks for one  
D) It takes a snapshot each time the connector starts  

<details><summary>Answer</summary>

**B.** `always`, `no_data` and `initial` are the other well-known values. 📖 *Debezium connector for PostgreSQL*, connector properties.
</details>
