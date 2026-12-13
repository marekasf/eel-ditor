namespace EelDitor.Core.Text;

/// <summary>Addresses that a link in a document may open outside the editor.</summary>
public static class WebAddress
{
    /// <summary>
    /// The address to hand to the default browser or mail program, or null when the link is not a web or mail address.
    /// The address is written out by <see cref="Uri"/>: spaces and quotes escaped, so it stays one argument in the
    /// command line Windows makes for the program ("…" %1); a mail address loses the parameters that attach files
    /// (some mail programs attached any file of the computer a link named).
    /// </summary>
    public static string? ForBrowser(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is "http" or "https") return uri.AbsoluteUri;
        if (uri.Scheme != "mailto") return null;
        string address = uri.AbsoluteUri;
        int question = address.IndexOf('?');
        if (question < 0) return address;
        var kept = address[(question + 1)..].Split('&')
            .Where(p => !(Uri.UnescapeDataString(p.Split('=')[0]).Trim().ToLowerInvariant() is "attach" or "attachment"));
        string query = string.Join('&', kept);
        return query.Length == 0 ? address[..question] : address[..(question + 1)] + query;
    }
}
