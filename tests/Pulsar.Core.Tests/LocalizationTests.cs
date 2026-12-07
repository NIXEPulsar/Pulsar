using Pulsar.Core.Localization;
using Xunit;

namespace Pulsar.Core.Tests;

public class LocalizationTests
{
    [Fact]
    public void French_is_returned_unchanged()
    {
        Loc.SetLanguage("fr");
        Assert.Equal("Non disponible", Loc.T("Non disponible"));
    }

    [Fact]
    public void English_translates_exact_pattern_and_units()
    {
        Loc.SetLanguage("en");
        try
        {
            Assert.Equal("Not available", Loc.T("Non disponible"));
            Assert.Equal("Opacity 85 %", Loc.T("Opacité 85 %"));
            Assert.Equal("No problem found among the 12 checks performed.", Loc.T("Aucun problème détecté parmi les 12 vérifications effectuées."));
            Assert.Equal("Low free space on C:", Loc.T("Espace libre faible sur C:"));
            Assert.Equal("16.0 GB", Loc.T("16.0 Go"));
            Assert.Equal("Texte inconnu du catalogue", Loc.T("Texte inconnu du catalogue")); // jamais inventé
        }
        finally { Loc.SetLanguage("fr"); }
    }

    [Fact]
    public void Catalog_has_no_duplicates_and_no_empty_entries()
    {
        var seen = new HashSet<string>();
        foreach (var (fr, en) in EnglishCatalog.Entries)
        {
            Assert.False(string.IsNullOrWhiteSpace(en), fr);
            Assert.True(seen.Add(fr), "Doublon : " + fr);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(fr, @"\{\d\}"))
                Assert.Contains(m.Value, en);
        }
    }
}
