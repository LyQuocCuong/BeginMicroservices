# Lab 33 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** What does RPO tell you?

A) How many days a backup is kept before it is deleted  
B) How much data, measured in time, you may lose  
C) How long it may take until customers can buy again  
D) How often the team has to practise a restore per year  

<details><summary>Answer</summary>

**B.** RPO looks back from the accident, RTO looks forward.
</details>

**A2.** The standby of the database is a perfect copy. Why does it not help after the DELETE?

A) It is always five minutes behind the primary  
B) A standby has no indexes until it is promoted  
C) It has repeated the DELETE too  
D) A standby can only be read, never promoted  

<details><summary>Answer</summary>

**C.** In the lab the standby had 0 products as well. Replication protects against a dead machine, not against a wrong command.
</details>

**A3.** Inventory was restored to 10:14. Kafka keeps the position of the consumer group. What happens?

A) The consumer reads the whole topic from its beginning  
B) Inventory refuses to start until somebody sets the position  
C) Kafka notices the restore and moves the position back  
D) The events after 10:14 are never read again  

<details><summary>Answer</summary>

**D.** The position says "all read", and it was not restored. In the lab this leaves a hole that nobody reports.
</details>

**A4.** How does the solution make a restored database catch up by itself?

A) Ordering sends all orders of the last hour a second time  
B) The topic is compacted, so only the newest events are left  
C) lab.ps1 resets the consumer group after each of the restores  
D) The position is stored in the same database as the stock  

<details><summary>Answer</summary>

**D.** Position and effect change in one transaction. Who restores one of them has restored the other one too.
</details>

**A5.** Why may the same event be applied twice without harm?

A) The order id is the key, and the stock changes only for new rows  
B) Kafka delivers every event exactly once to a consumer group  
C) The consumer compares the time of the event with its own clock  
D) The database is locked while the events are read for a second time  

<details><summary>Answer</summary>

**A.** ON CONFLICT DO NOTHING, and the number on hand is reduced only by what was really inserted.
</details>

**A6.** You restore without a target time after the accident. What do you get?

A) An error, because a target time is always needed  
B) The state one second before the DELETE was sent  
C) The state of the last full backup in the night  
D) An empty table, because the DELETE is repeated as well  

<details><summary>Answer</summary>

**D.** Without a target PostgreSQL repeats everything in the archive.
</details>

**A7.** Why does the lab restore into a new database and not into the old one?

A) The old one is still used by Ordering and by Payment  
B) A new database has better statistics for the planner  
C) The old one may hold data that exists nowhere else  
D) PostgreSQL cannot delete the rows of the old database  

<details><summary>Answer</summary>

**C.** The delivery that came after the accident was only there. Keep the broken database until everybody agrees.
</details>

**A8.** How does the team find the exact time of the accident?

A) The backup writes a list of all tables that have shrunk  
B) The server logs every statement of people, not of services  
C) The standby keeps a copy of each table with its old rows  
D) Kafka stores the time of each change in the database  

<details><summary>Answer</summary>

**B.** ALTER ROLE developer SET log_statement = 'all'. Cheap, because people type slowly.
</details>

**A9.** Archiving has been failing for an hour. What do customers and "Cluster in healthy state" say?

A) Orders get slower with each minute  
B) The standby takes over at once  
C) Nothing at all  
D) The database refuses to write  

<details><summary>Answer</summary>

**C.** Only the condition ContinuousArchiving and pg_stat_archiver tell it. This needs an alert of its own.
</details>

**A10.** pg_dump was green every night. What was wrong?

A) It had been running against the standby and not the primary  
B) It copied only the two tables that existed when it was written  
C) Its files were compressed, and pg_restore cannot read them  
D) It stopped as soon as the first of the tables had been copied  

<details><summary>Answer</summary>

**B.** Receipts, positions and corrections came later. Only a restore shows what is missing.
</details>

**A11.** What does the drill measure that a green backup job does not?

A) How many backups there are, and when each one was made  
B) How long a restore takes, and what is missing afterwards  
C) How large the backup is, and what the storage will cost  
D) How fast the primary writes, and how many users it has  

<details><summary>Answer</summary>

**B.** It gives you real numbers for RTO and RPO, before you need them.
</details>

**A12.** Kafka has already deleted events that the restored database needs. What does the solution do?

A) It stops, says so, and waits for a decision  
B) It asks Ordering for the missing orders itself  
C) It goes on with the oldest event that is left  
D) It restores the topic from the S3 bucket first  

<details><summary>Answer</summary>

**A.** AutoOffsetReset.Error. With Earliest or Latest the hole would be there too, but nobody would know.
</details>

**A13.** Which rule connects the retention of Kafka and that of the backups?

A) Backups have to be deleted before the events are deleted  
B) Kafka may be shorter, because events are in the backup too  
C) Replay works only as far back as Kafka still has the events  
D) Both have to be exactly equal, or the restore is refused  

<details><summary>Answer</summary>

**C.** Here: backups for 30 days, events for 7. Older than that, you need the books of Ordering.
</details>

**A14.** Why does the reconciliation ignore the last ten seconds?

A) Those orders are still on their way, and would look like errors  
B) Kafka needs ten seconds before a new event becomes visible  
C) The clocks of the three services differ by up to ten seconds  
D) The query would be too slow if it included the newest rows  

<details><summary>Answer</summary>

**A.** A check that is always a little red is a check that nobody reads.
</details>

**A15.** Payment has a charge, and Ordering knows no such order. Who decides what to do?

A) The repair command, as soon as it runs with --apply  
B) Nobody, because this can only be an error in the check  
C) A person, because it is about the money of a customer  
D) Inventory, because it is the last service in the chain  

<details><summary>Answer</summary>

**C.** Refund, or bring the order back? A program does not know. The plan only lists these.
</details>

**A16.** Why does the repair command refuse more than 100 corrections?

A) A big number often means that the question is wrong  
B) The list of corrections has only room for 100 lines a day  
C) More than 100 requests would overload the Inventory service  
D) Each of the corrections locks the whole product table  

<details><summary>Answer</summary>

**A.** Perhaps Inventory is only late. A limit makes somebody look before the second accident.
</details>

**A17.** What has to be in every line of the list of corrections?

A) The order, and the full name of the customer  
B) The SQL command, and the name of the database server  
C) Who approved it, why, and the value before and after  
D) The number of rows, and how many seconds it took  

<details><summary>Answer</summary>

**C.** And it can only grow: a trigger refuses UPDATE and DELETE.
</details>

**A18.** When is point-in-time recovery more than you need?

A) When the service has fewer than a thousand users  
B) When there is a standby in another data center  
C) When the data can be built again from another source  
D) When the database is smaller than about ten gigabytes  

<details><summary>Answer</summary>

**C.** A search index or a read model is rebuilt from events. Size and number of users are no reason.
</details>

## Part B — From the 📚 links

**B1.** (PostgreSQL: continuous archiving) Why can pg_dump not be part of continuous archiving?

A) Dumps lock every table as long as the archive is open  
B) Dumps are logical and do not contain enough for WAL replay  
C) Dumps do not contain the indexes and the foreign keys  
D) Dumps are made by a client, and the archive by the server  

<details><summary>Answer</summary>

**B.** Replay needs a file-system-level backup as its starting point.
</details>

**B2.** (PostgreSQL: continuous archiving) What does a new timeline protect?

A) The transactions that were not committed yet  
B) The standby against a second failover  
C) The clock of the server during the recovery  
D) The log that was written before the recovery  

<details><summary>Answer</summary>

**D.** The id is part of the file name, so the new history does not overwrite the old one. You can try several targets.
</details>

**B3.** (PostgreSQL: continuous archiving) Must the file system backup be perfectly consistent?

A) Yes, so the database has to be stopped for it  
B) No, log replay corrects what is inconsistent  
C) Yes, so a snapshot of the disk is required  
D) No, because only the indexes can be affected  

<details><summary>Answer</summary>

**B.** That is why tar is enough, and nobody has to close the shop.
</details>

**B4.** (CloudNativePG: recovery) Where does a recovery take place?

A) In a new cluster, never in place on the existing one  
B) On the standby, which is then promoted to primary  
C) In a temporary database of the same PostgreSQL server  
D) In the existing cluster, after all pods were stopped  

<details><summary>Answer</summary>

**A.** Recovery is a way to bootstrap a cluster from a physical backup.
</details>

**B5.** (CloudNativePG: recovery) The target time has no time zone. How is it read?

A) As the local time of the node  
B) As UTC  
C) It is rejected with an error  
D) As the time zone of the backup  

<details><summary>Answer</summary>

**B.** The page warns: always write the zone. In Hanoi the mistake is seven hours.
</details>

**B6.** (CloudNativePG: recovery) No transaction comes after the target time. What happens?

A) It waits for new transactions  
B) It falls back to the last backup  
C) It stops at the last transaction  
D) The recovery fails  

<details><summary>Answer</summary>

**D.** PostgreSQL stops at the first transaction after the target. If there is none, it has not reached the target.
</details>

**B7.** (CloudNativePG: WAL archiving) What is archive_timeout by default, and what does it give you?

A) Five minutes: the time until a failed upload is repeated  
B) One hour: the time that the standby may be behind the primary  
C) One minute: an upper limit for the time of a full backup  
D) Five minutes: an upper limit for the RPO with low traffic  

<details><summary>Answer</summary>

**D.** A log segment that is not full is closed and archived after this time.
</details>

**B8.** (Confluent: consumer) What does the page recommend for a consumer that writes to an external system?

A) Store the offsets with the output, in one atomic write  
B) Commit the offsets before the output is written  
C) Use one consumer group for each partition  
D) Commit automatically, every five seconds  

<details><summary>Answer</summary>

**A.** And seek to the stored offsets when a partition is assigned. Exactly what Inventory does.
</details>

**B9.** (AWS: REL09-BP04) Which of these is named as an anti-pattern?

A) Restoring a backup in an account of its own for the test  
B) Automating the restore test so that it runs on a schedule  
C) Keeping more backups than the recovery point objective needs  
D) Restoring a backup, but not querying any data from it  

<details><summary>Answer</summary>

**D.** Assuming that a backup exists, or that it is fast enough, is on the list too.
</details>

**B10.** (Azure Well-Architected: disaster recovery) How does the page treat failback?

A) As a process of its own, separate from failover  
B) As something that is only needed for compliance reasons  
C) As unnecessary when the secondary region is large enough  
D) As the last step of every failover, always automatic  

<details><summary>Answer</summary>

**A.** It gets its own plan, built with the same principles.
</details>

**B11.** (Google SRE book: data integrity) What is the first layer of defence against deleted data?

A) Validation of the data  
B) Soft deletion  
C) A full backup every night  
D) Replication to another site  

<details><summary>Answer</summary>

**B.** Then come backups, and then early detection by checks between the data stores.
</details>

**B12.** (GitLab postmortem 2017) Why did nobody notice that the pg_dump backups failed?

A) The job was switched off after a change of the schedule  
B) The backups were there, but in the wrong S3 bucket  
C) The mails about the failure were rejected by the receiver  
D) The alert had been muted during a period of maintenance  

<details><summary>Answer</summary>

**C.** The dump had been made with an old version of pg_dump, and the bucket was empty. Restore tests had no owner.
</details>
