# Lab 19 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** In the old suite, `Order_gets_paid` is sometimes red although nobody changed the code. What is the cause?

A) It waits a fixed time for work of varying length  
B) Its HTTP client gives up before the order has been accepted  
C) Its order is sent to the wrong queue of the broker now and then  
D) Its price rule rounds the total up or down by chance  

<details><summary>Answer</summary>

**A.** The bank needs 100 to 900 ms, the outbox up to 250 ms more. A sleep of 1000 ms is sometimes too short. 📖 README, Vì sao
</details>

**A2.** What does `Wait.UntilAsync` do with its limit?

A) It doubles the limit after each wrong answer  
B) It divides the limit into ten equal pauses  
C) Nothing, unless the good answer never comes  
D) It sleeps for the whole limit and then asks once  

<details><summary>Answer</summary>

**C.** The limit is only for giving up, so it can be long without making green tests slow. 📖 README, bước 1
</details>

**A3.** `Wait.UntilAsync` catches `HttpRequestException` only. Why not every exception?

A) The other exceptions are thrown only by the broker  
B) Other exceptions cannot be caught inside an async method  
C) A mistake in the test should show itself at once  
D) xUnit forbids test code that catches general exceptions  

<details><summary>Answer</summary>

**C.** "Not up yet" is a reason to wait. A NullReferenceException is not. 📖 README, bước 1
</details>

**A4.** Why do the tests share one PostgreSQL container but not one database?

A) PostgreSQL refuses two connections from the same program  
B) A container costs seconds, a database milliseconds  
C) A container can only be used by one test class at a time  
D) A database cannot be created while other tests are running  

<details><summary>Answer</summary>

**B.** Share what is expensive, separate what holds data. 📖 README, bước 2
</details>

**A5.** How do the tests keep their messages apart on one broker?

A) Each test empties all the queues before it starts  
B) Each test gives its queues a prefix of its own  
C) Each test starts a broker on a random port  
D) Each test filters the messages by the customer number  

<details><summary>Answer</summary>

**B.** Emptying shared queues would break tests that run at the same time. 📖 README, bước 2
</details>

**A6.** In `start/`, the tests of Ordering are happy with the price, and real customers pay 0 dong. How can that be?

A) The fake Catalog returns a random price, and none of the tests ever looks at the total  
B) The database of the tests has a default value for the column total  
C) The tests use another version of the discount rule than production does  
D) The fake Catalog and Ordering both still say `price`, the real one says `unitPrice`  

<details><summary>Answer</summary>

**D.** Test and code share the same outdated belief, so they agree with each other. 📖 README, bước 3
</details>

**A7.** What makes the fake Catalog trustworthy after step 3?

A) Its answer comes from a file that Catalog checks too  
B) Its answer is copied from the real staging system again every night  
C) It runs in a container instead of in the test process  
D) It is written by the team of Catalog in the same language  

<details><summary>Answer</summary>

**A.** One contract, two sides. If Catalog renames a field, Catalog's own test goes red. 📖 README, bước 3
</details>

**A8.** What does `[JsonRequired]` on `UnitPrice` change?

A) An answer without the field is an error, not 0  
B) The field is checked against the contract when the service starts  
C) An answer with an extra field is refused by the deserializer  
D) The field is also written when its value is null  

<details><summary>Answer</summary>

**A.** By default System.Text.Json fills a missing number with 0. 📖 README, bước 3
</details>

**A9.** Why does `FakeCatalog` listen on a real port instead of replacing `CatalogClient` in the container?

A) Because a replaced client would make the tests slower  
B) So that the fake can be used by the browser as well  
C) So the timeouts and retries are part of the test  
D) Because WebApplicationFactory cannot replace a registered service  

<details><summary>Answer</summary>

**C.** Most trouble with a neighbour lives exactly in the part that a mock of the client removes. 📖 README, bước 4
</details>

**A10.** `NeverAnswers` waits with `http.RequestAborted`. What for?

A) So the call ends when the caller has hung up  
B) So the fake answers after half a second in any case  
C) So the call is counted only when it was completed  
D) So the caller gets an error message instead of silence  

<details><summary>Answer</summary>

**A.** Otherwise the call hangs for ever and the server cannot be stopped cleanly. 📖 README, bước 4
</details>

**A11.** After adding the retry, the tests of Ordering never ended. Why?

A) Polly used the fake clock, and nobody moved it  
B) The outbox held a lock on the table that the retry needed  
C) Polly tried again without any limit when the fake hung up  
D) The fake Catalog had no thread left for the second attempt  

<details><summary>Answer</summary>

**A.** The pause between two attempts waited for a clock that stood still. Technical waiting needs the real clock. 📖 README, bước 5
</details>

**A12.** Catalog sends the headers and half of the body, then the line is cut. Why did the retry not help at first?

A) The second attempt used the same broken connection again  
B) The JSON reader accepts half an object without an error  
C) Polly does not retry when the status code was 200 before  
D) HttpClient reads the body after the handlers have finished  

<details><summary>Answer</summary>

**D.** The retry sits in a handler and ends at the headers. `WholeAnswer` reads the body inside of it. 📖 README, bước 5
</details>

**A13.** Which waiting should use `TimeProvider` from outside?

A) The timeout of a single HTTP call to Catalog  
B) The quarter of a second between two looks into the outbox  
C) The 15 minutes a customer has for paying  
D) The pause of 25 ms between two questions in a test  

<details><summary>Answer</summary>

**C.** Business time is moved by tests. Technical waiting is about real machines. 📖 README, bước 6
</details>

**A14.** The refused payment must cause no message. How does the test prove this without sleeping?

A) It asks the broker how many messages were ever sent  
B) It waits for the full limit and then counts the messages  
C) It waits for the message of an order sent after it  
D) It stops the service and reads what was written to the log  

<details><summary>Answer</summary>

**C.** Payment works in order, so when the second one is done, the first one is done too. 📖 README, bước 1
</details>

**A15.** What can only the system test see?

A) That a payment that arrives twice is counted once  
B) That a Catalog that says nothing leads to a 503  
C) That an order of 50 pieces gets a discount of 10 percent  
D) That the real services understand each other  

<details><summary>Answer</summary>

**D.** Everything else is cheaper one level below. 📖 README, bước 7
</details>

**A16.** A test fails in 5 % of its runs. How many green runs in a row make you 95 % sure that it was repaired?

A) About 95  
B) About 20  
C) About 5  
D) About 59  

<details><summary>Answer</summary>

**D.** 0.95 to the power of 59 is just below 0.05. Three green runs prove nothing. 📖 README, bước 8
</details>

**A17.** A suite has 100 tests, and each of them fails in 1 % of its runs without a reason. How often is the whole suite green?

A) In about 90 % of the runs  
B) In about 37 % of the runs  
C) In about 99 % of the runs  
D) In about 1 % of the runs  

<details><summary>Answer</summary>

**B.** 0.99 to the power of 100. Small rates multiply. 📖 README, bước 8
</details>

**A18.** What is wrong with "run it again until it is green"?

A) The build server counts the second run as a new version  
B) A real race condition in the code slips through too  
C) The second run uses the results that the first run has cached  
D) Test programs are not allowed to run twice on one build  

<details><summary>Answer</summary>

**B.** A test that is sometimes red may be telling the truth about the code. 📖 README, Vì sao
</details>

## Part B — From the 📚 links

**B1.** Martin Fowler, "Eradicating Non-Determinism in Tests": what should happen to a flaky test first?

A) Move it to a quarantine, away from the healthy tests  
B) Give it to the newest member of the team  
C) Run it three times and take the best result  
D) Delete it at once, because it has no value any more  

<details><summary>Answer</summary>

**A.** Quarantine protects the healthy tests, but there must be a rule that keeps it from growing. 📖 martinfowler.com/articles/nonDeterminism.html
</details>

**B2.** Which two rules for the quarantine does that article mention?

A) A run once per night, or once before each release  
B) A review by the testers, or by the owner of the product  
C) A limit for the number of tests in it, or for the time they stay  
D) A limit for their size, or for the memory they use  

<details><summary>Answer</summary>

**C.** For example no more than 8 tests. Otherwise the bug detector slowly erodes. 📖 martinfowler.com/articles/nonDeterminism.html
</details>

**B3.** What does Fowler say about bare sleeps in tests of asynchronous code?

A) Use them only when the sleep is longer than ten seconds  
B) Use them in functional tests, but not in unit tests  
C) Use them first, and replace them once the test is red  
D) Never use them: they are slow, and still sometimes too short  

<details><summary>Answer</summary>

**D.** Use a callback or polling, with a high limit. 📖 martinfowler.com/articles/nonDeterminism.html
</details>

**B4.** Cleaning up after a test, or building the state from scratch before it: what does Fowler prefer, and why?

A) From scratch, because the right test fails then  
B) From scratch, because databases cannot undo a change  
C) Cleaning up, because it needs less time in every case  
D) Cleaning up, because it also tests the delete functions  

<details><summary>Answer</summary>

**A.** After a bad clean-up, a different test fails, and the cause is hard to find. 📖 martinfowler.com/articles/nonDeterminism.html
</details>

**B5.** Google (2016) looked at tests that went from pass to fail after a submission. What did they find?

A) About half of these changes went away after a new build  
B) About 84 % of these changes involved a flaky test  
C) About 16 % of these changes were caused by slow machines  
D) About 84 % of these changes were caused by a real bug  

<details><summary>Answer</summary>

**B.** So most alarms were false, which teaches people to ignore alarms. 📖 testing.googleblog.com, "Flaky Tests at Google and How We Mitigate Them"
</details>

**B6.** Google (2017): how did flakiness depend on the size of a test?

A) About 1.6 % in every size, so the size does not matter  
B) 0.5 % of small, 1.6 % of medium and 14 % of large tests were flaky in a week  
C) Only large tests with a browser were flaky, all others were stable  
D) 14 % of small, 1.6 % of medium and 0.5 % of large tests were flaky in a week  

<details><summary>Answer</summary>

**B.** The larger the test, the more likely it is flaky. 📖 testing.googleblog.com, "Where do our flaky tests come from?"
</details>

**B7.** "Just Say No to More End-to-End Tests": which split does Google suggest as a first guess?

A) 40 % unit, 40 % integration, 20 % end-to-end  
B) 50 % unit, 0 % integration, 50 % end-to-end  
C) 10 % unit, 20 % integration, 70 % end-to-end  
D) 70 % unit, 20 % integration, 10 % end-to-end  

<details><summary>Answer</summary>

**D.** A first guess, not a law: the mix differs from team to team. 📖 testing.googleblog.com, "Just Say No to More End-to-End Tests"
</details>

**B8.** The same article names three properties of a good feedback loop. Which ones?

A) Fast, cheap, and it covers every line  
B) Fast, reliable, and it isolates failures  
C) Reliable, visual, and it runs every night  
D) Complete, realistic, and it needs no code  

<details><summary>Answer</summary>

**B.** End-to-end tests are weak in all three. 📖 testing.googleblog.com, "Just Say No to More End-to-End Tests"
</details>

**B9.** Spotify's "Testing Honeycomb": where should most tests of a microservice be?

A) In the middle: the service with its database, tested through its API  
B) At the bottom: every class alone, with mocks around it  
C) Outside: with real users in production, behind a flag  
D) At the top: many services together in a shared environment  

<details><summary>Answer</summary>

**A.** They argue that the complexity is in how a service talks to others, not inside it. 📖 engineering.atspotify.com, "Testing of Microservices"
</details>

**B10.** How does the Spotify article define an "integrated test"?

A) A test that uses a real database instead of a mock  
B) A test whose result depends on another system being correct  
C) A test that runs inside the deployment pipeline  
D) A test that is written by two teams together  

<details><summary>Answer</summary>

**B.** They want few of these, ideally none. 📖 engineering.atspotify.com, "Testing of Microservices"
</details>

**B11.** Aspire's documentation: when should you use `WebApplicationFactory<T>` instead of `Aspire.Hosting.Testing`?

A) When the application has more than one database  
B) When the tests have to run at the same time as others do  
C) When you test one project and fake its neighbours  
D) When the services must be reached over real ports  

<details><summary>Answer</summary>

**C.** Aspire tests run the services as separate processes, so nothing in their containers can be replaced. 📖 aspire.dev/testing/overview
</details>

**B12.** xUnit's documentation: which tests run in parallel by default?

A) No tests at all, until the parallel mode is switched on  
B) All tests, also the ones inside the same class  
C) Only the data rows of the same theory  
D) Tests of different classes, not those of one class  

<details><summary>Answer</summary>

**D.** By default each class is a collection of its own, and collections run in parallel. 📖 xunit.net/docs/running-tests-in-parallel
</details>
