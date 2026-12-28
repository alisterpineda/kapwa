using Kapwa.Core;
using Kapwa.Core.Reads;

using Xunit;

namespace Kapwa.Tests.Unit;

public class KinWordsTests
{
    [Theory]
    [InlineData(3, 0, "male", "great-grandfather")]
    [InlineData(4, 0, "female", "great-great-grandmother")]
    [InlineData(5, 0, "male", "3× great-grandfather")]
    [InlineData(3, 0, "unknown", "great-grandparent")]
    [InlineData(0, 3, "female", "great-granddaughter")]
    [InlineData(3, 1, "female", "great-aunt")]
    [InlineData(3, 1, "other", "grandparent's sibling")]
    [InlineData(1, 3, "male", "great-nephew")]
    [InlineData(2, 2, "male", "first cousin")]
    [InlineData(3, 2, "female", "first cousin once removed")]
    [InlineData(2, 3, null, "first cousin once removed")]
    [InlineData(3, 5, "male", "second cousin twice removed")]
    [InlineData(12, 12, "male", "11th cousin")]
    [InlineData(1, 1, "male", "half-brother", true)]
    [InlineData(3, 1, "male", "half great-uncle", true)]
    [InlineData(2, 2, "female", "half first cousin", true)]
    [InlineData(3, 1, "other", "grandparent's half-sibling", true)]
    [InlineData(1, 4, "unknown", "half-sibling's great-grandchild", true)]
    public void Names_a_line_by_its_generations_and_sex(int up, int down, string? sex, string word, bool half = false)
    {
        Assert.Equal(word, KinWords.Of(Line(up, down, half: half), sex, null));
    }

    [Theory]
    [InlineData(Vocabulary.Adopted, 1, 0, "male", "adoptive father")]
    [InlineData(Vocabulary.Adopted, 1, 0, "female", "adoptive mother")]
    [InlineData(Vocabulary.Adopted, 1, 0, null, "adoptive parent")]
    [InlineData(Vocabulary.Adopted, 0, 1, "male", "adopted son")]
    [InlineData(Vocabulary.Adopted, 0, 1, "female", "adopted daughter")]
    [InlineData(Vocabulary.Adopted, 0, 1, "other", "adopted child")]
    [InlineData(Vocabulary.Step, 1, 0, "male", "stepfather")]
    [InlineData(Vocabulary.Step, 1, 0, "unknown", "stepparent")]
    [InlineData(Vocabulary.Step, 0, 1, "female", "stepdaughter")]
    [InlineData(Vocabulary.Step, 0, 1, null, "stepchild")]
    [InlineData(Vocabulary.Foster, 1, 0, "female", "foster mother")]
    [InlineData(Vocabulary.Foster, 0, 1, "male", "foster son")]
    [InlineData(Vocabulary.Guardian, 1, 0, "female", "guardian")]
    [InlineData(Vocabulary.Guardian, 0, 1, "male", "ward")]
    [InlineData(Vocabulary.Adopted, 3, 0, "male", "great-grandfather")]
    public void Names_direct_ties_by_their_type(string type, int up, int down, string? sex, string word)
    {
        Assert.Equal(word, KinWords.Of(Line(up, down, type), sex, null));
    }

    [Theory]
    [InlineData(true, "spouse", false, 0, 0, "female", "female", "wife")]
    [InlineData(true, "spouse", true, 0, 0, "female", "female", "former wife")]
    [InlineData(true, "partner", false, 0, 0, "male", "male", "partner")]
    [InlineData(true, "co_parent", false, 0, 0, "female", "female", "co-parent")]
    [InlineData(false, "co_parent", false, 3, 1, "female", "male", "great-uncle's co-parent")]
    [InlineData(true, "spouse", false, 1, 0, "male", "female", "father-in-law")]
    [InlineData(false, "spouse", false, 0, 1, "male", "female", "son-in-law")]
    [InlineData(true, "spouse", false, 1, 1, "female", "male", "sister-in-law")]
    [InlineData(false, "spouse", false, 1, 1, "female", "male", "sister-in-law")]
    [InlineData(false, "spouse", false, 3, 1, "female", "male", "great-uncle's wife")]
    [InlineData(false, "spouse", true, 3, 1, "female", "male", "great-uncle's former wife")]
    [InlineData(true, "spouse", false, 2, 0, "male", "female", "wife's grandfather")]
    [InlineData(true, "partner", false, 1, 0, "male", "female", "partner's father")]
    [InlineData(false, "spouse", true, 0, 1, "male", "female", "daughter's former husband")]
    [InlineData(true, "spouse", false, 1, 1, "male", "female", "wife's half-brother", true)]
    public void Names_a_couple_at_either_end(
        bool onPersonSide, string relation, bool ended, int up, int down, string otherSex, string partnerSex, string word, bool half = false)
    {
        KinCoupleLink couple = new(onPersonSide, new KinCouple(Guid.NewGuid(), Guid.NewGuid(), relation, ended), []);

        Assert.Equal(word, KinWords.Of(Line(up, down, half: half) with { Couple = couple }, otherSex, partnerSex));
    }

    [Theory]
    [InlineData(1, 2, "parents")]
    [InlineData(2, 1, "grandparent")]
    [InlineData(5, 2, "3× great-grandparents")]
    public void Names_shared_ancestors_by_their_generation_and_number(int generations, int count, string word) =>
        Assert.Equal(word, KinWords.Shared(generations, count));

    // A line with that many steps on each side; only the steps' number and types matter to the words.
    private static KinLine Line(int up, int down, string type = Vocabulary.Birth, bool half = false)
    {
        List<KinStep> Steps(int count) =>
        [
            .. Enumerable.Range(0, count).Select(_ =>
                new KinStep(Guid.NewGuid(), [new KinTie(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), type, 0)])),
        ];

        return new KinLine([Guid.NewGuid()], Steps(up), Steps(down), half, null);
    }
}
