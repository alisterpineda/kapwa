# Modelling errors

The phase and revision names in the entries below are from the plan's earlier versions, which git keeps.

This is the log of places where the data model cannot say what a record says, or says it wrongly. Add an item when you meet one while browsing the tree in the web app, or while loading citations. Do not log typing mistakes in a transcription: fix those in the tree.

Name the record in the item, such as the citation by its source and "where in the source" and the person or name it is about, so the record can be found again.

The items are edited by hand, one per error, in this format:

```
## <short heading>

Record: <the record, named so it can be found again>

Status: <open, fixed in Phase N, or withdrawn in Phase N>

What is wrong: <what the model cannot express, or expresses wrongly>

What the record says: <what the source actually states>
```

The items fed the cleanup of Phase 2b, which [docs/kapwa-plan.md](kapwa-plan.md) built from the two loaded citations. An item marked fixed or withdrawn stays as the record of what was wrong. New items come from the research loaded since.

## Support links cannot target a name

Record: none, this is about the vocabulary and not one record. The record-person's name and the citation's identity link showed it on any citation page.

Status: withdrawn in Phase 2b. Decision 19 of [docs/kapwa-plan.md](kapwa-plan.md) no longer lets a name cite a citation, because the linked citation name already shows which citation spells a person which way. The support link and the claim are gone as well.

What is wrong: decision 19 of [docs/kapwa-plan.md](kapwa-plan.md) said a support link ties a claim to "the name, fact or relationship it bears on". The code did not allow a name: `Vocabulary.SupportTargetTypes` held only `fact` and `relationship`. A name was also out of reach from the other side, because a support link ran from a claim and no claim type stated a name. So no evidence could be attached to a name as a conclusion.

What the record says: a citation spells a person's name as written, and the identity link from that record-person to a tree person already tied the spelling to its citation. The person page showed these under Names, in "As written in records": each asserted record-person's name as written, linked to its citation. It did not show a name's own support, since none could exist.

## Ages and civil status had no place but template fields

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: The marriage citation's ages and the couple's civil status were kept as text in the citation's template fields, `groomAge`, `brideAge` and the like. No fact could hold them, so nothing in the tree rested on them. Now the age backs a birth year on the person's birth fact, and civil status is a marital status fact.

What the record says: The groom is "soltero" and "veintitres años de edad", the bride "soltera" and "veintiun años de edad". Both are single on 17 November 1914, and the ages give birth years of about 1891 and about 1893.

## Godparents, witnesses and officiants were participants of the fact

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: The baptism and marriage facts listed the godfather, the priest who baptised, the church officers and the marriage witnesses as participants with the roles godparent, officiant and witness. A fact about one child's baptism then held six people, and the fact said nothing about who was named only because they were present. Now such people are names on the citation's list, with their office or part in the description, and the fact holds only the people it is about.

What the record says: Vicente Pantillana is "padrino", Pbro. D. Silvestre Martinez baptised "con mi licencia", Pantaleon Descallar is "Fiscal" and Pedro Echavez "Sacristán mayor de esta Parroquia". In the marriage citation José Cabanura and Josefa Molmisa are "testigos de este matrimonio". None of them is a party to the event.

## "Natural y vecino" was stored as a residence only

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: A phrase such as "natural y vecino de este pueblo" says both where the person was born and where they lived, but the old model kept it as one residence and gave the birth no place. Now the loader writes a residence fact and adds a second citation link to the person's birth fact, which gains the place.

What the record says: The groom is "natural y vecino de este pueblo" and the bride "natural y vecina de este mismo pueblo". Both were born in Maribojoc and living there on 17 November 1914.

## A state had no date

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: Legitimacy, residence, marital status and occupation are true over a stretch of time, but a state had only the date of an event or none. Two residences of the same person could not be told apart. Now each state is dated with the citation's date, meaning "stated on", and the same value stated on a different date is a new fact.

What the record says: Antonio Alagon is of "barrio de Jandig" on 14 October 1917 and "natural y vecino de este pueblo" on 17 November 1914. Those are two residences stated on two dates.

## The same parent and child were two relationships when two citations named them

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: Each citation created its own relationship, so Agustin Alagon as father of Antonio Alagon appeared twice, once from the baptism citation and once from the marriage citation. Now a relationship cites every citation that states it, and the server reuses the relationship between the same two people instead of writing a second.

What the record says: Both citations state the same four parent-to-child links: Agustin Alagon and Tomasa Molina to Antonio, and Fulgencio Ramasola and Fermina Faviosa to Aleja. They are one fact about the family, stated twice.

## The priest who signed a citation was free text on each claim

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: The priest's name and title were kept as the informant text on each claim, so Geronimo Sofranco was not a person and the two citations could not be shown to name the same man. Now he is a name on each citation's list, linked to one person, with his occupation as a fact citing each citation.

What the record says: He signs as "Cura Párroco de Maribojoc" in 1917 and "Cura Párroco de este pueblo de Maribojoc" in 1914. He performed the marriage and did not baptise the child.

## The groom's birth year was unsourced although the citation states his age

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: The marriage citation gives the groom's age, but nothing could cite it, so his birth fact, "about 1891" from FamilySearch, showed as unsourced. Now the birth fact cites the marriage citation, quoting the age, and keeps its date.

What the record says: "Veintitres años de edad" on 17 November 1914 puts his birth about 1891.

## The parents' residence in the baptism citation was a template field

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: The parents' residence was kept as `parentsResidence` text in the citation's fields, so neither parent had a residence fact. Now each parent has a residence fact from the citation.

What the record says: Antonio Alagon and Aleja Ramasola are of "barrio de Jandig, Municipio de Maribojoc, Provincia de Bohol" on 14 October 1917.

## A source was tied to one kind of record by its template

Record: none, the tree was reset in Phase 2b

Status: fixed in Phase 2b

What is wrong: A source carried a template that fixed the fields of its citations, so the register's details and the citation's details lived in fields only that kind of record had. A new kind of record needed a new template. Now a source has one notes text and a citation has one notes text, for whatever the record says that no fact or relationship holds.

What the record says: The baptism register is held by FamilySearch, item 5, and its citation has a printed number, a margin name, a birth order and fees. The marriage register has its own banns and fees. Neither fits the other's fields.

## Legitimacy as a free-text state fact produced boilerplate rows

Record: none, this is about the vocabulary and not one record.

Status: fixed (removed `legitimacy` as a built-in fact type)

What is wrong: Modelling `legitimacy` as a free-text state fact created a separate fact row for routine boilerplate phrases such as *hijo legítimo*, *hija legítima*, and *hijo legítimo y de legítimo matrimonio*. Because wording varied from record to record, those rows could not be deduplicated cleanly and added noise to person and citation pages without carrying genealogical information beyond the parent-child relationships. Legitimacy is no longer a built-in fact type; notable cases (*hijo natural*, *expósito*, *legitimado*, or conflicting records) are recorded in birth/baptism, relationship, or citation notes instead.

What the record says: Parish baptism and marriage registers routinely describe children as "hijo legítimo" or "hijo legítimo y de legítimo matrimonio" as standard formula, whereas exceptional statuses such as *hijo natural*, *expósito*, or *legitimado* are the cases worth noting in context.

## Marital status as a state fact duplicated citation descriptions and events

Record: none, this is about the vocabulary and not one record.

Status: fixed (removed `marital_status` as a built-in fact type)

What is wrong: Modelling `marital_status` as a built-in state fact (added in Phase 2b) stored an independent state row that duplicated information already carried in the citation name's description and implied by `marriage` and spouse `death` facts (and future `divorce`). Marital status is no longer a built-in fact type, and the `marital_statuses` term list is removed. Under the event-based loading rules, the record's own word (*soltero*, *soltera*, *casado*, *casada*, *viudo*, *viuda*) stays in the citation name's description; *soltero*/*soltera* on a marriage record creates no extra fact; *casado*/*casada* on a non-marriage record with no marriage on file creates a `marriage` fact dated `before` the record date, citing the record, when the record names the spouse, never inferring an unnamed spouse from the tree; *viudo*/*viuda* (as in *viuda de X*) creates a `marriage` to the late spouse and a `death` for that spouse, both dated `before` the record date and citing the record, under the same condition; when the record does not name the spouse, no fact is created and the citation's notes say the record states an earlier marriage to an unnamed spouse, and for *viudo*/*viuda* that spouse's death; and conflicting statuses (such as *soltero* after a recorded marriage) go in the citation's notes.

What the record says: In the 1914 Maribojoc marriage register, Antonio Alagon is described as "soltero" and Aleja Ramasola as "soltera", which belong on their citation name descriptions alongside the `marriage` event itself, while *casado*/*casada* or *viudo*/*viuda de X* on non-marriage records state prior `marriage` and spouse `death` events rather than an independent state fact.

## A citation name kept where someone lived and lost who they were in the record

Record: the 1914 Maribojoc marriage citation, f. 153, no. 85, and its names Agustin Alagon, Tomasa Molinsa, Fulgencio Ramasola and Fermina Favioso.

Status: fixed in revision 17 (a citation name's description became its notes)

What is wrong: A citation name's description asked for the record's own words. The record says who the parents are only by where it writes their names, so their descriptions held the one phrase it gives them, "del Barrio de Jandig", and the citation's list of names did not say that they are the groom's and the bride's parents. For a linked name that part showed only through the relationships citing the citation; for an unlinked name, which takes no facts or relationships, it was lost. The field is now notes, which say first who the person is in the record, in the loader's words, then the record's words in quotes. A fixed list of roles was not added: each kind of record has its own cast, and nothing reads a role.

What the record says: it names the groom's parents and the bride's parents beside each spouse, and says of all four only that they are "del Barrio de Jandig".
