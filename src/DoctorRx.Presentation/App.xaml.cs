using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using DoctorRx.Application;
using DoctorRx.Application.Interfaces;
using DoctorRx.Infrastructure;
using DoctorRx.Presentation.Services;
using DoctorRx.Presentation.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace DoctorRx.Presentation;

public partial class App : System.Windows.Application
{
    private const string MutexName = @"Local\DoctorRx_SingleInstance_Mutex";
    private const string EventName = @"Local\DoctorRx_SingleInstance_Event";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _registeredWait;
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DoctorRx.Presentation.Behaviors.SmoothScrollBehavior.RegisterGlobalHandlers();

        // Prevent WPF from shutting down before MainWindow is created and shown
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // 1. Single Instance Check via Local named Mutex
        _singleInstanceMutex = new Mutex(true, MutexName, out bool isOnlyInstance);
        if (!isOnlyInstance)
        {
            // Another instance is already running; signal it to activate its window and exit
            try
            {
                using var activateEvent = EventWaitHandle.OpenExisting(EventName);
                activateEvent.Set();
            }
            catch
            {
                // Event might not exist yet if the first instance is starting up
            }

            Shutdown(0);
            return;
        }

        // Set up event wait handle so a secondary instance can activate this window
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        _registeredWait = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (state, timedOut) =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    if (MainWindow != null)
                    {
                        if (MainWindow.WindowState == WindowState.Minimized)
                        {
                            MainWindow.WindowState = WindowState.Normal;
                        }
                        MainWindow.Activate();
                        MainWindow.Topmost = true;
                        MainWindow.Topmost = false;
                        MainWindow.Focus();
                    }
                });
            },
            null,
            -1,
            false);

        // Register Global Exception Handlers
        SetupGlobalExceptionHandling();

        try
        {
            var baseDir = Environment.GetEnvironmentVariable("DOCTORRX_DATA_DIR")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DoctorRx");
            var logDir = Path.Combine(baseDir, "Logs");
            Directory.CreateDirectory(logDir);

            Serilog.Log.Logger = new Serilog.LoggerConfiguration()
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .WriteTo.File(
                    path: Path.Combine(logDir, "doctorrx-.log"),
                    rollingInterval: Serilog.RollingInterval.Day,
                    retainedFileCountLimit: 30,
                    outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj}{NewLine}{Exception}")
                .CreateLogger();

            _host = Host.CreateDefaultBuilder(e.Args)
                .UseSerilog()
                .UseDefaultServiceProvider((context, options) =>
                {
#if DEBUG
                    options.ValidateScopes = true;
                    options.ValidateOnBuild = true;
#endif
                })
                .ConfigureServices((context, services) =>
                {
                    // Register Clean Architecture layers
                    services.AddApplication();
                    services.AddInfrastructure();

                    // Register Presentation services
                    services.AddSingleton<INavigationService, NavigationService>();
                    services.AddSingleton<IDialogService, DialogService>();
                    services.AddSingleton<IWindowPlacementService, WindowPlacementService>();
                    services.AddSingleton<IPatientsFilterSessionService, PatientsFilterSessionService>();
                    services.AddSingleton<IPrescriptionHistoryFilterSessionService, PrescriptionHistoryFilterSessionService>();
                    services.AddSingleton<IPrintPreviewLauncher, PrintPreviewLauncher>();
                    services.AddSingleton<IInvestigationPrintLauncher, InvestigationPrintLauncher>();
                    services.AddSingleton<IPrescriptionPdfExporter, PrescriptionPdfExporter>();
                    services.AddSingleton<IBrandingImageService, BrandingImageService>();
                    services.AddSingleton<Printing.IPrintManager, Printing.PrintManager>();
                    services.AddSingleton<IAuditService, DoctorRx.Infrastructure.Services.AuditService>();
                    services.AddSingleton<IPinLockService, PinLockService>();
                    services.AddSingleton<IWhatsAppShareService, WhatsAppShareService>();

                    // Register ViewModels
                    services.AddSingleton<MainWindowViewModel>();
                    services.AddTransient<DashboardViewModel>();
                    services.AddTransient<PatientsViewModel>();
                    services.AddTransient<NewPrescriptionViewModel>();
                    services.AddTransient<PrescriptionHistoryViewModel>();
                    services.AddTransient<MedicinesViewModel>();
                    services.AddTransient<InvestigationsViewModel>();
                    services.AddTransient<SettingsViewModel>();
                    services.AddTransient<PrescriptionDetailViewModel>();
                    services.AddTransient<FirstRunWizardViewModel>();

                    // Register Windows
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            await _host.StartAsync();

            Serilog.Log.Information("Startup Step 1: Initializing database...");
            using (var scope = _host.Services.CreateScope())
            {
                var dbInitializer = scope.ServiceProvider.GetRequiredService<IDatabaseInitializer>();
                await dbInitializer.InitializeAsync();
            }
            Serilog.Log.Information("Startup Step 2: Database initialized successfully.");

            // Check if this is a fresh database (no active doctor profile yet) -> launch First-Run Wizard
            using (var scope = _host.Services.CreateScope())
            {
                var doctorService = scope.ServiceProvider.GetRequiredService<IDoctorService>();
                var activeDoctor = await doctorService.GetActiveDoctorAsync();
                if (activeDoctor == null)
                {
                    var wizardVm = _host.Services.GetRequiredService<FirstRunWizardViewModel>();
                    var wizardWindow = new Views.FirstRunWizardWindow(wizardVm);
                    if (wizardWindow.ShowDialog() != true)
                    {
                        Shutdown(0);
                        return;
                    }
                }
            }

            Serilog.Log.Information("Startup Step 3: Resolving MainWindow from DI container...");
            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            Serilog.Log.Information("Startup Step 4: Calling mainWindow.Show()...");
            mainWindow.Show();
            Serilog.Log.Information("Startup Step 5: Calling mainWindow.Activate()...");
            mainWindow.Activate();
            mainWindow.Topmost = true;
            mainWindow.Topmost = false;
            mainWindow.Focus();
            Serilog.Log.Information("Startup Step 6: OnStartup completed successfully.");

            // Background pre-warm + old Shared PDF cleanup (non-blocking, never fails startup)
            _ = Task.Run(async () =>
            {
                try
                {
                    using var warmScope = _host.Services.CreateScope();
                    var patientService = warmScope.ServiceProvider.GetRequiredService<IPatientService>();
                    await patientService.SearchPatientsAsync("a", maxResults: 1);
                    await patientService.SearchPatientsAsync("0300", maxResults: 1);
                    var whatsAppShare = warmScope.ServiceProvider.GetService<IWhatsAppShareService>();
                    if (whatsAppShare != null)
                    {
                        await whatsAppShare.CleanupOldSharedPdfsAsync();
                    }
                }
                catch (Exception warmEx)
                {
                    Serilog.Log.Debug(warmEx, "Background search pre-warm skipped.");
                }
            });
        }
        catch (DoctorRx.Application.Common.DoctorRxStartupException stEx)
        {
            var errorRef = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            Serilog.Log.Fatal(stEx, "Startup precondition failed: {Reason} [Ref: {ErrorRef}]", stEx.Reason, errorRef);

            MessageBox.Show(
                $"{stEx.UserGuidance}\n\nReference ID: {errorRef}",
                "DoctorRx Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(-1);
        }
        catch (Exception ex)
        {
            var errorRef = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            Serilog.Log.Fatal(ex, "Fatal startup error [Ref: {ErrorRef}]", errorRef);

            MessageBox.Show(
                $"Failed to start DoctorRx workstation.\n\nError Reference ID: {errorRef}\nPlease quote this ID if contacting technical support.",
                "DoctorRx Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(-1);
        }
    }

    protected override async void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        await ExecuteSafeShutdownAsync();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _registeredWait?.Unregister(null);
        _activateEvent?.Dispose();
        if (_singleInstanceMutex != null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
        }

        await ExecuteSafeShutdownAsync();

        if (_host != null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        Serilog.Log.CloseAndFlush();
        base.OnExit(e);
    }

    private async Task ExecuteSafeShutdownAsync()
    {
        if (_host != null)
        {
            try
            {
                using var scope = _host.Services.CreateScope();
                var autoBackupService = scope.ServiceProvider.GetService<IAutoBackupService>();
                if (autoBackupService != null && await autoBackupService.ShouldRunShutdownBackupAsync())
                {
                    await autoBackupService.RunAutoBackupAsync();
                }

                var healthService = scope.ServiceProvider.GetService<IDatabaseHealthService>();
                if (healthService != null)
                {
                    await healthService.CheckpointWalAsync();
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Exception during shutdown flush and checkpoint");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            }
        }
    }

    private void SetupGlobalExceptionHandling()
    {
        // 1. Dispatcher Unhandled Exceptions (UI Thread)
        DispatcherUnhandledException += (s, args) =>
        {
            args.Handled = true;
            ShowSafeErrorDialog("An unexpected interface error occurred. Your work in the database remains safe.", args.Exception);
        };

        // 2. AppDomain Unhandled Exceptions (Non-UI threads)
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                ShowSafeErrorDialog("A critical system error occurred. Please restart DoctorRx.", ex);
            }
        };

        // 3. TaskScheduler Unobserved Exceptions
        TaskScheduler.UnobservedTaskException += (s, args) =>
        {
            args.SetObserved();
            if (args.Exception != null)
            {
                var errorRef = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
                Serilog.Log.Warning(args.Exception, "Unobserved background task exception [Ref: {ErrorRef}]", errorRef);
            }
        };
    }

    private static int _isShowingErrorDialog = 0;

    private static void ShowSafeErrorDialog(string userFriendlyMessage, Exception ex)
    {
        var errorRef = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        Serilog.Log.Error(ex, "Unhandled application error [Ref: {ErrorRef}]", errorRef);

        // Prevent recursive modal dialog cascade / stack overflow during layout or dispatcher loops
        if (System.Threading.Interlocked.CompareExchange(ref _isShowingErrorDialog, 1, 0) != 0)
        {
            return;
        }

        try
        {
            MessageBox.Show(
                $"{userFriendlyMessage}\n\nError Reference ID: {errorRef}\nPlease quote this ID if contacting technical support.",
                "DoctorRx System Notice",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _isShowingErrorDialog, 0);
        }
    }
}
