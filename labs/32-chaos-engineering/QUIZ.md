# Lab 32 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** What makes an experiment out of "let us kill something and see"?

A) A manager who has signed the plan for the game day  
B) A tool that runs inside of the Kubernetes cluster  
C) A failure that has already happened in production  
D) A prediction that can turn out to be wrong  

<details><summary>Answer</summary>

**D.** Without a prediction every result looks like what you expected. GameDay refuses to run without one.
</details>

**A2.** Which of these describes the steady state of a shop?

A) The CPU of the database stays below 70% of its limit  
B) 99% of the orders are accepted, p99 under a second  
C) No service has written an error to its log for a minute  
D) All pods are Ready, and no pod has restarted for an hour  

<details><summary>Answer</summary>

**B.** It is an output that customers feel. Pods, CPU and logs say how it works, not that it works.
</details>

**A3.** Redis answers after two seconds. Why does the circuit breaker stay closed?

A) It counts failures, and a slow answer is none  
B) Redis closes the connection, and the breaker ignores that  
C) It needs 100 calls a second before it starts to count  
D) A breaker works only for calls that are made with HTTP  

<details><summary>Answer</summary>

**A.** A timeout of 50 ms turns "slow" into a failure. Then the breaker has something to count.
</details>

**A4.** In which order do timeout and breaker stand around the call to the cache?

A) Only one of them, because they do the same  
B) The breaker outside, the timeout inside  
C) The timeout outside, the breaker inside  
D) The order is not important for the result  

<details><summary>Answer</summary>

**B.** The breaker has to see the exception that the timeout throws. The other way round it sees nothing but a cancelled call.
</details>

**A5.** The experiment says AllInjected = True and nobody has noticed anything. What do you do first?

A) Run it again in production, where the load is real  
B) Look for proof that the fault has met real traffic  
C) Write down that the shop survives this fault  
D) Make the fault ten times stronger and repeat it  

<details><summary>Answer</summary>

**B.** In the lab, 30% packet loss had met 0 packets. Green means nothing until you have seen the fault work.
</details>

**A6.** Why did the rule "loss from Checkout to Payment" lose no packet?

A) The two services had no open connection while the experiment ran  
B) Chaos Mesh breaks the network only between two different nodes  
C) Checkout sends to the address of the service, the rule knows addresses of pods  
D) TCP repeats lost packets so fast that the counter stays at zero  

<details><summary>Answer</summary>

**C.** The address is translated on the node, after the packet has left the pod. The way back carries the address of the pod, so direction: both works.
</details>

**A7.** Payment has two pods. One has a wrong clock. Three runs give 29%, 100% and 61% accepted orders. Why?

A) Kubernetes takes a pod with a wrong clock out of the service  
B) The clock is repaired by the time server in the middle of a run  
C) Open connections stay with one pod, so luck decides  
D) Chaos Mesh changes the clock only after some random time  

<details><summary>Answer</summary>

**C.** Just after experiment 1, the old pod got 2,571 packets in 8 seconds and the new one 20. Two pods are no promise that both of them work.
</details>

**A8.** The disk of the order database is full. What was the worst result of the first version?

A) 266 customers had paid and had no order  
B) All orders were refused for a few seconds  
C) Payment charged 266 customers twice  
D) The database lost the orders of the last hour  

<details><summary>Answer</summary>

**A.** Errors can be repaired with an excuse. Money for nothing needs a repair of data, and somebody has to notice it first.
</details>

**A9.** Which change makes sure that nobody pays for an order that does not exist?

A) Write the order as pending, and then charge  
B) Charge first, and repeat the insert three times  
C) Put both calls into one database transaction  
D) Check the free space of the disk before each order  

<details><summary>Answer</summary>

**A.** If the first step fails, nothing has happened. If the second one fails, a worker repeats it with the same id.
</details>

**A10.** Payment cannot reach its database. Why does the customer get 202 and not 503?

A) A 503 would open the circuit breaker of the gateway  
B) The charge was successful, only the answer was lost  
C) 202 tells the browser to repeat the request by itself  
D) The shop can take the order now and the money later  

<details><summary>Answer</summary>

**D.** This is a decision of the business, not of a library: how many orders may wait for their money, and for how long?
</details>

**A11.** Checkout sends "valid until 10:00:05" to Payment. Which fault breaks that?

A) A cache that answers two seconds late  
B) A cable that loses 30% of the packets  
C) A clock that is a minute ahead  
D) A pod that is killed without a goodbye  

<details><summary>Answer</summary>

**C.** Send a length of time instead. gRPC does the same with its deadlines.
</details>

**A12.** Why does every experiment have a duration, although GameDay deletes it at the end?

A) GameDay or the laptop may die in the middle of it  
B) The fault needs this time to reach full strength  
C) It makes the results of two runs comparable  
D) Chaos Mesh refuses experiments that have none  

<details><summary>Answer</summary>

**A.** The stop button is the first line of defence, the duration the last one. Somebody has to repair the shop when nobody is left to press.
</details>

**A13.** When does the stop button of the lab end an experiment?

A) When the prediction in the file turns out to be wrong  
B) When under half of the customers of the last three seconds got an order  
C) When p99 is higher than in the five seconds before the chaos  
D) When the first customer gets an answer with an error  

<details><summary>Answer</summary>

**B.** The result is clear by then. More seconds would hurt more customers and teach nothing.
</details>

**A14.** GameDay measures the shop before it breaks anything, and p99 is 1.4 seconds. What does it do?

A) It starts with the smallest of the experiments  
B) It takes 1.4 seconds as the new steady state  
C) It stops, because the shop is not healthy  
D) It continues, and subtracts 1.4 from the result  

<details><summary>Answer</summary>

**C.** Chaos on a sick system is an incident. And the result could not be told from what was there before.
</details>

**A15.** Experiment 5 breaks the shop in the solution too. What is the right reaction?

A) Change the steady state until the experiment holds  
B) Write the risk down, and set an alarm before it  
C) Accept orders in memory until the disk has space again  
D) Delete the experiment, because it can never be green  

<details><summary>Answer</summary>

**B.** Not every risk is worth its repair. But somebody decides it, and an alarm at 80% full comes before the full disk.
</details>

**A16.** What protects kube-system from an experiment with a wrong selector?

A) Pods of the system cannot be killed by anybody  
B) A duration of 60 seconds is too short to hurt it  
C) The experiment has to be in the same namespace  
D) Chaos Mesh may only touch namespaces with its annotation  

<details><summary>Answer</summary>

**D.** enableFilterNamespace, off by default. The blast radius should not depend on nobody making a mistake.
</details>

**A17.** What do you do with an experiment after its finding is repaired?

A) Run it only after the next incident with the same cause  
B) Make a test of the finding, and repeat the experiment  
C) Archive it, because a repaired fault does not come back  
D) Replace it with a test, because tests are more exact  

<details><summary>Answer</summary>

**B.** The test protects the code at every pull request. The experiment also finds what nobody has thought of.
</details>

**A18.** When is chaos engineering not worth it yet?

A) When the error budget of this month is not used up completely  
B) When the system has fewer than a hundred services in production  
C) When the system runs on virtual machines and not on Kubernetes  
D) When known holes are open, and nobody has time for them  

<details><summary>Answer</summary>

**D.** First repair what you know. An experiment that proves a known hole is an expensive way to write a ticket.
</details>

## Part B — From the 📚 links

**B1.** (Principles of Chaos) How many steps do the experiments of "chaos in practice" have, and which is the last?

A) Four; try to disprove the hypothesis  
B) Five; repeat the experiment in production  
C) Four; write a report for the management  
D) Three; repair the weakness that was found  

<details><summary>Answer</summary>

**A.** Steady state, hypothesis, real world events, and then look for a difference between control group and experimental group.
</details>

**B2.** (Principles of Chaos) Where should experiments run, according to the advanced principles?

A) On a copy of production at night  
B) On the laptop of each developer  
C) Preferably on production traffic  
D) Only in an environment for tests  

<details><summary>Answer</summary>

**C.** Systems behave differently depending on environment and traffic. The same page asks to minimize the blast radius.
</details>

**B3.** (Principles of Chaos) Which output should the hypothesis be about?

A) The opinion of the team about how stable the system feels  
B) The number of weaknesses that were found per month  
C) Internal attributes, like memory and the length of queues  
D) The output of the system, like throughput and errors  

<details><summary>Answer</summary>

**D.** The goal is to verify that the system works, and not to validate how it works.
</details>

**B4.** (Chaos Mesh: time faults) Which process does TimeChaos not affect?

A) The process with PID 1 in the container  
B) One that was started with kubectl exec  
C) A child process of the one with PID 1  
D) A process that asks for CLOCK_REALTIME  

<details><summary>Answer</summary>

**B.** So "kubectl exec ... date" shows the right time in a pod whose service has a wrong one. No proof against the experiment.
</details>

**B5.** (Chaos Mesh: I/O faults) What does the page warn about?

A) IOChaos may damage your data  
B) IOChaos needs a restart of the node  
C) IOChaos cannot return "no space left"  
D) IOChaos works only on ARM64 nodes  

<details><summary>Answer</summary>

**A.** Use it with caution in production. The error number 28 means: no space left on device.
</details>

**B6.** (Chaos Mesh: network faults) Two experiments, one with delay and one with loss, match the same packets. What happens?

A) The connection is cut completely  
B) Chaos Mesh refuses the second one  
C) Both are always added together  
D) One of them can take precedence over the other  

<details><summary>Answer</summary>

**D.** To have both, use one experiment with action: netem that contains delay and loss.
</details>

**B7.** (Chaos Mesh: configure namespaces) What is the default of FilterNamespace?

A) On, but only for namespaces that start with kube-  
B) Off: experiments work only in the namespace chaos-mesh  
C) On: only namespaces with an annotation can be a target  
D) Off: every namespace can be a target  

<details><summary>Answer</summary>

**D.** You switch it on with controllerManager.enableFilterNamespace=true and annotate the namespaces that may be broken.
</details>

**B8.** (Chaos Mesh: clean up) Deleting an experiment hangs. What is the risk of forcing it?

A) Chaos Mesh has to be installed again  
B) The target pods are deleted too  
C) Faults may stay on the targets  
D) The history of the experiment is lost  

<details><summary>Answer</summary>

**C.** The finalizer waits until everything is repaired. Forcing removes it without waiting.
</details>

**B9.** (gRPC: Deadlines) How does gRPC avoid trouble with clocks when it passes a deadline on?

A) It adds five seconds to the deadline for each hop  
B) It converts it into a timeout, minus the time already used  
C) It asks a time server before each of the calls  
D) It sends the time zone together with the deadline  

<details><summary>Answer</summary>

**B.** A point in time is only right on the machine that has written it.
</details>

**B10.** (Google SRE book: cascading failures) What is wrong with a server that works on requests whose deadline is over?

A) It spends resources and nobody gets anything from it  
B) It answers with data that is older than allowed  
C) It makes the client believe that the server is healthy  
D) It blocks the deployment of a new version of the server  

<details><summary>Answer</summary>

**A.** The book compares it with late homework: no credit for it. Check the time that is left before each stage.
</details>

**B11.** (AWS: REL12-BP04) What are stop conditions for?

A) To end an experiment when its hypothesis is confirmed  
B) To stop the billing of resources that are not in use  
C) To end an experiment when a guardrail metric reaches its limit  
D) To stop deployments while an experiment is running  

<details><summary>Answer</summary>

**C.** In AWS FIS they are connected to CloudWatch alarms. In the lab it is the class StopButton.
</details>

**B12.** (Azure Well-Architected: testing strategy) What limits how much chaos you can afford?

A) The size of the test environment compared with production  
B) The number of engineers who are on call on that day  
C) The error budget, because the experiments must stay within the SLOs  
D) The budget for cloud resources of the current quarter  

<details><summary>Answer</summary>

**C.** The page calls the error budget the investment that you can make in fault injection. See Lab 21.
</details>
