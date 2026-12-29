# Lab 30 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** What does it mean to separate deploy from release?

A) The new code is tested by one team and installed by another  
B) The new code runs in production before any customer uses it  
C) The new code is built once a day and installed once a week  
D) The new code gets a tag in Git before it gets an image in the registry  

<details><summary>Answer</summary>

**B.** Deploy brings code to the servers, release brings behaviour to customers. A flag or a traffic weight keeps them apart.
</details>

**A2.** A release refuses good cards and answers 200. Which metric finds it?

A) The 99th percentile of the response time of the new pods  
B) The paid part of all payments, compared with the old pods  
C) The part of the requests that end with a status of 500 or more  
D) The number of restarts and failed readiness probes of the new pods  

<details><summary>Answer</summary>

**B.** For HTTP a refused card is a correct answer. Only a metric of the business sees that something is wrong.
</details>

**A3.** Why does the analysis compare the canary with the stable pods, and not with a fixed 92%?

A) Argo Rollouts needs two values, because it calculates the weight from them  
B) On payday or when a bank is down, the fixed number would blame the release  
C) Prometheus can only calculate with numbers that come from the same query  
D) A fixed number would have to be written down in both of the services  

<details><summary>Answer</summary>

**B.** Both groups live through the same minute with the same customers. What differs is the release.
</details>

**A4.** 5% of 20 customers per second go to the canary. The analysis says "Inconclusive". Why is that better than "Successful"?

A) 60 payments a minute are too few to tell a loss of 8% from chance  
B) The new pods are still starting and have not warmed up yet  
C) Prometheus drops series that receive less than one sample per second  
D) The gateway cannot split fewer than 100 requests in the right proportion  

<details><summary>Answer</summary>

**A.** No news is not good news. The release pauses, and a human decides or waits for more traffic.
</details>

**A5.** What does Argo Rollouts do after an inconclusive analysis?

A) It starts the same analysis again after five minutes  
B) It moves on and marks the release with a warning  
C) It pauses the release at its current step  
D) It rolls back, as it does after a failed one  

<details><summary>Answer</summary>

**C.** Failed means abort, successful means continue, inconclusive means that a human has to decide.
</details>

**A6.** The canary was aborted. Which state is the Rollout in, and why?

A) Progressing, because it will try the same version again soon  
B) Degraded, because the spec still asks for the version that failed  
C) Paused, because it waits until somebody presses Promote or Abort  
D) Healthy, because all customers are back on the old version again  

<details><summary>Answer</summary>

**B.** The customers are fine, but what you ordered and what is running differ. Bring the old description back, or deploy a fixed one.
</details>

**A7.** Customer 7 opens the page 40 times while the canary has weight 25. What happens?

A) All answers come from the new release, as 7 is under 25  
B) The first 10 answers come from the new release, then the old one  
C) All answers come from the release that answered first  
D) About 10 answers come from the new release  

<details><summary>Answer</summary>

**D.** The gateway rolls the dice for each request, not for each customer. A flag with a targeting key is stable for a customer.
</details>

**A8.** What makes a customer always get the same answer from a fractional flag?

A) A hash of the flag name and the customer decides  
B) The gateway always sends a customer to the same pod  
C) flagd keeps a list of all the customers that it has seen  
D) The first answer is stored in a cookie of the browser  

<details><summary>Answer</summary>

**A.** Nothing is stored anywhere. The same input gives the same hash, on each pod.
</details>

**A9.** You raise the flag from 10% to 50%. "on" is the first bucket and the sum stays at 100. Who changes sides?

A) All of them, since a new weight gives everybody a new hash  
B) About half of the customers, in both directions  
C) Nobody who has seen the page in the last 24 hours  
D) 40% of the customers, all of them from off to on  

<details><summary>Answer</summary>

**D.** The border moves, the hashes do not. With another order or another sum, customers would move back and forth.
</details>

**A10.** Which value belongs into the code as the default of GetBooleanValueAsync?

A) The value that most of the customers have now  
B) True, so that a missing flag is noticed quickly  
C) The behaviour that you want to have next week  
D) The behaviour that worked yesterday  

<details><summary>Answer</summary>

**D.** The default is what customers get when flagd is down, the flag was deleted or its name was misspelled.
</details>

**A11.** flagd is down. The service uses the in-process resolver. What do running pods answer?

A) The value of the flag that is written in the ConfigMap  
B) An error, until flagd is back and has sent the flags  
C) The same as before, because they have the last rules  
D) The default from the code, from the first second on  

<details><summary>Answer</summary>

**C.** Only a pod that starts now has never heard of the rules. It uses the default, so the pods may disagree.
</details>

**A12.** Why was turning off the flag so much faster than any rollback?

A) A flag is stored in memory and a Deployment is stored on disk  
B) flagd has a higher priority in the scheduler of the cluster  
C) No pod has to start, stop or receive other traffic  
D) The gateway keeps the connections open while a flag is changing  

<details><summary>Answer</summary>

**C.** The new code stays where it is. One value changes, and every pod hears of it.
</details>

**A13.** Someone applies the HTTPRoute from Git in the middle of a canary. The file has no weights. What happens?

A) Half of the customers get the new version, until the release takes its next step  
B) Nothing, because a field that is missing in the file is left alone  
C) Kubernetes refuses the file, as the route belongs to Argo Rollouts  
D) The canary is aborted, and all customers go back to the old version  

<details><summary>Answer</summary>

**A.** Two backends without weights share equally. Write down 100 and 0, and tell Argo CD to ignore the weights.
</details>

**A14.** The release needs a new column in the database. What does a canary require?

A) That old and new code can work with the same schema  
B) That the canary gets a copy of the database for its customers  
C) That the migration runs after the last step of the canary  
D) That the old pods are stopped as soon as the migration starts  

<details><summary>Answer</summary>

**A.** Both versions run side by side, for minutes or hours. So expand first and contract much later (Lab 26).
</details>

**A15.** How do you do a canary with a Kafka consumer?

A) Set the weight of the HTTPRoute to 5 for the topic of the consumer  
B) Give the new pods a few partitions, or let a flag decide for each message  
C) Read each message twice, and keep the result that arrives first  
D) Start the new version in a consumer group of its own next to the old one  

<details><summary>Answer</summary>

**B.** No gateway stands in front of a consumer. A second group would do all of the work twice.
</details>

**A16.** What is flag debt?

A) The costs of a commercial flag service for each evaluation of a flag  
B) Flags that were switched on without the approval of the product owner  
C) Flags and old code that stay although the decision was made long ago  
D) The time that a service needs to ask for the value of all of its flags  

<details><summary>Answer</summary>

**C.** Each forgotten flag doubles the paths through the code, and one day somebody flips it. Give it an owner and an end date.
</details>

**A17.** 200 requests per second, and 5% of them fail in the new version. Weight 5. How many errors do the customers see per second?

A) 10  
B) 0.05  
C) 5  
D) 0.5  

<details><summary>Answer</summary>

**D.** 200 x 5% x 5% = 0.5. With a rolling update it would be 10 per second as soon as all pods are new.
</details>

**A18.** When is a canary not worth it?

A) A search page with a new ranking of the results  
B) A public API that is released each day  
C) An internal tool with 30 users a day  
D) A checkout with 200 customers per second  

<details><summary>Answer</summary>

**C.** With 30 users there is nothing to measure. A blue/green switch with a smoke test, or a plain rolling update, is enough.
</details>

## Part B — From the 📚 links

**B1.** According to Argo Rollouts, which strategy also works with queue workers?

A) Canary with a traffic manager  
B) Basic canary  
C) Blue/green  
D) None of them  

<details><summary>Answer</summary>

**C.** Concepts: Argo Rollouts does not control traffic for connections that it does not understand, such as queues.
</details>

**B2.** Which way does the Argo Rollouts documentation recommend for a team that starts?

A) Start with a canary without a traffic manager, then add an ingress  
B) Start with rolling updates that are promoted by hand after each pod  
C) Start with experiments, and use their results to choose the strategy  
D) Start with blue/green, then move to canaries as the metrics get better  

<details><summary>Answer</summary>

**D.** Blue/green is simpler and gives its full value without a traffic manager and without good metrics.
</details>

**B3.** How long should a release with Argo Rollouts take, according to its best practices?

A) 15 to 20 minutes, and one or two hours at most  
B) One working day, so that all time zones have seen it  
C) One to two weeks, as with a good A/B test  
D) About one minute for each pod of the service  

<details><summary>Answer</summary>

**A.** Long parallel versions raise questions without a good answer: what is stable when a third version arrives?
</details>

**B4.** A metric has neither a success nor a failure condition. How does its analysis end?

A) Error  
B) Inconclusive  
C) Successful  
D) Failed  

<details><summary>Answer</summary>

**B.** The documentation names it as the example of an inconclusive run: it collects values and leaves the judgement to a human.
</details>

**B5.** What does a failureLimit of 0, the default, mean?

A) The first failed measurement fails the analysis  
B) The controller calculates the limit from count and interval  
C) The analysis runs until somebody stops it by hand  
D) Failures are not counted, and the analysis always ends well  

<details><summary>Answer</summary>

**A.** No failures are tolerated. To switch the limit off, set it to -1.
</details>

**B6.** With traffic routing, what happens to the stable pods during the canary by default?

A) They all stay, so an abort can send the traffic back at once  
B) Half of them stay until the last analysis has been successful  
C) They are removed in step with the growing weight of the canary  
D) They stay for 30 seconds after each step and are then removed  

<details><summary>Answer</summary>

**A.** The price is up to twice as many pods. dynamicStableScale saves pods and makes the abort slower.
</details>

**B7.** Does Argo Rollouts write to Git when it aborts a release?

A) Yes, it reverts the last commit in the repository  
B) No, it opens a pull request with the old version  
C) Yes, but only when Argo CD manages the application  
D) No, it knows nothing about Git  

<details><summary>Answer</summary>

**D.** The FAQ: the cluster goes back to the stable version, and the application is Degraded until Git asks for something else.
</details>

**B8.** What does "dry run" do for a metric in an analysis?

A) It is checked for mistakes in the query, but not measured  
B) It is measured, but its result does not affect the release  
C) It is measured once, before the first customer is sent over  
D) It is measured against the numbers of the last release  

<details><summary>Answer</summary>

**B.** Useful for a new metric: watch for a few releases whether it can be trusted before it may stop one.
</details>

**B9.** What is a provider in OpenFeature?

A) The translation between the SDK and the flag system that you use  
B) The person who may change a flag in the production environment  
C) The part of the service that sends the evaluation context to a log  
D) The company that hosts the flags and sends an invoice for them  

<details><summary>Answer</summary>

**A.** Your code only knows the API of OpenFeature. Another flag system means another provider, not other code.
</details>

**B10.** What does flagd use as the bucketing value when a fractional rule names none?

A) A random number that is drawn again for each evaluation  
B) The IP address of the service that asks for the flag  
C) The flag key together with the targeting key  
D) The time of the first evaluation, rounded to the hour  

<details><summary>Answer</summary>

**C.** With the flag key in it, a customer who is in the 10% of one flag is not automatically in the 10% of all others.
</details>

**B11.** Which convention does the article on Feature Toggles recommend?

A) A name that starts with the date of the next release  
B) On is the existing behaviour, off is the new one  
C) A separate toggle for each of the environments  
D) Off is the existing behaviour, on is the new one  

<details><summary>Answer</summary>

**D.** It keeps testing manageable: production as it is, the same plus the toggles you will flip, and the fall-back with them off.
</details>

**B12.** Which kind of toggle may live for years, according to the same article?

A) A release toggle, such as a page that is not finished yet  
B) A permissioning toggle, such as features for paying customers  
C) An experiment toggle, such as two texts on one button  
D) None, because every toggle has to be removed within two weeks  

<details><summary>Answer</summary>

**B.** Release toggles should not stay much longer than a week or two. A few kill switches may also stay for good.
</details>
