using System.Net;
using System.Text;
using ClosedXML.Excel;
using SchoolOS.Application.Reports;

namespace SchoolOS.Infrastructure.Reports;

/// <summary>
/// XLSX via ClosedXML and printable HTML via hand-written markup. PDF is intentionally
/// produced by the browser's print dialog: Arabic shaping and bidi ordering are the
/// browser's strongest suit, fonts ship with the OS, and the deployment needs no
/// commercial licence (docs/requirements.md §4.11 "printable layouts").
/// </summary>
public sealed class ReportExporter : IReportExporter
{
    private const string WorkbookFontName = "Calibri";

    public byte[] ToXlsx(ReportTableDto table, ReportExportContext context)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(SafeSheetName(table, context));

        // RTL sheet so Excel mirrors the columns for Arabic consumers (spec §4.11).
        sheet.RightToLeft = context.Arabic;

        var headerRow = 1;
        if (!string.IsNullOrWhiteSpace(context.SchoolName))
        {
            var title = sheet.Cell(1, 1);
            title.Value = context.SchoolName;
            title.Style.Font.Bold = true;
            title.Style.Font.FontSize = 14;
            if (table.Columns.Count > 1)
            {
                sheet.Range(1, 1, 1, table.Columns.Count).Merge();
            }
            headerRow = 2;
        }

        var reportTitle = sheet.Cell(headerRow, 1);
        reportTitle.Value = context.Arabic ? table.TitleAr : table.TitleEn;
        reportTitle.Style.Font.Bold = true;
        reportTitle.Style.Font.FontSize = 12;
        if (table.Columns.Count > 1)
        {
            sheet.Range(headerRow, 1, headerRow, table.Columns.Count).Merge();
        }

        var subtitle = context.Arabic ? table.SubtitleAr : table.SubtitleEn;
        var columnHeaderRow = headerRow + 1;
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var subtitleCell = sheet.Cell(columnHeaderRow, 1);
            subtitleCell.Value = subtitle;
            subtitleCell.Style.Font.Italic = true;
            if (table.Columns.Count > 1)
            {
                sheet.Range(columnHeaderRow, 1, columnHeaderRow, table.Columns.Count).Merge();
            }
            columnHeaderRow++;
        }

        for (var index = 0; index < table.Columns.Count; index++)
        {
            var column = table.Columns[index];
            var cell = sheet.Cell(columnHeaderRow, index + 1);
            cell.Value = context.Arabic ? column.LabelAr : column.LabelEn;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF5");
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        }

        var rowNumber = columnHeaderRow;
        foreach (var row in table.Rows.Items)
        {
            rowNumber++;
            for (var index = 0; index < table.Columns.Count; index++)
            {
                var column = table.Columns[index];
                var cell = sheet.Cell(rowNumber, index + 1);
                var value = row.TryGetValue(column.Key, out var raw) ? raw : null;

                if (value is null)
                {
                    continue;
                }

                if (column.Numeric && decimal.TryParse(
                    value.Replace("%", string.Empty, StringComparison.Ordinal),
                    System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var number))
                {
                    cell.Value = number;
                    cell.Style.NumberFormat.Format = value.Contains('%', StringComparison.Ordinal)
                        ? "0.0\"%\""
                        : "0.00";
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }
                else
                {
                    // Force text so a leading-zero student number is not turned into a number.
                    cell.SetValue(value);
                    cell.Style.NumberFormat.Format = "@";
                }
            }
        }

        var headerRange = sheet.Range(columnHeaderRow, 1, columnHeaderRow, table.Columns.Count);
        headerRange.SetAutoFilter();
        sheet.SheetView.FreezeRows(columnHeaderRow);
        sheet.Columns().AdjustToContents(10, 60);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public string ToPrintableHtml(ReportTableDto table, ReportExportContext context)
    {
        var direction = context.Arabic ? "rtl" : "ltr";
        var language = context.Arabic ? "ar" : "en";
        var title = context.Arabic ? table.TitleAr : table.TitleEn;
        var subtitle = context.Arabic ? table.SubtitleAr : table.SubtitleEn;

        var builder = new StringBuilder();
        builder.Append("<!doctype html><html lang=\"").Append(language)
            .Append("\" dir=\"").Append(direction).Append("\"><head><meta charset=\"utf-8\">")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
            .Append("<title>").Append(WebUtility.HtmlEncode(title)).Append(" — ")
            .Append(WebUtility.HtmlEncode(context.SchoolName)).Append("</title>")
            .Append("<style>").Append(PrintStyles).Append("</style></head><body>")
            .Append("<header><div class=\"school\">").Append(WebUtility.HtmlEncode(context.SchoolName))
            .Append("</div><h1>").Append(WebUtility.HtmlEncode(title)).Append("</h1>");

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            builder.Append("<p class=\"subtitle\">").Append(WebUtility.HtmlEncode(subtitle)).Append("</p>");
        }

        builder.Append("<p class=\"meta\">")
            .Append(WebUtility.HtmlEncode(context.GeneratedAt.ToString("yyyy-MM-dd HH:mm")))
            .Append(" · ").Append(table.Rows.Total).Append(context.Arabic ? " صف" : " rows")
            .Append("</p></header><main><table><thead><tr>");

        foreach (var column in table.Columns)
        {
            builder.Append("<th").Append(column.Numeric ? " class=\"num\"" : string.Empty).Append('>')
                .Append(WebUtility.HtmlEncode(context.Arabic ? column.LabelAr : column.LabelEn))
                .Append("</th>");
        }

        builder.Append("</tr></thead><tbody>");
        foreach (var row in table.Rows.Items)
        {
            builder.Append("<tr>");
            foreach (var column in table.Columns)
            {
                var value = row.TryGetValue(column.Key, out var raw) ? raw : null;
                builder.Append("<td").Append(column.Numeric ? " class=\"num\"" : string.Empty).Append('>')
                    .Append(WebUtility.HtmlEncode(value ?? string.Empty))
                    .Append("</td>");
            }
            builder.Append("</tr>");
        }

        builder.Append("</tbody></table></main><footer>SchoolOS</footer></body></html>");
        return builder.ToString();
    }

    private static string SafeSheetName(ReportTableDto table, ReportExportContext context)
    {
        // Excel forbids : \ / ? * [ ] and caps sheet names at 31 characters.
        var name = context.Arabic ? table.TitleAr : table.TitleEn;
        foreach (var invalid in new[] { ':', '\\', '/', '?', '*', '[', ']' })
        {
            name = name.Replace(invalid, ' ');
        }

        name = name.Trim();
        return name.Length switch
        {
            0 => "Report",
            > 31 => name[..31],
            _ => name
        };
    }

    private const string PrintStyles = """
        :root { color-scheme: light; }
        * { box-sizing: border-box; }
        body { margin: 0; padding: 24px; font-family: "Segoe UI", Tahoma, Arial, sans-serif;
               font-size: 12px; color: #111; background: #fff; }
        header { border-bottom: 2px solid #1f3b57; padding-bottom: 8px; margin-bottom: 16px; }
        .school { font-size: 16px; font-weight: 700; color: #1f3b57; }
        h1 { font-size: 20px; margin: 6px 0 2px; }
        .subtitle { margin: 0; color: #444; }
        .meta { margin: 6px 0 0; color: #666; font-size: 11px; }
        table { width: 100%; border-collapse: collapse; }
        thead { display: table-header-group; }
        th, td { border: 1px solid #c9d3de; padding: 5px 7px; text-align: start;
                 vertical-align: top; }
        th { background: #e8eef5; font-weight: 600; white-space: nowrap; }
        tbody tr:nth-child(even) { background: #f7f9fc; }
        .num { text-align: end; font-variant-numeric: tabular-nums; }
        footer { margin-top: 16px; color: #888; font-size: 10px; }
        @page { size: A4 landscape; margin: 12mm; }
        @media print { body { padding: 0; } thead { display: table-header-group; } }
        """;
}
