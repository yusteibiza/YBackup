using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YBackup.Services;

namespace YBackup.Views;

public sealed class DestinationsPage : UserControl
{
    private readonly TextBox _local = PageFactory.Input("Carpeta local de copias");
    public DestinationsPage()
    {
        _local.Text = Preferences.Get("Destination.Local", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YBackup"));
        var root = new StackPanel { Spacing = 16, MaxWidth = 920, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(PageFactory.Text("Configura el almacenamiento local y conecta tus cuentas de nube. Las credenciales se gestionan mediante los flujos oficiales de autenticación.", 12, false, "TextSecondaryBrush"));
        var local = new StackPanel { Spacing = 13 }; local.Children.Add(PageFactory.Section("Disco local", "Destino disponible en este equipo."));
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        row.Children.Add(_local); var browse = PageFactory.Secondary("Examinar…", Browse_Click); Grid.SetColumn(browse, 1); row.Children.Add(browse);
        local.Children.Add(PageFactory.Field("CARPETA DE COPIAS", row)); local.Children.Add(PageFactory.Primary("Guardar destino", Save_Click));
        root.Children.Add(PageFactory.Card(local));
        root.Children.Add(SyncedFolderCard("Carpeta sincronizada de OneDrive", "El cliente oficial de OneDrive debe estar instalado y mantener esta carpeta sincronizada.", "Destination.OneDrivePath"));
        root.Children.Add(SyncedFolderCard("Carpeta sincronizada de Google Drive", "Google Drive para ordenadores debe estar instalado y sincronizar la carpeta elegida.", "Destination.GoogleDrivePath"));
        root.Children.Add(CloudCard("OneDrive", "Guarda copias en OneDrive con tu cuenta Microsoft.", "\uE753", "BlueBrush", ConnectOneDrive_Click, "Cloud.OneDrive"));
        root.Children.Add(CloudCard("Google Drive", "Almacena tus copias en una carpeta de Google Drive.", "\uE753", "GreenBrush", ConnectDrive_Click, "Cloud.GoogleDrive"));
        Content = root;
    }
    private UIElement SyncedFolderCard(string name, string detail, string preferenceKey)
    {
        var path = PageFactory.Input("Ruta de la carpeta sincronizada", Preferences.Get(preferenceKey, ""));
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        row.Children.Add(path);
        var browse = PageFactory.Secondary("Examinar…", async (_, _) => { var selected = await PageFactory.PickFolderAsync(App.CurrentWindow!); if (selected is not null) path.Text = selected; });
        Grid.SetColumn(browse, 1); row.Children.Add(browse);
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(PageFactory.Section(name, detail));
        panel.Children.Add(row);
        panel.Children.Add(PageFactory.Primary("Guardar carpeta", (_, _) => Preferences.Set(preferenceKey, path.Text.Trim())));
        return PageFactory.Card(panel);
    }
    private UIElement CloudCard(string name, string detail, string glyph, string color, RoutedEventHandler action, string key)
    {
        var grid = new Grid { ColumnSpacing = 14, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(42) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        var icon = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = PageFactory.Brush("SurfaceAltBrush"), Child = new FontIcon { Glyph = glyph, FontSize = 18, Foreground = PageFactory.Brush(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        grid.Children.Add(icon); var text = new StackPanel { Spacing = 4 }; text.Children.Add(PageFactory.Text(name, 14, true)); text.Children.Add(PageFactory.Text(detail, 11, false, "TextSecondaryBrush")); text.Children.Add(PageFactory.Text(Preferences.Get(key, "No conectado"), 10, false, "TextSecondaryBrush")); Grid.SetColumn(text, 1); grid.Children.Add(text);
        var button = PageFactory.Secondary("Conectar cuenta", action); Grid.SetColumn(button, 2); grid.Children.Add(button);
        return PageFactory.Card(grid);
    }
    private async void Browse_Click(object sender, RoutedEventArgs e) { var p = await PageFactory.PickFolderAsync(App.CurrentWindow!); if (p is not null) _local.Text = p; }
    private void Save_Click(object sender, RoutedEventArgs e) { Preferences.Set("Destination.Local", _local.Text.Trim()); }
    private async void ConnectOneDrive_Click(object sender, RoutedEventArgs e) => await ExplainCloudAsync("OneDrive", "Para conectar OneDrive hay que registrar una aplicación Microsoft Entra y configurar el permiso Files.ReadWrite. La app usará autenticación delegada y guardará tokens en Windows.");
    private async void ConnectDrive_Click(object sender, RoutedEventArgs e) => await ExplainCloudAsync("Google Drive", "Para conectar Google Drive hay que configurar OAuth 2.0 y un Client ID en Google Cloud. La app solicitará el permiso drive.file para sus propias copias.");
    private async Task ExplainCloudAsync(string provider, string detail)
    {
        var dialog = new ContentDialog { Title = $"Conectar {provider}", Content = detail, CloseButtonText = "Entendido", XamlRoot = XamlRoot };
        await dialog.ShowAsync();
    }
}
