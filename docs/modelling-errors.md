# Modelling errors

This is the log of places where the data model cannot say what a record says, or says it wrongly. Add an entry when you meet one while browsing a tree in the web app, or while loading entries. Do not log typing mistakes in a transcription: fix those in the tree.

The person, citation and pedigree pages of the web app show a record reference (the record type and its ID) with a "Copy" button. Paste it into the entry, so the record can be found again.

The entries are edited by hand, one per error, in this format:

```
## <short heading>

Record: <the pasted record reference>

What is wrong: <what the model cannot express, or expresses wrongly>

What the record says: <what the source actually states>
```

The entries feed the review of the real schema and code after Phase 1b, which [docs/kapwa-plan.md](kapwa-plan.md) schedules against the two loaded entries.

## Support links cannot target a name

Record: none, this is about the vocabulary and not one record. The record-person's name and the entry's identity link show it on any citation page.

What is wrong: decision 19 of [docs/kapwa-plan.md](kapwa-plan.md) says a support link ties a claim to "the name, fact or relationship it bears on". The code does not allow a name: `Vocabulary.SupportTargetTypes` holds only `fact` and `relationship`. A name is also out of reach from the other side, because a support link runs from a claim and no claim type states a name. So no evidence can be attached to a name as a conclusion.

What the record says: an entry spells a person's name as written, and the identity link from that record-person to a tree person already ties the spelling to its entry. The person page shows these under Names, in "As written in records": each asserted record-person's name as written, linked to its citation. It does not show a name's own support, since none can exist.
