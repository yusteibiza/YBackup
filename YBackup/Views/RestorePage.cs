using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace YBackup.Views;

public sealed class RestorePage : UserControl
{
    private readonly Func<string, string, string?, IReadOnlySet<string>?, Task> _restore;
    private readonly Window _window = App.CurrentWindow ?? throw new InvalidOperationException("No se encontró la ventana principal.");
    private readonly TextBox _archive = PageFactory.Input("Selecciona un ZIP o fichero .backup");
    private readonly TextBox _destination = PageFactory.Input("Selecciona la carpeta de recuperación");
    private readonly CheckBox _selectedOnly = new() { Content = "Restaurar solo los elementos seleccionados" };
    private readonly PasswordBox _password = new() { PlaceholderText = "Contraseña del ZIP (si se cifró)", Style = (Style)Application.Current.Resources["InputStyle"], MinHeight = 38 };
    private readonly Button _restoreButton;
    private readonly TextBlock _status = PageFactory.ProgressText("Selecciona una copia para ver sus opciones de recuperación.");
    private readonly StackPanel _preview = new() { Spacing = 4, MaxHeight = 210 };

    public RestorePage(Func<string, string, string?, IReadOnlySet<string>?, Task> restore)
    {
        _restore = restore;
        var form = new StackPanel { Spacing = 15, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        form.Children.Add(PageFactory.Text("Recupera el contenido de una copia local. Los archivos existentes se conservan; elige una carpeta vacía para evitar conflictos.", 12, false, "TextSecondaryBrush"));
        var archiveRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        archiveRow.Children.Add(_archive); var browseArchive = PageFactory.Secondary("Seleccionar copia…", BrowseArchive_Click); Grid.SetColumn(browseArchive, 1); archiveRow.Children.Add(browseArchive);
        var destinationRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        destinationRow.Children.Add(_destination); var browseDestination = PageFactory.Secondary("Carpeta…", BrowseDestination_Click); Grid.SetColumn(browseDestination, 1); destinationRow.Children.Add(browseDestination);
        var fields = new StackPanel { Spacing = 14 };
        fields.Children.Add(PageFactory.Section("Origen de la recuperación"));
        fields.Children.Add(PageFactory.Field("ARCHIVO DE COPIA", archiveRow));
        fields.Children.Add(PageFactory.Field("DESTINO DE RECUPERACIÓN", destinationRow));
        fields.Children.Add(PageFactory.Field("CONTRASEÑA ZIP", _password));
        fields.Children.Add(_status);
        fields.Children.Add(PageFactory.Text("Archivos incluidos en la copia", 12, true));
        fields.Children.Add(_selectedOnly);
        fields.Children.Add(new ScrollViewer { Content = _preview, MaxHeight = 210, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = PageFactory.Brush("SurfaceAltBrush"), Padding = new Thickness(10) });
        _restoreButton = PageFactory.Primary("Restaurar ahora", Restore_Click); fields.Children.Add(_restoreButton);
        form.Children.Add(PageFactory.Card(fields));
        Content = form;
    }
    private async void BrowseArchive_Click(object sender, RoutedEventArgs e)
    {
        var p = await PageFactory.PickFilesAsync(_window);
        if (p is null) return;
        _archive.Text = p;
        await PreviewAsync();
    }
    private async void BrowseDestination_Click(object sender, RoutedEventArgs e) { var p = await PageFactory.PickFolderAsync(_window); if (p is not null) _destination.Text = p; }
    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_archive.Text) || string.IsNullOrWhiteSpace(_destination.Text)) { _status.Text = "Selecciona el archivo de copia y la carpeta de recuperación."; return; }
        _restoreButton.IsEnabled = false; _status.Text = "Restaurando…";
        try
        {
            if (_archive.Text.EndsWith(".aes.zip", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(_password.Password))
            {
                var dialog = new ContentDialog { Title = "ZIP protegido", Content = _password, PrimaryButtonText = "Continuar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            }
            if (_selectedOnly.IsChecked == true && _preview.Children.OfType<CheckBox>().All(box => box.IsChecked != true)) { _status.Text = "Marca al menos un archivo para restaurar."; return; }
            var selected = _selectedOnly.IsChecked == true ? _preview.Children.OfType<CheckBox>().Where(box => box.IsChecked == true).Select(box => box.Tag?.ToString()).Where(path => path is not null).Cast<string>().ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
            await _restore(_archive.Text, _destination.Text, _password.Password, selected);
            _status.Text = "Proceso finalizado. Consulta el registro para ver los detalles.";
        }
        finally { _restoreButton.IsEnabled = true; }
    }

    private async Task PreviewAsync()
    {
        _preview.Children.Clear();
        try
        {
            var files = await Services.BackupService.ListFilesAsync(_archive.Text, _password.Password);
            foreach (var file in files.Take(100)) _preview.Children.Add(new CheckBox { Content = file, Tag = file, IsChecked = true, FontSize = 10, Foreground = PageFactory.Brush("TextSecondaryBrush") });
            if (files.Count > 100) _preview.Children.Add(PageFactory.Text($"… y {files.Count - 100} archivos más", 10, false, "TextSecondaryBrush"));
            _status.Text = $"{files.Count} archivos listos para restaurar.";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _status.Text = ex.Message;
        }
    }
}
