# Vocabulary

Every fixed term list in Kapwa is a set of lowercase snake_case strings. The same strings are stored in the database, written to audit rows and exchanged over MCP. There is one list of fact types and one of participant roles, shared by facts and relationships. The record's own word (father, mother, padrino, Fiscal and the like) is kept as written: in `roleAsWritten` beside the fixed role, or in a name's notes on the citation's list.

The lists are defined in code in `Vocabulary` (`src/Kapwa.Core/Vocabulary.cs`), and a test fails when this document and the code differ.

## Fact types

| Term | Meaning | Kind | Once |
| --- | --- | --- | --- |
| `baptism` | A baptism a person took part in. | `event` | yes |
| `birth` | A birth. | `event` | yes |
| `marriage` | A marriage two people took part in. | `event` | yes |
| `residence` | Where a person lived. | `state` | no |
| `occupation` | A person's occupation; the value is free text. | `state` | no |
| `death` | A death; the value is the cause, when known. | `event` | yes |
| `burial` | A burial. | `event` | yes |

Only `occupation` and `death` take a value; the server refuses a value on any other type.

A type marked once happens once to a person, or for `marriage` once to the same two people. A later fact of the type about the same person or pair is another version of the first, a second account of the same event, and the first by order is the preferred one. A type not marked once can hold many facts that are all true, such as several residences.

## Fact kinds

| Term | Meaning |
| --- | --- |
| `event` | Something that happened on a day. |
| `state` | Something that held for a while. |

## Participant roles

| Term | Meaning |
| --- | --- |
| `child` | The person a birth or baptism fact is about, or the child in a parent-child pair. |
| `parent` | The parent in a parent-child pair. |
| `spouse` | One of the two people in a marriage. |
| `subject` | The person a fact other than a birth, baptism or marriage is about, such as a residence or an occupation. |

## Sex

| Term | Meaning |
| --- | --- |
| `male` | Male. |
| `female` | Female. |
| `unknown` | Not known. |
| `other` | Another value than male or female. |

## Living status

| Term | Meaning |
| --- | --- |
| `living` | Known to be alive. |
| `deceased` | Known to be dead. |
| `unknown` | Not known. |

## Relationship types

A parent-child relationship says the parent stood as parent to the child, and its type says how. The Tree view, on both its ancestors and descendants sides, and any other walk of ancestors or descendants, follows `birth` first, then `adopted`, then `unknown`, using the order only within one type, and never follows `step`, `foster` or `guardian`.

| Term | Meaning |
| --- | --- |
| `birth` | The parent is the birth parent. |
| `adopted` | The child was adopted. |
| `foster` | The child was fostered. |
| `step` | The parent is a step-parent. |
| `guardian` | The parent is a legal guardian. |
| `unknown` | The kind of tie is not known. |

## Relationship statuses

| Term | Meaning |
| --- | --- |
| `proven` | The evidence supports the relationship. |
| `challenged` | The relationship is in doubt. |
| `disproven` | The evidence rules the relationship out. |

## Name part types

| Term | Meaning |
| --- | --- |
| `title` | A title before the name, such as Pbro. or D. |
| `given` | A given name. |
| `middle` | A middle name. |
| `surname_prefix` | A prefix to a surname, such as de or dela. |
| `paternal_surname` | The surname from the father. |
| `maternal_surname` | The surname from the mother. |
| `married_surname` | The surname taken on marriage. |
| `suffix` | A suffix after the name, such as Jr. |
| `nickname` | A nickname. |

## Date qualifiers

| Term | Meaning |
| --- | --- |
| `exact` | The date is the one given. |
| `about` | The date is approximate. |
| `before` | The date is no later than the one given. |
| `after` | The date is no earlier than the one given. |
| `between` | The date falls between two given dates. |

## Calendars

| Term | Meaning |
| --- | --- |
| `gregorian` | The Gregorian calendar. |

## External ID systems

| Term | Meaning |
| --- | --- |
| `familysearch` | An identifier for a person from FamilySearch. |

## Search kinds

| Term | Meaning |
| --- | --- |
| `person` | Search for persons by name. |
| `place` | Search for places by any of their names, or by a path of names separated by commas. |
| `source` | Search for sources by title. |
| `repository` | Search for repositories by name. |

## Words for loading

These are working words, not stored terms. The documents use each in one sense only.

| Word | Meaning |
|---|---|
| Repository | An archive, church, library or website that holds sources. It can carry a URL for its own website. |
| Holding | One source held at one repository, with a note saying what is held there and an optional URL that links to that repository's copy of the source. A source lists each repository that holds it through a holding. |
| Citation | One item in a source, such as a baptism or a marriage in a register, with where it sits in the source as one free-text line, the date the record was made, and the repositories whose copies of it were read (each with where in that copy it sits, an optional link that also identifies the citation on a reload, and its images). It lists the names it writes and is what a fact or relationship cites. |
| Citation name | One name a citation writes: the spelling, notes saying who the person is in the record and what else it says of them, and an optional link to a person. |
| Citation link | The tie from a fact or relationship to a citation it rests on. It carries no words of its own: the citation is one entry, with the images on its copies. |
| Bundle | What is sent for one citation in a single `add_source_bundle` call: the source with its holdings, the citation with its repositories and names, and the facts and relationships it states. |
| Batch | One write the server applies in a single transaction, all or nothing. Its rows share a batch ID in the audit table. It is the only unit the server records, shows or reverts. |
| The tree | Everything an instance holds: its people, places, sources and citations. An instance holds one tree. It is a plain word, not a record: it has no ID and no name. |
| To load a citation | To make the calls that put one citation into the tree. This is a verb only: there is no "a load". Loading one citation usually takes several batches: one for each person or place created first, then one for the bundle. Nothing stored ties those batches together. |
| Loader | Whoever loads a citation, a person or an agent. |
| Edited by hand | A row whose latest change was made in the browser. Loading its citation again skips it. |

## Loading rules

The server stores what it is given and computes none of the following. They are the rules for whoever loads a citation, whether a person or an agent.

1. "Natural y vecino" (native and resident) gives the person a residence fact at that place. It also cites the person's birth fact, which gains the place if it had none.
2. A stated age backs a birth year. An age is never stored as a fact or a value. The loader subtracts it from the year of the citation's record date, puts the age in the citation's notes, and cites the citation on the person's birth fact. The age goes on the citation because a birth fact cited by several records keeps its notes as first written. When the person has no birth fact, the loader writes one dated "about" that year. When the person already has one whose date does not disagree, the citation link is added to it and its date is left alone.
3. A state (residence or occupation) keeps a date only when the record gives one of its own. Otherwise it has no date, and reads as of the record dates of the citations it cites. A state is one fact, and each record that states it cites it. A different value or place is a new fact. Notable legitimacy details (such as *hijo natural*, *expósito*, *legitimado*, or conflicting records) belong in birth/baptism, relationship, or citation notes rather than a separate fact.
4. Every name goes on the citation's list. The people the facts and relationships are about are linked to a person, and the person is created if missing. Other names are linked only when a clear match is already in the tree. When the loader cannot tell whether a name is someone already in the tree, it leaves the name unlinked, writes no facts or relationships for that person, and says so in the citation's notes. Each name's notes say first who the person is in the record, in the loader's own words (the groom's father, a godmother, a witness), even where the record shows it only by where it writes the name, then what else the record says of them, its own words in quotes.
5. When a citation states something the tree already holds, the loader cites the existing row and creates nothing. For a fact, the loader points at it with `factId`; this is done for an event whose date and place do not disagree, and for a state with the same value and place, and a pointed-at fact only has its blanks filled. For a relationship, the server reuses a live one from the same parent to the same child on its own. A citation cites a fact or a relationship once: a second link to the same one is refused with `already_cited`, so what else the record says about it goes on the same item.
6. Marital status is not stored as a fact; it follows from `marriage` and spouse `death` events (and future `divorce`). Keep the record's own word (*soltero*, *soltera*, *casado*, *casada*, *viudo*, *viuda*) in the citation name's notes. *Soltero*/*soltera* on a marriage record creates no extra fact. *Casado*/*casada* on a non-marriage record with no marriage on file creates a `marriage` fact dated `before` the record date, citing the record, when the record names the spouse; the name is linked to a person as rule 4 says, to someone already in the tree only on a clear match. The loader never infers an unnamed spouse from the tree, such as from a child the person shares with someone. *Viudo*/*viuda* (as in *viuda de X*) creates a `marriage` to the late spouse and a `death` for that spouse, both dated `before` the record date and citing the record, under the same condition. A marriage always has two spouses, so when the record does not name the spouse, the loader creates no fact: the word stays in the name's notes, and the citation's notes say the record states an earlier marriage to an unnamed spouse, and for *viudo*/*viuda* that spouse's death. Conflicting statuses (such as *soltero* after a recorded marriage) go in the citation's notes.

## Example: Maribojoc baptism, f. 84, no. 461, 1917

The register is "Maribojoc. Baptism Records December 1915–October 1918". The source's notes hold what describes the whole register: "Parish: Maribojoc. Province: Bohol. Diocese: Cebú. Held by: FamilySearch. Item: 5."

Its "where in the source" is `f. 84, no. 461`, and its FamilySearch repository row holds "where in this copy" `film 007768837, image 113` linked to `https://www.familysearch.org/ark:/61903/1:1:66KN-15FR`. Its date is 14 October 1917, the day the record was made. It records the baptism of Eleuterio Alagon on "catorce de Octubre de mil novecientos diez y siete" in "esta Iglesia de mi cargo, Maribojoc, Provincia de Bohol, Diócesis de Cebú". The parish priest who signs the citation is Geronimo Sofranco, "Cura Párroco de Maribojoc". He did not baptise the child, but his name is on the citation's list like every other. The citation's notes hold what it says that no fact or relationship holds, along with when it was consulted and the date in the page's words: "Printed number: 396, struck through. Margin name: Alagon, Eleuterio. Birth order: el segundo. Fees: P 0.30 to the cura, P 0.05 to the iglesia. Indexed as: Eleuterio Mayon." plus `Accessed: 2026-11-30` and `Date as written: catorce de Octubre de mil novecientos diez y siete`.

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

The register is "Maribojoc Church. Religious Marriage Records 1902–1916", held by FamilySearch. The source's notes are "Parish: Maribojoc. Province: Bohol. Item: 5."

Its "where in the source" is `f. 153, no. 85`, and its FamilySearch copy has "where in this copy" `film 007768840, image 263` linked to `https://www.familysearch.org/ark:/61903/1:1:X71N-VMRP`. Its date is 17 November 1914. It records the marriage of Antonio Alagon and Aleja Ramasola on "diez y siete de Noviembre de mil novecientos catorce" (17 November 1914) in "esta Iglesia de mi cargo, pueblo de Maribojoc". They are the parents in the baptism citation above. The parish priest who signs the citation, Geronimo Sofranco, "Cura Párroco de este pueblo de Maribojoc", performed this marriage ("casé por palabras de presente y velé"). He is a name on this citation's list, linked to the same person as in the baptism citation. The citation's notes hold: "Margin names: Antonio Alagon con Aleja Ramasola. Fees: P 3.50 to the cura, M. Esp. P 0.25, P 0.40 to the iglesia. Banns: precedidas las tres amonestaciones y demas diligencias que previene el Santo Concilio de Trento y leyes civiles. Indexed as: Antonio Alagon; Aleja Ramasola; Agustin Alagon; Tomasa Molinson; Fulgencio Ramasola; Fermina Fanoga." followed by the image link, `Accessed: 2026-12-01` and `Date as written: diez y siete de Noviembre de mil novecientos catorce`.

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
