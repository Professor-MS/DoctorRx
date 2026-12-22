using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Application.Services;
using DoctorRx.Domain.Entities;
using DoctorRx.Domain.Enums;
using DoctorRx.Domain.Interfaces;
using DoctorRx.Infrastructure.Data;
using DoctorRx.Infrastructure.Repositories;
using DoctorRx.Infrastructure.Services;
using DoctorRx.Presentation.Printing;
using DoctorRx.Presentation.Services;
using DoctorRx.Presentation.ViewModels;
using DoctorRx.Presentation.Views;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DoctorRx.Tests;

public class SettingsWizardDisasterRecoveryTests : IDisposable
{
    private readonly string _testDir;
    private readonly TestAppPaths _appPaths;
    private readonly IDbContextFactory<DoctorRxDbContext> _factory;
    private readonly IClock _clock = new SystemClock();
    private readonly IFileSystem _fs = new PhysicalFileSystem();

    public SettingsWizardDisasterRecoveryTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "DoctorRx_Gate2Tests_" + Guid.NewGuid().ToString("N"));
        _appPaths = new TestAppPaths(_testDir);

        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = _appPaths.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ConnectionString;

        var options = new DbContextOptionsBuilder<DoctorRxDbContext>()
            .UseSqlite(connStr)
            .AddInterceptors(new SqlitePragmaInterceptor())
            .Options;

        _factory = new TestDbContextFactory(options);
        var migrator = new DatabaseMigrator(_factory, _appPaths, NullLogger<DatabaseMigrator>.Instance);
        migrator.MigrateDatabaseAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_testDir))
        {
            try { Directory.Delete(_testDir, recursive: true); } catch { }
        }
    }

    private sealed class StubPrintManager : IPrintManager
    {
        public IReadOnlyList<string> Printers { get; set; } = new[] { "HP Clinic Laser", "PDF Printer" };
        public string? DefaultPrinter { get; set; } = "HP Clinic Laser";
        public IReadOnlyList<string> GetAvailablePrinters() => Printers;
        public string? GetDefaultPrinterName() => DefaultPrinter;
        public PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintPaperSize paperSize) => PrintResult.Succeeded;
        public PrintResult PrintDocument(FixedDocument document, string documentDescription, PrintOptions options) => PrintResult.Succeeded;
    }

    private sealed class StubDialogService : IDialogService
    {
        public bool NextConfirmationResult { get; set; } = true;
        public string? LastErrorMessage { get; private set; }
        public void ShowInformation(string title, string message) { }
        public void ShowWarning(string title, string message) { }
        public void ShowError(string title, string message) => LastErrorMessage = message;
        public bool ShowConfirmation(string title, string message) => NextConfirmationResult;
        public bool? ShowConfirmationWithCancel(string title, string message, string yesText = "Yes", string noText = "No", string cancelText = "Cancel") => NextConfirmationResult;
    }

    private static byte[] CreateValidPngBytes(int width, int height)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 110;
            pixels[i + 1] = 118;
            pixels[i + 2] = 15;
            pixels[i + 3] = 255;
        }
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task FirstRunWizard_FreshDbTriggersSetup_SkippingOptionalStepsWorks_AndCanIssuePrescription()
    {
        var uowFactory = new UnitOfWorkFactory(_factory);
        var doctorService = new DoctorService(uowFactory, _clock, NullLogger<DoctorService>.Instance);
        var brandingService = new BrandingImageService(_factory, _clock, NullLogger<BrandingImageService>.Instance);
        var prefsService = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        var backupService = new BackupService(_factory, _appPaths, _fs, _clock, NullLogger<BackupService>.Instance);
        var autoBackupService = new AutoBackupService(backupService, _appPaths, _fs, _clock, NullLogger<AutoBackupService>.Instance);
        var migrator = new DatabaseMigrator(_factory, _appPaths, NullLogger<DatabaseMigrator>.Instance);
        var restoreService = new RestoreService(_factory, _appPaths, _fs, backupService, migrator, _clock, NullLogger<RestoreService>.Instance);

        // Fresh DB has no active doctor -> wizard should run
        Assert.Null(await doctorService.GetActiveDoctorAsync());

        var wiz = new FirstRunWizardViewModel(
            doctorService, brandingService, prefsService, autoBackupService,
            backupService, restoreService, new StubPrintManager(), new StubDialogService(), _appPaths);

        Assert.True(wiz.IsStepWelcome);
        wiz.StartNewClinicCommand.Execute(null);
        Assert.True(wiz.IsStepDoctor);

        wiz.DoctorName = "Dr. Sara Malik";
        wiz.Qualification = "MBBS, FCPS";
        wiz.RegistrationNumber = "PMDC-55112";
        wiz.Specialization = "Pediatrics";
        wiz.ClinicName = "Child Care Clinic";
        wiz.NextFromDoctorCommand.Execute(null);
        Assert.True(wiz.IsStepBranding);

        // Skip optional branding and layout steps
        wiz.SkipBrandingCommand.Execute(null);
        Assert.True(wiz.IsStepLayout);
        wiz.SkipLayoutCommand.Execute(null);
        Assert.True(wiz.IsStepBackup);

        bool completed = await wiz.CompleteNewClinicAsync(skipBackup: true);
        Assert.True(completed);

        // Active doctor now exists (wizard won't appear on next launch) and can issue prescription immediately
        var active = await doctorService.GetActiveDoctorAsync();
        Assert.NotNull(active);
        Assert.Equal("Dr. Sara Malik", active!.Name);

        var patientService = new PatientService(uowFactory, _clock, NullLogger<PatientService>.Instance);
        var patRes = await patientService.CreatePatientAsync(new CreatePatientDto { Name = "Baby Ali", Gender = Gender.Male, Age = 3 });
        Assert.True(patRes.IsSuccess);

        var rxService = new PrescriptionService(uowFactory, _clock, NullLogger<PrescriptionService>.Instance);
        var rxRes = await rxService.FinalizePrescriptionAsync(new CreatePrescriptionDto
        {
            PatientId = patRes.Value!.Id,
            Items = new List<CreatePrescriptionMedicineDto>
            {
                new() { MedicineName = "Paracetamol Syrup", Form = "Syrup", Strength = "120mg/5ml", Dose = "5ml", Frequency = "TID" }
            }
        });
        Assert.True(rxRes.IsSuccess);
    }

    [Fact]
    public async Task BrandingImages_VersionedImmutable_DownscaledUnder500KB_AndOldPrescriptionKeepsOldVersion()
    {
        var uowFactory = new UnitOfWorkFactory(_factory);
        var doctorService = new DoctorService(uowFactory, _clock, NullLogger<DoctorService>.Instance);
        var brandingService = new BrandingImageService(_factory, _clock, NullLogger<BrandingImageService>.Instance);

        var docRes = await doctorService.CreateDoctorAsync(new CreateDoctorDto
        {
            Name = "Dr. Tariq",
            Qualification = "MBBS",
            RegistrationNumber = "REG-111",
            Specialization = "Medicine",
            ClinicName = "Tariq Clinic"
        });
        int docId = docRes.Value!.Id;

        // Invalid format rejected
        var invalidRes = await brandingService.SaveDoctorImageAsync(docId, BrandingImageKind.ClinicLogo, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, "logo.txt");
        Assert.False(invalidRes.IsSuccess);

        byte[]? v1LogoBytes = null;
        byte[]? v2LogoBytes = null;
        StaTestRunner.Run(() =>
        {
            v1LogoBytes = CreateValidPngBytes(1200, 800);
            v2LogoBytes = CreateValidPngBytes(900, 500);
        });

        var saveV1 = await brandingService.SaveDoctorImageAsync(docId, BrandingImageKind.ClinicLogo, v1LogoBytes!, "logo1.png");
        Assert.True(saveV1.IsSuccess);
        int v1Id = saveV1.Value;

        // Finalize prescription 1 referencing v1 logo
        var patientService = new PatientService(uowFactory, _clock, NullLogger<PatientService>.Instance);
        var pat = (await patientService.CreatePatientAsync(new CreatePatientDto { Name = "Test Pat", Gender = Gender.Female, Age = 30 })).Value!;
        var rxService = new PrescriptionService(uowFactory, _clock, NullLogger<PrescriptionService>.Instance);
        var rx1 = (await rxService.FinalizePrescriptionAsync(new CreatePrescriptionDto
        {
            PatientId = pat.Id,
            Items = new List<CreatePrescriptionMedicineDto> { new() { MedicineName = "Med A", Form = "Tab", Dose = "1", Frequency = "OD" } }
        })).Value!;
        Assert.Equal(v1Id, rx1.DoctorSnapshot.LogoImageId);

        // Upload v2 logo -> doctor points to v2, old prescription STILL points to v1
        var saveV2 = await brandingService.SaveDoctorImageAsync(docId, BrandingImageKind.ClinicLogo, v2LogoBytes!, "logo2.png");
        Assert.True(saveV2.IsSuccess);
        int v2Id = saveV2.Value;
        Assert.NotEqual(v1Id, v2Id);

        var updatedDoctor = await doctorService.GetActiveDoctorAsync();
        Assert.Equal(v2Id, updatedDoctor!.LogoImageId);

        var reloadedRx1 = await rxService.GetPrescriptionByIdAsync(rx1.Id);
        Assert.Equal(v1Id, reloadedRx1!.DoctorSnapshot.LogoImageId);

        var storedV1 = await brandingService.GetImageBytesAsync(v1Id);
        Assert.NotNull(storedV1);
        Assert.True(storedV1!.Length <= BrandingImageService.MaxStoredBytes);

        // Update doctor profile reuses existing row (no duplicate doctors)
        var updRes = await doctorService.UpdateDoctorAsync(new UpdateDoctorDto
        {
            Id = docId,
            Name = "Dr. Tariq Updated",
            Qualification = "MBBS, MD",
            RegistrationNumber = "REG-111",
            Specialization = "Medicine",
            ClinicName = "Tariq Medical Center"
        });
        Assert.True(updRes.IsSuccess);
        await using var ctx = await _factory.CreateDbContextAsync();
        Assert.Equal(1, await ctx.Doctors.CountAsync());
    }

    [Fact]
    public async Task PrintPreview_UsesSavedLayoutDefaults_AndShowsFallbackNoticeWhenSavedPrinterMissing()
    {
        var prefsService = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        await prefsService.SavePreferencesAsync(new AppPreferences
        {
            PaperKind = PreferredPaperKind.A5,
            MarginPreset = PreferredMarginPreset.Narrow,
            DefaultCopies = 2,
            DefaultPrinterName = "Disconnected USB Printer"
        });

        var printMgr = new StubPrintManager
        {
            Printers = new[] { "Microsoft Print to PDF" },
            DefaultPrinter = "Microsoft Print to PDF"
        };

        StaTestRunner.Run(() =>
        {
            var window = new PrintPreviewWindow(null, null, printMgr, prefsService, null);
            Assert.True(window.IsA5Selected);
            Assert.Equal(Visibility.Visible, window.PrinterFallbackBannerElement.Visibility);
            Assert.Contains("Disconnected USB Printer", window.PrinterFallbackTextElement.Text);
            window.Close();
        });
    }

    [Fact]
    public async Task BackupAndRestore_Completeness_WipesDataFolderAndRecoversDbImagesAndSettings()
    {
        var uowFactory = new UnitOfWorkFactory(_factory);
        var doctorService = new DoctorService(uowFactory, _clock, NullLogger<DoctorService>.Instance);
        var brandingService = new BrandingImageService(_factory, _clock, NullLogger<BrandingImageService>.Instance);
        var prefsService = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        var backupService = new BackupService(_factory, _appPaths, _fs, _clock, NullLogger<BackupService>.Instance);
        var migrator = new DatabaseMigrator(_factory, _appPaths, NullLogger<DatabaseMigrator>.Instance);
        var restoreService = new RestoreService(_factory, _appPaths, _fs, backupService, migrator, _clock, NullLogger<RestoreService>.Instance);

        var doc = (await doctorService.CreateDoctorAsync(new CreateDoctorDto
        {
            Name = "Dr. Recovery",
            Qualification = "MBBS",
            RegistrationNumber = "REC-99",
            Specialization = "GP",
            ClinicName = "Recovery Clinic"
        })).Value!;

        byte[]? logo = null;
        StaTestRunner.Run(() => logo = CreateValidPngBytes(200, 100));
        await brandingService.SaveDoctorImageAsync(doc.Id, BrandingImageKind.ClinicLogo, logo!, "logo.png");
        await prefsService.SavePreferencesAsync(new AppPreferences { PaperKind = PreferredPaperKind.A5, DefaultCopies = 3 });

        string externalBackupDir = Path.Combine(Path.GetTempPath(), "DoctorRx_ExternalBackup_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(externalBackupDir);
        try
        {
            var bkp = await backupService.CreateBackupAsync(externalBackupDir);
            Assert.True(bkp.Success);

            var summary = await backupService.InspectBackupSummaryAsync(bkp.BackupFilePath!);
            Assert.True(summary.IsValid);
            Assert.Equal("Dr. Recovery", summary.DoctorName);

            // Wipe live DB & settings, recreate fresh DB
            SqliteConnection.ClearAllPools();
            File.Delete(_appPaths.DatabasePath);
            File.Delete(Path.Combine(_appPaths.BaseDirectory, "print-settings.json"));
            await migrator.MigrateDatabaseAsync();
            Assert.Null(await doctorService.GetActiveDoctorAsync());

            // Restore from backup
            var restoreRes = await restoreService.RestoreFromBackupAsync(bkp.BackupFilePath!);
            Assert.True(restoreRes.Success);

            var restoredDoc = await doctorService.GetActiveDoctorAsync();
            Assert.NotNull(restoredDoc);
            Assert.Equal("Dr. Recovery", restoredDoc!.Name);
            Assert.NotNull(restoredDoc.LogoImageId);

            var restoredPrefs = prefsService.GetPreferences();
            Assert.Equal(PreferredPaperKind.A5, restoredPrefs.PaperKind);
            Assert.Equal(3, restoredPrefs.DefaultCopies);
        }
        finally
        {
            if (Directory.Exists(externalBackupDir)) Directory.Delete(externalBackupDir, recursive: true);
        }
    }

    [Fact]
    public async Task ProtectionStatus_DetectsSameDrive_MissingUsbDrive_AndCloudFolders()
    {
        var backupService = new BackupService(_factory, _appPaths, _fs, _clock, NullLogger<BackupService>.Instance);
        var autoBackupService = new AutoBackupService(backupService, _appPaths, _fs, _clock, NullLogger<AutoBackupService>.Instance);
        var prefsService = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        var protectionService = new ProtectionStatusService(_appPaths, backupService, autoBackupService, prefsService, _clock, NullLogger<ProtectionStatusService>.Instance);

        Assert.True(protectionService.IsPathInCloudSyncFolder(@"C:\Users\Doc\OneDrive\DoctorRx"));
        Assert.True(protectionService.IsPathInCloudSyncFolder(@"D:\Dropbox\Clinic"));
        Assert.False(protectionService.IsPathInCloudSyncFolder(@"C:\LocalData\DoctorRx"));

        // Same drive -> Not Protected
        var sameDriveReport = await protectionService.EvaluateAsync();
        Assert.False(sameDriveReport.IsProtected);
        Assert.True(sameDriveReport.IsBackupTargetOnSameDrive);

        // Unplugged USB drive letter (Z:\nonexistent) -> handled gracefully without crash
        await autoBackupService.SaveSettingsAsync(new BackupSettings { CustomPrimaryDirectory = @"Q:\DoctorRxUnpluggedBackup" });
        var unpluggedReport = await protectionService.EvaluateAsync();
        Assert.False(unpluggedReport.IsProtected);
        Assert.True(unpluggedReport.IsBackupTargetUnavailable);
    }

    [Fact]
    public async Task RestoreVersionSafety_MigratesOlderBackup_AndRefusesNewerSchema()
    {
        var backupService = new BackupService(_factory, _appPaths, _fs, _clock, NullLogger<BackupService>.Instance);
        var migrator = new DatabaseMigrator(_factory, _appPaths, NullLogger<DatabaseMigrator>.Instance);
        var restoreService = new RestoreService(_factory, _appPaths, _fs, backupService, migrator, _clock, NullLogger<RestoreService>.Instance);

        // 1. Refuse newer schema
        string tempDir = Path.Combine(Path.GetTempPath(), "DoctorRx_VerTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var bkp = await backupService.CreateBackupAsync(tempDir);
            Assert.True(bkp.Success);

            string futureBackup = Path.Combine(tempDir, "future.drxbackup");
            File.Copy(bkp.BackupFilePath!, futureBackup);
            using (var zip = ZipFile.Open(futureBackup, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("manifest.json")!;
                BackupManifest? manifest;
                using (var s = entry.Open())
                    manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(s);
                entry.Delete();
                var newEntry = zip.CreateEntry("manifest.json");
                using var ns = newEntry.Open();
                await JsonSerializer.SerializeAsync(ns, manifest! with { LatestMigrationId = "20990101000000_FutureSchema" });
            }

            var futureReport = await restoreService.ValidateBackupForRestoreAsync(futureBackup);
            Assert.False(futureReport.CanRestore);
            Assert.True(futureReport.IsNewerVersion);
            Assert.Contains("newer version", futureReport.Reason, StringComparison.OrdinalIgnoreCase);

            // 2. Older schema backup restores and migrates forward
            string oldDbPath = Path.Combine(tempDir, "old.db");
            var oldPaths = new TestAppPaths(Path.Combine(tempDir, "oldApp"));
            var oldOptions = new DbContextOptionsBuilder<DoctorRxDbContext>()
                .UseSqlite($"Data Source={oldPaths.DatabasePath};Pooling=False")
                .Options;
            var oldFactory = new TestDbContextFactory(oldOptions);
            await using (var oldCtx = oldFactory.CreateDbContext())
            {
                await oldCtx.Database.GetService<IMigrator>().MigrateAsync("20261014110000_SafetyCleanupMrcpInstruction");
            }
            var oldBackupSvc = new BackupService(oldFactory, oldPaths, _fs, _clock, NullLogger<BackupService>.Instance);
            var oldBkp = await oldBackupSvc.CreateBackupAsync(tempDir);
            Assert.True(oldBkp.Success);

            var oldValidation = await restoreService.ValidateBackupForRestoreAsync(oldBkp.BackupFilePath!);
            Assert.True(oldValidation.CanRestore);
            Assert.True(oldValidation.RequiresMigration);

            var restoreOld = await restoreService.RestoreFromBackupAsync(oldBkp.BackupFilePath!);
            Assert.True(restoreOld.Success);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
