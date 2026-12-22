using System;
using System.Windows;
using DoctorRx.Application.Interfaces;
using DoctorRx.Presentation.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DoctorRx.Presentation.Services;

public class NavigationService : INavigationService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly System.Collections.Generic.Stack<NavigationDestination> _history = new();
    private ViewModelBase? _currentViewModel;
    private NavigationDestination _currentDestination = NavigationDestination.Dashboard;
    private NavigationDestination? _previousDestination;

    public ViewModelBase? CurrentViewModel => _currentViewModel;
    public NavigationDestination CurrentDestination => _currentDestination;
    public NavigationDestination? PreviousDestination => _previousDestination;

    public event Action<ViewModelBase>? CurrentViewModelChanged;

    public NavigationService(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public void NavigateTo(NavigationDestination destination, object? parameter = null)
    {
        if (destination != _currentDestination)
        {
            _previousDestination = _currentDestination;
            _history.Push(_currentDestination);
        }
        _currentDestination = destination;

        ViewModelBase nextViewModel = destination switch
        {
            NavigationDestination.Dashboard => _serviceProvider.GetRequiredService<DashboardViewModel>(),
            NavigationDestination.Patients => _serviceProvider.GetRequiredService<PatientsViewModel>(),
            NavigationDestination.NewPrescription => _serviceProvider.GetRequiredService<NewPrescriptionViewModel>(),
            NavigationDestination.PrescriptionHistory => _serviceProvider.GetRequiredService<PrescriptionHistoryViewModel>(),
            NavigationDestination.Medicines => _serviceProvider.GetRequiredService<MedicinesViewModel>(),
            NavigationDestination.Investigations => _serviceProvider.GetRequiredService<InvestigationsViewModel>(),
            NavigationDestination.Settings => _serviceProvider.GetRequiredService<SettingsViewModel>(),
            NavigationDestination.PrescriptionDetail => _serviceProvider.GetRequiredService<PrescriptionDetailViewModel>(),
            _ => throw new ArgumentOutOfRangeException(nameof(destination), destination, null)
        };

        _currentViewModel = nextViewModel;
        _ = nextViewModel.InitializeAsync(parameter);
        CurrentViewModelChanged?.Invoke(nextViewModel);
    }

    public void GoBack()
    {
        if (_history.Count > 0)
        {
            var prev = _history.Pop();
            _previousDestination = _currentDestination;
            _currentDestination = prev;

            ViewModelBase nextViewModel = prev switch
            {
                NavigationDestination.Dashboard => _serviceProvider.GetRequiredService<DashboardViewModel>(),
                NavigationDestination.Patients => _serviceProvider.GetRequiredService<PatientsViewModel>(),
                NavigationDestination.NewPrescription => _serviceProvider.GetRequiredService<NewPrescriptionViewModel>(),
                NavigationDestination.PrescriptionHistory => _serviceProvider.GetRequiredService<PrescriptionHistoryViewModel>(),
                NavigationDestination.Medicines => _serviceProvider.GetRequiredService<MedicinesViewModel>(),
                NavigationDestination.Investigations => _serviceProvider.GetRequiredService<InvestigationsViewModel>(),
                NavigationDestination.Settings => _serviceProvider.GetRequiredService<SettingsViewModel>(),
                NavigationDestination.PrescriptionDetail => _serviceProvider.GetRequiredService<PrescriptionDetailViewModel>(),
                _ => throw new ArgumentOutOfRangeException(nameof(prev), prev, null)
            };

            _currentViewModel = nextViewModel;
            _ = nextViewModel.InitializeAsync(null);
            CurrentViewModelChanged?.Invoke(nextViewModel);
        }
    }
}

public class DialogService : IDialogService
{
    private static void RunOnUi(Action action)
    {
        var app = System.Windows.Application.Current;
        if (app?.Dispatcher != null && !app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.Invoke(action);
            return;
        }
        action();
    }

    private static T RunOnUi<T>(Func<T> action)
    {
        var app = System.Windows.Application.Current;
        if (app?.Dispatcher != null && !app.Dispatcher.CheckAccess())
        {
            return app.Dispatcher.Invoke(action);
        }
        return action();
    }

    public void ShowInformation(string title, string message)
    {
        RunOnUi(() =>
        {
            if (System.Windows.Application.Current == null)
            {
                MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dialog = new Views.CustomDialogWindow(title, message, Views.CustomDialogWindow.DialogType.Information);
            dialog.ShowDialog();
        });
    }

    public void ShowWarning(string title, string message)
    {
        RunOnUi(() =>
        {
            if (System.Windows.Application.Current == null)
            {
                MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var dialog = new Views.CustomDialogWindow(title, message, Views.CustomDialogWindow.DialogType.Warning);
            dialog.ShowDialog();
        });
    }

    public void ShowError(string title, string message)
    {
        RunOnUi(() =>
        {
            if (System.Windows.Application.Current == null)
            {
                MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            var dialog = new Views.CustomDialogWindow(title, message, Views.CustomDialogWindow.DialogType.Error);
            dialog.ShowDialog();
        });
    }

    public bool ShowConfirmation(string title, string message) => ShowConfirmation(title, message, "Yes", "No");

    public bool ShowConfirmation(string title, string message, string confirmText, string cancelText)
    {
        return RunOnUi(() =>
        {
            if (System.Windows.Application.Current == null)
            {
                return MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            }
            var dialog = new Views.CustomDialogWindow(title, message, Views.CustomDialogWindow.DialogType.Confirmation, null, confirmText, cancelText);
            dialog.ShowDialog();
            return dialog.DialogBooleanResult == true;
        });
    }

    public bool? ShowConfirmationWithCancel(string title, string message, string yesText = "Yes", string noText = "No", string cancelText = "Cancel")
    {
        return RunOnUi(() =>
        {
            if (System.Windows.Application.Current == null)
            {
                var res = MessageBox.Show(message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                return res switch
                {
                    MessageBoxResult.Yes => true,
                    MessageBoxResult.No => false,
                    _ => null
                };
            }
            var dialog = new Views.CustomDialogWindow(title, message, Views.CustomDialogWindow.DialogType.ConfirmationWithCancel, null, yesText, noText, cancelText);
            dialog.ShowDialog();
            return dialog.DialogBooleanResult;
        });
    }
}

public class PrintPreviewLauncher : IPrintPreviewLauncher
{
    private readonly IDialogService _dialogService;
    private readonly Printing.IPrintManager? _printManager;
    private readonly IAppPreferencesService? _preferencesService;
    private readonly IBrandingImageService? _brandingImageService;
    private readonly IWhatsAppShareService? _whatsAppShareService;
    private readonly IQuickPhrasesService? _quickPhrasesService;
    private readonly IAuditService? _auditService;

    public PrintPreviewLauncher(
        IDialogService dialogService,
        Printing.IPrintManager? printManager = null,
        IAppPreferencesService? preferencesService = null,
        IBrandingImageService? brandingImageService = null,
        IWhatsAppShareService? whatsAppShareService = null,
        IQuickPhrasesService? quickPhrasesService = null,
        IAuditService? auditService = null)
    {
        _dialogService = dialogService;
        _printManager = printManager;
        _preferencesService = preferencesService;
        _brandingImageService = brandingImageService;
        _whatsAppShareService = whatsAppShareService;
        _quickPhrasesService = quickPhrasesService;
        _auditService = auditService;
    }

    public void Launch(DoctorRx.Application.DTOs.PrescriptionDetailDto prescription)
    {
        var app = System.Windows.Application.Current;
        if (app != null)
        {
            if (!app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.Invoke(() =>
                {
                    var preview = new Views.PrintPreviewWindow(prescription, null, _printManager, _preferencesService, _brandingImageService, _whatsAppShareService, _quickPhrasesService, _auditService);
                    preview.ShowDialog();
                });
                return;
            }

            var window = new Views.PrintPreviewWindow(prescription, null, _printManager, _preferencesService, _brandingImageService, _whatsAppShareService, _quickPhrasesService, _auditService);
            window.ShowDialog();
            return;
        }

        _dialogService.ShowInformation("Print Prescription", $"Prescription print preview initialized for {prescription.PrescriptionNumber}.");
    }
}

public class InvestigationPrintLauncher : IInvestigationPrintLauncher
{
    private readonly IDialogService _dialogService;
    private readonly Printing.IPrintManager? _printManager;
    private readonly IAppPreferencesService? _preferencesService;
    private readonly IBrandingImageService? _brandingImageService;
    private readonly IDoctorService? _doctorService;

    public InvestigationPrintLauncher(
        IDialogService dialogService,
        Printing.IPrintManager? printManager = null,
        IAppPreferencesService? preferencesService = null,
        IBrandingImageService? brandingImageService = null,
        IDoctorService? doctorService = null)
    {
        _dialogService = dialogService;
        _printManager = printManager;
        _preferencesService = preferencesService;
        _brandingImageService = brandingImageService;
        _doctorService = doctorService;
    }

    public void Launch(DoctorRx.Application.DTOs.InvestigationRequestDetailDto request)
    {
        var app = System.Windows.Application.Current;
        if (app != null)
        {
            if (!app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.Invoke(() =>
                {
                    var preview = new Views.InvestigationPrintPreviewWindow(request, null, _printManager, _preferencesService, _brandingImageService, _doctorService);
                    preview.ShowDialog();
                });
                return;
            }

            var window = new Views.InvestigationPrintPreviewWindow(request, null, _printManager, _preferencesService, _brandingImageService, _doctorService);
            window.ShowDialog();
            return;
        }

        _dialogService.ShowInformation("Print Investigation", $"Investigation request print preview initialized for {request.RequestNumber}.");
    }
}

public class PrescriptionPdfExporter : IPrescriptionPdfExporter
{
    private readonly IDialogService _dialogService;
    private readonly IAppPreferencesService? _preferencesService;
    private readonly IBrandingImageService? _brandingImageService;
    private readonly IQuickPhrasesService? _quickPhrasesService;
    private readonly IAuditService? _auditService;

    public PrescriptionPdfExporter(
        IDialogService dialogService,
        IAppPreferencesService? preferencesService = null,
        IBrandingImageService? brandingImageService = null,
        IQuickPhrasesService? quickPhrasesService = null,
        IAuditService? auditService = null)
    {
        _dialogService = dialogService;
        _preferencesService = preferencesService;
        _brandingImageService = brandingImageService;
        _quickPhrasesService = quickPhrasesService;
        _auditService = auditService;
    }

    public async System.Threading.Tasks.Task ExportAsync(DoctorRx.Application.DTOs.PrescriptionDetailDto prescription)
    {
        if (prescription == null) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "PDF Document (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            FileName = $"{prescription.PrescriptionNumber}.pdf",
            Title = "Save Prescription as PDF"
        };

        var owner = System.Windows.Application.Current?.MainWindow;
        bool? confirmed = owner != null && owner.IsVisible ? dlg.ShowDialog(owner) : dlg.ShowDialog();
        if (confirmed != true)
        {
            return;
        }

        string refId = $"PDF-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
        try
        {
            var prefs = _preferencesService?.GetPreferences();
            var paperSize = prefs?.PaperKind switch
            {
                PreferredPaperKind.A5 => Printing.PrintPaperSize.A5,
                PreferredPaperKind.Custom => Printing.PrintPaperSize.CustomMillimeters(prefs.CustomWidthMm, prefs.CustomHeightMm),
                _ => Printing.PrintPaperSize.A4
            };
            var margins = prefs?.MarginPreset switch
            {
                PreferredMarginPreset.Narrow => new System.Windows.Thickness(22, 20, 22, 20),
                PreferredMarginPreset.Wide => new System.Windows.Thickness(54, 48, 54, 48),
                _ => Printing.PrintOptions.DefaultMargins
            };

            byte[]? logoBytes = null;
            byte[]? sigBytes = null;
            if (_brandingImageService != null && prescription.DoctorSnapshot != null)
            {
                if (prescription.DoctorSnapshot.LogoImageId.HasValue)
                    logoBytes = await _brandingImageService.GetImageBytesAsync(prescription.DoctorSnapshot.LogoImageId.Value);
                if (prescription.DoctorSnapshot.SignatureImageId.HasValue)
                    sigBytes = await _brandingImageService.GetImageBytesAsync(prescription.DoctorSnapshot.SignatureImageId.Value);
            }

            var adviceLanguage = prefs?.PrintedAdviceLanguage ?? PrintedAdviceLanguage.AsEntered;
            var quickPhrases = _quickPhrasesService != null
                ? await _quickPhrasesService.GetQuickPhrasesAsync()
                : null;

            var doc = Printing.PrescriptionDocumentBuilder.Build(prescription, paperSize, margins, logoBytes, sigBytes, adviceLanguage, quickPhrases);
            await Printing.ImagePdfWriter.ExportFixedDocumentToPdfAsync(
                doc,
                dlg.FileName,
                $"DoctorRx prescription {prescription.PrescriptionNumber}");
            if (_auditService != null)
            {
                await _auditService.RecordAsync("PrescriptionPdfExported", "Prescription", prescription.Id.ToString());
            }
            _dialogService.ShowInformation("PDF Saved", "Prescription PDF saved successfully.");
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Failed to export prescription PDF. ReferenceId: {RefId}", refId);
            _dialogService.ShowError("PDF Export Failed", $"Unable to save the PDF file. Please check the destination folder and try again.\n\nReference ID: {refId}");
        }
    }
}
