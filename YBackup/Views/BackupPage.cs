using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YBackup.Services;

namespace YBackup.Views;

public sealed class BackupPage : UserControl
{
    private readonly Func<BackupRequest, Task> _run;
    private readonly Window _window;
    private readonly TextBox _name = PageFactory.Input("Ej. Documentos del equipo");
    private readonly TextBox _source = PageFactory.Input("Selecciona una carpeta o archivo");
    private readonly TextBox _destination = PageFactory.Input("Selecciona dónde guardar la copia");
    private readonly ComboBox _format = PageFactory.Combo("ZIP comprimido", "Sin comprimir");
    private readonly ComboBox _level = PageFactory.Combo("Equilibrado", "Rápido", "Máximo", "Sin compresión");
    private readonly ComboBox _database = PageFactory.Combo("Archivos y carpetas", "SQL Server", "MySQL");
    private readonly TextBox _server = PageFactory.Input("servidor/instancia");
    private readonly TextBox _dbName = PageFactory.Input("Nombre de la base de datos");
    private readonly PasswordBox _password = new() { PlaceholderText = "Contraseña (opcional)", Style = (Style)Application.Current.Resources["InputStyle"], MinHeight = 38 };
    private readonly CheckBox _protect = new() { Content = "Cifrar ZIP con AES-256", IsChecked = false };
    private readonly TextBlock _status = PageFactory.ProgressText();
    private readonly Button _create;

    public BackupPage(Func<BackupRequest, Task> run)
    {
        _run = run;
        _window = App.CurrentWindow ?? throw new InvalidOperationException("No se encontró la ventana principal.");
        var layout = new Grid { ColumnSpacing = 18, MaxWidth = 1050, HorizontalAlignment = HorizontalAlignment.Left };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
        var left = new StackPanel { Spacing = 15 };
        left.Children.Add(PageFactory.Card(BuildSourcesCard(), new Thickness(20)));
        left.Children.Add(PageFactory.Card(BuildDatabaseCard(), new Thickness(20)));
        var right = new StackPanel { Spacing = 15 };
        right.Children.Add(PageFactory.Card(BuildFormatCard(), new Thickness(20)));
        right.Children.Add(PageFactory.Card(BuildDestinationCard(), new Thickness(20)));
        var details = new StackPanel { Spacing = 10 };
        details.Children.Add(PageFactory.Section("Resumen de la copia"));
        details.Children.Add(PageFactory.Text("Los archivos se procesarán localmente antes de guardarse en el destino. El original no se modifica.", 11, false, "TextSecondaryBrush"));
        details.Children.Add(_status);
        _create = PageFactory.Primary("Crear copia ahora", Run_Click);
        details.Children.Add(_create);
        right.Children.Add(PageFactory.Card(details, new Thickness(20)));
        layout.Children.Add(left); Grid.SetColumn(right, 1); layout.Children.Add(right);
        var outer = new StackPanel { Spacing = 10, Padding = new Thickness(0, 2, 0, 20) };
        outer.Children.Add(PageFactory.Text("Configura los orígenes, el formato y el destino de tu nueva copia.", 12, false, "TextSecondaryBrush"));
        outer.Children.Add(layout);
        Content = outer;
        UpdateDatabaseFields();
        _database.SelectionChanged += (_, _) => UpdateDatabaseFields();
        _format.SelectionChanged += (_, _) => { _level.IsEnabled = _format.SelectedIndex == 0; _protect.IsEnabled = _format.SelectedIndex == 0; };
    }

    private UIElement BuildSourcesCard()
    {
        var panel = new StackPanel { Spacing = 13 };
        panel.Children.Add(PageFactory.Section("¿Qué quieres proteger?", "Pon un nombre para identificar esta copia."));
        panel.Children.Add(PageFactory.Field("NOMBRE DE LA COPIA", _name));
        var sourceRow = new Grid { ColumnSpacing = 8 };
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sourceRow.Children.Add(_source);
        var choose = PageFactory.Secondary("Examinar…", BrowseSource_Click); Grid.SetColumn(choose, 1); sourceRow.Children.Add(choose);
        panel.Children.Add(PageFactory.Field("ARCHIVO O CARPETA", sourceRow));
        panel.Children.Add(PageFactory.Text("Puedes crear una copia completa de una carpeta o de un archivo. En modo ZIP se conserva la estructura de carpetas.", 11, false, "TextSecondaryBrush"));
        return panel;
    }

    private UIElement BuildDatabaseCard()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(PageFactory.Section("Base de datos", "Exporta datos de SQL Server o MySQL a un fichero SQL."));
        panel.Children.Add(PageFactory.Field("TIPO DE ORIGEN", _database));
        panel.Children.Add(PageFactory.Field("SERVIDOR / CONEXIÓN", _server));
        panel.Children.Add(PageFactory.Field("BASE DE DATOS", _dbName));
        var hint = PageFactory.Text("Se generará un volcado SQL del contenido de las tablas.", 10, false, "TextSecondaryBrush"); panel.Children.Add(hint);
        return panel;
    }

    private UIElement BuildFormatCard()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(PageFactory.Section("Formato y compresión"));
        panel.Children.Add(PageFactory.Field("FORMATO", _format));
        panel.Children.Add(PageFactory.Field("NIVEL DE COMPRESIÓN", _level));
        panel.Children.Add(_protect);
        panel.Children.Add(_password);
        panel.Children.Add(PageFactory.Text("La contraseña protege y cifra las entradas del ZIP con AES-256. Guárdala: no puede recuperarse.", 10, false, "TextSecondaryBrush"));
        return panel;
    }

    private UIElement BuildDestinationCard()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(PageFactory.Section("Destino", "Elige el almacenamiento de esta copia."));
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(_destination);
        var choose = PageFactory.Secondary("Carpeta…", BrowseDestination_Click); Grid.SetColumn(choose, 1); row.Children.Add(choose);
        panel.Children.Add(PageFactory.Field("CARPETA LOCAL", row));
        var providers = new ComboBox { Style = (Style)Application.Current.Resources["ComboStyle"], MinHeight = 38 };
        providers.Items.Add("Disco local"); providers.Items.Add("Carpeta sincronizada OneDrive"); providers.Items.Add("Carpeta sincronizada Google Drive"); providers.SelectedIndex = 0;
        providers.SelectionChanged += (_, _) =>
        {
            var preference = providers.SelectedIndex switch { 1 => "Destination.OneDrivePath", 2 => "Destination.GoogleDrivePath", _ => null };
            _destination.Text = preference is null ? _destination.Text : Preferences.Get(preference, "");
            if (providers.SelectedIndex > 0 && string.IsNullOrWhiteSpace(_destination.Text)) _status.Text = "Configura la carpeta sincronizada en Destinos antes de crear la copia.";
        };
        panel.Children.Add(PageFactory.Field("TIPO DE DESTINO", providers));
        panel.Children.Add(PageFactory.Text("Los destinos en la nube aparecen después de conectar y autorizar tu cuenta.", 10, false, "TextSecondaryBrush"));
        return panel;
    }

    private void UpdateDatabaseFields()
    {
        var databaseSelected = _database.SelectedIndex > 0;
        _source.IsEnabled = !databaseSelected;
        _server.IsEnabled = databaseSelected;
        _dbName.IsEnabled = databaseSelected;
        if (_database.SelectedIndex == 1) { _server.PlaceholderText = "Servidor; usuario; contraseña"; }
        if (_database.SelectedIndex == 2) { _server.PlaceholderText = "Servidor=localhost;User ID=...;Password=..."; }
    }

    private async void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        var path = await PageFactory.PickFolderAsync(_window) ?? await PageFactory.PickFilesAsync(_window);
        if (path is not null) _source.Text = path;
    }

    private async void BrowseDestination_Click(object sender, RoutedEventArgs e)
    {
        var path = await PageFactory.PickFolderAsync(_window);
        if (path is not null) _destination.Text = path;
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_name.Text) || string.IsNullOrWhiteSpace(_destination.Text)) { _status.Text = "Indica un nombre y una carpeta de destino."; return; }
        var db = _database.SelectedIndex switch { 1 => DatabaseEngine.SqlServer, 2 => DatabaseEngine.MySql, _ => DatabaseEngine.None };
        var sources = db == DatabaseEngine.None && !string.IsNullOrWhiteSpace(_source.Text) ? new[] { _source.Text.Trim() } : Array.Empty<string>();
        if (db == DatabaseEngine.None && sources.Length == 0) { _status.Text = "Selecciona un archivo o carpeta para proteger."; return; }
        var connectionString = db switch
        {
            DatabaseEngine.SqlServer => _server.Text.Contains('=') ? _server.Text : $"Server={_server.Text};Initial Catalog={_dbName.Text};Integrated Security=True;TrustServerCertificate=True",
            DatabaseEngine.MySql => _server.Text,
            _ => null
        };
        if (db != DatabaseEngine.None && (string.IsNullOrWhiteSpace(_server.Text) || string.IsNullOrWhiteSpace(_dbName.Text))) { _status.Text = "Indica el servidor y el nombre de la base de datos."; return; }
        var protectedZip = _protect.IsChecked == true && _format.SelectedIndex == 0;
        if (protectedZip && _password.Password.Length < 8) { _status.Text = "Usa una contraseña de al menos 8 caracteres para proteger el ZIP."; return; }
        var level = _level.SelectedIndex switch { 1 => CompressionLevel.Fast, 2 => CompressionLevel.Maximum, 3 => CompressionLevel.Store, _ => CompressionLevel.Balanced };
        var request = new BackupRequest(_name.Text.Trim(), sources, _destination.Text.Trim(), _format.SelectedIndex == 0 ? CompressionKind.Zip : CompressionKind.None, level, protectedZip ? _password.Password : null, db, connectionString, _dbName.Text.Trim(), db == DatabaseEngine.None ? _source.Text.Trim() : null);
        _create.IsEnabled = false; _status.Text = "Creando la copia…";
        try { await _run(request); _status.Text = "Proceso finalizado. Consulta el registro para ver los detalles."; }
        finally { _create.IsEnabled = true; }
    }
}
