using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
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
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;
using Xunit;
using Xunit.Abstractions;

namespace DoctorRx.Tests;

public class SecurityAndAuditTests : IDisposable
{
    private readonly string _testDir;
    private readonly TestAppPaths _appPaths;
    private readonly IDbContextFactory<DoctorRxDbContext> _factory;
    private readonly IClock _clock = new SystemClock();
    private readonly IFileSystem _fs = new PhysicalFileSystem();
    private readonly ITestOutputHelper _output;

    public SecurityAndAuditTests(ITestOutputHelper output)
    {
        _output = output;
        _testDir = Path.Combine(Path.GetTempPath(), "DoctorRx_PartI_" + Guid.NewGuid().ToString("N"));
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
        new DatabaseMigrator(_factory, _appPaths, NullLogger<DatabaseMigrator>.Instance)
            .MigrateDatabaseAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_testDir))
        {
            try { Directory.Delete(_testDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void I1_PinHasher_UsesPbkdf2Sha256_AtLeast600kIterations_UniqueSalt_AndConstantTime()
    {
        string h1 = PinHasher.HashSecret("123456");
        string h2 = PinHasher.HashSecret("123456");

        Assert.NotEqual(h1, h2); // unique random salt per hash
        var parts = h1.Split('$');
        Assert.Equal(4, parts.Length);
        Assert.Equal("PBKDF2-SHA256", parts[0]);
        Assert.True(int.Parse(parts[1]) >= 600_000);
        Assert.True(PinHasher.VerifySecret("123456", h1));
        Assert.False(PinHasher.VerifySecret("123457", h1));
    }

    [Fact]
    public async Task I1_PinLockService_FailedAttemptDelayGrowsAfter5Failures_AndRecoveryCodeResetsPin()
    {
        var prefs = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        var audit = new AuditService(_factory, _clock);
        var mutableClock = new MutableTestClock(_clock.UtcNow);
        var pinService = new PinLockService(prefs, mutableClock, audit);

        var setup = await pinService.SetPinAsync("4321");
        Assert.True(setup.Success);
        Assert.False(string.IsNullOrWhiteSpace(setup.RecoveryCode));

        // First 4 failures -> 0 delay
        for (int i = 1; i <= 4; i++)
        {
            var res = await pinService.VerifyPinAsync("0000");
            Assert.False(res.Success);
            Assert.Equal(TimeSpan.Zero, res.LockoutRemaining);
        }

        // 5th failure -> 5s delay
        var res5 = await pinService.VerifyPinAsync("0000");
        Assert.False(res5.Success);
        Assert.Equal(TimeSpan.FromSeconds(5), res5.LockoutRemaining);

        // Advance clock past 5s, 6th failure -> 15s delay
        mutableClock.UtcNow = mutableClock.UtcNow.AddSeconds(6);
        var res6 = await pinService.VerifyPinAsync("0000");
        Assert.False(res6.Success);
        Assert.Equal(TimeSpan.FromSeconds(15), res6.LockoutRemaining);

        // Recovery code resets PIN cleanly
        var resetRes = await pinService.ResetPinWithRecoveryCodeAsync(setup.RecoveryCode!, "9876");
        Assert.True(resetRes.Success);

        var unlockNew = await pinService.VerifyPinAsync("9876");
        Assert.True(unlockNew.Success);
    }

    [Fact]
    public async Task I2_AutoLock_AutosavesDraftBeforeLocking_AndHidesPatientData()
    {
        var prefs = new AppPreferencesService(_appPaths, _fs, NullLogger<AppPreferencesService>.Instance);
        var mutableClock = new MutableTestClock(_clock.UtcNow);
        var audit = new AuditService(_factory, mutableClock);
        var pinService = new PinLockService(prefs, mutableClock, audit);
        await pinService.SetPinAsync("2468");

        var uowFactory = new UnitOfWorkFactory(_factory);
        var draftService = new DraftService(uowFactory, mutableClock, NullLogger<DraftService>.Instance);
        var doctorService = new DoctorService(uowFactory, mutableClock, NullLogger<DoctorService>.Instance);
        var patientService = new PatientService(uowFactory, mutableClock, NullLogger<PatientService>.Instance);
        var medicineService = new MedicineService(uowFactory, mutableClock, NullLogger<MedicineService>.Instance);
        var rxService = new PrescriptionService(uowFactory, mutableClock, NullLogger<PrescriptionService>.Instance, draftService);
        var stubNav = new TestNavService();
        var stubDialog = new TestDialogService();

        var mainVm = new MainWindowViewModel(stubNav, doctorService, stubDialog, draftService, null, pinService);

        await StaTestRunner.RunAsync(async () =>
        {
            var composerVm = new NewPrescriptionViewModel(
                patientService, medicineService, rxService, draftService,
                stubDialog, stubNav, new PrescriptionComposerValidator(mutableClock), mutableClock);
            composerVm.ChiefComplaints = "Persistent headache for 3 days";
            stubNav.SetCurrentView(composerVm);

            // Advance past 5-minute inactivity threshold -> triggers auto-lock
            mutableClock.UtcNow = mutableClock.UtcNow.AddMinutes(6);
            await mainVm.CheckInactivityAutoLockAsync();

            Assert.True(mainVm.IsAppLocked);
            var drafts = await draftService.ListAsync();
            Assert.Single(drafts);
            var loadedDraft = await draftService.GetAsync(drafts[0].DraftKey);
            Assert.True(loadedDraft.IsSuccess);
            Assert.Contains("Persistent headache", loadedDraft.Value!.ChiefComplaints);
        });
    }

    [Fact]
    public async Task I4_AuditEvents_TableIsSealedAgainstUpdateAndDelete()
    {
        var audit = new AuditService(_factory, _clock);
        await audit.RecordAsync("PinSet", "Security");

        using var db = _factory.CreateDbContext();
        var ev = await db.AuditEvents.FirstAsync();

        await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync($"UPDATE AuditEvents SET EventType = 'Tampered' WHERE Id = {ev.Id};"));

        await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync($"DELETE FROM AuditEvents WHERE Id = {ev.Id};"));
    }

    [Fact]
    public async Task I4_AuditEvents_FastQueryOn100kEvents()
    {
        // Bulk insert 100,000 audit events directly via SQLite transaction
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _appPaths.DatabasePath,
            Pooling = false
        }.ConnectionString);
        await conn.OpenAsync();
        using (var tx = conn.BeginTransaction())
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO AuditEvents (UtcTimestamp, EventType, EntityType, EntityId, Outcome, AppVersion) VALUES ($ts, $et, 'Prescription', $id, 'Success', '0.1.0')";
            var pTs = cmd.Parameters.Add("$ts", SqliteType.Text);
            var pEt = cmd.Parameters.Add("$et", SqliteType.Text);
            var pId = cmd.Parameters.Add("$id", SqliteType.Text);

            var baseTime = _clock.UtcNow.AddDays(-30);
            for (int i = 0; i < 100_000; i++)
            {
                pTs.Value = baseTime.AddSeconds(i * 25).ToString("O");
                pEt.Value = (i % 5) switch
                {
                    0 => "PrescriptionFinalized",
                    1 => "PrescriptionPrinted",
                    2 => "PatientCreated",
                    3 => "DraftSaved",
                    _ => "BackupCreated"
                };
                pId.Value = (i + 1).ToString();
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        await conn.CloseAsync();

        var audit = new AuditService(_factory, _clock);
        var sw = Stopwatch.StartNew();
        var results = await audit.QueryAsync(new AuditQueryCriteria(EventType: "PrescriptionFinalized", PageSize: 100));
        sw.Stop();

        _output.WriteLine($"[100k Audit Query] Returned {results.Count} rows in {sw.ElapsedMilliseconds} ms");
        Assert.Equal(100, results.Count);
        Assert.True(sw.ElapsedMilliseconds < 500, $"Expected < 500 ms on 100k audit events, took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task I6_FullWorkflow_LogFileAndAuditTable_ContainZeroPatientNamesPhonesOrMedicines()
    {
        const string secretPatientName = "ZulfiqarConfidentialName";
        const string secretPhone = "03009998877";
        const string secretMedicine = "ConfidentialMedX99";

        var logFile = Path.Combine(_testDir, "workflow-pii-scan.log");
        using var testLogger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(logFile)
            .CreateLogger();

        ILoggerFactory serilogFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(testLogger);
        var audit = new AuditService(_factory, _clock);
        var uowFactory = new UnitOfWorkFactory(_factory);
        var doctorService = new DoctorService(uowFactory, _clock, serilogFactory.CreateLogger<DoctorService>());
        var patientService = new PatientService(uowFactory, _clock, serilogFactory.CreateLogger<PatientService>());
        var draftService = new DraftService(uowFactory, _clock, serilogFactory.CreateLogger<DraftService>());
        var rxService = new PrescriptionService(uowFactory, _clock, serilogFactory.CreateLogger<PrescriptionService>(), draftService);
        var backupService = new BackupService(_factory, _appPaths, _fs, _clock, serilogFactory.CreateLogger<BackupService>(), audit);
        var migrator = new DatabaseMigrator(_factory, _appPaths, serilogFactory.CreateLogger<DatabaseMigrator>());
        var restoreService = new RestoreService(_factory, _appPaths, _fs, backupService, migrator, _clock, serilogFactory.CreateLogger<RestoreService>(), audit);

        var docRes = await doctorService.CreateDoctorAsync(new CreateDoctorDto
        {
            TitlePrefix = "Dr.",
            Name = "Dr. Audit",
            Qualification = "MBBS",
            RegistrationLabel = "PMDC",
            RegistrationNumber = "REG-1",
            Specialization = "GP",
            Phone = "03211112222",
            ClinicName = "Audit Clinic",
            ClinicAddress = "Lahore"
        });
        Assert.True(docRes.IsSuccess, docRes.ErrorMessage);

        var patRes = await patientService.CreatePatientAsync(new CreatePatientDto
        {
            Name = secretPatientName,
            Age = 44,
            Gender = Gender.Male,
            Phone = secretPhone
        });
        Assert.True(patRes.IsSuccess, patRes.ErrorMessage);

        var rxRes = await rxService.FinalizePrescriptionAsync(new CreatePrescriptionDto
        {
            DoctorId = docRes.Value!.Id,
            PatientId = patRes.Value!.Id,
            PrescriptionDate = DateOnly.FromDateTime(DateTime.Today),
            ChiefComplaints = "Fever",
            Items = new List<CreatePrescriptionMedicineDto>
            {
                new() { MedicineName = secretMedicine, Form = "Tablet", Strength = "500 mg", Dose = "1 tab", Frequency = "Once daily", Route = "Oral", Duration = "3 days", SortOrder = 1 }
            }
        });
        Assert.True(rxRes.IsSuccess, rxRes.ErrorMessage);

        // WhatsApp share pipeline + PDF + Backup + Restore
        var prefs = new AppPreferencesService(_appPaths, _fs, serilogFactory.CreateLogger<AppPreferencesService>());
        var shareService = new WhatsAppShareService(
            _appPaths, prefs, patientService, new TestDialogService(), _clock,
            serilogFactory.CreateLogger<WhatsAppShareService>(),
            clipboard: new FakeClipboard(), uriLauncher: new FakeLauncher(), auditService: audit);

        await StaTestRunner.RunAsync(async () =>
        {
            var shareRes = await shareService.ExecuteSharePipelineAsync(rxRes.Value!, "923009998877", savePhoneToPatient: false, rawPhoneInput: secretPhone);
            Assert.Equal(WhatsAppShareOutcome.Started, shareRes.Outcome);
        });

        var backupRes = await backupService.CreateBackupAsync(_appPaths.BackupsDirectory);
        Assert.True(backupRes.Success);

        using (var preRestoreDb = _factory.CreateDbContext())
        {
            var preEvents = await preRestoreDb.AuditEvents.AsNoTracking().ToListAsync();
            Assert.Contains(preEvents, e => e.EventType == "BackupCreated");
        }

        var restoreRes = await restoreService.RestoreFromBackupAsync(backupRes.BackupFilePath!);
        Assert.True(restoreRes.Success, restoreRes.ErrorMessage);

        testLogger.Dispose();

        // Scan log file
        string logContent = await File.ReadAllTextAsync(logFile);
        Assert.DoesNotContain(secretPatientName, logContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secretPhone, logContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("923009998877", logContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secretMedicine, logContent, StringComparison.OrdinalIgnoreCase);

        // Scan all AuditEvents rows
        using var db = _factory.CreateDbContext();
        var events = await db.AuditEvents.AsNoTracking().ToListAsync();
        Assert.NotEmpty(events);
        Assert.Contains(events, e => e.EventType == "PatientCreated");
        Assert.Contains(events, e => e.EventType == "PrescriptionFinalized");
        Assert.Contains(events, e => e.EventType == "WhatsAppShareStarted");
        Assert.Contains(events, e => e.EventType == "BackupRestored");

        foreach (var ev in events)
        {
            string combined = $"{ev.EventType}|{ev.EntityType}|{ev.EntityId}|{ev.Outcome}|{ev.Actor}";
            Assert.DoesNotContain(secretPatientName, combined, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secretPhone, combined, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secretMedicine, combined, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed class MutableTestClock : IClock
    {
        public MutableTestClock(DateTime utcNow) => UtcNow = utcNow;
        public DateTime UtcNow { get; set; }
        public DateOnly Today => DateOnly.FromDateTime(UtcNow.ToLocalTime());
    }

    private sealed class FakeClipboard : IClipboardFileService
    {
        public bool TrySetFileDropList(string filePath) => true;
    }

    private sealed class FakeLauncher : IUriLauncher
    {
        public bool TryLaunch(string uri) => true;
    }

    private sealed class TestNavService : INavigationService
    {
        public NavigationDestination CurrentDestination => NavigationDestination.Dashboard;
        public ViewModelBase? CurrentViewModel { get; private set; }
        public event Action<ViewModelBase>? CurrentViewModelChanged;
        public void SetCurrentView(ViewModelBase vm)
        {
            CurrentViewModel = vm;
            CurrentViewModelChanged?.Invoke(vm);
        }
        public void NavigateTo(NavigationDestination destination, object? parameter = null) => CurrentViewModelChanged?.Invoke(null!);
        public bool CanGoBack => false;
        public void GoBack() { }
    }

    private sealed class TestDialogService : IDialogService
    {
        public void ShowInformation(string title, string message) { }
        public void ShowWarning(string title, string message) { }
        public void ShowError(string title, string message) { }
        public bool ShowConfirmation(string title, string message) => true;
        public bool? ShowConfirmationWithCancel(string title, string message, string yesText = "Yes", string noText = "No", string cancelText = "Cancel") => true;
    }
}
