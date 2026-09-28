using System.Globalization;
using System.Security;
using System.Text;
using RestroSync.Models;
using RestroSync.Models.ViewModels;

namespace RestroSync.Services;

/// <summary>
/// The 80 mm receipt, rendered by the server as a picture.
///
/// The screen copy on the bill page is HTML, which anyone can rewrite with "Inspect element" and then
/// print, so the copy that actually reaches paper is built here as an SVG image. The print sheet holds
/// nothing but an &lt;img&gt; — the same trick the goods receipt uses — so there is no figure in the page
/// to edit before it prints. The slip itself is the same 80 mm layout as the screen preview
/// (letterhead, QTY / DESC / AMT, totals, barcode, thank-you line); the print sheet is what scales it
/// up to fill the whole sheet of paper.
///
/// Also the single source of the receipt's derived labels (station, host, payment line, barcode), so
/// the preview and the printed slip can never disagree.
/// </summary>
public static class ReceiptSheet
{
    // 80 mm at 96 dpi is 302 css px, 4 mm of margin is 15 px — the proportions the old print CSS used.
    private const double PageWidth = 302;
    private const double Margin = 15;
    private const double ContentWidth = PageWidth - Margin * 2;
    private const double LineHeight = 16;
    private const double Tiny = 9.5;
    private const double Small = 10;
    private const double Normal = 11.5;
    private const double Big = 15;
    private const double MonoAdvance = 0.6;   // monospace advance per font-size unit
    private const double QtyColumn = 34;      // where the description column starts
    private const double AmountColumn = 80;   // width reserved for the money column on the right
    private const double AmountGap = 8;

    // ---------------------------------------------------------------- shared labels

    /// <summary>Where the food is going: the table, or TAKE-OUT / the order type.</summary>
    public static string Station(Order order) => order.Table?.TableNumber is string tableNumber
        ? $"TAB {tableNumber.ToUpperInvariant()}"
        : order.OrderType == "Takeaway" ? "TAKE-OUT" : order.OrderType.ToUpperInvariant();

    /// <summary>The station line, with the guest's name on take-away orders.</summary>
    public static string Heading(Order order) => order.CustomerName is { Length: > 0 } customer
        ? $"{Station(order)} ({customer})"
        : Station(order);

    /// <summary>Who took the order — the cashier's first name, like a real till slip.</summary>
    public static string Host(Order order) =>
        (order.User?.FullName ?? order.User?.Email ?? "Staff").Trim()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Staff";

    /// <summary>"UNPAID" until the bill is settled, then "GCASH REF-123".</summary>
    public static string PaymentLine(Order order)
    {
        if (order.PaidAt is null)
        {
            return "UNPAID";
        }

        var paidWith = (order.PaymentMethod ?? "PAID").ToUpperInvariant();
        return string.IsNullOrWhiteSpace(order.PaymentReference) ? paidWith : $"{paidWith} {order.PaymentReference}";
    }

    /// <summary>
    /// The decorative barcode: each character contributes three bars, kept wide enough that a thermal
    /// head does not blur them into one block. Shared with the screen preview so both draw the same
    /// pattern.
    /// </summary>
    public static List<(int Width, bool IsBar)> Barcode(string orderNumber)
    {
        var bars = new List<(int Width, bool IsBar)> { (6, false) }; // quiet zone

        foreach (var character in orderNumber)
        {
            bars.Add((2 + character % 3 * 2, true));
            bars.Add((2 + character % 2 * 2, false));
            bars.Add((2 + character / 3 % 3 * 2, true));
            bars.Add((2, false));
            bars.Add((2 + character % 2 * 2, true));
            bars.Add((3, false));
        }

        bars.Add((6, false)); // quiet zone
        return bars;
    }

    public static int BarcodeUnits(IEnumerable<(int Width, bool IsBar)> bars) => bars.Sum(b => b.Width);

    // ---------------------------------------------------------------- the slip

    /// <summary>Renders the receipt for one bill as a standalone SVG document.</summary>
    public static string BuildSvg(CashierBillViewModel model)
    {
        var order = model.Order;
        var restaurant = model.Restaurant;

        var body = new StringBuilder();
        var y = Margin + Normal;                                   // first text baseline
        var chars = (int)(ContentWidth / (Normal * MonoAdvance));  // characters that fit on a line
        var descriptionChars = (int)((ContentWidth - QtyColumn - AmountColumn - AmountGap) / (Normal * MonoAdvance));

        void Text(string value, double size = Normal, bool bold = false, string anchor = "start",
                  double x = Margin, double gap = 0, double spacing = 0)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            y += gap;
            body.Append("<text x=\"").Append(N(x)).Append("\" y=\"").Append(N(y))
                .Append("\" font-size=\"").Append(N(size)).Append('"');
            if (bold) body.Append(" font-weight=\"bold\"");
            if (anchor != "start") body.Append(" text-anchor=\"").Append(anchor).Append('"');
            if (spacing > 0) body.Append(" letter-spacing=\"").Append(N(spacing)).Append('"');
            body.Append('>').Append(SecurityElement.Escape(value)).Append("</text>");
            y += LineHeight;
        }

        void Rule(double gap = 6)
        {
            y += gap;
            body.Append("<line x1=\"").Append(N(Margin)).Append("\" y1=\"").Append(N(y))
                .Append("\" x2=\"").Append(N(PageWidth - Margin)).Append("\" y2=\"").Append(N(y))
                .Append("\" stroke=\"#000\" stroke-width=\"1\" stroke-dasharray=\"3 3\" />");
            y += gap + LineHeight / 2;
        }

        void Spacer(double height) => y += height;

        // ---- Letterhead ----
        Text(restaurant.RestaurantName.ToUpperInvariant(), Big, bold: true, anchor: "middle", x: PageWidth / 2, spacing: 0.6);

        if (!string.IsNullOrWhiteSpace(restaurant.Address))
        {
            foreach (var line in Wrap(restaurant.Address, chars))
            {
                Text(line, Normal, anchor: "middle", x: PageWidth / 2);
            }
        }

        // ---- When / where / who / how paid ----
        Spacer(4);
        Text(order.CreatedAt.ToLocalTime().ToString("MM/dd/yyyy"), gap: 6);
        Text(order.CreatedAt.ToLocalTime().ToString("hh:mm tt"), anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

        var heading = Heading(order);
        var host = $"HOST {Host(order).ToUpperInvariant()}";
        Text(Fit(heading.ToUpperInvariant(), chars - host.Length - 1), gap: 2);
        Text(host, anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

        var payment = PaymentLine(order).ToUpperInvariant();
        Text(Fit(payment, chars - order.OrderNumber.Length - 1), gap: 2);
        Text(order.OrderNumber, anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

        // ---- Items ----
        Rule(4);
        Text("QTY", bold: true);
        Text("DESC", bold: true, x: Margin + QtyColumn, gap: -LineHeight);
        Text("AMT", bold: true, anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

        y += 3;
        foreach (var line in order.Items)
        {
            var nameLines = Wrap(line.MenuItem.MenuName.ToUpperInvariant(), descriptionChars);
            if (nameLines.Count == 0)
            {
                nameLines.Add(string.Empty);
            }

            Text(line.Qty.ToString(CultureInfo.InvariantCulture));
            Text(nameLines[0], x: Margin + QtyColumn, gap: -LineHeight);
            Text($"₱{line.Subtotal:N2}", anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

            foreach (var extra in nameLines.Skip(1))
            {
                Text(extra, x: Margin + QtyColumn);
            }
        }

        if (order.Items.Count == 0)
        {
            Text("NO ITEMS");
        }

        // ---- Totals ----
        Rule();
        var labelX = PageWidth - Margin - AmountColumn - 2;
        Text("SUBTOTAL", anchor: "end", x: labelX, gap: 2);
        Text($"₱{order.Subtotal:N2}", anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

        if (order.Discount > 0)
        {
            Text("DISCOUNT", anchor: "end", x: labelX);
            Text($"-₱{order.Discount:N2}", anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

            // Name what took the money off: the promotion, or the guest's loyalty points. Without this
            // the slip just says "DISCOUNT" and a guest redeeming points cannot see them acknowledged.
            string? note = null;
            if (order.Promotion is not null)
            {
                note = order.Promotion.PromotionName.ToUpperInvariant()
                       + (string.IsNullOrWhiteSpace(order.Promotion.Code) ? string.Empty : $" · {order.Promotion.Code}");
            }
            else if (order.PointsRedeemed > 0)
            {
                note = $"LOYALTY · {order.PointsRedeemed} POINT(S)";
            }

            if (note is not null)
            {
                Text(Fit(note, (int)((AmountColumn + 90) / (Small * MonoAdvance))), Tiny, anchor: "end", x: PageWidth - Margin);
            }
        }

        Text("TAX", anchor: "end", x: labelX);
        Text($"₱{order.Tax:N2}", anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

        Rule();
        Text("BALANCE", 13, bold: true, anchor: "end", x: labelX);
        Text($"₱{order.Total:N2}", 13, bold: true, anchor: "end", x: PageWidth - Margin, gap: -LineHeight);

        // ---- Booking / kitchen note ----
        if (model.ReservationLabel is not null || !string.IsNullOrWhiteSpace(order.Notes))
        {
            Rule();
            if (model.ReservationLabel is not null)
            {
                foreach (var line in Wrap($"BOOKING: {model.ReservationLabel.ToUpperInvariant()}", chars))
                {
                    Text(line);
                }
            }

            if (!string.IsNullOrWhiteSpace(order.Notes))
            {
                foreach (var line in Wrap($"NOTE: {order.Notes.ToUpperInvariant()}", chars))
                {
                    Text(line);
                }
            }
        }

        // ---- Barcode, order number, footer ----
        var bars = Barcode(order.OrderNumber);
        var units = BarcodeUnits(bars);
        var scale = ContentWidth / units;
        const double barHeight = 44;

        y += 10;
        body.Append("<g transform=\"translate(").Append(N(Margin)).Append(',').Append(N(y)).Append(")\">");
        var cursor = 0.0;
        foreach (var (width, isBar) in bars)
        {
            if (isBar)
            {
                body.Append("<rect x=\"").Append(N(cursor * scale)).Append("\" y=\"0\" width=\"")
                    .Append(N(width * scale)).Append("\" height=\"").Append(N(barHeight))
                    .Append("\" fill=\"#000000\" />");
            }

            cursor += width;
        }
        body.Append("</g>");
        y += barHeight + LineHeight;

        Text(order.OrderNumber, anchor: "middle", x: PageWidth / 2, spacing: 3);
        Text("*** THANK YOU ***", bold: true, anchor: "middle", x: PageWidth / 2, gap: 6);

        if (order.PaidAt is not null)
        {
            Text(order.PaidAt.Value.ToLocalTime().ToString("MM/dd/yyyy hh:mm tt"), anchor: "middle", x: PageWidth / 2);
        }

        var height = y + Margin;
        var svg = new StringBuilder();
        svg.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Append(N(PageWidth))
            .Append("\" height=\"").Append(N(height)).Append("\" viewBox=\"0 0 ")
            .Append(N(PageWidth)).Append(' ').Append(N(height))
            .Append("\" font-family=\"Consolas, 'Courier New', monospace\" fill=\"#000000\">")
            .Append("<rect width=\"").Append(N(PageWidth)).Append("\" height=\"").Append(N(height))
            .Append("\" fill=\"#ffffff\" />")
            .Append(body)
            .Append("</svg>");

        return svg.ToString();
    }

    /// <summary>Trims text to what fits, with an ellipsis, so a long value cannot run off the slip.</summary>
    private static string Fit(string value, int maxChars) =>
        maxChars <= 1 || value.Length <= maxChars ? value : value[..(maxChars - 1)] + "…";

    /// <summary>Greedy word wrap; a single over-long word is cut to fit.</summary>
    private static List<string> Wrap(string value, int maxChars)
    {
        var lines = new List<string>();
        if (maxChars < 1)
        {
            return lines;
        }

        var current = new StringBuilder();
        foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : $"{current} {word}";
            if (candidate.Length <= maxChars)
            {
                current.Clear().Append(candidate);
                continue;
            }

            if (current.Length > 0)
            {
                lines.Add(current.ToString());
                current.Clear();
            }

            var rest = word;
            while (rest.Length > maxChars)
            {
                lines.Add(rest[..maxChars]);
                rest = rest[maxChars..];
            }

            current.Append(rest);
        }

        if (current.Length > 0)
        {
            lines.Add(current.ToString());
        }

        return lines;
    }

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
