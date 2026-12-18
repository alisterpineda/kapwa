# Kapwa: plan and phases

A self-hosted genealogy web app built around evidence. This document holds the design as it stands and the phases still ahead; earlier versions are in git.

## Summary

Kapwa is a research tool first, built so others could adopt it later. Its core idea is that everything you believe about a person cites the citation it rests on, with the record's own words, and that each citation keeps its own list of the people it names, whether or not they are in the tree. AI tools connect over MCP and can write directly. An instance holds one tree, and sharing it arrives in V1.1.

V1.0 has roles (admin, editor and viewer), an admin switch that lets visitors read the tree without signing in, and an admin setting for how living people show to visitors and to viewers, but no invitations or membership. Those arrive in V1.1.

## Accepted positions

These were considered and decided. They are not open questions.

- **Getting data in:** an agent driving a browser reads FamilySearch profiles and original record images and writes into Kapwa over MCP. This workflow is already in use and is the import path for V1.0. No GEDCOM import. Loading is not a phase: the owner loads research alongside development.
- **Living persons in V1.0:** whether a person is living, deceased or of unknown status is derived from their own facts (decision 10). Editors and admins see living persons' data unredacted. Viewers, and with public access on any visitor, see living persons, and those of unknown status with them, as the admin sets for that audience on the Access page: visible, masked or hidden. An agent sees what the user it acts for would see.
- **Simple keys:** one UUID per record, not composite keys.
- **No claim layer:** decided after browsing the two test citations. A record's statements are not stored a second time as claims to be promoted. Dropped with it: record-persons, match confidence and reasoning, support links, the promote operation, the informant text and information quality. For one researcher the layer added little, and what only it could do concerned people outside the tree, which the citation's list of names covers (decision 5).
- **Deliberate cuts from the schema:** time-bounded place names and parents, the civil versus church hierarchy split, calendar and dual-year parsing, source templates, evidence type (direct, indirect, negative), a record of searches that found nothing, single-field revert, per-user competing facts and relationships.
- **One tree per instance:** The tree is not a record and has no ID or name, and a second tree is a second instance. Several trees per instance with copy-to-split are on the Later list, still with no proposals or merge-back.
- **Holdings, not derived sources:** a source lists the repositories that hold it, and no source is marked as derived from another. One register seen through one or more copies is one source, and each citation lists the copies that were read, each pointing to one of the source's holdings with its own place in that copy and link, and the images are the citation's, each naming the copy it was taken from when that is known. A second way to say "copy of" would have been used inconsistently. A holding can carry a URL that links to the repository's copy of the source, such as its catalogue entry there; the URL is on the holding and not on the source, because a URL points at one repository's copy.
- **Fact and relationship, no umbrella word:** screens, tools, docs and code say fact and relationship. No one word, such as conclusion, covers both, and each MCP tool works on one kind and takes only that kind's values.
- **The spec is expected to be wrong in places.** The first real records decide, not further review. Every schema change ships as a migration that carries the loaded data forward, so a change never costs a reload. Migrations start from the baseline migration `Initial`: a database created by a build from before that baseline must be dropped and recreated.

## Decisions

Decision numbers are not reused, so a gap is a decision since removed.

### Sources and citations

1. **Repository:** where a source is held: an archive, church, library or website. It has a name, an optional URL for its own website and one free-text notes box, and is unique by name. It can be renamed, and deleted when no source lists it.
2. **Source:** a register, collection or publication. It lists the repositories that hold it, each through a holding with one free-text note and an optional URL; a transcription or abstract is its own source and says so in its notes. It has one free-text notes box and is not tied to a kind of record. It has an optional date, as a fact's date is stored, for when the records in it were made: it may be a span (`bet … and …`), and it is never the year of publication.
3. **Citation:** one item within a source, for example `f. 23v, no. 112`. It keeps where the entry sits in the original as one optional free-text line ("Where in the source", `locator`, up to 512 characters), describing the register itself regardless of which copy was read. It lists any number of copies (decision 61), one per repository whose copy of the entry was read. Its images are its own (decision 51), each optionally naming the copy it was taken from. It has an optional normalised date of its own (decision 60), the date the record was made. It has one free-text notes box, for what the citation says that no fact holds: fees, margin names, banns, index spellings, birth order, when a copy was consulted and transcription notes.
4. **A citation loaded twice:** a citation can be saved with no key at all and carries no external ID. `add_citation` only creates: it is refused with `citation_exists`, and writes nothing, when a live citation has a live copy whose trimmed, case-sensitive link equals the trimmed link of one of the call's copies, whatever that citation's "where in the source" or source; the refusal names that citation's ID. A call with no copy link always creates a new citation.
5. **Citation names:** each citation lists the people it names. A name has the spelling as written, free-text notes, and an optional link to a tree person. The notes say first who the person is in the record, in the loader's words, then what else the record says of them, its words in quotes (Godfather. "padrino"; Groom's father. "del Barrio de Jandig"). A name has an optional role, `godparent`, `witness`, `officiant` or `other`, left empty for the principals and their parents, which the Associations section reads. The role is an index beside the notes, which keep the record's words whole. The people of a citation can be in the tree but need not be.

<!-- Ends the list, so the next number is shown as written. -->

59. **Holdings and repository pages:** a holding is one source held at one repository, with a note saying what is held there (the original register, a film, a digital copy) and an optional URL that links to that repository's copy of the source. A holding holds no files: a source's files are the source's, each listing the holdings it came from (decision 51), and removing a holding takes it off those lists and leaves the files. A repository has an optional URL of its own, for its website. Neither URL is checked for its form or fetched, and one that does not start with `http://` or `https://` is shown as plain text, not as a link. A source has any number of holdings, and lists a repository once. A source can be created without a citation, to set up a register with its notes and holdings first. A bundle gives a source's holdings by repository name: a name reuses the repository with exactly that name or creates one; a repository a bundle creates has no URL until one is set afterwards. In the browser a holding is added, changed and removed on its source's page, one at a time in the Held at list: Add opens a dialog for its repository, found or new, its note and its link, and each holding's menu has Edit, which changes its note and link but never its repository, and Remove, which asks nothing and is refused while a citation's copy names the holding; the citation page adds one only by naming a new repository in a copy row (decision 61) and never removes one. Repositories have a list and, each, a page showing the sources that list it, where the repository is renamed and, when no source lists it, deleted. A repository cannot take the name of another. The citation page lists the citation's copies under its source's title, each with its repository and its copy's link, or its holding's link when the copy has none, and nothing is copied onto the citation.
60. **The record date:** a citation has an optional normalised date, the date the record was made, parsed as a fact's date is (with no separate date as written). A source has an optional date of the same shape, for when the records in it were made, and keeps no date as written. A citation with no normalised date of its own takes its source's. The record date is worked out in one place, and every read that shows a citation's date uses it, so a state never shows a date on one page and none on another. A person's page shows each state fact on its own line, as of its own date or else the record dates of its citations.
61. **Citation copies:** a copy joins a citation to one of its source's holdings (`CitationHolding`, record type `citation_holding`, unique per citation and holding while live). On screen it is a row of the citation's Repositories list; a citation has any number of copies, at most one per repository. Each copy has an optional "Where in this copy" line (up to 512 characters, such as film and image number) and an optional link (up to 512 characters: the record's own page where the repository has one, otherwise the image or catalogue page), with no external ID of its own. Naming a repository that does not exist or that the source does not yet hold creates the repository and holding in the same batch. A holding that a live copy uses cannot be removed (`holding_in_use`). Images are the citation's, and one may name a copy as the copy it was taken from (decision 51); removing a copy clears it from those images in the same batch, and they stay on the citation. A source's citations read in register order: by record date, then by the natural order of "where in the source" (runs of digits compared as numbers), then oldest first. In the browser, "Save and start the next citation" carries "where in the source" with its last run of digits raised by one (keeping its width, or unchanged if it has no digits) and carries the repository rows with their "where in this copy" without their links.

### What you believe

<!-- Ends the list, so the next number is shown as written. -->

10. **Person:** sex allows unknown and other. A person carries one free-text notes box for what is known or still to find about them as a whole, while the reasoning behind one fact or relationship goes in that fact's or relationship's notes. Whether a person is living is not stored but derived from their own facts, those in which they take any role but parent: they are deceased when one is a death or a burial, otherwise deceased when the latest dated birth or baptism is more than 110 years before today (a date given only as after counts for nothing), and living when that date is more recent. A person with none of these has the status unknown, since nothing says either way: editors and admins see it as unknown, filter and count it apart, and the masking layer treats the person as living, so that someone entered with only a name is never shown in full by accident.
11. **Fact:** a type, optional date, optional place, optional value, and participants. Covers births, baptisms, marriages, deaths and burials as well as occupation, title, residence and classification. Legitimacy is not a fact type; notable cases (*hijo natural*, *expósito*, *legitimado*, or conflicting records) belong in birth/baptism, relationship, or citation notes. Marital status is not a built-in fact type either: it follows from relationship and life events (`marriage`, the events that end a couple, `separation`, `divorce` and `annulment`, and spouse `death`), keeping the record's own word in the citation name's notes, turning *casado*/*casada* or *viudo*/*viuda* clues on non-marriage records into `marriage` and `death` facts, and *divorciado*/*divorciada*, *separado*/*separada* or an annulled marriage into a `divorce`, `separation` or `annulment` fact, dated `before` the record date when the record names the spouse (otherwise into a line in the citation's notes, since a couple fact always has two people and an unnamed spouse is never inferred from the tree), and recording conflicting statuses in citation notes. Each type is marked as an event, which happens on a date, or a state, which a citation observes on that citation's date. Occupation is free text. A stated cause of death is the death fact's value. A type names the question (occupation), never one answer to it (farmer). Fact types follow records and the practice of genealogy apps, not GEDCOM, which stays an export target (decision 50). Age is not a type (decision 55). A fact carries one free-text notes box for the reasoning behind it.
12. **Fact participants:** only the persons the fact is about, each with a role and the role as written: one person, or two for a couple type (marriage, engagement, intention to marry, separation, divorce, annulment or partnership), each in the type's role, `spouse` or `partner`. There is no principal flag, since everyone on a fact is a principal. Godparents, witnesses, officiants and the person who wrote the citation are on the citation's list of names (decision 5), not on the fact, and carry a role on their citation name, and no role is added for the person who wrote or reported a citation.
13. **Relationship:** parent-child (birth, adopted, foster, step, guardian, unknown) with an optional status: `challenged` for a tie in doubt, `disproven` for one shown wrong, and none for the rest. There is no `proven` status, on purpose: given to every new tie, it would claim a proof that an uncited tie does not have, and a tie's citations already show what it rests on. A disproven tie stays on record with its citations and notes, so it is not added again, but no tree, ancestor or descendant walk, sibling or co-parent read follows it. Relationships are parent-child only: a person's spouses and partners are read from their couple facts (marriage, partnership and the facts that end a couple), and the co-parents of their children from the children they share. A person's couples are worked out when they are read and never stored. Each fact type says whether a fact of it begins a couple (marriage, partnership), ends one (separation, divorce, annulment) or neither. A person's facts of those types with the same other person fold into one couple until a divorce or an annulment, after which a later beginning starts a new couple; a separation closes nothing, and an undated fact sits in the earliest couple of its pair. Ties outside the family, such as a friend, a neighbour, an employer or an enslaver, are association records between two people, never relationships. A parent-child relationship says the parent stood as parent to the child, and its type says how. The Tree view, on both its ancestors and descendants sides, and any other walk of ancestors or descendants, follows `birth` first, then `adopted`, then `unknown`, using the order only within one type, and never follows `step`, `foster` or `guardian`. The Tree view draws a person as an hourglass, their ancestors to the right and their descendants to the left, and keeps the branches opened beyond the first ones in the URL, as the person IDs in `up` and `down`, so a reload, the back button and a shared link show the same tree. A relationship carries one free-text notes box for the reasoning behind it. Families are derived on export.
14. **Place:** a main name, alternative names with no dates, one parent and free-text notes. Every name is matched the same way, in search and in path matching, and a place reached through an alternative name still shows its main name, with "also written …". A place is soft-deleted, with its alternative names, only while no live fact or child place points at it. A duplicate place is merged into the one that stays: its facts, child places and alternative names move there, its main name joins that place's alternative names unless the place has it, its notes are added after that place's notes (the merge is refused when together they would be too long), the place that stays keeps its own name and parent, and the merged place is soft-deleted with a pointer to it. A read of a merged place's ID answers with the place it leads to, and a write naming it is refused with `place_merged`, giving the ID to use. Dated names, dated parents, a place type and coordinates are on the Later list.
15. **Names:** the name as written, plus typed and ordered parts (given, surname prefix, paternal surname, maternal surname, and others) and a sort key. Type and position are independent.
16. **Dates:** original text, a sort date, and a qualifier (exact, about, before, after, between). A calendar field defaults to Gregorian. No other parsers.
17. **Order:** names, facts of the same type and relationships carry an order. First means preferred.

### Citing sources

18. **Linking a name:** a citation name's link to a tree person (decision 5) is either set or not. It has no confidence, reasoning or status, and no kept history beyond the audit table. A person's page lists the citations that name them, with each citation's spelling and notes.
19. **Citation link:** ties a fact or relationship to a citation it rests on. It carries no words of its own: the citation is one entry with its image, what it says that no fact holds goes in its notes (decision 3), and the reasoning behind a fact or relationship, including which words it rests on, goes in that fact's or relationship's notes. A citation cites a fact or a relationship at most once, and a second link to the same one is refused. It has no stance: a record that disagrees is a second fact citing it, ordered after the preferred one (decision 17). A record that names a different parent is likewise a second relationship citing it, and the status of decision 13 says which one you hold. A record that gives a different marriage is a second marriage fact. A name does not cite a citation, since the linked citation name already shows which citation spells a person which way. When a name's link turns out wrong, the facts and relationships that cite that citation are fixed by hand.

<!-- Ends the list, so the next number is shown as written. -->

22. **Unsourced facts and relationships are allowed.** A fact or relationship with no citation link is shown as unsourced.
23. **FamilySearch profile data** is loaded as unsourced persons, facts and relationships, the persons carrying their FamilySearch IDs. Historical records attached to a profile become citations with their names, and the facts they state cite them.

### Loading a citation

55. **A stated age backs a birth year.** An age is never stored as a fact or a value. Whoever loads the citation subtracts it from the year of the citation's record date and writes or reuses a birth fact dated "about" that year, citing the citation, with the age in the citation's notes, where a later record's age cannot be lost to the birth fact's notes already written. The app computes nothing. When the person already has a birth fact whose date does not disagree with that year, the citation link is added to it and its date is left alone.
56. **The date of a state.** An occupation or residence fact keeps a date only when the record gives one of its own. Otherwise it has no date, and reads as of the record dates of the citations it cites. A state is one fact, and each record that states it cites it, so the same state stated by two records is one fact with two citation links. A different value or place is a new fact.
57. **An agent's default for a citation's people.** Every name goes on the citation's list. The people the facts and relationships are about are linked, and created if missing. Others are linked only when a clear match is already in the tree. When the agent cannot tell whether a name is someone already in the tree, it leaves the name unlinked, writes no facts or relationships for that person, and says so in the citation's notes. By hand, anyone can be linked or added.
58. **One fact or relationship, many citations.** When a citation states something the tree already holds, loading it adds a citation link to the existing row and creates nothing: a relationship between the same two people, or an event fact (birth, baptism, marriage, death, burial) whose date and place do not disagree. Two citations that name Agustin as Antonio's father give one relationship citing both. The loader points at the fact to reuse, which fills what that fact leaves blank and changes nothing else. The server reuses a relationship of the same kind between the same two people on its own. A state the tree already holds for the person with the same value and place is cited the same way.

### Storage rules

<!-- Ends the list, so the next number is shown as written. -->

25. **Keys:** a UUIDv7 primary key on every table.
26. **Query filters:** one named query filter, for soft delete, which may be bypassed where a read needs deleted rows. A test fails if any record table lacks it.
27. **External IDs:** one table (person ID, system, value), its person ID a foreign key to the person, unique on system and value among non-deleted rows. A FamilySearch value is a tree person ID as FamilySearch writes it (`LZ6M-QX4`), never a link. Only persons carry them (citations carry no external ID and match by copy links instead). A person's page lists them in the rail, where an editor adds, changes and removes them; agents do the same with `create_external_id`, `update_external_id` and `delete_external_id`.

<!-- Ends the list, so the next number is shown as written. -->

29. **Soft delete everywhere.** An admin-only purge, run from the command line, hard-deletes a record and its media and blanks its audit values. The same bytes can be kept under several records, so before it deletes a stored file it counts the references to it across source files, citation images and person photos, and deletes it only when none is left; a photo whose original is purged stays, as it does when the original is removed. The browser reaches soft delete for a person, a person's name, a fact, a relationship, a citation link, a citation name, a holding and a repository no source lists.
30. **Row versions:** every record has a version number that increments on each write.
31. **Users:** the user table uses the key type ASP.NET Core Identity uses, so audit rows need no remapping.

### Writes, audit, undo and merge

32. **Write run:** every write runs in one transaction, all or nothing, under one write lock that every write takes, so writes run one at a time. Services write records directly; there is no operation language and no cap on the size of a write. Its audit rows share a batch ID.
33. **Repeated calls:** there are no idempotency keys. A repeated call finds again what the tree already holds: a bundle's repositories by exact name, a person by an external ID, a citation name already linked to that person, a citation image whose bytes its citation already holds, and a source file whose bytes its source already holds, a photo's original included, which adds the holding it was sent from to that file's list when the file does not list it yet. An `add_citation` call with a copy link already loaded is refused (decision 4). What it cannot find it writes again: an `add_citation` call none of whose copies has a link, with everything it creates (its source when given as new, its copies, names, people, facts and relationships), and whatever the create tools and `create_place_path` create. The duplicate is removed by reverting its batch.
34. **Audit table:** append-only. Each row has actor, client, timestamp, operation type (create, update, delete, link, unlink, merge, revert), batch ID, the row's version after the change, and before and after values. The rows are written from the change tracker as each write is saved, and their before and after values hold every column of the row.
35. **Undo:** revert a whole batch, as a new compensating batch. Refused if any affected row's current version differs from the version that batch left it at, or if any live row outside the batch refers to a row the batch created.
36. **Merge:** an ordinary audited batch. It moves names, citation-name links, participants, relationships and external IDs to the surviving person, and soft-deletes the absorbed person with a pointer to the survivor.
   - Person-level fields: the survivor's values win.
   - Photo: the survivor keeps their own, and takes the absorbed person's when they have none.
   - Duplicate relationships, and marriage facts that record the same ceremony, are collapsed, with their citation links moved to the kept row. A couple may have several marriages, so two marriages of one pair are not duplicates by that alone.
   - Two persons with a relationship to each other cannot be merged.
37. **Unmerge** is a revert of the merge batch. There is one undo mechanism.

### AI and MCP

38. **Writes:** agents write directly with the authorising user's permissions. Every write is audited with the client's identity.
39. **Scopes:** a client connected over OAuth acts with the authorising user's permissions, which their role limits: V1.0 has no OAuth scopes and stores no grants. Consent and revocation happen in the identity provider. The provider checks who may connect only when a client first authorises, so taking that access away does not end a connection that already exists: cutting someone off means deactivating their account in the provider. What an agent may do without asking is set in the client. Per-client limits are looked at again with sharing in V1.1. Until then a user's role limits what their clients can do: a viewer's client gets only the read tools, and public access never opens MCP.
40. **Not available over MCP:** purge, merge, membership, copy, export, and setting a person's photo, since only the browser frames one; `get_person` reports a photo's details, and no tool returns its bytes.
41. **Tools:** task-shaped, over the one service layer the REST API also uses, twenty-eight of them: who am I; add a citation (the source, new or by ID, the citation with its copies, its names, and the facts and relationships it states, each cited); get a citation; update a citation (changing only what the call names, by ID: its own values, copies, names and their links to persons, facts and relationships added, and citation links removed); create a person, a fact, a parent-child relationship or a place, each with its own tool; update a person's or place's notes, or a fact's or relationship's own values, by ID, each with its own tool; delete a fact or a relationship that no citation cites, each with its own tool; create, update and delete an association; create, update and delete an external ID; create a place path (a chain of places, parent first, in one batch); get a person with their evidence; get a place with the facts at it; get a source; search; attach media; create a media upload (an address that stores one image sent to it); get media. Walking ancestors or descendants (by the rule of decision 13) comes later.
42. **Untrusted text:** free text taken from records is returned in clearly marked fields, since it can contain instructions aimed at the agent.
43. **Read path:** every read goes through one projection function, the masking layer for living people. It knows the reader's audience (visitors, viewers, or editors and admins, who see everything) and the Access page's settings for it, masks a living person's name and leaves out what those settings withhold, and withholds a whole view, such as a hidden person's page or a file the audience may not see. Leaving hidden people out of lists, charts and search, cutting the chart branches reached only through them, and matching search only on the name as shown happen in the services' queries, since they come before the projection runs.
44. **A citation is loaded once:** a second `add_citation` with a copy link already loaded is refused (decision 4). A loaded citation is corrected with `update_citation`, which changes only what the call names and never rewrites a fact or relationship the citation already cites, and its facts and relationships are corrected with `update_fact` and `update_relationship`, which change the values given and empties those named in `clear`. A citation link removed with its fact or relationship deletes that fact or relationship only when no other citation cites it (`cited_elsewhere` otherwise), and `delete_fact` and `delete_relationship` delete a fact or relationship only while no citation cites it (`record_in_use` otherwise). Profile data matches on FamilySearch IDs.

### Tokens and sign-in

45. **Signing in for MCP:** the MCP endpoint accepts OAuth 2.1 bearer tokens from the identity provider (decision 48). There are no personal access tokens, no setup endpoint that issues one and no read-only scope: a user's role limits what their client can do (decision 39).
46. **Endpoint rules:** the MCP endpoint accepts bearer tokens only. The REST API accepts the session cookie only.
47. **Sign-in:** ASP.NET Core Identity with upstream OIDC, Authentik on the first deployment. An external account links to a user on the provider's subject alone, and a deployment has one identity provider: web sign-in and MCP use separate clients of it, whose issuers can differ, so both must be set to give a user the same subject. Cookie session with antiforgery tokens. Requests are rate limited per signed-in user and per client address, as `docs/reverse-proxy.md` describes. Local accounts are not in V1.0.
48. **OAuth for MCP:** the identity provider issues the tokens, Authentik on the first deployment, and Kapwa is only a resource server: it validates them and publishes protected-resource metadata, as Homestead, the owner's household document manager, does. The MCP client is one the operator registers with the provider in advance, separate from the web sign-in client: a public client using PKCE, since a secret entered into every MCP client would authenticate nothing. There is no dynamic client registration. A token is accepted only when its audience is that client's ID, so tokens meant for other apps are rejected. A token resolves to a user through its subject (decision 47), and the user is created on the first valid token: the provider decides who may get one. The client of a call is the token's client ID, stored as text. Audit rows are scoped to it. MCP needs an identity provider: there is no other way in.

### Export, media, hosting

49. **Native export:** a full-fidelity streamed ZIP with the evidence as JSON, and media. An export may leave out source files, which can be very large; citation images and person photos always go in, so a photo's "taken from" may name a source file the export left out.
50. **GEDCOM 7 export:** V1.1.
51. **Media:** local disk behind a storage interface, each stored file named by its SHA-256. Served only through an authorising endpoint. Media is kept in three places. A source file is on a source and lists the holdings it came from, possibly none (`SourceFileHolding`): any type, read from its bytes, up to the operator's `Media:MaxHoldingFileBytes` (4 GiB by default), streamed to disk and hashed as it arrives, kept with its original file name and a name of its own that starts as that file name and can be changed, with optional notes, deduplicated per source and SHA-256, and served as a download with safe headers unless it is a JPEG, PNG or WebP. A citation image is a record of its own (`CitationImage`) on a citation, and may name one of that citation's copies (`CitationHolding`) as the copy it was taken from: JPEG, PNG or WebP, checked by content, at most 10 MiB, kept with its original file name and a name that can be changed, and deduplicated per citation and SHA-256. A person's photo is on the person: one square JPEG of at most 1024 pixels a side and 2 MiB, cropped in the browser and checked by the server, served at an address that carries its key, with a link to the one source file or citation image it was taken from and the frame's position on it; removing that original leaves the photo. `/api/media/{id}` and `get_media` answer for a source file and a citation image alike, by ID. Source files are uploaded in the browser only, on the source page or as the original of a photo, and are listed together, across all sources, on the Files page. An agent sends a citation image to an upload address it asks for over MCP (`create_media_upload`): a secret address, kept in memory, that needs no sign-in, works for ten minutes, stores one image under the user who asked for it, and keeps the bytes out of the agent's conversation; an image of a few kilobytes may go inline instead. The server never fetches a URL on an agent's behalf. The files sit under one data root, `Storage:Path`, which holds a `media` folder and a `cache` folder, each movable with `Storage:MediaPath` or `Storage:CachePath`, created and write-tested at startup and never overlapping. A stored file is kept at `media/ab/<sha256>`, in a subfolder named by its hash's first two characters, with no extension, its type staying in the database; removing a file leaves its bytes. A JPEG, PNG or WebP source file or citation image has a `small` WebP thumbnail, 320 pixels on its longer edge, made on the server when first asked for, kept at `cache/thumbnails/ab/<sha256>-small.webp` and cached by the browser as immutable, since the bytes behind a media ID never change. The cache is never pruned and can be deleted at any time.
52. **Stack:** ASP.NET Core, Postgres, Angular SPA styled with SpartanNG on Tailwind CSS.
53. **Hosting:** self-hosted, one container plus Postgres, one tree per instance.
54. **Licence and repo:** AGPL-3.0, public from the first commit, no tagged releases until V1.0.

## Phases

The design above is built, apart from what the phases below deliver. What remains for V1.0 is Phases 4a, 4b and 5, and Phase 6 is V1.1. Estimates are spare-time weeks at about 8 hours a week, and are rough.

Ideation is an interview of the owner that settles a phase's open design questions before anything is planned or built. A phase that needs it says "Starts with ideation" and lists the questions it must settle, and its plan is written only once they are answered. Phase 4a starts with one. No other phase does.

### Phase 4a: Tools for loading and undoing (not yet estimated)

This phase keeps the tools that serve the owner's loading of research: one more for the agent, and the means to revert a bad batch and to fold duplicate people together. Merge and revert are built in the browser from the start, with no command-line version first.

- Walk ancestors and descendants.
- Merge in the browser (decision 36): from a person's page, merge that person into another.
- Batch revert in the browser (decision 35): a page that lists the batches, newest first, with what each wrote and an action to revert it. Reverting a merge's batch is the unmerge (decision 37). The merge batches to revert include place merges, each a fact, child place or name moved by its own operation and the merged place's row audited as a merge.

Starts with ideation, on at least the questions listed below. Decisions 35 and 37 define revert only in outline, and the items above and the done-when below stand until the ideation rewrites them.

Questions for the ideation:

- Should loading one citation be undoable as one thing? It takes several batches (a person or place created first, then the bundle), and nothing stored ties them together, so reverting the bundle's batch leaves those people and places behind.
- A batch cannot be reverted once a later one changes its rows or points at what it created (decision 35), so in practice batches are reverted newest first. Is that enough, and what does a refusal tell the user about what is in the way?
- Does reverting a create soft-delete the row or remove it?
- After a revert, what does loading the citation again do: bring the reverted rows back, or write new ones?
- Does a revert remove media the batch attached, citation images and source files alike?
- Can a revert itself be reverted?
- Where is a revert started from: the batches page above, the page of the citation, or both?

Done when: reverting a deliberately bad batch from the batches page leaves live rows equal to the prior state, ignoring version and audit columns; and a merge made from a person's page has been reverted there.

### Phase 4b: Family view and history (4 to 6 weeks)

- Family view.
- Audit history per record, each change leading to its batch on the batches page of Phase 4a.

Done when: a record's history shows each change to it and leads to the batch that made it.

### Phase 5: OAuth for MCP and V1.0 release (4 to 8 weeks)

- Set up OAuth for MCP against Authentik on the real deployment (decision 48) and prove it there.
- Native JSON export (decision 49).
- Tag V1.0, once the items above are done.

Done when: a fresh install from the guide works on a clean machine, a hosted MCP client connects through Authentik and reads and writes as the signed-in user, a token issued for another app is rejected, and you have logged 10 research sessions with no database fixes.

### Phase 6: V1.1 sharing (10 to 14 weeks)

- Membership and invitations, for the instance's one tree.
- GEDCOM 7 export.
- Decide whether clients need per-client limits now that the tree is shared (decision 39).

Done when: the GEDCOM file opens in another genealogy program.

### Later

Not ordered.

- Per-user competing facts and relationships
- Contributor role
- Proof summaries, evidence type, research log with negative searches
- Time-bounded places, church hierarchies, more calendars
- GEDCOM import, native import, GEDCOM 5.5.1 export
- AI transcription tools, image region citations
- Conflict and duplicate detection, FamilySearch matching
- Timeline and map views, more charts
- Place type
- Coordinates
- DNA evidence
- Federation
- Several trees per instance, and copy-to-split between them
- Merging repositories
- Local accounts, with first-admin bootstrap and lockout, for an instance with no identity provider
- Backup script covering database and media, with a tested restore. Until then, backing up is the operator's own business
- S3-compatible storage
- Previews of TIFF files and of a PDF's first page
- Thumbnails of person photos, once the Tree view or lists show photos
- A "reclaim space" sweep of the bytes no record uses, which also removes the thumbnails made from them, designed after Phase 4a decides what a revert does with a file's bytes


## When to review again

- In Phase 4a: a check of the batch, revert and merge implementation, since loaded research depends on them.
- Before the instance is reachable from the internet: a security review of the running system.

## Open items

- **Fact type vocabulary:** settled against real citations (decisions 11, 12 and 55). It stays open to new fact types as loading meets them: birth order, religion, citizenship, literacy and relation to head of household were left in notes for now.
- **Federation design** is undecided.
- **GEDCOM 7 mapping notes** from review (family splitting when parent types differ, citation names exported as source text) are to be written up in Phase 6.
