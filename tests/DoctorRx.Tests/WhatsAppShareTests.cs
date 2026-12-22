using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DoctorRx.Application.Common;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Application.Services;
using DoctorRx.Domain.Enums;
using DoctorRx.Domain.Interfaces;
using DoctorRx.Domain.ValueObjects;
using DoctorRx.Infrastructure.Services;
using DoctorRx.Presentation.Services;
using DoctorRx.Presentation.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DoctorRx.Tests;

public class WhatsAppShareTests : IDisposable
{
    private readonly string _testDir;
    private readonly TestAppPaths _appPaths;
    private readonly IClock _clock = new SystemClock();
    private readonly IFileSystem _fs = new PhysicalFileSystem();

    public WhatsAppShareTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "DoctorRx_WhatsAppTests_" + Guid.NewGuid().ToString("N"));
        _appPaths = new TestAppPaths(_testDir);
        Directory.CreateDirectory(_appPaths.SharedDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            try { Directory.Delete(_testDir, recursive: true); } catch { }
        }
    }

    private sealed class FakeClipboardService : IClipboardFileService
    {
        public bool ShouldSucceed { get; set; } = true;
        public string? LastCopiedPath { get; private set; }
        public bool TrySetFileDropList(string filePath)
        {
            LastCopiedPath = filePath;
            return ShouldSucceed;
        }
    }

    private sealed class FakeUriLauncher : IUriLauncher
    {
        public bool FailAppProtocol { get; set; }
        public List<string> LaunchedUris { get; } = new();
        public bool TryLaunch(string uri)
        {
            LaunchedUris.Add(uri);
            if (FailAppProtocol && uri.StartsWith("whatsapp://", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }

    private sealed class StubDialogService : IDialogService
    {
        public void ShowInformation(string title, string message) { }
        public void ShowWarning(string title, string message) { }
        public void ShowError(string title, string message) { }
        public bool ShowConfirmation(string title, string message) => true;
        public bool? ShowConfirmationWithCancel(string title, string message, string yesText = "Yes", string noText = "No", string cancelText = "Cancel") => true;
    }

    private sealed class StubPatientService : IPatientService
    {
        public Task<PagedResult<PatientDto>> GetPatientsPagedAsync(int pageNumber, int pageSize = 50, bool showArchived = false, System.Threading.CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<PatientDto>> GetFilteredPatientsPagedAsync(PatientFilterCriteria criteria, System.Threading.CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<PatientDto>> SearchPatientsAsync(string query, int maxResults = 50, bool showArchived = false, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PatientDto>>(Array.Empty<PatientDto>());
        public Task<IReadOnlyList<PatientDto>> GetRecentPatientsAsync(int count = 10, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PatientDto>>(Array.Empty<PatientDto>());
        public Task<PatientDto?> GetPatientByIdAsync(int id, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<PatientDto?>(null);
        public Task<Result<PatientDto>> CreatePatientAsync(CreatePatientDto dto, bool allowDuplicate = false, System.Threading.CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result<PatientDto>> UpdatePatientAsync(UpdatePatientDto dto, System.Threading.CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> ArchivePatientAsync(int id, System.Threading.CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> RestorePatientAsync(int id, System.Threading.CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> DeletePatientAsync(int id, System.Threading.CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private static PrescriptionDetailDto CreateSampleRx(PrescriptionStatus status = PrescriptionStatus.Finalized)
    {
        return new PrescriptionDetailDto(
            Id: 42,
            PrescriptionNumber: "RX-20261222-0042",
            PatientId: 10,
            PatientSnapshot: new PatientSnapshot("Zainab Tariq", Gender.Female, "29 yrs", "03001234567", null),
            DoctorId: 1,
            DoctorSnapshot: new DoctorSnapshot("Dr. Ali", "MBBS", "REG-1", "GP", "03211112222", "Apex Clinic", "Lahore", null, null, null),
            PrescriptionDate: new DateOnly(2026, 12, 22),
            ChiefComplaints: "Fever",
            BloodPressure: null,
            PulseRate: null,
            Temperature: null,
            WeightKg: null,
            ClinicalNotes: null,
            GeneralAdvice: "Rest",
            FollowUpDate: null,
            FollowUpText: null,
            Status: status,
            FinalizedAtUtc: DateTime.UtcNow,
            CancelledAtUtc: null,
            CancellationReason: null,
            ParentPrescriptionId: null,
            AmendmentNumber: 0,
            Version: 1,
            Items: new List<PrescriptionMedicineDto>
            {
                new(1, 1, "Panadol", "Paracetamol", "Tab", "500mg", "1 tab", "BID", "8h", MealRelation.AfterMeal, null, null, "Oral", "3 days", null, 1)
            });
    }

    [Theory]
    [InlineData("03001234567", "92", true, "923001234567")]
    [InlineData("+92 300-1234567", "92", true, "923001234567")]
    [InlineData("0092 (300) 123 4567", "92", true, "923001234567")]
    [InlineData("07700 900123", "44", true, "447700900123")]
    [InlineData("", "92", false, "")]
    [InlineData("12345", "92", false, "")]
    [InlineData("0300-abc-1234", "92", false, "")]
    [InlineData("0000000000", "92", false, "")]
    public void PhoneNormalizer_NormalizesValidNumbers_AndRejectsInvalid(string input, string countryCode, bool expectedValid, string expectedOutput)
    {
        bool ok = PhoneNormalizer.TryNormalize(input, countryCode, out string normalized);
        Assert.Equal(expectedValid, ok);
        Assert.Equal(expectedOutput, normalized);
    }

    [Fact]
    public void UrlBuilder_FormatsNeutralMessageWithoutPatientOrClinicalData()
    {
        var prefs = new AppPreferences();
        string msg = PhoneNormalizer.FormatMessage(prefs.WhatsAppMessageTemplate, "Apex Clinic", "RX-20261222-0042", new DateOnly(2026, 12, 22));
        Assert.Contains("Apex Clinic", msg);
        Assert.Contains("RX-20261222-0042", msg);
        Assert.DoesNotContain("Zainab", msg);
        Assert.DoesNotContain("Panadol", msg);

        string appUri = PhoneNormalizer.BuildWhatsAppAppUri("923001234567", msg);
        string webUri = PhoneNormalizer.BuildWhatsAppWebUri("923001234567", msg);
        Assert.StartsWith("whatsapp://send?phone=923001234567&text=", appUri);
        Assert.StartsWith("https://wa.me/923001234567?text=", webUri);
    }

    [Fact]
    public void ButtonStates_EnabledForFinalizedAndSuperseded_BlockedForDraftAndCancelled()
    {
        var prefsService = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        var shareService = new WhatsAppShareService(_appPaths, prefsService, new StubPatientService(), new StubDialogService(), _clock, NullLogger<WhatsAppShareService>.Instance);

        Assert.True(shareService.CanShareStatus(PrescriptionStatus.Finalized));
        Assert.True(shareService.CanShareStatus(PrescriptionStatus.Superseded));
        Assert.False(shareService.CanShareStatus((PrescriptionStatus)0));
        Assert.False(shareService.CanShareStatus(PrescriptionStatus.Cancelled));
        Assert.Contains("Finalize", shareService.GetDisabledReason((PrescriptionStatus)0));
        Assert.Contains("Cancelled", shareService.GetDisabledReason(PrescriptionStatus.Cancelled));
    }

    [Fact]
    public async Task ExecuteSharePipeline_FallsBackToWaMe_HandlesClipboardFailure_AndLogsNoPii()
    {
        var prefsService = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        var clipboard = new FakeClipboardService { ShouldSucceed = false };
        var launcher = new FakeUriLauncher { FailAppProtocol = true };
        var logger = new CapturingLogger<WhatsAppShareService>();
        var audit = new StubAuditService();

        var shareService = new WhatsAppShareService(
            _appPaths, prefsService, new StubPatientService(), new StubDialogService(), _clock, logger, null, clipboard, launcher, audit);

        var rx = CreateSampleRx(PrescriptionStatus.Finalized);
        WhatsAppShareResult? result = null;

        await StaTestRunner.RunAsync(async () =>
        {
            result = await shareService.ExecuteSharePipelineAsync(rx, "923001234567", savePhoneToPatient: false, "03001234567");
        });

        Assert.NotNull(result);
        Assert.Equal(WhatsAppShareOutcome.Started, result!.Outcome);
        Assert.True(result.UsedWebFallback);
        Assert.False(result.ClipboardSucceeded);
        Assert.NotNull(result.PdfPath);
        Assert.True(File.Exists(result.PdfPath));
        Assert.Equal("RX-20261222-0042.pdf", Path.GetFileName(result.PdfPath));
        Assert.Equal(2, launcher.LaunchedUris.Count);
        Assert.StartsWith("whatsapp://", launcher.LaunchedUris[0]);
        Assert.StartsWith("https://wa.me/", launcher.LaunchedUris[1]);

        // Audit event contains "WhatsAppShareStarted" with PrescriptionId only (zero phone/patient PII, never "sent")
        Assert.Single(audit.Events);
        var ev = audit.Events[0];
        Assert.Equal("WhatsAppShareStarted", ev.EventType);
        Assert.Equal("Prescription", ev.EntityType);
        Assert.Equal("42", ev.EntityId);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("923001234567") || m.Contains("Zainab", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class StubAuditService : IAuditService
    {
        public List<(string EventType, string EntityType, string? EntityId)> Events { get; } = new();
        public Task RecordAsync(string eventType, string entityType, string? entityId = null, string outcome = "Success", string? actor = null, System.Threading.CancellationToken cancellationToken = default)
        {
            Events.Add((eventType, entityType, entityId));
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<AuditEventDto>> QueryAsync(AuditQueryCriteria criteria, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AuditEventDto>>(Array.Empty<AuditEventDto>());
        public Task<IReadOnlyList<string>> GetEventTypesAsync(System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }

    [Fact]
    public async Task CleanupOldSharedPdfs_DeletesOlderThanRetentionDays_AndKeepsRecent()
    {
        var prefsService = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        await prefsService.SavePreferencesAsync(new AppPreferences { SharedPdfRetentionDays = 7 });

        string oldFile = Path.Combine(_appPaths.SharedDirectory, "RX-OLD.pdf");
        string recentFile = Path.Combine(_appPaths.SharedDirectory, "RX-NEW.pdf");
        await File.WriteAllTextAsync(oldFile, "old");
        await File.WriteAllTextAsync(recentFile, "new");
        File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddDays(-10));
        File.SetLastWriteTimeUtc(recentFile, DateTime.UtcNow.AddDays(-1));

        var shareService = new WhatsAppShareService(_appPaths, prefsService, new StubPatientService(), new StubDialogService(), _clock, NullLogger<WhatsAppShareService>.Instance);
        await shareService.CleanupOldSharedPdfsAsync();

        Assert.False(File.Exists(oldFile));
        Assert.True(File.Exists(recentFile));
    }
}
