# Lab 17 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Ha has the role "warehouse manager". Why can Ha see orders from Saigon before this lab?

A) OpenFGA had cached an older answer about Saigon  
B) The token of Ha was issued with the wrong audience  
C) The list endpoint loads all orders for every kind of manager  
D) The role says what Ha is, but not of which warehouse  

<details><summary>Answer</summary>

**D.** A role without a place gives the permission everywhere. The missing part is a relation. 📖 README, Vì sao
</details>

**A2.** What is the difference between a tuple and the model?

A) A tuple is a rule for one single user, the model is a rule for a whole group of users  
B) A tuple lives in the cache of a service, the model in the database  
C) A tuple is checked at run time, the model only when a service starts  
D) A tuple is a fact, the model says which permissions follow from facts  

<details><summary>Answer</summary>

**D.** "ha is manager of hanoi" is data and changes daily; "managers may cancel" is in Git with tests. 📖 README, Vì sao
</details>

**A3.** What does this line mean?
define can_cancel_orders: manager or director from region

A) Managers of the warehouse, and directors of the region that the warehouse belongs to  
B) Managers and directors, as long as both are in the same region  
C) Managers of the warehouse, but only if a director of the region has agreed  
D) Everybody who is manager of any warehouse in the region  

<details><summary>Answer</summary>

**A.** "director from region" follows the relation region to an object and asks who is director there. 📖 README, bước 1
</details>

**A4.** Why does Ordering ask for can_cancel and not for manager?

A) OpenFGA cannot answer questions about direct relations  
B) The rule can change without a change in the services  
C) Answers about computed permissions may be cached for longer  
D) The relation manager is visible only to the Staff service  

<details><summary>Answer</summary>

**B.** Services ask for the permission. Who has it is decided in one file. 📖 README, bước 1
</details>

**A5.** There are 100,000 orders. How does OpenFGA learn from which warehouse order 10 leaves?

A) OpenFGA reads the orders table in PostgreSQL  
B) RelationSync copies every new order as one tuple  
C) The user's token contains the warehouse of the order  
D) Ordering sends it along with the question  

<details><summary>Answer</summary>

**D.** A contextual tuple. Ordering already has the fact, so nothing has to be synchronised. 📖 README, bước 2
</details>

**A6.** Son works in Saigon and opens an order from Hanoi. Why does the API answer 404 and not 403?

A) A 403 is only allowed for missing tokens  
B) The order is removed from the database for Son  
C) A 403 would be cached by the browser of Son  
D) A 403 would tell Son that this order exists  

<details><summary>Answer</summary>

**D.** No permission to look looks the same as no order. If you may look but not cancel, you get 403. 📖 README, bước 2
</details>

**A7.** One endpoint forgets to send "now" in the context. Who notices?

A) Only users without any relation: they are let in  
B) Only users whose relation has an end: they get an error  
C) Everybody: no check at all works any more without the time  
D) Nobody: OpenFGA then uses the clock of the server  

<details><summary>Answer</summary>

**B.** The condition is evaluated only when a conditional tuple is on the path. Easy to miss in tests. 📖 README, bước 2
</details>

**A8.** How does this lab find "the newest 20 orders that I may see"?

A) It keeps one finished list for every user in Redis, updated by events  
B) It asks for all order ids, then sorts them in memory  
C) It loads 20 orders and hides those that are not allowed  
D) It asks for the warehouses and dealers, then filters in SQL  

<details><summary>Answer</summary>

**D.** Few places, many orders. Filtering, sorting and paging stay in the database. 📖 README, bước 3
</details>

**A9.** Ha may see 20,000 orders. ListObjects is called for the type order with default settings. What comes back?

A) 1,000 of them, in no useful order and without a warning  
B) An error that says that the limit has been reached  
C) All 20,000 of them, only slower than usual  
D) The newest 1,000 of them, with a token for the next page  

<details><summary>Answer</summary>

**A.** The result is cut off silently. In the measurement 1 of the 20 right orders was on the first page. 📖 README, Break 2
</details>

**A10.** The SQL filter repeats "through the warehouse or through the dealer". What protects against a drift from the model?

A) A test that compares the list with single checks  
B) The conditions in the model, which are evaluated by PostgreSQL  
C) The reconcile job, which compares orders with tuples  
D) The model id, which is part of every SQL statement  

<details><summary>Answer</summary>

**A.** List_and_check_agree gets red as soon as list and check say different things. 📖 README, bước 3
</details>

**A11.** RelationSync stops after OpenFGA has accepted a batch and before the outbox is marked. What happens next?

A) The batch is lost, and only a reconcile can bring it back  
B) The batch is sent again, and that does no harm  
C) The batch is sent again and every tuple exists twice  
D) OpenFGA rolls the batch back because no commit arrived  

<details><summary>Answer</summary>

**B.** At least once. Without Ignore a repeated write fails with 400, for the whole batch. 📖 README, bước 4
</details>

**A12.** Kim stands in until 18:00. The end moves to 20:00. Why does RelationSync delete first and write afterwards?

A) A tuple with a condition can never be written a second time  
B) The same tuple with another end is a conflict  
C) The cache of OpenFGA is emptied only by a delete  
D) OpenFGA always applies deletes after writes in one request  

<details><summary>Answer</summary>

**B.** 409: ignore covers only an identical tuple, including the condition. 📖 README, bước 4
</details>

**A13.** One row in the outbox has a relation that the model does not know. Why is it put aside instead of retried for ever?

A) It would be written as a tuple for all users at once  
B) It would make the model invalid for running services  
C) It would hold up a revocation behind it  
D) It would use up the 1,000 results of ListObjects  

<details><summary>Answer</summary>

**C.** In order means that one bad row blocks the rest. A blocked revocation is a security hole. 📖 README, bước 4
</details>

**A14.** Ha loses the job. With the settings of the lab, how long can Ha still cancel orders, and how long still see them?

A) Both for about 10 seconds, because both use the cache  
B) Both of them until the access token of Ha has expired, about 5 minutes  
C) Cancel for about 10 seconds, see for about 5 minutes  
D) Cancel for a fraction of a second, see for about 10 seconds  

<details><summary>Answer</summary>

**D.** Cancelling asks now (only the delay of the outbox is left), looking may use an answer of up to 10 s. 📖 README, Break 1
</details>

**A15.** OpenFGA does not answer, and there is an answer from two minutes ago: yes. What happens?

A) Seeing and cancelling both work until that answer is too old  
B) Seeing it works, cancelling it gets a 503  
C) Seeing and cancelling both get a 503 at once  
D) Seeing the order gets a 403, cancelling it a 503  

<details><summary>Answer</summary>

**B.** Old answers help out for looking only, for at most 5 minutes. 📖 README, bước 5 – 6
</details>

**A16.** Why is 403 the wrong answer when OpenFGA is down?

A) A 403 claims to know what nobody knows  
B) A 403 is retried by clients and creates more load  
C) A 403 may be sent only by a gateway, not by a service  
D) A 403 makes the browser delete the session of the user  

<details><summary>Answer</summary>

**A.** "I do not know" is neither yes nor no. 503 says: try again later. 📖 README, bước 5 – 6
</details>

**A17.** Somebody writes a tuple directly into OpenFGA. What finds it?

A) The outbox, as soon as its next batch is sent  
B) The expiry of the cache in Ordering  
C) Comparing OpenFGA with the tables of Staff  
D) The tests of the model in the pipeline  

<details><summary>Answer</summary>

**C.** The outbox carries only what goes through it. Reconcile compares the copy with the source of truth. 📖 README, Break 4
</details>

**A18.** The cache inside OpenFGA is switched on, and every check sends "now" with microseconds. What did the lab see?

A) It never helps: every question is a new one  
B) The server refuses checks with such an exact time  
C) It ignores the context and gives answers that are too old  
D) The cache works only for users without a condition  

<details><summary>Answer</summary>

**A.** The context is part of the question. Round the time if you want hits, and accept that the end is less exact. 📖 README, Quan sát
</details>

## Part B — From the 📚 links

**B1.** When does OpenFGA's documentation recommend "search, then check" for a list?

A) When the objects are not stored in a database at all  
B) When few objects are found, or most are allowed  
C) When the user may see only very few out of very many objects  
D) When the model has no relations with "and" or "but not"  

<details><summary>Answer</summary>

**B.** If most rows are dropped by the checks, you load and check a lot for nothing. 📖 Search with permissions
</details>

**B2.** A user can see very many documents, but only a small percentage of all of them. What does the documentation recommend?

A) A local index built from the changes endpoint, then search, then check  
B) One contextual tuple for each document in every request  
C) A separate store with its own model for each such user  
D) One ListObjects call with a much higher limit for the results  

<details><summary>Answer</summary>

**A.** The Google Drive case. The last check removes what was revoked but is still in the index. 📖 Search with permissions
</details>

**B3.** What does HIGHER_CONSISTENCY do?

A) The query waits until all replicas have confirmed  
B) The query is repeated until two answers are equal  
C) The query skips the cache and reads from the database  
D) The query locks the tuples until the answer is sent  

<details><summary>Answer</summary>

**C.** You pay with latency and load, so choose it for each request where it matters. 📖 Query consistency
</details>

**B4.** Caching in OpenFGA is at its default setting. What does MINIMIZE_LATENCY mean for the answers?

A) They can be old only for ListObjects, never for Check  
B) They can be up to 10 seconds old, because that is the default TTL  
C) They come from the last model and not from the newest one  
D) They are current, because caching is off by default  

<details><summary>Answer</summary>

**D.** Without a cache there is nothing old to serve. 📖 Query consistency
</details>

**B5.** What is a "zookie" in the Zanzibar paper?

A) A token for a point in time that a client sends with later questions  
B) A server that holds a copy of the tuples of one region  
C) A cookie that carries the permissions of a signed-in user  
D) A tuple that expires after a time that the client has chosen  

<details><summary>Answer</summary>

**A.** It ties a check to a version of the data. OpenFGA's page on consistency describes the idea; OpenFGA itself offers two modes. 📖 Query consistency
</details>

**B6.** A contextual tuple has the same user, relation and object as a stored tuple. Which one counts?

A) The stored one, because it was written first  
B) The contextual one, for this request  
C) Neither: the request is refused as a conflict  
D) Both, and one of them must allow it  

<details><summary>Answer</summary>

**B.** Contextual tuples take precedence and are gone after the request. 📖 Contextual tuples
</details>

**B7.** Groups from a token are sent as contextual tuples. Which drawback does the documentation name?

A) Access must be confirmed by the identity provider for each check  
B) Access is limited to users who have signed in on the same day  
C) Access goes on until the token expires  
D) Access is written to the store and must be deleted by a job  

<details><summary>Answer</summary>

**C.** The claim in the token is a copy, and it stays as old as the token. 📖 Contextual tuples
</details>

**B8.** A condition parameter is stored in the tuple and also sent in the request. Which value is used?

A) The one sent in the request  
B) The one stored in the tuple  
C) Neither: the check ends with an error  
D) The larger one of the two values  

<details><summary>Answer</summary>

**B.** Persisted context has the higher precedence, so a caller cannot extend a permission. 📖 Conditions
</details>

**B9.** How many tuples fit into one Write request by default, and how are they applied?

A) 50 writes and deletes together, each one on its own  
B) 100 writes and 100 deletes, each one on its own  
C) 100 writes and deletes together, all of them or none  
D) 1,000 writes and deletes together, all of them or none  

<details><summary>Answer</summary>

**C.** The limit is for the sum, and the request is a transaction. 📖 Update tuples
</details>

**B10.** Why does the documentation recommend to send an authorization model id with each request?

A) A request without a model id is refused by the server  
B) A model id makes the answers of the cache valid for longer  
C) A new model cannot break running services  
D) A model id allows a service to write its own rules  

<details><summary>Answer</summary>

**C.** Without it the newest model is used as soon as it is written. 📖 Immutable models
</details>

**B11.** Folders and documents already live in the database of an application. What does the documentation say about reading this hierarchy from OpenFGA?

A) Keep it in the application's own database  
B) Move it to the token, so that no service has to look it up  
C) Move it to OpenFGA completely and delete it from the application  
D) Keep it in the identity provider, together with the user profiles  

<details><summary>Answer</summary>

**A.** OpenFGA answers permission questions. Searching, sorting and joining belong to your database. 📖 Source of truth
</details>

**B12.** When does OpenFGA's own comparison prefer a policy engine such as OPA?

A) When millions of memberships change during the day  
B) When users share documents with each other and with groups  
C) When everything for the decision is in the request  
D) When you need the complete list of everything that one user may read  

<details><summary>Answer</summary>

**C.** If nothing has to be fetched, no stored graph is needed. 📖 Policy engines vs relationship engines
</details>
