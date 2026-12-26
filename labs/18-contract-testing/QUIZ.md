# Lab 18 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** All tests of Ordering were green on the day of the incident. Why?

A) Its tests did not check the total price of an order at all  
B) Its picture of Catalog was a JSON text typed last year  
C) Its tests ran against the staging version of Catalog  
D) Its tests were skipped because the build had a time limit  

<details><summary>Answer</summary>

**B.** The stub still contained unitsPerBox. Nobody compares a stub with the real provider. 📖 README, Vì sao
</details>

**A2.** In the contract about the event OrderPlaced, who is the consumer?

A) Kafka, because every message goes through it first  
B) Ordering, because it starts the whole conversation  
C) Whoever deploys its new version first  
D) Notification, because it reads the message  

<details><summary>Answer</summary>

**D.** For HTTP the consumer sends the request; for events the consumer reads the message. 📖 README, Vì sao
</details>

**A3.** The contract of Ordering does not mention `barcode`. What follows?

A) Catalog must first ask the team of Ordering for permission  
B) The verification prints a warning about an unknown field  
C) The mock server refuses to send products to Ordering  
D) Catalog may remove it without breaking this contract  

<details><summary>Answer</summary>

**D.** A pact only contains what the consumer uses. That is the main difference from an OpenAPI diff. 📖 README, bước 1
</details>

**A4.** Why is `status = "ForSale"` an exact value, while the price is only a number?

A) Pact has no matcher that works for text values  
B) Prices are not allowed in a contract for legal reasons  
C) Ordering compares with this word, but not with a certain price  
D) The status is always the last field in the JSON answer  

<details><summary>Answer</summary>

**C.** Exact values belong where the code takes a different path because of them. 📖 README, bước 1
</details>

**A5.** Why does the consumer test call the real `CatalogClient`?

A) To prove that the code of production sends this request and reads this answer  
B) Because PactNet has no other way to create a mock server  
C) Because the pact file needs the name of a C# class  
D) To make sure that Catalog is up and running before any other test is started  

<details><summary>Answer</summary>

**A.** A request typed only for the test would prove nothing about Ordering. 📖 README, bước 1
</details>

**A6.** A request that Ordering no longer makes stays in the pact file. Why?

A) The broker writes old requests back into the folder  
B) PactNet adds to an existing file and removes nothing  
C) Git restores the file whenever the tests are started  
D) Pact keeps each request for thirty days after its last use  

<details><summary>Answer</summary>

**B.** The consumer tests in the lab delete the file first. 📖 README, bước 1
</details>

**A7.** What is a provider state?

A) What must be true in the provider before the request is sent  
B) Whether the provider is deployed, pending or retired in the broker  
C) The result of the last verification of this provider  
D) The HTTP status code that the consumer expects as an answer  

<details><summary>Answer</summary>

**A.** "TEA-01 is for sale" tells the test of Catalog which data to put on the shelf. 📖 README, bước 2
</details>

**A8.** Why does the test host of Catalog call `UseKestrel(0)`?

A) The broker calls Catalog directly during verification  
B) The verifier is native code and needs a real port  
C) The in-memory server cannot return JSON with numbers  
D) Kestrel is needed to read the pact file from the disk  

<details><summary>Answer</summary>

**B.** TestServer works only inside the process. Since .NET 10, WebApplicationFactory can also use Kestrel. 📖 README, bước 2
</details>

**A9.** The provider test builds the event with `new { orderId = …, total = 385_000 }`. What is wrong?

A) The total must be written as text inside an event  
B) Pact cannot verify objects without a class name  
C) The event needs a partition key to be verified  
D) It stays green whatever Ordering really sends  

<details><summary>Answer</summary>

**D.** Use the mapping and the JSON settings of production, or the test only checks itself. 📖 README, bước 4
</details>

**A10.** What does `can-i-deploy` compare a version with?

A) With the version that was deployed before it  
B) With the versions that run in the target environment  
C) With the newest commit of every service in the company  
D) With all versions that were ever published to the broker  

<details><summary>Answer</summary>

**B.** Production may run an older version than main. 📖 README, bước 5
</details>

**A11.** When should the pipeline call `record-deployment`?

A) Right after the contract tests have become green  
B) Before the question `can-i-deploy` is asked  
C) After a deployment that worked  
D) Once a day, for all services at the same time  

<details><summary>Answer</summary>

**C.** From then on, everybody else is checked against this version. A failed deployment must not be recorded. 📖 README, bước 5
</details>

**A12.** The pipeline of Ordering forgets `record-deployment`. What happens to a broken version of Catalog?

A) The gate waits until Ordering is recorded by somebody  
B) The verification of Catalog cannot be started any more  
C) The gate lets it pass, although the verification failed  
D) The gate blocks it, because Ordering is unknown  

<details><summary>Answer</summary>

**C.** The broker thinks that no Ordering runs in production, so nothing can break. 📖 README, Break & Fix 2
</details>

**A13.** Why does Catalog verify contracts with `DeployedOrReleased`, and not only those of the main branch?

A) Contracts of the main branch are not stored in the broker  
B) Only deployed contracts can be read without a password  
C) Production may still need a field that main no longer uses  
D) It makes the verification faster by skipping old contracts  

<details><summary>Answer</summary>

**C.** The newest contract may ask for less than the version that is running. 📖 README, bước 6
</details>

**A14.** Ordering asks for `weightGrams`, which Catalog has never sent. Pending pacts are on. What happens?

A) Catalog can go on, Ordering has to wait  
B) Ordering can go on, Catalog has to wait  
C) Both builds go on, because the field is ignored  
D) Both builds stop until the field exists  

<details><summary>Answer</summary>

**A.** The result is still a failure in the broker, but it does not fail the build of Catalog. 📖 README, Break & Fix 3
</details>

**A15.** Which harmful change did Pact NOT find in the comparison?

A) The word ForSale was replaced by the word Active  
B) The price was sent in thousands under the same name  
C) The field unitsPerBox was removed from the answer  
D) The field total was removed from the event  

<details><summary>Answer</summary>

**B.** The shape is the same, only the meaning is different. Give a new meaning a new name. 📖 README, Số đo
</details>

**A16.** Sending the price as text made Pact red, but orders still worked. What does this show?

A) Real services together are never a reliable check  
B) Ordering has a bug that will show up only later  
C) The mock server of Pact cannot send numbers correctly  
D) A contract can be stricter than the code behind it  

<details><summary>Answer</summary>

**D.** System.Text.Json with web defaults reads numbers from text; the contract asked for a number. 📖 README, Số đo
</details>

**A17.** The verification hangs for about two minutes and then fails. What was the reason in this lab?

A) The broker was still loading its database of old contracts from the disk  
B) The state handler answered 5xx, and the verifier tried again and again  
C) The pact file contained more than three requests  
D) Kestrel was waiting for a certificate of the provider  

<details><summary>Answer</summary>

**B.** Answer 400 for an unknown state: trying again does not help. 📖 README, Lỗi thường gặp
</details>

**A18.** When is Pact a poor choice?

A) For services that are written in different languages  
B) For events that several teams read from one topic  
C) For two internal services that change every week  
D) For a public API whose consumers you do not know  

<details><summary>Answer</summary>

**D.** Without known consumers nobody writes the contract. Use versions and an OpenAPI diff. 📖 README, So sánh
</details>

## Part B — From the 📚 links

**B1.** According to "How Pact works", what does the mock provider do with a request that is as expected?

A) It forwards the request to the real provider  
B) It asks the broker for the newest response  
C) It sends back the expected response  
D) It saves the request and answers with 202  

<details><summary>Answer</summary>

**C.** And the consumer test then confirms that the response was understood. 📖 docs.pact.io, How Pact works
</details>

**B2.** What does the page "Can I Deploy" call the "Matrix"?

A) The table of consumer and provider versions that were tested together  
B) The list of all environments and of the people who may deploy to each  
C) The graph of the services that call one another  
D) The set of matchers that a contract may use  

<details><summary>Answer</summary>

**A.** `can-i-deploy` answers by looking into this table. 📖 docs.pact.io, Can I Deploy
</details>

**B3.** The user service has many rules for user names. What does "Contract tests vs functional tests" advise?

A) One scenario for each rule, but only in the test environment  
B) One example of an invalid name is enough for the contract  
C) No scenario about errors, because errors are not contracts  
D) One scenario for each rule, so that no rule can be forgotten  

<details><summary>Answer</summary>

**B.** The contract is about how a failure looks, not why. The rules are tested by the provider itself. 📖 docs.pact.io, Contract tests not functional tests
</details>

**B4.** Which rule of thumb does the page about matching give?

A) Loose for both, so that builds stay green  
B) Strict for both, so that nothing is missed  
C) Loose for requests, strict for responses  
D) Strict for requests, loose for responses  

<details><summary>Answer</summary>

**D.** You control what you send, and Postel's law says to be strict with that. 📖 docs.pact.io, Matching
</details>

**B5.** Why should random data be avoided in pacts that go to a broker?

A) Equal content can reuse the results of an earlier verification  
B) The broker rejects every contract that contains random data  
C) Random data can reveal the names of real customers  
D) The provider would have to store the random data first  

<details><summary>Answer</summary>

**A.** If the content changes on every run, each publication needs a new verification. 📖 docs.pact.io, Matching
</details>

**B6.** What should a provider state NOT describe?

A) That a certain user does not exist  
B) What is in the request  
C) That the provider answers with an error  
D) Which data is in the provider  

<details><summary>Answer</summary>

**B.** It is about the state of the provider, not about the consumer or the request. 📖 docs.pact.io, Provider states
</details>

**B7.** When does the content of a pact stop being "pending" for the main branch of a provider?

A) After a fixed number of failed verifications in a row  
B) When the team of the provider approves it in the broker  
C) After the first successful verification by that branch  
D) As soon as the consumer has been deployed to production  

<details><summary>Answer</summary>

**C.** From then on, a failure fails the build of the provider. 📖 docs.pact.io, Pending pacts
</details>

**B8.** The same contract content is chosen by two selectors. How often is it verified?

A) Once, because the broker removes duplicates  
B) Never, because the selectors contradict each other  
C) Once for each version of the provider  
D) Twice, once for each selector in the list  

<details><summary>Answer</summary>

**A.** This is common: production and main often have the same contract. 📖 docs.pact.io, Consumer version selectors
</details>

**B9.** When is `record-release` right, and not `record-deployment`?

A) For a version that failed its last deployment  
B) For an API that replaces its old version at once  
C) For every version that is tested only on staging  
D) For a mobile app, whose old versions stay in use  

<details><summary>Answer</summary>

**D.** A deployment replaces the old version, a release does not. 📖 docs.pact.io, Recording deployments and releases
</details>

**B10.** Why is "just the build number" a poor version for the broker?

A) Build numbers are visible to everybody on the internet  
B) Two consumers may never use the same number  
C) The numbers start over when you change the CI system  
D) The broker accepts only versions with three numbers  

<details><summary>Answer</summary>

**C.** The version should lead to one commit. 📖 docs.pact.io, Pacticipant version numbers
</details>

**B11.** What does PactNet use as the transport when it verifies the producer of a message?

A) None of yours: the messages are simulated inside PactNet  
B) The message queue that is built into the Pact Broker  
C) The Kafka cluster that is named in the pact file  
D) An in-memory copy of the queue that the consumer uses  

<details><summary>Answer</summary>

**A.** So topic, key and order are not checked. 📖 PactNet, Messaging pacts
</details>

**B12.** What does a consumer-driven contract give to a provider, according to the article by Ian Robinson?

A) Insight into what its consumers rely on  
B) A smaller number of services that it has to call  
C) A way to force all consumers to upgrade together  
D) A guarantee that its schema never has to change  

<details><summary>Answer</summary>

**A.** Extension points and "just enough" validation protect consumers but do not give this insight. 📖 martinfowler.com, Consumer-Driven Contracts
</details>
