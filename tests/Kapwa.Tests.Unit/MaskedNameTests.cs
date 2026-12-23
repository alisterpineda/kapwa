using Kapwa.Core;
using Kapwa.Core.Reads;

using Xunit;

namespace Kapwa.Tests.Unit;

public class MaskedNameTests
{
    [Fact]
    public void A_masked_name_is_Living_and_the_full_surname_of_the_preferred_name()
    {
        (string Type, string Value)[] everything =
        [
            ("title", "Dr"),
            (Vocabulary.Given, "Alister"),
            (Vocabulary.Middle, "Ramos"),
            (Vocabulary.SurnamePrefix, "de"),
            (Vocabulary.PaternalSurname, "Pineda"),
            ("nickname", "Al"),
        ];

        Assert.Equal("Living de Pineda", MaskedNames.Build(everything).Display);
        Assert.Equal("de pineda", MaskedNames.Build(everything).SortKey);

        foreach ((string Type, string Value)[] unnamed in new (string, string)[][] { [(Vocabulary.Given, "Ana")], [] })
        {
            Assert.Equal("Living", MaskedNames.Build(unnamed).Display);
            Assert.Equal("living", MaskedNames.Build(unnamed).SortKey);
        }
    }
}
