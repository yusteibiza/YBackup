using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YBackup.Services;

namespace YBackup.Views;

internal sealed class AdditionalDestinationsControl : StackPanel
{
    private readonly Window _window;
    private readonly CheckBox _local = new() { Content = "Guardar también en disco local" };
    private readonly CheckBox _oneDrive = new() { Content = "Guardar también en OneDrive" };
    private readonly CheckBox _googleDrive = new() { Content = "Guardar también en Google Drive" };
    private readonly TextBox _localPath = PageFactory.Input("Carpeta local adicional");
    private readonly StackPanel _localPathPanel = new() { Spacing = 6, Visibility = Visibility.Collapsed };
    private BackupDestinationProvider _primary;

    public AdditionalDestinationsControl(Window window)
    {
        _window = window;
        Spacing = 6;
        _localPath.Text = Preferences.Get("Destination.Local", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YBackup"));
        Children.Add(PageFactory.Text("Crea una copia igual en cualquiera de estos destinos adicionales.", 11, false, "TextSecondaryBrush"));
        Children.Add(_local);
        var localRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        localRow.Children.Add(_localPath);
        var browse = PageFactory.Secondary("Examinar…", BrowseLocal_Click);
        Grid.SetColumn(browse, 1);
        localRow.Children.Add(browse);
        _localPathPanel.Children.Add(localRow);
        Children.Add(_localPathPanel);
        Children.Add(_oneDrive);
        Children.Add(_googleDrive);
        _local.Checked += (_, _) => UpdateLocalVisibility();
        _local.Unchecked += (_, _) => UpdateLocalVisibility();
    }

    public void SetPrimary(BackupDestinationProvider provider)
    {
        _primary = provider;
        SetPrimaryOption(_local, BackupDestinationProvider.Local);
        SetPrimaryOption(_oneDrive, BackupDestinationProvider.OneDrive);
        SetPrimaryOption(_googleDrive, BackupDestinationProvider.GoogleDrive);
        UpdateLocalVisibility();
    }

    public void Load(IReadOnlyList<BackupDestinationTarget>? destinations)
    {
        _local.IsChecked = false;
        _oneDrive.IsChecked = false;
        _googleDrive.IsChecked = false;
        foreach (var target in destinations ?? Array.Empty<BackupDestinationTarget>())
        {
            switch (target.Provider)
            {
                case BackupDestinationProvider.Local:
                    _local.IsChecked = true;
                    if (!string.IsNullOrWhiteSpace(target.Destination)) _localPath.Text = target.Destination;
                    break;
                case BackupDestinationProvider.OneDrive:
                    _oneDrive.IsChecked = true;
                    break;
                case BackupDestinationProvider.GoogleDrive:
                    _googleDrive.IsChecked = true;
                    break;
            }
        }
        UpdateLocalVisibility();
    }

    public IReadOnlyList<BackupDestinationTarget> GetTargets()
    {
        var targets = new List<BackupDestinationTarget>();
        if (_local.IsEnabled && _local.IsChecked == true)
            targets.Add(new(BackupDestinationProvider.Local, _localPath.Text.Trim()));
        if (_oneDrive.IsEnabled && _oneDrive.IsChecked == true)
            targets.Add(new(BackupDestinationProvider.OneDrive));
        if (_googleDrive.IsEnabled && _googleDrive.IsChecked == true)
            targets.Add(new(BackupDestinationProvider.GoogleDrive));
        return targets;
    }

    private void SetPrimaryOption(CheckBox checkBox, BackupDestinationProvider provider)
    {
        checkBox.IsEnabled = provider != _primary;
        if (!checkBox.IsEnabled) checkBox.IsChecked = false;
    }

    private void UpdateLocalVisibility() => _localPathPanel.Visibility = _local.IsEnabled && _local.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private async void BrowseLocal_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = await PageFactory.PickFolderAsync(_window, _localPath.Text);
            if (path is not null) _localPath.Text = path;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await new ContentDialog
            {
                Title = "No se pudo elegir la carpeta",
                Content = ex.Message,
                CloseButtonText = "Cerrar",
                RequestedTheme = MainWindow.ActiveTheme,
                XamlRoot = _window.Content.XamlRoot
            }.PrepareForLanguage().ShowAsync();
        }
    }
}
