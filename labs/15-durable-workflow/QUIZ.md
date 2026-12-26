# Lab 15 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** An instalment order waits three days for approval. The service is deployed twice in that time. Where does the state of the waiting order live?

A) In the sticky cache of the worker, which is handed over at each deploy  
B) In a blocked thread that Temporal moves to the next worker that starts  
C) In a memory snapshot of the workflow object that the worker saves on exit  
D) In the event history and one timer, both stored by the Temporal server  

<details><summary>Answer</summary>

**D.** The worker rebuilds the object by replaying the history; nobody saves a snapshot and no thread waits. 📖 README, Vì sao
</details>

**A2.** The worker dies after Payment took the money but before the result of ChargeAsync was stored. What happens in this lab?

A) The activity is skipped, because the history already contains its schedule event  
B) The activity runs again, and the same idempotency key prevents a second charge  
C) The workflow fails, and the undo stack refunds the money that was taken  
D) The activity runs again and charges twice, until the reconciliation job runs  

<details><summary>Answer</summary>

**B.** Activities run at least once. Only the key makes the second attempt harmless. 📖 README, bước 1
</details>

**A3.** Which idempotency key is right for the down payment?

A) Guid.NewGuid() inside the activity  
B) $"{orderId}/down-payment"  
C) The attempt number of the activity  
D) The time at which the activity started  

<details><summary>Answer</summary>

**B.** The key must be the same in every attempt and different for every business action. 📖 README, bước 1
</details>

**A4.** The card is declined. Why does ChargeAsync throw an ApplicationFailureException with nonRetryable: true?

A) The default retry policy gives up after three attempts anyway  
B) The answer is final, so asking again only delays the undo  
C) A retry would charge the card although the bank declined it  
D) Without that flag the workflow would be marked as terminated  

<details><summary>Answer</summary>

**B.** Retries are for "no answer". A "no" is an answer; by default Temporal would ask for ever. 📖 README, bước 1
</details>

**A5.** Why is the undo pushed on the stack BEFORE the step runs?
_undo.Push(() => UndoAsync(a => a.RefundAsync(order.OrderId)));
await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.ChargeAsync(...), Quick);

A) A step that looks failed may still have had its effect  
B) The stack has to be complete before the first replay starts  
C) A lambda may not be created after an await in a workflow  
D) Activities can only be scheduled in the order of the stack  

<details><summary>Answer</summary>

**A.** A lost reply or a cancellation leaves the effect behind; that is also why every undo must accept "nothing happened". 📖 README, bước 3
</details>

**A6.** An operator presses Cancel in the web UI while the carrier is being asked. What would go wrong if UndoAsync used the default options?

A) The undo activities would be cancelled as well, and money and stock would stay taken  
B) The undo activities would run twice, once for the cancel and once for the failure  
C) The undo activities would run in the wrong order, with the stock released first  
D) The undo activities would start only after the carrier's timeout of 60 seconds  

<details><summary>Answer</summary>

**A.** Workflow.CancellationToken is the default token and it is already cancelled; CancellationToken.None keeps the clean-up alive. 📖 README, bước 3
</details>

**A7.** Why is the approver's answer an update and the customer's cancellation a signal?

A) The approver needs to hear "too late"; the cancellation only has to be delivered  
B) Updates are kept in the history, while signals are lost when no worker is running  
C) Updates are faster, because they do not need a worker to be running  
D) A signal can carry only one string, and a decision consists of two values  

<details><summary>Answer</summary>

**A.** An update returns a result or an error and needs a worker; a signal is stored by the server and answered by nobody. 📖 README, bước 4
</details>

**A8.** All workers are stopped. A customer sends the cancel signal. What happens?

A) The server cancels the order itself and starts the undo activities  
B) The server stores it, and the workflow sees it when a worker is back  
C) The call fails, and the customer has to try again when a worker is back  
D) The call waits until a worker is back and then returns the new status  

<details><summary>Answer</summary>

**B.** Signals do not need a worker; the test "Nobody_is_at_home_and_the_order_still_waits" shows it. 📖 README, bước 4
</details>

**A9.** BookShipmentAsync may run for 60 s and has a heartbeat timeout of 5 s. What does the heartbeat timeout change when the worker is killed?

A) The carrier receives the request once instead of at least once  
B) Temporal restarts the killed worker process after 5 s  
C) Temporal notices after about 5 s instead of after the 60 s  
D) The next attempt continues at the line where the last one stopped  

<details><summary>Answer</summary>

**C.** The server cannot see a crash; it only sees that heartbeats, or the result, do not come. 📖 README, bước 2 and Break 3
</details>

**A10.** This code ran for weeks without an error. When does it break?
if (DateTimeOffset.UtcNow < opening) await Workflow.DelayAsync(opening - DateTimeOffset.UtcNow);

A) When the delay is longer than the StartToCloseTimeout of the next activity  
B) When two orders wait for the same opening time on the same worker  
C) When an order is replayed after opening time, for example after a deploy  
D) When the clock of the worker and the clock of the server differ by a second  

<details><summary>Answer</summary>

**C.** In the replay the condition is false, no timer is requested, and the history has one. The cache hides it until then. 📖 README, Break 2
</details>

**A11.** Release 2 adds a fraud check without Patched(). Some orders already wait for the bank. What do you see?

A) The orders are closed as Failed and their undo activities are started  
B) The orders start again from the first step and reserve the stock twice  
C) Their workflow tasks fail again and again, while the orders stay Running  
D) The orders skip the new step, because the old history has priority  

<details><summary>Answer</summary>

**C.** Measured in the lab: NonDeterministicError, status Running, nothing charged. The next good release continues them. 📖 README, Break 1
</details>

**A12.** An order still waits for APPROVAL when release 2 with Workflow.Patched("fraud-check") is deployed. Does it get the fraud check?

A) Yes, because its history has not reached the place of the patch yet  
B) No, because Patched() is decided once, at the start of each workflow  
C) No, because an order always finishes with the release it was started with  
D) Yes, but only after an operator has reset the workflow to its first event  

<details><summary>Answer</summary>

**A.** Patched() returns false only when that place is replayed from an old history without the marker. 📖 README, bước 6
</details>

**A13.** What is the cheapest way to find out in CI that a change breaks running orders?

A) Start the old and the new worker together and compare their logs  
B) Run the whole test suite against a copy of the production database  
C) Replay recorded histories with the new code, without any server  
D) Search the pull request for new calls of ExecuteActivityAsync  

<details><summary>Answer</summary>

**C.** WorkflowReplayer needs only the JSON and the workflow class. 📖 README, bước 6
</details>

**A14.** StartAsync uses the id fulfilment-{orderId}, UseExisting and RejectDuplicate. The same order arrives again one hour after it was shipped. What happens?

A) The start returns the running process, because ids never expire  
B) The start is refused, and the desk treats that as "already done"  
C) A second process starts and ships another parcel to the customer  
D) The finished process is opened again and repeats its last activity  

<details><summary>Answer</summary>

**B.** UseExisting is about a running process, RejectDuplicate about a closed one, as long as it is retained. 📖 README, bước 7
</details>

**A15.** Marketing changes the deadline from three days to one. Why does the lab carry the policy inside the workflow input?

A) Configuration cannot be read by the process that hosts the worker  
B) Temporal refuses timers whose length is not part of the start request  
C) The input is encrypted by the server, while configuration files are not  
D) Orders that already wait keep the rules under which they were started  

<details><summary>Answer</summary>

**D.** The input is recorded in the history. Reading configuration in workflow code would also be non-deterministic. 📖 README, bước 5
</details>

**A16.** The ID card number of the customer is needed for the credit check. Where should it NOT be?

A) In an HTTPS request between two services, because activities may run twice  
B) In the workflow input, because it is stored in the history and shown in the UI  
C) In the database of the credit service, because Temporal cannot join tables  
D) In the activity code that reads it by order id, because activities are replayed  

<details><summary>Answer</summary>

**B.** Inputs, results and ids are stored readable unless you add a codec. Pass a reference and read the data in the activity. 📖 README, ⚖️
</details>

**A17.** What did the comparison with the hand-written version (one table, one loop) show?

A) About the same amount of code, but no history, versions or UI by hand  
B) Ten times more code by hand, which is why the rewrite pays off at once  
C) The same features by hand, but only with a message broker added to it  
D) Far less code by hand, but it loses orders when the worker is killed  

<details><summary>Answer</summary>

**A.** Temporal does not save lines at this size. It saves the parts nobody writes: seeing, replaying and changing running processes. 📖 README, ⚖️
</details>

**A18.** Which case does NOT justify Temporal?

A) A refund that waits up to a week for a manager  
B) An onboarding with ten steps in five services  
C) A nightly import that must resume after a crash  
D) Save an order and send one e-mail afterwards  

<details><summary>Answer</summary>

**D.** One transaction and one event need an outbox (Lab 08), not another cluster to operate. 📖 README, ⚖️
</details>

## Part B — From the 📚 links

**B1.** An analyzer (CA2007) asks your team to add ConfigureAwait(false) to every await, including those inside a [Workflow] class. What do the .NET docs advise?
var quote = await Workflow.ExecuteActivityAsync(
    (PricingActivities a) => a.QuoteAsync(orderId), options).ConfigureAwait(false);

A) Follow the rule for activity calls, but leave it out for timers and signals  
B) Ignore it, because the workflow scheduler treats both values the same way  
C) Turn the rule off for workflow files; if you must call it, pass true  
D) Follow the rule, because it frees the workflow's thread between tasks  

<details><summary>Answer</summary>

**C.** ConfigureAwait(false) leaves the workflow's own task scheduler, so only true is acceptable and CA2007 should be disabled for *.workflow.cs files. 📖 Workflow basics - .NET SDK
</details>

**B2.** Orders are in progress when you deploy a workflow that calls the same ChargeCard activity with a longer StartToCloseTimeout and one more field in its input. Nothing else changed. What happens to the running orders?

A) They hit a non-determinism error as soon as the first replay starts  
B) They keep the old input and timeout until each whole order completes  
C) They replay fine, and finished charges run again with the new input  
D) They replay fine, and the change applies to charges not yet scheduled  

<details><summary>Answer</summary>

**D.** Replay matches an activity by type and ID, not by arguments or options; only activities scheduled after the deployment use the new values. 📖 Temporal Workflow Definition
</details>

**B3.** A teammate used new Random() to decide whether a workflow sleeps, and replay now produces a different command than the history expects. With default SDK settings, what do you see for that order?

A) The workflow task fails and is retried while the order stays open  
B) The worker process stops until an operator resets the affected workflow  
C) The service rewrites the history so that it matches the new command  
D) The workflow execution is closed as Failed with a non-determinism error  

<details><summary>Answer</summary>

**A.** A non-determinism error is a workflow task failure by default, so the run can recover once fixed code is deployed. 📖 Event History walkthrough with the .NET SDK
</details>

**B4.** This call compiles, but the workflow never gets past it. What is wrong?
await Workflow.ExecuteActivityAsync(
    (StockActivities a) => a.ReserveAsync(order),
    new() { RetryPolicy = new() { MaximumAttempts = 3 } });

A) It has no ScheduleToStartTimeout, so the task can never be queued  
B) It sets MaximumAttempts without also setting a MaximumInterval  
C) It has no HeartbeatTimeout, which every retried activity must have  
D) It sets neither StartToCloseTimeout nor ScheduleToCloseTimeout  

<details><summary>Answer</summary>

**D.** One of those two timeouts is mandatory; without it the activity is never scheduled and the workflow task keeps failing. 📖 Detecting Activity failures
</details>

**B5.** A ShipParcel activity calls a slow carrier API and exceeds its StartToCloseTimeout. The retry policy allows more attempts. Which risk must your code handle?

A) The second attempt cannot start until the first one returns or throws  
B) The second attempt receives the partial result of the first as its input  
C) The first attempt may still be running when the second one starts  
D) The first attempt's late result may overwrite the second one's result  

<details><summary>Answer</summary>

**C.** The service does not stop code on the worker, so attempts can overlap; the late result is discarded, but side effects are not. 📖 Detecting Activity failures
</details>

**B6.** A web page must change the delivery address of a running order and show an error at once if the parcel has already left. Refused requests should leave no trace in the Event History. What fits best?

A) A Signal to change the address, then a Query to read back the outcome  
B) An Update with a validator that throws when the parcel has left  
C) A Signal whose handler throws when the parcel has already left  
D) A Query that checks the parcel and then changes the address field  

<details><summary>Answer</summary>

**B.** The caller of an Update gets a result or an error, and an Update rejected by its validator is not written to history. 📖 Workflow message passing - .NET SDK
</details>

**B7.** A workflow has been patched twice. Which problem does this code have for brand-new orders?
if (Workflow.Patched("fraud-v2")) { await CheckV2Async(); }
else if (Workflow.Patched("fraud-v3")) { await CheckV3Async(); }
else { await CheckV1Async(); }

A) They run v2 and v3 one after the other, because both calls return true  
B) They fail on replay, because one workflow may hold only a single patch  
C) They take the v2 branch, because the newest patch is not tested first  
D) They take the v1 branch, because a new history contains no markers yet  

<details><summary>Answer</summary>

**C.** Outside replay Patched returns true and records the marker, so the first condition wins; put the newest patch on top. 📖 Patching
</details>

**B8.** You shipped Workflow.Patched("new-tax") and want to delete the old branch and switch to DeprecatePatch. According to the .NET guide, when is that safe?

A) When every worker in the fleet is running the patched build  
B) When the replay test passes for one history made after the patch  
C) When all pre-patch workflows have reached a closed status  
D) When all pre-patch workflows have passed the retention period  

<details><summary>Answer</summary>

**D.** The guide waits for retention, not just closing; closed workflows can still be queried, which runs their code again. 📖 Versioning - .NET SDK
</details>

**B9.** Tests based on WorkflowEnvironment.StartTimeSkippingAsync() pass on your Windows laptop but the test server will not start in CI, which uses an Alpine-based SDK image. What is the likely cause?

A) The time-skipping test server does not support musl-based systems  
B) The time-skipping test server needs PostgreSQL to store its histories  
C) The time-skipping test server only works together with a Temporal Cloud key  
D) The time-skipping test server needs a Docker daemon inside the image  

<details><summary>Answer</summary>

**A.** The SDK README warns that this server does not work on musl systems such as Alpine; use a glibc-based image. 📖 Temporalio package README
</details>

**B10.** You start order workflows with id "order-1001" and the RejectDuplicate reuse policy. The namespace keeps closed workflows for 3 days. The order completed 5 days ago and a client sends the start request again. What happens?

A) The start is rejected, because reuse policies ignore the retention period  
B) The start is rejected, because a used Workflow ID is never freed  
C) The call returns the stored result of the workflow that completed  
D) A second workflow starts, because the first is no longer retained  

<details><summary>Answer</summary>

**D.** Reuse policies check only closed executions that are still in retention, so permanent deduplication needs your own data. 📖 Workflow Id and Run Id
</details>

**B11.** Your worker and client use an AES-GCM IPayloadCodec. An auditor still finds customer email addresses in the Temporal Web UI, without any codec server. Which piece of code is the most likely source?

A) A Workflow ID built as $"checkout-{customer.Email}"  
B) An activity that returns a record with an Email property  
C) A workflow input class that contains a list of Email values  
D) A signal handler that takes an Email value as its argument  

<details><summary>Answer</summary>

**A.** Inputs, results and signal arguments go through the codec, but Workflow IDs are stored and shown in plain text. 📖 Workflow Id and Run Id
</details>

**B12.** A long-lived loyalty workflow has async Update handlers and must continue as new before its history grows too large. Where should the exception from CreateContinueAsNewException be thrown?

A) In the main method, right after ContinueAsNewSuggested becomes true  
B) In the main method, once Workflow.AllHandlersFinished is true  
C) In the Update handler that pushes the history over the limit  
D) In a Query handler that reports the current length of the history  

<details><summary>Answer</summary>

**B.** Continue-as-new is not supported in handlers, and running handlers must finish first or their callers get errors. 📖 Continue-As-New - .NET SDK
</details>
