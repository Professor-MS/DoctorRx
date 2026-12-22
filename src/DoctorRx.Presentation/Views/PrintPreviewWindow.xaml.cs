using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Presentation.Printing;
using DoctorRx.Presentation.Services;
using Microsoft.Win32;
using Serilog;

namespace DoctorRx.Presentation.Views;

public partial class PrintPreviewWindow : Window
{
    private double _currentZoom = 1.0;
    private readonly PrescriptionDetailDto? _prescription;
    private readonly IPrintManager _printManager;
    private readonly IAppPreferencesService? _preferencesService;
    private readonly IBrandingImageService? _brandingImageService;
    private readonly IWhatsAppShareService? _whatsAppShareService;
    private readonly IQuickPhrasesService? _quickPhrasesService;
    private readonly IAuditService? _auditService;
    private IReadOnlyList<string>? _savedQuickPhrases;
    private byte[]? _logoBytes;
    private byte[]? _signatureBytes;
    private FixedDocument? _currentDocument;
    private Border _firstPageContainer = new() { Width = A4Width, Height = A4Height };

    public const double A4Width = 210.0 * 96.0 / 25.4;
    public const double A4Height = 297.0 * 96.0 / 25.4;
    public const double A5Width = 148.0 * 96.0 / 25.4;
    public const double A5Height = 210.0 * 96.0 / 25.4;

    public bool IsA5Selected => PaperSizeSelector?.SelectedIndex == 1;
    public Border PaperContainerElement => _firstPageContainer;
    public Border PrinterFallbackBannerElement => PrinterFallbackBanner;
    public TextBlock PrinterFallbackTextElement => PrinterFallbackText;
    public ComboBox PaperSizeSelectorElement => PaperSizeSelector;
    public double CurrentZoom => _currentZoom;
    public int PageCount => _currentDocument?.Pages.Count ?? 0;

    public PrintPreviewWindow(
        PrescriptionDetailDto? prescription,
        Window? owner = null,
        IPrintManager? printManager = null,
        IAppPreferencesService? preferencesService = null,
        IBrandingImageService? brandingImageService = null,
        IWhatsAppShareService? whatsAppShareService = null,
        IQuickPhrasesService? quickPhrasesService = null,
        IAuditService? auditService = null)
    {
        InitializeComponent();
        _prescription = prescription;
        _printManager = printManager ?? new PrintManager();
        _preferencesService = preferencesService;
        _quickPhrasesService = quickPhrasesService;
        _auditService = auditService;
        _brandingImageService = brandingImageService;
        _whatsAppShareService = whatsAppShareService;

        ConfigureOwner(owner);
        ApplySavedPreferences();
        PopulatePrinters();
        ConfigureWhatsAppButtonState();
        LoadBrandingImagesAndBuild();

        Loaded += (_, _) => FitWidth();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    private void ConfigureOwner(Window? owner)
    {
        Window? potentialOwner = owner;
        if (potentialOwner == null && System.Windows.Application.Current != null && System.Windows.Application.Current.Dispatcher.CheckAccess())
        {
            potentialOwner = System.Windows.Application.Current.MainWindow;
        }

        if (potentialOwner != null && potentialOwner.Dispatcher.CheckAccess() && potentialOwner.IsVisible)
        {
            try
            {
                Owner = potentialOwner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                MaxWidth = Math.Max(820, potentialOwner.ActualWidth * 0.95);
                MaxHeight = Math.Max(520, potentialOwner.ActualHeight * 0.95);
            }
            catch
            {
                // Fallback to center screen if owner cannot be assigned
            }
        }
    }

    private void ApplySavedPreferences()
    {
        var prefs = _preferencesService?.GetPreferences();
        if (prefs == null) return;

        if (PaperSizeSelector != null)
        {
            PaperSizeSelector.SelectedIndex = prefs.PaperKind switch
            {
                PreferredPaperKind.A5 => 1,
                PreferredPaperKind.Custom => 2,
                _ => 0
            };
        }

        if (CustomWidthMmBox != null) CustomWidthMmBox.Text = prefs.CustomWidthMm.ToString("0.##", CultureInfo.InvariantCulture);
        if (CustomHeightMmBox != null) CustomHeightMmBox.Text = prefs.CustomHeightMm.ToString("0.##", CultureInfo.InvariantCulture);
        if (CustomSizePanel != null)
        {
            CustomSizePanel.Visibility = prefs.PaperKind == PreferredPaperKind.Custom ? Visibility.Visible : Visibility.Collapsed;
        }

        if (MarginsSelector != null)
        {
            MarginsSelector.SelectedIndex = prefs.MarginPreset switch
            {
                PreferredMarginPreset.Narrow => 1,
                PreferredMarginPreset.Wide => 2,
                _ => 0
            };
        }

        if (CopiesSelector != null)
        {
            CopiesSelector.SelectedIndex = Math.Clamp(prefs.DefaultCopies - 1, 0, CopiesSelector.Items.Count - 1);
        }
    }

    private async void LoadBrandingImagesAndBuild()
    {
        if (_prescription?.DoctorSnapshot != null && _brandingImageService != null)
        {
            try
            {
                if (_prescription.DoctorSnapshot.LogoImageId.HasValue)
                    _logoBytes = await _brandingImageService.GetImageBytesAsync(_prescription.DoctorSnapshot.LogoImageId.Value);
                if (_prescription.DoctorSnapshot.SignatureImageId.HasValue)
                    _signatureBytes = await _brandingImageService.GetImageBytesAsync(_prescription.DoctorSnapshot.SignatureImageId.Value);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not load branding images for prescription preview.");
            }
        }

        RebuildDocument();
        FitWidth();
    }

    private void PopulatePrinters()
    {
        if (PrinterSelector == null) return;
        PrinterSelector.Items.Clear();
        PrinterSelector.Items.Add(new ComboBoxItem { Content = "System Print Dialog...", Tag = string.Empty });

        var available = _printManager.GetAvailablePrinters();
        var defaultPrinter = _printManager.GetDefaultPrinterName();
        var preferredPrinter = _preferencesService?.GetPreferences().DefaultPrinterName;

        int selectedIdx = 0;
        int defaultIdx = 0;
        bool preferredFound = string.IsNullOrWhiteSpace(preferredPrinter);

        foreach (var printer in available)
        {
            int idx = PrinterSelector.Items.Count;
            PrinterSelector.Items.Add(new ComboBoxItem { Content = printer, Tag = printer });
            if (!string.IsNullOrEmpty(defaultPrinter) && string.Equals(printer, defaultPrinter, StringComparison.OrdinalIgnoreCase))
            {
                defaultIdx = idx;
            }
            if (!string.IsNullOrWhiteSpace(preferredPrinter) && string.Equals(printer, preferredPrinter, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = idx;
                preferredFound = true;
            }
        }

        if (!preferredFound)
        {
            selectedIdx = defaultIdx;
            if (PrinterFallbackBanner != null && PrinterFallbackText != null)
            {
                PrinterFallbackText.Text = $"Saved printer '{preferredPrinter}' is not available. Falling back to {(string.IsNullOrEmpty(defaultPrinter) ? "system print dialog" : $"Windows default printer '{defaultPrinter}'")}.";
                PrinterFallbackBanner.Visibility = Visibility.Visible;
            }
        }
        else if (selectedIdx == 0 && defaultIdx > 0)
        {
            selectedIdx = defaultIdx;
        }

        PrinterSelector.SelectedIndex = selectedIdx;
    }

    private PrintPaperSize GetSelectedPaperSize()
    {
        if (PaperSizeSelector?.SelectedIndex == 1)
        {
            return PrintPaperSize.A5;
        }
        if (PaperSizeSelector?.SelectedIndex == 2)
        {
            if (double.TryParse(CustomWidthMmBox?.Text, out double wMm) &&
                double.TryParse(CustomHeightMmBox?.Text, out double hMm) &&
                wMm >= 80 && wMm <= 400 && hMm >= 100 && hMm <= 600)
            {
                return PrintPaperSize.CustomMillimeters(wMm, hMm);
            }
        }
        return PrintPaperSize.A4;
    }

    private Thickness GetSelectedMargins()
    {
        return MarginsSelector?.SelectedIndex switch
        {
            1 => new Thickness(22, 20, 22, 20), // Narrow
            2 => new Thickness(54, 48, 54, 48), // Wide
            _ => PrintOptions.DefaultMargins    // Normal
        };
    }

    private int GetSelectedCopies()
    {
        if (CopiesSelector?.SelectedItem is ComboBoxItem item && int.TryParse(item.Content?.ToString(), out int copies))
        {
            return Math.Clamp(copies, 1, 99);
        }
        return 1;
    }

    private string? GetSelectedPrinterName()
    {
        if (PrinterSelector?.SelectedItem is ComboBoxItem item && item.Tag is string name && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }
        return null;
    }

    private void RebuildDocument()
    {
        if (PagesHostPanel == null) return;

        var paperSize = GetSelectedPaperSize();
        var margins = GetSelectedMargins();
        PagesHostPanel.Children.Clear();

        if (_prescription == null)
        {
            _currentDocument = null;
            _firstPageContainer = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Width = paperSize.WidthWpf,
                Height = paperSize.HeightWpf
            };
            PagesHostPanel.Children.Add(_firstPageContainer);
            return;
        }

        _currentDocument = BuildCurrentDocument(paperSize, margins);

        for (int i = 0; i < _currentDocument.Pages.Count; i++)
        {
            var pageContent = _currentDocument.Pages[i];
            var fixedPage = pageContent.Child;

            var pageBorder = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Width = paperSize.WidthWpf,
                Height = paperSize.HeightWpf,
                Margin = new Thickness(0, 0, 0, i < _currentDocument.Pages.Count - 1 ? 20 : 0),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 16,
                    Direction = 270,
                    ShadowDepth = 4,
                    Opacity = 0.25,
                    Color = Colors.Black
                }
            };

            // Detach FixedPage from PageContent for visual preview or render via DocumentPageView
            var pageView = new System.Windows.Controls.Primitives.DocumentPageView
            {
                DocumentPaginator = _currentDocument.DocumentPaginator,
                PageNumber = i,
                Width = paperSize.WidthWpf,
                Height = paperSize.HeightWpf
            };
            pageBorder.Child = pageView;

            if (i == 0)
            {
                _firstPageContainer = pageBorder;
            }

            PagesHostPanel.Children.Add(pageBorder);
        }
    }

    private void SetZoom(double zoom)
    {
        _currentZoom = Math.Clamp(zoom, 0.4, 2.5);
        DocumentScaleTransform.ScaleX = _currentZoom;
        DocumentScaleTransform.ScaleY = _currentZoom;
    }

    private void FitWidth()
    {
        if (DocumentScrollViewer != null && DocumentScrollViewer.ActualWidth > 80 && _firstPageContainer.Width > 0)
        {
            var targetScale = (DocumentScrollViewer.ActualWidth - 64) / _firstPageContainer.Width;
            SetZoom(targetScale);
        }
    }

    private void ZoomToFit()
    {
        if (DocumentScrollViewer != null && DocumentScrollViewer.ActualWidth > 80 && DocumentScrollViewer.ActualHeight > 80 && _firstPageContainer.Height > 0)
        {
            var scaleX = (DocumentScrollViewer.ActualWidth - 64) / _firstPageContainer.Width;
            var scaleY = (DocumentScrollViewer.ActualHeight - 64) / _firstPageContainer.Height;
            SetZoom(Math.Min(scaleX, scaleY));
        }
    }

    public void TriggerFitWidth() => FitWidth();
    public void TriggerZoomToFit() => ZoomToFit();

    private void OnLayoutOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PagesHostPanel == null || DocumentScrollViewer == null) return;
        if (CustomSizePanel != null)
        {
            CustomSizePanel.Visibility = PaperSizeSelector?.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        }
        RebuildDocument();
        FitWidth();
    }

    private void OnCustomSizeChanged(object sender, RoutedEventArgs e)
    {
        RebuildDocument();
        FitWidth();
    }

    private void OnFitWidthClicked(object sender, RoutedEventArgs e) => FitWidth();
    private void OnZoomToFitClicked(object sender, RoutedEventArgs e) => ZoomToFit();
    private void OnZoomInClicked(object sender, RoutedEventArgs e) => SetZoom(_currentZoom + 0.15);
    private void OnZoomOutClicked(object sender, RoutedEventArgs e) => SetZoom(_currentZoom - 0.15);
    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private FixedDocument BuildCurrentDocument(PrintPaperSize paperSize, Thickness margins)
    {
        var adviceLang = _preferencesService?.GetPreferences().PrintedAdviceLanguage ?? PrintedAdviceLanguage.AsEntered;
        if (_savedQuickPhrases == null && _quickPhrasesService != null)
        {
            _savedQuickPhrases = _quickPhrasesService.GetQuickPhrasesAsync().GetAwaiter().GetResult();
        }
        return PrescriptionDocumentBuilder.Build(
            _prescription!,
            paperSize,
            margins,
            _logoBytes,
            _signatureBytes,
            adviceLang,
            _savedQuickPhrases);
    }

    private void OnPrintClicked(object sender, RoutedEventArgs e)
    {
        if (_prescription == null) return;

        var paperSize = GetSelectedPaperSize();
        var margins = GetSelectedMargins();
        var doc = BuildCurrentDocument(paperSize, margins);
        var options = new PrintOptions(
            PaperSize: paperSize,
            Margins: margins,
            Copies: GetSelectedCopies(),
            PrinterName: GetSelectedPrinterName());

        while (true)
        {
            var result = _printManager.PrintDocument(doc, $"Prescription - {_prescription.PrescriptionNumber}", options);
            if (result.Status == PrintResultStatus.Success)
            {
                if (_auditService != null)
                {
                    _ = _auditService.RecordAsync("PrescriptionPrinted", "Prescription", _prescription.Id.ToString());
                }
                break;
            }
            if (result.Status == PrintResultStatus.Cancelled)
            {
                break;
            }

            string friendlyMsg = $"{result.UserFriendlyMessage ?? "Printer unavailable. Please check the printer connection and try again."}\n\nReference ID: {result.ErrorReferenceId}";
            bool retry = CustomDialogWindow.ShowRetryError(this, friendlyMsg, "Printer Unavailable");
            if (!retry)
            {
                break;
            }
        }
    }

    private async void OnSavePdfClicked(object sender, RoutedEventArgs e)
    {
        if (_prescription == null) return;

        var dlg = new SaveFileDialog
        {
            Filter = "PDF Document (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            FileName = $"{_prescription.PrescriptionNumber}.pdf",
            Title = "Save Prescription as PDF"
        };

        if (dlg.ShowDialog(this) != true)
        {
            return;
        }

        string refId = $"PDF-ERR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
        try
        {
            SavePdfButton.IsEnabled = false;
            PrintButton.IsEnabled = false;
            PdfProgressBar.Value = 0;
            PdfProgressText.Text = "Rendering PDF (300 DPI)...";
            PdfProgressPanel.Visibility = Visibility.Visible;

            var paperSize = GetSelectedPaperSize();
            var margins = GetSelectedMargins();
            var doc = BuildCurrentDocument(paperSize, margins);
            var progress = new Progress<int>(p => PdfProgressBar.Value = p);

            await ImagePdfWriter.ExportFixedDocumentToPdfAsync(
                doc,
                dlg.FileName,
                $"DoctorRx prescription {_prescription.PrescriptionNumber}",
                progress);

            if (_auditService != null)
            {
                await _auditService.RecordAsync("PrescriptionPdfExported", "Prescription", _prescription.Id.ToString());
            }

            CustomDialogWindow.ShowInfo(this, "Prescription PDF saved successfully.", "PDF Saved");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to export prescription PDF. ReferenceId: {RefId}", refId);
            CustomDialogWindow.ShowError(this, $"Unable to save the PDF file. Please check the destination folder and try again.\n\nReference ID: {refId}", "PDF Export Failed");
        }
        finally
        {
            PdfProgressPanel.Visibility = Visibility.Collapsed;
            SavePdfButton.IsEnabled = true;
            PrintButton.IsEnabled = true;
        }
    }

    private void ConfigureWhatsAppButtonState()
    {
        if (ShareWhatsAppButton == null) return;
        if (_prescription == null)
        {
            ShareWhatsAppButton.IsEnabled = false;
            return;
        }

        bool canShare = _prescription.Status == Domain.Enums.PrescriptionStatus.Finalized ||
                        _prescription.Status == Domain.Enums.PrescriptionStatus.Superseded;
        ShareWhatsAppButton.IsEnabled = canShare && _whatsAppShareService != null;
        if (!canShare)
        {
            ShareWhatsAppButton.ToolTip = _prescription.Status == Domain.Enums.PrescriptionStatus.Cancelled
                ? "Cancelled prescriptions cannot be shared on WhatsApp."
                : "Finalize the prescription before sharing on WhatsApp.";
        }
    }

    private async void OnShareWhatsAppClicked(object sender, RoutedEventArgs e)
    {
        if (_prescription == null || _whatsAppShareService == null) return;
        await _whatsAppShareService.SharePrescriptionAsync(_prescription, this);
    }
}
