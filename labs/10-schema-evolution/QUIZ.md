# Lab 10 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** On the night of the ticket the producer deploy was green and all four consumers died. Why did Kafka not stop the bad events?

A) The compatibility level of the broker was NONE  
B) The broker stores bytes and never looks at the value  
C) The broker only checks events that have no key  
D) The topic had too few replicas to run the check  

<details><summary>Answer</summary>

**B.** Kafka does not know what is inside an event. The check needs a registry, a serializer and a CI step. 📖 🔍 *Vì sao*.
</details>

**A2.** A value starts with these bytes. What do bytes 1 to 4 tell the consumer?
00 00 00 00 02 48 30 31 61 ...

A) How many bytes of Avro data will follow  
B) Which schema the event was written with  
C) In which partition the event was stored  
D) Which version of the consumer may read it  

<details><summary>Answer</summary>

**B.** One zero byte, then the schema id in big endian. The text of the schema is in the registry. 📖 🛠️ step 3.
</details>

**A3.** Why does the consumer need the writer's schema at all, when it has its own?

A) It must validate the sender's permissions  
B) Its own schema is only valid for the key  
C) The registry refuses consumers without it  
D) Avro data holds no field names or types  

<details><summary>Answer</summary>

**D.** Without the writer's schema the bytes cannot be cut into fields. The reader's schema says what we want to have. 📖 `OrderReader`.
</details>

**A4.** A subject has the rule BACKWARD_TRANSITIVE. In which order do you roll out a new version?

A) Any order, both sides can read each other  
B) All producers first, then the consumers  
C) All consumers first, then the producers  
D) Both at the same time, in one maintenance window  

<details><summary>Answer</summary>

**C.** Backward means new readers understand old data. Nothing promises that old readers understand new data. 📖 🛠️ step 2.
</details>

**A5.** Version 2 of the lab gives `amount` the type `["long", Money]`. Which answer did the registry give?

A) BACKWARD no, FORWARD yes  
B) BACKWARD yes, FORWARD yes  
C) BACKWARD no, FORWARD no  
D) BACKWARD yes, FORWARD no  

<details><summary>Answer</summary>

**D.** The new reader accepts a long. The old reader expects a long and may get a Money. 📖 📏 compatibility table.
</details>

**A6.** You add a field WITHOUT a default to an Avro event. Under which rule is that accepted?

A) FORWARD only  
B) BACKWARD only  
C) FULL and BACKWARD  
D) None of the three  

<details><summary>Answer</summary>

**A.** Old readers ignore the new field. New readers would miss it in old events and have nothing to fill in. 📖 📏 compatibility table.
</details>

**A7.** The CI step calls `.../versions/latest` for a subject that uses BACKWARD_TRANSITIVE. What did the lab find?

A) It said "incompatible", then the registration was accepted  
B) It said "compatible", then the registration failed with 409  
C) It answered 404, because "latest" needs a version number  
D) It compared all versions, because the rule is transitive  

<details><summary>Answer</summary>

**B.** "latest" compares with one version only. The gate posts to `.../versions` instead. 📖 `SchemaGate`.
</details>

**A8.** Somebody mistypes the subject name in the CI step. The registry is asked with `.../versions/latest`. What comes back from Apicurio?

A) `422`, since the schema does not fit to the subject  
B) `404`, since the subject has never been registered  
C) `is_compatible: true`, since there is nothing to compare  
D) `is_compatible: false`, since the names are different  

<details><summary>Answer</summary>

**C.** A typo turns the gate into decoration. That is why the gate first asks whether the subject exists. 📖 🛠️ step 1.
</details>

**A9.** What is the compatibility level of a fresh Apicurio 3.4.1 container without any configuration?

A) BACKWARD  
B) FULL  
C) NONE  
D) FORWARD_TRANSITIVE  

<details><summary>Answer</summary>

**C.** Confluent's registry starts with BACKWARD, Apicurio accepts everything until you set a rule. 📖 `docker-compose.yml`.
</details>

**A10.** The CI step cannot reach the registry. Which behaviour is right?

A) Retry until the registry is back, no limit  
B) Exit code 0, the next build will check it  
C) Exit code 2, and the merge is blocked  
D) Exit code 0 with a warning in the log  

<details><summary>Answer</summary>

**C.** A gate that cannot ask must not say yes. 📖 `ShopFlow.SchemaCheck`.
</details>

**A11.** The producer is configured with `AutoRegisterSchemas = false`. What happens when its schema is not in the registry?

A) The event is sent with the id of the latest version  
B) The event is sent without a schema id in front  
C) Serializing fails, so nothing reaches the topic  
D) The client registers the schema and warns in the log  

<details><summary>Answer</summary>

**C.** With auto registration the first service that starts would decide about the contract. 📖 `OrderPublisher`.
</details>

**A12.** What is the job of the upcaster?

A) Register the next version of the schema when it is needed  
B) Write old events again, so that the topic has one version  
C) Convert new events back for the consumers of last month  
D) Turn every old shape into the shape of today, in one place  

<details><summary>Answer</summary>

**D.** The rest of the code sees one `OrderEvent` and no version numbers. 📖 🛠️ step 3.
</details>

**A13.** Break 1: checks off, `amount` is now an object, the consumer has no dead-letter topic. What does the dashboard show?

A) Offsets that stand still and a lag that grows as fast as the producer writes  
B) Offsets that jump back to the start of the topic after every single restart  
C) Offsets that stand still and a lag that stays at one event per partition  
D) Offsets that move on and a lag of zero, while the ledger misses some orders  

<details><summary>Answer</summary>

**A.** The consumer cannot get past the first bad event, and restarting does not remove it. 📖 💥 Break 1.
</details>

**A14.** The registry is down for ten minutes. What should the consumer do with the events it cannot decode?

A) Try three times, then crash for good  
B) Skip them and write a line in the log  
C) Send them to the dead-letter topic  
D) Wait and try the same event again  

<details><summary>Answer</summary>

**D.** The next event would fail too. Dead letters would only move the whole topic to the wrong place. 📖 `OrderConsumer.IsOutage`.
</details>

**A15.** When may the consumer move its offset past a bad event?

A) After the dead-letter topic has confirmed the copy  
B) After a person has looked at the event and repaired it  
C) At the next commit, because it happens in the background  
D) Before it sends the copy, so that it cannot get stuck  

<details><summary>Answer</summary>

**A.** Moving first and crashing in between would lose the event. 📖 `DeadLetters.Send`.
</details>

**A16.** "Paid" of one order went to the dead letters. "Shipped" of the same order arrives and is fine. What does `ParkOrder` do?

A) Sends "shipped" to the dead letters as well  
B) Books "shipped" and reports a gap for later  
C) Stops the partition until "paid" is repaired  
D) Books "shipped" and marks the order as paid  

<details><summary>Answer</summary>

**A.** Skipping one event breaks the order of its key. Parking keeps it, for this order only. 📖 💥 Break 2.
</details>

**A17.** Why does the dead letter keep the same key as the original event?

A) Events of one order stay in order in that topic too  
B) The key holds the reason why the event has failed  
C) Otherwise the original event would be overwritten  
D) The broker rejects dead letters that have no key  

<details><summary>Answer</summary>

**A.** Same key, same partition, same order. The redrive depends on it. 📖 `DeadLetters.ToMessage`.
</details>

**A18.** In the measurement, plain JSON was about three times as large as Avro per value. What happened with lz4 on the broker?

A) The gap became much larger  
B) Avro could not be compressed at all  
C) JSON became smaller than Avro  
D) The gap became much smaller  

<details><summary>Answer</summary>

**D.** Field names repeat in every event, and that is what a compressor removes best. 📖 📏 size table.
</details>

## Part B — From the 📚 links

**B1.** Per the Confluent page, what is the difference between BACKWARD and BACKWARD_TRANSITIVE?

A) The new schema is checked against the last version, or against all of them  
B) Consumers can read old data, or producers can read the new data as well  
C) Fields can only be added, or they can be added and also be removed  
D) The rule is valid for one subject, or for every subject of the registry  

<details><summary>Answer</summary>

**A.** With versions X-2, X-1, X, plain BACKWARD says nothing about X reading X-2. 📖 [Schema evolution] *Backward compatibility*.
</details>

**B2.** Which reason does the Confluent page give for choosing BACKWARD as the default for Kafka?

A) It makes the check faster than the transitive ones  
B) It is the only rule that Protobuf supports in full  
C) Producers can be deployed before all the consumers  
D) Consumers can be rewound to the start of the topic  

<details><summary>Answer</summary>

**D.** Kafka keeps old events, so the new code must be able to read them. 📖 [Schema evolution] *Backward compatibility*.
</details>

**B3.** A change is incompatible, e.g. a number becomes a string. What does the Confluent page call the more likely way out?

A) A new topic, and applications move over to it  
B) Rewriting all of the old events in the same topic  
C) Deleting the old version of it from the registry  
D) The rule NONE for one day, then BACKWARD again  

<details><summary>Answer</summary>

**A.** The other way is upgrading every client at the same time, which is rarely possible. 📖 [Schema evolution] *No compatibility checking*.
</details>

**B4.** Which order of upgrades does the Confluent page give for FORWARD?

A) Producers and consumers at once, because neither of them can read the other's data  
B) Producers first, and old data must be out of the consumers' reach before they follow  
C) Consumers first, and the producers follow when all of the consumers are running  
D) Any order, because forward compatible data can be read by every old consumer  

<details><summary>Answer</summary>

**B.** FORWARD does not promise that the new reader understands old data. 📖 [Schema evolution] *Order of upgrading clients*.
</details>

**B5.** Avro specification: the reader's record has a field that the writer's record does not have. When is this an error?

A) When the reader's field is a union that has null  
B) When the field is not the last one in the record  
C) When the reader's field has no default value  
D) When the writer's record has more fields as well  

<details><summary>Answer</summary>

**C.** With a default, the reader takes the default. 📖 [Avro specification] *Schema Resolution*.
</details>

**B6.** Avro specification: which promotion is allowed between writer and reader?

A) string → long  
B) long → double  
C) long → int  
D) double → long  

<details><summary>Answer</summary>

**B.** A reader may widen: int to long, float, double; long to float, double. 📖 [Avro specification] *Schema Resolution*.
</details>

**B7.** Avro specification: the writer's enum symbol is unknown to the reader's enum. What happens?

A) The symbol is always read as a plain string value  
B) The first symbol of the reader's enum is always used  
C) The reader's enum default is used, or an error is raised  
D) The field is skipped, as if it was not in the record  

<details><summary>Answer</summary>

**C.** Without a default in the reader's enum a new symbol breaks old readers. 📖 [Avro specification] *Schema Resolution*.
</details>

**B8.** Which storage does the Apicurio page recommend for production?

A) A Git repository  
B) Apache Kafka  
C) In-memory H2  
D) PostgreSQL  

<details><summary>Answer</summary>

**D.** Kafka storage exists and is used in this lab, H2 is meant for development, GitOps is experimental. 📖 [Apicurio Registry] *Key features*.
</details>

**B9.** How does the Apicurio page say that existing Confluent serializers can use it?

A) By running a proxy that translates the schema ids  
B) By pointing the registry URL at `/apis/ccompat/v7`  
C) By replacing them with the serializers of Apicurio  
D) By switching the registry to its Confluent storage  

<details><summary>Answer</summary>

**B.** Apicurio implements the Confluent API. The lab uses the .NET client of Confluent that way. 📖 [Apicurio Registry].
</details>

**B10.** Per the Confluent page about serializers, what comes between the schema id and the data only for Protobuf?

A) A checksum that is calculated over the serialized data  
B) Indexes that say which message type of the schema it is  
C) The names of the fields that are different from default  
D) The length of the data as a number of four fixed bytes  

<details><summary>Answer</summary>

**B.** One .proto file can hold several messages. For the first message the index is a single 0 byte. 📖 [Wire format].
</details>

**B11.** Kafka Connect article: `errors.tolerance = all` is set and nothing else. What happens to a bad message?

A) It stops the task, and the status shows FAILED  
B) It is dropped, and by default no log line says so  
C) It is tried again until the connector is restarted  
D) It goes to a dead letter queue with a default name  

<details><summary>Answer</summary>

**B.** The article compares counts of source and target to prove the loss. 📖 [Dead letter queues] *Silently ignore*.
</details>

**B12.** Proto best practices: you delete a field from a Protobuf message. What should you do with its tag number?

A) Reserve it, so that nobody uses it again  
B) Shift the later numbers down to close the gap  
C) Leave a comment, the compiler finds the reuse  
D) Give it to the next new field that is added  

<details><summary>Answer</summary>

**A.** Old serialized data may still be in a log somewhere, and it would be read as the wrong field. 📖 [Proto Best Practices].
</details>
