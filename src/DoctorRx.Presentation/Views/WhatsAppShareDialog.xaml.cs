using System;
using System.Diagnostics;
using System.Windows;
using DoctorRx.Application.Common;

namespace DoctorRx.Presentation.Views;

public partial class WhatsAppShareDialog : Window
{
    private readonly string _countryCode;
    private string? _sharedPdfPath;

    public string NormalizedPhone { get; private set; } = string.Empty;
    public string RawPhoneInput => PhoneTextBox.Text;
    public bool ShouldSavePhoneToPatient => SaveToPatientCheckBox.IsChecked == true;
    public bool DontShowExplanationAgain => DontShowAgainCheckBox.IsChecked == true;

    public WhatsAppShareDialog(string? initialPhone, string countryCode, bool showFirstUseExplanation, Window? owner = null)
    {
        InitializeComponent();
        _countryCode = countryCode;

        if (owner != null && owner.IsVisible)
        {
            Owner = owner;
        }

        PhoneTextBox.Text = initialPhone ?? string.Empty;
        FirstUsePanel.Visibility = showFirstUseExplanation ? Visibility.Visible : Visibility.Collapsed;
        SaveToPatientCheckBox.IsChecked = false; // Never silently save phone
    }

    public void ShowCompletionCard(string pdfPath, string message, bool isClipboardWarning = false)
    {
        _sharedPdfPath = pdfPath;
        ConfirmPhonePanel.Visibility = Visibility.Collapsed;
        CompletedPanel.Visibility = Visibility.Visible;
        CompletionMessageText.Text = message;

        if (isClipboardWarning)
        {
            StatusCardBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFE, 0xF2, 0xF2));
            StatusCardBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFE, 0xCA, 0xCA));
            CompletionMessageText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x99, 0x1B, 0x1B));
        }
    }

    private void OnContinueClicked(object sender, RoutedEventArgs e)
    {
        if (!PhoneNormalizer.TryNormalize(PhoneTextBox.Text, _countryCode, out string normalized))
        {
            PhoneErrorText.Text = "Please enter a valid WhatsApp phone number (for example, 03001234567).";
            PhoneErrorText.Visibility = Visibility.Visible;
            return;
        }

        PhoneErrorText.Visibility = Visibility.Collapsed;
        NormalizedPhone = normalized;
        DialogResult = true;
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnShowInFolderClicked(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_sharedPdfPath)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{_sharedPdfPath}\"",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore explorer launch errors
        }
    }

    private void OnDoneClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
