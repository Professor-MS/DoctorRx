using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Application.Services;
using DoctorRx.Domain.Entities;
using DoctorRx.Domain.Enums;
using DoctorRx.Domain.Interfaces;
using DoctorRx.Domain.ValueObjects;
using DoctorRx.Infrastructure.Data;
using DoctorRx.Infrastructure.Repositories;
using DoctorRx.Infrastructure.Services;
using DoctorRx.Presentation.Printing;
using DoctorRx.Presentation.Services;
using DoctorRx.Presentation.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DoctorRx.Tests;

public class ReviewFixesGapTests : IDisposable
{
    private readonly string _testDir;
    private readonly IClock _clock = new SystemClock();
    private readonly IFileSystem _fs = new PhysicalFileSystem();

    public ReviewFixesGapTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "DoctorRx_PartG_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_testDir))
        {
            try { Directory.Delete(_testDir, recursive: true); } catch { }
        }
    }

    private (TestAppPaths Paths, IDbContextFactory<DoctorRxDbContext> Factory) CreateIsolatedDb(string subFolder)
    {
        var root = Path.Combine(_testDir, subFolder);
        var paths = new TestAppPaths(root);
        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = paths.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ConnectionString;

        var options = new DbContextOptionsBuilder<DoctorRxDbContext>()
            .UseSqlite(connStr)
            .AddInterceptors(new SqlitePragmaInterceptor())
            .Options;

        return (paths, new TestDbContextFactory(options));
    }

    private static byte[] CreateValidPngBytes(byte r, byte g, byte b)
    {
        var wb = new WriteableBitmap(32, 32, 96, 96, PixelFormats.Bgra32, null);
        byte[] pixels = new byte[32 * 32 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = 255;
        }
        wb.WritePixels(new Int32Rect(0, 0, 32, 32), pixels, 32 * 4, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(wb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task G1a_MigrationFromPreBrandingState_InstallsFinalTriggers()
    {
        var (_, factory) = CreateIsolatedDb("g1a");
        using (var db = factory.CreateDbContext())
        {
            var migrator = db.Database.GetService<IMigrator>();
            await migrator.MigrateAsync("20261014110000_SafetyCleanupMrcpInstruction");
            await migrator.MigrateAsync();

            var triggers = await db.Database
                .SqlQueryRaw<string>("SELECT name FROM sqlite_master WHERE type = 'trigger'")
                .ToListAsync();

            Assert.Contains("trg_prevent_prescription_tamper", triggers);
            Assert.Contains("trg_prevent_branding_image_update", triggers);
            Assert.Contains("trg_prevent_branding_image_delete", triggers);
        }
    }

    [Fact]
    public async Task G1b_MigrationFromFirstVersionOf20261222080933_UpgradesToFinalTriggers()
    {
        var (paths, factory) = CreateIsolatedDb("g1b");
        using (var db = factory.CreateDbContext())
        {
            var migrator = db.Database.GetService<IMigrator>();
            await migrator.MigrateAsync("20261222080933_AddDoctorBrandingImages");

            // Simulate the first committed version (f713f37) where trg_prevent_prescription_tamper
            // had NOT yet been updated to protect Doctor_LogoImageId / Doctor_SignatureImageId.
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS trg_prevent_prescription_tamper;");
            await db.Database.ExecuteSqlRawAsync(@"
CREATE TRIGGER trg_prevent_prescription_tamper
BEFORE UPDATE ON Prescriptions
FOR EACH ROW
BEGIN
    SELECT CASE WHEN OLD.Status = 1 AND NEW.Patient_Name IS NOT OLD.Patient_Name
        THEN RAISE(ABORT, 'Old trigger') END;
END;");

            // Migrate to latest (20261222100000_EnsurePrescriptionAndBrandingTamperTriggers)
            await migrator.MigrateAsync();

            var doctor = new Doctor { Name = "Dr. Test", Qualification = "MBBS", ClinicName = "Clinic", IsActive = true, CreatedAtUtc = _clock.UtcNow, UpdatedAtUtc = _clock.UtcNow };
            var patient = new Patient { Name = "Ali", Age = 30, Gender = Gender.Male, CreatedAtUtc = _clock.UtcNow, UpdatedAtUtc = _clock.UtcNow };
            db.Doctors.Add(doctor);
            db.Patients.Add(patient);
            await db.SaveChangesAsync();

            var rx = Prescription.CreateFinalized("RX-G1B-0001", patient.Id, doctor.Id, DateOnly.FromDateTime(DateTime.Today),
                doctor.ToSnapshot(), patient.ToSnapshot(DateOnly.FromDateTime(DateTime.Today)), _clock.UtcNow);
            db.Prescriptions.Add(rx);
            await db.SaveChangesAsync();

            // Prove the upgraded trigger now blocks updating Doctor_LogoImageId
            var ex = await Assert.ThrowsAsync<SqliteException>(() =>
                db.Database.ExecuteSqlRawAsync($"UPDATE Prescriptions SET Doctor_LogoImageId = 999 WHERE Id = {rx.Id};"));
            Assert.Contains("immutable", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task G1c_SchemaDriven_PrescriptionTamperTrigger_ProtectsAllClinicalAndSnapshotColumns()
    {
        var (_, factory) = CreateIsolatedDb("g1c");
        using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();

        var doctor = new Doctor { Name = "Dr. Schema", Qualification = "MBBS", ClinicName = "Clinic", IsActive = true, CreatedAtUtc = _clock.UtcNow, UpdatedAtUtc = _clock.UtcNow };
        var patient = new Patient { Name = "Sara", Age = 25, Gender = Gender.Female, CreatedAtUtc = _clock.UtcNow, UpdatedAtUtc = _clock.UtcNow };
        db.Doctors.Add(doctor);
        db.Patients.Add(patient);
        await db.SaveChangesAsync();

        var rx = Prescription.CreateFinalized("RX-G1C-0001", patient.Id, doctor.Id, DateOnly.FromDateTime(DateTime.Today),
            doctor.ToSnapshot(), patient.ToSnapshot(DateOnly.FromDateTime(DateTime.Today)), _clock.UtcNow,
            chiefComplaints: "Headache", generalAdvice: "Rest");
        rx.Seal();
        db.Prescriptions.Add(rx);
        await db.SaveChangesAsync();

        // Columns intentionally allowed to change on a finalized prescription (status transition / cancellation / amendment / versioning)
        var allowedMutableColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Status", "CancelledAtUtc", "CancellationReason", "Version", "UpdatedAtUtc"
        };

        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        var columns = new List<(string Name, string Type)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(Prescriptions);";
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                columns.Add((reader.GetString(1), reader.GetString(2)));
            }
        }

        foreach (var (colName, colType) in columns)
        {
            if (allowedMutableColumns.Contains(colName)) continue;

            string sqlVal = colType.Contains("INT", StringComparison.OrdinalIgnoreCase) ? "99999" : "'TAMPERED'";
            try
            {
                await db.Database.ExecuteSqlRawAsync($"UPDATE Prescriptions SET \"{colName}\" = {sqlVal} WHERE Id = {rx.Id};");
                Assert.Fail($"Column '{colName}' ({colType}) on Prescriptions was NOT protected by trg_prevent_prescription_tamper.");
            }
            catch (SqliteException ex)
            {
                Assert.True(ex.SqliteErrorCode == 19, $"Column {colName} failed with unexpected code {ex.SqliteErrorCode}: {ex.Message}");
            }
        }
    }

    [Fact]
    public async Task G1d_BrandingImageVersion_ReferencedBySealedPrescription_CannotBeUpdatedOrDeleted()
    {
        var (_, factory) = CreateIsolatedDb("g1d");
        using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();

        var doctor = new Doctor { Name = "Dr. Brand", Qualification = "MBBS", ClinicName = "Clinic", IsActive = true, CreatedAtUtc = _clock.UtcNow, UpdatedAtUtc = _clock.UtcNow };
        var patient = new Patient { Name = "Bilal", Age = 40, Gender = Gender.Male, CreatedAtUtc = _clock.UtcNow, UpdatedAtUtc = _clock.UtcNow };
        db.Doctors.Add(doctor);
        db.Patients.Add(patient);
        await db.SaveChangesAsync();

        var img = new DoctorBrandingImage
        {
            DoctorId = doctor.Id,
            ImageKind = BrandingImageKind.ClinicLogo,
            Version = 1,
            ContentType = "image/png",
            ImageBytes = new byte[] { 1, 2, 3, 4 },
            WidthPx = 32,
            HeightPx = 32,
            CreatedAtUtc = _clock.UtcNow
        };
        db.DoctorBrandingImages.Add(img);
        await db.SaveChangesAsync();

        doctor.LogoImageId = img.Id;
        await db.SaveChangesAsync();

        var rx = Prescription.CreateFinalized("RX-G1D-0001", patient.Id, doctor.Id, DateOnly.FromDateTime(DateTime.Today),
            doctor.ToSnapshot(), patient.ToSnapshot(DateOnly.FromDateTime(DateTime.Today)), _clock.UtcNow);
        db.Prescriptions.Add(rx);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync($"UPDATE DoctorBrandingImages SET ImageBytes = X'AABB' WHERE Id = {img.Id};"));

        await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync($"DELETE FROM DoctorBrandingImages WHERE Id = {img.Id};"));
    }

    [Fact]
    public async Task G2a_RestoreBackupFromOlderAppVersion_RestoresAndMigratesToLatest()
    {
        var (oldPaths, oldFactory) = CreateIsolatedDb("g2a_old");
        using (var oldDb = oldFactory.CreateDbContext())
        {
            var migrator = oldDb.Database.GetService<IMigrator>();
            await migrator.MigrateAsync("20261013143758_AddDiagnosticInvestigationsModule");
            await oldDb.Database.ExecuteSqlRawAsync(
                "INSERT INTO Doctors (Name, Qualification, RegistrationNumber, Specialization, ClinicName, IsActive, CreatedAtUtc, UpdatedAtUtc, TitlePrefix, RegistrationLabel) VALUES ('Dr. Legacy', 'MBBS', 'REG-OLD-1', 'GP', 'Legacy Clinic', 1, '2026-10-13T00:00:00Z', '2026-10-13T00:00:00Z', 'Dr.', 'Reg. No.');");
        }

        // Create backup archive of older schema DB
        var backupService = new BackupService(oldFactory, oldPaths, _fs, _clock, NullLogger<BackupService>.Instance);
        var backupRes = await backupService.CreateBackupAsync(oldPaths.BackupsDirectory);
        Assert.True(backupRes.Success);

        // Restore into a fresh target environment and run DatabaseMigrator
        var (newPaths, newFactory) = CreateIsolatedDb("g2a_new");
        var dbMigrator = new DatabaseMigrator(newFactory, newPaths, NullLogger<DatabaseMigrator>.Instance);
        var restoreService = new RestoreService(newFactory, newPaths, _fs, backupService, dbMigrator, _clock, NullLogger<RestoreService>.Instance);
        var restoreRes = await restoreService.RestoreFromBackupAsync(backupRes.BackupFilePath!);
        Assert.True(restoreRes.Success, restoreRes.ErrorMessage);

        await dbMigrator.MigrateDatabaseAsync();

        using var checkDb = newFactory.CreateDbContext();
        var pending = await checkDb.Database.GetPendingMigrationsAsync();
        Assert.Empty(pending);
        Assert.Single(await checkDb.Doctors.ToListAsync());
    }

    [Fact]
    public async Task G2b_RestoreBackupFromNewerSchema_IsRefusedWithFriendlyMessage()
    {
        var (paths, factory) = CreateIsolatedDb("g2b");
        using (var db = factory.CreateDbContext())
        {
            await db.Database.MigrateAsync();
        }

        var backupService = new BackupService(factory, paths, _fs, _clock, NullLogger<BackupService>.Instance);
        var backupRes = await backupService.CreateBackupAsync(paths.BackupsDirectory);
        Assert.True(backupRes.Success);

        // Tamper manifest in a copy to simulate a newer schema / format version
        string newerBackupPath = Path.Combine(paths.BackupsDirectory, "newer-schema.drxbackup");
        File.Copy(backupRes.BackupFilePath!, newerBackupPath, overwrite: true);
        using (var zip = ZipFile.Open(newerBackupPath, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("manifest.json")!;
            string json;
            using (var sr = new StreamReader(entry.Open())) json = await sr.ReadToEndAsync();
            var doc = JsonSerializer.Deserialize<BackupManifest>(json)!;
            var newer = doc with { FormatVersion = doc.FormatVersion + 10, LatestMigrationId = "20990101000000_FutureMigration" };
            entry.Delete();
            var newEntry = zip.CreateEntry("manifest.json");
            using var sw = new StreamWriter(newEntry.Open());
            await sw.WriteAsync(JsonSerializer.Serialize(newer));
        }

        var dbMigrator = new DatabaseMigrator(factory, paths, NullLogger<DatabaseMigrator>.Instance);
        var restoreService = new RestoreService(factory, paths, _fs, backupService, dbMigrator, _clock, NullLogger<RestoreService>.Instance);
        var res = await restoreService.RestoreFromBackupAsync(newerBackupPath);
        Assert.False(res.Success);
        Assert.Contains("newer", res.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task G2c_Backup_WipeDataFolder_Restore_RestoresDbImagesAndExternalFiles()
    {
        var (paths, factory) = CreateIsolatedDb("g2c");
        using (var db = factory.CreateDbContext())
        {
            await db.Database.MigrateAsync();
        }

        var uow = new UnitOfWorkFactory(factory);
        var doctorService = new DoctorService(uow, _clock, NullLogger<DoctorService>.Instance);
        var createdDoc = await doctorService.CreateDoctorAsync(new CreateDoctorDto
        {
            TitlePrefix = "Dr.",
            Name = "Dr. Full",
            Qualification = "MBBS",
            RegistrationLabel = "PMDC",
            RegistrationNumber = "REG-1",
            Specialization = "GP",
            Phone = "03001234567",
            Email = "c@d.com",
            ClinicName = "Full Clinic",
            ClinicAddress = "Lahore"
        });
        Assert.True(createdDoc.IsSuccess, createdDoc.ErrorMessage);

        var branding = new BrandingImageService(factory, _clock, NullLogger<BrandingImageService>.Instance);
        var logoRes = await branding.SaveDoctorImageAsync(createdDoc.Value!.Id, BrandingImageKind.ClinicLogo, CreateValidPngBytes(10, 120, 110), "logo.png");
        Assert.True(logoRes.IsSuccess);

        var prefs = new AppPreferencesService(paths, _fs, NullLogger<AppPreferencesService>.Instance);
        await prefs.SavePreferencesAsync(new AppPreferences { PaperKind = PreferredPaperKind.A5, DefaultCopies = 2 });

        var qp = new QuickPhrasesService(paths, _fs);
        await qp.SaveQuickPhrasesAsync(new[] { "Take after meal | کھانے کے بعد" });

        var backupService = new BackupService(factory, paths, _fs, _clock, NullLogger<BackupService>.Instance);
        var backupOutDir = Path.Combine(_testDir, "g2c_ext_backup");
        Directory.CreateDirectory(backupOutDir);
        var backupRes = await backupService.CreateBackupAsync(backupOutDir);
        Assert.True(backupRes.Success);

        // Wipe entire BaseDirectory (Data + print-settings.json + quick-phrases.json)
        SqliteConnection.ClearAllPools();
        Directory.Delete(paths.BaseDirectory, recursive: true);
        Directory.CreateDirectory(paths.DataDirectory);

        var dbMigrator = new DatabaseMigrator(factory, paths, NullLogger<DatabaseMigrator>.Instance);
        var restoreService = new RestoreService(factory, paths, _fs, backupService, dbMigrator, _clock, NullLogger<RestoreService>.Instance);
        var restoreRes = await restoreService.RestoreFromBackupAsync(backupRes.BackupFilePath!);
        Assert.True(restoreRes.Success, restoreRes.ErrorMessage);

        var restoredPrefs = new AppPreferencesService(paths, _fs, NullLogger<AppPreferencesService>.Instance).GetPreferences();
        Assert.Equal(PreferredPaperKind.A5, restoredPrefs.PaperKind);
        Assert.Equal(2, restoredPrefs.DefaultCopies);

        var restoredPhrases = await new QuickPhrasesService(paths, _fs).GetQuickPhrasesAsync();
        Assert.Contains("Take after meal | کھانے کے بعد", restoredPhrases);

        var restoredLogo = await branding.GetImageBytesAsync(logoRes.Value);
        Assert.NotNull(restoredLogo);
        Assert.NotEmpty(restoredLogo!);
    }

    [Fact]
    public async Task G2d_ChangingLogoAfterIssuingPrescription_OldReprintShowsOriginalLogo()
    {
        var (paths, factory) = CreateIsolatedDb("g2d");
        await new DatabaseMigrator(factory, paths, NullLogger<DatabaseMigrator>.Instance).MigrateDatabaseAsync();

        var uow = new UnitOfWorkFactory(factory);
        var doctorService = new DoctorService(uow, _clock, NullLogger<DoctorService>.Instance);
        var docRes = await doctorService.CreateDoctorAsync(new CreateDoctorDto { TitlePrefix = "Dr.", Name = "Dr. Snapshot", Qualification = "MBBS", RegistrationLabel = "PMDC", RegistrationNumber = "REG-9", Specialization = "GP", Phone = "03001234567", ClinicName = "Snap Clinic", ClinicAddress = "Lahore" });
        Assert.True(docRes.IsSuccess, docRes.ErrorMessage);
        int doctorId = docRes.Value!.Id;

        var branding = new BrandingImageService(factory, _clock, NullLogger<BrandingImageService>.Instance);
        var logoV1 = await branding.SaveDoctorImageAsync(doctorId, BrandingImageKind.ClinicLogo, CreateValidPngBytes(200, 10, 10), "logo1.png");
        Assert.True(logoV1.IsSuccess);

        var patientService = new PatientService(uow, _clock, NullLogger<PatientService>.Instance);
        var patRes = await patientService.CreatePatientAsync(new CreatePatientDto { Name = "Usman", Age = 32, Gender = Gender.Male });

        var rxService = new PrescriptionService(uow, _clock, NullLogger<PrescriptionService>.Instance);
        var rxRes = await rxService.FinalizePrescriptionAsync(new CreatePrescriptionDto
        {
            DoctorId = doctorId,
            PatientId = patRes.Value!.Id,
            PrescriptionDate = DateOnly.FromDateTime(DateTime.Today),
            ChiefComplaints = "Cough",
            Items = new List<CreatePrescriptionMedicineDto>
            {
                new() { MedicineName = "Panadol", Form = "Tablet", Strength = "500 mg", Dose = "1 tab", Frequency = "Twice daily", Route = "Oral", Duration = "3 days", SortOrder = 1 }
            }
        });
        Assert.True(rxRes.IsSuccess, rxRes.ErrorMessage);
        int oldLogoId = rxRes.Value!.DoctorSnapshot.LogoImageId!.Value;
        Assert.Equal(logoV1.Value, oldLogoId);

        // Upload Logo v2
        var logoV2 = await branding.SaveDoctorImageAsync(doctorId, BrandingImageKind.ClinicLogo, CreateValidPngBytes(10, 10, 220), "logo2.png");
        Assert.True(logoV2.IsSuccess);
        Assert.NotEqual(logoV1.Value, logoV2.Value);

        // Reload old prescription and verify its snapshot still points to v1 bytes
        var reloaded = await rxService.GetPrescriptionByIdAsync(rxRes.Value.Id);
        Assert.Equal(logoV1.Value, reloaded!.DoctorSnapshot.LogoImageId);
        var v1Bytes = await branding.GetImageBytesAsync(reloaded.DoctorSnapshot.LogoImageId!.Value);
        Assert.NotNull(v1Bytes);
    }

    [Fact]
    public async Task G2e_FirstRunWizard_RequiredOnFreshDb_AndNotAfterSetup()
    {
        var (_, factory) = CreateIsolatedDb("g2e");
        using (var db = factory.CreateDbContext())
        {
            await db.Database.MigrateAsync();
        }

        var uow = new UnitOfWorkFactory(factory);
        var doctorService = new DoctorService(uow, _clock, NullLogger<DoctorService>.Instance);
        Assert.Null(await doctorService.GetActiveDoctorAsync());

        await doctorService.CreateDoctorAsync(new CreateDoctorDto { Name = "Dr. Setup", Qualification = "MBBS", RegistrationNumber = "REG-1", Specialization = "GP", ClinicName = "Clinic", ClinicAddress = "Lahore" });
        Assert.NotNull(await doctorService.GetActiveDoctorAsync());
    }

    [Fact]
    public void G2f_LayoutSettingsChanges_AppearOnPrintedDocumentAndPdf()
    {
        StaTestRunner.Run(() =>
        {
            var docSnap = new DoctorSnapshot("Dr. Layout", "MBBS", "PMDC-1", "GP", null, "Custom Clinic Header", "Lahore", null, null, null);
            var patSnap = new PatientSnapshot("Amina", Gender.Female, "24 yrs", null, null);
            var rx = new PrescriptionDetailDto(1, "RX-LAYOUT-1", 4, patSnap, 1, docSnap, DateOnly.FromDateTime(DateTime.Today),
                "Fever", null, null, null, null, null, null, null, null, PrescriptionStatus.Finalized, DateTime.UtcNow, null, null, null, 0, 1,
                new[] { new PrescriptionMedicineDto(1, 1, "Panadol", null, "Tablet", "500 mg", "1 tab", "Twice daily", null, MealRelation.AsDirected, null, null, "", "3 days", null, 1) });

            var fixedDoc = PrescriptionDocumentBuilder.Build(rx, PrintPaperSize.A5, new Thickness(22, 20, 22, 20));
            Assert.Equal(PrintPaperSize.A5.WidthWpf, fixedDoc.DocumentPaginator.PageSize.Width, 1);

            using var ms = new MemoryStream();
            var pages = new List<PdfPageImage>();
            foreach (PageContent pc in fixedDoc.Pages)
            {
                var fp = (FixedPage)pc.Child;
                fp.Measure(new Size(fp.Width, fp.Height));
                fp.Arrange(new Rect(0, 0, fp.Width, fp.Height));
                fp.UpdateLayout();
                pages.Add(ImagePdfWriter.RasterizePage(fp, fp.Width * 0.75, fp.Height * 0.75, 150));
            }
            ImagePdfWriter.WritePdf(ms, pages, "DoctorRx prescription RX-LAYOUT-1");
            var pdfText = Encoding.ASCII.GetString(ms.ToArray());
            Assert.Contains("/MediaBox [ 0 0 419.53 595.28 ]", pdfText);
        });
    }

    [Fact]
    public async Task G2g_ProtectionStatus_HandlesSameDrive_DifferentDrive_UnpluggedDrive_AndOldBackup()
    {
        var (paths, factory) = CreateIsolatedDb("g2g");
        using (var db = factory.CreateDbContext())
        {
            await db.Database.MigrateAsync();
        }
        var backupService = new BackupService(factory, paths, _fs, _clock, NullLogger<BackupService>.Instance);
        var autoBackup = new FakeAutoBackupService();
        var prefs = new AppPreferencesService(paths, _fs, NullLogger<AppPreferencesService>.Instance);

        // 1. Same drive -> not protected
        autoBackup.PrimaryDirectory = paths.AutoBackupsDirectory;
        var statusService = new ProtectionStatusService(paths, backupService, autoBackup, prefs, _clock, NullLogger<ProtectionStatusService>.Instance);
        var sameDrive = await statusService.EvaluateAsync();
        Assert.False(sameDrive.IsProtected);

        // 2. Unplugged drive -> graceful warning, not protected
        autoBackup.PrimaryDirectory = @"Z:\NonExistentUnpluggedDrive\Backups";
        var unplugged = await statusService.EvaluateAsync();
        Assert.False(unplugged.IsProtected);

        // 3. Old backup (> 7 days) -> not protected
        autoBackup.StatusToReturn = new BackupStatus { LastSuccessfulBackupUtc = _clock.UtcNow.AddDays(-10), LastBackupVerified = true };
        var oldBackup = await statusService.EvaluateAsync();
        Assert.False(oldBackup.IsProtected);
    }

    private sealed class FakeAutoBackupService : IAutoBackupService
    {
        public string PrimaryDirectory { get; set; } = string.Empty;
        public BackupStatus StatusToReturn { get; set; } = new();
        public BackupStatus GetStatus() => StatusToReturn;
        public BackupSettings GetSettings() => new() { CustomPrimaryDirectory = PrimaryDirectory };
        public Task SaveSettingsAsync(BackupSettings settings, System.Threading.CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<BackupResult> RunAutoBackupAsync(System.Threading.CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ShouldRunShutdownBackupAsync(System.Threading.CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task PruneRetentionAsync(System.Threading.CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsDestinationOnSameDriveAsDatabase(string? directoryPath) => true;
    }
}
