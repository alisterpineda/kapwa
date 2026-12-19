using Kapwa.Core;

using Xunit;

namespace Kapwa.Tests.Unit;

public class LanguagesTests
{
    [Fact]
    public void A_language_is_a_current_registered_subtag_in_any_case_and_nothing_more()
    {
        Assert.True(Languages.TryCanonical("LA", out string latin));
        Assert.Equal("la", latin);
        Assert.Equal("Latin", Languages.NameOf("la"));

        Assert.True(Languages.TryCanonical("ilo", out string iloko));
        Assert.Equal("ilo", iloko);
        Assert.Equal("Iloko", Languages.NameOf(iloko));

        Assert.True(Languages.TryCanonical("tl", out _));

        Assert.Equal("iw", Languages.NameOf("iw"));

        foreach (string? refused in new string?[] { "en-US", "english", "iw", "phi", "und", "qaa..qtz", "qaa", "", null })
        {
            Assert.False(Languages.TryCanonical(refused, out _), $"'{refused}' was accepted.");
        }

        Assert.DoesNotContain(Languages.All, language => language.Tag.Contains(".."));
        Assert.Single(Languages.All, language => language.Tag == "la");
        Assert.True(Languages.All.Count > 7000, $"Only {Languages.All.Count} languages.");
        Assert.Equal(
            Languages.All.OrderBy(l => l.Name, StringComparer.Ordinal).ThenBy(l => l.Tag, StringComparer.Ordinal).Select(l => l.Tag),
            Languages.All.Select(l => l.Tag));
    }
}
