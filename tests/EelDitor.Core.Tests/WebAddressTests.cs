using EelDitor.Core.Text;

namespace EelDitor.Core.Tests;

/// <summary>Addresses a link may hand to the browser or mail program.</summary>
public class WebAddressTests
{
    [Theory]
    // Quotes and spaces would end the address in the program's command line ("…" "%1") and start options.
    [InlineData("https://example.com/a\" --new-window \"b", "https://example.com/a%22%20--new-window%20%22b")]
    [InlineData("http://example.com/x y", "http://example.com/x%20y")]
    [InlineData("HTTPS://Example.com/", "https://example.com/")]
    // Some mail programs attached the file such a link named, of any folder of the computer.
    [InlineData("mailto:a@example.com?subject=Hi&attach=C:/Users/me/.ssh/id_rsa", "mailto:a@example.com?subject=Hi")]
    [InlineData("mailto:a@example.com?Attachment=x&body=b", "mailto:a@example.com?body=b")]
    [InlineData("mailto:a@example.com?attach=x", "mailto:a@example.com")]
    public void AWebOrMailAddress_IsWrittenOutSafely(string link, string expected) =>
        Assert.Equal(expected, WebAddress.ForBrowser(link));

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("ms-settings:")]
    [InlineData("search-ms:query=x")]
    [InlineData("not an address")]
    public void AnythingElse_IsNotHandedOn(string link) => Assert.Null(WebAddress.ForBrowser(link));
}
