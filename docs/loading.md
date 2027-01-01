# Loading

One way to load a citation into the tree: the words these documents use for it, steps and rules for whoever loads, and two worked examples. The words describe Kapwa itself. The steps and rules are a convention, not a requirement: beyond the refusals they mention, the server enforces none of them, and it does not send them to AI tools. To have an agent follow them, or your own version of them, give them to it in its own instructions. The fixed term lists (fact types, participant roles and the rest) are defined in `Vocabulary` (`src/Kapwa.Core/Vocabulary.cs`), and the MCP tool descriptions list them.

The record's own word for the part someone plays (father, mother, padrino, Fiscal and the like) is kept as written: in a participant's `roleAsWritten` beside the fixed role, or in a name's notes on the citation's list.

## Words

These are working words, not stored terms. The documents use each in one sense only.

| Word | Meaning |
|---|---|
| Repository | An archive, church, library or website that holds sources. It can carry a URL for its own website. |
| Holding | One source held at one repository, with a note saying what is held there, such as a film and its item number, and an optional URL that links to that repository's copy of the source. A source lists each repository that holds it through a holding. |
| Citation | One item in a source, such as a baptism or a marriage in a register, with where it sits in the source as one free-text line, the date the record was made, and the repositories whose copies of it were read (each with where in that copy it sits and an optional link; several citations can have one link, as the records of one page do, and two of them that look like one record loaded twice are listed under Issues), and its images, each of which may name the copy it was taken from. It lists the names it writes and is what a fact or relationship cites. |
| Transcription | The record's own words as one text on the citation, written as the record writes them, with its spelling, abbreviations and line breaks. What the loader adds is in square brackets. |
| Translation | A reading of the transcription into one language, given by a registered language subtag such as `en`, `es` or `la`. A citation has at most one for each language, and none without a transcription. |
| Citation name | One name a citation writes: the spelling, notes saying who the person is in the record and what else it says of them, and an optional link to a person. |
| Possible match | The record that two people in the tree may be the same person, with notes and an optional status, `disproven`. The two stay apart, each with their own facts and relationships, until a merge makes them one or the possible match is disproven. |
| Citation link | The tie from a fact or relationship to a citation it rests on. It carries no words of its own: the citation is one entry, with its images, each of which may name the copy it was taken from. |
| Private | A source, citation or memo marked with `isPrivate`, which only viewers, editors and admins read: the public and guests get nothing of it. A private source hides its citations and files with it. An update that leaves `isPrivate` out keeps what is stored. |
| Memo | A titled text about the research, with an optional date and an optional state, open or closed: a question, a proof summary, a planned or finished search, or a diary note. It links to the people, facts, relationships, citations, sources, repositories and other memos it is about. Each citation it links to has a number on that memo, which a marker such as `[1]` in the text points to. |
| Bundle | What is sent for one citation in a single `add_citation` call: the source with its holdings, the citation with its repositories and names, and the facts and relationships it states. |
| Batch | One write the server applies in a single transaction, all or nothing. Its rows share a batch ID in the audit table. It is the only unit the server records, shows or reverts. |
| The tree | Everything an instance holds: its people, places, sources and citations. An instance holds one tree. It is a plain word, not a record: it has no ID and no name. |
| To load a citation | To make the calls that put one citation into the tree. This is a verb only: there is no "a load". Loading one citation usually takes several batches: one for each person or place created first, then one for the bundle. Nothing stored ties those batches together. |
| Loader | Whoever loads a citation, a person or an agent. |

## Steps

1. Call `search` once for everything the record names: its places, as paths; the people to link, by name and by external ID when known; its source; and kind `citation` by the link of the copy, which finds every citation loaded from that page.
2. Judge what was found. A person matched by external ID is that person, unless several people carry the ID, which is listed under Issues: then judge each of them as a name match. One matched by name is that person only when their dates and parents agree with the record. Read the people the record restates something about with `get_people`, to see the facts and relationships the tree already holds.
3. Call `add_citation` once, giving what was found by ID and the rest as new. A person found by external ID is given by `personId`: the server links nobody by itself, and creates every person given as new. A record loaded again is saved, and listed under Issues only when both citations have the link and look like one record, so when the search by link finds this record already loaded, correct that citation with `update_citation` instead. Give each copy's link as the record's own page where the repository has one, and otherwise the image page or the catalogue page.

Afterwards, correct a misread name with `update_person`'s `changeNames`, and add another spelling with its `addNames`. When a record's image is captured again, upload the new one, then remove the old one, so the citation keeps one image of each page. Remove a citation that has no purpose, then a source left with no citations or files.

## Loading rules

The server stores what it is given and computes none of the following. They are optional rules for whoever loads a citation, whether a person or an agent.

1. "Natural y vecino" (native and resident) gives the person a residence fact at that place. It also cites the person's birth fact, which gains the place if it had none.
2. A stated age backs a birth year. An age is never stored as a fact or a value. The loader subtracts it from the year of the citation's record date, puts the age in the citation's notes, and cites the citation on the person's birth fact. The age goes on the citation because a birth fact cited by several records keeps its notes as first written. When the person has no birth fact, the loader writes one dated "about" that year. When the person already has one whose date does not disagree, the citation link is added to it and its date is left alone.
3. A state (residence, occupation, classification, military service or partnership) keeps a date only when the record gives one of its own. Otherwise it has no date, and reads as of the record dates of the citations it cites. A state is one fact, and each record that states it cites it. A different value, force, unit, rank or place is a new fact. A `classification` is what a record calls a person's class, caste or community, in the record's own word, such as *indio* or "Yeoman": one fact, cited by each record that states it. Notable legitimacy details (such as *hijo natural*, *expósito*, *legitimado*, or conflicting records) belong in birth/baptism, relationship, or citation notes rather than a separate fact.
4. Every name goes on the citation's list. The people the facts and relationships are about are linked to a person, and the person is created if missing. Other names are linked only when a clear match is already in the tree. When the loader cannot tell whether a name is someone already in the tree, it leaves the name unlinked, writes no facts or relationships for that person, and says so in the citation's notes. Or, when what the record says of them is worth keeping as facts, it creates a second person, links the name to them, and records a possible match between the two with `create_possible_match`, whose notes say what speaks for and against their being one. Each name's notes say first who the person is in the record, in the loader's own words (the groom's father, a godmother, a witness), even where the record shows it only by where it writes the name, then what else the record says of them, its own words in quotes, and last, when the name was matched to a person by judgement and not by an external ID, why the match holds. A name that is neither a principal of the record nor a principal's parent takes a role: `godparent` for a sponsor or godparent, `witness` for a witness, `officiant` for the priest or official who performed the rite, and `other` for anyone else, such as a priest who signed the record without performing the rite; the principals and their parents take none. The role is an index beside the notes and replaces none of them: the notes stay whole, saying who the person is in the record as above.
5. When a citation states something the tree already holds, the loader cites the existing row and creates nothing. For a fact, the loader points at it with `factId`; this is done for an event whose date and place do not disagree, and for a state with the same value, or the same force, unit and rank, and the same place, and a pointed-at fact only has its blanks filled. For a relationship, the server reuses a live one from the same parent to the same child on its own. A citation cites a fact or a relationship once: a second link to the same one is refused with `already_cited`, so what else the record says about it goes on the same item.
6. Marital status is not stored as a fact; it follows from `marriage` events, the events that end a couple (`separation`, `divorce`, `annulment`) and spouse `death` events. Keep the record's own word (*soltero*, *soltera*, *casado*, *casada*, *viudo*, *viuda*, *divorciado*, *divorciada*, *separado*, *separada*) in the citation name's notes. *Soltero*/*soltera* on a marriage record creates no extra fact. *Casado*/*casada* on a non-marriage record with no marriage on file creates a `marriage` fact dated `before` the record date, citing the record, when the record names the spouse; the name is linked to a person as rule 4 says, to someone already in the tree only on a clear match. The loader never infers an unnamed spouse from the tree, such as from a child the person shares with someone. *Viudo*/*viuda* (as in *viuda de X*) creates a `marriage` to the late spouse and a `death` for that spouse, both dated `before` the record date and citing the record, under the same condition. *Divorciado*/*divorciada*, *separado*/*separada*, or a record that calls the person's marriage annulled, creates a `divorce`, `separation` or `annulment` fact with the former spouse, dated `before` the record date and citing the record, under the same condition. A couple fact always has two people, so when the record does not name the spouse, the loader creates no fact: the word stays in the name's notes, and the citation's notes say the record states an earlier marriage to an unnamed spouse, and for *viudo*/*viuda* that spouse's death, or for the other words the divorce, separation or annulment. Conflicting statuses (such as *soltero* after a recorded marriage) go in the citation's notes.
7. The record's own words go in the citation's transcription, written as the record writes them, keeping its spelling, abbreviations and line breaks. Anything the loader adds goes in square brackets, such as [illegible], [torn], [?] or the letters that expand an abbreviation, as in Fran[cis]co, so what is bracketed is never read as the record's. The citation's notes hold commentary on the record, not its words: when a copy was consulted, doubts about a reading, a stated age; a name's notes still quote the words about that person (rule 4). A translation is given only with a transcription, one for each language, under a registered language subtag such as `en`, `es` or `la`, with no script or region. After changing a transcription, give each translation again, changed or not, so it counts as matching; one not given is shown as possibly out of date.
8. "Marriage" means whatever the record or the community calls a marriage, customary, nikah and religious-only included, so a marriage that was never registered is still a `marriage`. The loader sets its kind when the record says it: `civil`, `religious` or `customary`, and `civil_union` for a registered civil union. A couple may have several marriages, such as a civil and a religious ceremony or a remarriage after a divorce: each ceremony is its own fact, and a second record of the same ceremony cites that fact as rule 5 says. A `partnership` is only for a couple the record shows living together without calling them married. It is a state, as rule 3 says, cited by each record that shows the couple together, and its kind is the record's own word for the tie, when it gives one. Banns, a licence, a bond or a notice of an intended marriage is a `marriage_intention`, with that as its kind, when the record dates it; when a marriage record only mentions it, it stays in the citation's notes.
9. What belongs to one repository's copy goes on the holding or the copy, never in the source's or the citation's notes: what that repository holds, such as a film or DGS number, an item number, a collection name or an access limit, goes in the holding's note, and where the record sits in that copy, such as an image number, in the copy's locator.
10. Before looking through an archive or a website for someone, the loader finds the person and the source with `search`, then calls `find_memos` with their IDs, one call for each, and with the source's name as query when the tree does not hold it, to see what was already looked for. Loading a record already in hand does not need this. A finished look is recorded even when it found nothing: a closed, dated memo linked to the people looked for and to the source, or naming the source in its title when the tree does not hold it, and saying what was covered and what came of it.
11. When records disagree, the notes of the preferred fact or relationship say why it wins, or that the conflict is open.
12. Reasoning that spans several facts, relationships or people goes in a memo linked to all of them and to the citations it rests on, with a marker such as `[1]` after each statement that a citation supports, giving the citation's number on the memo. The loader links every person a memo names, so that the memo shows on their records and, for a living person, is listed under Issues. The public and guests read a citation that names a living person in full unless `isPrivate` is set, and so they do a memo about one while an admin lets them read memos, so a record that should not be read is marked private.

## Example: Maribojoc baptism, f. 84, no. 461, 1917

The register is "Maribojoc. Baptism Records December 1915–October 1918". The source's notes hold what describes the whole register: "Parish: Maribojoc. Province: Bohol. Diocese: Cebú." Its FamilySearch holding's note says what that repository holds: "Item 5 of the film."

Its "where in the source" is `f. 84, no. 461`, and its FamilySearch repository row holds "where in this copy" `film 007768837, image 113` linked to `https://www.familysearch.org/ark:/61903/1:1:66KN-15FR`. Its date is 14 October 1917, the day the record was made. It records the baptism of Eleuterio Alagon on "catorce de Octubre de mil novecientos diez y siete" in "esta Iglesia de mi cargo, Maribojoc, Provincia de Bohol, Diócesis de Cebú". The parish priest who signs the citation is Geronimo Sofranco, "Cura Párroco de Maribojoc". He did not baptise the child, but his name is on the citation's list like every other. The citation's notes hold what it says that no fact or relationship holds, along with when it was consulted: "Printed number: 396, struck through. Margin name: Alagon, Eleuterio. Birth order: el segundo. Fees: P 0.30 to the cura, P 0.05 to the iglesia. Indexed as: Eleuterio Mayon." plus `Accessed: 2026-11-30`.

Its transcription holds the record's own words, as written, with a line break where the page breaks. The opening is `En esta Iglesia de mi cargo, Maribojoc,` then, on the next line, `Provincia de Bohol, Diócesis de Cebú, a catorce de Octubre de mil novecientos diez y siete`, and where the writing cannot be read the loader writes `[illegible]` in its place. One translation, under the language `en`, reads "In this Church in my charge, Maribojoc, Province of Bohol, Diocese of Cebú, on the fourteenth of October nineteen hundred and seventeen". The notes do not repeat the date in the page's words, since the transcription holds them, and the words about each person stay quoted in that name's notes.

The citation lists twelve names. Each has the name as written and notes. Eight are linked to a person:

- Eleuterio Alagon: The child baptised. "niño" Linked.
- Antonio Alagon: Father. Linked.
- Aleja Ramasola: Mother. Linked.
- Agustin Alagon: Paternal grandfather. "Abuelos paternos" Linked.
- Tomasa Molina: Paternal grandmother. "Abuelos paternos" Linked.
- Fulgencio Ramasola: Maternal grandfather. "y maternos" Linked.
- Fermina Faviosa: Maternal grandmother. "y maternos" Linked.
- Vicente Pantillana: Godfather. "padrino" Not linked.
- Pbro. D. Silvestre Martinez: Baptised the child. "con mi licencia bautizó solemnemente" Not linked.
- Pantaleon Descallar: Church officer. "Fiscal" Not linked.
- Pedro Echavez: Church officer. "Sacristán mayor de esta Parroquia" Not linked.
- Geronimo Sofranco: Signed the record. "Cura Párroco de Maribojoc" Linked. He is found by name in the tree, since he has no FamilySearch ID, and the loader links the name to that person.

The four names without a link are the godfather, the priest who baptised and the two officers of the church. They are on the list with their part in the record and their offices in their notes, and no fact is about them.

The citation states five facts, each citing it:

- `baptism` with Eleuterio Alagon as `child`, `roleAsWritten` "niño", dated 14 October 1917. It holds only the child.
- `birth` with Eleuterio Alagon as `child`, dated 9 October 1917.
- `residence` with Antonio Alagon as `subject`, place Jandig.
- `residence` with Aleja Ramasola as `subject`, the same place.
- `occupation` with Geronimo Sofranco as `subject`, value "Cura Párroco".

The citation states six relationships, each a `parent_child` citing it:

- Antonio Alagon to Eleuterio Alagon.
- Aleja Ramasola to Eleuterio Alagon.
- Agustin Alagon to Antonio Alagon, from "Abuelos paternos".
- Tomasa Molina to Antonio Alagon, from "Abuelos paternos".
- Fulgencio Ramasola to Aleja Ramasola, from "y maternos".
- Fermina Faviosa to Aleja Ramasola, from "y maternos".

The marriage citation below states the last four of these relationships as well. Each is one row that cites both citations. The six people shared by the two citations are Antonio Alagon, Aleja Ramasola, Agustin Alagon, Tomasa Molina, Fulgencio Ramasola and Fermina Faviosa, and each is one person found by FamilySearch ID. Geronimo Sofranco is the seventh shared person. The signature and the name of the maternal grandmother are uncertain at the zoom used and are stored as read.

## Example: Maribojoc marriage, f. 153, no. 85, 1914

The register is "Maribojoc Church. Religious Marriage Records 1902–1916", held by FamilySearch. The source's notes are "Parish: Maribojoc. Province: Bohol.", and its FamilySearch holding's note is "Item 5 of the film."

Its "where in the source" is `f. 153, no. 85`, and its FamilySearch copy has "where in this copy" `film 007768840, image 263` linked to `https://www.familysearch.org/ark:/61903/1:1:X71N-VMRP`. Its date is 17 November 1914. It records the marriage of Antonio Alagon and Aleja Ramasola on "diez y siete de Noviembre de mil novecientos catorce" (17 November 1914) in "esta Iglesia de mi cargo, pueblo de Maribojoc". They are the parents in the baptism citation above. The parish priest who signs the citation, Geronimo Sofranco, "Cura Párroco de este pueblo de Maribojoc", performed this marriage ("casé por palabras de presente y velé"). He is a name on this citation's list, linked to the same person as in the baptism citation. The citation's notes hold: "Margin names: Antonio Alagon con Aleja Ramasola. Fees: P 3.50 to the cura, M. Esp. P 0.25, P 0.40 to the iglesia. Banns: the record says the three banns were read. Indexed as: Antonio Alagon; Aleja Ramasola; Agustin Alagon; Tomasa Molinson; Fulgencio Ramasola; Fermina Fanoga." followed by the image link and `Accessed: 2026-12-01`.

Its transcription holds the record's own words, as written, among them the date, `diez y siete de Noviembre de mil novecientos catorce`, and the sentence on the banns, `precedidas las tres amonestaciones y demas diligencias que previene el Santo Concilio de Trento y leyes civiles`. The notes say only that the banns were read, as rule 8 asks of a marriage record that mentions them, and repeat neither the sentence nor the date in the page's words.

The citation lists nine names. Seven are linked to a person:

- Antonio Alagon: Groom. "soltero" Linked.
- Aleja Ramasola: Bride. "soltera" Linked.
- Agustin Alagon: Groom's father. "del Barrio de Jandig" Linked.
- Tomasa Molinsa: Groom's mother. "del Barrio de Jandig" Linked to the person Tomasa Molina.
- Fulgencio Ramasola: Bride's father. "del Barrio de Jandig" Linked.
- Fermina Favioso: Bride's mother. "del Barrio de Jandig" Linked to the person Fermina Faviosa.
- Geronimo Sofranco: Married the couple and signed the record. "Cura Párroco de este pueblo de Maribojoc" Linked.
- José Cabanura: Witness. "testigos de este matrimonio, ambos naturales y vecinos de este pueblo" Not linked.
- Josefa Molmisa: Witness. "testigos de este matrimonio, ambos naturales y vecinos de este pueblo" Not linked.

The citation states these facts, each citing it. The groom's profile already holds an unsourced birth fact, "about 1891", from FamilySearch.

- `marriage` with Antonio Alagon and Aleja Ramasola as `spouse`, dated 17 November 1914, place Maribojoc.
- The groom's existing `birth` fact, cited for his stated age, "veintitres años de edad", and his birthplace, "natural y vecino de este pueblo". Its date is left alone, and it gains the place Maribojoc.
- `birth` with Aleja Ramasola as `child`, created by this citation, dated about 1893 from her stated age, "veintiun años de edad", at Maribojoc from "natural y vecina de este mismo pueblo".
- `residence` with Antonio Alagon as `subject`, place Maribojoc.
- `residence` with Aleja Ramasola as `subject`, place Maribojoc.
- `residence`, place Jandig, once for each of Agustin Alagon, Tomasa Molina, Fulgencio Ramasola and Fermina Faviosa as `subject`.
- The priest's `occupation` fact, "Cura Párroco", created by the baptism citation, is cited here instead of a new fact being made. It reads as of both citations' dates.

The citation states four relationships, each citing it:

- `parent_child` from Agustin Alagon to Antonio Alagon.
- `parent_child` from Tomasa Molina to Antonio Alagon.
- `parent_child` from Fulgencio Ramasola to Aleja Ramasola.
- `parent_child` from Fermina Faviosa to Aleja Ramasola.

The four parent-to-child relationships are the ones the baptism citation states too, so each is one row citing both citations. The loader finds them by the people alone and the server reuses them. Eleuterio's baptism citation also gives each of the two parents a residence from "barrio de Jandig", and this citation gives Antonio and Aleja one from "natural y vecino de este pueblo", Antonio and Aleja each have two residence facts because the places differ, Jandig from the baptism citation and Maribojoc from this one, each read as of its own citation's date.

Some readings are uncertain at the zoom used and are stored as read: the groom's mother "Tomasa Molinsa" (Molina in the family tree), the bride's mother "Fermina Favioso" (Faviosa in the tree), the witnesses "José Cabanura" and "Josefa Molmisa", the fee label "M. Esp." and the folio number 153.
