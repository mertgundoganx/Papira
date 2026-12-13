using System.Globalization;
using System.Security;
using System.Text;
using Papira;

namespace Papira.Samples;

/// <summary>
/// An electronic invoice in the Factur-X / ZUGFeRD format: the invoice a person reads, with the same
/// invoice embedded as EN 16931 Cross Industry Invoice XML for the software that receives it.
/// </summary>
public static class ElectronicInvoiceDocument
{
    public static Document Create()
    {
        var data = InvoiceData.Sample(itemCount: 6);
        return InvoiceDocument.Create(data)
            .WithMetadata(new DocumentMetadata
            {
                Title = $"Invoice {data.Number}",
                Author = data.SellerName,
                Subject = "Factur-X invoice",
                Creator = "Papira Samples",
                Language = "en-GB",
            })
            // An e-invoice is always PDF/A-3; without settings it would be written as PDF/A-3b.
            .WithSettings(new DocumentSettings { Standard = PdfStandard.PdfA3u })
            .WithElectronicInvoice(CrossIndustryInvoice(data), ElectronicInvoiceProfile.EN16931);
    }

    /// <summary>The invoice the pages show, as EN 16931 Cross Industry Invoice XML.</summary>
    public static byte[] CrossIndustryInvoice(InvoiceData data)
    {
        static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
        static string Date(DateOnly date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        static string Text(string value) => SecurityElement.Escape(value);

        // Amounts as the pages print them: the tax rounded to the penny, the total from the rounded tax.
        var subtotal = data.Items.Sum(i => i.Quantity * i.UnitPrice);
        var vat = Math.Round(subtotal * 0.20m, 2, MidpointRounding.AwayFromZero);
        var total = subtotal + vat;

        var lines = new StringBuilder();
        for (var i = 0; i < data.Items.Count; i++)
        {
            var item = data.Items[i];
            lines.Append(CultureInfo.InvariantCulture, $"""
                    <ram:IncludedSupplyChainTradeLineItem>
                      <ram:AssociatedDocumentLineDocument><ram:LineID>{i + 1}</ram:LineID></ram:AssociatedDocumentLineDocument>
                      <ram:SpecifiedTradeProduct><ram:Name>{Text(item.Name)}</ram:Name></ram:SpecifiedTradeProduct>
                      <ram:SpecifiedLineTradeAgreement>
                        <ram:NetPriceProductTradePrice><ram:ChargeAmount>{Amount(item.UnitPrice)}</ram:ChargeAmount></ram:NetPriceProductTradePrice>
                      </ram:SpecifiedLineTradeAgreement>
                      <ram:SpecifiedLineTradeDelivery><ram:BilledQuantity unitCode="C62">{item.Quantity}</ram:BilledQuantity></ram:SpecifiedLineTradeDelivery>
                      <ram:SpecifiedLineTradeSettlement>
                        <ram:ApplicableTradeTax>
                          <ram:TypeCode>VAT</ram:TypeCode>
                          <ram:CategoryCode>S</ram:CategoryCode>
                          <ram:RateApplicablePercent>20</ram:RateApplicablePercent>
                        </ram:ApplicableTradeTax>
                        <ram:SpecifiedTradeSettlementLineMonetarySummation>
                          <ram:LineTotalAmount>{Amount(item.Quantity * item.UnitPrice)}</ram:LineTotalAmount>
                        </ram:SpecifiedTradeSettlementLineMonetarySummation>
                      </ram:SpecifiedLineTradeSettlement>
                    </ram:IncludedSupplyChainTradeLineItem>

                """);
        }

        return Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="UTF-8"?>
            <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"
                xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"
                xmlns:udt="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
              <rsm:ExchangedDocumentContext>
                <ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter>
              </rsm:ExchangedDocumentContext>
              <rsm:ExchangedDocument>
                <ram:ID>{Text(data.Number)}</ram:ID>
                <ram:TypeCode>380</ram:TypeCode>
                <ram:IssueDateTime><udt:DateTimeString format="102">{Date(data.IssueDate)}</udt:DateTimeString></ram:IssueDateTime>
              </rsm:ExchangedDocument>
              <rsm:SupplyChainTradeTransaction>
            {lines}    <ram:ApplicableHeaderTradeAgreement>
                  <ram:SellerTradeParty>
                    <ram:Name>{Text(data.SellerName)}</ram:Name>
                    <ram:PostalTradeAddress>
                      <ram:LineOne>185 Riverside Avenue</ram:LineOne>
                      <ram:LineTwo>Floor 4, Harbour District</ram:LineTwo>
                      <ram:CountryID>GB</ram:CountryID>
                    </ram:PostalTradeAddress>
                    <ram:SpecifiedTaxRegistration><ram:ID schemeID="VA">GB1234567890</ram:ID></ram:SpecifiedTaxRegistration>
                  </ram:SellerTradeParty>
                  <ram:BuyerTradeParty>
                    <ram:Name>{Text(data.CustomerName)}</ram:Name>
                    <ram:PostalTradeAddress>
                      <ram:LineOne>42 Market Street, Suite 3</ram:LineOne>
                      <ram:LineTwo>Old Town</ram:LineTwo>
                      <ram:CountryID>GB</ram:CountryID>
                    </ram:PostalTradeAddress>
                    <ram:SpecifiedTaxRegistration><ram:ID schemeID="VA">GB9876543210</ram:ID></ram:SpecifiedTaxRegistration>
                  </ram:BuyerTradeParty>
                </ram:ApplicableHeaderTradeAgreement>
                <ram:ApplicableHeaderTradeDelivery>
                  <ram:ActualDeliverySupplyChainEvent>
                    <ram:OccurrenceDateTime><udt:DateTimeString format="102">{Date(data.IssueDate)}</udt:DateTimeString></ram:OccurrenceDateTime>
                  </ram:ActualDeliverySupplyChainEvent>
                </ram:ApplicableHeaderTradeDelivery>
                <ram:ApplicableHeaderTradeSettlement>
                  <ram:InvoiceCurrencyCode>GBP</ram:InvoiceCurrencyCode>
                  <ram:ApplicableTradeTax>
                    <ram:CalculatedAmount>{Amount(vat)}</ram:CalculatedAmount>
                    <ram:TypeCode>VAT</ram:TypeCode>
                    <ram:BasisAmount>{Amount(subtotal)}</ram:BasisAmount>
                    <ram:CategoryCode>S</ram:CategoryCode>
                    <ram:RateApplicablePercent>20</ram:RateApplicablePercent>
                  </ram:ApplicableTradeTax>
                  <ram:SpecifiedTradePaymentTerms>
                    <ram:DueDateDateTime><udt:DateTimeString format="102">{Date(data.DueDate)}</udt:DateTimeString></ram:DueDateDateTime>
                  </ram:SpecifiedTradePaymentTerms>
                  <ram:SpecifiedTradeSettlementHeaderMonetarySummation>
                    <ram:LineTotalAmount>{Amount(subtotal)}</ram:LineTotalAmount>
                    <ram:TaxBasisTotalAmount>{Amount(subtotal)}</ram:TaxBasisTotalAmount>
                    <ram:TaxTotalAmount currencyID="GBP">{Amount(vat)}</ram:TaxTotalAmount>
                    <ram:GrandTotalAmount>{Amount(total)}</ram:GrandTotalAmount>
                    <ram:DuePayableAmount>{Amount(total)}</ram:DuePayableAmount>
                  </ram:SpecifiedTradeSettlementHeaderMonetarySummation>
                </ram:ApplicableHeaderTradeSettlement>
              </rsm:SupplyChainTradeTransaction>
            </rsm:CrossIndustryInvoice>
            """);
    }
}
