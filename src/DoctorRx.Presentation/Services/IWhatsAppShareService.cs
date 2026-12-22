using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using DoctorRx.Application.DTOs;
using DoctorRx.Domain.Enums;

namespace DoctorRx.Presentation.Services;

public enum WhatsAppShareOutcome
{
    Started,
    Cancelled,
    Blocked,
    Failed
}

public record WhatsAppShareResult(
    WhatsAppShareOutcome Outcome,
    string? PdfPath = null,
    string? LaunchedUri = null,
    bool UsedWebFallback = false,
    bool ClipboardSucceeded = true,
    string? UserMessage = null
);

public interface IClipboardFileService
{
    bool TrySetFileDropList(string filePath);
}

public interface IUriLauncher
{
    bool TryLaunch(string uri);
}

public interface IWhatsAppShareService
{
    bool CanShareStatus(PrescriptionStatus status);
    string GetDisabledReason(PrescriptionStatus status);
    Task<WhatsAppShareResult> SharePrescriptionAsync(PrescriptionDetailDto prescription, Window? owner = null, CancellationToken cancellationToken = default);
    Task<WhatsAppShareResult> ExecuteSharePipelineAsync(
        PrescriptionDetailDto prescription,
        string normalizedPhone,
        bool savePhoneToPatient,
        string rawPhoneInput,
        CancellationToken cancellationToken = default);
    Task CleanupOldSharedPdfsAsync(CancellationToken cancellationToken = default);
}
