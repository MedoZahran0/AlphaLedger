using AlphaLedger.Core.Entities;
using AlphaLedger.Core.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AlphaLedger.App.Services;

/// <summary>Builds a ready-to-send financial claim from a saved office operation.</summary>
public sealed class OperationClaimPdfService
{
    public void Export(string filePath, CompanyListItem company, OfficeOperation operation)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(42);
                page.DefaultTextStyle(style => style.FontFamily("Segoe UI").FontSize(11));
                page.Header().Column(column =>
                {
                    column.Item().Text("Alpha Ledger").FontSize(20).Bold().FontColor(Colors.Blue.Darken3);
                    column.Item().Text("مطالبة مالية").FontSize(24).Bold().FontColor(Colors.Grey.Darken3);
                    column.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                });

                page.Content().PaddingVertical(22).Column(column =>
                {
                    column.Spacing(14);
                    column.Item().Text("بيانات العميل").FontSize(14).Bold().FontColor(Colors.Blue.Darken3);
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns => { columns.ConstantColumn(145); columns.RelativeColumn(); });
                        AddRow(table, "اسم الشركة", company.DisplayName);
                        AddRow(table, "كود الشركة", company.Code);
                        AddRow(table, "الرقم الضريبي", company.TaxRegistrationNumber ?? "—");
                        AddRow(table, "تاريخ الإصدار", DateTime.Today.ToString("yyyy/MM/dd"));
                    });

                    column.Item().PaddingTop(8).Text("تفاصيل العملية").FontSize(14).Bold().FontColor(Colors.Blue.Darken3);
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns => { columns.ConstantColumn(145); columns.RelativeColumn(); });
                        AddRow(table, "نوع الخدمة", operation.ServiceCategory);
                        AddRow(table, "وصف العملية", string.IsNullOrWhiteSpace(operation.Description) ? "—" : operation.Description);
                        AddRow(table, "الفترة الضريبية", operation.TaxPeriod ?? "—");
                        AddRow(table, "تاريخ الاستحقاق", operation.DueDate?.ToString("yyyy/MM/dd") ?? "—");
                    });

                    column.Item().PaddingTop(10).Background(Colors.Blue.Lighten5).Padding(16).Row(row =>
                    {
                        row.RelativeItem().Text("إجمالي المطالبة").FontSize(16).Bold();
                        row.ConstantItem(190).AlignRight().Text($"{operation.AgreedFee:N2} جنيه مصري").FontSize(18).Bold().FontColor(Colors.Blue.Darken3);
                    });

                    column.Item().PaddingTop(18).Text("برجاء سداد قيمة المطالبة وفقاً للاتفاق الخاص بالخدمة. هذه المطالبة تم إنشاؤها تلقائياً من بيانات العملية المسجلة في Alpha Ledger.")
                        .FontColor(Colors.Grey.Darken1);
                });

                page.Footer().AlignCenter().DefaultTextStyle(style => style.FontSize(9).FontColor(Colors.Grey.Medium)).Text(text =>
                {
                    text.Span("Alpha Ledger • مطالبة رقم ");
                    text.Span(operation.Id.ToString("N")[..8].ToUpperInvariant()).Bold();
                });
            });
        }).GeneratePdf(filePath);
    }

    private static void AddRow(TableDescriptor table, string label, string value)
    {
        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingVertical(7).Text(label).Bold();
        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingVertical(7).Text(value);
    }
}
