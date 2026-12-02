# Vocabulary

Every fixed term list in Kapwa is a set of lowercase snake_case strings. The same strings are stored in the database, written to audit rows and exchanged over MCP. Claims, facts and relationships share one vocabulary, so a `baptism` claim promotes to a `baptism` fact. The word a record itself uses (father, mother, padrino, Fiscal and the like) is kept as written in `roleAsWritten`, beside the fixed role.

The lists are defined in code in `Vocabulary` (`src/Kapwa.Core/Vocabulary.cs`), and a test fails when this document and the code differ.

## Claim types

| Term | Meaning |
| --- | --- |
| `baptism` | A record says a person was baptised, with the date, the place and the people present. |
| `birth` | A record says a person was born, with the date. |
| `legitimacy` | A record says whether a person was born within marriage. |
| `parent_child` | A record names one person as the parent of another. |
| `marriage` | A record says two people were married, with the date, the place and the people present. |
| `residence` | A record says where a person lived. |
| `couple` | A record names two people as a couple. |

## Fact types

| Term | Meaning | Kind |
| --- | --- | --- |
| `baptism` | A baptism a person took part in. | `event` |
| `birth` | A birth. | `event` |
| `legitimacy` | The legitimacy of a person's birth. | `state` |
| `marriage` | A marriage two people took part in. | `event` |
| `residence` | Where a person lived. | `state` |
| `marital_status` | A person's marital status; the value is one of the marital statuses. | `state` |
| `occupation` | A person's occupation; the value is free text. | `state` |
| `death` | A death; the value is the cause, when known. | `event` |
| `burial` | A burial. | `event` |

A `parent_child` claim has no fact type: it promotes to a relationship. A `couple` claim has none either: it promotes to a relationship too.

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
| `child` | The person the event or relationship is about, or the child in a parent-child pair. |
| `parent` | The parent in a parent-child pair. |
| `godparent` | A person who sponsored the child at baptism (padrino, madrina). |
| `officiant` | The person who performed the baptism or the marriage. |
| `witness` | A person who was present and is named in the record. |
| `spouse` | One of the two people in a marriage or a couple. |
| `subject` | The one person a single-person fact, such as a residence, is about. |

## Information quality

| Term | Meaning |
| --- | --- |
| `primary` | The informant saw the event. |
| `secondary` | The informant learned of the event from others, or recorded it after the fact. |
| `undetermined` | It is not known which. |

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

## Relationship kinds

| Term | Meaning |
| --- | --- |
| `parent_child` | A directed relationship from a parent to a child. |
| `couple` | A relationship between two spouses, from the first named to the second. |

## Relationship types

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

## Identity link confidence

| Term | Meaning |
| --- | --- |
| `low` | The match between a record-person and a person is a weak one. |
| `medium` | The match is a fair one. |
| `high` | The match is a strong one. |

## Identity link statuses

| Term | Meaning |
| --- | --- |
| `asserted` | The record-person is taken to be the person. |
| `rejected` | The record-person was taken to be the person and no longer is. |

## Support stances

| Term | Meaning |
| --- | --- |
| `supports` | The claim backs the conclusion. |
| `contradicts` | The claim goes against the conclusion. |

## Support target types

| Term | Meaning |
| --- | --- |
| `fact` | The conclusion a claim supports is a fact. |
| `relationship` | The conclusion a claim supports is a relationship. |

## Folio sides

| Term | Meaning |
| --- | --- |
| `recto` | The front of a folio. |
| `verso` | The back of a folio. |

## Couple relationship types

| Term | Meaning |
| --- | --- |
| `marriage` | The two people are married. This is the default. |
| `unknown` | The kind of tie between the two people is not known. |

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

## Example: Maribojoc baptism entry 461, 1917

The entry is number 461 on folio 84 of the Maribojoc baptism register for December 1915 to October 1918 (Bohol, diocese of Cebú), film 007768837, image 113. It records the baptism of Eleuterio Alagon on "catorce de Octubre de mil novecientos diez y siete" in "esta Iglesia de mi cargo, Maribojoc, Provincia de Bohol, Diócesis de Cebú". The parish priest who signs the entry is Geronimo Sofranco, "Cura Párroco de Maribojoc". He did not baptise the child, so he is not a record-person: his name and title are the informant of the baptism, birth and legitimacy claims. The signature and the name of the maternal grandmother are uncertain at the zoom used and are stored as read.

The entry has eleven record-persons: Eleuterio Alagon, Antonio Alagon, Aleja Ramasola, Agustin Alagon, Tomasa Molina, Fulgencio Ramasola, Fermina Faviosa, Vicente Pantillana, Pbro. D. Silvestre Martinez, Pantaleon Descallar and Pedro Echavez. It yields nine claims:

- `baptism` (quality `primary`, date as written above, place as written above), with five participants:
  - Eleuterio Alagon as `child` and principal, `roleAsWritten` "niño".
  - Vicente Pantillana as `godparent`, `roleAsWritten` "padrino".
  - Pbro. D. Silvestre Martinez as `officiant`, `roleAsWritten` "con mi licencia bautizó solemnemente".
  - Pantaleon Descallar as `witness`, `roleAsWritten` "Fiscal".
  - Pedro Echavez as `witness`, `roleAsWritten` "Sacristán mayor de esta Parroquia".
- `birth` (quality `secondary`, date as written "nueve de Octubre de mil novecientos diez y siete"), with Eleuterio Alagon as `child` and principal, `roleAsWritten` "niño".
- `legitimacy` (quality `secondary`, value "hijo legítimo y de legítimo matrimonio"), with Eleuterio Alagon as `child` and principal.
- `parent_child` with Antonio Alagon as `parent` and Eleuterio Alagon as `child`, `roleAsWritten` "hijo legítimo".
- `parent_child` with Aleja Ramasola as `parent` and Eleuterio Alagon as `child`, `roleAsWritten` "hijo legítimo".
- `parent_child` with Agustin Alagon as `parent`, `roleAsWritten` "Abuelos paternos", and Antonio Alagon as `child`.
- `parent_child` with Tomasa Molina as `parent`, `roleAsWritten` "Abuelos paternos", and Antonio Alagon as `child`.
- `parent_child` with Fulgencio Ramasola as `parent`, `roleAsWritten` "y maternos", and Aleja Ramasola as `child`.
- `parent_child` with Fermina Faviosa as `parent`, `roleAsWritten` "y maternos", and Aleja Ramasola as `child`.

What the entry says beyond the claims stays in the citation's `fields`:

- `printedNumber`: "396, struck through".
- `marginName`: "Alagon, Eleuterio".
- `birthOrder`: "el segundo".
- `parentsResidence`: "barrio de Jandig, Municipio de Maribojoc, Provincia de Bohol".
- `feeCura`: "P 0.30" and `feeIglesia`: "P 0.05".
- `indexedAs`: "Eleuterio Mayon".
- `signedBy`: "Geronimo Sofranco".

## Example: Maribojoc marriage entry 85, 1914

The entry is number 85 of "Maribojoc Church. Religious Marriage Records 1902–1916" (Bohol), film 007768840, item 5, image 263, on folio 153. It records the marriage of Antonio Alagon and Aleja Ramasola on "diez y siete de Noviembre de mil novecientos catorce" (17 November 1914) in "esta Iglesia de mi cargo, pueblo de Maribojoc". They are the parents in the baptism entry above. The parish priest who signs the entry, Geronimo Sofranco, "Cura Párroco de este pueblo de Maribojoc", performed this marriage ("casé por palabras de presente y velé"), so here he is a record-person with the role `officiant` as well as the informant of the claims.

The entry has nine record-persons: Antonio Alagon, Aleja Ramasola, Agustin Alagon, Tomasa Molinsa, Fulgencio Ramasola, Fermina Favioso, Geronimo Sofranco, José Cabanura and Josefa Molmisa. It yields fourteen claims:

- `marriage` (quality `primary`, date as written above, place as written above), with five participants:
  - Antonio Alagon as `spouse` and principal, `roleAsWritten` "soltero".
  - Aleja Ramasola as `spouse` and principal, `roleAsWritten` "soltera".
  - Geronimo Sofranco as `officiant`, `roleAsWritten` "casé por palabras de presente y velé".
  - José Cabanura as `witness`, `roleAsWritten` "testigos de este matrimonio".
  - Josefa Molmisa as `witness`, `roleAsWritten` "testigos de este matrimonio".
- `couple` (quality `primary`), with Antonio Alagon and Aleja Ramasola as `spouse`. It promotes to a relationship, not a fact.
- `parent_child` (quality `secondary`) with Agustin Alagon as `parent` and Antonio Alagon as `child`, `roleAsWritten` "hijo de".
- `parent_child` with Tomasa Molinsa as `parent` and Antonio Alagon as `child`, `roleAsWritten` "hijo de".
- `parent_child` with Fulgencio Ramasola as `parent` and Aleja Ramasola as `child`, `roleAsWritten` "hija de".
- `parent_child` with Fermina Favioso as `parent` and Aleja Ramasola as `child`, `roleAsWritten` "hija de".
- `residence` (quality `secondary`), each with one participant as `subject` and principal:
  - Antonio Alagon, place as written "natural y vecino de este pueblo".
  - Aleja Ramasola, place as written "natural y vecina de este mismo pueblo".
  - Agustin Alagon, Tomasa Molinsa, Fulgencio Ramasola and Fermina Favioso, each with place as written "del Barrio de Jandig".
  - José Cabanura and Josefa Molmisa, each with place as written "ambos naturales y vecinos de este pueblo".

What the entry says beyond the claims stays in the citation's `fields`. Ages and civil status stay there because there is no claim type for them:

- `marginNames`: "Antonio Alagon con Aleja Ramasola".
- `feeCura`: "P 3.50", `feeOther`: "M. Esp. P 0.25" and `feeIglesia`: "P 0.40".
- `groomAge`: "veintitres años de edad" and `brideAge`: "veintiun años de edad".
- `groomStatus`: "soltero" and `brideStatus`: "soltera".
- `banns`: "precedidas las tres amonestaciones y demas diligencias que previene el Santo Concilio de Trento y leyes civiles".
- `indexedAs`: "Antonio Alagon; Aleja Ramasola; Agustin Alagon; Tomasa Molinson; Fulgencio Ramasola; Fermina Fanoga".
- `signedBy`: "Geronimo Sofranco".

Some readings are uncertain at the zoom used and are stored as read: the groom's mother "Tomasa Molinsa" (Molina in the family tree), the bride's mother "Fermina Favioso" (Faviosa in the tree), the witnesses "José Cabanura" and "Josefa Molmisa", the fee label "M. Esp." and the folio number 153.
