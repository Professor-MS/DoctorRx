using System.Windows;
using DoctorRx.Presentation.ViewModels;

namespace DoctorRx.Presentation.Views;

public partial class FirstRunWizardWindow : Window
{
    public FirstRunWizardWindow(FirstRunWizardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.WizardCompleted += ok =>
        {
            DialogResult = ok;
            Close();
        };
    }
}
