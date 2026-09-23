using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RestroSync.Models.ViewModels;

namespace RestroSync.Services;

/// <summary>
/// Renders the manager's sales report as a PDF using QuestPDF. Kept separate from the
/// controller so the same layout can be reused (e.g. emailed or scheduled later).
/// </summary>
public class ReportPdfService
{
    private const string Accent = "#059669"; // emerald-600
    private const string Muted = "#64748b";  // slate-500
    private const string Dark = "#0f172a";   // slate-900

    public byte[] BuildSalesReport(ManagerReportsViewModel model, string generatedBy)
    {
        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(t => t.FontSize(9).FontColor(Dark));

                page.Header().Element(header => ComposeHeader(header, model, generatedBy));
                page.Content().Element(content => ComposeContent(content, model));
                page.Footer().Element(ComposeFooter);
            });
        });

        return document.GeneratePdf();
    }

    private static void ComposeHeader(IContainer container, ManagerReportsViewModel model, string generatedBy)
    {
        container.PaddingBottom(10).BorderBottom(1).BorderColor("#e2e8f0").Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Text("RestroSync — Sales report").FontSize(16).Bold().FontColor(Accent);
                col.Item().Text(model.Restaurant.RestaurantName).FontSize(11).SemiBold();
                if (!string.IsNullOrWhiteSpace(model.Restaurant.Address))
                {
                    col.Item().Text(model.Restaurant.Address).FontColor(Muted);
                }
            });

            row.ConstantItem(190).Column(col =>
            {
                col.Item().AlignRight().Text($"Period: {model.From:MMM d, yyyy} – {model.To:MMM d, yyyy}").FontColor(Muted);
                col.Item().AlignRight().Text($"Generated: {DateTime.Now:MMM d, yyyy h:mm tt}").FontColor(Muted);
                col.Item().AlignRight().Text($"By: {generatedBy}").FontColor(Muted);
            });
        });
    }

    private static void ComposeContent(IContainer container, ManagerReportsViewModel model)
    {
        container.PaddingVertical(12).Column(col =>
        {
            col.Spacing(14);

            // ---- KPI summary ----
            col.Item().Row(row =>
            {
                Kpi(row, "Net revenue", Money(model.Revenue));
                Kpi(row, "Orders", model.OrderCount.ToString("N0"));
                Kpi(row, "Avg. order value", Money(model.AverageOrderValue));
                Kpi(row, "Items sold", model.ItemsSold.ToString("N0"));
            });
            col.Item().Row(row =>
            {
                Kpi(row, "Discounts", Money(model.DiscountTotal));
                Kpi(row, "Tax collected", Money(model.TaxTotal));
                Kpi(row, "Cancelled orders", model.CancelledCount.ToString("N0"));
                Kpi(row, "Days in period", model.DayCount.ToString("N0"));
            });

            // ---- Sales by day ----
            SectionTitle(col, "Sales by day");
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.RelativeColumn(2);
                    c.RelativeColumn();
                    c.RelativeColumn();
                });
                table.Header(h =>
                {
                    h.Cell().Element(HeadCell).Text("Date");
                    h.Cell().Element(HeadCell).AlignRight().Text("Orders");
                    h.Cell().Element(HeadCell).AlignRight().Text("Revenue");
                });

                foreach (var day in model.ByDay)
                {
                    table.Cell().Element(BodyCell).Text(day.Day.ToString("ddd, MMM d yyyy"));
                    table.Cell().Element(BodyCell).AlignRight().Text(day.Orders.ToString("N0"));
                    table.Cell().Element(BodyCell).AlignRight().Text(Money(day.Revenue));
                }

                if (model.ByDay.Count == 0)
                {
                    table.Cell().ColumnSpan(3).Element(BodyCell).Text("No orders in this period.").FontColor(Muted);
                }
            });

            // ---- Top selling items ----
            SectionTitle(col, "Top selling items");
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.RelativeColumn(3);
                    c.RelativeColumn(2);
                    c.RelativeColumn();
                    c.RelativeColumn(1.5f);
                });
                table.Header(h =>
                {
                    h.Cell().Element(HeadCell).Text("Item");
                    h.Cell().Element(HeadCell).Text("Category");
                    h.Cell().Element(HeadCell).AlignRight().Text("Qty");
                    h.Cell().Element(HeadCell).AlignRight().Text("Revenue");
                });

                foreach (var item in model.TopItems)
                {
                    table.Cell().Element(BodyCell).Text(item.Name);
                    table.Cell().Element(BodyCell).Text(item.CategoryName).FontColor(Muted);
                    table.Cell().Element(BodyCell).AlignRight().Text(item.QtySold.ToString("N0"));
                    table.Cell().Element(BodyCell).AlignRight().Text(Money(item.Revenue));
                }

                if (model.TopItems.Count == 0)
                {
                    table.Cell().ColumnSpan(4).Element(BodyCell).Text("No items sold in this period.").FontColor(Muted);
                }
            });

            // ---- Breakdowns ----
            col.Item().Row(row =>
            {
                row.RelativeItem().Element(c => Breakdown(c, "Revenue by category", model.ByCategory));
                row.ConstantItem(14).Text(string.Empty);
                row.RelativeItem().Element(c => Breakdown(c, "Orders by type", model.ByOrderType));
                row.ConstantItem(14).Text(string.Empty);
                row.RelativeItem().Element(c => Breakdown(c, "Payments", model.ByPaymentMethod));
            });
        });
    }

    private static void Breakdown(IContainer container, string title, List<ReportMixRow> rows)
    {
        container.Column(col =>
        {
            col.Item().PaddingBottom(3).Text(title).SemiBold().FontColor(Accent);
            foreach (var row in rows)
            {
                col.Item().Row(r =>
                {
                    r.RelativeItem().Text(row.Label).FontColor(Dark);
                    r.ConstantItem(80).AlignRight().Text($"{row.Count:N0} · {Money(row.Amount)}").FontColor(Muted);
                });
            }
            if (rows.Count == 0)
            {
                col.Item().Text("—").FontColor(Muted);
            }
        });
    }

    private static void Kpi(RowDescriptor row, string label, string value)
    {
        row.RelativeItem().Border(1).BorderColor("#e2e8f0").Padding(7).Column(col =>
        {
            col.Item().Text(label).FontSize(8).FontColor(Muted);
            col.Item().Text(value).FontSize(12).Bold();
        });
    }

    private static void SectionTitle(ColumnDescriptor col, string title)
    {
        col.Item().PaddingTop(2).Text(title).FontSize(11).Bold().FontColor(Accent);
    }

    private static IContainer HeadCell(IContainer container) =>
        container.Background("#f1f5f9").PaddingVertical(4).PaddingHorizontal(5)
            .BorderBottom(1).BorderColor("#cbd5e1").DefaultTextStyle(t => t.SemiBold().FontSize(8.5f));

    private static IContainer BodyCell(IContainer container) =>
        container.BorderBottom(1).BorderColor("#eef2f6").PaddingVertical(3).PaddingHorizontal(5);

    private static void ComposeFooter(IContainer container)
    {
        container.BorderTop(1).BorderColor("#e2e8f0").PaddingTop(5).Row(row =>
        {
            row.RelativeItem().Text("RestroSync · Confidential").FontSize(8).FontColor(Muted);
            row.ConstantItem(90).AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        });
    }

    private static string Money(decimal value) => $"PHP {value:N2}";
}
