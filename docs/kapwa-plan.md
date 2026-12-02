# Kapwa: plan and phases

A self-hosted genealogy web app built around evidence. Agreed 2026-11-30 as revision 4, after three rounds of independent review. Revision 5, 2026-12-01, adds Phases 2b and 2c after the first browse of the two test entries, and Phase 2d from code review.

## Summary

Kapwa is a research tool first, built so others could adopt it later. Its core idea is keeping what records say (evidence) separate from what you believe (conclusions), so the app can be deep without being hard to start with. AI tools connect over MCP and can write directly. Trees can be shared and, if people disagree, copied and taken separate ways.

V1.0 has one user and is owner-only. Sharing arrives in V1.1.

## Accepted positions

These were considered and decided. They are not open questions.

- **Getting data in:** an agent driving a browser reads FamilySearch profiles and original record images and writes into Kapwa over MCP. This workflow is already in use and is the import path for V1.0. No GEDCOM import.
- **Living persons in V1.0:** agents and exports see living persons' data unredacted. The only user is the owner, authorising their own clients. Redaction ships in V1.1.
- **Simple keys:** one UUID per record plus a tree ID column, not composite keys.
- **Deliberate cuts from the schema:** time-bounded place names and parents, the civil versus church hierarchy split, calendar and dual-year parsing, template versions as database rows, evidence type (direct, indirect, negative), "searched, not found" claims, status on couple relationships, single-field revert, per-user competing conclusions.
- **No proposals or merge-back between trees.** Copy-to-split only.
- **The spec is expected to be wrong in places.** The first real records decide, not further review. Until the bulk load is finished, the schema can change freely by reset and reload.

## Decisions

### Evidence layer

1. **Repository:** where a source is held.
2. **Source:** a register, collection or publication. May be marked as derived from another source (register, microfilm, digital image, index).
3. **Citation:** one record entry within a source, for example folio 23v, entry 112. Locator fields: book, folio with recto or verso, entry number, film, image number, URL, access date. Images attach to the citation.
4. **Citation natural key:** required. Either the FamilySearch record identifier, or source plus film, image and entry. Loading the same entry twice updates it instead of duplicating it.
5. **Record-person:** a person as named in one citation, with the name as written. Left empty when the name was not transcribed from the record.
6. **Claim:** one thing the entry states. A type, the value, date and place as written, and participants.
7. **Claim participants:** each is a record-person with a role, the role as written, and a principal flag. A marriage claim has two principals plus witnesses and an officiant. A parent-child claim has two participants, parent and child.
8. **Shared vocabulary:** claim types and participant roles are the same lists used by facts and relationships, so a claim maps onto a conclusion without translation.
9. **Claim metadata:** informant, and information quality (primary, secondary, undetermined).

### Conclusion layer

10. **Person:** sex allows unknown and other. Living status is stored as living, deceased or unknown, and not enforced until V1.1.
11. **Fact:** a type, optional date, optional place, optional value, and participants. Covers births and marriages as well as occupation, title, residence and classification. Legitimacy is a fact on the child.
12. **Fact participants:** any number of persons, each with a role and the role as written. One principal, or two for couple facts.
13. **Relationship:** parent-child (birth, adopted, foster, step, guardian, unknown) with a status of proven, challenged or disproven; and couple, typed. Families are derived on export.
14. **Place:** a name and one parent. Facts also keep the place as written.
15. **Names:** the name as written, plus typed and ordered parts (given, surname prefix, paternal surname, maternal surname, and others) and a sort key. Type and position are independent.
16. **Dates:** original text, a sort date, and a qualifier (exact, about, before, after, between). A calendar field defaults to Gregorian. No other parsers.
17. **Order:** names, facts of the same type and relationships carry an order. First means preferred.

### Connecting the layers

18. **Identity link:** ties a record-person to a tree person, with confidence, reasoning, and a status of asserted or rejected. A record-person has at most one asserted link. Rejected links are kept.
19. **Support link:** ties a claim to the name, fact or relationship it bears on, with a stance (supports or contradicts) and a note.
20. **Consistency rule:** a support link is only valid if the claim's participants resolve, through their asserted identity links, to the persons on the conclusion. This is checked when the link is written. When an identity link is rejected or moved, the support links that depended on it are flagged for review in the same batch.
21. **Promote:** an operation that takes a claim and a target, either a new conclusion or an existing one. It resolves each participant through its asserted identity link, creates or reuses the fact or relationship, and writes the support link. It is refused if any participant lacks an asserted link.
22. **Unsourced conclusions are allowed,** created directly, and shown as unsourced.
23. **FamilySearch profile data** loads as unsourced conclusions carrying their FamilySearch IDs. Only historical records attached to a profile become citations with record-persons and claims.
24. **Origin flag:** rows created by simple mode or an agent fast path are marked. Editing a fact changes only the conclusion, never the claim. Fixing a transcription happens in the evidence view.

### Storage rules

25. **Keys:** UUIDv7 primary key and a tree ID column on every table. Copies get new IDs and keep an origin ID.
26. **Query filters:** two separate named filters, one for tree scope and one for soft delete. Only the soft-delete filter may ever be bypassed. A test fails if any table lacks either, or if any code path bypasses tree scope.
27. **External IDs:** one table (tree, record type, record ID, system, value), unique on tree, system and value among non-deleted rows.
28. **Source templates:** defined in code, each with a key and a schema version number. Field values are stored as JSON and validated server-side. Templates cover source-level and entry-level fields. Phase 2b reverses this decision.
29. **Soft delete everywhere.** An admin-only purge, run from the command line, hard-deletes a record and its media and blanks its audit values.
30. **Row versions:** every record has a version number that increments on each write.
31. **Users:** the user table exists from Phase 0 using the key type ASP.NET Core Identity will use, so audit rows need no remapping when sign-in arrives.

### Writes, audit, undo and merge

32. **Batch executor:** every multi-row write runs as a batch: one transaction, all or nothing, at most 200 operations, bound to one tree. Operations can refer to records created earlier in the same batch. Every tool that writes more than one row is a fixed batch built on this.
33. **Idempotency:** keys are scoped to user and client. The key, a request hash and the full response are stored in the same transaction as the write. A replay returns the stored response. The same key with a different payload is rejected.
34. **Audit table:** append-only. Each row has tree, actor, client, timestamp, operation type (create, update, delete, link, unlink, merge, revert), batch ID, the row's version after the change, and before and after values.
35. **Undo:** revert a whole batch, as a new compensating batch. Refused if any affected row's current version differs from the version that batch left it at, or if any live row outside the batch refers to a row the batch created.
36. **Merge:** an ordinary audited batch. It moves names, identity links, participants, relationships and external IDs to the surviving person, and soft-deletes the absorbed person with a pointer to the survivor.
   - Person-level fields: the survivor's values win.
   - Duplicate relationships and couple facts are collapsed, with their support links moved to the kept row.
   - Where one record-person has an asserted link to one person and a rejected link to the other, asserted wins and the conflict is flagged.
   - Two persons with a relationship to each other cannot be merged.
37. **Unmerge** is a revert of the merge batch. There is one undo mechanism.

### AI and MCP

38. **Writes:** agents write directly with the authorising user's permissions. Every write is audited with the client's identity.
39. **Scopes:** a client connected over OAuth acts with the authorising user's full permissions: V1.0 has no OAuth scopes and stores no grants. Consent and revocation happen in the identity provider. The provider checks who may connect only when a client first authorises, so taking that access away does not end a connection that already exists: cutting someone off means deactivating their account in the provider. What an agent may do without asking is set in the client. Per-client limits and a tree list are looked at again with sharing in V1.1.
40. **Not available over MCP:** purge, merge, membership, copy, export.
41. **Tools:** task-shaped, over the one service layer the REST API also uses. Who am I; create a tree; add or update a source bundle (source, citation, record-persons, claims); get a person with their evidence; create a conclusion; link record-persons to persons; promote a claim; search; find-or-create by external ID; walk ancestors or descendants; general batch write.
42. **Untrusted text:** free text taken from records is returned in clearly marked fields, since it can contain instructions aimed at the agent.
43. **Read path:** every read goes through one projection function. It is a pass-through in V1.0 and becomes the redaction layer in V1.1.
44. **Re-running a load:** a source bundle upserts against the citation's natural key, matching record-persons and claims by position in the bundle. Profile data matches on FamilySearch IDs. Rows the user has edited since are skipped, never re-created.

### Tokens and sign-in

45. **Personal access tokens:** a development stopgap, not part of V1.0. Until OAuth for MCP is built they are the only way into the MCP endpoint: stored hashed, shown once, with a recognisable prefix, an expiry and a read-only or read-write scope. They are removed, with the setup endpoint that issues the first one, once the MCP endpoint accepts the identity provider's tokens: in Phase 5 at the latest, or earlier through the side item after it.
46. **Endpoint rules:** the MCP endpoint accepts bearer tokens only. The REST API accepts the session cookie only.
47. **Sign-in:** ASP.NET Core Identity with upstream OIDC, Authentik on the first deployment, arriving with the first screens. An external account links to a user on the provider's subject alone, and a deployment has one identity provider: web sign-in and MCP use separate clients of it, whose issuers can differ, so both must be set to give a user the same subject. Cookie session with antiforgery tokens. Rate limiting arrives before V1.0. Local accounts are not in V1.0.
48. **OAuth for MCP:** the identity provider issues the tokens, Authentik on the first deployment, and Kapwa is only a resource server: it validates them and publishes protected-resource metadata, as Homestead, the owner's household document manager, does. The MCP client is one the operator registers with the provider in advance, separate from the web sign-in client: a public client using PKCE, since a secret entered into every MCP client would authenticate nothing. There is no dynamic client registration. A token is accepted only when its audience is that client's ID, so tokens meant for other apps are rejected. A token resolves to a user through its subject (decision 47), and the user is created on the first valid token: the provider decides who may get one. The client of a call is the token's client ID, stored as text. Audit rows and idempotency keys are scoped to it, so every session of one registered client shares a key space. MCP needs an identity provider: there is no other way in.

### Export, media, hosting

49. **Native export:** a full-fidelity JSON bundle with evidence and media.
50. **GEDCOM 7 export:** V1.1.
51. **Media:** local disk behind a storage interface. Served only through an authorising endpoint. File type checked by content, SVG and HTML refused, size caps, safe response headers. Agents send images inline. The server never fetches a URL on an agent's behalf.
52. **Stack:** ASP.NET Core, Postgres, Angular SPA.
53. **Hosting:** self-hosted, one container plus Postgres, several trees per instance.
54. **Licence and repo:** AGPL-3.0, public from the first commit, no tagged releases until V1.0.

## Phases

Phases 0 to 5 make up V1.0. Phase 6 is V1.1. Estimates are spare-time weeks at about 8 hours a week, from the last review, and are rough.

Ideation is an interview of the owner that settles a phase's open design questions before anything is planned or built. A phase that needs it says "Starts with ideation" and lists the questions it must settle, and its plan is written only once they are answered. Phases 2b and 2c start with ideation. No other phase does.

### Phase 0: Foundations (2 to 3 weeks)

- Name checks, timeboxed to an hour.
- Public repo with AGPL-3.0 and a pre-release README.
- API project, Postgres, Docker Compose.
- User and tree tables. A setup endpoint creates the first user and issues a personal access token.
- Audited write path with row versions, the batch executor and idempotency.
- Read projection as a pass-through. Named query filters and their test.
- Bare MCP endpoint with two tools: who am I, create a tree.

Done when: an integration test calls create-tree over MCP with a token and asserts the tree and its audit row, the same call without a token is refused, and replaying the call with the same idempotency key returns the original response without a second tree.

### Phase 1a: One baptism entry (3 to 4 weeks)

- Only the tables one baptism entry touches, across both layers and both link tables.
- Template fields stored as unvalidated JSON for now.
- Tools: add a source bundle, link record-persons, create a conclusion, promote a claim, get a person.
- Write down the claim and fact type vocabulary this entry needs.

Done when: one real baptism entry with godparents is loaded through MCP, and an integration test asserts that getting the child returns a baptism fact with godparents as participants, parent-child relationships backed by claims, and audit rows sharing batch IDs.

### Phase 1b: A harder entry, and the rest of the model (3 to 5 weeks)

- Remaining tables: places, full name parts, templates with validation, external IDs.
- Date parsing, tested against 30 date strings from your own records.
- Tools: search, find-or-create by external ID.
- Media upload and download.
- One-evening test: connect a hosted MCP client to Authentik and note what works. Covered by Homestead, where a hosted client has connected through Authentik since November 2026; it settled the OAuth route for Phase 5 (decision 48).

Done when: one marriage entry with both sets of parents, two witnesses and residence statements is loaded, the test asserts a single marriage fact with all participants and one unsourced conclusion shown as unsourced, and loading the same entry a second time creates no new rows.

### Phase 2: Read-only UI (5 to 7 weeks)

- Sign-in through SSO (single sign-on, through the identity provider of decision 47).
- Search, person page, citation page with image viewer, pedigree chart (ancestors only, four generations, click to re-root).
- All read-only.

Done when: signed in through SSO, you can browse both test entries, follow a person to their evidence and back, and have written down every modelling error you spot.

### Phase 2b: Model cleanup (not yet estimated)

Added on 2026-12-01, after the first browse of the two test entries. It comes before Phase 3 because every entry loaded under the old rules would have to be loaded again.

Starts with ideation, on at least the questions listed below.

- Remove source templates and their validated fields. In their place, a source and a citation each get one free-text notes box. Sources must not be tied to a kind of record, and the app only stores and displays the fields today. This reverses decision 28.
- Add claim types, with the fact types they map to, for things a record says about one person as of its date. The first candidates are age, marital status and occupation. Decision 11 already counts occupation as a fact; the vocabulary has no type for it yet. A type names the question (marital status), never one answer to it (widowed). No general type with a free-text label and value for now; perhaps later for edge cases.
- A stated age ends up backing the person's birth year. How is a question below.
- The person who wrote or reported an entry can be a linked person, not only text. How is a question below.
- Load the two test entries again under the new rules. What their template fields say about people (ages, civil status, the parents' residence) becomes claims. Details of the entry itself (fees, margin names, the struck-through printed number, index spellings, banns) and of the register (parish, province, diocese, item) go to the notes.
- In `docs/vocabulary.md`, rewrite both worked examples to match, and add the rule for recording "natural y vecino" (native and resident): two claims, a birth with a place and a residence.
- In `docs/modelling-errors.md`, log each error this phase fixes and mark it fixed, and update its introduction, which says the entries feed the review after Phase 1b. Its one entry today, that a support link cannot target a name, is a question below, and this phase closes it either way: marked fixed if name evidence is built, withdrawn if decision 19 changes.
- When this phase is planned, bring the rest of this document into line: rewrite decision 28, drop "template versions as database rows" from the deliberate cuts and "Source template editor" from Later, and amend every decision the answers below change.

Questions for the ideation:

- Which claim types make the first list? Two entries from one parish are a thin sample: check a death record, a census page and a civil birth first. Birth order ("el segundo" in the baptism entry) has no candidate type.
- For marital status and for each other new type: does it become a fact of its own?
- How does a stated age back a birth year? Today a claim can only back a fact of its own type (decisions 8, 20 and 21), so an age claim cannot back a birth fact. Who works out the year, the person loading the entry or the app?
- For each new type: is the value kept only as written, or also given a fixed value from a short list?
- What date does such a claim carry? A residence from the marriage entry shows today with no date. Proposed answer: the entry's date, unless the claim gives its own.
- How is the writer or reporter of an entry linked: as a new participant role on a claim, and on which claim? Are the writer and the informant one role or two? Does the informant text of decision 9 stay beside it?
- Can evidence be attached to a name? Decision 19 says a support link can bear on a name, and the code allows only facts and relationships. Two answers: build it, or remove "name" from decision 19. The link from a record's spelling to a person already shows which entry a spelling comes from: is that enough?

Done when: the two test entries are loaded again with no source template, template key or template field left in the code, the database or the MCP tools; their register and entry details show in the two notes boxes; the groom's birth year is backed by the marriage entry and no longer shown as unsourced; every claim type the ideation chose shows on the two entries' pages the way the ideation decided; decision 19, the code and the entry in `docs/modelling-errors.md` agree on whether a name can carry evidence; the baptism entry appears on the page of the priest who signed it; and `docs/vocabulary.md`, `docs/modelling-errors.md` and the decisions in this document match what was built.

### Phase 2c: Styled UI (not yet estimated)

Added on 2026-12-01. Phase 2 shipped the screens with plain CSS and no component library. It comes after Phase 2b so the citation page is styled once, in its new shape.

Starts with ideation, on at least the questions listed below.

- Style every screen with SpartanNG, a component library for Angular: the header, tree list, search, person page, citation page, image viewer, pedigree chart and signed-out page. This adds SpartanNG to the stack of decision 52.
- Search also finds a person by a spelling used in a linked record, such as "Molinsa" for Tomasa Molina. This changes the search the MCP `search` tool shares, so the README's description of it is updated too.
- Say relationships plainly. "child: Agustin Alagon" on Antonio's page reads as if Agustin were the child.
- Show labels in plain words, not stored terms such as `parent_child` and `paternal_surname`. The copyable record reference keeps its stored term, since it is pasted into the error log.
- A search in a tree that does not exist, or that the user cannot open, says "No such tree.", as the person and citation pages do for their own records. Today it says "The search failed. Try again.", and trying again cannot work.
- When the browser refuses to copy a record reference, the Copy button selects the text so it can be copied by hand. The app copies in a way browsers allow only over https or on localhost. First confirm that the button fails over plain http from another machine: this was raised in review and not verified. If it works there, drop this item.

Questions for the ideation:

- What should the app look like: colours, type, density, and light or dark?
- How is each screen laid out, the person page and the citation page above all?
- What plain word replaces each stored term, and how is each relationship phrased?

Done when: every screen listed above is styled with SpartanNG, a search for a record spelling opens the right person, Antonio's page says without ambiguity that Agustin is his father, a search in a missing tree says "No such tree.", over plain http from another machine the Copy button leaves the reference selected (or the item was dropped because the button works there), and no stored term shows on a page outside the record reference.

### Phase 2d: Sessions that survive a new container (not yet estimated)

Added on 2026-12-01, from code review. The API signs each sign-in cookie with secret keys (ASP.NET Core calls them data protection keys). It keeps them in a file inside its own container, outside the database. Restarting the container keeps them, but replacing it, as every upgrade does, signs everyone out, and no backup holds them.

No ideation: Homestead, the owner's other self-hosted app, already keeps these keys in its database, and Kapwa does the same. It can be done at any point before Phase 5.

- Keep the keys in the database, so they outlast the container and are backed up and restored with everything else.
- The table that holds them has no tree and no soft delete, like the sign-in tables: exempt it from both query filters (decision 26) and list it in the filter test.
- The keys are stored as they are, not encrypted, as in Homestead. Say in the README that the keys live in the database and that a database backup therefore holds keys that could forge a session, so it must be kept as safe as the database itself. The native export leaves them out.

Done when: a test signs in on a fresh database, finds a key stored in the database, and finds the session still accepted by a second copy of the API started on that database; under `docker compose` with the sign-in settings given, a signed-in browser is still signed in after `docker compose up --force-recreate`; and the README says where the keys live.

### Phase 3: Load real research (6 to 8 weeks)

- Backup script covering database and media, with a tested restore.
- Native JSON export.
- Walk ancestors and descendants, general batch write.
- Merge from the command line, batch revert.
- Load your research through the agent.
- Schema changes happen by migration or by reset and reload, never by editing rows. Once this phase is done, migrations only.

Done when: four generations of one line are loaded; re-running the load creates no duplicates; reverting a deliberately bad batch leaves live rows equal to the prior state, ignoring version and audit columns; a merge has been reverted; and a restore from backup has been verified.

### Phase 4a: Editing evidence and people (5 to 7 weeks)

- Evidence view: enter a citation, its record-persons and claims, link and promote.
- Person editing, including adding parents, spouses and children.
- Place editing.

Done when: you can enter a new record entry by hand from an image, link it, promote its claims, and add, edit and soft-delete a person.

### Phase 4b: Simple mode and history (4 to 6 weeks)

- Simple mode: add a fact and attach a source in one step.
- Family view.
- Audit history per record, with batch revert and merge in the UI.

Done when: you can add a sourced fact in one step and see the hidden rows it created in the evidence view, and revert a batch from the history screen.

### Phase 5: OAuth for MCP and V1.0 release (4 to 8 weeks)

- OAuth for MCP against Authentik (decision 48): build it, or if the side item below has built it against the dev provider, set it up and prove it on the real deployment.
- Remove personal access tokens and what hangs off them, as the side item lists, unless it has already done so.
- Rate limiting.
- Production container image, configuration reference, self-hosting guide including reverse proxy setup and the identity provider's settings.
- Tag V1.0.

Done when: a fresh install from the guide works on a clean machine, a hosted MCP client connects through Authentik and reads and writes as the signed-in user, a token issued for another app is rejected, and you have logged 10 research sessions with no database fixes.

### Side item: an identity provider in the dev stack, in place of personal access tokens

V1.0 work, not tied to a phase. It can be done at any point before Phase 5, which then keeps only setting OAuth up against Authentik.

- Add Keycloak to the Aspire AppHost, with a realm that holds a client for MCP and a second client standing in for another app, so the dev stack signs in the way a deployment does. Homestead's AppHost is the model.
- The MCP endpoint validates the provider's tokens and publishes protected-resource metadata, as decision 48 describes. The AppHost gives the API the provider's address and the expected audience.
- A token's subject is stored on the user, and the user is created on the first valid token.
- The client of a call becomes the token's client ID: the audit and idempotency client columns change to hold it.
- Remove personal access tokens and what hangs off them: the setup endpoint, the access token table, the scope on the actor, and the write check that refuses a read-only token. `who_am_i` returns the user and the client, without scopes.
- Tests that call the MCP endpoint use tokens signed by an issuer inside the test run. Service-level tests build the actor directly. The token, setup and read-only tests are deleted.
- `compose.yaml` starts no identity provider, so the README says a compose instance has no MCP access until the self-hosting guide in Phase 5 covers the provider.

Done when: under `aspire run`, an MCP client connects by signing in to Keycloak and reads and writes as that user, who did not exist before the first call; a call with no token, or with a token issued to the second client, is refused; no personal access token code or setup endpoint remains; and the test suite passes.

### Phase 6: V1.1 sharing (10 to 14 weeks)

- Membership, invitations and the owner, editor and viewer roles.
- Living-person redaction through the read projection, with one test per output.
- Copy-to-split, owner only.
- GEDCOM 7 export.
- S3-compatible storage.
- Decide whether clients need per-client limits or a tree list now that trees are shared (decision 39).

Done when: a viewer sees no living person's details in any output, an owner can copy a tree, and the GEDCOM file opens in another genealogy program.

### Later

Not ordered.

- Per-user competing conclusions
- Contributor role
- Proof summaries, evidence type, research log with negative searches
- Time-bounded places, church hierarchies, more calendars
- Source template editor
- GEDCOM import, native import, GEDCOM 5.5.1 export
- AI transcription tools, image region citations
- Conflict and duplicate detection, FamilySearch matching
- Timeline and map views, more charts
- DNA evidence
- Federation
- Local accounts, with first-admin bootstrap and lockout, for an instance with no identity provider

## When to review again

- After Phase 1b: a review of the real schema and code against the two loaded entries.
- Before Phase 3: a check of the batch, revert and merge implementation, since the bulk load depends on them.
- Before the instance is reachable from the internet in Phase 5: a security review of the running system.

## Open items

- **Claim and fact type vocabulary:** settled in Phase 1a and 1b against real entries, and reopened by Phase 2b: the first candidates are age, marital status and occupation, and a way to link the writer or reporter of an entry.
- **Federation design** is undecided.
- **GEDCOM 7 mapping notes** from review (family splitting when parent types differ, record-persons exported as source text, place as written in a note) are to be written up in Phase 6.
