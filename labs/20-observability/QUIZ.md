# Lab 20 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Every team shows a green dashboard, yet orders are stuck. Why did no chart turn red?

A) Prometheus had reached its limit of time series and stopped counting  
B) The faulty service failed at nothing: it ignored a message  
C) The Collector masked the status codes together with the e-mail addresses  
D) The charts were built from sampled traces, and the bad ones were dropped  

<details><summary>Answer</summary>

**B.** Payment saw an unknown answer, wrote a warning and returned. No exception, no failed request, so nothing for an error chart to count. 📖 README, Vì sao
</details>

**A2.** Which signal answers "where on its way did this one order stop?"

A) A histogram  
B) A gauge  
C) A trace  
D) A counter  

<details><summary>Answer</summary>

**C.** A metric says that something is wrong and how often. A trace shows the way of one order through all services. The log then says what happened there. 📖 README, Vì sao
</details>

**A3.** Which client in this lab does NOT pass the trace on by itself?

A) The gRPC client  
B) The Kafka client  
C) ASP.NET Core, when it receives a request  
D) `HttpClient`  

<details><summary>Answer</summary>

**B.** `HttpClient` (also under gRPC) and ASP.NET Core handle `traceparent`. For Kafka we write and read the header ourselves in `MessageTrace`. 📖 README, Vì sao; bước 2
</details>

**A4.** The outbox table has a column `trace_parent`. What would go wrong without it?

A) The order and the message would no longer be saved in one transaction  
B) The message could be sent twice, because the relay could not recognise it  
C) The relay sends later, so the message would start a new trace  
D) Payment would reject the message, because the header is required  

<details><summary>Answer</summary>

**C.** When the relay sends, the request is long over. The business keeps working, which is why nobody notices the cut. 📖 README, bước 3; Break 2
</details>

**A5.** The call to Inventory hung loose in the tree, without a parent. What was the cause?

A) A span in between came from a source nobody had subscribed to  
B) Tail sampling had kept one half of the trace and dropped the other  
C) Inventory's clock was behind the clock of Ordering by a few milliseconds  
D) The header `traceparent` was lost, because gRPC uses HTTP/2 only  

<details><summary>Answer</summary>

**A.** `Grpc.Net.Client` starts a span of its own. Without `AddSource` it is never sent, and its child points to a parent that does not exist in Tempo. 📖 README, bước 1
</details>

**A6.** Why does `ConfigureCommandFilter` drop queries when `Activity.Current` is null?

A) Such queries may contain personal data of customers  
B) A query without a parent has always failed before  
C) Polling for work would fill Tempo with traces of one span  
D) Npgsql throws an exception when it has no parent span  

<details><summary>Answer</summary>

**C.** The relay asks ten times a second. A query that belongs to no request is housekeeping, not a story. 📖 README, bước 1
</details>

**A7.** Which business metric would have raised the alarm for this ticket?

A) The CPU time of Payment  
B) `http.server.request.duration`  
C) `shopflow.orders.waiting`  
D) `shopflow.orders.placed`  

<details><summary>Answer</summary>

**C.** A silent failure cannot be counted as a failure. What can be counted is the work that should be finished and is not. 📖 README, bước 4
</details>

**A8.** What is an exemplar?

A) A single measurement that remembers its trace id  
B) The first log line of every request, kept for comparison  
C) A recorded value that lies above the 95th percentile  
D) A trace that is kept although sampling wanted to drop it  

<details><summary>Answer</summary>

**A.** It is the bridge from a chart to a trace. It only works when the metric is recorded inside the span. 📖 README, bước 4
</details>

**A9.** With 5,000 customers, the tag `customer_id` turned 14 series into 65,001. Where does the factor 13 per customer come from?

A) 13 services that send the same metric  
B) 11 buckets, one sum and one count  
C) 13 values of the tag `result`  
D) 13 exports during the measurement  

<details><summary>Answer</summary>

**B.** A histogram with 10 boundaries has 11 buckets, and each of them is a series, plus sum and count. 📖 README, Số đo
</details>

**A10.** The .NET SDK stops at 2,000 combinations per metric. What happens to customer number 2,001?

A) Its measurements raise an exception in the service  
B) It gets a series, but without buckets  
C) It replaces the customer that was seen longest ago  
D) It is counted in one common overflow series  

<details><summary>Answer</summary>

**D.** `otel_metric_overflow="true"` collects all the rest. Prometheus survives, but a chart per customer is wrong and still looks normal. 📖 README, Break 1
</details>

**A11.** `payment_method` comes from the request. Why is it checked against a list before it becomes a tag?

A) Kafka uses it to choose the partition of the message  
B) Prometheus accepts only values without a hyphen  
C) The bank refuses the payment methods it does not know  
D) Otherwise strangers could create time series at will  

<details><summary>Answer</summary>

**D.** A tag must have a small, known set of values. Unchecked input is an unlimited one. 📖 README, bước 4
</details>

**A12.** Where does the order id belong?

A) On every metric, so that a chart can be filtered by order  
B) In the labels of Loki, because they are searched fastest  
C) On spans and log lines, under one name everywhere  
D) In baggage, so that each service can read it  

<details><summary>Answer</summary>

**C.** The caller knows the order id, not the trace id. In traces and structured metadata it is cheap; as a metric tag or a Loki label it is a disaster. 📖 README, bước 5
</details>

**A13.** `otelcol validate` accepted the configuration, but e-mail addresses still reached Tempo. Why?

A) All rules ran once per span event, and most spans have none  
B) The rules ran after the exporter had sent the spans already  
C) `error_mode: ignore` switches a rule off after its first error  
D) The regular expression did not match addresses with a dot in the name  

<details><summary>Answer</summary>

**A.** Statements in one group share one inferred context, here `spanevent`. Two groups, one for `span` and one for `spanevent`, solve it. Look at the data, not only at "valid". 📖 README, bước 6
</details>

**A14.** Our own code does not log e-mail addresses. Why does the Collector mask them anyway?

A) Masking in the Collector makes the log lines shorter and cheaper  
B) Text of others, like the bank's error message, ends up in our logs  
C) The law demands two different tools for this  
D) Loki refuses log lines that contain the character `@`  

<details><summary>Answer</summary>

**B.** The bank answered `no gift card for an@example.com`. That went into an exception, a log line and a span status. 📖 README, bước 6
</details>

**A15.** Why can head sampling not keep every trace that has an error?

A) It decides before the error has happened  
B) It keeps just the first span of each trace  
C) It runs in the Collector, which sees no errors  
D) It looks at the logs only, not at the spans  

<details><summary>Answer</summary>

**A.** The decision is made at the start. Tail sampling waits for the end, and pays for that with memory. 📖 README, bước 7
</details>

**A16.** At 10% sampling, "orders per minute" on the dashboard is still correct. Why?

A) Prometheus fills the gaps between the samples  
B) The services count before any trace is dropped  
C) Traces of orders are excluded from sampling  
D) Grafana multiplies the sampled numbers by ten  

<details><summary>Answer</summary>

**B.** Metrics are counted in the service and never sampled. Only traces are. 📖 README, bước 7
</details>

**A17.** The Collector is stopped while orders come in. What happens?

A) Orders go on, and Kafka keeps the telemetry until later  
B) Orders fail with 503 until the Collector is back  
C) Orders wait in the outbox until the Collector is back  
D) Orders go on; traces and logs of that time are lost  

<details><summary>Answer</summary>

**D.** The SDK sends in the background and gives up when it must. Counters catch up, because they send running totals. 📖 README, Break 3
</details>

**A18.** A replica of Ordering is gone, but its last value of a gauge stays on the chart for minutes. What does the dashboard do about it?

A) It restarts Prometheus after each deployment  
B) It asks only for values of the last 15 seconds  
C) It adds up the values of all replicas  
D) It deletes the series of old replicas  

<details><summary>Answer</summary>

**B.** The metrics are pushed, so Prometheus does not notice that the sender is gone. `last_over_time(x[15s])` ignores whoever is silent. 📖 README, Lỗi thường gặp
</details>

## Part B — From the 📚 links

**B1.** According to the sampling page, when should you rather not sample at all?

A) When more than one team reads the traces of the system  
B) When you keep your traces for longer than a month  
C) When your traces cross the border between two services  
D) When you create only tens of small traces per second or fewer  

<details><summary>Answer</summary>

**D.** With very little data, sampling saves nothing worth the trouble. 📖 OpenTelemetry, Sampling: When not to sample
</details>

**B2.** How does the sampling page use the word "sampled"?

A) The trace is processed and exported  
B) The trace is waiting for a decision  
C) The trace was shortened to its root span  
D) The trace was looked at and then dropped  

<details><summary>Answer</summary>

**A.** Sampled means kept. The page warns that many people use the word the wrong way round. 📖 OpenTelemetry, Sampling: Terminology
</details>

**B3.** Several Collectors do tail sampling behind a plain load balancer. What does the scaling page say will happen?

A) The spans arrive twice and are stored twice  
B) Only the first Collector will get any work to do  
C) They agree on a decision with a shared cache  
D) Each sees parts of a trace and may decide differently  

<details><summary>Answer</summary>

**D.** The result is traces with missing spans. A layer of Collectors with the load-balancing exporter in front sends all spans of a trace to the same one. 📖 OpenTelemetry, Scaling the Collector
</details>

**B4.** In the tail sampling processor, what does `decision_wait` control, and what is its default?

A) The time a slow trace must last, 10 s  
B) The time before a trace is decided, 30 s  
C) The time between two exports, 10 s  
D) The time a decision is remembered, 30 s  

<details><summary>Answer</summary>

**B.** The lab sets 10 s, because an order is finished within a second. 📖 Tail sampling processor, README
</details>

**B5.** The tail sampling processor reaches `num_traces`. What does it do by default?

A) It evicts the oldest traces  
B) It stops the Collector  
C) It writes the rest to disk  
D) It keeps all traces from then on  

<details><summary>Answer</summary>

**A.** `block_on_overflow` is false by default. Then traces are lost before they were decided, which the metric `trace_dropped_too_early` counts. 📖 Tail sampling processor, README
</details>

**B6.** The semantic conventions for messaging prefer which connection between producer and consumer, and why?

A) Links, because a span can have only one parent  
B) Links, because they need less space than a parent id  
C) Parent and child, because the order must be kept  
D) Parent and child, because links are still experimental  

<details><summary>Answer</summary>

**A.** With batches, links are the only option. For a single message, the "Process" span may take the creation context as its parent, as we do. 📖 OpenTelemetry, Messaging spans
</details>

**B7.** What does the context propagation page advise for requests from external services?

A) Always continue the trace, so that both sides can compare  
B) Move the incoming trace id into baggage before using it  
C) Be careful with trace context that comes from outside  
D) Reject each request that carries a `traceparent` header  

<details><summary>Answer</summary>

**C.** Such context can be forged. And what you send out may tell others about your inside; baggage must not carry personal data. 📖 OpenTelemetry, Context propagation: Security
</details>

**B8.** Why may hashing a user id not make it anonymous?

A) A hash is longer than the id and still unique  
B) The Collector stores the key next to the hash  
C) Two users can end up with the same hash  
D) With a small input space, one can try all values  

<details><summary>Answer</summary>

**D.** The page calls hashes reversible in practice when the number of possible inputs is small or predictable. 📖 OpenTelemetry, Handling sensitive data
</details>

**B9.** Why does the .NET guide advise against `TraceId` as a metric attribute?

A) Attributes are limited to eight characters in Prometheus  
B) The attribute would be overwritten by the Collector  
C) Every trace would be a new combination; exemplars do that job  
D) The trace id is not known yet when a metric is recorded  

<details><summary>Answer</summary>

**C.** Cardinality explodes, the limit is reached, and measurements land in the overflow. Exemplars attach the trace to a few measurements. 📖 OpenTelemetry .NET, Metrics best practices
</details>

**B10.** Which unit should a duration metric have in Prometheus?

A) Whatever the client library uses  
B) Seconds  
C) Milliseconds  
D) Microseconds, as whole numbers  

<details><summary>Answer</summary>

**B.** Base units, always: seconds, bytes, meters. The unit is also part of the name, as in `shopflow_order_duration_seconds`. 📖 Prometheus, Metric and label naming
</details>

**B11.** Where does Loki want a field with many values, such as a customer id, that you often search for?

A) In an index label of its own  
B) In the name of the stream  
C) In a separate tenant  
D) In structured metadata  

<details><summary>Answer</summary>

**D.** Each combination of labels is a stream. Many short streams mean a huge index and thousands of tiny chunks. 📖 Grafana Loki, Cardinality
</details>

**B12.** The `batch` processor of the Collector is deprecated. What should most users do instead?

A) Send each span on its own, without batches  
B) Put a second Collector behind the first one  
C) Move batching into a sidecar next to the service  
D) Turn on batching in the queue of the exporter  

<details><summary>Answer</summary>

**D.** Queue and batch work together there, with limits in bytes, control over concurrency, and errors that are passed back. Whoever still needs a processor takes `queue_batch`. 📖 OpenTelemetry blog, Batching migration
</details>
