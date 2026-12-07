# Vocabulary

Every fixed term list in Kapwa is a set of lowercase snake_case strings. The same strings are stored in the database, written to audit rows and exchanged over MCP. There is one list of fact types and one of participant roles, shared by facts and relationships. The record's own word (father, mother, padrino, Fiscal and the like) is kept as written: in `roleAsWritten` beside the fixed role, in a name's description on the citation's list, or in the quoted words of a citation link.

The lists are defined in code in `Vocabulary` (`src/Kapwa.Core/Vocabulary.cs`), and a test fails when this document and the code differ.

## Fact types

| Term | Meaning | Kind |
| --- | --- | --- |
| `baptism` | A baptism a person took part in. | `event` |
| `birth` | A birth. | `event` |
| `legitimacy` | The legitimacy of a person's birth; the value is free text. | `state` |
| `marriage` | A marriage two people took part in. | `event` |
| `residence` | Where a person lived. | `state` |
| `marital_status` | A person's marital status; the value is one of the marital statuses. | `state` |
| `occupation` | A person's occupation; the value is free text. | `state` |
| `death` | A death; the value is the cause, when known. | `event` |
| `burial` | A burial. | `event` |

Only `legitimacy`, `marital_status`, `occupation` and `death` take a value; the server refuses a value on any other type.

## Fact kinds

| Term | Meaning |
| --- | --- |
| `event` | Something that happened on a day. |
| `state` | Something that held for a while. |

## Marital statuses

| Term | Meaning |
| --- | --- |
| `single` | Never married. |
| `married` | Married. |
| `widowed` | The spouse has died. |
| `separated` | Living apart from the spouse. |
| `divorced` | The marriage was dissolved. |

## Participant roles

| Term | Meaning |
| --- | --- |
| `child` | The person a birth, baptism or legitimacy fact is about, or the child in a parent-child pair. |
| `parent` | The parent in a parent-child pair. |
| `spouse` | One of the two people in a marriage. |
| `subject` | The person a fact other than a birth, baptism, legitimacy or marriage is about, such as a residence or an occupation. |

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

A parent-child relationship says the parent stood as parent to the child, and its type says how. The pedigree, and any walk of ancestors or descendants, follows `birth` first, then `adopted`, then `unknown`, using the order only within one type, and never follows `step`, `foster` or `guardian`.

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

## Folio sides

| Term | Meaning |
| --- | --- |
| `recto` | The front of a folio. |
| `verso` | The back of a folio. |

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
| `familysearch` | An identifier from FamilySearch. |

## Search kinds

| Term | Meaning |
| --- | --- |
| `person` | Search for persons by name. |
| `place` | Search for places by name. |
| `source` | Search for sources by title. |
| `repository` | Search for repositories by name. |

## Words for loading

These are working words, not stored terms. The documents use each in one sense only.

| Word | Meaning |
|---|---|
| Repository | An archive, church, library or website that holds sources. It can carry a URL for its own website. |
| Holding | One source held at one repository, with a note saying what is held there and an optional URL that links to that repository's copy of the source. A source lists each repository that holds it through a holding. |
| Citation | One item in a source, such as a baptism or a marriage in a register, with where it is found and the date the record was made. It lists the names it writes and is what a fact or relationship cites. |
| Citation name | One name a citation writes: the spelling, a description in the citation's own words, and an optional link to a person. |
| Citation link | The tie from a fact or relationship to a citation it rests on, with the quoted words and an optional note. |
| Bundle | What is sent for one citation in a single `add_source_bundle` call: the source with its holdings, the citation with its names, and the facts and relationships it states. |
| Batch | One write the server applies in a single transaction, all or nothing. Its rows share a batch ID in the audit table. It is the only unit the server records, shows or reverts. |
| The tree | Everything an instance holds: its people, places, sources and citations. An instance holds one tree. It is a plain word, not a record: it has no ID and no name. |
| To load a citation | To make the calls that put one citation into the tree. This is a verb only: there is no "a load". Loading one citation usually takes several batches: one for each person or place created first, then one for the bundle. Nothing stored ties those batches together. |
| Loader | Whoever loads a citation, a person or an agent. |
| Edited by hand | A row whose latest change was made in the browser. Loading its citation again skips it. |

## Loading rules

The server stores what it is given and computes none of the following. They are the rules for whoever loads a citation, whether a person or an agent.

1. "Natural y vecino" (native and resident) gives the person a residence fact, with the place as written. It also adds a second citation link to the person's birth fact, quoting the same words, and that birth fact gains the place if it had none.
2. A stated age backs a birth year. An age is never stored as a fact or a value. The loader subtracts it from the year of the citation's record date and cites it on the person's birth fact, quoting the age. When the person has no birth fact, the loader writes one dated "about" that year. When the person already has one whose date does not disagree, the citation link is added to it and its date is left alone.
3. A state (legitimacy, residence, marital status or occupation) keeps a date only when the record gives one of its own. Otherwise it has no date, and reads as of the record dates of the citations it cites. A state is one fact, and each record that states it cites it. A different value or place is a new fact.
4. Every name goes on the citation's list. The people the facts and relationships are about are linked to a person, and the person is created if missing. Other names are linked only when a clear match is already in the tree. When the loader cannot tell whether a name is someone already in the tree, it leaves the name unlinked, writes no facts or relationships for that person, and says so in the citation's notes.
5. When a citation states something the tree already holds, the loader cites the existing row and creates nothing. For a fact, the loader points at it with `factId`, or with `sameAs` for a fact earlier in the same bundle; this is done for an event whose date and place do not disagree, and for a state with the same value and place, and a pointed-at fact only has its blanks filled. For a relationship, the server reuses a live one from the same parent to the same child on its own. A fact can cite the same citation twice, with different quoted words.

## Example: Maribojoc baptism, entry number 461, 1917

The register is "Maribojoc. Baptism Records December 1915–October 1918". The source's notes hold what describes the whole register: "Parish: Maribojoc. Province: Bohol. Diocese: Cebú. Held by: FamilySearch. Item: 5."

The citation is entry number 461 on folio 84, film 007768837, image 113, accessed 2026-11-30. Its date is 14 October 1917 ("catorce de Octubre de mil novecientos diez y siete"), the day the record was made. It records the baptism of Eleuterio Alagon on "catorce de Octubre de mil novecientos diez y siete" in "esta Iglesia de mi cargo, Maribojoc, Provincia de Bohol, Diócesis de Cebú". The parish priest who signs the citation is Geronimo Sofranco, "Cura Párroco de Maribojoc". He did not baptise the child, but his name is on the citation's list like every other. The citation's notes hold what it says that no fact or relationship holds: "Printed number: 396, struck through. Margin name: Alagon, Eleuterio. Birth order: el segundo. Fees: P 0.30 to the cura, P 0.05 to the iglesia. Indexed as: Eleuterio Mayon."

The citation lists twelve names. Each has the name as written and, where the citation gives one, a description. Eight are linked to a person:

- Eleuterio Alagon, "niño", linked.
- Antonio Alagon, linked.
- Aleja Ramasola, linked.
- Agustin Alagon, "Abuelos paternos", linked.
- Tomasa Molina, "Abuelos paternos", linked.
- Fulgencio Ramasola, "y maternos", linked.
- Fermina Faviosa, "y maternos", linked.
- Vicente Pantillana, "padrino", not linked.
- Pbro. D. Silvestre Martinez, "con mi licencia bautizó solemnemente", not linked.
- Pantaleon Descallar, "Fiscal", not linked.
- Pedro Echavez, "Sacristán mayor de esta Parroquia", not linked.
- Geronimo Sofranco, "Cura Párroco de Maribojoc", linked. He is found by name in the tree, since he has no FamilySearch ID, and the loader links the name to that person.

The four names without a link are the godfather, the priest who baptised and the two officers of the church. They are on the list with their offices in the descriptions, and no fact is about them.

The citation states six facts, each citing it:

- `baptism` with Eleuterio Alagon as `child`, `roleAsWritten` "niño", dated 14 October 1917 ("catorce de Octubre de mil novecientos diez y siete"), place as written "esta Iglesia de mi cargo, Maribojoc, Provincia de Bohol, Diócesis de Cebú", quoting "con mi licencia bautizó solemnemente". It holds only the child.
- `birth` with Eleuterio Alagon as `child`, dated 9 October 1917 ("nueve de Octubre de mil novecientos diez y siete").
- `legitimacy`, a state, with Eleuterio Alagon as `child`, value "hijo legítimo y de legítimo matrimonio", quoting the same words. It has no date of its own, so it reads as of the citation's date, 14 October 1917.
- `residence` with Antonio Alagon as `subject`, place Jandig, place as written "barrio de Jandig, Municipio de Maribojoc, Provincia de Bohol", quoting those words.
- `residence` with Aleja Ramasola as `subject`, the same place and quoted words.
- `occupation` with Geronimo Sofranco as `subject`, value "Cura Párroco", quoting "Cura Párroco de Maribojoc".

The citation states six relationships, each a `parent_child` citing it:

- Antonio Alagon to Eleuterio Alagon, quoting "hijo legítimo".
- Aleja Ramasola to Eleuterio Alagon, quoting "hijo legítimo".
- Agustin Alagon to Antonio Alagon, quoting "Abuelos paternos".
- Tomasa Molina to Antonio Alagon, quoting "Abuelos paternos".
- Fulgencio Ramasola to Aleja Ramasola, quoting "y maternos".
- Fermina Faviosa to Aleja Ramasola, quoting "y maternos".

The marriage citation below states the last four of these relationships as well. Each is one row that cites both citations. The six people shared by the two citations are Antonio Alagon, Aleja Ramasola, Agustin Alagon, Tomasa Molina, Fulgencio Ramasola and Fermina Faviosa, and each is one person found by FamilySearch ID. Geronimo Sofranco is the seventh shared person. The signature and the name of the maternal grandmother are uncertain at the zoom used and are stored as read.

## Example: Maribojoc marriage, entry number 85, 1914

The register is "Maribojoc Church. Religious Marriage Records 1902–1916", held by FamilySearch. The source's notes are "Parish: Maribojoc. Province: Bohol. Item: 5."

The citation is entry number 85 on folio 153, film 007768840, image 263, accessed 2026-12-01, with FamilySearch record ID 1:1:X71N-VMRP. It records the marriage of Antonio Alagon and Aleja Ramasola on "diez y siete de Noviembre de mil novecientos catorce" (17 November 1914) in "esta Iglesia de mi cargo, pueblo de Maribojoc". Its date is 17 November 1914. They are the parents in the baptism citation above. The parish priest who signs the citation, Geronimo Sofranco, "Cura Párroco de este pueblo de Maribojoc", performed this marriage ("casé por palabras de presente y velé"). He is a name on this citation's list, linked to the same person as in the baptism citation. The citation's notes hold: "Margin names: Antonio Alagon con Aleja Ramasola. Fees: P 3.50 to the cura, M. Esp. P 0.25, P 0.40 to the iglesia. Banns: precedidas las tres amonestaciones y demas diligencias que previene el Santo Concilio de Trento y leyes civiles. Indexed as: Antonio Alagon; Aleja Ramasola; Agustin Alagon; Tomasa Molinson; Fulgencio Ramasola; Fermina Fanoga."

The citation lists nine names. Seven are linked to a person:

- Antonio Alagon, "soltero", linked.
- Aleja Ramasola, "soltera", linked.
- Agustin Alagon, "del Barrio de Jandig", linked.
- Tomasa Molinsa, "del Barrio de Jandig", linked to the person Tomasa Molina.
- Fulgencio Ramasola, "del Barrio de Jandig", linked.
- Fermina Favioso, "del Barrio de Jandig", linked to the person Fermina Faviosa.
- Geronimo Sofranco, "Cura Párroco de este pueblo de Maribojoc", linked.
- José Cabanura, "testigos de este matrimonio, ambos naturales y vecinos de este pueblo", not linked.
- Josefa Molmisa, "testigos de este matrimonio, ambos naturales y vecinos de este pueblo", not linked.

The citation states these facts, each citing it. The groom's profile already holds an unsourced birth fact, "about 1891", from FamilySearch.

- `marriage` with Antonio Alagon and Aleja Ramasola as `spouse`, dated 17 November 1914, place Maribojoc, place as written "esta Iglesia de mi cargo, pueblo de Maribojoc", quoting "casé por palabras de presente y velé".
- The groom's existing `birth` fact, cited with the quoted words "veintitres años de edad". Its date is left alone.
- The same birth fact cited a second time, quoting "natural y vecino de este pueblo". It gains the place Maribojoc, with place as written "natural y vecino de este pueblo".
- `birth` with Aleja Ramasola as `child`, created by this citation, dated about 1893, quoting "veintiun años de edad".
- The bride's birth fact cited a second time, quoting "natural y vecina de este mismo pueblo". It gains the place Maribojoc, with place as written "natural y vecina de este mismo pueblo".
- `marital_status` with Antonio Alagon as `subject`, value `single`, quoting "soltero".
- `marital_status` with Aleja Ramasola as `subject`, value `single`, quoting "soltera".
- `residence` with Antonio Alagon as `subject`, place Maribojoc, place as written "natural y vecino de este pueblo", quoting those words.
- `residence` with Aleja Ramasola as `subject`, place Maribojoc, place as written "natural y vecina de este mismo pueblo", quoting those words.
- `residence`, place Jandig, place as written "del Barrio de Jandig", quoting those words, once for each of Agustin Alagon, Tomasa Molina, Fulgencio Ramasola and Fermina Faviosa as `subject`.
- The priest's `occupation` fact, "Cura Párroco", created by the baptism citation, is cited here instead of a new fact being made, quoting "Cura Párroco de este pueblo de Maribojoc". It reads as of both citations' dates.

The citation states four relationships, each citing it:

- `parent_child` from Agustin Alagon to Antonio Alagon, quoting "hijo de".
- `parent_child` from Tomasa Molina to Antonio Alagon, quoting "hijo de".
- `parent_child` from Fulgencio Ramasola to Aleja Ramasola, quoting "hija de".
- `parent_child` from Fermina Faviosa to Aleja Ramasola, quoting "hija de".

The four parent-to-child relationships are the ones the baptism citation states too, so each is one row citing both citations. The loader finds them by the people alone and the server reuses them. Eleuterio's baptism citation also gives each of the two parents a residence from "barrio de Jandig", and this citation gives Antonio and Aleja one from "natural y vecino de este pueblo", Antonio and Aleja each have two residence facts because the places differ, Jandig from the baptism citation and Maribojoc from this one, each read as of its own citation's date.

Some readings are uncertain at the zoom used and are stored as read: the groom's mother "Tomasa Molinsa" (Molina in the family tree), the bride's mother "Fermina Favioso" (Faviosa in the tree), the witnesses "José Cabanura" and "Josefa Molmisa", the fee label "M. Esp." and the folio number 153.
