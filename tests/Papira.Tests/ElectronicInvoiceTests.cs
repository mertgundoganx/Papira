using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Factur-X / ZUGFeRD e-invoices: the XML embedded where receiving software looks for it, said to relate
/// to the pages as Factur-X 1.07 asks, and described in the metadata with the extension schema PDF/A
/// wants. Files written this way passed veraPDF (PDF/A-3b, PDF/A-3u and, tagged, PDF/UA-1) and the
/// Mustang validator (PDF and XML); these tests guard the structure that made them pass.
/// </summary>
public class ElectronicInvoiceTests
{
    private const string En16931 = "urn:cen.eu:en16931:2017";

    /// <summary>The bones of a Cross Industry Invoice; enough for what Papira checks, which is not the schema.</summary>
    private static byte[] Invoice(string? guideline = En16931, string number = "PAP-1") => Encoding.UTF8.GetBytes($"""
        <?xml version="1.0" encoding="UTF-8"?>
        <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"
            xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100">
          <rsm:ExchangedDocumentContext>
            {(guideline == null ? "" : $"<ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>{guideline}</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter>")}
          </rsm:ExchangedDocumentContext>
          <rsm:ExchangedDocument><ram:ID>{number}</ram:ID><ram:TypeCode>380</ram:TypeCode></rsm:ExchangedDocument>
        </rsm:CrossIndustryInvoice>
        """);

    private static Document Pages() =>
        Document.Create(d => d.Page(p => p.Content().Text("Invoice PAP-1")))
            .WithMetadata(new DocumentMetadata { Title = "Invoice PAP-1", CreationDate = CreationDate });

    private static string Xmp(PdfInspector pdf) =>
        Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(Assert.Single(pdf.Streams(), s => s.Contains("<x:xmpmeta"))));

    /// <summary>The body of object <paramref name="id"/>, up to where it ends.</summary>
    private static string Object(PdfInspector pdf, int id)
    {
        var match = Regex.Match(pdf.Raw, $@"(?m)^{id} 0 obj\n(.*?)\nendobj", RegexOptions.Singleline);
        Assert.True(match.Success, $"object {id} must exist");
        return match.Groups[1].Value;
    }

    private static string Catalog(PdfInspector pdf) => Regex.Match(pdf.Raw, @"<</Type/Catalog.*?\nendobj", RegexOptions.Singleline).Value;

    private static int[] References(string array) =>
        Regex.Matches(array, @"(\d+) 0 R").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    // ---- Where the XML goes ------------------------------------------------------------------------

    [Fact]
    public void The_xml_is_embedded_as_factur_x_xml_and_listed_in_the_catalog_and_the_name_tree()
    {
        var xml = Invoice();
        var pdf = Inspect(Pages().WithElectronicInvoice(xml, ElectronicInvoiceProfile.EN16931).GeneratePdf());
        var catalog = Catalog(pdf);

        // The associated files of the document name the file specification, and so does the name tree,
        // under the name receiving software looks for.
        var associated = References(Regex.Match(catalog, @"/AF\[([^\]]*)\]").Groups[1].Value);
        var fileSpec = Assert.Single(associated);
        var names = Regex.Match(catalog, @"/EmbeddedFiles<</Names\[(<FEFF[0-9A-F]*>) (\d+) 0 R").Groups;
        Assert.Equal(Hex("factur-x.xml"), names[1].Value);
        Assert.Equal(fileSpec.ToString(System.Globalization.CultureInfo.InvariantCulture), names[2].Value);

        var spec = Object(pdf, fileSpec);
        Assert.StartsWith("<</Type/Filespec/F(factur-x.xml)/UF" + Hex("factur-x.xml"), spec);
        Assert.Contains("/AFRelationship/Alternative", spec);
        Assert.Contains("/Desc" + Hex("Factur-X invoice data"), spec);

        // The embedded file says what it is, how large, and when it was made.
        var stream = Object(pdf, References(Regex.Match(spec, @"/EF<</F (\d+ 0 R)").Groups[1].Value)[0]);
        Assert.Contains("/Type/EmbeddedFile/Subtype/text#2Fxml", stream);
        Assert.Contains($"/Params<</Size {xml.Length}/ModDate(D:20260102030405+00'00')", stream);
        Assert.Contains(pdf.Streams(), s => s.Contains("<ram:ID>PAP-1</ram:ID>"));
    }

    [Theory]
    [InlineData(ElectronicInvoiceProfile.Minimum, "urn:factur-x.eu:1p0:minimum", "MINIMUM", "Data")]
    [InlineData(ElectronicInvoiceProfile.BasicWL, "urn:factur-x.eu:1p0:basicwl", "BASIC WL", "Data")]
    [InlineData(ElectronicInvoiceProfile.Basic, "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic", "BASIC", "Alternative")]
    [InlineData(ElectronicInvoiceProfile.EN16931, En16931, "EN 16931", "Alternative")]
    [InlineData(ElectronicInvoiceProfile.Extended, "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", "EXTENDED", "Alternative")]
    [InlineData(ElectronicInvoiceProfile.XRechnung, "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0", "XRECHNUNG", "Alternative")]
    public void Each_profile_is_named_and_related_to_the_pages_as_factur_x_asks(
        ElectronicInvoiceProfile profile, string guideline, string level, string relationship)
    {
        var pdf = Inspect(Pages().WithElectronicInvoice(Invoice(guideline), profile).GeneratePdf());
        var name = profile == ElectronicInvoiceProfile.XRechnung ? "xrechnung.xml" : "factur-x.xml";

        Assert.Contains($"/Type/Filespec/F({name})", pdf.Raw);
        Assert.Contains($"/AFRelationship/{relationship}", pdf.Raw);

        var xmp = Xmp(pdf);
        Assert.Contains($"<fx:DocumentFileName>{name}</fx:DocumentFileName>", xmp);
        Assert.Contains($"<fx:ConformanceLevel>{level}</fx:ConformanceLevel>", xmp);
    }

    // ---- What the metadata says --------------------------------------------------------------------

    [Fact]
    public void The_metadata_describes_the_invoice_and_declares_the_schema_it_uses()
    {
        var pdf = Inspect(Pages().WithElectronicInvoice(Invoice(), ElectronicInvoiceProfile.EN16931).GeneratePdf());
        var document = new XmlDocument();
        document.LoadXml(Xmp(pdf).TrimStart('﻿'));

        var names = new XmlNamespaceManager(document.NameTable);
        names.AddNamespace("rdf", "http://www.w3.org/1999/02/22-rdf-syntax-ns#");
        names.AddNamespace("fx", "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#");
        names.AddNamespace("pdfaid", "http://www.aiim.org/pdfa/ns/id/");
        names.AddNamespace("pdfaSchema", "http://www.aiim.org/pdfa/ns/schema#");
        names.AddNamespace("pdfaProperty", "http://www.aiim.org/pdfa/ns/property#");

        string Value(string path) => document.SelectSingleNode(path, names)?.InnerText ?? "";

        Assert.Equal("INVOICE", Value("//fx:DocumentType"));
        Assert.Equal("factur-x.xml", Value("//fx:DocumentFileName"));
        Assert.Equal("1.0", Value("//fx:Version"));
        Assert.Equal("EN 16931", Value("//fx:ConformanceLevel"));
        Assert.Equal("3", Value("//pdfaid:part"));
        Assert.Equal("B", Value("//pdfaid:conformance"));

        // PDF/A allows a property outside its own schemas only where the file describes it.
        var schema = document.SelectSingleNode("//rdf:li[pdfaSchema:prefix='fx']", names);
        Assert.NotNull(schema);
        Assert.Equal("urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#", schema.SelectSingleNode("pdfaSchema:namespaceURI", names)!.InnerText);
        var properties = schema.SelectNodes("pdfaSchema:property/rdf:Seq/rdf:li", names)!.Cast<XmlNode>()
            .Select(p => (p.SelectSingleNode("pdfaProperty:name", names)!.InnerText, p.SelectSingleNode("pdfaProperty:valueType", names)!.InnerText,
                p.SelectSingleNode("pdfaProperty:category", names)!.InnerText))
            .OrderBy(p => p.Item1, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [("ConformanceLevel", "Text", "external"), ("DocumentFileName", "Text", "external"), ("DocumentType", "Text", "external"), ("Version", "Text", "external")],
            properties);
    }

    [Fact]
    public void A_tagged_invoice_declares_both_extension_schemas_in_one_list()
    {
        var pdf = Inspect(Pages()
            .WithSettings(new DocumentSettings { Tagged = true })
            .WithElectronicInvoice(Invoice(), ElectronicInvoiceProfile.EN16931)
            .GeneratePdf());
        var xmp = Xmp(pdf);

        Assert.Equal(1, Regex.Count(xmp, "<pdfaExtension:schemas>"));
        Assert.Contains("<pdfaSchema:prefix>pdfuaid</pdfaSchema:prefix>", xmp);
        Assert.Contains("<pdfaSchema:prefix>fx</pdfaSchema:prefix>", xmp);
        Assert.Contains("<pdfuaid:part>1</pdfuaid:part>", xmp);
    }

    // ---- The standard it is written to -------------------------------------------------------------

    [Fact]
    public void A_document_that_names_no_standard_is_written_as_pdf_a_3b()
    {
        var pdf = Inspect(Pages().WithElectronicInvoice(Invoice(), ElectronicInvoiceProfile.EN16931).GeneratePdf());

        Assert.Contains("<pdfaid:part>3</pdfaid:part>", Xmp(pdf));
        Assert.Contains("/Type/OutputIntent/S/GTS_PDFA1", pdf.Raw);
    }

    [Fact]
    public void A_document_that_asks_for_pdf_a_3u_stays_so()
    {
        var pdf = Inspect(Pages()
            .WithSettings(new DocumentSettings { Standard = PdfStandard.PdfA3u })
            .WithElectronicInvoice(Invoice(), ElectronicInvoiceProfile.EN16931)
            .GeneratePdf());

        Assert.Contains("<pdfaid:conformance>U</pdfaid:conformance>", Xmp(pdf));
    }

    [Theory]
    [InlineData(PdfStandard.PdfA2b)]
    [InlineData(PdfStandard.PdfA2u)]
    public void Pdf_a_2_cannot_carry_an_invoice(PdfStandard standard)
    {
        var document = Pages()
            .WithSettings(new DocumentSettings { Standard = standard })
            .WithElectronicInvoice(Invoice(), ElectronicInvoiceProfile.EN16931);

        var exception = Assert.Throws<InvalidOperationException>(() => document.GeneratePdf());
        Assert.Contains("PdfA3b", exception.Message);
    }

    [Fact]
    public void An_invoice_cannot_be_encrypted()
    {
        var document = Pages()
            .WithSettings(new DocumentSettings { Encryption = new PdfEncryptionSettings { UserPassword = "secret" } })
            .WithElectronicInvoice(Invoice(), ElectronicInvoiceProfile.EN16931);

        Assert.Throws<InvalidOperationException>(() => document.GeneratePdf());
    }

    [Fact]
    public void No_other_attachment_may_take_the_name_of_the_invoice()
    {
        var document = Pages()
            .WithAttachment("Factur-X.xml", [1])
            .WithElectronicInvoice(Invoice(), ElectronicInvoiceProfile.EN16931);

        var exception = Assert.Throws<InvalidOperationException>(() => document.GeneratePdf());
        Assert.Contains("factur-x.xml", exception.Message);
    }

    [Fact]
    public void Other_attachments_go_beside_the_invoice()
    {
        var pdf = Inspect(Pages()
            .WithAttachment(new DocumentAttachment("delivery-note.pdf", [1, 2, 3]) { MediaType = "application/pdf", Relationship = AttachmentRelationship.Supplement })
            .WithElectronicInvoice(Invoice(), ElectronicInvoiceProfile.EN16931)
            .GeneratePdf());

        Assert.Equal(2, References(Regex.Match(Catalog(pdf), @"/AF\[([^\]]*)\]").Groups[1].Value).Length);
        Assert.Contains("/AFRelationship/Supplement", pdf.Raw);
        Assert.Contains("/AFRelationship/Alternative", pdf.Raw);
    }

    [Fact]
    public void Giving_the_invoice_again_replaces_it()
    {
        var pdf = Inspect(Pages()
            .WithElectronicInvoice(Invoice(number: "FIRST"), ElectronicInvoiceProfile.EN16931)
            .WithElectronicInvoice(Invoice(number: "SECOND"), ElectronicInvoiceProfile.EN16931)
            .GeneratePdf());

        Assert.Equal(1, Regex.Count(pdf.Raw, "/Type/EmbeddedFile/"));
        Assert.Contains(pdf.Streams(), s => s.Contains("SECOND"));
        Assert.DoesNotContain(pdf.Streams(), s => s.Contains("FIRST"));
    }

    [Fact]
    public void The_xml_is_copied_when_it_is_given()
    {
        var xml = Invoice(number: "ORIGINAL");
        var document = Pages().WithElectronicInvoice(xml, ElectronicInvoiceProfile.EN16931);
        Encoding.UTF8.GetBytes("CHANGED!").CopyTo(xml, Encoding.UTF8.GetString(xml).IndexOf("ORIGINAL", StringComparison.Ordinal));

        Assert.Contains(Inspect(document.GeneratePdf()).Streams(), s => s.Contains("ORIGINAL"));
    }

    // ---- What is turned away -----------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\">")]
    [InlineData("not xml at all")]
    public void Xml_that_is_not_well_formed_is_turned_away(string xml)
    {
        Assert.Throws<InvalidDataException>(() => Pages().WithElectronicInvoice(Encoding.UTF8.GetBytes(xml), ElectronicInvoiceProfile.EN16931));
    }

    [Fact]
    public void A_document_type_definition_is_refused_rather_than_expanded()
    {
        // Entities that expand into one another a billion times over, which a reader that processes the
        // definition would try to build.
        var xml = Encoding.UTF8.GetBytes("""
            <?xml version="1.0"?>
            <!DOCTYPE lolz [<!ENTITY lol "lol"><!ENTITY lol2 "&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;">
              <!ENTITY lol3 "&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;">]>
            <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100">&lol3;</rsm:CrossIndustryInvoice>
            """);

        Assert.Throws<InvalidDataException>(() => Pages().WithElectronicInvoice(xml, ElectronicInvoiceProfile.EN16931));
    }

    [Fact]
    public void An_external_entity_is_never_read()
    {
        var secret = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secret, "SECRET");
            var xml = Encoding.UTF8.GetBytes($"""
                <?xml version="1.0"?>
                <!DOCTYPE r [<!ENTITY x SYSTEM "{new Uri(secret).AbsoluteUri}">]>
                <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100">&x;</rsm:CrossIndustryInvoice>
                """);

            Assert.Throws<InvalidDataException>(() => Pages().WithElectronicInvoice(xml, ElectronicInvoiceProfile.EN16931));
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Theory]
    [InlineData("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\"/>")]
    [InlineData("<CrossIndustryInvoice/>")]
    [InlineData("<rsm:CrossIndustryDocument xmlns:rsm=\"urn:ferd:CrossIndustryDocument:invoice:1p0\"/>")]
    public void Xml_that_is_not_a_cross_industry_invoice_is_turned_away(string xml)
    {
        var exception = Assert.Throws<InvalidDataException>(() => Pages().WithElectronicInvoice(Encoding.UTF8.GetBytes(xml), ElectronicInvoiceProfile.EN16931));
        Assert.Contains("Cross Industry Invoice", exception.Message);
    }

    [Fact]
    public void Xml_written_for_another_profile_is_turned_away()
    {
        var exception = Assert.Throws<InvalidDataException>(() =>
            Pages().WithElectronicInvoice(Invoice("urn:factur-x.eu:1p0:minimum"), ElectronicInvoiceProfile.EN16931));

        Assert.Contains("Minimum", exception.Message);
    }

    [Fact]
    public void Xml_that_names_no_profile_or_one_not_known_is_left_to_a_validator()
    {
        Pages().WithElectronicInvoice(Invoice(guideline: null), ElectronicInvoiceProfile.Extended);
        Pages().WithElectronicInvoice(Invoice("urn:example:some-future-profile"), ElectronicInvoiceProfile.Basic);
    }

    [Fact]
    public void Arguments_that_name_nothing_are_turned_away()
    {
        Assert.Throws<ArgumentNullException>(() => Pages().WithElectronicInvoice(null!, ElectronicInvoiceProfile.EN16931));
        Assert.Throws<ArgumentOutOfRangeException>(() => Pages().WithElectronicInvoice(Invoice(), (ElectronicInvoiceProfile)42));
    }

    private static string Hex(string text) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">";
}
