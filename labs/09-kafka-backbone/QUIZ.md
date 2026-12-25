# Lab 09 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Analytics, recommendations and fraud detection all need every order event, each at its own speed. What makes this cheap in Kafka?

A) Each group gets its own copy of the topic  
B) The topic keeps one shared offset for all  
C) Each group only stores its own offsets  
D) The broker pushes slower to a slower group  

<details><summary>Answer</summary>

**C.** Reading does not remove an event, so a group is just a set of positions in the same log. 📖 🔍 *Vì sao*.
</details>

**A2.** Two events of the same order must be read in the order they were written. What guarantees that?

A) They are sent by the same producer with acks=all to any partition  
B) They carry timestamps, and the consumer group sorts by them  
C) They have the same key and the partition count stays the same  
D) They are read by consumers of the same group, whatever the key is  

<details><summary>Answer</summary>

**C.** Order exists only inside one partition; key and partition count decide which one. 📖 🛠️ step 2.
</details>

**A3.** `orders.v1` has 6 partitions. A group runs 8 consumers. What do the last two do?

A) They take every fourth event of the others  
B) They make Kafka create two more partitions  
C) They read the same partitions as two others  
D) They stay idle until a partition becomes free  

<details><summary>Answer</summary>

**D.** A partition belongs to one consumer of a group at a time, so partitions limit the parallelism. 📖 🛠️ step 5 and the test with 5 consumers.
</details>

**A4.** The consumer has just saved the event with offset 41. Which offset does it commit?
new TopicPartitionOffset(partition, ???)

A) 41, the last event it saved  
B) 42, the next event to read  
C) The end of the log right now  
D) 40, to read one event again  

<details><summary>Answer</summary>

**B.** A committed offset is a position: where the group continues. 📖 `OrderFeed.Commit`.
</details>

**A5.** In Break 1 the consumer commits first and then saves. The process is killed in between. What happens to the batch?

A) It is never processed, and the lag still goes to 0  
B) It is saved twice, because the commit is repeated  
C) It is read again by the next consumer of the group  
D) It stays in the topic with a "failed" marker on it  

<details><summary>Answer</summary>

**A.** Kafka believes the batch is done. Nothing reports the loss; only a count finds it. 📖 💥 Break 1.
</details>

**A6.** With "save, then commit", a crash between the two steps makes events come twice. Why is the report still right?

A) Kafka removes the repeated events before the delivery  
B) The event id is the primary key, so repeats are ignored  
C) The commit is part of the same transaction as the save  
D) The idempotent producer filters what the consumer reads  

<details><summary>Answer</summary>

**B.** At-least-once delivery plus an idempotent store gives an effect that counts once. 📖 `SalesStore.Save`.
</details>

**A7.** What does `EnableIdempotence = true` on the producer protect against?

A) A retry writing the same event into the log twice  
B) A broker losing an event that it already confirmed  
C) A consumer handling the same event a second time  
D) An application calling Publish twice for one order  

<details><summary>Answer</summary>

**A.** The broker drops a repeated batch of the same producer session. It knows nothing about your business. 📖 🛠️ step 1.
</details>

**A8.** Topic with 3 replicas, `min.insync.replicas=2`, producer with `acks=all`. One broker dies. What can the producer still do?

A) Write at once, because two replicas are always enough  
B) Only read, until the third replica has come back  
C) Write, but every event needs a confirmation by hand  
D) Write, after a pause until new leaders are elected  

<details><summary>Answer</summary>

**D.** Two in-sync replicas remain, which is the minimum; the pause is the time to notice the dead broker. 📖 📏 *Số đo*.
</details>

**A9.** Why was the longest wait about ten seconds after `docker kill`, and much shorter after `docker stop`?

A) A stopped broker keeps answering the producers until it is started again  
B) A killed broker says nothing, so the cluster waits for its session to expire  
C) A killed broker must copy its data to the others before they can take over  
D) A stopped broker leaves its partitions without a leader for a longer time  

<details><summary>Answer</summary>

**B.** `docker stop` lets the broker hand over its leaders first; `kill` is noticed only by a missing heartbeat. 📖 📏 *Số đo*.
</details>

**A10.** All events are keyed by country and 70% of the orders are Vietnamese. You double the number of consumers. What changes?

A) Nothing: one consumer still has the hot partition  
B) The hot partition moves to the fastest consumer  
C) The lag halves, as the work is divided again  
D) Kafka splits the hot partition between consumers  

<details><summary>Answer</summary>

**A.** One key is one partition is one consumer. Only a better key helps. 📖 💥 Break 2.
</details>

**A11.** Somebody raises `orders.v1` from 6 to 9 partitions. Why do orders that are being processed get into trouble?

A) The producer refuses keys that were used before that  
B) The offsets of all groups are set back to the start  
C) Existing events are moved while consumers read them  
D) Later events of an order may land in another partition  

<details><summary>Answer</summary>

**D.** The partition is hash(key) modulo the number of partitions. Old events stay where they are. 📖 💥 Break 3.
</details>

**A12.** What is the safe way to get more partitions when the order per key matters?

A) A new consumer group that starts at the latest offset of the existing topic  
B) More partitions on the same topic, followed by a restart of all consumers  
C) A new topic with more partitions, and consumers that finish the old one first  
D) More partitions on the same topic, added at night when there are few orders  

<details><summary>Answer</summary>

**C.** `orders.v2` keeps every key in one place; the switch happens at a clear point. 📖 💥 Break 3.
</details>

**A13.** The data team fixed a bug in its report and wants to calculate 30 days again, without disturbing the running report. What do you do?

A) Delete the consumer offsets topic and restart  
B) Ask Ordering to publish the last 30 days again  
C) Start a new group with its own empty store  
D) Set the offsets of the running group back to 0  

<details><summary>Answer</summary>

**C.** The new version catches up next to the old one; switch over when its lag is 0. 📖 🛠️ step 6.
</details>

**A14.** `ResetAsync` says "still has running consumers", although you killed the only consumer two seconds ago. Why?

A) Its last commit is still being written  
B) Its session has not expired yet  
C) Its group id is still used by a producer  
D) Its partitions are locked for retention  

<details><summary>Answer</summary>

**B.** A killed consumer does not say goodbye. The broker waits for the session timeout (10 s in the lab, 45 s by default). 📖 🧯 *Lỗi thường gặp*.
</details>

**A15.** You replay "from 7 days ago" and also get events that are three weeks old. How is that possible?

A) Kafka rounds the timestamp to a whole segment  
B) They were written to the log after newer events  
C) Retention gave the old events a new timestamp  
D) The offsets of a replay are always approximate  

<details><summary>Answer</summary>

**B.** A timestamp is only used to find a start offset. From there on everything is read, in log order. 📖 🛠️ step 6.
</details>

**A16.** Why does the .NET producer in this lab set `Partitioner.Murmur2Random`?

A) To choose the same partition as Java producers  
B) To keep the order when partitions are added  
C) To choose a partition without knowing the key  
D) To spread events evenly even with a poor key  

<details><summary>Answer</summary>

**A.** The default of librdkafka is CRC32. A Java and a .NET producer would split the events of one order. 📖 🛠️ step 1.
</details>

**A17.** A consumer has read 150 events but not saved them, and a rebalance takes the partition away. What does the lab do?

A) It hands the unsaved events over to the new consumer directly  
B) It keeps the partition until the whole topic has been processed  
C) It saves and commits the batch before giving the partition back  
D) It drops the batch and lets the new consumer read it once again  

<details><summary>Answer</summary>

**C.** The revoked handler runs before the partition moves, so it is the last chance to finish. Dropping would also be correct, just double work. 📖 🛠️ step 5.
</details>

**A18.** Which situation in the comparison table is a better fit for a RabbitMQ queue than for Kafka?

A) A stream of clicks that must be kept for thirty days  
B) An order feed that five teams read at their own speed  
C) Jobs with a delay, a priority and a retry per message  
D) A rebuild of a read model from all events of the past  

<details><summary>Answer</summary>

**C.** A queue manages single messages; a log manages positions. 📖 ⚖️ *So sánh phương án*.
</details>

## Part B — From the 📚 links

**B1.** According to the Kafka design page, when is a message "committed"?

A) When a majority of all replicas has written it to disk  
B) When at least one consumer group has read and stored it  
C) When the leader has written it and answered the producer  
D) When all in-sync replicas have added it to their log  

<details><summary>Answer</summary>

**D.** Committed means applied by the whole ISR, and only committed messages are given to consumers. 📖 [Kafka design](https://kafka.apache.org/44/design/design/), Message Delivery Semantics.
</details>

**B2.** What does the Kafka design page recommend for exactly-once results in an external system, such as a database?

A) Store the offset in the same place as the output  
B) Commit the offset first and write the output later  
C) Use acks=all together with one partition per table  
D) Turn on transactions in the consumer of the topic  

<details><summary>Answer</summary>

**A.** Then offset and result change together, without a two-phase commit. 📖 [Kafka design](https://kafka.apache.org/44/design/design/), Message Delivery Semantics.
</details>

**B3.** Which steps does Kafka's own exactly-once support cover?

A) Read from Kafka, process, write to Kafka  
B) Read from Kafka, process, send an e-mail  
C) Read from Kafka, process, call a web API  
D) Read from a database, process, write to it  

<details><summary>Answer</summary>

**A.** Output records and offsets are written in one Kafka transaction. Other systems have to cooperate. 📖 [Kafka design](https://kafka.apache.org/44/design/design/), Using Transactions.
</details>

**B4.** Why did Kafka choose to let consumers pull instead of pushing to them?

A) A pull lets the broker decide how fast everybody reads  
B) A slow consumer can fall behind and catch up later  
C) A pull needs fewer network connections per consumer  
D) A push cannot be compressed or sent in larger batches  

<details><summary>Answer</summary>

**B.** With push the broker sets the pace and can overwhelm a consumer. 📖 [Kafka design](https://kafka.apache.org/44/design/design/), Push vs. pull.
</details>

**B5.** What does log compaction guarantee for a key?

A) At least its last value is kept  
B) Its values are merged into one record  
C) Exactly one value is ever visible  
D) All values of the last day are kept  

<details><summary>Answer</summary>

**A.** Older values may disappear, newer ones may still be there several times for a while. 📖 [Kafka design](https://kafka.apache.org/44/design/design/), Log Compaction.
</details>

**B6.** How do you delete a key from a compacted topic?

A) Remove its offset with the delete-records command  
B) Lower the retention time until the key disappears  
C) Send a message with that key and a null value  
D) Send a message with that key and an empty string  

<details><summary>Answer</summary>

**C.** That record is a tombstone; it is itself removed later, after `delete.retention.ms`. 📖 [Kafka design](https://kafka.apache.org/44/design/design/), Log Compaction Basics.
</details>

**B7.** What is the status of the new consumer rebalance protocol (KIP-848)?

A) A preview in Kafka 4.x that brokers keep disabled by default  
B) Production-ready for Java clients, and not planned for other ones  
C) The only protocol since Kafka 4.0, as the classic one was removed  
D) Production-ready since Kafka 4.0, but clients must switch it on  

<details><summary>Answer</summary>

**D.** `group.protocol=consumer` enables it; the default is still classic. 📖 [Consumer rebalance protocol](https://kafka.apache.org/44/operations/consumer-rebalance-protocol/).
</details>

**B8.** You switch a consumer to `group.protocol=consumer`. Who decides about its session timeout and heartbeat interval now?

A) The client configuration  
B) The broker configuration  
C) The topic configuration  
D) The group leader's settings  

<details><summary>Answer</summary>

**B.** `session.timeout.ms` and `heartbeat.interval.ms` can no longer be used in the client. 📖 [Consumer rebalance protocol](https://kafka.apache.org/44/operations/consumer-rebalance-protocol/).
</details>

**B9.** With the default settings of the .NET client, when does an offset become ready for the automatic commit?

A) Right after your code handled the message  
B) Just before Consume returns the message  
C) When the next Consume call has been made  
D) When the message was saved by the consumer  

<details><summary>Answer</summary>

**B.** So the background commit may cover a message that is still being processed. 📖 [.NET client](https://docs.confluent.io/kafka-clients/dotnet/current/overview.html), Auto offset commit.
</details>

**B10.** Which approach does the .NET client page prefer for at-least-once without blocking the loop?

A) EnableAutoOffsetStore=false and StoreOffset after processing  
B) EnableAutoCommit=false and a synchronous Commit per message  
C) EnableAutoCommit=true and all of the other settings unchanged  
D) EnableAutoOffsetStore=true and a Seek after each failed message  

<details><summary>Answer</summary>

**A.** The background thread then commits only what you have marked as done. 📖 [.NET client](https://docs.confluent.io/kafka-clients/dotnet/current/overview.html), Store offsets.
</details>

**B11.** Wolverine 7 changed its Kafka client. What can surprise you after the upgrade from version 6?

A) Messages without a key are no longer accepted  
B) Offsets are committed before the handler runs  
C) Topics are deleted and created again at startup  
D) Most keys go to another partition than before  

<details><summary>Answer</summary>

**D.** Version 6 hashed with the librdkafka default (CRC32), version 7 uses murmur2 like Java. 📖 [Wolverine Kafka](https://wolverinefx.net/guide/messaging/transports/kafka.html), Partitioner.
</details>

**B12.** Which queue feature is missing in RabbitMQ streams?

A) Consumer acknowledgements  
B) Replay from a timestamp  
C) Publisher confirms  
D) Dead letter exchanges  

<details><summary>Answer</summary>

**D.** Reading does not remove messages, so features of single messages (dead lettering, priority, TTL) do not exist. 📖 [RabbitMQ streams](https://www.rabbitmq.com/docs/streams), Feature Matrix.
</details>
