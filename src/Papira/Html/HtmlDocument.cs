namespace Papira.Html;

/// <summary>
/// A whole document written as markup, laid out on pages of its own as a browser prints it: the pages its
/// <c>@page</c> rules describe, and what its head says about it as the metadata of the file.
/// </summary>
internal static class HtmlDocument
{
    /// <summary>Reads the markup and describes the document it is. Run again each time the document is written.</summary>
    public static void Compose(DocumentDescriptor document, string html, Action<HtmlOptions>? configure)
    {
        var options = new HtmlOptions();
        configure?.Invoke(options);
        options.Quirks = Quirky(html);

        var root = HtmlParser.Parse(html);

        // A browser gives a document written without a <body> one, around everything after its head, and the
        // margin and the rules of the body go with it; markup laid out in a container is a piece of a page
        // and goes without. Only the reader of a whole document knows that, so it is given one here.
        if (Body(root) == null && WithBody(html) is { } completed && HtmlParser.Parse(completed) is var whole && Body(whole) != null)
            root = whole;

        document.Markup = Metadata(root);
        document.Page(page => new HtmlComposer(options).ComposeDocument(page, root));
    }

    /// <summary>
    /// Whether a browser lays the document out in quirks mode: where it starts with no doctype, or with one of
    /// the doctypes of the markup written for the browsers of the nineties, as HTML lists them.
    /// </summary>
    internal static bool Quirky(string html)
    {
        var at = 0;
        while (true)
        {
            while (at < html.Length && (char.IsWhiteSpace(html[at]) || html[at] == '\uFEFF'))
                at++;

            // Comments before the doctype leave it the first thing in the document.
            if (string.CompareOrdinal(html, at, "<!--", 0, 4) != 0)
                break;

            var end = html.IndexOf("-->", at + 4, StringComparison.Ordinal);
            if (end < 0)
                return true;

            at = end + 3;
        }

        if (at + 9 > html.Length || !html.AsSpan(at, 9).Equals("<!doctype", StringComparison.OrdinalIgnoreCase))
            return true;

        var close = html.IndexOf('>', at);
        if (close < 0)
            return true;

        var words = html[(at + 9)..close].Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].Equals("html", StringComparison.OrdinalIgnoreCase))
            return true;

        if (words.Length == 1)
            return false;

        // PUBLIC "public id" "system id": the quoted strings after the keyword.
        var rest = words[1];
        var quoted = new List<string>(2);
        for (var i = 0; i < rest.Length && quoted.Count < 2; i++)
        {
            if (rest[i] is not ('"' or '\''))
                continue;

            var end = rest.IndexOf(rest[i], i + 1);
            if (end < 0)
                break;

            quoted.Add(rest[(i + 1)..end].Trim());
            i = end;
        }

        if (!rest.TrimStart().StartsWith("public", StringComparison.OrdinalIgnoreCase) || quoted.Count == 0)
            return false;

        var publicId = quoted[0].ToLowerInvariant();
        var system = quoted.Count > 1;
        if (publicId is "-//w3o//dtd w3 html strict 3.0//en//" or "-/w3c/dtd html 4.0 transitional/en" or "html")
            return true;

        if (!system && (publicId.StartsWith("-//w3c//dtd html 4.01 frameset//", StringComparison.Ordinal) ||
            publicId.StartsWith("-//w3c//dtd html 4.01 transitional//", StringComparison.Ordinal)))
        {
            return true;
        }

        foreach (var prefix in QuirkyDoctypes)
        {
            if (publicId.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>The beginnings of the public identifiers of the doctypes that put a browser in quirks mode.</summary>
    private static readonly string[] QuirkyDoctypes =
    [
        "+//silmaril//dtd html pro v0r11 19970101//", "-//as//dtd html 3.0 aswedit + extensions//",
        "-//advasoft ltd//dtd html 3.0 aswedit + extensions//", "-//ietf//dtd html", "-//metrius//dtd metrius presentational//",
        "-//microsoft//dtd internet explorer", "-//netscape comm. corp.//dtd", "-//o'reilly and associates//dtd html",
        "-//spyglass//dtd html 2.0 extended//", "-//sq//dtd html 2.0 hotmetal + extensions//",
        "-//softquad software//dtd hotmetal pro", "-//softquad//dtd hotmetal pro", "-//sun microsystems corp.//dtd hotjava",
        "-//w3c//dtd html 3", "-//w3c//dtd html 4.0 frameset//", "-//w3c//dtd html 4.0 transitional//",
        "-//w3c//dtd html experimental", "-//w3c//dtd w3 html//", "-//w3o//dtd w3 html 3.0//",
        "-//webtechs//dtd mozilla html",
    ];

    /// <summary>The body of the document, where it stands where a body can: at the top, or in the root.</summary>
    private static HtmlNode? Body(HtmlNode root)
    {
        foreach (var child in root.Children)
        {
            if (child.Tag == "body")
                return child;

            if (child.Tag == "html")
                return child.Children.Find(node => node.Tag == "body");
        }

        return null;
    }

    /// <summary>
    /// The markup with a body opened where a browser opens one: after the head, else after the start of the
    /// root, else after the doctype, else at the very start. It is closed where the markup ends.
    /// </summary>
    private static string? WithBody(string html)
    {
        var at = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
            return string.Concat(html.AsSpan(0, at + "</head>".Length), "<body>", html.AsSpan(at + "</head>".Length));

        foreach (var start in (string[])["<html", "<!doctype"])
        {
            at = html.IndexOf(start, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                var end = html.IndexOf('>', at);
                return end < 0 ? null : string.Concat(html.AsSpan(0, end + 1), "<body>", html.AsSpan(end + 1));
            }
        }

        return "<body>" + html;
    }

    /// <summary>
    /// What the head of the document says about it: its <c>&lt;title&gt;</c>, the author, description,
    /// keywords, subject and generator of its <c>&lt;meta&gt;</c> elements, and the <c>lang</c> of the root.
    /// </summary>
    private static DocumentMetadata Metadata(HtmlNode root)
    {
        string? title = null, author = null, description = null, keywords = null, subject = null, generator = null, language = null;
        Visit(root);

        return new DocumentMetadata
        {
            Title = title,
            Author = author,
            Subject = subject ?? description,
            Keywords = keywords,
            Creator = generator,
            Language = language,
        };

        void Visit(HtmlNode node)
        {
            foreach (var child in node.Children)
            {
                if (child.IsText)
                    continue;

                switch (child.Tag)
                {
                    case "html":
                        language ??= Text(child.Attribute("lang"));
                        break;

                    // The title of a drawing is not the title of the document; a drawing's own content is not looked into.
                    case "svg" or "math":
                        continue;

                    case "title":
                        title ??= Text(string.Concat(child.Children.Where(text => text.IsText).Select(text => text.Text)));
                        continue;

                    case "meta" when child.Attribute("content") is { } content:
                        switch (child.Attribute("name")?.Trim().ToLowerInvariant())
                        {
                            case "author":
                                author ??= Text(content);
                                break;
                            case "description":
                                description ??= Text(content);
                                break;
                            case "keywords":
                                keywords ??= Text(content);
                                break;
                            case "subject":
                                subject ??= Text(content);
                                break;
                            case "generator":
                                generator ??= Text(content);
                                break;
                            default:
                                break;
                        }

                        continue;

                    default:
                        break;
                }

                Visit(child);
            }
        }
    }

    /// <summary>A value with its runs of spaces and line breaks taken as one space; null where nothing is left.</summary>
    private static string? Text(string? value)
    {
        if (value == null)
            return null;

        var words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? null : string.Join(' ', words);
    }
}
