using Papira;

namespace Papira.Samples;

/// <summary>
/// A whole document printed from one HTML file, as a browser prints it: the paper, the margins and what
/// stands in them come from its <c>@page</c> rules — a masthead running in from the flow, the title of the
/// current chapter, "page 3 of 5" — with a cover and a landscape appendix on named pages of their own. The
/// title, author and language of the file come from its head, and its headings become the bookmarks.
/// </summary>
public static class AnnualReviewDocument
{
    public static Document Create() =>
        Document.FromHtmlFile(Path.Combine(AppContext.BaseDirectory, "Assets", "annual-review.html"), options => options.Bookmarks());
}
