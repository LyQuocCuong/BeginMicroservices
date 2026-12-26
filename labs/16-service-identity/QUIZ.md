# Lab 16 — Quiz (30 questions)

> Take it **after** finishing the lab and reading the 📚 links. Open it in **Markdown preview** so the answers stay hidden.
> **Part A** (18 questions): lab knowledge · **Part B** (12 questions): from the 📚 links, each with its source.
> Scoring: **≥ 25/30** pass · 20–24: reread what you missed · < 20: redo the lab.

## Part A — Lab knowledge

**A1.** Every token of the company has aud "shopflow", and every service accepts it. Notification is taken over. What can the attacker reach with its token?

A) Only the endpoints behind the gateway, because it checks the token  
B) Every endpoint that checks only signature, issuer, expiry and audience  
C) Only the endpoints that Notification calls in its normal daily work  
D) Nothing, because the token was issued to the client notification  

<details><summary>Answer</summary>

**B.** A shared audience makes one stolen token good for all services. 📖 README, Vì sao
</details>

**A2.** Payment gets a valid token whose aud is "ordering". What is the right answer?

A) 200, because issuer and signature are correct  
B) 404, so that the caller learns nothing at all  
C) 401, because the token was not made for Payment  
D) 403, because the scope for Payment is missing  

<details><summary>Answer</summary>

**C.** The wrong audience means the token is not accepted at all; 403 is for an accepted token without the permission. 📖 README, Vì sao
</details>

**A3.** Which claim tells Payment which SERVICE has asked, after a token exchange?

A) sub  
B) azp  
C) aud  
D) roles  

<details><summary>Answer</summary>

**B.** azp is the client the token was issued to, here ordering. sub is still the user. 📖 README, Vì sao
</details>

**A4.** Why does the refund endpoint require a scope AND a role?
.RequireScope("payments.refund").RequireUserRole("accountant")

A) The role is only a fallback for tokens that have no scope  
B) The scope is for users of the web site, the role for services  
C) Keycloak puts a role in the token only if a scope is asked for  
D) The scope limits the service, the role limits the person  

<details><summary>Answer</summary>

**D.** Two different questions; a refund needs a yes to both. 📖 README, bước 3 – 4
</details>

**A5.** Ordering asks for a payments.refund token with client credentials and calls the refund endpoint. What happens in this lab?

A) 200: the scope alone is enough for a trusted service  
B) 401: Keycloak never gives this scope to a service  
C) 503: client credentials cannot be used for a refund  
D) 403: the scope is there, but no person with the role  

<details><summary>Answer</summary>

**D.** Keycloak issues the token, Payment refuses it because there is no accountant behind it. 📖 README, bước 3 – 4
</details>

**A6.** What is wrong with this check?
policy.RequireClaim("scope", "payments.refund")

A) It fails as soon as the token carries two scopes  
B) It also accepts tokens of a different audience  
C) It ignores the scope if the user has a role  
D) It works only for tokens from client credentials  

<details><summary>Answer</summary>

**A.** scope is one string with spaces, so it has to be split. 📖 README, bước 3 – 4
</details>

**A7.** A colleague adds an endpoint and forgets every authorization call. What does the fallback policy of the lab do?

A) The endpoint answers 404 until a policy is set  
B) The endpoint asks for an authenticated user  
C) The endpoint asks for the scope of its neighbour  
D) The application refuses to start with an error  

<details><summary>Answer</summary>

**B.** Closed by default. It does not know the right scope, so the endpoint still needs its own policy. 📖 README, bước 2
</details>

**A8.** Why does the lab set ValidTypes to "at+jwt"?

A) ASP.NET Core cannot check the signature of a token without a known type  
B) Keycloak encrypts access tokens that have this type in the header  
C) Tokens of this type can be revoked before they expire  
D) An ID token has the same issuer and keys, but is no permission to call an API  

<details><summary>Answer</summary>

**D.** The type tells an access token from an ID token. 📖 README, bước 1
</details>

**A9.** You set ValidTypes = ["at+jwt"] and now every token from Keycloak gets 401. What is the likely reason?

A) The audience mapper of the client scope has been removed  
B) The client still issues tokens with the header type JWT  
C) The signing key was rotated twice within five minutes  
D) The tokens are signed with RS256 and not with ES256  

<details><summary>Answer</summary>

**B.** JWT is the default in Keycloak; at+jwt is a switch on each client. 📖 README, bước 1
</details>

**A10.** Why does TokenClient have two methods and no single GetTokenAsync that decides by itself?

A) Two methods let the cache keep the tokens of services for longer  
B) A wrong guess would silently use the service's own rights for a user  
C) Keycloak does not allow both grants for one and the same client  
D) The exchange needs another HttpClient with a different timeout  

<details><summary>Answer</summary>

**B.** That silent fallback is the confused deputy. The caller has to say on whose behalf it works. 📖 README, bước 5 – 6
</details>

**A11.** Ordering exchanges Nam's token with scope=payments.refund but without audience. What did Keycloak return in the lab?

A) A token with aud ordering, the same as before  
B) An error, because the audience parameter is mandatory  
C) A token with aud payment and also the old shopflow  
D) A token with aud payment only, taken from the scope  

<details><summary>Answer</summary>

**C.** Default scopes still add their audience. The audience parameter filters it out. 📖 README, bước 5 – 6
</details>

**A12.** Notification's token (scope orders.contact) is exchanged by Ordering for payments.refund. What is true?

A) Keycloak refuses, because the new scope was not in the old token  
B) Keycloak agrees, and Payment pays because the scope is correct  
C) Keycloak agrees, and Payment refuses because no person is behind it  
D) Keycloak refuses, because only tokens of users can be exchanged  

<details><summary>Answer</summary>

**C.** Asking for more scopes is allowed by default; a client policy can forbid it. 📖 README, bước 5 – 6
</details>

**A13.** An administrator ends Nam's session. His access token has four minutes left. What happens when he asks Ordering for a refund that needs a new exchange?

A) Ordering refuses the token, because its signature is now invalid  
B) Everything works, because nobody asks Keycloak about the session  
C) Payment refuses the exchanged token, because it has no session  
D) Ordering accepts the token, but Keycloak refuses the exchange  

<details><summary>Answer</summary>

**D.** Local validation does not see the ended session, the exchange does. 📖 README, bước 5 – 6
</details>

**A14.** Which key for the cache of exchanged tokens is right?

A) Hash of the user's token, audience and scope  
B) The user's token itself, followed by the scope  
C) Name of the calling service and the scope  
D) Audience and scope, because users share the service  

<details><summary>Answer</summary>

**A.** Everything the token depends on, and no usable token in dumps or logs. 📖 README, bước 7
</details>

**A15.** What did the measurement of the lab show about the price of token exchange?

A) Less than a millisecond for each exchange, so no cache is needed at all  
B) About a second for each exchange, so it fits only for jobs at night  
C) Several milliseconds for each call, with or without a cache in the service  
D) Several milliseconds for each exchange, and no visible cost once it is cached  

<details><summary>Answer</summary>

**D.** p50 6.5 – 11.4 ms with an exchange every time, 0.3 – 0.4 ms cached. 📖 README, Số đo
</details>

**A16.** The signing key is rotated twice within a minute. Why does Payment refuse good tokens for minutes after the second time?

A) It asks for new keys at most once in five minutes by default  
B) It keeps every refused token in a list for five minutes  
C) Keycloak publishes the second key only after five minutes  
D) The clock tolerance of five minutes hides the new key  

<details><summary>Answer</summary>

**A.** RefreshInterval protects Keycloak from junk tokens with unknown keys. Announce the new key first, use it later. 📖 README, Break 3
</details>

**A17.** Keycloak goes down while everything runs. What does the lab show?

A) All callers go on, because Ordering uses its own token  
B) All callers get 401, because no token can be checked  
C) Callers with a cached token go on, new callers get 503  
D) New callers go on, callers with a cached token get 503  

<details><summary>Answer</summary>

**C.** Checking needs only the public key; a new token needs Keycloak. 📖 README, Break 4
</details>

**A18.** Payment is started while Keycloak is down and gets a valid token. What does the caller see?

A) 401 after a few seconds, although the token is fine  
B) 200, because the keys were saved on disk before  
C) 503 with Retry-After, sent by the JwtBearer handler  
D) 403, because the roles cannot be looked up  

<details><summary>Answer</summary>

**A.** Without keys and issuer nothing can be accepted; the answer blames the token. 📖 README, Break 4
</details>

## Part B — From the 📚 links

**B1.** Service A sends a user's token to Keycloak for a standard exchange and is refused. The token was issued to the web client. What must be true of that token?

A) Its scope claim must contain token-exchange  
B) Its act claim must name service A as the actor  
C) Its azp claim must be equal to service A  
D) Its aud claim must contain service A too  

<details><summary>Answer</summary>

**D.** The requester must be in the audience of the subject token unless the token was issued to it. 📖 Configuring and using token exchange
</details>

**B2.** A token holds nested act claims: service B outside, service A inside. Which actor may an API use for its access decision?

A) Only service B, because it is named as the current actor  
B) Neither of them, because act is only meant for logs  
C) Only service A, because it started the call chain  
D) Both of them, because each one took part in the call  

<details><summary>Answer</summary>

**A.** Prior actors in nested act claims are information only. 📖 RFC 8693: OAuth 2.0 Token Exchange
</details>

**B3.** What separates delegation from impersonation in the token exchange specification?

A) With delegation the actor keeps its own identity next to the user's  
B) With delegation the new token always has fewer scopes than the old one  
C) With delegation the user must type a password again for every exchange  
D) With delegation the actor receives the user's token without any changes  

<details><summary>Answer</summary>

**A.** Under impersonation the acting party cannot be told apart from the user. 📖 RFC 8693: OAuth 2.0 Token Exchange
</details>

**B4.** According to the OAuth security best practice, when must a resource server check that a token was meant for it?

A) On the first request of a session, and then cache the result  
B) On every request, and it must refuse to serve a wrong token  
C) Only when the token arrives from outside the internal network  
D) Only when the token has more than one value in the aud claim  

<details><summary>Answer</summary>

**B.** Audience restriction works only if each resource server verifies it each time. 📖 RFC 9700: Best Current Practice for OAuth 2.0 Security
</details>

**B5.** Why must a resource server that follows the JWT access token profile check the typ header?

A) So that it knows which algorithm was used to sign the token  
B) So that it can tell a user token apart from a service token  
C) So that tokens from another issuer are rejected more quickly  
D) So that an ID token cannot be accepted as an access token  

<details><summary>Answer</summary>

**D.** ID tokens look similar and may be signed with the same keys; at+jwt makes the kind explicit. 📖 RFC 9068: JWT Profile for OAuth 2.0 Access Tokens
</details>

**B6.** In Keycloak an API uses only realm roles. How do you get this API into the aud claim of the tokens?

A) Send the client id of the API as the audience at every login  
B) Give each user a realm role that has the same name as the API  
C) Add an Audience mapper to a client scope that callers use  
D) Turn on the Audience Resolve mapper in the default roles scope  

<details><summary>Answer</summary>

**C.** Audience Resolve needs client roles; the Audience mapper adds the client regardless of roles. 📖 Keycloak Server Administration Guide
</details>

**B7.** How should you rotate a realm signing key without breaking tokens that are already in use?

A) Add a new key with higher priority and remove the old one later  
B) Delete the old key first and let the clients download the new one  
C) Disable the old key, restart Keycloak and then add the new key  
D) Change the priority of the old key so that it is generated again  

<details><summary>Answer</summary>

**A.** The old key still verifies existing tokens until these have been replaced. 📖 Keycloak Server Administration Guide
</details>

**B8.** You upgrade to Keycloak 26.8 and your own service account now gets 401 from the Admin REST API, although it has admin roles. What is missing?

A) A refresh token, which the admin API now asks for on each call  
B) The Full Scope Allowed switch, which adds all of the admin roles  
C) The kc-admin-api client scope, which adds the required audience  
D) The Standard Token Exchange switch on the admin-cli client  

<details><summary>Answer</summary>

**C.** The admin API now accepts only tokens that were issued for it. 📖 Keycloak Upgrading Guide
</details>

**B9.** An app sets a fallback policy that requires an authenticated user. An endpoint has [Authorize(Policy = "CanReserve")]. Which policy is applied?

A) Only the fallback policy, as it is the stricter one  
B) The fallback policy first, then CanReserve  
C) Only CanReserve, without the fallback policy  
D) The default policy and CanReserve together  

<details><summary>Answer</summary>

**C.** The fallback policy is used only when the endpoint metadata produces no policy, and it is never combined with a named one. 📖 Policy-based authorization in ASP.NET Core
</details>

**B10.** Service A needs data from service B for the signed-in user. What drawback does Microsoft name for using client credentials here?

A) Service B cannot validate the token without a call to the provider  
B) Service A gets full application access instead of the user's rights  
C) Service B must accept tokens from more than one issuer at a time  
D) Service A must store the password of the user to renew its token  

<details><summary>Answer</summary>

**B.** It is easy to implement, but the token is not a delegated user token. 📖 Configure JWT bearer authentication in ASP.NET Core
</details>

**B11.** Forwarding the user's token fails because service C is not in its audience. What does OWASP advise against?

A) Widening the token's audience only to make forwarding work  
B) Exchanging the token for one that is meant for service C  
C) Authenticating service B separately when it calls service C  
D) Having service C validate the token and authorize the call itself  

<details><summary>Answer</summary>

**A.** A wider audience gives a leaked token more places where it works. 📖 Identity Propagation Patterns Cheat Sheet
</details>

**B12.** You turn on SASL/OAUTHBEARER in Kafka with its default implementation. Why is this not enough for production?

A) It works only while the authorizer is turned off on the brokers  
B) It creates and accepts JSON Web Tokens that are not secured  
C) It accepts tokens from clients but not between two brokers  
D) It checks the token but does not set a principal for the ACLs  

<details><summary>Answer</summary>

**B.** For production you configure real validation: JWKS endpoint, expected issuer and expected audience. 📖 Apache Kafka: Authentication using SASL
</details>
