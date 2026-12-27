# Lab 21 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The SLO is 99.9% over 30 days. How long may a total outage last until the budget is gone?

A) 3 days  
B) 7 hours  
C) 4 minutes  
D) 43 minutes  

<details><summary>Answer</summary>

**D.** 30 days are 43,200 minutes, and 0.1% of them is 43.2. Every further nine leaves a tenth of that. 📖 README, Vì sao
</details>

**A2.** What is a burn rate of 5?

A) Five percent of all requests fail at this moment  
B) Five alerts have fired within the same hour  
C) The budget is gone after 6 days instead of 30  
D) The budget of five services is spent together  

<details><summary>Answer</summary>

**C.** Burn rate is the error ratio divided by the error budget. 1 lasts exactly the 30 days, 5 lasts a fifth of that. 📖 README, bước 4
</details>

**A3.** Where does the limit of 14.4 for the one-hour window come from?

A) It spends 2% of a 30-day budget in one hour  
B) It is 1% of the seconds of a day, divided by 60  
C) It is the 95th percentile of the errors of last month  
D) It is the smallest value that Prometheus can compare safely  

<details><summary>Answer</summary>

**A.** 0.02 × 720 hours / 1 hour = 14.4. Another period or another share of the budget gives another number. 📖 README, bước 4
</details>

**A4.** `IsGood(429, 10 ms)` is false in this lab. Why?

A) We were too small; the customer did nothing wrong  
B) Every status from 400 on is a broken promise  
C) An answer that fast cannot be a real one  
D) Prometheus stores 429 together with the 5xx codes  

<details><summary>Answer</summary>

**A.** A 400 is a good answer to a bad question. A 429 turns away a customer who asked correctly. 📖 README, bước 1
</details>

**A5.** Why must the series with `result="bad"` exist with a zero before the first error?

A) The SDK refuses to add a tag value after startup  
B) Prometheus sees growth only between two values  
C) A dashboard cannot draw a line that starts in the middle  
D) Alertmanager drops alerts of series it has never seen  

<details><summary>Answer</summary>

**B.** A series that is born with 50 has not grown by 50. The first errors after a start would be invisible, and the ratio would have no value at all. 📖 README, bước 2
</details>

**A6.** The code called `Add(0)` at startup, yet no zero reached Prometheus. What was wrong?

A) `Add` ignores a zero to save bandwidth  
B) Prometheus drops samples with the value zero  
C) Nobody was listening to the meter yet  
D) The zeros were sent with a wrong time stamp  

<details><summary>Answer</summary>

**C.** A counter without a listener forgets at once. `MeterProvider` has to exist first. The test reads the metric the way it is exported, that is why it noticed. 📖 README, bước 2
</details>

**A7.** The SLI for "confirmed within 2 minutes" is measured when the confirmation arrives. What does it miss?

A) Orders that were refused instead of confirmed  
B) Orders that came in during a deployment  
C) Orders that are stuck and never get one  
D) Orders that were confirmed after 119 seconds  

<details><summary>Answer</summary>

**C.** What never ends is never measured. The judge therefore decides at the deadline at the latest, answer or not. 📖 README, bước 3; Break 2
</details>

**A8.** Several instances of Ordering run the judge. Why does each order still count once?

A) Deciding and marking happen in one SQL statement  
B) The instances take turns with the help of a timer  
C) Only the instance that placed an order may judge it  
D) Prometheus removes the duplicates of all instances  

<details><summary>Answer</summary>

**A.** `update … where not judged … for update skip locked returning …`: a row that is taken is skipped by the others, and after that it is marked. 📖 README, bước 3
</details>

**A9.** What does the SHORT window add to an alert on the long window?

A) It lets the alert fire before the long window is full  
B) It makes the query cheaper for Prometheus  
C) It catches errors that are too small for the long window  
D) It ends the alert soon after the errors end  

<details><summary>Answer</summary>

**D.** Without it, the one-minute outage of the lab kept the alert on for 58.5 minutes instead of 4. 📖 README, số đo; Break 1
</details>

**A10.** In the backtest, which rules noticed that orders were stuck for 40 minutes?

A) The old rules, because the CPU of Payment fell  
B) None, because every HTTP answer was a 202  
C) Only the SLO rules, on the confirmation promise  
D) All of them, because the errors reached 100%  

<details><summary>Answer</summary>

**C.** Every checkout was answered well. Only the promise about what happens after the answer was broken. 📖 README, số đo
</details>

**A11.** The old rule "more than 1% errors, for: 5m" never saw the total outage of one minute. Why?

A) Prometheus had no value for this one minute  
B) The condition was not true for five whole minutes  
C) The outage was hidden by an alert about CPU  
D) One minute of errors stays below one percent  

<details><summary>Answer</summary>

**B.** `for` starts from zero as soon as the condition is false once. It does not know how bad things are, so 100% waits as long as 1.1%. 📖 README, số đo
</details>

**A12.** The slow burn of 0.5% made a ticket after almost 10 hours, not a call. Is that good?

A) No: the ticket came only because the page was lost  
B) No: every broken checkout deserves a call at once  
C) Yes: errors below one percent never need any work  
D) Yes: at this speed there are days left to repair it  

<details><summary>Answer</summary>

**D.** Burn rate 5 empties the budget in 6 days. It must be repaired, by somebody who has slept. 📖 README, số đo
</details>

**A13.** Why does an alert here also need at least 10 BAD events?

A) At night, one failure of 20 looks like a disaster  
B) Below ten events the Alertmanager cannot build groups  
C) Prometheus cannot compute a ratio of fewer events  
D) Ten is the number of instances of the service  

<details><summary>Answer</summary>

**A.** One of 20 is 5% and a burn rate of 50. The limit is on bad events, because a limit on all traffic would be blind when the customers stay away. 📖 README, bước 6; Break 1
</details>

**A14.** A service dies and sends no metrics. What does `ratio > 0.0144` do?

A) It fires after `for`, because the last value is kept  
B) It fails with an error that is shown on the alert page  
C) It fires at once, because the ratio becomes infinite  
D) Nothing: no value is not greater than anything  

<details><summary>Answer</summary>

**D.** That is why every SLO has a `NoData` alert with `absent_over_time`. Silence is not health. 📖 README, bước 7
</details>

**A15.** Two of our alert rules had the same name and the same labels. What happened when both fired?

A) Alertmanager merged them and doubled the value  
B) Prometheus refused the second one as a duplicate  
C) The rule file was not loaded when Prometheus started  
D) The phone rang twice for the same incident  

<details><summary>Answer</summary>

**B.** The labels are the identity of an alert. With the label `window` they are two, and Alertmanager still makes one message of them. `promtool check rules` had found nothing wrong. 📖 README, bước 5
</details>

**A16.** Alerts were grouped by `slo` only. A new alert joined a group that had spoken already. When did the phone ring?

A) After `group_interval`, up to 5 minutes later  
B) After `repeat_interval`, 4 hours later  
C) At once, because its severity was `page`  
D) After `group_wait`, 10 seconds later  

<details><summary>Answer</summary>

**A.** `group_wait` is only for the first message of a group. The name of the alert is now part of the group, so a different problem gets a message of its own. 📖 README, bước 8
</details>

**A17.** What is the alert `Watchdog`, which always fires, good for?

A) It keeps Prometheus from going to sleep at night  
B) It tests whether the runbooks can be opened  
C) It fills the error budget while there is no traffic  
D) Someone outside notices when it stops coming  

<details><summary>Answer</summary>

**D.** A dead Prometheus sends no alerts, which looks just like a quiet night. The service that waits for the heartbeat must live outside of our own systems. 📖 README, bước 8
</details>

**A18.** What is a backtest of alert rules?

A) Loading the old rules again after a bad release  
B) Asking the team after an incident what they saw  
C) Running the rules over the metrics of the past  
D) Breaking a service on purpose to see who calls  

<details><summary>Answer</summary>

**C.** It answers "would this have been any good last month?" before anybody is woken up. Recording rules have no past, so their expressions are put in. 📖 README, số đo
</details>

## Part B — From the 📚 links

**B1.** According to the SRE workbook, what does "precision" of an alerting strategy mean?

A) The time an alert goes on after the event has ended  
B) The part of the detected events that mattered  
C) The time between the start of an event and the alert  
D) The part of the significant events that was detected  

<details><summary>Answer</summary>

**B.** The second is recall, then detection time and reset time. The four together describe an alerting strategy. 📖 Alerting on SLOs
</details>

**B2.** Why does the workbook advise against `for` in SLO alerts?

A) It is not supported together with recording rules  
B) It uses too much memory for long windows  
C) It does not get shorter when things get worse  
D) It makes the alert fire for each instance alone  

<details><summary>Answer</summary>

**C.** A 100% outage waits as long as a 0.2% one. And a single good moment resets the clock, so spikes may never alert. 📖 Alerting on SLOs, 3
</details>

**B3.** Which ratio of short to long window is the guideline in the workbook?

A) 1/12  
B) 1/2  
C) 1/60  
D) 1/5  

<details><summary>Answer</summary>

**A.** 5 minutes for 1 hour, 30 minutes for 6 hours. It shows that the budget is still being spent when the alert fires. 📖 Alerting on SLOs, 6
</details>

**B4.** A service gets 10 requests per hour. What does one failure do to a 99.9% SLO, says the workbook?

A) It is hidden, because the ratio is computed per day  
B) It counts double, because the traffic is so low  
C) It opens a ticket, because the window is not full  
D) It is a burn rate of 1,000 and would page at once  

<details><summary>Answer</summary>

**D.** It has used 13.9% of the 30-day budget. The workbook offers artificial traffic, combining services, changing the product, or a lower SLO. 📖 Alerting on SLOs, Low-traffic services
</details>

**B5.** For an availability target of 90%, the rule "2% of the budget in one hour" can never fire. Why?

A) Such a service gets too few requests to measure  
B) The short window is longer than the long one  
C) A total outage spends only 1.4% in one hour  
D) The workbook allows no pages below 99%  

<details><summary>Answer</summary>

**C.** The burn rate cannot exceed 10 when 10% may fail, but the limit is 14.4. Our test `Every_alert_can_fire_at_all` looks for this. 📖 Alerting on SLOs, Extreme availability goals
</details>

**B6.** In the example error budget policy, what happens when the budget of four weeks is spent?

A) The team on call is replaced by another one  
B) All services of the company stop their releases  
C) The SLO is lowered until the service meets it  
D) Releases stop, except urgent and security fixes  

<details><summary>Answer</summary>

**D.** The policy says that this is not a punishment. It gives the team permission to work on reliability only. 📖 Example Error Budget Policy
</details>

**B7.** Why does the workbook prefer a rolling window of whole weeks?

A) It hides an outage on the last day of a month  
B) It always contains the same number of weekends  
C) It needs less storage than a calendar month  
D) It starts again on the first day of each month  

<details><summary>Answer</summary>

**B.** 30 days may contain four or five weekends, and traffic is different then. Customers also do not forget an outage when a new month begins. 📖 Implementing SLOs
</details>

**B8.** Google's Chubby was so reliable that it became a problem. What did SRE do?

A) They took it down on purpose now and then  
B) They made it slower at the times of high load  
C) They limited how many teams could use it  
D) They raised its SLO to match what it reached  

<details><summary>Answer</summary>

**A.** Other services relied on it never failing. A planned outage, when the budget is left, shows such dependencies early. 📖 SRE book, Service Level Objectives
</details>

**B9.** Which are the four golden signals?

A) Latency, traffic, errors, saturation  
B) Logs, metrics, traces, profiles  
C) CPU, memory, disk, network  
D) Rate, errors, duration, utilization  

<details><summary>Answer</summary>

**A.** RED (rate, errors, duration) is about the same for services, without saturation. USE looks at resources. 📖 SRE book, Monitoring; Grafana, The RED method
</details>

**B10.** What does "saturation" mean in the USE method?

A) The average time a resource was busy  
B) The number of errors of a device  
C) Extra work that waits, often in a queue  
D) The highest load a resource can take  

<details><summary>Answer</summary>

**C.** Utilization is the busy time. Short bursts can saturate a CPU although its five-minute average is below 80%. 📖 The USE method
</details>

**B11.** On which latency does Prometheus advise to page?

A) On the database first, since it is most often the cause  
B) At one point only, as high up in the stack as possible  
C) On every service, each with a limit of its own  
D) On the average over all the services of a request  

<details><summary>Answer</summary>

**B.** If a lower component is slow but the user does not feel it, nobody needs to get up. 📖 Prometheus, Alerting practices
</details>

**B12.** What does inhibition do in Alertmanager?

A) It mutes alerts by hand for a certain time  
B) It mutes alerts while a certain other one is firing  
C) It sends each alert to all instances of a cluster  
D) It puts alerts of a similar kind into one message  

<details><summary>Answer</summary>

**B.** The second is grouping, the third a silence. In the lab, a page mutes the ticket about the same promise. 📖 Alertmanager
</details>
