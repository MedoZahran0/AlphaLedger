using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Globalization;
using AlphaLedger.App.Localization;
using Microsoft.Win32;

namespace AlphaLedger.App.Services;

public sealed class WindowsDialogService
{
    public void Info(string message, string? title = null)
        => Show(message, title ?? LocalizationService.Instance.GetString("DialogInfoTitle"), MessageBoxImage.Information, MessageBoxButton.OK);

    public void Warning(string message, string? title = null)
        => Show(message, title ?? LocalizationService.Instance.GetString("DialogWarningTitle"), MessageBoxImage.Warning, MessageBoxButton.OK);

    public void Error(string message, string? title = null)
        => Show(message, title ?? LocalizationService.Instance.GetString("DialogErrorTitle"), MessageBoxImage.Error, MessageBoxButton.OK);

    public bool Confirm(string message, string? title = null)
    {
        var result = MessageBox.Show(
            LocalizationService.Instance.TranslateMessage(message),
            LocalizationService.Instance.TranslateMessage(title ?? LocalizationService.Instance.GetString("DialogConfirmTitle")),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No,
            GetOptions());
        return result == MessageBoxResult.Yes;
    }

    public string? SaveExcel(string defaultName)
    {
        var dialog = new SaveFileDialog
        {
            Title = LocalizationService.Instance.GetString("DialogSaveExcelTitle"),
            Filter = LocalizationService.Instance.GetString("DialogSaveExcelFilter"),
            FileName = defaultName,
            AddExtension = true,
            DefaultExt = ".xlsx"
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? SavePdf(string defaultName)
    {
        var dialog = new SaveFileDialog
        {
            Title = "حفظ مطالبة مالية",
            Filter = "ملف PDF (*.pdf)|*.pdf",
            FileName = defaultName,
            AddExtension = true,
            DefaultExt = ".pdf"
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public void PrintCollectionReceipt(
        string companyName,
        string feeDescription,
        decimal amount,
        string currency,
        DateOnly paymentDate,
        string paymentMethod,
        string? receiptNumber)
    {
        var localization = LocalizationService.Instance;
        var printDialog = new PrintDialog();
        if (printDialog.ShowDialog() != true)
            return;

        var title = localization.GetString("ReceiptTitle");
        var document = new FlowDocument
        {
            PagePadding = new Thickness(48),
            FlowDirection = localization.GetFlowDirection(),
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 14
        };

        var heading = new Paragraph(new Run(title))
        {
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center
        };
        document.Blocks.Add(heading);
        AddReceiptLine(document, "ReceiptNumber", receiptNumber ?? localization.GetString("CommonNotAvailable"));
        AddReceiptLine(document, "ReceiptCompany", companyName);
        AddReceiptLine(document, "ReceiptService", feeDescription);
        AddReceiptLine(document, "ReceiptDate", paymentDate.ToString("D", localization.CurrentCulture));
        AddReceiptLine(document, "ReceiptPaymentMethod", paymentMethod);
        AddReceiptLine(document, "ReceiptAmount", string.Format(CultureInfo.CurrentCulture, "{0:N2} {1}", amount, currency));
        document.Blocks.Add(new Paragraph(new Run(localization.GetString("ReceiptManualRecordNotice")))
        {
            FontSize = 10,
            Margin = new Thickness(0, 24, 0, 0)
        });

        printDialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, title);
    }

    public void PrintCompanyAccountStatement(
        string companyName,
        IEnumerable<(DateOnly Date, string Type, string Description, string? Reference, string Currency, decimal Debit, decimal Credit, decimal Balance)> entries)
    {
        var localization = LocalizationService.Instance;
        var rows = entries.ToArray();
        if (rows.Length == 0)
        {
            Warning(localization.GetString("CommonNoData"));
            return;
        }

        var printDialog = new PrintDialog();
        if (printDialog.ShowDialog() != true)
            return;

        var document = new FlowDocument
        {
            PagePadding = new Thickness(32),
            ColumnGap = 0,
            FlowDirection = localization.GetFlowDirection(),
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 10
        };
        document.Blocks.Add(new Paragraph(new Run(localization.GetString("AccountStatementTitle")))
        {
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        });
        document.Blocks.Add(new Paragraph(new Run(companyName))
        {
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 16)
        });

        var table = new Table { CellSpacing = 0 };
        foreach (var width in new[] { 65d, 65d, 135d, 65d, 45d, 75d, 75d, 85d })
            table.Columns.Add(new TableColumn { Width = new GridLength(width) });

        var group = new TableRowGroup();
        var header = new TableRow { Background = System.Windows.Media.Brushes.LightGray };
        foreach (var heading in new[] { localization.GetString("AccountStatementDate"), localization.GetString("AccountStatementType"), localization.GetString("AccountStatementDescription"), localization.GetString("AccountStatementReference"), localization.GetString("AccountStatementCurrency"), localization.GetString("AccountStatementDebit"), localization.GetString("AccountStatementCredit"), localization.GetString("AccountStatementBalance") })
            header.Cells.Add(new TableCell(new Paragraph(new Run(heading)) { FontWeight = FontWeights.Bold, Margin = new Thickness(3) }));
        group.Rows.Add(header);

        foreach (var entry in rows)
        {
            var row = new TableRow();
            var values = new[]
            {
                entry.Date.ToString("dd/MM/yyyy", localization.CurrentCulture),
                entry.Type,
                entry.Description,
                entry.Reference ?? string.Empty,
                entry.Currency,
                entry.Debit == 0 ? "—" : entry.Debit.ToString("N2", localization.CurrentCulture),
                entry.Credit == 0 ? "—" : entry.Credit.ToString("N2", localization.CurrentCulture),
                entry.Balance.ToString("N2", localization.CurrentCulture)
            };
            foreach (var value in values)
                row.Cells.Add(new TableCell(new Paragraph(new Run(value)) { Margin = new Thickness(3) }));
            group.Rows.Add(row);
        }

        table.RowGroups.Add(group);
        document.Blocks.Add(table);
        foreach (var currencyGroup in rows.GroupBy(item => item.Currency))
        {
            var last = currencyGroup.OrderBy(item => item.Date).Last();
            var totalDebit = currencyGroup.Sum(item => item.Debit);
            var totalCredit = currencyGroup.Sum(item => item.Credit);
            document.Blocks.Add(new Paragraph(new Run(
                $"{localization.GetString("AccountStatementDebitTotal")}: {totalDebit:N2} {currencyGroup.Key}    {localization.GetString("AccountStatementCreditTotal")}: {totalCredit:N2} {currencyGroup.Key}    {localization.GetString("AccountStatementClosingBalance")}: {last.Balance:N2} {currencyGroup.Key}"))
            {
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0)
            });
        }

        printDialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, localization.GetString("AccountStatementTitle"));
    }

    private static void Show(string message, string title, MessageBoxImage image, MessageBoxButton buttons)
    {
        var localization = LocalizationService.Instance;
        MessageBox.Show(
            localization.TranslateMessage(message),
            localization.TranslateMessage(title),
            buttons,
            image,
            MessageBoxResult.OK,
            GetOptions());
    }

    private static MessageBoxOptions GetOptions()
    {
        return LocalizationService.Instance.GetFlowDirection() == FlowDirection.RightToLeft
            ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
            : MessageBoxOptions.None;
    }

    private static void AddReceiptLine(FlowDocument document, string key, string value)
    {
        var label = LocalizationService.Instance.GetString(key);
        document.Blocks.Add(new Paragraph(new Run($"{label}: {value}"))
        {
            Margin = new Thickness(0, 6, 0, 6)
        });
    }
}
