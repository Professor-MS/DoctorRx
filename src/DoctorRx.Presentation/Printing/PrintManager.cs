using System;
using System.Printing;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DoctorRx.Presentation.Printing;

public enum PrintResultStatus
{
    Success,
    Cancelled,
    Failed
}

public record PrintResult(
    PrintResultStatus Status,
    string? ErrorReferenceId = null,
    string? UserFriendlyMessage = null
)
{
    public static PrintResult Succeeded => new(PrintResultStatus.Success);
    public static PrintResult UserCancelled => new(PrintResultStatus.Cancelled);
    public static PrintResult PrinterUnavailable(string refId) => new(
        PrintResultStatus.Failed,
        refId,
        "Printer unavailable. Please check the printer connection and try again."
    );
}

public interface IPrintManager
{
    PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintPaperSize paperSize);
}

public class PrintManager : IPrintManager
{
    private readonly ILogger<PrintManager> _logger;

    public PrintManager(ILogger<PrintManager>? logger = null)
    {
        _logger = logger ?? NullLogger<PrintManager>.Instance;
    }

    public virtual PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintPaperSize paperSize)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));

        string refId = $"PRN-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

        try
        {
            var printDialog = new PrintDialog();

            // Configure PrintTicket
            var ticket = printDialog.PrintTicket ?? new PrintTicket();
            ticket.PageOrientation = PageOrientation.Portrait;
            ticket.PageMediaSize = paperSize.Kind == PaperKind.A5
                ? new PageMediaSize(PageMediaSizeName.ISOA5)
                : new PageMediaSize(PageMediaSizeName.ISOA4);
            printDialog.PrintTicket = ticket;

            if (printDialog.ShowDialog() != true)
            {
                return PrintResult.UserCancelled;
            }

            // Verify queue availability
            var queue = printDialog.PrintQueue;
            if (queue != null)
            {
                if (queue.IsOffline || queue.IsInError)
                {
                    _logger.LogWarning("Selected print queue '{QueueName}' is offline or in error state. ReferenceId: {RefId}", queue.FullName, refId);
                    return PrintResult.PrinterUnavailable(refId);
                }
            }

            // Print document paginator
            printDialog.PrintDocument(document.DocumentPaginator, documentDescription);
            _logger.LogInformation("Document '{DocDescription}' sent to printer successfully", documentDescription);
            return PrintResult.Succeeded;
        }
        catch (PrintQueueException pqEx)
        {
            _logger.LogError(pqEx, "PrintQueueException occurred during physical print. ReferenceId: {RefId}", refId);
            return PrintResult.PrinterUnavailable(refId);
        }
        catch (PrintSystemException psEx)
        {
            _logger.LogError(psEx, "PrintSystemException occurred during physical print. ReferenceId: {RefId}", refId);
            return PrintResult.PrinterUnavailable(refId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected exception occurred during physical print. ReferenceId: {RefId}", refId);
            return PrintResult.PrinterUnavailable(refId);
        }
    }
}
