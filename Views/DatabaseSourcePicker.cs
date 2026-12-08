using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YBackup.Services;

namespace YBackup.Views;

/// <summary>Independent database picker for one engine; selections survive while configuring the other engine.</summary>
public sealed class DatabaseSourcePicker : StackPanel
{
    private readonly DatabaseEngine _engine;
    private readonly TextBox _server;
    private readonly ComboBox? _sqlAuthentication;
    private readonly TextBox? _sqlUser;
    private readonly PasswordBox? _sqlPassword;
    private FrameworkElement? _sqlUserField;
    private FrameworkElement? _sqlPasswordField;
    private Border? _databaseListSpacer;
    private readonly StackPanel _choices = new() { Spacing = 2 };
    private readonly StackPanel _selectionsPanel = new() { Spacing = 4 };
    private readonly TextBlock _status = PageFactory.Text("Carga las bases y marca las que quieres incluir.", 10, false, "TextSecondaryBrush");
    private readonly List<DatabaseBackupSelection> _selections = [];
    private readonly List<CheckBox> _checks = [];
    private readonly Button _loadButton;
    private readonly Button _addButton;
    private string? _loadedConnection;
    private readonly Action? _selectionChanged;

    public DatabaseSourcePicker(DatabaseEngine engine, Action? selectionChanged = null)
    {
        if (engine == DatabaseEngine.None) throw new ArgumentOutOfRangeException(nameof(engine));
        _engine = engine;
        _selectionChanged = selectionChanged;
        Spacing = 8;
        Children.Add(PageFactory.Text(engine == DatabaseEngine.SqlServer ? "SQL Server" : "MySQL / MariaDB", 15, true));
        _server = PageFactory.Input(engine == DatabaseEngine.SqlServer ? "Servidor\\Instancia o cadena de conexión" : "Server=localhost;User ID=…;Password=…");
        var connectionRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        connectionRow.Children.Add(_server);
        _loadButton = PageFactory.Secondary("Cargar bases", LoadDatabases_Click);
        Grid.SetColumn(_loadButton, 1);
        connectionRow.Children.Add(_loadButton);
        Children.Add(PageFactory.Field("SERVIDOR / CONEXIÓN", connectionRow));
        if (engine == DatabaseEngine.MySql)
        {
            _databaseListSpacer = new Border { Height = 0 };
            Children.Add(_databaseListSpacer);
        }

        if (engine == DatabaseEngine.SqlServer)
        {
            _sqlAuthentication = PageFactory.Combo("Autenticación de Windows", "Autenticación de SQL Server");
            _sqlUser = PageFactory.Input("Usuario de SQL Server");
            _sqlPassword = new PasswordBox { PlaceholderText = "Contraseña de SQL Server" };
            Children.Add(PageFactory.Field("AUTENTICACIÓN", _sqlAuthentication));
            var credentials = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
            var userField = PageFactory.Field("USUARIO", _sqlUser);
            _sqlUserField = userField;
            credentials.Children.Add(userField);
            var password = PageFactory.Field("CONTRASEÑA", _sqlPassword);
            _sqlPasswordField = password;
            Grid.SetColumn(password, 1);
            credentials.Children.Add(password);
            Children.Add(credentials);
            _sqlAuthentication.SelectionChanged += (_, _) => UpdateSqlAuthenticationFields();
            UpdateSqlAuthenticationFields();
        }

        Children.Add(PageFactory.Label("BASES DE DATOS (PUEDES MARCAR VARIAS)"));
        var scroll = new ScrollViewer
        {
            Content = _choices,
            // Keep four complete 36px rows visible. Additional results use
            // this inner scroll so database lists don't make the backup
            // column taller than its summary column.
            Height = 144,
            MaxHeight = 144,
            Padding = new Thickness(0, 0, 16, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled
        };
        ScrollWheelSupport.Attach(scroll);
        Children.Add(new Border { Background = PageFactory.Brush("SurfaceAltBrush"), BorderBrush = PageFactory.Brush("StrokeBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Child = scroll });
        _addButton = PageFactory.Secondary("Añadir bases marcadas", AddSelectedDatabases_Click);
        _addButton.IsEnabled = false;
        Children.Add(_addButton);
        Children.Add(_status);
        Children.Add(_selectionsPanel);
        _server.TextChanged += (_, _) => UpdateAddButton();
        UpdateSelectionsPanel();
    }

    public bool HasCheckedDatabases => _checks.Any(check => check.IsChecked == true);
    public bool HasSelections => _selections.Count > 0 || HasCheckedDatabases;
    public bool HasStaleSelection => HasCheckedDatabases && !string.Equals(_loadedConnection, SafeBuildConnection(), StringComparison.OrdinalIgnoreCase);
    public IReadOnlyList<DatabaseBackupSelection> Selections => BuildSelections();
    public bool UsesSqlAuthentication => _sqlAuthentication?.SelectedIndex == 1;
    public event Action<bool>? SqlAuthenticationModeChanged;

    public void SetDatabaseListSpacer(bool sqlAuthenticationEnabled)
    {
        if (_databaseListSpacer is not null)
            // Keep the database-list bottoms aligned with SQL Server while
            // reducing the blank space above MySQL / MariaDB's list.
            // In the side-by-side task form, the MySQL list label was sitting
            // about 20 DIPs above SQL Server's list label.
            _databaseListSpacer.Height = sqlAuthenticationEnabled ? 121 : 63;
    }

    public bool HasUnaddedCheckedDatabases => HasCheckedDatabases;

    public void Clear()
    {
        _selections.Clear();
        _server.Text = string.Empty;
        if (_sqlAuthentication is not null) _sqlAuthentication.SelectedIndex = 0;
        if (_sqlUser is not null) _sqlUser.Text = string.Empty;
        if (_sqlPassword is not null) _sqlPassword.Password = string.Empty;
        _choices.Children.Clear();
        _checks.Clear();
        _loadedConnection = null;
        _status.Text = "Carga las bases y marca las que quieres incluir.";
        UpdateSelectionsPanel();
    }

    public void LoadSelections(IEnumerable<DatabaseBackupSelection> selections)
    {
        _selections.Clear();
        _selections.AddRange(selections.Where(item => item.Engine == _engine));
        _choices.Children.Clear();
        _checks.Clear();
        _loadedConnection = null;
        if (_selections.Count > 0)
        {
            var first = _selections[0];
            SetConnection(first.ConnectionString);
            PopulateChoices(first.DatabaseNames, first.DatabaseNames);
            _loadedConnection = BuildConnectionString();
            _status.Text = "Selección guardada. Puedes cargar otra conexión de este motor y añadir más bases.";
        }
        else _status.Text = "Carga las bases y marca las que quieres incluir.";
        UpdateSelectionsPanel();
    }

    private async void LoadDatabases_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_server.Text)) { _status.Text = "Indica el servidor o la cadena de conexión."; return; }
        string connection;
        try { connection = BuildConnectionString(); }
        catch (Exception ex) when (ex is ArgumentException or FormatException) { _status.Text = $"La conexión no es válida: {ex.Message}"; return; }
        _loadButton.IsEnabled = false;
        _addButton.IsEnabled = false;
        _status.Text = "Conectando y cargando bases…";
        try
        {
            var databases = await DatabaseBackupService.ListDatabasesAsync(_engine, connection);
            var previous = _selections.FirstOrDefault(item => string.Equals(item.ConnectionString, connection, StringComparison.OrdinalIgnoreCase));
            PopulateChoices(databases, previous?.DatabaseNames ?? Array.Empty<string>());
            _loadedConnection = connection;
            _status.Text = databases.Count == 0 ? "No se encontraron bases disponibles con esa conexión." : $"{databases.Count} bases disponibles. Marca una o varias y añádelas.";
            UpdateSelectionsPanel();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _choices.Children.Clear();
            _checks.Clear();
            _loadedConnection = null;
            _status.Text = $"No se pudieron cargar las bases. Comprueba el servidor y las credenciales. {ex.Message}";
        }
        finally { _loadButton.IsEnabled = true; UpdateAddButton(); }
    }

    private void PopulateChoices(IReadOnlyList<string> databases, IReadOnlyList<string> selected)
    {
        _choices.Children.Clear();
        _checks.Clear();
        foreach (var name in databases)
        {
            var check = new CheckBox { Content = name, Tag = name, IsChecked = selected.Contains(name, StringComparer.OrdinalIgnoreCase), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 36, Padding = new Thickness(4, 2, 4, 2), VerticalContentAlignment = VerticalAlignment.Center };
            check.Checked += (_, _) => UpdateAddButton();
            check.Unchecked += (_, _) => UpdateAddButton();
            _checks.Add(check);
            _choices.Children.Add(check);
        }
        if (databases.Count == 0) _choices.Children.Add(PageFactory.Text("No se encontraron bases disponibles.", 10, false, "TextSecondaryBrush"));
        UpdateAddButton();
    }

    private void AddSelectedDatabases_Click(object sender, RoutedEventArgs e)
    {
        if (!string.Equals(_loadedConnection, BuildConnectionString(), StringComparison.OrdinalIgnoreCase))
        {
            _status.Text = "La conexión ha cambiado. Pulsa «Cargar bases» antes de añadir la selección.";
            return;
        }
        var names = _checks.Where(check => check.IsChecked == true).Select(check => check.Tag?.ToString()).Where(name => !string.IsNullOrWhiteSpace(name)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) return;
        var index = _selections.FindIndex(item => string.Equals(item.ConnectionString, _loadedConnection, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) _selections[index] = _selections[index] with { DatabaseNames = names };
        else _selections.Add(new DatabaseBackupSelection(_engine, _loadedConnection!, names));
        _status.Text = $"Añadidas {names.Length} bases de {_engine}.";
        UpdateSelectionsPanel();
        _selectionChanged?.Invoke();
    }

    private void RemoveSelection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int index } || index < 0 || index >= _selections.Count) return;
        var removed = _selections[index];
        _selections.RemoveAt(index);
        if (string.Equals(_loadedConnection, removed.ConnectionString, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var check in _checks) check.IsChecked = false;
        }
        UpdateSelectionsPanel();
        _selectionChanged?.Invoke();
    }

    private IReadOnlyList<DatabaseBackupSelection> BuildSelections()
    {
        var result = _selections.ToList();
        if (HasCheckedDatabases && string.Equals(_loadedConnection, BuildConnectionString(), StringComparison.OrdinalIgnoreCase))
        {
            var names = _checks.Where(check => check.IsChecked == true).Select(check => check.Tag?.ToString()).Where(name => !string.IsNullOrWhiteSpace(name)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var index = result.FindIndex(item => string.Equals(item.ConnectionString, _loadedConnection, StringComparison.OrdinalIgnoreCase));
            var selection = new DatabaseBackupSelection(_engine, _loadedConnection!, names);
            if (index >= 0) result[index] = selection; else result.Add(selection);
        }
        return result;
    }

    private void UpdateSelectionsPanel()
    {
        _selectionsPanel.Children.Clear();
        foreach (var selection in _selections)
        {
            var server = GetServerLabel(selection.ConnectionString);
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
            row.Children.Add(PageFactory.Text($"{server}: {string.Join(", ", selection.DatabaseNames)}", 10));
            var remove = PageFactory.Secondary("Quitar", RemoveSelection_Click);
            remove.Tag = _selections.IndexOf(selection);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            _selectionsPanel.Children.Add(new Border { Background = PageFactory.Brush("SurfaceAltBrush"), BorderBrush = PageFactory.Brush("StrokeBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(6), Child = row });
        }
        UpdateAddButton();
    }

    private void UpdateAddButton()
    {
        if (_addButton is null) return;
        _addButton.IsEnabled = HasCheckedDatabases && !string.IsNullOrWhiteSpace(_server.Text) && string.Equals(_loadedConnection, SafeBuildConnection(), StringComparison.OrdinalIgnoreCase);
    }

    private string? SafeBuildConnection()
    {
        try { return BuildConnectionString(); }
        catch (Exception ex) when (ex is ArgumentException or FormatException) { return null; }
    }

    private string BuildConnectionString()
    {
        if (_engine == DatabaseEngine.MySql) return _server.Text.Trim();
        var raw = _server.Text.Trim();
        if (raw.Contains('=')) return raw;
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = raw,
            InitialCatalog = "master",
            TrustServerCertificate = true
        };
        if (_sqlAuthentication?.SelectedIndex == 1)
        {
            builder.IntegratedSecurity = false;
            builder.UserID = _sqlUser?.Text.Trim() ?? string.Empty;
            builder.Password = _sqlPassword?.Password ?? string.Empty;
        }
        else builder.IntegratedSecurity = true;
        return builder.ConnectionString;
    }

    private void SetConnection(string connectionString)
    {
        if (_engine == DatabaseEngine.MySql) { _server.Text = connectionString; return; }
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
        _server.Text = builder.DataSource;
        if (builder.IntegratedSecurity)
        {
            _sqlAuthentication!.SelectedIndex = 0;
            _sqlUser!.Text = string.Empty;
            _sqlPassword!.Password = string.Empty;
        }
        else
        {
            _sqlAuthentication!.SelectedIndex = 1;
            _sqlUser!.Text = builder.UserID;
            _sqlPassword!.Password = builder.Password;
        }
    }

    private void UpdateSqlAuthenticationFields()
    {
        var visible = _sqlAuthentication?.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (_sqlUser is not null) _sqlUser.Visibility = visible;
        if (_sqlPassword is not null) _sqlPassword.Visibility = visible;
        if (_sqlUserField is not null) _sqlUserField.Visibility = visible;
        if (_sqlPasswordField is not null) _sqlPasswordField.Visibility = visible;
        SqlAuthenticationModeChanged?.Invoke(UsesSqlAuthentication);
        UpdateAddButton();
    }

    private string GetServerLabel(string connectionString)
    {
        try { return _engine == DatabaseEngine.SqlServer ? new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString).DataSource : new MySqlConnector.MySqlConnectionStringBuilder(connectionString).Server; }
        catch (ArgumentException) { return _engine.ToString(); }
    }
}
