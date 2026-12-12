namespace Papira.Tests;

internal static class TestDocuments
{
    public static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    /// <summary>
    /// A fixed date for the documents of the tests. A document without one is dated as it is written, so two
    /// written either side of a second compared unequal byte for byte, and a test that compares them failed
    /// now and then for no reason of its own.
    /// </summary>
    public static readonly DateTimeOffset CreationDate = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    public static byte[] Generate(Action<IContainer> content, Action<PageDescriptor>? page = null) =>
        Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.A4).Margin(40);
            page?.Invoke(p);
            content(p.Content());
        }))
        .WithMetadata(new DocumentMetadata { CreationDate = CreationDate })
        .GeneratePdf();

    public static PdfInspector Inspect(byte[] pdf)
    {
        var inspector = new PdfInspector(pdf);
        inspector.AssertValidStructure();
        return inspector;
    }
}
