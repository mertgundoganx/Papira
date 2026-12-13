using System.Xml;

namespace Papira;

/// <summary>
/// The profile of the invoice data a Factur-X / ZUGFeRD document carries: how much of the invoice the
/// XML holds. It is written into the document's metadata, where software that receives the invoice
/// looks for it, and it settles how the XML is said to relate to the pages.
/// </summary>
public enum ElectronicInvoiceProfile
{
    /// <summary>MINIMUM: only the header of the invoice. Not an invoice in itself; the pages are.</summary>
    Minimum,

    /// <summary>BASIC WL: the header and totals without the lines. Not an invoice in itself; the pages are.</summary>
    BasicWL,

    /// <summary>BASIC: a complete invoice, a subset of EN 16931.</summary>
    Basic,

    /// <summary>EN 16931 (COMFORT in ZUGFeRD): the European standard for electronic invoices.</summary>
    EN16931,

    /// <summary>EXTENDED: EN 16931 with the further data some trades need.</summary>
    Extended,

    /// <summary>
    /// XRECHNUNG: the German public sector's rules for EN 16931, in its Cross Industry Invoice syntax.
    /// The XML is embedded as <c>xrechnung.xml</c> rather than <c>factur-x.xml</c>.
    /// </summary>
    XRechnung,
}

/// <summary>
/// The invoice data of a Factur-X / ZUGFeRD document: the Cross Industry Invoice XML, checked to be XML
/// and an invoice when it is given rather than when the document is written.
/// </summary>
internal sealed class ElectronicInvoice
{
    private const string CrossIndustryInvoiceNamespace = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private const string ReusableAggregatesNamespace = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    public ElectronicInvoice(byte[] xml, ElectronicInvoiceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (!Enum.IsDefined(profile))
            throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unknown e-invoice profile.");

        Profile = profile;
        Xml = xml.AsSpan().ToArray();
        Check(Xml, profile);
    }

    public byte[] Xml { get; }

    public ElectronicInvoiceProfile Profile { get; }

    /// <summary>The name the XML is embedded under; receiving software looks for it by this name.</summary>
    public string FileName => Profile == ElectronicInvoiceProfile.XRechnung ? "xrechnung.xml" : "factur-x.xml";

    /// <summary>The name of the profile as the metadata states it, spaces and capitals as the specification has them.</summary>
    public string ConformanceLevel => Profile switch
    {
        ElectronicInvoiceProfile.Minimum => "MINIMUM",
        ElectronicInvoiceProfile.BasicWL => "BASIC WL",
        ElectronicInvoiceProfile.Basic => "BASIC",
        ElectronicInvoiceProfile.EN16931 => "EN 16931",
        ElectronicInvoiceProfile.Extended => "EXTENDED",
        _ => "XRECHNUNG",
    };

    /// <summary>
    /// How the XML relates to the pages. The two smallest profiles are not invoices in themselves — the
    /// pages say more than the XML does — so they are data the pages were drawn with; the others hold the
    /// whole invoice, and are another form of it. That is what Factur-X 1.07 asks for, and the one choice
    /// both the French and the German rules accept.
    /// </summary>
    public AttachmentRelationship Relationship => Profile is ElectronicInvoiceProfile.Minimum or ElectronicInvoiceProfile.BasicWL
        ? AttachmentRelationship.Data
        : AttachmentRelationship.Alternative;

    public DocumentAttachment ToAttachment(DateTimeOffset? date) => new(FileName, Xml)
    {
        MediaType = "text/xml",
        Relationship = Relationship,
        Description = Profile == ElectronicInvoiceProfile.XRechnung ? "XRechnung invoice data" : "Factur-X invoice data",
        ModificationDate = date,
    };

    /// <summary>
    /// Reads the XML through once: it has to be well-formed and a Cross Industry Invoice, and where it
    /// names the profile it was written for, that has to be the one it is embedded as. Software that
    /// receives the invoice reads the profile from the metadata, and an invoice that says one thing there
    /// and another in its XML is turned away. The XML is not checked against the schema of its profile;
    /// a validator does that, with the business rules that go with it.
    /// </summary>
    private static void Check(byte[] xml, ElectronicInvoiceProfile profile)
    {
        // A document type definition is refused outright, and nothing outside the data is ever opened:
        // the XML may come from anyone, and entities that expand a billion times or read a local file
        // are how XML is turned against the program reading it.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
        };

        string? guideline = null;
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(xml, writable: false), settings);
            reader.MoveToContent();
            if (reader.LocalName != "CrossIndustryInvoice" || reader.NamespaceURI != CrossIndustryInvoiceNamespace)
            {
                throw new InvalidDataException(
                    $"An e-invoice is a Cross Industry Invoice (<rsm:CrossIndustryInvoice> in {CrossIndustryInvoiceNamespace}); this XML starts with <{reader.Name}>.");
            }

            var inGuideline = false;
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || guideline != null || reader.NamespaceURI != ReusableAggregatesNamespace)
                    continue;

                if (reader.LocalName == "GuidelineSpecifiedDocumentContextParameter")
                    inGuideline = true;
                else if (inGuideline && reader.LocalName == "ID")
                    guideline = reader.ReadElementContentAsString().Trim();
            }
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"The e-invoice is not well-formed XML: {exception.Message}", exception);
        }

        if (guideline is { Length: > 0 } && ProfileOf(guideline) is { } stated && stated != profile)
        {
            throw new InvalidDataException(
                $"The e-invoice says it follows {guideline}, which is the {stated} profile, and is embedded as {profile}. Give the profile the XML was written for.");
        }
    }

    /// <summary>
    /// The profile a guideline identifier (BT-24) names, or null for one this does not recognise, which
    /// is left to a validator rather than turned away.
    /// </summary>
    private static ElectronicInvoiceProfile? ProfileOf(string guideline)
    {
        if (guideline.Contains("xrechnung", StringComparison.OrdinalIgnoreCase))
            return ElectronicInvoiceProfile.XRechnung;
        if (guideline.EndsWith(":minimum", StringComparison.OrdinalIgnoreCase))
            return ElectronicInvoiceProfile.Minimum;
        if (guideline.EndsWith(":basicwl", StringComparison.OrdinalIgnoreCase))
            return ElectronicInvoiceProfile.BasicWL;
        if (guideline.EndsWith(":basic", StringComparison.OrdinalIgnoreCase))
            return ElectronicInvoiceProfile.Basic;
        if (guideline.EndsWith(":extended", StringComparison.OrdinalIgnoreCase))
            return ElectronicInvoiceProfile.Extended;
        if (guideline.Equals("urn:cen.eu:en16931:2017", StringComparison.OrdinalIgnoreCase))
            return ElectronicInvoiceProfile.EN16931;

        return null;
    }
}
