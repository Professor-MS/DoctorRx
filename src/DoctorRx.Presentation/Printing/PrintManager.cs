using System;
using System.Collections.Generic;
using System.Linq;
using System.Printing;
using System.Runtime.InteropServices;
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
    IReadOnlyList<string> GetAvailablePrinters();
    string? GetDefaultPrinterName();
    PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintPaperSize paperSize);
    PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintOptions options);
}

public class PrintManager : IPrintManager
{
    private readonly ILogger<PrintManager> _logger;

    public PrintManager(ILogger<PrintManager>? logger = null)
    {
        _logger = logger ?? NullLogger<PrintManager>.Instance;
    }

    public virtual IReadOnlyList<string> GetAvailablePrinters()
    {
        try
        {
            using var server = new LocalPrintServer();
            var queues = server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections });
            return queues.Select(q => q.FullName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to enumerate local print queues.");
            return Array.Empty<string>();
        }
    }

    public virtual string? GetDefaultPrinterName()
    {
        try
        {
            using var server = new LocalPrintServer();
            return server.DefaultPrintQueue?.FullName;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to query default print queue.");
            return null;
        }
    }

    public virtual PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintPaperSize paperSize)
        => PrintDocument(document, documentDescription, new PrintOptions(paperSize));

    public virtual PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintOptions options)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));
        if (options == null) throw new ArgumentNullException(nameof(options));

        string refId = $"PRN-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

        try
        {
            if (!string.IsNullOrWhiteSpace(options.PrinterName))
            {
                using var server = new LocalPrintServer();
                var queue = server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
                    .FirstOrDefault(q => string.Equals(q.FullName, options.PrinterName, StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(q.Name, options.PrinterName, StringComparison.OrdinalIgnoreCase));

                if (queue == null)
                {
                    _logger.LogWarning("Selected printer queue '{PrinterName}' was not found. ReferenceId: {RefId}", options.PrinterName, refId);
                    return PrintResult.PrinterUnavailable(refId);
                }

                queue.Refresh();
                if (IsQueueUnavailable(queue))
                {
                    _logger.LogWarning("Selected print queue '{QueueName}' is offline or unavailable. ReferenceId: {RefId}", queue.FullName, refId);
                    return PrintResult.PrinterUnavailable(refId);
                }

                var ticket = ConfigureTicket(queue.DefaultPrintTicket ?? new PrintTicket(), options);
                var writer = PrintQueue.CreateXpsDocumentWriter(queue);
                writer.Write(document.DocumentPaginator, ticket);

                _logger.LogInformation("Document '{DocDescription}' sent to printer '{PrinterName}' ({Copies} copy/copies).", documentDescription, queue.FullName, options.Copies);
                return PrintResult.Succeeded;
            }

            // Interactive fallback via PrintDialog when no explicit printer is selected
            var printDialog = new PrintDialog();
            printDialog.PrintTicket = ConfigureTicket(printDialog.PrintTicket ?? new PrintTicket(), options);

            if (printDialog.ShowDialog() != true)
            {
                return PrintResult.UserCancelled;
            }

            var dialogQueue = printDialog.PrintQueue;
            if (dialogQueue == null)
            {
                _logger.LogWarning("No printer queue selected in print dialog. ReferenceId: {RefId}", refId);
                return PrintResult.PrinterUnavailable(refId);
            }

            dialogQueue.Refresh();
            if (IsQueueUnavailable(dialogQueue))
            {
                _logger.LogWarning("Selected print queue '{QueueName}' is offline or in error state. ReferenceId: {RefId}", dialogQueue.FullName, refId);
                return PrintResult.PrinterUnavailable(refId);
            }

            printDialog.PrintDocument(document.DocumentPaginator, documentDescription);
            _logger.LogInformation("Document '{DocDescription}' sent to printer successfully.", documentDescription);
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
        catch (COMException comEx)
        {
            _logger.LogError(comEx, "COMException occurred during physical print. ReferenceId: {RefId}", refId);
            return PrintResult.PrinterUnavailable(refId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected exception occurred during physical print. ReferenceId: {RefId}", refId);
            return PrintResult.PrinterUnavailable(refId);
        }
    }

    private static bool IsQueueUnavailable(PrintQueue queue) =>
        queue.IsOffline || queue.IsInError || queue.IsNotAvailable || queue.IsPaperJammed || queue.IsOutOfPaper;

    private static PrintTicket ConfigureTicket(PrintTicket ticket, PrintOptions options)
    {
        ticket.PageOrientation = PageOrientation.Portrait;
        ticket.CopyCount = Math.Clamp(options.Copies, 1, 99);
        ticket.PageMediaSize = options.PaperSize.Kind switch
        {
            PaperKind.A5 => new PageMediaSize(PageMediaSizeName.ISOA5),
            PaperKind.Custom => new PageMediaSize(options.PaperSize.WidthWpf, options.PaperSize.HeightWpf),
            _ => new PageMediaSize(PageMediaSizeName.ISOA4)
        };
        return ticket;
    }
}
