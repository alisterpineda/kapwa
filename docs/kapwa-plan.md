# Kapwa: plan and phases

A self-hosted genealogy web app built around evidence. Agreed 2026-11-30 as revision 4, after three rounds of independent review. Revision 5, 2026-12-01, adds Phases 2b and 2c after the first browse of the two test entries, and Phase 2d from code review. Revision 6, 2026-12-02, removes the claim layer after the Phase 2b ideation: facts and relationships cite record entries directly, and each entry lists the people it names. Revision 7, 2026-12-02, stops treating the loading of research as a phase: it is done alongside development, every schema change ships as a migration, and the old Phase 3 keeps only its tools for loading and undoing. Those now follow editing, as Phase 4a, with editing moved up to Phase 3. Export moves to Phase 5, and backup and restore to the later list. Merge and batch revert are built in the browser from the start, with no command-line version first. Revision 8, 2026-12-02, makes an instance hold one tree: the tree leaves the schema, the tools and the routes, several trees per instance and copy-to-split move to the Later list, and Phase 2e does the work. Revision 9, 2026-12-04, drops the working word entry: the record is a citation everywhere, a name written in one is a citation name, and saving a citation whole takes over `/api/citations`. The words citation, bundle, batch, load and loader are fixed in `docs/loading.md`. Revision 10, 2026-12-04, lets a source list every repository that holds it, each through a holding: the link from a source to the source it was derived from is gone, repositories have a list and pages of their own, and a source can be created on its own, before any citation. Revision 11, 2026-12-04, gives a holding and a repository each an optional URL: a holding's links to that repository's copy of the source, and a citation with no URL of its own shows them. Revision 12, 2026-12-04, gives a fact and a relationship each free-text notes for the reasoning behind them, and has the pedigree choose each parent by relationship type before order: birth, then adopted, then unknown, and never step, foster or guardian. It also drops the couple relationship: relationships are parent-child only, and a marriage is recorded only as a marriage fact. A citation and a source each carry the date the record was made, a citation with none takes its source's, and a state is one fact cited by each record that states it. Revision 13, 2026-12-07, drops the quoted words and the note from a citation link, and the date and place as written from a fact. A citation is one entry with its image, so the record's words are read there: what no fact holds goes in the citation's notes, and which words a conclusion rests on goes in its own notes. The migration carries the quotes, notes and words as written already stored into the notes of the fact or relationship they belonged to. With no words to tell them apart, a citation cites a fact or a relationship once: a second link is refused, and a later migration removes the duplicate links already stored, keeping the first. Revision 14, 2026-12-07, turns the four-generation pedigree into the Tree view, an hourglass that can be expanded: ancestors to the right of the person and descendants to the left, each branch opened a few generations at a time, with the open branches kept in the page's URL (Phase 3b). Each descendant's children are grouped as on the person page: by marriage, then by other parents, then those with no other parent recorded. The view is built on the app's own boxes, with `d3-hierarchy` used only to lay them out. Revision 15, 2026-12-08, replaces the citation's structured locator fields, access date, record date as written, natural key and external IDs with one free-text "Where in the source" line (`locator`) and per-repository copies (`CitationHolding`), each with its own "Where in this copy" line and link, and moves citation images onto those copies. Bundles match a stored citation only by a copy's exact link (refusing if "where in the source" differs) and create a new citation when no copy has a link; register order becomes record date, then the natural order of "where in the source", then oldest first; only the source keeps a date as written; and a migration carries existing citations onto the locator text and a FamilySearch copy, moving leftover URLs, access dates and record dates as written into the citation's notes. Revision 16, 2026-12-10, keeps one row per real place, found by any spelling a record uses (Phase 3c): a place gets alternative names with no dates, which search and path matching read as they read its main name; a place nothing is in can be deleted, with its alternative names; and a duplicate place can be merged into the one that stays, its facts, child places and names moving there in one batch and its old ID leading there afterwards. Place type and coordinates were weighed and moved to the Later list: nothing would read a type, a fixed list of levels cannot fit every country, and the parent line already tells places of the same name apart. Revision 17, 2026-12-10, renames a citation name's description to notes (decision 5). The description asked for the record's own words, so where a record shows who someone is only by where it writes the name, as with the parents in the 1914 marriage, the name kept a residence and lost its part in the record. A fixed list of roles was weighed and not taken: each kind of record has its own cast, and nothing would read a role. The notes say first who the person is in the record, in the loader's words, then what else the record says of them, its words in quotes. The migration renames the column and keeps what is stored. Revision 18, 2026-12-10, keeps a whole digital copy of a source safe (Phase 3d). A holding takes files of any type, a scan, a PDF, a photo or a zip, up to a size the operator sets (4 GiB to start), uploaded in the browser and shown on the source page with a download, and an agent reads them through a new `get_source` tool; a letter, photo or family paper is a source held by whoever keeps it, so there is no separate media library. Files are kept and downloaded, with no page viewer yet, and a citation image still shows the cited page. Both kinds of media keep their original file name, and a person's photo is chosen from the images on the citations that name them. Decision 51 is rewritten: its ban on SVG and HTML now covers citation images only, since a holding file is only ever a download. Native export (decision 49) is a streamed ZIP that may leave out holding files, and a revert (Phase 4a) must say what it does with them. Backup stays on the Later list. Revision 19, 2026-12-11, adds a Files page (Phase 3e) that lists every holding file across all sources, newest uploads first, each row naming its source and repository. It is searched by file name and caption through a new `file` search kind that agents get through `search`, and it is read-only: files are still uploaded and removed on the source page, and citation images are left out. Every holding file still belongs to one holding, so there is still no separate media library. Revision 20, 2026-12-11, lets a holding file's caption be added, changed or cleared after upload (Phase 3d), through `PUT /api/media/{id}`, which takes a citation image's caption too; the browser offers it for holding files only, since citation images take no caption there. Revision 21, 2026-12-11, reworks the holding files on the source page (Phase 3d): each holding becomes a card that takes several files at once, by Add files, a drop or a paste, sends them one after another with their own progress, a Cancel and a Retry, and says when a file's bytes are already saved from that copy. Files are titled by their caption, and a file opens in a sheet at the side of the page that previews it, edits its caption, steps through the copy's files and downloads or removes it. The caption is no longer typed before choosing a file. The sheet reads a file's bytes to show it as text, so no file is ever shown as markup and nothing about how files are served changes. Revision 22, 2026-12-11, replaces the batch executor with a write run: one transaction under one write lock, audit rows from the change tracker, and services writing records directly. Idempotency keys, the 200-operation cap and the general batch write go. Revision 23, 2026-12-12, puts citation images on the citation rather than on one of its copies (Phase 3f). Every copy of a source is the same register (decision 2), so an image shows the entry whichever copy it was taken from; which copy that was is provenance, kept as an optional "taken from" copy on the image, and no longer a condition for keeping it. A citation with no repositories takes an image like any other, the same bytes from two copies are kept once, and removing a copy clears it from its images instead of removing them. Images belong where they did before revision 15, and the copies keep the rest of what that revision gave them. Three independent second opinions (Fable 5.2, Opus 5.5 and Sonnet 5.5) reached the same view. The revision also takes source editing off the citation page: its title already links to the source page, where the source and its holdings are edited, and on the citation page a holding is still made only by naming a repository in a copy row (decision 61).

## Summary

Kapwa is a research tool first, built so others could adopt it later. Its core idea is that everything you believe about a person cites the citation it rests on, with the record's own words, and that each citation keeps its own list of the people it names, whether or not they are in the tree. AI tools connect over MCP and can write directly. An instance holds one tree, and sharing it arrives in V1.1.

V1.0 is built for one user and has no roles, so anyone who can sign in reads and writes everything. Sharing with roles arrives in V1.1.

## Accepted positions

These were considered and decided. They are not open questions.

- **Getting data in:** an agent driving a browser reads FamilySearch profiles and original record images and writes into Kapwa over MCP. This workflow is already in use and is the import path for V1.0. No GEDCOM import. Loading is not a phase: the owner loads research alongside development, from Phase 2b on.
- **Living persons in V1.0:** agents and exports see living persons' data unredacted. V1.0 has no roles, so every user who can sign in sees living persons' data unredacted. Redaction ships in V1.1.
- **Simple keys:** one UUID per record, not composite keys.
- **No claim layer:** decided in revision 6, after browsing the two test citations. A record's statements are not stored a second time as claims to be promoted. Dropped with it: record-persons, match confidence and reasoning, support links, the promote operation, the informant text and information quality. For one researcher the layer added little, and what only it could do concerned people outside the tree, which the citation's list of names covers (decision 5).
- **Deliberate cuts from the schema:** time-bounded place names and parents, the civil versus church hierarchy split, calendar and dual-year parsing, source templates, evidence type (direct, indirect, negative), a record of searches that found nothing, single-field revert, per-user competing conclusions.
- **One tree per instance:** decided in revision 8. The tree is not a record and has no ID or name, and a second tree is a second instance. Several trees per instance with copy-to-split are on the Later list, still with no proposals or merge-back.
- **Holdings, not derived sources:** decided in revision 10. A source lists the repositories that hold it, and no source is marked as derived from another. One register seen through one or more copies is one source, and since revision 15 each citation lists the copies that were read, each pointing to one of the source's holdings with its own place in that copy and link; since revision 23 the images are the citation's, each naming the copy it was taken from when that is known. A second way to say "copy of" would have been used inconsistently. Since revision 11 a holding can carry a URL that links to the repository's copy of the source, such as its catalogue entry there; the URL is on the holding and not on the source, because a URL points at one repository's copy.
- **The spec is expected to be wrong in places.** The first real records decide, not further review. Every schema change ships as a migration that carries the loaded data forward, so a change never costs a reload. Revision 8 is the one exception: it regenerated the first migration because nothing was loaded.

## Decisions

Decision numbers are kept from revision 5, so a removed decision leaves its number behind and new ones start at 55.

### Sources and citations

1. **Repository:** where a source is held: an archive, church, library or website. It has a name, an optional URL for its own website and one free-text notes box, and is unique by name. It can be renamed, and deleted when no source lists it.
2. **Source:** a register, collection or publication. It lists the repositories that hold it, each through a holding with one free-text note and an optional URL; a transcription or abstract is its own source and says so in its notes. It has one free-text notes box and is not tied to a kind of record. It has an optional date, as a fact's date is stored, for when the records in it were made: it may be a span (`bet … and …`), and it is never the year of publication.
3. **Citation:** one item within a source, for example `f. 23v, no. 112`. It keeps where the entry sits in the original as one optional free-text line ("Where in the source", `locator`, up to 512 characters), describing the register itself regardless of which copy was read. It lists any number of copies (decision 61), one per repository whose copy of the entry was read. Its images are its own (decision 51), each optionally naming the copy it was taken from. It has an optional normalised date of its own (decision 60), the date the record was made. It has one free-text notes box, for what the citation says that no fact holds: fees, margin names, banns, index spellings, birth order, when a copy was consulted and transcription notes.
4. **Finding a citation on reload:** a citation can be saved with no key at all and carries no external ID. When `add_source_bundle` loads a bundle, it matches an existing live citation only through a copy's link: the live citation that has a live copy whose trimmed, case-sensitive link equals a link of one of the bundle's copies, and whose "where in the source" equals the bundle's (both blank counting as equal). When a citation holds that link at a different "where in the source" or under a different source, the bundle is refused with `citation_exists` and writes nothing; a bundle with no copy link creates a new citation.
5. **Citation names:** each citation lists the people it names. A name has the spelling as written, free-text notes, and an optional link to a tree person. The notes say first who the person is in the record, in the loader's words, then what else the record says of them, its words in quotes (Godfather. "padrino"; Groom's father. "del Barrio de Jandig"). There is no fixed list of roles (revision 17). The people of a citation can be in the tree but need not be. This replaces the record-person.
6. Removed in revision 6. It was the claim.
7. Removed in revision 6. It was claim participants.
8. Removed in revision 6. It was the vocabulary shared between claims and conclusions. There is one list of fact types and one of roles.
9. Removed in revision 6. It was the informant and information quality, which are no longer stored.

<!-- Ends the list, so the next number is shown as written. -->

59. **Holdings and repository pages:** a holding is one source held at one repository, with a note saying what is held there (the original register, a film, a digital copy) and an optional URL that links to that repository's copy of the source. A repository has an optional URL of its own, for its website. Neither URL is checked for its form or fetched, and one that does not start with `http://` or `https://` is shown as plain text, not as a link. A source has any number of holdings, and lists a repository once. A source can be created without a citation, to set up a register with its notes and holdings first. A bundle gives a source's holdings by repository name: a name reuses the repository with exactly that name or creates one, and loading again adds a holding the source lacks and updates a note or a URL that differs, but never removes one; a repository a bundle creates has no URL until one is set afterwards. In the browser a holding is added, changed and removed on its source's page; the citation page adds one only by naming a new repository in a copy row (decision 61) and never removes one (revision 23). Repositories have a list and, each, a page showing the sources that list it, where the repository is renamed and, when no source lists it, deleted. A repository cannot take the name of another. The citation page lists the citation's copies under its source's title, each with its repository and its copy's link, or its holding's link when the copy has none, and nothing is copied onto the citation.
60. **The record date:** a citation has an optional normalised date, the date the record was made, parsed as a fact's date is (with no separate date as written). A source has an optional date of the same shape, together with its date as written, for when the records in it were made. A citation with no normalised date of its own takes its source's. The record date is worked out in one place, and every read that shows a citation's date uses it, so a state never shows a date on one page and none on another. A person's page shows each state fact on its own line, as of its own date or else the record dates of its citations.
61. **Citation copies:** a copy joins a citation to one of its source's holdings (`CitationHolding`, record type `citation_holding`, unique per citation and holding while live). On screen it is a row of the citation's Repositories list; a citation has any number of copies, at most one per repository. Each copy has an optional "Where in this copy" line (up to 512 characters, such as film and image number) and an optional link (up to 512 characters: the record's own page where the repository has one, otherwise the image or catalogue page), with no external ID of its own. Naming a repository that does not exist or that the source does not yet hold creates the repository and holding in the same batch (except in a bundle when the source was edited in the browser, which leaves the source's holdings alone, omits that copy and lists the source under `skipped`). A holding that a live copy uses cannot be removed (`record_in_use`). Images are the citation's, and one may name a copy as the copy it was taken from (decision 51); removing a copy clears it from those images in the same batch, and they stay on the citation (revision 23). A source's citations read in register order: by record date, then by the natural order of "where in the source" (runs of digits compared as numbers), then oldest first. In the browser, "Save and start the next citation" carries "where in the source" with its last run of digits raised by one (keeping its width, or unchanged if it has no digits) and carries the repository rows with their "where in this copy" without their links.

### What you believe

10. **Person:** sex allows unknown and other. Living status is stored as living, deceased or unknown, and not enforced until V1.1.
11. **Fact:** a type, optional date, optional place, optional value, and participants. Covers births, baptisms, marriages, deaths and burials as well as occupation, title, residence and classification. Legitimacy is not a fact type; notable cases (*hijo natural*, *expósito*, *legitimado*, or conflicting records) belong in birth/baptism, relationship, or citation notes. Marital status is not a built-in fact type either: it follows from relationship and life events (`marriage` and spouse `death`), keeping the record's own word in the citation name's notes, turning *casado*/*casada* or *viudo*/*viuda* clues on non-marriage records into `marriage` and `death` facts dated `before` the record date when the record names the spouse (otherwise into a line in the citation's notes, since a marriage always has two spouses and an unnamed spouse is never inferred from the tree), and recording conflicting statuses in citation notes. Each type is marked as an event, which happens on a date, or a state, which a citation observes on that citation's date. Occupation is free text. A stated cause of death is the death fact's value. A type names the question (occupation), never one answer to it (farmer). Age is not a type (decision 55). A fact carries one free-text notes box for the reasoning behind the conclusion.
12. **Fact participants:** only the persons the fact is about, each with a role and the role as written: one person, or two for a marriage. There is no principal flag, since everyone on a fact is a principal. Godparents, witnesses, officiants and the person who wrote the citation are on the citation's list of names (decision 5), not on the fact, and no role is added for the person who wrote or reported a citation.
13. **Relationship:** parent-child (birth, adopted, foster, step, guardian, unknown) with a status of proven, challenged or disproven. The couple relationship was removed in revision 12. A person's spouses are read from their marriage facts, and the co-parents of their children from the children they share. A parent-child relationship says the parent stood as parent to the child, and its type says how. The Tree view, on both its ancestors and descendants sides, and any other walk of ancestors or descendants, follows `birth` first, then `adopted`, then `unknown`, using the order only within one type, and never follows `step`, `foster` or `guardian`. A relationship carries one free-text notes box for the reasoning behind the conclusion. Families are derived on export.
14. **Place:** a main name, alternative names with no dates, and one parent. Every name is matched the same way, in search and in path matching, and a place reached through an alternative name still shows its main name, with "also written …". A place is soft-deleted, with its alternative names, only while no live fact or child place points at it. A duplicate place is merged into the one that stays: its facts, child places and alternative names move there, its main name joins that place's alternative names unless the place has it, the place that stays keeps its own name and parent, and the merged place is soft-deleted with a pointer to it. A read of a merged place's ID answers with the place it leads to, and a write naming it is refused with `place_merged`, giving the ID to use. Dated names, dated parents, a place type and coordinates are on the Later list.
15. **Names:** the name as written, plus typed and ordered parts (given, surname prefix, paternal surname, maternal surname, and others) and a sort key. Type and position are independent.
16. **Dates:** original text, a sort date, and a qualifier (exact, about, before, after, between). A calendar field defaults to Gregorian. No other parsers.
17. **Order:** names, facts of the same type and relationships carry an order. First means preferred.

### Citing sources

18. **Linking a name:** a citation name's link to a tree person (decision 5) is either set or not. It has no confidence, reasoning or status, and no kept history beyond the audit table. A person's page lists the citations that name them, with each citation's spelling and notes.
19. **Citation link:** ties a fact or relationship to a citation it rests on. It carries no words of its own (revision 13): the citation is one entry with its image, what it says that no fact holds goes in its notes (decision 3), and the reasoning behind a conclusion, including which words it rests on, goes in the conclusion's notes. A citation cites a fact or a relationship at most once (revision 13), and a second link to the same one is refused. It has no stance: a record that disagrees is a second fact citing it, ordered after the preferred one (decision 17). A record that names a different parent is likewise a second relationship citing it, and the status of decision 13 says which one you hold. A record that gives a different marriage is a second marriage fact. A name does not cite a citation, since the linked citation name already shows which citation spells a person which way.
20. Removed in revision 6. It was the consistency rule between claims and conclusions. When a name's link turns out wrong, the facts and relationships that cite that citation are fixed by hand.
21. Removed in revision 6. It was the promote operation.
22. **Unsourced conclusions are allowed.** A fact or relationship with no citation link is shown as unsourced.
23. **FamilySearch profile data** is loaded as unsourced conclusions carrying their FamilySearch IDs. Historical records attached to a profile become citations with their names, and the facts they state cite them.
24. Removed in revision 6. It was the origin flag for rows made by simple mode, which is no longer a separate mode.

### Loading a citation

55. **A stated age backs a birth year.** An age is never stored as a fact or a value. Whoever loads the citation subtracts it from the year of the citation's record date and writes or reuses a birth fact dated "about" that year, citing the citation, with the age in the citation's notes, where a later record's age cannot be lost to the birth fact's notes already written. The app computes nothing. When the person already has a birth fact whose date does not disagree with that year, the citation link is added to it and its date is left alone.
56. **The date of a state.** An occupation or residence fact keeps a date only when the record gives one of its own. Otherwise it has no date, and reads as of the record dates of the citations it cites. A state is one fact, and each record that states it cites it, so the same state stated by two records is one fact with two citation links. A different value or place is a new fact.
57. **An agent's default for a citation's people.** Every name goes on the citation's list. The people the facts and relationships are about are linked, and created if missing. Others are linked only when a clear match is already in the tree. When the agent cannot tell whether a name is someone already in the tree, it leaves the name unlinked, writes no facts or relationships for that person, and says so in the citation's notes. By hand, anyone can be linked or added.
58. **One conclusion, many citations.** When a citation states something the tree already holds, loading it adds a citation link to the existing row and creates nothing: a relationship between the same two people, or an event fact (birth, baptism, marriage, death, burial) whose date and place do not disagree. Two citations that name Agustin as Antonio's father give one relationship citing both. The loader points at the fact to reuse, which fills what that fact leaves blank and changes nothing else. The server reuses a relationship of the same kind between the same two people on its own. A state the tree already holds for the person with the same value and place is cited the same way.

### Storage rules

25. **Keys:** a UUIDv7 primary key on every table.
26. **Query filters:** one named query filter, for soft delete, which may be bypassed where a read needs deleted rows. A test fails if any record table lacks it.
27. **External IDs:** one table (record type, record ID, system, value), unique on system and value among non-deleted rows, used for persons only (citations carry no external ID and match by copy links instead).
28. Removed in revision 6. It was source templates with validated fields. A source and a citation each have one free-text notes box instead (decisions 2 and 3).
29. **Soft delete everywhere.** An admin-only purge, run from the command line, hard-deletes a record and its media and blanks its audit values. The browser reaches soft delete for a person, a person's name, a fact, a relationship, a citation link, a citation name, a holding and a repository no source lists.
30. **Row versions:** every record has a version number that increments on each write.
31. **Users:** the user table exists from Phase 0 using the key type ASP.NET Core Identity will use, so audit rows need no remapping when sign-in arrives.

### Writes, audit, undo and merge

32. **Write run:** every write runs in one transaction, all or nothing, under one write lock that every write takes, so writes run one at a time. Services write records directly; there is no operation language and no cap on the size of a write. Its audit rows share a batch ID.
33. **Repeated calls:** there are no idempotency keys. A repeated call finds again what the tree already holds: a bundle's citation by the link of one of its copies, its source by exact title and its repositories by exact name, a person by an external ID, a citation name already linked to that person, and a citation image or holding file whose bytes its citation or holding already has. What it cannot find it writes again: a citation none of whose copies has a link, with everything its bundle creates (its copies, names, people, facts and relationships), and whatever `create_conclusion` creates. The duplicate is removed by reverting its batch.
34. **Audit table:** append-only. Each row has actor, client, timestamp, operation type (create, update, delete, link, unlink, merge, revert), batch ID, the row's version after the change, and before and after values. The rows are written from the change tracker as each write is saved, and their before and after values hold every column of the row.
35. **Undo:** revert a whole batch, as a new compensating batch. Refused if any affected row's current version differs from the version that batch left it at, or if any live row outside the batch refers to a row the batch created.
36. **Merge:** an ordinary audited batch. It moves names, citation-name links, participants, relationships and external IDs to the surviving person, and soft-deletes the absorbed person with a pointer to the survivor.
   - Person-level fields: the survivor's values win.
   - Duplicate relationships and marriage facts are collapsed, with their citation links moved to the kept row.
   - Two persons with a relationship to each other cannot be merged.
37. **Unmerge** is a revert of the merge batch. There is one undo mechanism.

### AI and MCP

38. **Writes:** agents write directly with the authorising user's permissions. Every write is audited with the client's identity.
39. **Scopes:** a client connected over OAuth acts with the authorising user's full permissions: V1.0 has no OAuth scopes and stores no grants. Consent and revocation happen in the identity provider. The provider checks who may connect only when a client first authorises, so taking that access away does not end a connection that already exists: cutting someone off means deactivating their account in the provider. What an agent may do without asking is set in the client. Per-client limits are looked at again with sharing in V1.1. Every user who can sign in has full access until then.
40. **Not available over MCP:** purge, merge, membership, copy, export.
41. **Tools:** task-shaped, over the one service layer the REST API also uses. Who am I; add or update a source bundle (the source with its holdings, the citation, its names, and the facts and relationships it states, each cited); get a person with their evidence; create a conclusion; link a citation's names to persons (an unlinked name is linked, a name already linked to that person is skipped, and one linked to someone else is refused); search; find-or-create by external ID; walk ancestors or descendants (by the rule of decision 13).
42. **Untrusted text:** free text taken from records is returned in clearly marked fields, since it can contain instructions aimed at the agent.
43. **Read path:** every read goes through one projection function. It is a pass-through in V1.0 and becomes the redaction layer in V1.1.
44. **Loading a citation again:** a source bundle matches an existing citation by a copy's link (decision 4), adding copies it lacks and updating a copy's place or link that differs without removing any, and matching names, facts and relationships by position in the bundle. Profile data matches on FamilySearch IDs. Loading again updates the rows its citation created, and in a row it only cites it fills what is blank and changes nothing else. Loading again skips every row whose latest change was made in the browser (including a hand-edited copy, and a hand-edited source's holdings), does not bring back a citation name or citation link removed there (a copy removed in the browser is not tracked as deleted by hand and is added again if listed), and lists what it skipped.

### Tokens and sign-in

45. **Personal access tokens:** a development stopgap, not part of V1.0. Until OAuth for MCP is built they are the only way into the MCP endpoint: stored hashed, shown once, with a recognisable prefix, an expiry and a read-only or read-write scope. They are removed, with the setup endpoint that issues the first one, once the MCP endpoint accepts the identity provider's tokens: in Phase 5 at the latest, or earlier through the side item after it.
46. **Endpoint rules:** the MCP endpoint accepts bearer tokens only. The REST API accepts the session cookie only.
47. **Sign-in:** ASP.NET Core Identity with upstream OIDC, Authentik on the first deployment, arriving with the first screens. An external account links to a user on the provider's subject alone, and a deployment has one identity provider: web sign-in and MCP use separate clients of it, whose issuers can differ, so both must be set to give a user the same subject. Cookie session with antiforgery tokens. Rate limiting arrives before V1.0. Local accounts are not in V1.0.
48. **OAuth for MCP:** the identity provider issues the tokens, Authentik on the first deployment, and Kapwa is only a resource server: it validates them and publishes protected-resource metadata, as Homestead, the owner's household document manager, does. The MCP client is one the operator registers with the provider in advance, separate from the web sign-in client: a public client using PKCE, since a secret entered into every MCP client would authenticate nothing. There is no dynamic client registration. A token is accepted only when its audience is that client's ID, so tokens meant for other apps are rejected. A token resolves to a user through its subject (decision 47), and the user is created on the first valid token: the provider decides who may get one. The client of a call is the token's client ID, stored as text. Audit rows are scoped to it. MCP needs an identity provider: there is no other way in.

### Export, media, hosting

49. **Native export:** a full-fidelity streamed ZIP with the evidence as JSON, and media. An export may leave out holding files, which can be very large; citation images always go in.
50. **GEDCOM 7 export:** V1.1.
51. **Media:** local disk behind a storage interface. Served only through an authorising endpoint. Each media item is on one of two owners, each keeping its original file name. A citation image is on a citation and may name one of that citation's copies (`CitationHolding`) as the copy it was taken from (revision 23): JPEG, PNG or WebP, checked by content, at most 10 MiB, deduplicated per citation and SHA-256. A holding file is on a holding, the repository's whole copy of a source: any type, read from its bytes, up to the operator's `Media:MaxHoldingFileBytes` (4 GiB by default), streamed to disk and hashed as it arrives, deduplicated per holding and SHA-256, and served as a download with safe headers unless it is a JPEG, PNG or WebP. Holding files are uploaded in the browser only, and are listed together, across all sources, on the Files page. Agents send citation images inline, and the server never fetches a URL on an agent's behalf.
52. **Stack:** ASP.NET Core, Postgres, Angular SPA styled with SpartanNG on Tailwind CSS.
53. **Hosting:** self-hosted, one container plus Postgres, one tree per instance.
54. **Licence and repo:** AGPL-3.0, public from the first commit, no tagged releases until V1.0.

## Phases

Phases 0 to 5 make up V1.0. Phase 6 is V1.1. Estimates are spare-time weeks at about 8 hours a week, from the last review, and are rough.

Ideation is an interview of the owner that settles a phase's open design questions before anything is planned or built. A phase that needs it says "Starts with ideation" and lists the questions it must settle, and its plan is written only once they are answered. Phase 2b's ideation was held on 2026-12-01 and 2026-12-02. Phase 2e's ideation was held on 2026-12-02. Phase 2c started with one, and Phase 4a starts with one. No other phase does.

Phases 0 to 2 are described as they were built, in the terms of revision 5: record-persons, claims and promote are what Phase 2b removes.

### Phase 0: Foundations (2 to 3 weeks)

- Name checks, timeboxed to an hour.
- Public repo with AGPL-3.0 and a pre-release README.
- API project, Postgres, Docker Compose.
- User and tree tables. A setup endpoint creates the first user and issues a personal access token.
- Audited write path with row versions, the batch executor and idempotency.
- Read projection as a pass-through. Named query filters and their test.
- Bare MCP endpoint with two tools: who am I, create a tree.

Done when: an integration test calls create-tree over MCP with a token and asserts the tree and its audit row, the same call without a token is refused, and replaying the call with the same idempotency key returns the original response without a second tree.

### Phase 1a: One baptism citation (3 to 4 weeks)

- Only the tables one baptism citation touches, across both layers and both link tables.
- Template fields stored as unvalidated JSON for now.
- Tools: add a source bundle, link record-persons, create a conclusion, promote a claim, get a person.
- Write down the claim and fact type vocabulary this citation needs.

Done when: one real baptism citation with godparents is loaded through MCP, and an integration test asserts that getting the child returns a baptism fact with godparents as participants, parent-child relationships backed by claims, and audit rows sharing batch IDs.

### Phase 1b: A harder citation, and the rest of the model (3 to 5 weeks)

- Remaining tables: places, full name parts, templates with validation, external IDs.
- Date parsing, tested against 30 date strings from your own records.
- Tools: search, find-or-create by external ID.
- Media upload and download.
- One-evening test: connect a hosted MCP client to Authentik and note what works. Covered by Homestead, where a hosted client has connected through Authentik since November 2026; it settled the OAuth route for Phase 5 (decision 48).

Done when: one marriage citation with both sets of parents, two witnesses and residence statements is loaded, the test asserts a single marriage fact with all participants and one unsourced conclusion shown as unsourced, and loading the same citation a second time creates no new rows.

### Phase 2: Read-only UI (5 to 7 weeks)

- Sign-in through SSO (single sign-on, through the identity provider of decision 47).
- Search, person page, citation page with image viewer, pedigree chart (ancestors only, four generations, click to re-root).
- All read-only.

Done when: signed in through SSO, you can browse both test citations, follow a person to their evidence and back, and have written down every modelling error you spot.

### Phase 2b: Model cleanup (not yet estimated)

Added on 2026-12-01, after the first browse of the two test citations. It comes before any more research is loaded, so that no citation is loaded under the old rules.

Built on 2026-12-02.

Its ideation went further than the questions it began with: it removed the claim layer. Its answers are written into this document as the "No claim layer" position, decisions 2, 3, 5, 11, 12, 18, 19, 22, 23, 36, 41, 44 and 55 to 58, and the removal of decisions 6 to 9, 20, 21, 24 and 28.

- Remove claims, claim participants, record-persons, identity links, support links and the promote operation, with the vocabulary lists only they use: claim types, information quality, link confidence and status, support stances and target types. Reset the migrations to one that creates the new schema, so no old table is left in them.
- Add the citation's list of names (decisions 5 and 18) and citation links on facts and relationships (decision 19).
- A fact holds only the people it is about (decision 12). Remove the roles godparent, officiant and witness, and the principal flag.
- Remove source templates and their validated fields. A source and a citation each get one free-text notes box (decisions 2 and 3).
- Add the fact types marital status, with its fixed values, occupation, death and burial. Mark every fact type as an event or a state (decision 11).
- Give the source bundle tool its new shape (decision 41), with the agent's default for a citation's people (decision 57) in its description. Remove the promote tool. Sending a bundle twice still creates no new rows (decision 44).
- Update the person and citation pages, in their plain form. A person's page shows each fact and relationship with the citations it cites and their quoted words, and lists the citations that name the person. A citation's page shows its names with their links, its notes, and the facts and relationships that cite it.
- Load the two test citations again under the new rules:
  - The ages in the marriage citation become citation links on the groom's and the bride's birth facts (decision 55).
  - "soltero" and "soltera" become marital status facts, and the residences are dated with the citation's date (decision 56).
  - "natural y vecino" (native and resident) becomes a residence fact and a citation link on the person's birth fact, which gains the place. The groom's one birth fact is then cited twice by the marriage citation: once quoting his age, once quoting "natural" (decision 58).
  - The four parent-to-child relationships that both citations state each cite both citations (decision 58).
  - The parents' residence in the baptism citation becomes a residence fact on each parent.
  - Godparents, witnesses and officiants are names on the citation's list, with their offices ("Fiscal", "Sacristán mayor de esta Parroquia") and where they are from in the description.
  - Geronimo Sofranco, who signed both citations, is added as a person on purpose and linked in both, with an occupation fact of "Cura Párroco" from each citation, dated 1914 and 1917. Decision 57 would not add him by default.
  - Details of the citation itself (fees, margin names, the struck-through printed number, index spellings, banns, birth order) go to the citation's notes, and details of the register (parish, province, diocese, item) to the source's notes.
- In `docs/loading.md`, remove the lists that go and reword the prose that speaks of claims and promoting, add the new fact types with their event or state marking and the marital status values, rewrite both worked examples, and add the loading rules: "natural y vecino", a stated age (decision 55), the date of a state (decision 56) the agent's default (decision 57) and reusing a conclusion (decision 58).
- In `docs/modelling-errors.md`, mark its one item, that a support link cannot target a name, as withdrawn: decision 19 no longer lets a name cite a citation. Log each error this phase fixes and mark it fixed, and update its introduction, which says the items feed the review after Phase 1b.
- Update the README: its statement of the core idea, its vocabulary wording and its description of the MCP tools.

Done when: nothing the first, third and fourth items above remove is left in the code, the migrations, the database or the MCP tools; the two test citations are loaded again, and loading either a second time creates no new rows; each citation's page shows its names with their links, and its register and citation details in the two notes boxes; the groom's birth year cites the marriage citation, quoting his age, and is no longer shown as unsourced; the groom and the bride each have a marital status fact of single, dated 17 November 1914, citing the marriage citation; the groom's residence from the marriage citation shows with that date; Eleuterio's baptism fact holds only Eleuterio, and his godfather shows on the citation's list; the relationship from Agustin to Antonio is one row citing both citations; the baptism citation appears on the page of the priest who signed it, with an occupation fact from each citation; a test writes and reads a death fact with a cause as its value, and a burial fact, since neither test citation states one; and `docs/loading.md`, `docs/modelling-errors.md`, the README and the decisions in this document match what was built.

### Phase 2c: Styled UI (not yet estimated)

Added on 2026-12-01. Phase 2 shipped the screens with plain CSS and no component library. It comes after Phase 2b so the citation page is styled once, in its new shape.

Starts with ideation, on at least the questions listed below.

Built on 2026-12-02.

- Style every screen with SpartanNG, a component library for Angular: the sidebar and header, tree list, search, person page, citation page, image viewer, pedigree chart and signed-out page. This adds SpartanNG to the stack of decision 52.
- Every signed-in page sits in one frame: a sidebar that collapses to its icons, with the user's trees and, in its footer, the user's menu, which chooses the theme and signs out; and a header with a trail to the page that is open and the search for the open tree. The theme is auto, light or dark: auto follows the operating system, and the choice is kept in the browser.
- Word a state as "as of" its date, and fold repeats of one value into a single line, each date linked to its citation: "Cura Párroco: 1914, 1917". This uses the event or state marking of decision 11.
- Search also finds a person by a spelling on a linked citation name, such as "Molinsa" for Tomasa Molina. This changes the search the MCP `search` tool shares, so the README's description of it is updated too.
- Say relationships plainly. "child: Agustin Alagon" on Antonio's page reads as if Agustin were the child.
- Show labels in plain words, not stored terms such as `parent_child` and `paternal_surname`. The copyable record reference keeps its stored term, since it is pasted into the error log.
- A search in a tree that does not exist, or that the user cannot open, says "No such tree.", as the person and citation pages do for their own records. Today it says "The search failed. Try again.", and trying again cannot work.
- When the browser refuses to copy a record reference, the Copy button selects the text so it can be copied by hand. The app copies in a way browsers allow only over https or on localhost. First confirm that the button fails over plain http from another machine: this was raised in review and not verified. If it works there, drop this item.

Questions for the ideation:

- What should the app look like: colours, type, density, and light or dark?
- How is each screen laid out, the person page and the citation page above all?
- What plain word replaces each stored term, and how is each relationship phrased?

Done when: every screen listed above is styled with SpartanNG, a search for a record spelling opens the right person, Antonio's page says without ambiguity that Agustin is his father, a marital status or residence reads "as of" its date, the priest's two occupation facts show as one line, a search in a missing tree says "No such tree.", over plain http from another machine the Copy button leaves the reference selected (or the item was dropped because the button works there), and no stored term shows on a page outside the record reference.

### Phase 2d: Sessions that survive a new container (not yet estimated)

Added on 2026-12-01, from code review. The API signs each sign-in cookie with secret keys (ASP.NET Core calls them data protection keys). It keeps them in a file inside its own container, outside the database. Restarting the container keeps them, but replacing it, as every upgrade does, signs everyone out, and no backup holds them.

No ideation: Homestead, the owner's other self-hosted app, already keeps these keys in its database, and Kapwa does the same. It can be done at any point before Phase 5.

- Keep the keys in the database, so they outlast the container and are backed up and restored with everything else.
- The table that holds them has no tree and no soft delete, like the sign-in tables: exempt it from both query filters (decision 26) and list it in the filter test.
- The keys are stored as they are, not encrypted, as in Homestead. Say in the README that the keys live in the database and that a database backup therefore holds keys that could forge a session, so it must be kept as safe as the database itself. The native export leaves them out.

Done when: a test signs in on a fresh database, finds a key stored in the database, and finds the session still accepted by a second copy of the API started on that database; under `docker compose` with the sign-in settings given, a signed-in browser is still signed in after `docker compose up --force-recreate`; and the README says where the keys live.

### Phase 2e: One tree per instance (not yet estimated)

Added on 2026-12-02, in revision 8. Development should not go on with several trees in mind, and they are judged easy to bring back when sharing needs them, so the tree comes out of the design now, before Phase 3.

- The tree leaves the schema: the table, the tree ID columns, the tree-scope filter and its test, and the binding of a batch to a tree all go. The change ships as a regenerated first migration that replaces the two existing ones, because nothing is loaded. A database created before it must be dropped and recreated.
- `create_tree` and every `treeId` go from the MCP tools, so a fresh instance takes a citation with no call before it.
- REST and web routes go flat, with the search page at `/`. The tree list page and the sidebar's list go, and the trail starts with "Kapwa".
- Anyone who can sign in reads and writes everything the instance holds. The identity provider decides who gets in.

Phases 0 to 2d are described as they were built, with trees.

Done when: a database the migrations create has no trees table and no tree ID or owner column in any table; the MCP endpoint offers nine tools, none of them `create_tree` and none with a `treeId` in its input; the REST reads are under `/api/persons`, `/api/citations`, `/api/search` and `/api/media`, and `/api/trees` answers not found; the web app's routes are `/`, `/persons/:personId`, `/persons/:personId/pedigree` and `/citations/:citationId`, and every link and request its pages make uses them; and the sidebar shows the Kapwa link and the user menu with no list of trees, and the app never asks for one.

Built on 2026-12-02.

### Phase 3: Editing evidence and people (5 to 7 weeks)

Phase 4a until revision 7. It moved ahead of the loading tools because errors are found by browsing, and until these screens exist the only way to correct one is to have the agent load the citation again.

- Citation editing: enter a citation, list its names, link them, and write the facts and relationships it states, each cited.
- Person editing, including adding parents, spouses and children.
- Place editing.

Done when: you can enter a new citation by hand from an image, list and link its names, write its facts, and add, edit and soft-delete a person.

Built on 2026-12-03.

Estimated in revision 5, for an evidence view with promote. Not re-estimated.

### Phase 3b: Tree view (not yet estimated)

Added in revision 14. The pedigree of Phase 2 becomes the Tree view, at `/persons/:personId/tree`; the old pedigree address leads there.

- Ancestors to the right of the person, four generations to start, each father above the mother. A person whose parents are recorded but not drawn has a toggle that shows two more generations above them: their parents and grandparents.
- Descendants to the left, their children to start, one column per generation as on the ancestors' side. Under the person and each descendant whose children are shown stand their partners in boxes, one for each family: the spouse marked "m.", the other parents with no marriage, or a dashed "Other parent not recorded". Each family's children hang from that box, one column to the left. A child with children of their own has a toggle that shows them.
- The open branches are kept in the URL as the person IDs in `up` and `down`, so a reload, the back button and a shared link show the same tree.
- Every visible end of line offers to add the missing parents, at any depth.
- The chart pans by dragging and by scrolling, zooms with Ctrl or ⌘ and the wheel, with buttons and with keys, fits the window, and centres on the person.
- The REST reads take a depth: `/api/persons/{id}/pedigree?generations=` (1 to 8) and the new `/api/persons/{id}/descendants?generations=` (1 to 4).

Done when: from a person with deep ancestry and several marriages, a fourth-generation ancestor and a child's descendants can each be opened and closed; a reload shows the same chart; a parent added at an end of line appears without leaving the page; a box re-roots the chart; and the old pedigree address leads to the Tree view.

### Phase 3c: Places (not yet estimated)

Added in revision 16. Keeps one row per real place, found by any spelling a record uses (decision 14).

- Alternative names: a place takes other names when it is created or edited, in the browser and through `create_conclusion`, and its page lists them under its heading. A name the place already has, ignoring case and accents, is refused; two places may share one. "Make main" in the place dialog swaps an alternative with the main name in one batch.
- Search and path matching read every name: a place search finds a place by its main name or any alternative, once, ordered by main name, and a hit found only through an alternative carries it as `writtenAs`. A place search containing commas is read as a path. Path matching ranks readings matched by main names at every step first. The place picker and the places list show "also written …".
- Delete: a place no fact and no place is in can be deleted, with its alternative names, from its page.
- Merge: "Merge into another place…" on a place's page picks among existing places, shows the place that stays with the places above it and counts what will move, and opens that place after the merge. A merge into the place itself or into a place below it is refused.

Done when: a place created with alternative names lists them in order on its page, and a duplicate name is refused while another place may share it; "Make main" swaps a name in one batch; search with kind `place` finds a place by any of its names, once and by main name, saying which alternative matched, and reads a query with commas as a path; path matching matches each step on any name and lists main-name readings first; the place picker and the places list show "also written …"; `create_conclusion` gives a new place alternative names; a place still in use cannot be deleted and one with nothing in it can, from its page; merging a place moves its facts, child places and names in one batch, skips the names the kept place has, and is refused into itself or a place below it; the merge dialog offers existing places only, counts what moves and then shows the kept place; and a merged place's ID redirects reads, in the API and in the browser, to the place it leads to, while writes naming it are refused with `place_merged`.

Built on 2026-12-10.

### Phase 3d: Holding files and person photos (not yet estimated)

Added in revision 18. Keeps a whole digital copy of a source safe in Kapwa, to read later (decision 51).

- Holding files: a holding has any number of files, each with its original name and an optional caption. They are uploaded in the browser, streamed to disk and hashed as they arrive, and refused over `Media:MaxHoldingFileBytes` (4 GiB by default); a failed upload starts again. The file's type is read from its bytes. A JPEG, PNG or WebP shows inline; anything else is a download that the browser is told not to sniff or run.
- The source page shows each holding as a card: the repository with its note and link, then the files saved from that copy, under a line saying how many there are ("No files saved from this copy", "1 file saved from this copy", "3 files saved from this copy"): the repository is where the bytes came from, and Kapwa is only where they are kept. The files are listed in the natural order of their names, each titled by its caption or else its file name, with its file name (when the caption took the title), type and size under it, and a thumbnail for an image or an icon for its type. A card with no files says "Drop files here to save them from this copy." (revision 21)
- Adding files (revision 21): Add files picks any number at once, and files can also be dropped on the card or pasted while it has focus. They are sent one after another, each listed under the files with "Waiting" or its percentage and a Cancel that stops it (one the server had already finished keeping shows once the page loads again, as it does after a Cancel); a failed one says why, with Retry and Dismiss, and one whose bytes are already saved from that copy says "Already saved from this copy as …", naming the file that holds them. A file is uploaded with no caption.
- The file sheet (revision 21): a file's title, or Open in its ⋯ menu, opens it in a sheet at the side of the page, titled by the file, saying which of the copy's files it is ("2 of 5, saved from FamilySearch") with Previous and Next. It shows a JPEG, PNG or WebP itself (with its pixel size, opening full size in a new tab), a file of no known type up to 256 KiB as text when its bytes are UTF-8 with no NUL, shown as text and never as markup, and anything else as its icon with "No preview for PDF files." or "No preview for this file.". Its Caption box saves on Enter, when it loses focus, and before stepping to another file or closing on Escape, saying "Saving…" and then "Saved"; an unchanged caption sends nothing, and a blank one clears it. Below are the file name, type and size, Download and Remove. A file's ⋯ menu holds Open, Download, Add caption or Edit caption (which opens the sheet at the caption) and Remove, which, like the sheet's, asks first; the sheet closes once its file is gone.
- Removing a holding removes its files with it, in one batch; saving the source dialog first asks when that would drop a holding that has files. A holding a citation copy uses is still refused.
- A citation image keeps its original file name too, in the browser and through `attach_media`.
- MCP: a new tool, `get_source`, returns a source as the source page reads it: its holdings with their files' details, and its citations. `get_media` also answers for a holding file, with the bytes only for a JPEG, PNG or WebP of at most 10 MiB.
- Person photo, built last: the person dialog offers the images on the citations that name the person, and the choice shows in the person page's header. A photo whose image is removed is no longer shown.
- Left for later: a page viewer for PDFs and multi-page scans, and a citation image that points at a page of a holding file.

Done when: a file of any type uploaded to a holding is kept once per holding, a copy of the same bytes writes nothing, and one over the cap is refused and leaves nothing behind; a PDF downloads under its name and a PNG shows inline; the source page lists a holding's files in natural order, uploads with a rising percentage, and removes a file after asking; saving a source without a holding that has files asks first, then removes the holding and its files in one batch, and a holding a citation copy uses is still refused; a citation image comes back with the name it was uploaded under; `get_source` returns a source with each holding's files and its citations, and `get_media` gives bytes only for a small image; and a photo chosen in the person dialog shows in the person page's header, is refused unless it is an image on a citation naming the person, and disappears when its image is removed.

### Phase 3e: Files page (not yet estimated)

Added in revision 19. Finds any holding file without knowing which source holds it, and says which source it was put on. Every file still belongs to one holding: nothing in the data model changes.

- The page: a "Files" item in the sidebar after Repositories leads to `/files`. Under "Added last" it lists the 50 holding files uploaded last, newest first, in a table of name, caption, type, size, source and repository. The name is a download link, the source links to its page, and the repository is plain text. It is read-only: upload and remove stay on the source page, next to the holding they change.
- Search: a new search kind, `file`, finds the holding files whose file name or caption contains the query, ignoring case and accents, ordered by the normalised file name and caption. A query never matches across the end of the name and the start of the caption. The page's search box and the MCP `search` tool both use it; a file hit gives its `contentType`, `byteSize`, `sourceId` and `repositoryId`, and under `untrusted` the file name, caption, source title and repository name. Hits of the other kinds carry none of these.
- Recent list: `GET /api/files?limit=` lists the live holding files, newest upload first, up to `limit` (1 to 50, 20 by default), as the other lists of what was added last do.
- Left out: citation images, which are reached through their citation and would bury the holding files; uploading and removing files from the page; a Files section on the repository page; a file without a holding; and a `file` kind in the home page's search and in the pickers.

Done when: `GET /api/files` lists the live holding files, newest upload first and then newest ID first, up to the limit, with `truncated` when there are more, never a citation image or a removed file, each with its media ID, type, size, source and repository IDs, and file name, caption, source title and repository name under `untrusted`, and is 401 to an anonymous call and 400 `invalid_value` for a limit outside 1 to 50; search with kind `file` finds the live holding files by file name or caption, ignoring case and accents, ordered by the normalised name and caption, never across the end of the name and the start of the caption and never a citation image, and shapes each hit the same way; the MCP `search` tool takes the kind `file`, returns the same hits and says in its description what a file hit holds; the hits of the other kinds and the other recent lists carry none of the fields added for files; the sidebar has a "Files" item after Repositories, marked as the current page at `/files`, and the page's trail is "Files" alone, unlinked; the Files page lists the 50 files uploaded last under "Added last" with the columns Name, Caption, Type, Size, Source and Repository, the name a download link under the file's name ("Unnamed file" with an empty download name when it has none), the source a link to its page, searches by file name or caption, says "No files yet.", "No files match.", "Could not load the files. Try again." and "There are more files than shown. Search to find the others." where they apply, and offers no upload or remove; and the README names the Files item and page, `GET /api/files` and the `file` kind.

### Phase 3f: Citation images on the citation (not yet estimated)

Added in revision 23. Takes an image whenever one is dropped, and leaves the citation page with one list of repositories (decisions 3, 51 and 61).

- Model: a citation image has a `CitationId` and, optionally, the `CitationHoldingId` of the copy it was taken from, which must be a live copy of the same citation. A holding file keeps its `HoldingId` alone, and a media item is on exactly one of a citation or a holding. Citation images are unique per citation and SHA-256 among live rows. The migration fills `CitationId` from each image's copy; where one citation holds the same bytes on two copies, the oldest image stays and the others are soft-deleted in the migration's batch.
- Attaching: `POST /api/citations/{id}/media` and `attach_media` take an image on the citation with no repository needed. A copy can be named, by its ID over REST or by `repositoryName` over MCP, and an unknown one is refused with `record_not_found`; with none named, a citation with exactly one copy names that copy, and otherwise the image names none. `repository_required` goes. Bytes the citation already holds write nothing and leave the stored image as it is.
- Changing the copy afterwards: `PUT /api/media/{id}` takes a `citationHoldingId` for a citation image, alongside the caption, and null clears it; a holding file refuses it.
- Removing a copy clears its ID from the images that name it, in the same batch, and the images stay. A copy with images is no longer in use for that reason, and the browser no longer asks before removing a repository row whose copy holds images. Deleting a citation still removes its images.
- The image panel takes an image by Choose an image, a drop or a paste whether or not the citation has repositories, with no message about repositories, no disabled button and no "Repository of the image" choice. A new citation keeps the image until Save, as now, and a stored one uploads it at once. Each image says "From FamilySearch" when it names a copy, and when the citation has copies the viewer's toolbar offers a From choice among them and "Not said", which saves at once.
- Source editing leaves the citation page: "Edit source" goes from its ⋯ menu, and the source title in its header stays a link to the source page, where the source dialog stays. A New source made from the citation form keeps its title and "Source notes" and gets its date and holdings on its page.
- Left for another revision, from the second opinions: calling the citation's list something other than "Repositories" so it does not read as the source's holdings; one line per copy row, opened to edit; offering the source's holdings as choices before a repository search; and a caption on citation images in the browser.

Done when: an image attaches to a citation with no copies, over REST and MCP, and names no copy; on a citation with one copy it names that copy, and with several it names the copy given or none; the same bytes sent twice to a citation write nothing, from the same copy or another; `PUT /api/media/{id}` sets, changes and clears a citation image's copy, refuses a copy of another citation with `record_not_found` and refuses a copy on a holding file; removing a copy leaves its images on the citation naming no copy, in one batch, without asking; the migration moves every citation image onto its citation, keeping its copy, and keeps one image per citation and bytes; the image panel takes a chosen, dropped or pasted image on a citation with no repositories and shows no message about repositories; a stored image shows the repository it was taken from and the From choice changes it; the citation page's ⋯ menu has no Edit source; `attach_media` no longer mentions `repository_required`; and the README's account of the citation screen, `attach_media` and `PUT /api/media/{id}` says all this.

### Phase 4a: Tools for loading and undoing (not yet estimated)

Until revision 7 this was Phase 3, "Load real research", and counted loading the research as its work. Loading is the owner's, done alongside development, so the phase keeps only the tools that serve it: one more for the agent, and the means to revert a bad batch and to fold duplicate people together. Merge was planned for the command line, as a stopgap while research was to be loaded before any editing screen existed. Editing now comes first, so merge and revert are built in the browser from the start.

- Walk ancestors and descendants.
- Merge in the browser (decision 36): from a person's page, merge that person into another.
- Batch revert in the browser (decision 35): a page that lists the batches, newest first, with what each wrote and an action to revert it. Reverting a merge's batch is the unmerge (decision 37). Since revision 16 the merge batches to revert include place merges (Phase 3c), each a fact, child place or name moved by its own operation and the merged place's row audited as a merge.

Starts with ideation, on at least the questions listed below. Decisions 35 and 37 define revert only in outline, and the items above and the done-when below stand until the ideation rewrites them.

Questions for the ideation:

- Should loading one citation be undoable as one thing? It takes several batches (a person or place created first, then the bundle), and nothing stored ties them together, so reverting the bundle's batch leaves those people and places behind.
- A batch cannot be reverted once a later one changes its rows or points at what it created (decision 35), so in practice batches are reverted newest first. Is that enough, and what does a refusal tell the user about what is in the way?
- Does reverting a create soft-delete the row or remove it?
- After a revert, what does loading the citation again do: bring the reverted rows back, or write new ones?
- Does a revert remove media the batch attached, citation images and holding files alike?
- Can a revert itself be reverted?
- Where is a revert started from: the batches page above, the page of the citation, or both?

Done when: reverting a deliberately bad batch from the batches page leaves live rows equal to the prior state, ignoring version and audit columns; and a merge made from a person's page has been reverted there.

### Phase 4b: Quick add and history (4 to 6 weeks)

- From a person's page, add a fact and cite a citation, an existing one or a new one, in one step. This was simple mode, which is no longer a separate mode: citing a citation is how every fact is sourced.
- Family view.
- Audit history per record, each change leading to its batch on the batches page of Phase 4a.

Done when: you can add a cited fact in one step from a person's page, and a record's history shows each change to it and leads to the batch that made it.

Estimated in revision 5. Not re-estimated.

### Phase 5: OAuth for MCP and V1.0 release (4 to 8 weeks)

- OAuth for MCP against Authentik (decision 48): build it, or if the side item below has built it against the dev provider, set it up and prove it on the real deployment.
- Remove personal access tokens and what hangs off them, as the side item lists, unless it has already done so.
- Rate limiting.
- Native JSON export (decision 49).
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

- Membership, invitations and the owner, editor and viewer roles, for the instance's one tree.
- Living-person redaction through the read projection, with one test per output.
- GEDCOM 7 export.
- S3-compatible storage.
- Decide whether clients need per-client limits now that the tree is shared (decision 39).

Done when: a viewer sees no living person's details in any output, and the GEDCOM file opens in another genealogy program.

### Later

Not ordered.

- Per-user competing conclusions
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
- A couple who never married
- Merging repositories
- Local accounts, with first-admin bootstrap and lockout, for an instance with no identity provider
- Backup script covering database and media, with a tested restore. Until then, backing up is the operator's own business

## When to review again

- After Phase 1b: a review of the real schema and code against the two loaded citations.
- In Phase 4a: a check of the batch, revert and merge implementation, since loaded research depends on them.
- Before the instance is reachable from the internet in Phase 5: a security review of the running system.

## Open items

- **Fact type vocabulary:** settled in Phase 1a and 1b against real citations, and again by the Phase 2b ideation (decisions 11, 12 and 55). It stays open to new fact types as loading meets them: birth order, religion, citizenship, literacy and relation to head of household were left in notes for now.
- **Federation design** is undecided.
- **GEDCOM 7 mapping notes** from review (family splitting when parent types differ, citation names exported as source text) are to be written up in Phase 6.
