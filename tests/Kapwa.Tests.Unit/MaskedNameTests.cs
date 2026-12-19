using Kapwa.Core;
using Kapwa.Core.Reads;
using Kapwa.Core.Settings;

using Xunit;

namespace Kapwa.Tests.Unit;

public class MaskedNameTests
{
    private const string Full = AudienceSettings.Full;
    private const string Initial = AudienceSettings.Initial;
    private const string Hidden = AudienceSettings.Hidden;

    private static readonly (string Type, string Value)[] Everything =
    [
        ("title", "Dr"),
        (Vocabulary.Given, "Alister"),
        (Vocabulary.Middle, "Ramos"),
        (Vocabulary.SurnamePrefix, "de"),
        (Vocabulary.PaternalSurname, "Pineda"),
        ("nickname", "Al"),
    ];

    private const string Written = "Dr Alister Ramos de Pineda \"Al\"";

    [Fact]
    public void A_masked_name_shows_only_the_chosen_parts_of_the_preferred_name()
    {
        Assert.Equal("A. de Pineda", MaskedNames.Build(Everything, Written, Initial, Full).Display);
        Assert.Equal("Alister P.", MaskedNames.Build(Everything, Written, Full, Initial).Display);
        Assert.Equal("A. P.", MaskedNames.Build(Everything, Written, Initial, Initial).Display);
        Assert.Equal("Living de Pineda", MaskedNames.Build(Everything, Written, Hidden, Full).Display);
        Assert.Equal("Living", MaskedNames.Build(Everything, Written, Hidden, Hidden).Display);
        Assert.Equal(Written, MaskedNames.Build(Everything, Written, Full, Full).Display);
        Assert.Equal("Alister", MaskedNames.Build(Everything, Written, Full, Hidden).Display);

        (string Type, string Value)[] onlyMiddle = [(Vocabulary.Middle, "Ramos"), (Vocabulary.PaternalSurname, "Pineda")];
        Assert.Equal("Living P.", MaskedNames.Build(onlyMiddle, "Ramos Pineda", Full, Initial).Display);
        Assert.Equal("Living", MaskedNames.Build(onlyMiddle, "Ramos Pineda", Full, Hidden).Display);

        Assert.Equal("Living", MaskedNames.Build([], "Ana Reyes", Initial, Full).Display);
        Assert.Equal("Ana Reyes", MaskedNames.Build([], "Ana Reyes", Full, Full).Display);

        Assert.Equal("de pineda, a", MaskedNames.Build(Everything, Written, Initial, Full).SortKey);
        Assert.Equal("p, alister", MaskedNames.Build(Everything, Written, Full, Initial).SortKey);
        Assert.Equal("de pineda", MaskedNames.Build(Everything, Written, Hidden, Full).SortKey);
        Assert.Equal("living", MaskedNames.Build(Everything, Written, Hidden, Hidden).SortKey);
        Assert.Equal("living", MaskedNames.Build([], "Ana Reyes", Initial, Full).SortKey);
    }
}
