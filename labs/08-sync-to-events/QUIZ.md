# Lab 08 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Which step of the ShopFlow checkout stays synchronous, and why?

A) Adding points: the balance is shown on the next page  
B) Sending the mail: the customer expects it with the reply  
C) Reserving stock: the customer needs that answer now  
D) Charging the card: money must always move before the reply  

<details><summary>Answer</summary>

**C.** Only a question whose answer changes the reply has to be asked before the reply. 📖 🛠️ step 1.
</details>

**A2.** Five services are called in a row and each is up 99.9% of the time. What is the availability of the whole call?

A) Still 99.9%, because every service meets its target  
B) 95%, because each one takes away a full percent  
C) About 99.98%, because failures rarely coincide  
D) About 99.5%  

<details><summary>Answer</summary>

**D.** 0.999 to the power of 5, assuming independent failures: about 216 minutes in 30 days. 📖 📏.
</details>

**A3.** In the old chain Loyalty is down. What did the outage scenario find besides failed checkouts?

A) Points were given for orders that were cancelled  
B) Orders were stored twice by the retrying clients  
C) Cards were charged for orders that do not exist  
D) Stock went below zero for popular products  

<details><summary>Answer</summary>

**C.** Payment comes before Loyalty in the chain and nobody wrote the refund. 📖 💥 / 📏.
</details>

**A4.** Loyalty is down for an hour and checkout publishes events. Where do its orders wait?

A) In the memory of the Ordering process  
B) In Loyalty's own durable queue at the broker  
C) In Ordering's outbox table until Loyalty calls back  
D) In the dead-letter queue, until somebody replays it  

<details><summary>Answer</summary>

**B.** Each subscriber owns a durable queue. The outbox only waits for the broker, not for consumers. 📖 🛠️ step 7.
</details>

**A5.** What exactly does the outbox guarantee?

A) The event reaches every consumer before the customer gets a reply  
B) The order row and its event are committed together or not at all  
C) The order row is rolled back if a consumer rejects the event  
D) The event is delivered to each consumer exactly one time  

<details><summary>Answer</summary>

**B.** Delivery stays at least once and asynchronous. 📖 `Outbox.CommitAsync`.
</details>

**A6.** The Ordering process is killed right after the commit and before anything was sent. What happens to the event?

A) It is lost, and only the reconciliation job can find it  
B) It is sent by RabbitMQ, which had already received it  
C) It is found in the outbox table after a restart and sent  
D) It is recreated by the client when it repeats the request  

<details><summary>Answer</summary>

**C.** See the test `An_order_whose_process_died_before_sending_still_gets_its_event`. 📖 TODO 2.
</details>

**A7.** Why does `Outbox.CommitAsync` not await the flush after the commit?

A) The transaction would stay open until all consumers are done  
B) Awaiting it would roll back the order when the broker refuses  
C) Wolverine throws when a flush is awaited outside a handler  
D) A broker that hangs would otherwise hang the checkout as well  

<details><summary>Answer</summary>

**D.** The flush waits for the first send attempt. With a paused broker the awaited version ran into a 30 s timeout. 📖 🧯.
</details>

**A8.** An event publishes the order's lines, prices and total, but only a `customerId`. Why no e-mail address?

A) Every subscriber would then hold a copy of personal data  
B) The e-mail address would make the message exceed its size limit  
C) CloudEvents forbids personal data inside the data field  
D) RabbitMQ cannot encrypt messages between two services  

<details><summary>Answer</summary>

**A.** Fat does not mean everything. Data you publish ends up in queues, inboxes, logs and backups you do not control. 📖 ⚖️.
</details>

**A9.** Five subscribers receive an event with only an `orderId`. How many calls does Ordering get for 3,000 orders?

A) 5, because every subscriber asks once for the whole list  
B) 15,000  
C) None, because the queue already contains the order  
D) 3,000, because the first answer is shared by all of them  

<details><summary>Answer</summary>

**B.** One call back per subscriber and per order; that is what the scenario counted. 📖 💥 Break 1.
</details>

**A10.** Besides the extra load, what else does the thin event break?

A) Messages can no longer be stored in a durable queue  
B) Subscribers cannot work while Ordering is down  
C) Subscribers can no longer remove duplicate messages  
D) Ordering can no longer publish in the same transaction  

<details><summary>Answer</summary>

**B.** The temporal coupling is back, in the other direction. The messages end in the dead-letter queue. 📖 💥 Break 1.
</details>

**A11.** A price has not changed for three weeks, so no event came. How does Ordering know that its copy is still good?

A) A heartbeat from Catalog says how far the feed has come  
B) It asks Catalog for the version number at every checkout  
C) The row stores when it was changed, which is recent enough  
D) It reloads the complete price list from Catalog every hour  

<details><summary>Answer</summary>

**A.** Silence can mean "no change" or "broken feed". Freshness belongs to the feed, not to the row. 📖 🛠️ step 3.
</details>

**A12.** The copy is 20 minutes old and Catalog does not answer. What does the agreed rule say?

A) Refuse the order until Catalog answers again  
B) Sell at the copied price and note how old it was  
C) Accept the order without a price and add it later  
D) Retry Catalog until the client gives up waiting  

<details><summary>Answer</summary>

**B.** Up to 60 minutes the business accepts an old price; after that Ordering refuses. 📖 `PriceRule`.
</details>

**A13.** `PriceChanged` version 3 is applied, then version 2 arrives late. What happens in the solution?

A) Nothing: the upsert only accepts a higher version  
B) Both rows are kept and the newest is read  
C) The message fails and goes to the dead-letter queue  
D) Version 2 wins because it arrived last  

<details><summary>Answer</summary>

**A.** Messages can overtake each other, for example after a retry. 📖 TODO 4.
</details>

**A14.** Wolverine's inbox already drops repeated messages. Why is a unique `order_id` in the consumer's table still needed?

A) The same order can arrive again under a new message id  
B) The inbox is skipped while the handler runs in parallel  
C) The inbox forgets a message as soon as it is handled  
D) The inbox only works for messages from other vendors  

<details><summary>Answer</summary>

**A.** The inbox knows envelope ids and keeps them 5 minutes by default. The business key has no expiry. 📖 `DuplicateTests`.
</details>

**A15.** Two copies of one order reach the Payment handler at the same moment. What protects a real customer from paying twice?

A) The primary key of the journal, which blocks the second call  
B) The queue, which never delivers two copies in parallel  
C) The check of the journal at the start of the handler  
D) The order id, sent to the card gateway as idempotency key  

<details><summary>Answer</summary>

**D.** Both copies can pass the check, and the primary key only decides after the external call. 📖 `OrderWork.DoAsync`.
</details>

**A16.** The Analytics team wants to receive orders. What has to change in Ordering?

A) One line that adds Analytics to the list of receivers  
B) A new event type with the fields Analytics needs  
C) Nothing: Analytics binds its own queue to the exchange  
D) A restart, so that the new queue is discovered  

<details><summary>Answer</summary>

**C.** The publisher knows an exchange, not its subscribers. 📖 TODO 7 and `A_new_team_joins_while_Ordering_keeps_running`.
</details>

**A17.** Why does the solution not share an assembly with the event classes between services?

A) JSON serialization needs different classes on both sides  
B) .NET cannot load one assembly into several processes  
C) Services would have to upgrade together when it changes  
D) Wolverine only accepts classes from the entry assembly  

<details><summary>Answer</summary>

**C.** The contract is the AsyncAPI document and the type name. Each subscriber declares only the fields it reads. 📖 🛠️ step 5.
</details>

**A18.** What does `WireContractTests` compare with the AsyncAPI document?

A) The queue names that are configured in RabbitMQ  
B) The JSON that the test itself serializes from a sample  
C) The C# record of the event, read by reflection  
D) The bytes that really arrive on the documented exchange  

<details><summary>Answer</summary>

**D.** Exchange and routing key come from the document as well, so a wrong address is found too. 📖 `WireContractTests`.
</details>

## Part B — From the 📚 links

**B1.** According to Fowler, what is the trap of event notification?

A) The source must wait for all receivers to respond  
B) It requires every service to keep a full event log  
C) A larger flow exists that no program text shows  
D) Events are always slower than direct calls  

<details><summary>Answer</summary>

**C.** Such a flow can often only be found by watching the live system. 📖 *What do you mean by "Event-Driven"?*
</details>

**B2.** Fowler describes an event that is really a "passive-aggressive command". When is that?

A) The receiver ignores an event that it should have handled  
B) The receiver answers the event with an angry error message  
C) The sender repeats the event until somebody reacts to it  
D) The sender expects a certain action but words it as news  

<details><summary>Answer</summary>

**D.** If the sender expects a specific action, it should send a command message. 📖 *What do you mean by "Event-Driven"?*
</details>

**B3.** Which benefit does Fowler name for event-carried state transfer?

A) Receivers keep working while the source system is unavailable  
B) Receivers always see the latest state of the source system  
C) Receivers become simpler because they keep no state  
D) Receivers need less storage because data is not copied  

<details><summary>Answer</summary>

**A.** The price is copied data and more complexity in the receiver. 📖 *What do you mean by "Event-Driven"?*
</details>

**B4.** What is the test for event sourcing in Fowler's article?

A) All services communicate through one message broker  
B) The state can be rebuilt from the recorded events  
C) Every change is processed asynchronously by a queue  
D) Reads and writes use two separate data models  

<details><summary>Answer</summary>

**B.** Separate read and write models are CQRS, and event sourcing can be fully synchronous. 📖 *What do you mean by "Event-Driven"?*
</details>

**B5.** In an AsyncAPI 3 document, what do the actions `send` and `receive` describe?

A) What the described application itself does with a channel  
B) What other applications may do with the channel  
C) The order in which two messages must be exchanged  
D) The direction from the broker's point of view  

<details><summary>Answer</summary>

**A.** `send` when the application sends to the channel, `receive` when it expects messages from it. 📖 *AsyncAPI document structure*, operations.
</details>

**B6.** A schema is listed under `components` and nothing refers to it. What does that mean?

A) It is only valid for messages that are received  
B) The document is invalid and is rejected  
C) It applies to all messages by default  
D) It is not part of the API  

<details><summary>Answer</summary>

**D.** Items in `components` count only when something outside references them. 📖 *AsyncAPI document structure*, components.
</details>

**B7.** Where does an AsyncAPI document put details that exist only in one protocol, such as an AMQP exchange?

A) In a separate document per broker  
B) In `bindings`  
C) In `externalDocs`  
D) In `info`, next to the license  

<details><summary>Answer</summary>

**B.** Bindings map a protocol name to protocol-specific definitions, for servers, channels, operations and messages. 📖 *AsyncAPI document structure*.
</details>

**B8.** Which CloudEvents attributes are REQUIRED?

A) `type`, `dataschema`, `datacontenttype`, `source`  
B) `id`, `source`, `specversion`, `type`  
C) `id`, `source`, `subject`, `time`  
D) `id`, `type`, `time`, `data`  

<details><summary>Answer</summary>

**B.** `time`, `subject`, `dataschema` and `datacontenttype` are optional. 📖 *CloudEvents specification*, Context Attributes.
</details>

**B9.** When may a CloudEvents consumer treat two events as duplicates?

A) When `type` and `time` are the same  
B) When `id` is the same, whatever the source  
C) When the content of `data` is the same  
D) When both `source` and `id` are the same  

<details><summary>Answer</summary>

**D.** The producer must keep `source` + `id` unique for each distinct event. 📖 *CloudEvents specification*, id.
</details>

**B10.** What is a structured-mode CloudEvents message?

A) Attributes and data travel together in the message body  
B) The data must follow a schema stored in a registry  
C) Several events travel together in one message body  
D) Attributes travel as headers, data alone in the body  

<details><summary>Answer</summary>

**A.** Headers plus a plain body is binary mode; several events are batch mode. 📖 *CloudEvents specification*, Message.
</details>

**B11.** How long does Wolverine's inbox remember a handled message by default?

A) 5 minutes  
B) Until the process restarts  
C) 24 hours  
D) Until the queue is empty  

<details><summary>Answer</summary>

**A.** `Durability.KeepAfterMessageHandling`. The row is marked handled and removed later. 📖 *Idempotent Message Delivery* (Wolverine).
</details>

**B12.** A structured CloudEvent has the id `order-123`. What does the Wolverine page warn about?

A) The inbox shortens the id and may confuse two events  
B) The message is rejected because ids must be numbers  
C) A redelivery of it is not recognized by the inbox  
D) The message is stored twice in the outbox table  

<details><summary>Answer</summary>

**C.** Only GUID ids become the envelope id; anything else gets a new random one on each read (Amazon SQS excepted). 📖 *Interoperability with Non Wolverine Systems*, Deduplicating CloudEvents.
</details>
