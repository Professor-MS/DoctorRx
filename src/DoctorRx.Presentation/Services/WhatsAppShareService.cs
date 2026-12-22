using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using DoctorRx.Application.Common;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Domain.Enums;
using DoctorRx.Domain.Interfaces;
using DoctorRx.Presentation.Printing;
using DoctorRx.Presentation.Views;
using Microsoft.Extensions.Logging;

namespace DoctorRx.Presentation.Services;

public class WpfClipboardFileService : IClipboardFileService
{
    public bool TrySetFileDropList(string filePath)
    {
        try
        {
            var list = new StringCollection { filePath };
            Clipboard.SetFileDropList(list);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public class ShellUriLauncher : IUriLauncher
{
    public bool TryLaunch(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public class WhatsAppShareService : IWhatsAppShareService
{
    private readonly IAppPaths _appPaths;
    private readonly IAppPreferencesService _preferencesService;
    private readonly IPatientService _patientService;
    private readonly IBrandingImageService? _brandingImageService;
    private readonly IDialogService _dialogService;
    private readonly IClipboardFileService _clipboard;
    private readonly IUriLauncher _uriLauncher;
    private readonly IClock _clock;
    private readonly ILogger<WhatsAppShareService> _logger;
    private readonly IAuditService? _auditService;

    public WhatsAppShareService(
        IAppPaths appPaths,
        IAppPreferencesService preferencesService,
        IPatientService patientService,
        IDialogService dialogService,
        IClock clock,
        ILogger<WhatsAppShareService> logger,
        IBrandingImageService? brandingImageService = null,
        IClipboardFileService? clipboard = null,
        IUriLauncher? uriLauncher = null,
        IAuditService? auditService = null)
    {
        _appPaths = appPaths;
        _preferencesService = preferencesService;
        _patientService = patientService;
        _dialogService = dialogService;
        _clock = clock;
        _logger = logger;
        _brandingImageService = brandingImageService;
        _clipboard = clipboard ?? new WpfClipboardFileService();
        _uriLauncher = uriLauncher ?? new ShellUriLauncher();
        _auditService = auditService;
    }

    public bool CanShareStatus(PrescriptionStatus status) =>
        status == PrescriptionStatus.Finalized || status == PrescriptionStatus.Superseded;

    public string GetDisabledReason(PrescriptionStatus status) => status switch
    {
        PrescriptionStatus.Cancelled => "Cancelled prescriptions cannot be shared on WhatsApp.",
        PrescriptionStatus.Superseded => "Share superseded prescription PDF via WhatsApp (warning will be shown)",
        PrescriptionStatus.Finalized => "Share prescription PDF via WhatsApp",
        _ => "Finalize the prescription before sharing on WhatsApp."
    };

    public async Task<WhatsAppShareResult> SharePrescriptionAsync(
        PrescriptionDetailDto prescription,
        Window? owner = null,
        CancellationToken cancellationToken = default)
    {
        if (prescription == null)
        {
            return new WhatsAppShareResult(WhatsAppShareOutcome.Blocked, UserMessage: "No prescription selected.");
        }

        if (prescription.Status == PrescriptionStatus.Cancelled)
        {
            _dialogService.ShowWarning("Cannot Share Cancelled", GetDisabledReason(prescription.Status));
            return new WhatsAppShareResult(WhatsAppShareOutcome.Blocked, UserMessage: GetDisabledReason(prescription.Status));
        }

        if (prescription.Status == PrescriptionStatus.Superseded)
        {
            bool proceed = _dialogService.ShowConfirmation(
                "Superseded Prescription",
                "This prescription has been replaced by a newer version. Are you sure you want to share this older prescription?",
                confirmText: "Share Anyway",
                cancelText: "Cancel");

            if (!proceed)
            {
                return new WhatsAppShareResult(WhatsAppShareOutcome.Cancelled);
            }
        }

        var prefs = _preferencesService.GetPreferences();
        var prompt = new WhatsAppShareDialog(
            prescription.PatientSnapshot?.Phone,
            prefs.WhatsAppCountryCode,
            prefs.WhatsAppShowFirstUseExplanation,
            owner);

        if (prompt.ShowDialog() != true)
        {
            return new WhatsAppShareResult(WhatsAppShareOutcome.Cancelled);
        }

        if (prompt.DontShowExplanationAgain && prefs.WhatsAppShowFirstUseExplanation)
        {
            prefs.WhatsAppShowFirstUseExplanation = false;
            await _preferencesService.SavePreferencesAsync(prefs, cancellationToken);
        }

        var result = await ExecuteSharePipelineAsync(
            prescription,
            prompt.NormalizedPhone,
            prompt.ShouldSavePhoneToPatient,
            prompt.RawPhoneInput,
            cancellationToken);

        if (result.Outcome == WhatsAppShareOutcome.Started && result.PdfPath != null)
        {
            var cardDialog = new WhatsAppShareDialog(
                prompt.RawPhoneInput,
                prefs.WhatsAppCountryCode,
                showFirstUseExplanation: false,
                owner);

            string cardMsg = result.ClipboardSucceeded
                ? "PDF copied. In WhatsApp press Ctrl+V, then Send."
                : "Could not copy the PDF to the clipboard automatically. Click 'Show file in folder' to drag and drop it into WhatsApp.";

            cardDialog.ShowCompletionCard(result.PdfPath, cardMsg, isClipboardWarning: !result.ClipboardSucceeded);
            cardDialog.ShowDialog();
        }
        else if (result.Outcome == WhatsAppShareOutcome.Failed)
        {
            _dialogService.ShowError("WhatsApp Share Failed", result.UserMessage ?? "Unable to prepare prescription PDF for sharing.");
        }

        return result;
    }

    public async Task<WhatsAppShareResult> ExecuteSharePipelineAsync(
        PrescriptionDetailDto prescription,
        string normalizedPhone,
        bool savePhoneToPatient,
        string rawPhoneInput,
        CancellationToken cancellationToken = default)
    {
        if (!CanShareStatus(prescription.Status))
        {
            return new WhatsAppShareResult(WhatsAppShareOutcome.Blocked, UserMessage: GetDisabledReason(prescription.Status));
        }

        string refId = $"WA-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

        try
        {
            // 1. Save phone to patient record ONLY when explicitly requested
            if (savePhoneToPatient && prescription.PatientId > 0 && !string.IsNullOrWhiteSpace(rawPhoneInput))
            {
                var patient = await _patientService.GetPatientByIdAsync(prescription.PatientId, cancellationToken);
                if (patient != null)
                {
                    await _patientService.UpdatePatientAsync(new UpdatePatientDto
                    {
                        Id = patient.Id,
                        Name = patient.Name,
                        DateOfBirth = patient.DateOfBirth,
                        Age = patient.Age,
                        Gender = patient.Gender,
                        Phone = rawPhoneInput.Trim(),
                        Address = patient.Address,
                        MedicalHistoryNotes = patient.MedicalHistoryNotes,
                        KnownAllergies = patient.KnownAllergies
                    }, cancellationToken);
                }
            }

            // 2. Generate neutral PDF in %LOCALAPPDATA%\DoctorRx\Shared\{RxNumber}.pdf
            var prefs = _preferencesService.GetPreferences();
            Directory.CreateDirectory(_appPaths.SharedDirectory);
            string safeRxFileName = MakeSafeFileName(prescription.PrescriptionNumber) + ".pdf";
            string pdfPath = Path.Combine(_appPaths.SharedDirectory, safeRxFileName);

            var paperSize = prefs.PaperKind switch
            {
                PreferredPaperKind.A5 => PrintPaperSize.A5,
                PreferredPaperKind.Custom => PrintPaperSize.CustomMillimeters(prefs.CustomWidthMm, prefs.CustomHeightMm),
                _ => PrintPaperSize.A4
            };
            var margins = prefs.MarginPreset switch
            {
                PreferredMarginPreset.Narrow => new Thickness(22, 20, 22, 20),
                PreferredMarginPreset.Wide => new Thickness(54, 48, 54, 48),
                _ => PrintOptions.DefaultMargins
            };

            byte[]? logoBytes = null;
            byte[]? sigBytes = null;
            if (_brandingImageService != null && prescription.DoctorSnapshot != null)
            {
                if (prescription.DoctorSnapshot.LogoImageId.HasValue)
                    logoBytes = await _brandingImageService.GetImageBytesAsync(prescription.DoctorSnapshot.LogoImageId.Value, cancellationToken);
                if (prescription.DoctorSnapshot.SignatureImageId.HasValue)
                    sigBytes = await _brandingImageService.GetImageBytesAsync(prescription.DoctorSnapshot.SignatureImageId.Value, cancellationToken);
            }

            var doc = PrescriptionDocumentBuilder.Build(prescription, paperSize, margins, logoBytes, sigBytes);
            await ImagePdfWriter.ExportFixedDocumentToPdfAsync(
                doc,
                pdfPath,
                $"DoctorRx prescription {prescription.PrescriptionNumber}",
                cancellationToken: cancellationToken);

            // 3. Copy PDF file to clipboard
            bool clipboardOk = _clipboard.TrySetFileDropList(pdfPath);

            // 4. Format neutral message (clinic name, prescription number, date only) and launch WhatsApp
            string message = PhoneNormalizer.FormatMessage(
                prefs.WhatsAppMessageTemplate,
                prescription.DoctorSnapshot?.ClinicName ?? "Clinic",
                prescription.PrescriptionNumber,
                prescription.PrescriptionDate);

            string appUri = PhoneNormalizer.BuildWhatsAppAppUri(normalizedPhone, message);
            bool usedWebFallback = false;
            string launchedUri = appUri;

            if (!_uriLauncher.TryLaunch(appUri))
            {
                usedWebFallback = true;
                launchedUri = PhoneNormalizer.BuildWhatsAppWebUri(normalizedPhone, message);
                _uriLauncher.TryLaunch(launchedUri);
            }

            // 5. Record "WhatsAppShareStarted" audit event with PrescriptionId ONLY (zero phone numbers or patient details, never "sent")
            if (_auditService != null)
            {
                await _auditService.RecordAsync("WhatsAppShareStarted", "Prescription", prescription.Id.ToString());
            }

            return new WhatsAppShareResult(
                Outcome: WhatsAppShareOutcome.Started,
                PdfPath: pdfPath,
                LaunchedUri: launchedUri,
                UsedWebFallback: usedWebFallback,
                ClipboardSucceeded: clipboardOk);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "WhatsApp share failed for PrescriptionId {PrescriptionId}. ReferenceId: {RefId}", prescription.Id, refId);
            return new WhatsAppShareResult(
                Outcome: WhatsAppShareOutcome.Failed,
                UserMessage: $"Unable to prepare the prescription PDF for WhatsApp sharing.\n\nReference ID: {refId}");
        }
    }

    public Task CleanupOldSharedPdfsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!Directory.Exists(_appPaths.SharedDirectory))
            {
                return Task.CompletedTask;
            }

            var prefs = _preferencesService.GetPreferences();
            int retentionDays = Math.Max(1, prefs.SharedPdfRetentionDays);
            var cutoffUtc = _clock.UtcNow.AddDays(-retentionDays);

            foreach (var file in Directory.GetFiles(_appPaths.SharedDirectory, "*.pdf"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var lastWriteUtc = File.GetLastWriteTimeUtc(file);
                    if (lastWriteUtc < cutoffUtc)
                    {
                        File.Delete(file);
                    }
                }
                catch
                {
                    // Ignore individual locked file
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Shared PDF cleanup skipped.");
        }

        return Task.CompletedTask;
    }

    private static string MakeSafeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Prescription";
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '-');
        }
        return name.Trim();
    }
}
