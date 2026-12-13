using System.Globalization;
using System.Text;

namespace Papira.Pdf;

/// <summary>Builds the XMP packet that archivable and accessible files carry in the document catalog.</summary>
internal static class XmpMetadata
{
    /// <summary>
    /// The packet for a document: its title and dates, the part of PDF/A it conforms to (zero when it is
    /// not one) and its level, for a tagged document that it declares itself accessible, and for an
    /// e-invoice which profile its XML follows.
    /// </summary>
    public static byte[] Create(DocumentMetadata metadata, DateTimeOffset date, int part, char conformance = 'b', bool accessible = false, ElectronicInvoice? invoice = null)
    {
        var timestamp = date.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
        var builder = new StringBuilder();
        builder.Append("""
            <?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/" xmlns:pdfuaid="http://www.aiim.org/pdfua/ns/id/">

            """);
        if (part > 0)
        {
            builder.Append(CultureInfo.InvariantCulture, $"      <pdfaid:part>{part}</pdfaid:part>\n");
            builder.Append(CultureInfo.InvariantCulture, $"      <pdfaid:conformance>{char.ToUpperInvariant(conformance)}</pdfaid:conformance>\n");
        }

        if (accessible)
            builder.Append("      <pdfuaid:part>1</pdfuaid:part>\n");

        builder.Append("    </rdf:Description>\n");

        if (invoice != null)
        {
            // Where receiving software looks to tell an e-invoice from any other file with XML in it.
            builder.Append("""    <rdf:Description rdf:about="" xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#">""").Append('\n');
            builder.Append("      <fx:DocumentType>INVOICE</fx:DocumentType>\n");
            builder.Append(CultureInfo.InvariantCulture, $"      <fx:DocumentFileName>{invoice.FileName}</fx:DocumentFileName>\n");
            builder.Append("      <fx:Version>1.0</fx:Version>\n");
            builder.Append(CultureInfo.InvariantCulture, $"      <fx:ConformanceLevel>{invoice.ConformanceLevel}</fx:ConformanceLevel>\n");
            builder.Append("    </rdf:Description>\n");
        }

        // An archivable file has to declare every property it uses that the standard does not define,
        // which is how the accessibility identifier and the invoice's are allowed to appear beside the
        // archiving one.
        var extended = part > 0 && (accessible || invoice != null);
        if (extended)
        {
            builder.Append("""
                    <rdf:Description rdf:about="" xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#">
                      <pdfaExtension:schemas>
                        <rdf:Bag>

                """);
        }

        if (extended && accessible)
        {
            builder.Append("""
                          <rdf:li rdf:parseType="Resource">
                            <pdfaSchema:namespaceURI>http://www.aiim.org/pdfua/ns/id/</pdfaSchema:namespaceURI>
                            <pdfaSchema:prefix>pdfuaid</pdfaSchema:prefix>
                            <pdfaSchema:schema>PDF/UA identification schema</pdfaSchema:schema>
                            <pdfaSchema:property>
                              <rdf:Seq>
                                <rdf:li rdf:parseType="Resource">
                                  <pdfaProperty:category>internal</pdfaProperty:category>
                                  <pdfaProperty:description>PDF/UA version identifier</pdfaProperty:description>
                                  <pdfaProperty:name>part</pdfaProperty:name>
                                  <pdfaProperty:valueType>Integer</pdfaProperty:valueType>
                                </rdf:li>
                              </rdf:Seq>
                            </pdfaSchema:property>
                          </rdf:li>

                """);
        }

        if (extended && invoice != null)
        {
            // In the words of the schema Factur-X publishes.
            builder.Append("""
                          <rdf:li rdf:parseType="Resource">
                            <pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>
                            <pdfaSchema:namespaceURI>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>
                            <pdfaSchema:prefix>fx</pdfaSchema:prefix>
                            <pdfaSchema:property>
                              <rdf:Seq>
                                <rdf:li rdf:parseType="Resource">
                                  <pdfaProperty:name>DocumentFileName</pdfaProperty:name>
                                  <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                                  <pdfaProperty:category>external</pdfaProperty:category>
                                  <pdfaProperty:description>The name of the embedded XML document</pdfaProperty:description>
                                </rdf:li>
                                <rdf:li rdf:parseType="Resource">
                                  <pdfaProperty:name>DocumentType</pdfaProperty:name>
                                  <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                                  <pdfaProperty:category>external</pdfaProperty:category>
                                  <pdfaProperty:description>The type of the hybrid document in capital letters, e.g. INVOICE or ORDER</pdfaProperty:description>
                                </rdf:li>
                                <rdf:li rdf:parseType="Resource">
                                  <pdfaProperty:name>Version</pdfaProperty:name>
                                  <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                                  <pdfaProperty:category>external</pdfaProperty:category>
                                  <pdfaProperty:description>The actual version of the standard applying to the embedded XML document</pdfaProperty:description>
                                </rdf:li>
                                <rdf:li rdf:parseType="Resource">
                                  <pdfaProperty:name>ConformanceLevel</pdfaProperty:name>
                                  <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                                  <pdfaProperty:category>external</pdfaProperty:category>
                                  <pdfaProperty:description>The conformance level of the embedded XML document</pdfaProperty:description>
                                </rdf:li>
                              </rdf:Seq>
                            </pdfaSchema:property>
                          </rdf:li>

                """);
        }

        if (extended)
        {
            builder.Append("""
                        </rdf:Bag>
                      </pdfaExtension:schemas>
                    </rdf:Description>

                """);
        }

        builder.Append("""    <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/">""").Append('\n');
        if (!string.IsNullOrEmpty(metadata.Title))
            builder.Append(CultureInfo.InvariantCulture, $"      <dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">{Escape(metadata.Title)}</rdf:li></rdf:Alt></dc:title>\n");
        if (!string.IsNullOrEmpty(metadata.Author))
            builder.Append(CultureInfo.InvariantCulture, $"      <dc:creator><rdf:Seq><rdf:li>{Escape(metadata.Author)}</rdf:li></rdf:Seq></dc:creator>\n");
        if (!string.IsNullOrEmpty(metadata.Subject))
            builder.Append(CultureInfo.InvariantCulture, $"      <dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">{Escape(metadata.Subject)}</rdf:li></rdf:Alt></dc:description>\n");
        builder.Append("    </rdf:Description>\n");

        builder.Append("""    <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/">""").Append('\n');
        if (!string.IsNullOrEmpty(metadata.Creator))
            builder.Append(CultureInfo.InvariantCulture, $"      <xmp:CreatorTool>{Escape(metadata.Creator)}</xmp:CreatorTool>\n");
        builder.Append(CultureInfo.InvariantCulture, $"      <xmp:CreateDate>{timestamp}</xmp:CreateDate>\n");
        builder.Append(CultureInfo.InvariantCulture, $"      <xmp:ModifyDate>{timestamp}</xmp:ModifyDate>\n");
        builder.Append("    </rdf:Description>\n");

        builder.Append("""    <rdf:Description rdf:about="" xmlns:pdf="http://ns.adobe.com/pdf/1.3/">""").Append('\n');
        builder.Append(CultureInfo.InvariantCulture, $"      <pdf:Producer>{Escape(metadata.Producer)}</pdf:Producer>\n");
        if (!string.IsNullOrEmpty(metadata.Keywords))
            builder.Append(CultureInfo.InvariantCulture, $"      <pdf:Keywords>{Escape(metadata.Keywords)}</pdf:Keywords>\n");
        builder.Append("    </rdf:Description>\n");

        builder.Append("  </rdf:RDF>\n</x:xmpmeta>\n<?xpacket end=\"w\"?>");
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    /// <summary>
    /// Escapes text for the XML of the packet. Control characters XML cannot hold at all, which text copied
    /// out of a database sometimes carries, are left out, or the packet would not be XML.
    /// </summary>
    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            switch (c)
            {
                case '&': builder.Append("&amp;"); break;
                case '<': builder.Append("&lt;"); break;
                case '>': builder.Append("&gt;"); break;
                case < ' ' and not ('\t' or '\n' or '\r'):
                case '\uFFFE' or '\uFFFF':
                    break;
                default: builder.Append(c); break;
            }
        }

        return builder.ToString();
    }
}
