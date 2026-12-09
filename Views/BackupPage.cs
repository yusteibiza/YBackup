using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YBackup.Services;

namespace YBackup.Views;

public sealed class BackupPage : UserControl
{
    private readonly Func<BackupRequest, Action<string>, Task> _run;
    private readonly Window _window;
    private readonly AdditionalDestinationsControl _additionalDestinations;
    private readonly TextBox _name = PageFactory.Input("Ej. Documentos del equipo");
    private readonly TextBox _source = PageFactory.Input("Selecciona una carpeta o archivo");
    private readonly List<string> _sources = [];
    private readonly Dictionary<string, bool> _recursiveSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectedSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel _sourceItems = new() { Spacing = 5 };
    private readonly TextBlock _sourceCount = PageFactory.Text("No hay orígenes añadidos.", 10, false, "TextSecondaryBrush");
    private Button _removeSelectedSources = null!;
    private Button _removeAllSources = null!;
    private Button _addSource = null!;
    private Button _chooseSourceFolder = null!;
    private Button _chooseSourceFile = null!;
    private readonly TextBox _destination = PageFactory.Input("Selecciona dónde guardar la copia");
    private readonly ComboBox _destinationProvider = PageFactory.Combo("Disco local", "OneDrive (OAuth directo)", "Google Drive (OAuth directo)");
    private readonly StackPanel _localDestinationPanel = new() { Spacing = 8 };
    private readonly TextBlock _cloudDestinationStatus = PageFactory.Text("", 11, false, "TextSecondaryBrush");
    private readonly ComboBox _format = PageFactory.Combo("ZIP comprimido", "Sin comprimir");
    private readonly ComboBox _level = PageFactory.Combo("Equilibrado", "Rápido", "Máximo", "Sin compresión");
    private readonly ComboBox _database = PageFactory.Combo("Archivos y carpetas", "SQL Server", "MySQL"); // retained for legacy helper compatibility
    private readonly DatabaseSourcePicker _sqlServerPicker;
    private readonly DatabaseSourcePicker _mySqlPicker;
    private readonly TextBox _server = PageFactory.Input("servidor/instancia");
    private readonly ComboBox _sqlAuthentication = PageFactory.Combo("Autenticación de Windows", "Autenticación de SQL Server");
    private readonly TextBox _sqlUser = PageFactory.Input("Usuario de SQL Server");
    private readonly PasswordBox _sqlPassword = new() { PlaceholderText = "Contraseña de SQL Server" };
    private readonly StackPanel _databaseChoices = new() { Spacing = 2 };
    private readonly TextBlock _databaseSelectionHint = PageFactory.Text("Carga las bases disponibles y selecciona una o varias.", 10, false, "TextSecondaryBrush");
    private Button _loadDatabases = null!;
    private TextBlock _databaseHint = null!;
    private FrameworkElement _connectionField = null!;
    private FrameworkElement _sqlAuthenticationField = null!;
    private FrameworkElement _sqlUserField = null!;
    private FrameworkElement _sqlPasswordField = null!;
    private FrameworkElement _databaseNameField = null!;
    private FrameworkElement _databaseCard = null!;
    private ScrollViewer _databaseContentScroll = null!;
    private readonly PasswordBox _password = new() { PlaceholderText = "Contraseña (opcional)" };
    private readonly CheckBox _protect = new() { Content = "Cifrar ZIP con AES-256", IsChecked = false };
    private readonly TextBlock _status = PageFactory.ProgressText();
    private readonly Button _create;

    public BackupPage(Func<BackupRequest, Action<string>, Task> run)
    {
        _run = run;
        _window = App.CurrentWindow ?? throw new InvalidOperationException("No se encontró la ventana principal.");
        _additionalDestinations = new AdditionalDestinationsControl(_window);
        _sqlServerPicker = new DatabaseSourcePicker(DatabaseEngine.SqlServer, () => { UpdateDatabaseFields(); UpdateDestinationFields(); });
        _mySqlPicker = new DatabaseSourcePicker(DatabaseEngine.MySql, () => { UpdateDatabaseFields(); UpdateDestinationFields(); });
        _destination.Text = Preferences.Get("Destination.Local", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YBackup"));
        var layout = new Grid { ColumnSpacing = 18, HorizontalAlignment = HorizontalAlignment.Stretch };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.08, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Use independent vertical stacks for the two columns. Sharing grid
        // rows across cards of very different heights was creating black gaps
        // in the left column and pushing the database heading down.
        var left = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Top };
        var sourceCard = PageFactory.Card(BuildSourcesCard(), new Thickness(20));
        left.Children.Add(sourceCard);
        var sourceListCard = PageFactory.Card(BuildSourceListCard(), new Thickness(16));
        left.Children.Add(sourceListCard);

        // The database card fills only the remaining height of the right
        // column. Its contents scroll inside the card, keeping its bottom
        // aligned with the summary without inserting blank space above it.
        _databaseContentScroll = new ScrollViewer
        {
            Content = BuildDatabaseCard(),
            Height = 240,
            Padding = new Thickness(0, 0, 16, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled
        };
        ScrollWheelSupport.Attach(_databaseContentScroll);
        _databaseCard = PageFactory.Card(_databaseContentScroll, new Thickness(20));
        left.Children.Add(_databaseCard);
        layout.Children.Add(left);

        var right = new StackPanel { Spacing = 15, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(PageFactory.Card(BuildFormatCard(), new Thickness(20)));
        var destinationCard = PageFactory.Card(BuildDestinationCard(), new Thickness(20));
        right.Children.Add(destinationCard);
        var details = new StackPanel { Spacing = 10 };
        details.Children.Add(PageFactory.Section("Resumen de la copia"));
        details.Children.Add(PageFactory.Text("Los archivos se procesarán localmente antes de guardarse en el destino. El original no se modifica.", 11, false, "TextSecondaryBrush"));
        details.Children.Add(_status);
        _create = PageFactory.Primary("Crear copia ahora", Run_Click);
        details.Children.Add(_create);
        var summaryCard = PageFactory.Card(details, new Thickness(20));
        right.Children.Add(summaryCard);
        right.Loaded += (_, _) => MatchDatabaseCardHeightToRightColumn(right, sourceCard, sourceListCard);
        right.SizeChanged += (_, _) => MatchDatabaseCardHeightToRightColumn(right, sourceCard, sourceListCard);
        sourceCard.SizeChanged += (_, _) => MatchDatabaseCardHeightToRightColumn(right, sourceCard, sourceListCard);
        sourceListCard.SizeChanged += (_, _) => MatchDatabaseCardHeightToRightColumn(right, sourceCard, sourceListCard);
        Grid.SetColumn(right, 1);
        layout.Children.Add(right);
        layout.Loaded += (_, _) => MatchDatabaseCardHeightToRightColumn(right, sourceCard, sourceListCard);
        var outer = new StackPanel { Spacing = 10, Padding = new Thickness(0, 2, 0, 20) };
        outer.Children.Add(PageFactory.Text("Configura los orígenes, el formato y el destino de tu nueva copia.", 12, false, "TextSecondaryBrush"));
        outer.Children.Add(layout);
        Content = outer;
        UpdateDatabaseFields();
        UpdateDatabaseFields();
        _format.SelectionChanged += (_, _) => { _level.IsEnabled = _format.SelectedIndex == 0; UpdateZipEncryptionFields(); };
        _protect.Checked += (_, _) => UpdateZipEncryptionFields();
        _protect.Unchecked += (_, _) => UpdateZipEncryptionFields();
        UpdateZipEncryptionFields();
    }

    private void MatchDatabaseCardHeightToRightColumn(FrameworkElement rightColumn, FrameworkElement sourceCard, FrameworkElement sourceListCard)
    {
        if (rightColumn.ActualHeight <= 0 || sourceCard.ActualHeight <= 0 || sourceListCard.ActualHeight <= 0) return;

        // The left stack has two 12-DIP gaps before this card. PageFactory.Card
        // adds 20 DIPs of padding and a 1-DIP border on each side.
        const double cardInsets = 42;
        const double leftStackGaps = 24;
        var viewportHeight = Math.Max(168, rightColumn.ActualHeight - sourceCard.ActualHeight - sourceListCard.ActualHeight - leftStackGaps - cardInsets);
        if (double.IsNaN(_databaseContentScroll.Height) || Math.Abs(_databaseContentScroll.Height - viewportHeight) > 1)
            _databaseContentScroll.Height = viewportHeight;
    }

    private UIElement BuildSourcesCard()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(PageFactory.Section("¿Qué quieres proteger?", "Pon un nombre para identificar esta copia."));
        panel.Children.Add(PageFactory.Field("NOMBRE DE LA COPIA", _name));
        var sourceRow = new Grid { ColumnSpacing = 8 };
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sourceRow.Children.Add(_source);
        _chooseSourceFolder = PageFactory.Secondary("Carpeta…", BrowseSourceFolder_Click); Grid.SetColumn(_chooseSourceFolder, 1); sourceRow.Children.Add(_chooseSourceFolder);
        _chooseSourceFile = PageFactory.Secondary("Archivos…", BrowseSourceFile_Click); Grid.SetColumn(_chooseSourceFile, 2); sourceRow.Children.Add(_chooseSourceFile);
        _addSource = PageFactory.Secondary("Añadir", AddTypedSource_Click); Grid.SetColumn(_addSource, 3); sourceRow.Children.Add(_addSource);
        panel.Children.Add(PageFactory.Field("ARCHIVO O CARPETA", sourceRow));
        panel.Children.Add(PageFactory.Text("Añade varios archivos y carpetas. En modo ZIP se conserva la estructura de cada carpeta.", 11, false, "TextSecondaryBrush"));
        return panel;
    }

    private UIElement BuildSourceListCard()
    {
        var panel = new Grid { RowSpacing = 8, VerticalAlignment = VerticalAlignment.Stretch };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var heading = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        var title = new StackPanel { Spacing = 5 };
        title.Children.Add(PageFactory.Text("Archivos y carpetas añadidos", 17, true));
        title.Children.Add(_sourceCount);
        heading.Children.Add(title);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        _removeSelectedSources = PageFactory.Secondary("Quitar seleccionados", RemoveSelectedSources_Click);
        _removeAllSources = PageFactory.Secondary("Quitar todos", RemoveAllSources_Click);
        _removeSelectedSources.IsEnabled = false;
        _removeAllSources.IsEnabled = false;
        actions.Children.Add(_removeSelectedSources);
        actions.Children.Add(_removeAllSources);
        Grid.SetColumn(actions, 1);
        heading.Children.Add(actions);
        panel.Children.Add(heading);
        var sourceScroll = new ScrollViewer
        {
            Content = _sourceItems,
            // Keep the source list compact so more of the database form is
            // visible. Two complete rows remain visible; additional sources
            // scroll inside this area without covering neighboring controls.
            Height = 96,
            MinHeight = 96,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled
        };
        ScrollWheelSupport.Attach(sourceScroll);
        var listSurface = new Border
        {
            Background = PageFactory.Brush("SurfaceAltBrush"),
            BorderBrush = PageFactory.Brush("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8),
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = sourceScroll
        };
        Grid.SetRow(listSurface, 1);
        panel.Children.Add(listSurface);
        return panel;
    }

    private UIElement BuildDatabaseCard()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(PageFactory.Section("Bases de datos", "Configura SQL Server, MySQL / MariaDB o ambos. Marca una o varias bases de cada servidor; también puedes añadir archivos en el panel de orígenes."));
        // Keep both provider forms stacked at full width. Each picker owns an
        // inner scroll viewer for its database results, so long lists don't
        // push the rest of the page or overlap adjacent controls.
        panel.Children.Add(_sqlServerPicker);
        panel.Children.Add(_mySqlPicker);
        return panel;
    }

    private UIElement BuildFormatCard()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(PageFactory.Section("Formato y compresión"));
        var compressionRow = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        compressionRow.Children.Add(PageFactory.Field("FORMATO", _format));
        var levelField = PageFactory.Field("NIVEL DE COMPRESIÓN", _level);
        Grid.SetColumn(levelField, 1);
        compressionRow.Children.Add(levelField);
        panel.Children.Add(compressionRow);
        var encryptionRow = new Grid { ColumnSpacing = 12, VerticalAlignment = VerticalAlignment.Center, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        encryptionRow.Children.Add(_protect);
        Grid.SetColumn(_password, 1);
        encryptionRow.Children.Add(_password);
        panel.Children.Add(encryptionRow);
        panel.Children.Add(PageFactory.Text("La contraseña protege y cifra las entradas del ZIP con AES-256. Guárdala: no puede recuperarse.", 10, false, "TextSecondaryBrush"));
        return panel;
    }

    private UIElement BuildDestinationCard()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(PageFactory.Section("Destinos", "Elige el destino principal y, si quieres, otros sitios donde guardar la misma copia."));
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(_destination);
        var choose = PageFactory.Secondary("Carpeta…", BrowseDestination_Click); Grid.SetColumn(choose, 1); row.Children.Add(choose);
        _localDestinationPanel.Children.Add(PageFactory.Field("CARPETA LOCAL", row));
        panel.Children.Add(PageFactory.Field("DESTINO PRINCIPAL", _destinationProvider));
        panel.Children.Add(_localDestinationPanel);
        panel.Children.Add(PageFactory.Field("DESTINOS ADICIONALES", _additionalDestinations));
        panel.Children.Add(PageFactory.Text("La nube usa autorización OAuth y carga directa al proveedor; no depende de la carpeta de sincronización del cliente.", 10, false, "TextSecondaryBrush"));
        panel.Children.Add(_cloudDestinationStatus);
        _destinationProvider.SelectionChanged += (_, _) => UpdateDestinationFields();
        UpdateDestinationFields();
        return panel;
    }

    private void UpdateDestinationFields()
    {
        var index = _destinationProvider.SelectedIndex;
        var primaryProvider = index switch { 1 => BackupDestinationProvider.OneDrive, 2 => BackupDestinationProvider.GoogleDrive, _ => BackupDestinationProvider.Local };
        _additionalDestinations.SetPrimary(primaryProvider);
        _localDestinationPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (index == 0) return;
        var cloudProvider = index == 1 ? CloudProvider.OneDrive : CloudProvider.GoogleDrive;
        var remotePath = CloudStorageService.GetDestinationPath(cloudProvider);
        _cloudDestinationStatus.Text = $"Destino cloud: {remotePath} (configúralo en Destinos). {CloudStorageService.Status(cloudProvider)}" + (_sqlServerPicker.HasSelections ? " SQL Server necesita una ruta UNC temporal configurada en Ajustes." : "");
        _cloudDestinationStatus.Foreground = PageFactory.Brush(CloudStorageService.IsConnected(cloudProvider) ? "GreenBrush" : "OrangeBrush");
    }

    private void UpdateDatabaseFields()
    {
        _databaseCard.Visibility = Visibility.Visible;
        _source.IsEnabled = true;
        _chooseSourceFolder.IsEnabled = true;
        _chooseSourceFile.IsEnabled = true;
        _addSource.IsEnabled = true;
    }

    private void UpdateZipEncryptionFields()
    {
        var available = _format.SelectedIndex == 0 && _sources.Count > 0;
        _protect.IsEnabled = available;
        _password.IsEnabled = available && _protect.IsChecked == true;
        _password.PlaceholderText = _password.IsEnabled
            ? "Contraseña (mínimo 8 caracteres)"
            : "Activa AES-256 para introducir una contraseña";
    }

    private async void BrowseSourceFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = await PageFactory.PickFolderAsync(_window, _source.Text);
        if (path is not null) AddSource(path);
    }

    private async void BrowseSourceFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var files = await PageFactory.PickFilesAsync(_window);
            var invalidPaths = 0;
            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file)) { invalidPaths++; continue; }
                AddSource(file);
            }
            if (invalidPaths > 0)
            {
                var message = invalidPaths == files.Count
                    ? "Windows devolvió los archivos seleccionados sin una ruta válida. Vuelve a abrir el selector y selecciónalos de nuevo."
                    : $"Se omitieron {invalidPaths} elemento(s) sin una ruta válida; los demás se añadieron.";
                _status.Text = message;
                await new ContentDialog { Title = "Selección de archivos incompleta", Content = message, CloseButtonText = "Cerrar", XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _status.Text = $"No se pudieron seleccionar los archivos: {ex.Message}";
            ActivityLog.Add($"No se pudo abrir el selector de archivos: {ex}", "Error", "Interfaz");
            await new ContentDialog { Title = "No se pudo abrir el selector de archivos", Content = ex.Message, CloseButtonText = "Cerrar", XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
        }
    }

    private void AddTypedSource_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_source.Text)) { _status.Text = "Escribe la ruta de un archivo o carpeta para añadirla."; return; }
        try { AddSource(_source.Text); _source.Text = ""; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { _status.Text = $"No se pudo añadir el origen: {ex.Message}"; }
    }

    private void AddSource(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path.Trim());
        if (!_sources.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
        {
            _sources.Add(fullPath);
            if (Directory.Exists(fullPath)) _recursiveSources[fullPath] = true;
        }
        RefreshSourceList();
    }

    private void RemoveSource_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            _sources.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
            _selectedSources.Remove(path);
            _recursiveSources.Remove(path);
            RefreshSourceList();
        }
    }

    private void RemoveSelectedSources_Click(object sender, RoutedEventArgs e)
    {
        _sources.RemoveAll(path => _selectedSources.Contains(path));
        foreach (var path in _selectedSources) _recursiveSources.Remove(path);
        _selectedSources.Clear();
        RefreshSourceList();
    }

    private void RemoveAllSources_Click(object sender, RoutedEventArgs e)
    {
        _sources.Clear();
        _recursiveSources.Clear();
        _selectedSources.Clear();
        RefreshSourceList();
    }

    private void SourceSelection_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: string path } checkBox)
        {
            if (checkBox.IsChecked == true) _selectedSources.Add(path);
            else _selectedSources.Remove(path);
            UpdateSourceRemovalButtons();
        }
    }

    private void UpdateSourceRemovalButtons()
    {
        if (_removeSelectedSources is not null) _removeSelectedSources.IsEnabled = _selectedSources.Count > 0;
        if (_removeAllSources is not null) _removeAllSources.IsEnabled = _sources.Count > 0;
    }

    private void RefreshSourceList()
    {
        _sourceItems.Children.Clear();
        foreach (var path in _sources)
        {
            var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(8, 6, 8, 6), MinHeight = 48, VerticalAlignment = VerticalAlignment.Center };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var selection = new CheckBox { Tag = path, IsChecked = _selectedSources.Contains(path), MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            selection.Checked += SourceSelection_Changed;
            selection.Unchecked += SourceSelection_Changed;
            row.Children.Add(selection);
            var text = PageFactory.Text(path, 11, false, "TextPrimaryBrush"); text.TextWrapping = TextWrapping.Wrap; text.HorizontalAlignment = HorizontalAlignment.Stretch; text.TextAlignment = TextAlignment.Left; text.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(text, 1); row.Children.Add(text);
            if (Directory.Exists(path))
            {
                var recursive = new CheckBox { Content = "Incluir subcarpetas", Tag = path, IsChecked = !_recursiveSources.TryGetValue(path, out var enabled) || enabled, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                recursive.Checked += RecursiveSource_Changed;
                recursive.Unchecked += RecursiveSource_Changed;
                Grid.SetColumn(recursive, 2);
                row.Children.Add(recursive);
            }
            var remove = PageFactory.Secondary("Quitar", RemoveSource_Click); remove.Tag = path; remove.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(remove, 3); row.Children.Add(remove);
            _sourceItems.Children.Add(new Border { Background = PageFactory.Brush("SurfaceBrush"), CornerRadius = new CornerRadius(8), Child = row });
        }
        _sourceCount.Text = _sources.Count == 0 ? "No hay orígenes añadidos." : $"{_sources.Count} origen{(_sources.Count == 1 ? "" : "es")} seleccionado{(_sources.Count == 1 ? "" : "s")}.";
        UpdateSourceRemovalButtons();
        UpdateZipEncryptionFields();
    }

    private void RecursiveSource_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: string path } checkBox) _recursiveSources[path] = checkBox.IsChecked == true;
    }

    private async void BrowseDestination_Click(object sender, RoutedEventArgs e)
    {
        var path = await PageFactory.PickFolderAsync(_window, _destination.Text);
        if (path is not null) _destination.Text = path;
    }

    private async void LoadDatabases_Click(object sender, RoutedEventArgs e)
    {
        var engine = _database.SelectedIndex switch { 1 => DatabaseEngine.SqlServer, 2 => DatabaseEngine.MySql, _ => DatabaseEngine.None };
        if (engine == DatabaseEngine.None) { _status.Text = "Selecciona SQL Server o MySQL / MariaDB antes de cargar las bases."; return; }
        if (engine == DatabaseEngine.SqlServer && !_server.Text.Contains('=') && _sqlAuthentication.SelectedIndex == 1 && (string.IsNullOrWhiteSpace(_sqlUser.Text) || string.IsNullOrEmpty(_sqlPassword.Password))) { _status.Text = "Indica el usuario y la contraseña de SQL Server."; return; }
        var connectionString = engine == DatabaseEngine.SqlServer && !_server.Text.Contains('=')
            ? BuildSqlServerConnection()
            : _server.Text.Trim();
        try
        {
            _loadDatabases.IsEnabled = false;
            _status.Text = "Conectando y cargando bases…";
            _databaseChoices.Children.Clear();
            var databases = await DatabaseBackupService.ListDatabasesAsync(engine, connectionString);
            foreach (var database in databases)
            {
                var checkBox = new CheckBox { Content = database, IsChecked = false, HorizontalAlignment = HorizontalAlignment.Stretch };
                _databaseChoices.Children.Add(checkBox);
            }
            _databaseSelectionHint.Text = databases.Count == 0 ? "No se encontraron bases disponibles con esa conexión." : $"{databases.Count} bases disponibles. Marca una o varias.";
            if (databases.Count > 0) _status.Text = $"Se encontraron {databases.Count} bases de datos.";
            else _status.Text = "No se encontraron bases disponibles con esa conexión.";
        }
        catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or MySqlConnector.MySqlException or ArgumentException or InvalidOperationException)
        {
            _status.Text = $"No se pudieron cargar las bases. Comprueba el servidor y las credenciales. {ex.Message}";
        }
        finally { _loadDatabases.IsEnabled = _database.SelectedIndex > 0; }
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_sqlServerPicker.HasStaleSelection || _mySqlPicker.HasStaleSelection) { _status.Text = "Has cambiado una conexión después de cargar sus bases. Vuelve a cargar las bases de ese servidor antes de iniciar."; return; }
        var databaseSelections = _sqlServerPicker.Selections.Concat(_mySqlPicker.Selections).ToArray();
        var sources = _sources.ToArray();
        var destinationProvider = _destinationProvider.SelectedIndex switch { 1 => BackupDestinationProvider.OneDrive, 2 => BackupDestinationProvider.GoogleDrive, _ => BackupDestinationProvider.Local };
        if (string.IsNullOrWhiteSpace(_name.Text) || (destinationProvider == BackupDestinationProvider.Local && string.IsNullOrWhiteSpace(_destination.Text))) { _status.Text = "Indica un nombre y una carpeta de destino local."; return; }
        if (destinationProvider != BackupDestinationProvider.Local)
        {
            var provider = destinationProvider == BackupDestinationProvider.OneDrive ? CloudProvider.OneDrive : CloudProvider.GoogleDrive;
            if (!CloudStorageService.IsConnected(provider)) { _status.Text = $"Conecta tu cuenta de {CloudStorageService.ProviderName(provider)} en Destinos antes de crear la copia."; return; }
        }
        var additionalDestinations = _additionalDestinations.GetTargets();
        if (additionalDestinations.Any(target => target.Provider == BackupDestinationProvider.Local && string.IsNullOrWhiteSpace(target.Destination))) { _status.Text = "Indica la carpeta del destino local adicional."; return; }
        foreach (var extraTarget in additionalDestinations.Where(extraTarget => extraTarget.Provider != BackupDestinationProvider.Local))
        {
            var cloudProvider = extraTarget.Provider == BackupDestinationProvider.OneDrive ? CloudProvider.OneDrive : CloudProvider.GoogleDrive;
            if (!CloudStorageService.IsConnected(cloudProvider)) { _status.Text = $"Conecta tu cuenta de {CloudStorageService.ProviderName(cloudProvider)} en Destinos antes de crear la copia."; return; }
        }
        if (databaseSelections.Length == 0 && sources.Length == 0) { _status.Text = "Añade archivos o carpetas, o selecciona al menos una base de datos."; return; }
        var protectedZip = _protect.IsChecked == true && _format.SelectedIndex == 0;
        if (protectedZip && _password.Password.Length < 8) { _status.Text = "Usa una contraseña de al menos 8 caracteres para proteger el ZIP."; return; }
        var level = _level.SelectedIndex switch { 1 => CompressionLevel.Fast, 2 => CompressionLevel.Maximum, 3 => CompressionLevel.Store, _ => CompressionLevel.Balanced };
        var target = destinationProvider switch { BackupDestinationProvider.OneDrive => CloudStorageService.StageDirectory(CloudProvider.OneDrive), BackupDestinationProvider.GoogleDrive => CloudStorageService.StageDirectory(CloudProvider.GoogleDrive), _ => _destination.Text.Trim() };
        var nonRecursiveSources = sources.Where(path => Directory.Exists(path) && _recursiveSources.TryGetValue(path, out var recursive) && !recursive).ToArray();
        var request = new BackupRequest(_name.Text.Trim(), sources, target, _format.SelectedIndex == 0 ? CompressionKind.Zip : CompressionKind.None, level, protectedZip && sources.Length > 0 ? _password.Password : null, DatabaseEngine.None, DestinationProvider: destinationProvider, NonRecursiveSources: nonRecursiveSources, AdditionalDestinations: additionalDestinations, DatabaseSelections: databaseSelections);
        _create.IsEnabled = false; _status.Text = "Creando la copia…";
        try { await _run(request, progress => _status.Text = progress); if (_status.Text != "Copia cancelada.") _status.Text = "Proceso finalizado. Consulta el registro para ver los detalles."; }
        finally { _create.IsEnabled = true; }
    }

    private string BuildSqlServerConnection()
    {
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = _server.Text.Trim(),
            InitialCatalog = "master",
            TrustServerCertificate = true
        };
        if (_sqlAuthentication.SelectedIndex == 1)
        {
            builder.IntegratedSecurity = false;
            builder.UserID = _sqlUser.Text.Trim();
            builder.Password = _sqlPassword.Password;
        }
        else builder.IntegratedSecurity = true;
        return builder.ConnectionString;
    }
}
