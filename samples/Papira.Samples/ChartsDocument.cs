using Papira;

namespace Papira.Samples;

/// <summary>
/// A report with one chart of each kind, drawn by Papira itself: vector shapes and real text in the
/// document's font, with no browser and no chart library behind them.
/// </summary>
public static class ChartsDocument
{
    private static readonly string[] Quarters = ["Q1", "Q2", "Q3", "Q4"];

    private static readonly string[] Months =
        ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    public static Document Create() => Document.Create(document =>
    {
        document.DefaultTextStyle(style => style.FontSize(11));

        // One column of charts: each moves to the next page as a whole when it does not fit.
        document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(Unit.Centimetre(1.8f));
            page.Header().PaddingBottom(10).Text("Papira — charts").FontSize(16).SemiBold();
            page.Footer().AlignCenter().Text(text =>
            {
                text.CurrentPageNumber().FontSize(9);
                text.Span(" / ").FontSize(9);
                text.TotalPages().FontSize(9);
            });

            page.Content().Column(column =>
            {
                column.Spacing(22);

                column.Item().Height(210).BarChart(chart => chart
                    .Title("Revenue by quarter")
                    .Categories(Quarters)
                    .Series("2024", 182_000, 214_500, 198_250, 251_000)
                    .Series("2025", 205_000, 238_000, 226_500, 289_750)
                    .Series("2026", 231_400, 262_100, 249_900, 318_600)
                    .ValueFormat("#,0,K;-#,0,K;0")
                    .ValueAxisTitle("Thousands of euros")
                    .DataLabels());

                column.Item().Row(row =>
                {
                    row.Spacing(24);
                    row.RelativeItem().Height(210).BarChart(chart => chart
                        .Title("Support tickets by channel")
                        .Horizontal()
                        .Stacked()
                        .Categories("Email", "Live chat", "Phone", "Community forum and knowledge base", "Social media")
                        .Series("Resolved", 420, 380, 160, 210, 90)
                        .Series("Escalated", 60, 35, 40, 18, 22)
                        .Series("Open", 25, 12, 9, 30, 14)
                        .DataLabels());

                    row.RelativeItem().Height(210).BarChart(chart => chart
                        .Title("Net margin by region")
                        .Categories("North", "South", "East", "West", "Central")
                        .Series("Margin", 0.12, -0.04, 0.08, -0.07, 0.15)
                        .ValueFormat("0%")
                        .DataLabels());
                });

                column.Item().Height(220).LineChart(chart => chart
                    .Title("Daily active users")
                    .Categories(Months)
                    .Series("Web", 12.1, 12.8, 13.9, 15.2, 15.0, 16.4, 17.9, 18.2, 17.1, 18.8, 19.6, 21.3)
                    .Series("Mobile", [8.4, 9.0, 9.9, null, 11.6, 12.9, 14.1, 15.8, 16.2, 17.5, 19.1, 20.4])
                    .Series("Desktop app", 5.2, 5.0, 5.4, 5.1, 4.8, 4.9, 4.6, 4.4, 4.5, 4.2, 4.1, 3.9)
                    .Smooth()
                    .Markers()
                    .ValueFormat("0.#")
                    .ValueAxisTitle("Millions")
                    .Legend(LegendPosition.Top));

                column.Item().Height(220).AreaChart(chart => chart
                    .Title("Energy mix")
                    .Categories("2019", "2020", "2021", "2022", "2023", "2024", "2025", "2026")
                    .Series("Solar", 8, 11, 15, 20, 27, 33, 41, 48)
                    .Series("Wind", 21, 24, 26, 30, 33, 35, 38, 40)
                    .Series("Hydro", 18, 18, 17, 18, 17, 17, 16, 16)
                    .Series("Gas", 40, 36, 35, 30, 26, 22, 18, 14)
                    .Stacked()
                    .ValueAxisTitle("TWh")
                    .Legend(LegendPosition.Right));

                column.Item().Row(row =>
                {
                    row.Spacing(24);
                    row.RelativeItem().Height(200).PieChart(chart => chart
                        .Title("Browser share")
                        .Slice("Chrome", 64.2)
                        .Slice("Safari", 18.6)
                        .Slice("Edge", 5.3)
                        .Slice("Firefox", 2.8)
                        .Slice("Opera", 2.2)
                        .Slice("Other", 6.9));

                    row.RelativeItem().Height(200).PieChart(chart => chart
                        .Title("Budget")
                        .Donut()
                        .Slice("Salaries", 540_000)
                        .Slice("Rent", 96_000)
                        .Slice("Marketing", 120_000)
                        .Slice("Travel", 18_000)
                        .Slice("Equipment", 45_000)
                        .Labels(PieLabels.Name | PieLabels.Percent));
                });

                column.Item().Row(row =>
                {
                    row.Spacing(24);
                    row.RelativeItem().Height(220).ScatterChart(chart => chart
                        .Title("Price and rating")
                        .Series("Budget", [(12, 3.1), (15, 3.4), (18, 3.9), (21, 3.6), (24, 4.0), (27, 3.8)])
                        .Series("Premium", [(35, 4.2), (42, 4.6), (48, 4.1), (55, 4.7), (61, 4.4), (70, 4.8)])
                        .XAxisTitle("Price (€)")
                        .YAxisTitle("Rating")
                        .YRange(min: 3)
                        .ValueFormat("0.0")
                        .XValueFormat("0"));

                    row.RelativeItem().Height(220).BarChart(chart => chart
                        .Title("Orders and target")
                        .Categories(Quarters)
                        .Series("Online", 320, 410, 380, 520)
                        .Series("In store", 210, 190, 230, 260)
                        .Stacked()
                        .LineSeries("Target", [500, 580, 620, 700], Colors.Grey.Darken3));
                });

                column.Item().Height(200).BarChart(chart => chart
                    .Title("Survey answers by department")
                    .Categories("Engineering", "Customer success", "Finance and administration", "Marketing", "Human resources", "Legal")
                    .Series("Agree", 62, 48, 51, 70, 66, 40)
                    .Series("Neutral", 23, 30, 25, 18, 20, 35)
                    .Series("Disagree", 15, 22, 24, 12, 14, 25)
                    .StackedPercent()
                    .DataLabels()
                    .Alt("Share of agree, neutral and disagree answers in six departments"));
            });
        });
    });
}
