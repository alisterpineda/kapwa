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

## Fact types

| Term | Meaning |
| --- | --- |
| `baptism` | A baptism a person took part in. |
| `birth` | A birth. |
| `legitimacy` | The legitimacy of a person's birth. |

A `parent_child` claim has no fact type: it promotes to a relationship.

## Participant roles

| Term | Meaning |
| --- | --- |
| `child` | The person the event or relationship is about, or the child in a parent-child pair. |
| `parent` | The parent in a parent-child pair. |
| `godparent` | A person who sponsored the child at baptism (padrino, madrina). |
| `officiant` | The person who performed the baptism. |
| `witness` | A person who was present and is named in the record. |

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
