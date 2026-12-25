# Lab 04 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** The backend changed `total` from a number to an object and the old app crashed. Why could a hotfix of the app not end the incident?

A) The old app cannot call HTTPS any more  
B) App stores refuse hotfixes for JSON errors  
C) The object is only returned to old versions  
D) Nobody can force the phones to update  

<details><summary>Answer</summary>

**D.** You control your own deployment, never the clients that are already out there. 📖 🔍 *Vì sao*.
</details>

**A2.** Which change to a v1 response is additive?

A) Sending `quantity` as a string  
B) Adding an optional field `note`  
C) Leaving out `status` when it is `placed`  
D) Renaming `total` to `amount`  

<details><summary>Answer</summary>

**B.** Clients that ignore unknown fields never notice a new one. The other three take away something they read. 📖 🛠️ step 1.
</details>

**A3.** v1 returns a bare JSON array for the order list. What does that cost later?

A) Every array element needs a version number of its own  
B) There is no place to add `nextCursor` without breaking v1  
C) Clients must always download the complete list  
D) Arrays cannot be described in an OpenAPI document  

<details><summary>Answer</summary>

**B.** An object can grow new fields next to `items`; an array cannot. 📖 `OrderPage`.
</details>

**A4.** The team adds the value `refunded` to the enum `status` in responses. What does the gate say?

A) Breaking: an old client may not handle the value  
B) Nothing: enum values are not part of the contract  
C) Additive: enums in responses may always grow  
D) Breaking only if a client sends the value back  

<details><summary>Answer</summary>

**A.** The client was written against a closed list. Declare the list as open from the start if it will grow. 📖 test `The_gate_stops_a_breaking_change`.
</details>

**A5.** `oasdiff` lists five breaking changes, but the pipeline is green. What is missing?

A) A second run with the files swapped  
B) A baseline that is newer than the code  
C) The `fail-on: ERR` setting  
D) The image tag `latest` in the script  

<details><summary>Answer</summary>

**C.** Without it the tool only reports and exits with 0. A pipeline looks at the exit code, not at the text. 📖 TODO 2.
</details>

**A6.** What does the OpenAPI diff NOT notice?

A) A header became required  
B) `total` is now a string  
C) `total` was removed from the schema  
D) `total` now means thousands of VND  

<details><summary>Answer</summary>

**D.** The shape is the same, the meaning is not. Consumer-driven contract tests (Lab 18) look at behaviour. 📖 ⚖️.
</details>

**A7.** Why is `Idempotency-Key` optional in v1 and required in v2?

A) A new required header would break every v1 client  
B) The database cannot store keys for v1 orders  
C) v1 orders are idempotent without any key  
D) Asp.Versioning drops unknown headers in v1  

<details><summary>Answer</summary>

**A.** v1 is frozen. A stricter rule needs a new version. 📖 🛠️ step 1.
</details>

**A8.** The sunset was configured with `Effective(2027, 6, 30)` on a laptop in UTC+7. What did the header announce?

A) 30 Jun 2027, 07:00 GMT  
B) 30 Jun 2027, 00:00 GMT  
C) 1 Jul 2027, 00:00 GMT  
D) 29 Jun 2027, 17:00 GMT  

<details><summary>Answer</summary>

**D.** That overload uses the time zone of the server. Pass a `DateTimeOffset` with offset zero. 📖 TODO 3.
</details>

**A9.** When is it safe to switch v1 off?

A) When all integration tests have been moved over to v2  
B) When its traffic is gone and the announced date has passed  
C) As soon as v2 has been in production for one full release cycle  
D) When the `Deprecation` header has been sent at least once  

<details><summary>Answer</summary>

**B.** The header only announces. The metric per version shows whether anybody still depends on v1. 📖 🔭.
</details>

**A10.** Two requests with the same key arrive together at the "check, then write" version. What happens?

A) Both find nothing, both create an order  
B) The database rejects the second order  
C) The slower one gets the answer of the faster  
D) Both wait for each other until the timeout  

<details><summary>Answer</summary>

**A.** Between the check and the write there is a window as long as the handler. 📖 💥 Break 1.
</details>

**A11.** In the measurement the handler got 50 ms slower. What did that do to the double orders of "check, then write"?

A) Fewer, because the requests spread out  
B) They disappeared, because the check ran last  
C) More of them, because the window grew  
D) No change, only the gap between taps matters  

<details><summary>Answer</summary>

**C.** The window is as long as the handler. A slow dependency makes the bug far more visible. 📖 💥 Break 1.
</details>

**A12.** What makes `INSERT … ON CONFLICT DO NOTHING` safe where `SELECT` then `INSERT` is not?

A) The unique constraint decides, in one step  
B) It retries the insert until it succeeds  
C) It locks the whole table for the transaction  
D) It runs automatically as SERIALIZABLE  

<details><summary>Answer</summary>

**A.** Checking and claiming are the same operation, and the database guarantees one winner. 📖 TODO 6.
</details>

**A13.** The second request arrives while the transaction of the first is still open. What does its `INSERT` do?

A) It returns 0 rows immediately  
B) It waits until the first transaction ends  
C) It fails with a unique violation at once  
D) It overwrites the row of the first request  

<details><summary>Answer</summary>

**B.** PostgreSQL cannot know yet whether the first row will stay. After a commit: 0 rows. After a rollback: the insert succeeds. 📖 `OneTransaction`.
</details>

**A14.** The API process is killed after the order was inserted, before the commit. What does the retry find?

A) A locked key that must expire first  
B) The key, but no order and no stored answer  
C) No key and no order, so it starts afresh  
D) The order, but no key, so it orders again  

<details><summary>Answer</summary>

**C.** The connection dies, PostgreSQL rolls back both rows. 📖 💥 Break 2.
</details>

**A15.** The same key arrives with quantity 3 instead of 1. What is the right answer?

A) 422, without showing the stored response  
B) 201, with the stored response of the first order  
C) 201, with a second order for the new quantity  
D) 409, so that the client sends it again unchanged  

<details><summary>Answer</summary>

**A.** A key belongs to one request. The fingerprint tells a client bug from a retry. 📖 TODO 5.
</details>

**A16.** An order is refused because the SKU does not exist. Why is the key not stored?

A) The unique constraint only accepts successful orders  
B) The refusal already rolled back every other key as well  
C) Nothing changed, so the customer may correct it and retry  
D) Responses with a 4xx status are too large for the table  

<details><summary>Answer</summary>

**C.** A key is kept if and only if its effect is kept. 📖 `OneTransaction.RunAsync`.
</details>

**A17.** Why is the customer id part of the primary key of the key table?

A) PostgreSQL needs two columns for ON CONFLICT  
B) UUIDs collide often between different phones  
C) It keeps the orders sorted by customer on disk  
D) Guessing a key must not reveal a stranger's answer  

<details><summary>Answer</summary>

**D.** Two customers may also send the same key by accident. Each must get their own order. 📖 `Schema.cs`.
</details>

**A18.** The handler must also call a payment provider. Why is one database transaction no longer enough?

A) A rollback cannot take back the call  
B) The provider would see the uncommitted row  
C) PostgreSQL forbids HTTP inside a transaction  
D) The unique constraint ignores slow handlers  

<details><summary>Answer</summary>

**A.** The outside effect survives the rollback, and the transaction stays open while you wait. Commit the state step by step and pass a key on to the provider. 📖 ⚖️.
</details>

## Part B — From the 📚 links

**B1.** According to the Azure guidance, which versioning schemes are cache-friendly?

A) Version in a custom header  
B) All of them behave the same in a cache  
C) Version in the `Accept` media type  
D) Version in the URI or query string  

<details><summary>Answer</summary>

**D.** The same URI always refers to the same data; header and media type versions need extra logic in caches. 📖 [API design](https://learn.microsoft.com/en-us/azure/architecture/best-practices/api-design), *Media type versioning*.
</details>

**B2.** What does the Azure guidance say about not versioning at all?

A) It requires a new host name per release  
B) It works only together with HATEOAS links  
C) It is never acceptable for a web API  
D) It can be enough for some internal APIs  

<details><summary>Answer</summary>

**D.** Adding content is often harmless when clients ignore what they do not know. Removing and renaming is not. 📖 [API design](https://learn.microsoft.com/en-us/azure/architecture/best-practices/api-design), *No versioning*.
</details>

**B3.** Which method must be idempotent according to the Azure guidance?

A) PATCH  
B) PUT  
C) POST  
D) POST and PATCH  

<details><summary>Answer</summary>

**B.** Sending the same PUT again leaves the resource with the same values. POST and PATCH give no such guarantee. 📖 [API design](https://learn.microsoft.com/en-us/azure/architecture/best-practices/api-design), *PUT request*.
</details>

**B4.** In the IETF draft, which status fits a retry that arrives while the original request is still being processed?

A) 422  
B) 425  
C) 409  
D) 400  

<details><summary>Answer</summary>

**C.** 400 is for a missing key, 422 for a key reused with a different payload. 📖 [Idempotency-Key draft](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/), 2.7.
</details>

**B5.** What does the draft recommend against attackers who guess low-entropy keys?

A) Return 404 for all requests with an unknown key  
B) Accept every key only from one single IP address  
C) Look up the key together with client-specific data  
D) Encrypt every stored response with the key itself  

<details><summary>Answer</summary>

**C.** A composite lookup key keeps the cached answers of different clients apart. 📖 [Idempotency-Key draft](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/), 5.
</details>

**B6.** Stripe API v1: the first request with a key ended in a 500 after execution had begun. What does a retry with that key return?

A) The saved 500  
B) A new attempt  
C) A 422 error  
D) A 409 conflict  

<details><summary>Answer</summary>

**A.** Status and body are saved whatever the result. This lab decides differently, because a failure here rolls everything back. 📖 [Stripe](https://docs.stripe.com/api/idempotent_requests).
</details>

**B7.** How long does Stripe API v1 keep an idempotency key at least?

A) 30 days  
B) 24 hours  
C) 1 hour  
D) 7 days  

<details><summary>Answer</summary>

**B.** After removal the same key counts as a new request. 📖 [Stripe](https://docs.stripe.com/api/idempotent_requests).
</details>

**B8.** What does the `Deprecation` header change about the resource?

A) It becomes read-only for old clients  
B) Nothing: it still works as before  
C) It answers with status 410 from then on  
D) It redirects clients to the new version  

<details><summary>Answer</summary>

**B.** It is a hint about the life cycle. `Sunset` tells when the resource is expected to stop. 📖 [RFC 9745](https://www.rfc-editor.org/rfc/rfc9745.html), 5.
</details>

**B9.** How do the date formats of `Deprecation` and `Sunset` differ?

A) `Deprecation` is a structured date like `@1688169599`, `Sunset` an HTTP date  
B) `Deprecation` is an HTTP date, `Sunset` a structured date like `@1688169599`  
C) Both are structured dates, but `Sunset` must be later than `Deprecation`  
D) Both are HTTP dates, but only `Sunset` may lie in the future of the client  

<details><summary>Answer</summary>

**A.** The difference is historical. The sunset must not be earlier than the deprecation. 📖 [RFC 9745](https://www.rfc-editor.org/rfc/rfc9745.html), 2.1 and 4.
</details>

**B10.** Which member of a problem details object should a client use to recognise the kind of problem?

A) `instance`  
B) `type`  
C) `title`  
D) `detail`  

<details><summary>Answer</summary>

**B.** `title` is advisory text, and clients should not parse `detail`. 📖 [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457.html), 3.1.
</details>

**B11.** A client receives a problem details object with an extension member it does not know. What must it do?

A) Reject the response  
B) Fetch the `type` URI first  
C) Treat it as status 500  
D) Ignore the member  

<details><summary>Answer</summary>

**D.** That rule lets problem types grow without breaking clients. 📖 [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457.html), 3.2.
</details>

**B12.** What do you give up with keyset pagination, according to Markus Winand?

A) Using an index for the `ORDER BY` clause  
B) Reading the list while rows are inserted  
C) Jumping directly to an arbitrary page  
D) Sorting by more than one single column  

<details><summary>Answer</summary>

**C.** Fine for infinite scrolling; not for "go to page 57". 📖 [No offset](https://use-the-index-luke.com/no-offset).
</details>
