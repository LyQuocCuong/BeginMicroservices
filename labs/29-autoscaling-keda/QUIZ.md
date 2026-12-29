# Lab 29 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** 400,000 orders are waiting and the CPU of the consumer is at 18%. Why?

A) The consumer has too few threads to use the processor of the node  
B) The consumer spends most of its time waiting for the carrier  
C) Kafka sends the messages in batches that are far too small  
D) The CPU limit of the pod keeps it away from the processor  

<details><summary>Answer</summary>

**B.** Waiting costs no CPU. An autoscaler that looks at the CPU sees a relaxed service while the queue grows.
</details>

**A2.** What does KEDA do when it scales from 1 pod to 12?

A) It gives the lag to an HPA that it has created, and the HPA decides  
B) It starts one Kubernetes Job for each partition with waiting orders  
C) It changes the replicas of the Deployment itself every 5 seconds  
D) It asks the consumer group how many members it would like to have  

<details><summary>Answer</summary>

**A.** KEDA itself only switches between 0 and 1. From 1 on it is an ordinary HPA with an external metric.
</details>

**A3.** `lagThreshold` is 10,000 and 85,000 orders are waiting. How many pods does the HPA want (12 partitions, max 12)?

A) 8  
B) 10  
C) 9  
D) 12  

<details><summary>Answer</summary>

**C.** 85,000 / 10,000 = 8.5, rounded up. The threshold is the lag that one pod may have on average.
</details>

**A4.** One pod ships about 160 orders per second. What does `lagThreshold: "10000"` then say in words?

A) A pod is removed after it has shipped 10,000 orders  
B) The first pod starts when 10,000 orders are waiting  
C) No pod may ever read more than 10,000 orders in a minute  
D) No pod should have much more than a minute of work waiting  

<details><summary>Answer</summary>

**D.** 10,000 / 160 is about 60 seconds. Measure the speed of one pod first, then choose the number.
</details>

**A5.** Why is `maxReplicaCount` 12 and not 50?

A) The HPA cannot create more than 12 pods for one Deployment  
B) KEDA charges the CPU request of every pod above that number  
C) Kafka allows no more than 12 connections from one consumer group  
D) The topic has 12 partitions, and each has one reader in a group  

<details><summary>Answer</summary>

**D.** A 13th consumer would sit there without a partition. And with 60 partitions the next limit is the database: 50 pods took as long as 12.
</details>

**A6.** 50 pods with a pool of 4 each, one PostgreSQL with `max_connections=100`. What is the first thing that breaks?

A) Npgsql shares the 100 connections between all the pods  
B) PostgreSQL slows down all queries until 200 fit in  
C) Kafka stops giving partitions to pods without a database  
D) New connections are refused, also those of other services  

<details><summary>Answer</summary>

**D.** Pods times pool size is one number, although it stands in different files. In the measurement another service got 1 of the 4 connections it asked for.
</details>

**A7.** Why does Shipping log in with an account that is not a superuser, in this lab in particular?

A) PostgreSQL counts connections only for ordinary accounts  
B) A superuser can only have one connection at the same time  
C) Superusers get their connections later than all other accounts  
D) The last 3 connections stay free for whoever has to look into it  

<details><summary>Answer</summary>

**D.** In the first version Shipping was a superuser and took even the reserved ones. Not even `psql` could get in any more.
</details>

**A8.** A pod is stopped by the autoscaler without calling `Close()` on its consumer. What happens to its partitions?

A) They stay with the group and come back when a new pod starts  
B) Nobody reads them until its session has run out, 45 seconds by default  
C) They go to the next pod right away, as the TCP connection is closed  
D) They are lost, and the orders in them have to be sent again  

<details><summary>Answer</summary>

**B.** Kafka cannot tell a slow consumer from a dead one. `Close()` says goodbye, and the partitions move at once.
</details>

**A9.** The consumer commits automatically. When does an order count as done?

A) When the pod is stopped and leaves the consumer group  
B) When the pod asks Kafka for the next batch of orders  
C) When it has been read, no matter if the label is saved  
D) When the database has confirmed the label of the order  

<details><summary>Answer</summary>

**C.** The client commits in the background every 5 seconds. If the pod dies in between, the order is gone. So commit by hand, after saving.
</details>

**A10.** In a wave the pods of Catalog become "not ready", because they answer the probe too slowly. What does the HPA do?

A) It asks KEDA for the number of requests that are waiting  
B) It counts them as 100% busy and starts more pods at once  
C) It leaves out their CPU, and does not scale up when it has to  
D) It starts one new pod for each pod that is not ready  

<details><summary>Answer</summary>

**C.** "did not receive metrics for targeted pods (pods might be unready)". A patient probe and early rejection keep the pods visible.
</details>

**A11.** Why must the Deployment not contain `replicas`?

A) Every `kubectl apply` would put the number of pods back to it  
B) KEDA refuses a Deployment in which this field exists  
C) The field is only allowed for a Deployment without limits  
D) The HPA multiplies its own result with that number  

<details><summary>Answer</summary>

**A.** In the middle of a peak a harmless release would send 11 of 12 pods home. The number has one owner: the autoscaler.
</details>

**A12.** `kubectl get hpa` shows `cpu: <unknown>/70%` for Catalog. What is missing?

A) A CPU request on the container  
B) A readiness probe on the pod  
C) A CPU limit on the container  
D) A ScaledObject for the service  

<details><summary>Answer</summary>

**A.** Utilization is a percentage of the request. Without one, the HPA has nothing to compare with and does nothing.
</details>

**A13.** Why does an autoscaler not save you from a peak of 10 seconds?

A) It is switched off as long as the error rate is too high  
B) It may add only a single pod in each period of 15 seconds  
C) Measuring, deciding and starting pods takes longer than the peak  
D) It only reacts to load that has been there for 5 minutes  

<details><summary>Answer</summary>

**C.** 73% of the searches failed in the lab, and 0% with 8 pods that were already there. A short peak is carried by what is running, by a queue, or by saying no.
</details>

**A14.** What did scaling to zero cost in the `first` measurement?

A) The first order has to wait until a pod is running  
B) The first order is lost, because no consumer was in the group  
C) Kafka deletes the group, so all orders are read once again  
D) KEDA needs a second trigger to wake the Deployment up  

<details><summary>Answer</summary>

**A.** Fine for labels at night, not fine for a customer who waits in front of a screen.
</details>

**A15.** In the first version of the lab KEDA saw nothing, although Kafka was running well. Why?

A) The port of Kafka was only open for pods of the consumer  
B) Kafka sent it to `kafka`, a name that only exists in `shop`  
C) KEDA may only read topics that it has created by itself  
D) The consumer group did not exist, so the lag was unknown  

<details><summary>Answer</summary>

**B.** A client asks the bootstrap server and then uses the *advertised* address. From another namespace that has to be `kafka.shop`.
</details>

**A16.** KEDA cannot reach Kafka, and there are no pods. What does `fallback` change?

A) It keeps the number at zero and writes an event  
B) It replaces the trigger by the CPU of the Deployment  
C) It reads the lag from the last commit in the database  
D) After some failed attempts it starts a fixed number of pods  

<details><summary>Answer</summary>

**D.** Without it, "I do not know" is treated like "nothing to do". 400,000 orders were waiting, and no pod came.
</details>

**A17.** Why does the solution choose `behavior: currentReplicasIfHigher` for the fallback?

A) Otherwise the fallback would only work for triggers with a CPU metric  
B) Otherwise 12 working pods would be reduced to 3 when KEDA goes blind  
C) Otherwise the HPA would stop, and the pods would stay forever  
D) Otherwise KEDA would start 3 more pods after each failed attempt  

<details><summary>Answer</summary>

**B.** The default is static: exactly the number you wrote. That would take pods away in the middle of the work.
</details>

**A18.** What do the 60 seconds of `stabilizationWindowSeconds` for scaling down prevent?

A) That pods leave and come back because the lag jumps up and down  
B) That two pods get the same partition while one is stopping  
C) That the last pod leaves while there are orders in the topic  
D) That a pod is stopped before it has been running for a minute  

<details><summary>Answer</summary>

**A.** The HPA takes the highest number it wanted in the last 60 seconds. Every pod that goes and comes back is another rebalance.
</details>

## Part B — From the 📚 links

**B1.** An HPA has the targets CPU and lag. CPU asks for 3 pods, lag for 9. How many come? *(Kubernetes: HPA)*

A) 6  
B) 3  
C) 12  
D) 9  

<details><summary>Answer</summary>

**D.** Each metric is calculated alone, and the largest result is chosen.
</details>

**B2.** 4 pods use 90% CPU on average, the target is 60%. How many pods does the HPA want? *(Kubernetes: HPA)*

A) 5  
B) 6  
C) 8  
D) 7  

<details><summary>Answer</summary>

**B.** ceil(4 × 90 / 60) = 6. The formula is current replicas times current value divided by the target.
</details>

**B3.** The metric is 6% above the target. What does the HPA do by default? *(Kubernetes: HPA)*

A) Nothing, as this is within the tolerance  
B) It waits for 5 minutes and then adds one pod  
C) It adds one pod and looks again after 15 seconds  
D) It adds 6% more pods, rounded up to a whole one  

<details><summary>Answer</summary>

**A.** The default tolerance is 10%. It keeps the number of pods from trembling.
</details>

**B4.** How fast may an HPA without a `behavior` scale up? *(Kubernetes: HPA)*

A) By 4 pods or by 100% every 15 seconds, whichever is more  
B) By 1 pod every 15 seconds, for as long as it is necessary  
C) To the maximum at once, there is no limit without a policy  
D) By 10% of the running pods every minute, but at least by 1  

<details><summary>Answer</summary>

**A.** And there is no stabilization window for scaling up. Down it is 300 seconds.
</details>

**B5.** Kubernetes 1.37 lets an ordinary HPA scale to zero by default. For which metrics? *(Kubernetes: HPA)*

A) CPU and memory  
B) Only metrics of KEDA  
C) All metrics of the API  
D) Object and external metrics  

<details><summary>Answer</summary>

**D.** CPU can only be measured on pods that run. With zero pods there would be nothing that wakes the service up.
</details>

**B6.** What does `pollingInterval` control when `minReplicaCount` is 0? *(KEDA: ScaledObject)*

A) How long KEDA waits between the start of two new pods  
B) How often the HPA asks for the metric between 1 and N pods  
C) How often KEDA looks at the trigger while there are no pods  
D) How long a pod has to be quiet before it is taken away  

<details><summary>Answer</summary>

**C.** From 1 to N the HPA asks in its own rhythm, 15 seconds by default.
</details>

**B7.** To what does `cooldownPeriod` apply? *(KEDA: ScaledObject)*

A) To the time after a pod has crashed  
B) Only to the step down to zero  
C) To the pause between two triggers  
D) To every step down, one after another  

<details><summary>Answer</summary>

**B.** Between N and 1 the HPA decides, with its stabilization window.
</details>

**B8.** `threshold` is 10, `activationThreshold` is 50, and 40 messages are waiting. How many pods are there? *(KEDA: Scaling Deployments)*

A) 1  
B) 4  
C) 0  
D) 5  

<details><summary>Answer</summary>

**C.** The activation value has priority: 40 is not above 50, so the scaler is not active, even if the HPA would like to have 4.
</details>

**B9.** You have an HPA for a Deployment and add a ScaledObject for the same one. What happens? *(KEDA: Admission webhooks)*

A) Both work, and the larger number of the two is used  
B) The admission webhook of KEDA refuses the ScaledObject  
C) The older of the two is deleted by the control plane  
D) KEDA takes the HPA over and adds its own triggers to it  

<details><summary>Answer</summary>

**B.** A workload must not be scaled by two sources. Put all triggers into one ScaledObject.
</details>

**B10.** `desiredReplicas: 10` in a cron trigger, next to a CPU trigger that wants 14. What do you get in that time window? *(KEDA: Cron)*

A) 14, because the cron trigger acts as a minimum  
B) 10, because the schedule has priority over the CPU  
C) 24, because the results of the triggers are added  
D) 12, because the HPA takes the average of the two  

<details><summary>Answer</summary>

**A.** The largest wish wins. That makes cron good for peaks that you know in advance.
</details>

**B11.** When does KEDA recommend a ScaledJob instead of a ScaledObject? *(KEDA: Scaling Jobs)*

A) When more than 100 pods are needed at the same time  
B) When one message means a very long piece of work  
C) When the queue is empty for most of the day  
D) When messages have to be handled in their order  

<details><summary>Answer</summary>

**B.** A Job takes one message, finishes it, and ends. No scale-down can interrupt it.
</details>

**B12.** In transaction pooling, when does PgBouncer give a server connection back to the pool? *(PgBouncer: Features)*

A) When the query has returned  
B) When it was idle for a minute  
C) When the transaction is over  
D) When the client disconnects  

<details><summary>Answer</summary>

**C.** That way many clients share few connections. The price: some session features, such as session-level advisory locks, no longer work.
</details>
