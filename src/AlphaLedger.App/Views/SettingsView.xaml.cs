using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.Win32;
using AlphaLedger.App.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using AlphaLedger.App.Localization;
using AlphaLedger.App.ViewModels;

namespace AlphaLedger.App.Views;

public partial class SettingsView : UserControl
{
    private readonly ObservableCollection<BrowserExtensionEntry> _extensions = new();

    public SettingsView()
    {
        InitializeComponent();
        ExtensionsList.ItemsSource = _extensions;
        Loaded += (_, _) => LoadExtensions();
    }

    private void LoadExtensions()
    {
        _extensions.Clear();
        foreach (var extension in BrowserExtensionStore.Load())
            _extensions.Add(extension);
        ExtensionsEmptyText.Visibility = _extensions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddExtension_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Instance.GetString("SettingsExtensionsChooseFolder"),
            Multiselect = false
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;

        if (MessageBox.Show(Window.GetWindow(this),
                LocalizationService.Instance.GetString("SettingsExtensionsTrustWarning"),
                LocalizationService.Instance.GetString("SettingsExtensionsTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        try
        {
            var entry = BrowserExtensionStore.AddFromFolder(dialog.FolderName);
            _extensions.Add(entry);
            SaveExtensions();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this),
                $"{LocalizationService.Instance.GetString("SettingsExtensionsAddFailed")} {ex.Message}",
                LocalizationService.Instance.GetString("SettingsExtensionsTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExtensionEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox checkBox && checkBox.DataContext is BrowserExtensionEntry)
            SaveExtensions();
    }

    private void RemoveExtension_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: BrowserExtensionEntry entry })
            return;

        if (MessageBox.Show(Window.GetWindow(this),
                LocalizationService.Instance.GetString("SettingsExtensionsRemoveConfirm"),
                LocalizationService.Instance.GetString("SettingsExtensionsTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        try
        {
            BrowserExtensionStore.Remove(entry);
            _extensions.Remove(entry);
            SaveExtensions();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this),
                $"Could not remove the extension. {ex.Message}",
                LocalizationService.Instance.GetString("SettingsExtensionsTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveExtensions()
    {
        BrowserExtensionStore.Save(_extensions);
        ExtensionsEmptyText.Visibility = _extensions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel viewModel)
            return;

        await viewModel.ChangePasswordAsync(
            CurrentPasswordBox.Password,
            NewPasswordBox.Password,
            ConfirmNewPasswordBox.Password);
        CurrentPasswordBox.Clear();
        NewPasswordBox.Clear();
        ConfirmNewPasswordBox.Clear();
    }

    private void WhatsAppLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                $"{LocalizationService.Instance.GetString("SettingsWhatsAppOpenFailed")} {ex.Message}",
                LocalizationService.Instance.GetString("SettingsContactTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
