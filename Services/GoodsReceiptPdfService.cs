using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RestroSync.Models.ViewModels;

namespace RestroSync.Services;

/// <summary>
/// Renders a goods receipt (the supplier transaction record) as an A4 PDF with QuestPDF.
///
/// It mirrors the on-screen document exactly: supplier, purchase order, receiving number,
/// the supplier's own invoice reference, what arrived and at what price, who received it,
/// and whether it has been paid. The "not an official receipt" note is part of the layout —
/// this document proves what was received, it is not a payment receipt from the supplier.
/// </summary>
public class GoodsReceiptPdfService
{
    private const string Accent = "#059669"; // emerald-600
    private const string Muted = "#64748b";  // slate-500
    private const string Dark = "#0f172a";   // slate-900

    public byte[] Build(StaffGoodsReceiptViewModel model)
    {
        var document = CreateDocument(model);
        return document.GeneratePdf();
    }

    /// <summary>
    /// The same document as a raster image (PNG). This is what the print sheet uses: printing a
    /// picture of the server's own render produces the same paper in every browser without depending
    /// on a PDF viewer, and because the sheet is an image there is no figure in the page for anyone to
    /// rewrite with "Inspect element" before printing.
    /// </summary>
    public byte[] BuildImage(StaffGoodsReceiptViewModel model, int dpi = 200)
    {
        var document = CreateDocument(model);

        return document.GenerateImages(new ImageGenerationSettings
        {
            ImageFormat = ImageFormat.Png,
            RasterDpi = dpi
        }).First();
    }

    private static IDocument CreateDocument(StaffGoodsReceiptViewModel model)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(t => t.FontSize(9).FontColor(Dark));

                page.Header().Element(header => ComposeHeader(header, model));
                page.Content().Element(content => ComposeContent(content, model));
                page.Footer().Element(ComposeFooter);
            });
        });
    }

    private static void ComposeHeader(IContainer container, StaffGoodsReceiptViewModel model)
    {
        container.PaddingBottom(10).BorderBottom(1).BorderColor("#e2e8f0").Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Text("RestroSync — Goods Receipt").FontSize(16).Bold().FontColor(Accent);
                col.Item().Text(model.Restaurant.RestaurantName).FontSize(11).SemiBold();
                if (!string.IsNullOrWhiteSpace(model.Restaurant.Address))
                {
                    col.Item().Text(model.Restaurant.Address).FontColor(Muted);
                }
            });

            row.ConstantItem(200).Column(col =>
            {
                col.Item().AlignRight().Text($"Receiving no.: {model.Receiving.ReceivingNumber}").SemiBold();
                col.Item().AlignRight().Text($"Date received: {ReceivedAt(model):MMM d, yyyy h:mm tt}").FontColor(Muted);
                col.Item().AlignRight().Text($"Printed: {DateTime.Now:MMM d, yyyy h:mm tt}").FontColor(Muted);
            });
        });
    }

    private static void ComposeContent(IContainer container, StaffGoodsReceiptViewModel model)
    {
        container.PaddingVertical(12).Column(col =>
        {
            col.Spacing(14);

            // ---- Who / against what ----
            col.Item().Row(row =>
            {
                row.RelativeItem().Element(c => FactBlock(c, "Supplier", new[]
                {
                    model.Receiving.SupplierName,
                    model.SupplierContact,
                    model.SupplierPhone
                }));

                row.ConstantItem(16).Text(string.Empty);

                row.RelativeItem().Element(c => FactBlock(c, "Reference", new[]
                {
                    $"Purchase order: {model.Receiving.PurchaseNumber}",
                    $"Receiving no.: {model.Receiving.ReceivingNumber}",
                    string.IsNullOrWhiteSpace(model.Receiving.SupplierInvoiceNumber)
                        ? "Supplier invoice: —"
                        : $"Supplier invoice: {model.Receiving.SupplierInvoiceNumber}"
                }));
            });

            // ---- Items ----
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.RelativeColumn(4);   // item
                    c.RelativeColumn(1.6f); // qty
                    c.RelativeColumn(1.6f); // unit price
                    c.RelativeColumn(1.8f); // amount
                });

                table.Header(h =>
                {
                    h.Cell().Element(HeadCell).Text("Item");
                    h.Cell().Element(HeadCell).AlignRight().Text("Qty");
                    h.Cell().Element(HeadCell).AlignRight().Text("Unit price");
                    h.Cell().Element(HeadCell).AlignRight().Text("Amount");
                });

                foreach (var line in model.Lines)
                {
                    table.Cell().Element(BodyCell).Text(line.InventoryName);
                    table.Cell().Element(BodyCell).AlignRight().Text($"{line.QtyReceived} {line.UnitType}");
                    table.Cell().Element(BodyCell).AlignRight().Text(Money(line.UnitCost));
                    table.Cell().Element(BodyCell).AlignRight().Text(Money(line.Amount));
                }

                if (model.Lines.Count == 0)
                {
                    table.Cell().ColumnSpan(4).Element(BodyCell).Text("No lines on this receiving.").FontColor(Muted);
                }
            });

            // ---- Total ----
            col.Item().AlignRight().Width(220).BorderTop(1).BorderColor("#e2e8f0").PaddingTop(6).Column(total =>
            {
                total.Item().Row(r =>
                {
                    r.RelativeItem().Text("Total").Bold();
                    r.ConstantItem(110).AlignRight().Text(Money(model.Total)).Bold().FontSize(11);
                });

                var paid = model.Receiving.AmountPaid;
                if (paid > 0)
                {
                    total.Item().Row(r =>
                    {
                        r.RelativeItem().Text("Paid").FontColor(Muted);
                        r.ConstantItem(110).AlignRight().Text(Money(paid)).FontColor(Muted);
                    });
                    total.Item().Row(r =>
                    {
                        r.RelativeItem().Text("Balance").SemiBold();
                        r.ConstantItem(110).AlignRight().Text(Money(Math.Max(0m, model.Total - paid))).SemiBold();
                    });
                }
            });

            // ---- Received by / payment ----
            col.Item().Row(row =>
            {
                row.RelativeItem().Element(c => FactBlock(c, "Received by", new[]
                {
                    model.ReceivedByName,
                    "Recorded in RestroSync at " + ReceivedAt(model).ToString("MMM d, yyyy h:mm tt")
                }));

                row.ConstantItem(16).Text(string.Empty);

                row.RelativeItem().Element(c => FactBlock(c, "Payment status", new[]
                {
                    PaymentLabel(model.Receiving.PaymentStatus),
                    string.IsNullOrWhiteSpace(model.Receiving.SupplierInvoiceNumber)
                        ? "No supplier invoice recorded yet."
                        : $"Supplier invoice {model.Receiving.SupplierInvoiceNumber}"
                }));
            });

            // ---- Note ----
            col.Item().Background("#fef3c7").Padding(8).Text(model.DocumentNote)
                .FontSize(8.5f).FontColor("#92400e");
        });
    }

    private static void FactBlock(IContainer container, string title, IEnumerable<string?> lines)
    {
        container.Column(col =>
        {
            col.Item().Text(title).FontSize(8).SemiBold().FontColor(Muted);
            foreach (var line in lines.Where(l => !string.IsNullOrWhiteSpace(l)))
            {
                col.Item().Text(line!);
            }
        });
    }

    private static void ComposeFooter(IContainer container)
    {
        container.BorderTop(1).BorderColor("#e2e8f0").PaddingTop(5).Row(row =>
        {
            row.RelativeItem().Text("RestroSync · Goods receipt — not an official receipt").FontSize(8).FontColor(Muted);
            row.ConstantItem(90).AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        });
    }

    private static IContainer HeadCell(IContainer container) =>
        container.Background("#f1f5f9").PaddingVertical(4).PaddingHorizontal(5)
            .BorderBottom(1).BorderColor("#cbd5e1").DefaultTextStyle(t => t.SemiBold().FontSize(8.5f));

    private static IContainer BodyCell(IContainer container) =>
        container.BorderBottom(1).BorderColor("#eef2f6").PaddingVertical(3).PaddingHorizontal(5);

    /// <summary>
    /// Timestamps are stored in UTC; the document prints them in the branch's local time, exactly like
    /// the screen does, so the paper and the system never disagree by the timezone offset.
    /// </summary>
    private static DateTime ReceivedAt(StaffGoodsReceiptViewModel model) =>
        (model.Receiving.ConfirmedAt ?? model.Receiving.CreatedAt).ToLocalTime();

    private static string PaymentLabel(string status) => status switch
    {
        "PAID" => "PAID",
        "PARTIAL" => "PARTIALLY PAID",
        _ => "UNPAID"
    };

    private static string Money(decimal value) => $"PHP {value:N2}";
}
