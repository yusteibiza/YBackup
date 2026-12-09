using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Globalization;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using YBackup.Services;

namespace YBackup.Views;

/// <summary>Independent database picker for one engine; selections survive while configuring the other engine.</summary>
public sealed class DatabaseSourcePicker : StackPanel
{
    private readonly DatabaseEngine _engine;
    private readonly TextBox _server;
    private readonly TextBox _port;
    private readonly TextBox _connectionString;
    private readonly CheckBox _useConnectionString;
    private readonly ComboBox? _sqlAuthentication;
    private readonly TextBox _user;
    private readonly PasswordBox _password;
    private readonly StackPanel _connectionFields = new() { Spacing = 8 };
    private readonly Border _connectionArea = new();
    private readonly StackPanel _choices = new() { Spacing = 2 };
    private readonly StackPanel _selectionsPanel = new() { Spacing = 4 };
    private readonly TextBlock _status = PageFactory.Text("Carga las bases y marca las que quieres incluir.", 10, false, "TextSecondaryBrush");
    private readonly List<DatabaseBackupSelection> _selections = [];
    private readonly List<CheckBox> _checks = [];
    private readonly Button _loadButton;
    private readonly Button _addButton;
    private string? _loadedConnection;
    private bool _changingMode;
    private string? _originalConnection;
    private ConnectionFields? _originalFields;
    private readonly Action? _selectionChanged;

    private sealed record ConnectionFields(string Server, string Port, string User, string Password, bool Integrated);

    public DatabaseSourcePicker(DatabaseEngine engine, Action? selectionChanged = null)
    {
        if (engine == DatabaseEngine.None) throw new ArgumentOutOfRangeException(nameof(engine));
        _engine = engine;
        _selectionChanged = selectionChanged;
        Spacing = 8;
        Children.Add(PageFactory.Text(engine == DatabaseEngine.SqlServer ? "SQL Server" : "MySQL / MariaDB", 15, true));
        _useConnectionString = new CheckBox { Content = "Usar cadena de conexión", MinWidth = 0 };
        _connectionString = PageFactory.Input(engine == DatabaseEngine.SqlServer ? "Server=…;Integrated Security=True" : "Server=…;User ID=…;Password=…");
        _server = PageFactory.Input(engine == DatabaseEngine.SqlServer ? "Servidor o servidor\\Instancia" : "localhost");
        _port = PageFactory.Input(engine == DatabaseEngine.SqlServer ? "1433" : "3306");
        _port.InputScope = new Microsoft.UI.Xaml.Input.InputScope();
        _port.InputScope.Names.Add(new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Number));
        _user = PageFactory.Input("");
        _password = new PasswordBox { MinWidth = 0 };
        _server.MinWidth = _port.MinWidth = _user.MinWidth = _connectionString.MinWidth = 0;
        var chainField = PageFactory.Field("CADENA DE CONEXIÓN", _connectionString);
        var fields = new StackPanel { Spacing = 8 };
        fields.Children.Add(FieldPair(PageFactory.Field("SERVIDOR", _server), PageFactory.Field("PUERTO", _port), 2));
        if (engine == DatabaseEngine.SqlServer)
        {
            _sqlAuthentication = PageFactory.Combo("Autenticación de Windows", "Autenticación de SQL Server");
            fields.Children.Add(PageFactory.Field("AUTENTICACIÓN", _sqlAuthentication));
        }
        var credentials = FieldPair(PageFactory.Field("USUARIO", _user), PageFactory.Field("CONTRASEÑA", _password));
        fields.Children.Add(credentials);
        _loadButton = PageFactory.Secondary("Cargar bases", LoadDatabases_Click);
        _connectionFields.Children.Add(_useConnectionString);
        _connectionFields.Children.Add(chainField);
        _connectionFields.Children.Add(fields);
        _connectionFields.Children.Add(_loadButton);
        _connectionArea.Child = _connectionFields;
        _connectionFields.VerticalAlignment = VerticalAlignment.Top;
        Children.Add(_connectionArea);

        void UpdateConnectionMode()
        {
            var useChain = _useConnectionString.IsChecked == true;
            chainField.Visibility = useChain ? Visibility.Visible : Visibility.Collapsed;
            fields.Visibility = useChain ? Visibility.Collapsed : Visibility.Visible;
            credentials.Visibility = _sqlAuthentication is null || _sqlAuthentication.SelectedIndex == 1
                ? Visibility.Visible : Visibility.Collapsed;
            UpdateAddButton();
        }
        _useConnectionString.Checked += (_, _) => { SwitchConnectionMode(true); UpdateConnectionMode(); };
        _useConnectionString.Unchecked += (_, _) => { SwitchConnectionMode(false); UpdateConnectionMode(); };
        if (_sqlAuthentication is not null) _sqlAuthentication.SelectionChanged += (_, _) => UpdateConnectionMode();
        UpdateConnectionMode();

        Children.Add(PageFactory.Label("BASES DE DATOS (PUEDES MARCAR VARIAS)"));
        var scroll = new ScrollViewer
        {
            Content = _choices,
            // Keep four complete 36px rows visible. Additional results use
            // this inner scroll so database lists don't make the backup
            // column taller than its summary column.
            Height = 150,
            MaxHeight = 150,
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
        _port.TextChanged += (_, _) => UpdateAddButton();
        _user.TextChanged += (_, _) => UpdateAddButton();
        _password.PasswordChanged += (_, _) => UpdateAddButton();
        _connectionString.TextChanged += (_, _) => UpdateAddButton();
        UpdateSelectionsPanel();
    }

    public bool HasCheckedDatabases => _checks.Any(check => check.IsChecked == true);
    public bool HasSelections => _selections.Count > 0 || HasCheckedDatabases;
    public bool HasStaleSelection => HasCheckedDatabases && !string.Equals(_loadedConnection, SafeBuildConnection(), StringComparison.Ordinal);
    public IReadOnlyList<DatabaseBackupSelection> Selections => BuildSelections();
    internal void AlignDatabaseListWith(DatabaseSourcePicker other, Grid layout)
    {
        void Align()
        {
            var height = Grid.GetRow(other) == 0 ? Math.Max(_connectionFields.ActualHeight, other._connectionFields.ActualHeight) : 0;
            _connectionArea.MinHeight = other._connectionArea.MinHeight = height;
        }
        _connectionFields.SizeChanged += (_, _) => Align();
        other._connectionFields.SizeChanged += (_, _) => Align();
        layout.SizeChanged += (_, _) =>
        {
            var stacked = layout.ActualWidth < 560;
            layout.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(other, stacked ? 0 : 1);
            Grid.SetRow(other, stacked ? 1 : 0);
            Align();
        };
    }

    public bool HasUnaddedCheckedDatabases => HasCheckedDatabases;

    public void Clear()
    {
        _selections.Clear();
        ResetConnection();
        _choices.Children.Clear();
        _checks.Clear();
        _loadedConnection = null;
        _status.Text = "Carga las bases y marca las que quieres incluir.";
        UpdateSelectionsPanel();
    }

    private void ResetConnection()
    {
        SetConnectionMode(false);
        _originalConnection = null;
        _originalFields = null;
        _connectionString.Text = string.Empty;
        _server.Text = string.Empty;
        _port.Text = string.Empty;
        _user.Text = string.Empty;
        _password.Password = string.Empty;
        if (_sqlAuthentication is not null) _sqlAuthentication.SelectedIndex = 0;
    }

    public void LoadSelections(IEnumerable<DatabaseBackupSelection> selections)
    {
        _selections.Clear();
        _selections.AddRange(selections.Where(item => item.Engine == _engine));
        _choices.Children.Clear();
        _checks.Clear();
        _loadedConnection = null;
        ResetConnection();
        if (_selections.Count > 0)
        {
            var first = _selections[0];
            _connectionString.Text = first.ConnectionString;
            SetConnectionMode(true);
            PopulateChoices(first.DatabaseNames, first.DatabaseNames);
            _loadedConnection = first.ConnectionString.Trim();
            _status.Text = "Selección guardada. Puedes cargar otra conexión de este motor y añadir más bases.";
        }
        else _status.Text = "Carga las bases y marca las que quieres incluir.";
        UpdateSelectionsPanel();
    }

    private async void LoadDatabases_Click(object sender, RoutedEventArgs e)
    {
        string connection;
        try { connection = BuildConnectionString(); }
        catch (Exception ex) when (ex is ArgumentException or FormatException) { _status.Text = $"La conexión no es válida: {ex.Message}"; return; }
        _loadButton.IsEnabled = false;
        _addButton.IsEnabled = false;
        _status.Text = "Conectando y cargando bases…";
        try
        {
            var databases = await DatabaseBackupService.ListDatabasesAsync(_engine, connection);
            var previous = _selections.FirstOrDefault(item => string.Equals(item.ConnectionString, connection, StringComparison.Ordinal));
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
            _status.Text = FormatConnectionError(ex);
        }
        finally { _loadButton.IsEnabled = true; UpdateAddButton(); }
    }

    private string FormatConnectionError(Exception exception)
    {
        if (_engine == DatabaseEngine.SqlServer && exception is SqlException sqlError &&
            sqlError.Number == 18456)
        {
            return _sqlAuthentication?.SelectedIndex == 0
                ? $"SQL Server rechazó la autenticación de Windows de «{Environment.UserDomainName}\\{Environment.UserName}». Comprueba que esa cuenta tenga acceso al servidor y que la instancia admita conexiones con autenticación de Windows. {sqlError.Message}"
                : "SQL Server rechazó la autenticación de SQL Server. Indica un usuario y una contraseña válidos y comprueba que la instancia admita autenticación de SQL Server (modo mixto). " + sqlError.Message;
        }

        return $"No se pudieron cargar las bases. Comprueba el servidor, la instancia, el puerto y el método de autenticación. {exception.Message}";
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
        if (!string.Equals(_loadedConnection, SafeBuildConnection(), StringComparison.Ordinal))
        {
            _status.Text = "La conexión ha cambiado. Pulsa «Cargar bases» antes de añadir la selección.";
            return;
        }
        var names = _checks.Where(check => check.IsChecked == true).Select(check => check.Tag?.ToString()).Where(name => !string.IsNullOrWhiteSpace(name)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) return;
        var index = _selections.FindIndex(item => string.Equals(item.ConnectionString, _loadedConnection, StringComparison.Ordinal));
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
        if (string.Equals(_loadedConnection, removed.ConnectionString, StringComparison.Ordinal))
        {
            foreach (var check in _checks) check.IsChecked = false;
        }
        UpdateSelectionsPanel();
        _selectionChanged?.Invoke();
    }

    private IReadOnlyList<DatabaseBackupSelection> BuildSelections()
    {
        var result = _selections.ToList();
        if (HasCheckedDatabases && string.Equals(_loadedConnection, SafeBuildConnection(), StringComparison.Ordinal))
        {
            var names = _checks.Where(check => check.IsChecked == true).Select(check => check.Tag?.ToString()).Where(name => !string.IsNullOrWhiteSpace(name)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var index = result.FindIndex(item => string.Equals(item.ConnectionString, _loadedConnection, StringComparison.Ordinal));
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
        _addButton.IsEnabled = _loadButton.IsEnabled && HasCheckedDatabases && string.Equals(_loadedConnection, SafeBuildConnection(), StringComparison.Ordinal);
    }

    private string? SafeBuildConnection()
    {
        try { return BuildConnectionString(); }
        catch (Exception ex) when (ex is ArgumentException or FormatException) { return null; }
    }

    private string BuildConnectionString()
    {
        if (_useConnectionString.IsChecked == true)
        {
            var connection = _connectionString.Text.Trim();
            if (connection.Length == 0) throw new ArgumentException("Indica la cadena de conexión.");
            return connection;
        }

        return BuildFieldsConnection(requireComplete: true);
    }

    private void SetConnectionMode(bool useChain)
    {
        _changingMode = true;
        try { _useConnectionString.IsChecked = useChain; }
        finally { _changingMode = false; }
    }

    private void SwitchConnectionMode(bool useChain)
    {
        if (_changingMode) return;
        try
        {
            if (useChain)
                _connectionString.Text = BuildFieldsConnection(requireComplete: false);
            else
                PopulateConnectionFields();
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        {
            SetConnectionMode(!useChain);
            _status.Text = useChain ? LocalizationService.Translate(ex.Message)
                : LocalizationService.Translate("Revisa la cadena de conexión antes de pasar a los campos.");
        }
    }

    private ConnectionFields ReadConnectionFields() =>
        new(_server.Text.Trim(), _port.Text.Trim(), _user.Text, _password.Password, _sqlAuthentication?.SelectedIndex == 0);

    private void PopulateConnectionFields()
    {
        var connection = _connectionString.Text.Trim();
        ConnectionFields fields;
        if (connection.Length == 0)
        {
            fields = new("", "", "", "", _engine == DatabaseEngine.SqlServer);
        }
        else if (_engine == DatabaseEngine.MySql)
        {
            var builder = new MySqlConnectionStringBuilder(connection);
            var port = builder.ShouldSerialize("Port") ? builder.Port.ToString(CultureInfo.InvariantCulture) : "";
            fields = new(builder.Server, port, builder.UserID, builder.Password, false);
        }
        else
        {
            var builder = new SqlConnectionStringBuilder(connection);
            var server = builder.DataSource;
            var port = "";
            var comma = server.LastIndexOf(',');
            if (comma >= 0 && ushort.TryParse(server.AsSpan(comma + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var portNumber) && portNumber != 0)
            {
                port = portNumber.ToString(CultureInfo.InvariantCulture);
                server = server[..comma].TrimEnd();
                if (server.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) server = server[4..];
            }
            fields = new(server, port, builder.UserID, builder.Password, builder.IntegratedSecurity);
        }

        _server.Text = fields.Server;
        _port.Text = fields.Port;
        _user.Text = fields.User;
        _password.Password = fields.Password;
        if (_sqlAuthentication is not null) _sqlAuthentication.SelectedIndex = fields.Integrated ? 0 : 1;
        _originalConnection = connection.Length == 0 ? null : connection;
        _originalFields = ReadConnectionFields();
    }

    private string BuildFieldsConnection(bool requireComplete)
    {
        var fields = ReadConnectionFields();
        var original = _originalFields;
        if (_originalConnection is not null && fields == original) return _originalConnection;
        var user = fields.User.Trim();
        if (requireComplete && fields.Server.Length == 0) throw new ArgumentException("Indica el servidor.");
        if (requireComplete && !fields.Integrated && user.Length == 0) throw new ArgumentException("Indica el usuario.");
        if (!requireComplete && _originalConnection is null && fields is { Server.Length: 0, Port.Length: 0, User.Length: 0, Password.Length: 0 }
            && fields.Integrated == (_engine == DatabaseEngine.SqlServer)) return "";

        ushort port = 0;
        if (fields.Port.Length > 0 && (!ushort.TryParse(fields.Port, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port == 0))
            throw new ArgumentException("El puerto debe estar entre 1 y 65535.");

        if (_engine == DatabaseEngine.MySql)
        {
            var mySql = _originalConnection is null ? new MySqlConnectionStringBuilder() : new MySqlConnectionStringBuilder(_originalConnection);
            if (fields.Server != original?.Server) mySql.Server = fields.Server;
            if (fields.User != original?.User) mySql.UserID = user;
            if (fields.Password != original?.Password) mySql.Password = fields.Password;
            if (fields.Port != original?.Port)
            {
                if (port != 0) mySql.Port = port;
                else mySql.Remove("Port");
            }
            return mySql.ConnectionString;
        }

        var sql = _originalConnection is null
            ? new SqlConnectionStringBuilder { InitialCatalog = "master", TrustServerCertificate = true }
            : new SqlConnectionStringBuilder(_originalConnection);
        if (fields.Server != original?.Server || fields.Port != original?.Port)
        {
            var server = fields.Server;
            if (port != 0)
            {
                var instanceSeparator = server.IndexOf('\\');
                if (instanceSeparator >= 0) server = server[..instanceSeparator];
                if (!server.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) server = "tcp:" + server;
                sql.DataSource = $"{server},{port.ToString(CultureInfo.InvariantCulture)}";
            }
            else sql.DataSource = server;
        }
        if (fields.Integrated != original?.Integrated)
        {
            sql.IntegratedSecurity = fields.Integrated;
            sql.Remove("Authentication");
            if (fields.Integrated)
            {
                sql.Remove("User ID");
                sql.Remove("Password");
            }
        }
        if (!fields.Integrated)
        {
            if (fields.User != original?.User || original?.Integrated == true) sql.UserID = user;
            if (fields.Password != original?.Password || original?.Integrated == true) sql.Password = fields.Password;
        }
        return sql.ConnectionString;
    }

    private static Grid FieldPair(FrameworkElement left, FrameworkElement right, int leftWeight = 1)
    {
        var pair = new Grid { ColumnSpacing = 8 };
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftWeight, GridUnitType.Star) });
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pair.Children.Add(left);
        Grid.SetColumn(right, 1);
        pair.Children.Add(right);
        return pair;
    }

    private string GetServerLabel(string connectionString)
    {
        try { return _engine == DatabaseEngine.SqlServer ? new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString).DataSource : new MySqlConnector.MySqlConnectionStringBuilder(connectionString).Server; }
        catch (ArgumentException) { return _engine.ToString(); }
    }
}
