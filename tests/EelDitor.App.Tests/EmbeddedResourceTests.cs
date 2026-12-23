using EelDitor.App.Services;

namespace EelDitor.App.Tests;

public class EmbeddedResourceTests
{
    [Fact]
    public void TheLanguagesGrammarsAndCharacterNames_AreEmbedded_UnderTheNamesTheCodeReads()
    {
        // Reported by a macOS user: the project's resource paths had Windows backslashes, a build on a Mac embedded
        // nothing, and the menus showed their keys (Menu.File) instead of words.
        var names = typeof(Loc).Assembly.GetManifestResourceNames();
        foreach (var name in new[]
                 {
                     "EelDitor.App.Lang.pl.json", "EelDitor.App.Lang.en.json", "EelDitor.App.Lang.isv.json", "EelDitor.App.Lang.isv-Cyrl.json",
                     "EelDitor.App.Syntax.avcode.tmLanguage.json", "EelDitor.App.Assets.unicode-names.txt",
                 })
            Assert.Contains(name, names);
    }
}
