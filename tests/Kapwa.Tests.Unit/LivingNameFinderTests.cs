using Kapwa.Core;
using Kapwa.Core.Issues;

using Xunit;

namespace Kapwa.Tests.Unit;

public class LivingNameFinderTests
{
    [Fact]
    public void Finds_whole_names_whatever_their_case_accents_and_punctuation()
    {
        Guid ana = Guid.NewGuid();
        LivingNameFinder written = new([new LivingName(ana, "Ana Reyes", [])]);
        Assert.Equal([ana], written.PeopleIn("Photo_of_ANA-REYES.jpg"));
        Assert.Equal([ana], written.PeopleIn("Aná Reyes"));
        Assert.Equal([ana], written.PeopleIn("Baptism of ana,\nreyes."));
        Assert.Equal([ana], written.PeopleIn(null, "scan.jpg", "Ana Reyes"));
        foreach (string other in new[] { "Diana Reyes", "Ana Reyesville", "Ana", "Reyes Ana", "Ana" })
        {
            Assert.Empty(written.PeopleIn(other));
        }

        LivingNameFinder middle = new(
        [
            new LivingName(ana, "Ana Maria Reyes", [(Vocabulary.Given, "Ana Maria"), (Vocabulary.Surname, "Reyes")]),
        ]);
        Assert.Equal([ana], middle.PeopleIn("Ana Reyes"));
        Assert.Equal([ana], middle.PeopleIn("Ana Maria Reyes"));
        Assert.Empty(middle.PeopleIn("Maria Reyes"));

        LivingNameFinder two = new(
        [
            new LivingName(ana, "Ana", [(Vocabulary.Given, "Ana"), (Vocabulary.PaternalSurname, "Reyes"), (Vocabulary.MaternalSurname, "Santos")]),
        ]);
        foreach (string named in new[] { "Ana Reyes", "Ana Santos", "Ana Reyes Santos" })
        {
            Assert.Equal([ana], two.PeopleIn(named));
        }

        // All the given names go with each surname too, not only the first, whether one part holds them or several.
        (string Type, string Value)[] surnames = [(Vocabulary.PaternalSurname, "Reyes"), (Vocabulary.MaternalSurname, "Santos")];
        (string Type, string Value)[][] givens =
        [
            [(Vocabulary.Given, "Ana Maria")],
            [(Vocabulary.Given, "Ana"), (Vocabulary.Given, "Maria")],
            [(Vocabulary.Given, "Ana"), (Vocabulary.Middle, "Maria")],
        ];
        foreach ((string Type, string Value)[] given in givens)
        {
            LivingNameFinder longer = new([new LivingName(ana, "Ana Maria Reyes Santos", [.. given, .. surnames])]);
            foreach (string named in new[] { "Ana Maria Reyes", "Ana Maria Santos", "Ana Maria Reyes Santos", "Ana Reyes" })
            {
                Assert.Equal([ana], longer.PeopleIn(named));
            }

            Assert.Empty(longer.PeopleIn("Maria Reyes"));
        }

        // A middle name can be left out where there are several given ones.
        LivingNameFinder withMiddle = new(
        [
            new LivingName(
                ana, "Ana Maria Luz Reyes", [(Vocabulary.Given, "Ana Maria"), (Vocabulary.Middle, "Luz"), (Vocabulary.Surname, "Reyes")]),
        ]);
        Assert.Equal([ana], withMiddle.PeopleIn("Ana Maria Reyes"));

        // A surname is found with its prefix and without it.
        LivingNameFinder prefixed = new(
        [
            new LivingName(ana, "Ana", [(Vocabulary.Given, "Ana"), (Vocabulary.SurnamePrefix, "de la"), (Vocabulary.Surname, "Cruz")]),
        ]);
        Assert.Equal([ana], prefixed.PeopleIn("Ana de la Cruz"));
        Assert.Equal([ana], prefixed.PeopleIn("ANA CRUZ"));
        Assert.Empty(prefixed.PeopleIn("Ana de la"));

        // With several prefixes, each goes with the surname it stands before.
        LivingNameFinder twicePrefixed = new(
        [
            new LivingName(
                ana,
                "Ana",
                [
                    (Vocabulary.Given, "Ana"),
                    (Vocabulary.SurnamePrefix, "de la"),
                    (Vocabulary.PaternalSurname, "Cruz"),
                    (Vocabulary.SurnamePrefix, "del"),
                    (Vocabulary.MaternalSurname, "Rosario"),
                ]),
        ]);
        foreach (string named in new[]
        {
            "Ana de la Cruz", "Ana del Rosario", "Ana Cruz", "Ana Rosario", "Ana Cruz Rosario", "Ana de la Cruz del Rosario",
        })
        {
            Assert.Equal([ana], twicePrefixed.PeopleIn(named));
        }

        Assert.Empty(twicePrefixed.PeopleIn("Ana de la del Cruz"));

        // Everyone a text names, each once.
        Guid ben = Guid.NewGuid();
        LivingNameFinder both = new([new LivingName(ana, "Ana Reyes", []), new LivingName(ben, "Ben Cruz", []), new LivingName(ana, "Ana Reyes", [])]);
        Assert.Equal(new[] { ana, ben }.Order(), both.PeopleIn("Ana Reyes and Ben Cruz, and Ana Reyes again").Order());
    }
}
