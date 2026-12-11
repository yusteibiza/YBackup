using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.Security.Principal;
using System.Text.Json;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YBackup.Services;

namespace YBackup.Views;

public sealed class SchedulePage : UserControl
{
    private readonly TextBox _name = PageFactory.Input("Ej. Documentos del equipo");
    private readonly FrameworkElement _configureHeading = PageFactory.Section("Configurar una tarea", "Guarda una tarea y ejecútala ahora desde su fila, o asígnale una programación automática.");
    private readonly List<string> _sources = [];
    private readonly Dictionary<string, bool> _recursiveSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectedSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel _sourceItems = new() { Spacing = 5 };
    private ScrollViewer _sourceScrollViewer = null!;
    private readonly TextBlock _sourceCount = PageFactory.Text("No hay orígenes añadidos.", 10, false, "TextSecondaryBrush");
    private Button? _removeSelectedSources;
    private Button? _removeAllSources;
    private readonly ComboBox _databaseEngine = PageFactory.Combo("Sin base de datos", "SQL Server", "MySQL");
    private readonly TextBox _databaseConnection = PageFactory.Input("Servidor o cadena de conexión");
    private readonly DatabaseSourcePicker _sqlServerPicker;
    private readonly DatabaseSourcePicker _mySqlPicker;
    private readonly ComboBox _sqlAuthentication = PageFactory.Combo("Autenticación de Windows", "Autenticación de SQL Server");
    private readonly TextBox _sqlUser = PageFactory.Input("Usuario de SQL Server");
    private readonly PasswordBox _sqlPassword = new() { PlaceholderText = "Contraseña de SQL Server" };
    private readonly StackPanel _databaseNamesPanel = new() { Spacing = 3 };
    private readonly List<CheckBox> _databaseChecks = [];
    private readonly List<DatabaseBackupSelection> _databaseSelections = [];
    private ScheduledBackup[] _currentScheduleItems = [];
    private readonly StackPanel _databaseSelectionItems = new() { Spacing = 5 };
    private readonly TextBlock _databaseSelectionCount = PageFactory.Text("No se han añadido bases de datos.", 10, false, "TextSecondaryBrush");
    private readonly Button? _addDatabaseSelection = null;
    private readonly TextBlock _databaseHint = PageFactory.Text("Selecciona un motor para ver los requisitos.", 10, false, "TextSecondaryBrush");
    private readonly TextBox _destination = PageFactory.Input("Carpeta de destino");
    private readonly AdditionalDestinationsControl _additionalDestinations;
    private Button _browseDestination = null!;
    private readonly ComboBox _destinationProvider = PageFactory.Combo("Disco local", "OneDrive (OAuth directo)", "Google Drive (OAuth directo)");
    private readonly TextBlock _destinationStatus = PageFactory.Text("", 10, false, "TextSecondaryBrush");
    private string _localDestinationValue = "";
    private readonly FrameworkElement _sourceField;
    private Grid _fieldsGrid = null!;
    private readonly List<FrameworkElement> _postDatabaseFields = [];
    private FrameworkElement _connectionField = null!;
    private FrameworkElement _sqlAuthField = null!;
    private FrameworkElement _sqlCredentialsField = null!;
    private FrameworkElement _databasePanel = null!;
    private readonly TextBox _preScript = PageFactory.Input("Ruta del script previo (.ps1, .cmd o .bat)");
    private readonly TextBox _preScriptArguments = PageFactory.Input("Parámetros (opcional; usa comillas para valores con espacios)");
    private readonly TextBox _postScript = PageFactory.Input("Ruta del script posterior (.ps1, .cmd o .bat)");
    private readonly TextBox _postScriptArguments = PageFactory.Input("Parámetros (opcional; usa comillas para valores con espacios)");
    private readonly CheckBox _sendEmail = new() { Content = "Enviar resumen por correo al finalizar" };
    private readonly TextBox _emailRecipients = PageFactory.Input("Destinatario(s), separados por coma o punto y coma");
    private readonly TextBox _retention = PageFactory.Input("10", "10");
    private readonly ComboBox _kind = PageFactory.Combo("Completa", "Diferencial", "Incremental");
    private readonly NumberBox _timeHour = new() { Minimum = 0, Maximum = 23, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, SmallChange = 1, LargeChange = 1, Value = 22, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly NumberBox _timeMinute = new() { Minimum = 0, Maximum = 59, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, SmallChange = 1, LargeChange = 1, Value = 0, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Grid _timeEditor = new();
    private readonly TextBox _runAsUser = PageFactory.Input("Cuenta de Windows", WindowsIdentity.GetCurrent().Name);
    private readonly PasswordBox _windowsPassword = new() { PlaceholderText = "Contraseña de Windows" };
    private readonly ComboBox _frequency = PageFactory.Combo("Todos los días", "Cada semana", "Cada mes");
    private readonly StackPanel _weekdayPanel = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, MinHeight = 42, Visibility = Visibility.Collapsed };
    private readonly CheckBox[] _weekdayChecks =
    [
        new() { Content = "Lun", Tag = DayOfWeek.Monday, MinWidth = 0, MinHeight = 32, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center },
        new() { Content = "Mar", Tag = DayOfWeek.Tuesday, MinWidth = 0, MinHeight = 32, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center },
        new() { Content = "Mié", Tag = DayOfWeek.Wednesday, MinWidth = 0, MinHeight = 32, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center },
        new() { Content = "Jue", Tag = DayOfWeek.Thursday, MinWidth = 0, MinHeight = 32, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center },
        new() { Content = "Vie", Tag = DayOfWeek.Friday, MinWidth = 0, MinHeight = 32, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center },
        new() { Content = "Sáb", Tag = DayOfWeek.Saturday, MinWidth = 0, MinHeight = 32, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center },
        new() { Content = "Dom", Tag = DayOfWeek.Sunday, MinWidth = 0, MinHeight = 32, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center }
    ];
    private readonly ComboBox _format = PageFactory.Combo("ZIP comprimido", "Sin comprimir");
    private readonly ComboBox _level = PageFactory.Combo("Equilibrado", "Rápido", "Máximo");
    private readonly CheckBox _protectZip = new() { Content = "Cifrar ZIP con AES-256" };
    private readonly PasswordBox _zipPassword = new() { PlaceholderText = "Contraseña (mínimo 8 caracteres)" };
    private readonly TextBlock _zipPasswordHint = PageFactory.Text("La contraseña cifra las entradas del ZIP. Guárdala: no puede recuperarse.", 10, false, "TextSecondaryBrush");
    private string? _editingZipPassword;
    private readonly CheckBox _enabled = new() { Content = "Programar automáticamente", IsChecked = true };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.None, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(0) };
    private readonly HashSet<Guid> _selectedTaskIds = [];
    private readonly HashSet<Guid> _runningTaskIds = [];
    private readonly HashSet<Guid> _stoppingTaskIds = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _activeRunCancellations = [];
    private readonly DispatcherTimer _executionStatusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly HashSet<Guid> _missingSchedulerTaskIds = [];
    private bool _schedulerCheckStarted;
    private Button _removeSelectedTasks = null!;
    private Button _removeAllTasks = null!;
    private Button _exportSelectedTasks = null!;
    private Button _importTasks = null!;
    private readonly Button _saveButton;
    private Guid? _editingTaskId;
    private DateTimeOffset _editingCreatedAt;

    public SchedulePage()
    {
        _additionalDestinations = new AdditionalDestinationsControl(App.CurrentWindow ?? throw new InvalidOperationException("No se encontró la ventana principal."));
        _sqlServerPicker = new DatabaseSourcePicker(DatabaseEngine.SqlServer, () => { UpdateDatabaseFields(); UpdateDestinationFields(); });
        _mySqlPicker = new DatabaseSourcePicker(DatabaseEngine.MySql, () => { UpdateDatabaseFields(); UpdateDestinationFields(); });
        _list.ItemContainerStyle = new Style(typeof(ListViewItem))
        {
            Setters =
            {
                new Setter(Control.PaddingProperty, new Thickness(0)),
                new Setter(FrameworkElement.MarginProperty, new Thickness(0)),
                new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(Control.BackgroundProperty, new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent))
            }
        };
        _databaseEngine.SelectedIndex = 0;
        // Keep both time segments numeric and visibly two digits (00–23 / 00–59).
        var twoDigitIntegerFormatter = new Windows.Globalization.NumberFormatting.DecimalFormatter
        {
            IntegerDigits = 2,
            FractionDigits = 0,
            IsGrouped = false
        };
        _timeHour.NumberFormatter = twoDigitIntegerFormatter;
        _timeMinute.NumberFormatter = twoDigitIntegerFormatter;
        var root = new StackPanel { Spacing = 16, MaxWidth = 1600, HorizontalAlignment = HorizontalAlignment.Stretch };
        const string taskHelpText = "Crea tareas independientes y ejecútalas también cuando su cuenta de Windows haya cerrado sesión. Programa cada tarea desde la cuenta que la utilizará; Windows guardará su contraseña y YBackup no la conservará.";
        root.Children.Add(PageFactory.Text(LocalizationService.Translate(taskHelpText), 12, false, "TextSecondaryBrush"));
        _fieldsGrid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        var fields = _fieldsGrid;
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 4; i++) fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var nameField = PageFactory.Field("NOMBRE", _name); Grid.SetColumn(nameField, 0); Grid.SetRow(nameField, 0); fields.Children.Add(nameField);
        var frequencyOptions = new StackPanel { Spacing = 7 };
        frequencyOptions.Children.Add(_frequency);
        _weekdayPanel.Children.Add(new Border
        {
            Height = 32,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "Días:",
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = PageFactory.Brush("TextSecondaryBrush")
            }
        });
        foreach (var day in _weekdayChecks) _weekdayPanel.Children.Add(day);
        frequencyOptions.Children.Add(_weekdayPanel);
        var frequencyField = PageFactory.Field("FRECUENCIA", frequencyOptions); Grid.SetColumn(frequencyField, 1); Grid.SetRow(frequencyField, 0); fields.Children.Add(frequencyField);
        _timeEditor.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _timeEditor.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _timeEditor.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _timeEditor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _timeEditor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddTimeSegment(_timeEditor, _timeHour, 0, isHour: true);
        var timeSeparator = new TextBlock { Text = ":", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        Grid.SetColumn(timeSeparator, 1);
        Grid.SetRow(timeSeparator, 1);
        _timeEditor.Children.Add(timeSeparator);
        AddTimeSegment(_timeEditor, _timeMinute, 2, isHour: false);
        var timeField = PageFactory.Field("HORA DE INICIO", _timeEditor); Grid.SetColumn(timeField, 0); Grid.SetRow(timeField, 1); fields.Children.Add(timeField);
        _enabled.VerticalAlignment = VerticalAlignment.Center;
        _enabled.Margin = new Thickness(0);
        var scheduleOptions = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        scheduleOptions.Children.Add(_enabled);
        scheduleOptions.Children.Add(PageFactory.Text("Desactivado: ejecución manual desde «Ejecutar ahora» en la lista de tareas.", 10, false, "TextSecondaryBrush"));
        Grid.SetColumn(scheduleOptions, 1); Grid.SetRow(scheduleOptions, 1); fields.Children.Add(scheduleOptions);
        var sourcePanel = new StackPanel { Spacing = 8 };
        var sourceActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        sourceActions.Children.Add(PageFactory.Secondary("Añadir carpeta…", BrowseSourceFolder_Click));
        sourceActions.Children.Add(PageFactory.Secondary("Añadir archivos…", BrowseSourceFile_Click));
        sourcePanel.Children.Add(sourceActions);
        var sourceHeading = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        var sourceHeadingText = new StackPanel { Spacing = 4 };
        sourceHeadingText.Children.Add(PageFactory.Text("Archivos y carpetas añadidos", 14, true));
        sourceHeadingText.Children.Add(_sourceCount);
        sourceHeading.Children.Add(sourceHeadingText);
        var sourceRemoveActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        _removeSelectedSources = PageFactory.Secondary("Quitar seleccionados", RemoveSelectedSources_Click);
        _removeAllSources = PageFactory.Secondary("Quitar todos", RemoveAllSources_Click);
        _removeSelectedSources.IsEnabled = false;
        _removeAllSources.IsEnabled = false;
        sourceRemoveActions.Children.Add(_removeSelectedSources);
        sourceRemoveActions.Children.Add(_removeAllSources);
        Grid.SetColumn(sourceRemoveActions, 1);
        sourceHeading.Children.Add(sourceRemoveActions);
        sourcePanel.Children.Add(sourceHeading);
        _sourceScrollViewer = new ScrollViewer
        {
            Content = _sourceItems,
            Height = 212,
            Padding = new Thickness(16, 0, 16, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled
        };
        ScrollWheelSupport.Attach(_sourceScrollViewer);
        sourcePanel.Children.Add(new Border
        {
            Background = PageFactory.Brush("SurfaceAltBrush"),
            BorderBrush = PageFactory.Brush("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(0, 8, 0, 8),
            MinHeight = 226,
            Child = _sourceScrollViewer
        });
        _sourceField = PageFactory.Field("ARCHIVOS Y CARPETAS A INCLUIR (OPCIONAL SI AÑADES UNA BASE DE DATOS)", sourcePanel); Grid.SetColumn(_sourceField, 0); Grid.SetColumnSpan(_sourceField, 2); Grid.SetRow(_sourceField, 2); fields.Children.Add(_sourceField);
        var databasePanel = new Grid { ColumnSpacing = 12, RowSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        databasePanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        databasePanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        databasePanel.Children.Add(_sqlServerPicker);
        Grid.SetColumn(_mySqlPicker, 1);
        databasePanel.Children.Add(_mySqlPicker);
        _sqlServerPicker.AlignDatabaseListWith(_mySqlPicker, databasePanel);
        _databasePanel = databasePanel;
        var databaseScroll = new ScrollViewer
        {
            Content = databasePanel,
            MaxHeight = 500,
            Padding = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled
        };
        ScrollWheelSupport.Attach(databaseScroll);
        var databaseField = PageFactory.Field("BASES DE DATOS A INCLUIR (OPCIONAL)", databaseScroll); Grid.SetRow(databaseField, 3); Grid.SetColumnSpan(databaseField, 2); fields.Children.Add(databaseField);
        var destinationPanel = new StackPanel { Spacing = 8 };
        destinationPanel.Children.Add(PageFactory.Field("DÓNDE GUARDAR LA COPIA", _destinationProvider));
        destinationPanel.Children.Add(PageFactory.Text("Elige disco local, OneDrive o Google Drive. Este destino se aplica a todos los elementos incluidos en la tarea.", 11, false, "TextSecondaryBrush"));
        var destinationRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        destinationRow.Children.Add(_destination);
        _browseDestination = PageFactory.Secondary("Examinar…", BrowseDestination_Click);
        Grid.SetColumn(_browseDestination, 1);
        destinationRow.Children.Add(_browseDestination);
        destinationPanel.Children.Add(PageFactory.Field("CARPETA LOCAL / ÁREA TEMPORAL", destinationRow));
        destinationPanel.Children.Add(_destinationStatus);
        destinationPanel.Children.Add(PageFactory.Field("DESTINOS ADICIONALES", _additionalDestinations));
        fields.Children.Add(destinationPanel); _postDatabaseFields.Add(destinationPanel);
        var formatPanel = new StackPanel { Spacing = 8 };
        var formatRow = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        formatRow.Children.Add(PageFactory.Field("FORMATO", _format)); var levelField = PageFactory.Field("COMPRESIÓN", _level); Grid.SetColumn(levelField, 1); formatRow.Children.Add(levelField);
        formatPanel.Children.Add(formatRow);
        var zipEncryption = new StackPanel { Spacing = 6 };
        zipEncryption.Children.Add(_protectZip);
        zipEncryption.Children.Add(_zipPassword);
        zipEncryption.Children.Add(_zipPasswordHint);
        formatPanel.Children.Add(zipEncryption);
        fields.Children.Add(formatPanel); _postDatabaseFields.Add(formatPanel);
        var typePanel = new StackPanel { Spacing = 6 }; typePanel.Children.Add(PageFactory.Label("TIPO DE COPIA"));
        var typeRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        typeRow.Children.Add(_kind);
        var kindHelp = PageFactory.Secondary("?", ShowBackupKindsHelp); kindHelp.Width = 40; kindHelp.MinWidth = 40;
        AutomationProperties.SetName(kindHelp, "Explicación de los tipos de copia");
        Grid.SetColumn(kindHelp, 1); typeRow.Children.Add(kindHelp); typePanel.Children.Add(typeRow);
        var retentionPanel = new StackPanel { Spacing = 5 };
        retentionPanel.Children.Add(PageFactory.Field("COPIAS A CONSERVAR", _retention));
        retentionPanel.Children.Add(PageFactory.Text("Las copias de esta tarea se guardan en una subcarpeta con su nombre dentro de cada destino.", 10, false, "TextSecondaryBrush"));
        var options = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        options.Children.Add(typePanel); Grid.SetColumn(retentionPanel, 1); options.Children.Add(retentionPanel); fields.Children.Add(options); _postDatabaseFields.Add(options);
        var preField = (FrameworkElement)ScriptField("SCRIPT ANTES DE LA COPIA", _preScript, _preScriptArguments); fields.Children.Add(preField); _postDatabaseFields.Add(preField);
        var postField = (FrameworkElement)ScriptField("SCRIPT DESPUÉS DE LA COPIA", _postScript, _postScriptArguments); fields.Children.Add(postField); _postDatabaseFields.Add(postField);
        var accountFields = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        _runAsUser.IsReadOnly = true;
        accountFields.Children.Add(PageFactory.Field("CUENTA DE WINDOWS", _runAsUser));
        var passwordField = PageFactory.Field("CONTRASEÑA DE WINDOWS", _windowsPassword);
        Grid.SetColumn(passwordField, 1); accountFields.Children.Add(passwordField);
        fields.Children.Add(accountFields); _postDatabaseFields.Add(accountFields);
        var credentialNote = PageFactory.Text("Windows conservará la credencial de forma segura para ejecutar esta tarea aunque la cuenta cierre sesión. Cada usuario debe programar sus propias tareas desde su sesión.", 11, false, "TextSecondaryBrush");
        var mailPanel = new StackPanel { Spacing = 8 };
        mailPanel.Children.Add(_sendEmail);
        mailPanel.Children.Add(PageFactory.Field("DIRECCIÓN(ES) DE DESTINO", _emailRecipients));
        _emailRecipients.IsEnabled = false;
        _sendEmail.Checked += (_, _) => _emailRecipients.IsEnabled = true;
        _sendEmail.Unchecked += (_, _) => _emailRecipients.IsEnabled = false;
        fields.Children.Add(mailPanel); _postDatabaseFields.Add(mailPanel);
        fields.Children.Add(credentialNote); _postDatabaseFields.Add(credentialNote);
        _kind.SelectionChanged += (_, _) => { if (_kind.SelectedIndex > 0) { _format.SelectedIndex = 0; _format.IsEnabled = false; } else _format.IsEnabled = true; };
        _frequency.SelectionChanged += (_, _) => UpdateWeekdayOptions(selectDefault: true);
        UpdateDatabaseFields();
        _destinationProvider.SelectionChanged += (_, _) => UpdateDestinationFields();
        _format.SelectionChanged += (_, _) => UpdateZipEncryptionFields();
        _protectZip.Checked += (_, _) => UpdateZipEncryptionFields();
        _protectZip.Unchecked += (_, _) => UpdateZipEncryptionFields();
        var savedTasksHeading = PageFactory.Section("Tareas guardadas", "Cada tarea se ejecuta con la cuenta de Windows que la creó y puede editarse, duplicarse, ejecutarse ahora, pausarse o eliminarse.");
        _saveButton = PageFactory.Primary("Crear tarea", Save_Click);
        var cancelButton = PageFactory.Secondary("Cancelar", (_, _) =>
        {
            ResetForm();
            savedTasksHeading.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, VerticalOffset = 12 });
        });
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        footer.Children.Add(_saveButton);
        footer.Children.Add(cancelButton);
        fields.Children.Add(footer); _postDatabaseFields.Add(footer);
        _enabled.Checked += (_, _) => UpdateScheduleControls();
        _enabled.Unchecked += (_, _) => UpdateScheduleControls();
        UpdateScheduleControls();
        UpdateDatabaseFields();
        UpdateDestinationFields();
        UpdateWeekdayOptions(selectDefault: false);
        var schedulePanel = new StackPanel { Spacing = 8 };
        schedulePanel.Children.Add(savedTasksHeading);
        var taskActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _removeSelectedTasks = PageFactory.Secondary("Quitar seleccionadas", RemoveSelectedTasks_Click);
        _removeAllTasks = PageFactory.Secondary("Quitar todos", RemoveAllTasks_Click);
        _exportSelectedTasks = PageFactory.Secondary("Exportar seleccionadas…", ExportSelectedTasks_Click);
        _importTasks = PageFactory.Secondary("Importar tareas…", ImportTasks_Click);
        _removeSelectedTasks.IsEnabled = false;
        _removeAllTasks.IsEnabled = false;
        _exportSelectedTasks.IsEnabled = false;
        taskActions.Children.Add(_removeSelectedTasks);
        taskActions.Children.Add(_removeAllTasks);
        taskActions.Children.Add(_exportSelectedTasks);
        taskActions.Children.Add(_importTasks);
        schedulePanel.Children.Add(taskActions);
        schedulePanel.Children.Add(_list);
        root.Children.Add(PageFactory.Card(schedulePanel));
        _configureHeading.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(_configureHeading);
        var scheduleCard = PageFactory.Card(fields);
        root.Children.Add(scheduleCard);
        Content = root;
        _executionStatusTimer.Tick += (_, _) => RefreshExecutionStatus();
        Unloaded += (_, _) => _executionStatusTimer.Stop();
        Loaded += SchedulePage_Loaded;
        LoadSchedules();
    }

    public void StartNewTask()
    {
        if (_editingTaskId is not null) ResetForm();
        _name.Focus(FocusState.Programmatic);
        _configureHeading.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, VerticalOffset = 12 });
    }

    private string CurrentTime => $"{(int)_timeHour.Value:00}:{(int)_timeMinute.Value:00}";

    private void AddTimeSegment(Grid editor, NumberBox input, int column, bool isHour)
    {
        input.Width = 96;
        input.HorizontalContentAlignment = HorizontalAlignment.Center;
        input.Header = null;
        var label = PageFactory.Text(isHour ? "Horas" : "Minutos", 12, false, "TextSecondaryBrush");
        label.Margin = new Thickness(0, 0, 0, 4);
        Grid.SetColumn(label, column);
        Grid.SetRow(label, 0);
        editor.Children.Add(label);
        Grid.SetColumn(input, column);
        Grid.SetRow(input, 1);
        editor.Children.Add(input);
    }

    private void SetTime(string? value)
    {
        var time = TimeOnly.TryParse(value, out var parsed) ? parsed : new TimeOnly(22, 0);
        _timeHour.Value = time.Hour;
        _timeMinute.Value = time.Minute;
    }

    private void LoadSchedules()
    {
        _currentScheduleItems = ScheduleService.LoadBackups().OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        UpdateExecutionState(_currentScheduleItems);
        RenderSchedules(_currentScheduleItems);
    }

    private void RefreshExecutionStatus()
    {
        if (UpdateExecutionState(_currentScheduleItems)) RenderSchedules(_currentScheduleItems);
    }

    private bool UpdateExecutionState(IReadOnlyList<ScheduledBackup> tasks)
    {
        var running = tasks
            .Where(task => _activeRunCancellations.ContainsKey(task.Id) || WindowsTaskScheduler.IsTaskRunning(task.Id))
            .Select(task => task.Id)
            .ToHashSet();
        var stopping = running.Where(id =>
            WindowsTaskScheduler.IsStopRequested(id) ||
            _activeRunCancellations.TryGetValue(id, out var cancellation) && cancellation.IsCancellationRequested).ToHashSet();
        if (_runningTaskIds.SetEquals(running) && _stoppingTaskIds.SetEquals(stopping)) return false;
        _runningTaskIds.Clear();
        _runningTaskIds.UnionWith(running);
        _stoppingTaskIds.Clear();
        _stoppingTaskIds.UnionWith(stopping);
        return true;
    }

    private void RenderSchedules(IReadOnlyList<ScheduledBackup> tasks)
    {
        _selectedTaskIds.IntersectWith(tasks.Select(item => item.Id));
        _list.Items.Clear();
        foreach (var task in tasks) _list.Items.Add(BuildRow(task));
        UpdateTaskRemovalButtons();
    }

    private async void SchedulePage_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_executionStatusTimer.IsEnabled) _executionStatusTimer.Start();
        if (_schedulerCheckStarted) return;
        _schedulerCheckStarted = true;
        var scheduledTasks = ScheduleService.LoadBackups().Where(task => task.Enabled).ToArray();
        var missingIds = await Task.Run(() => scheduledTasks
            .Where(task => WindowsTaskScheduler.IsRegistered(task.Id) == false)
            .Select(task => task.Id)
            .ToArray());
        _missingSchedulerTaskIds.Clear();
        _missingSchedulerTaskIds.UnionWith(missingIds);
        LoadSchedules();
    }

    private UIElement BuildRow(ScheduledBackup task)
    {
        var grid = new Grid { Padding = new Thickness(12, 10, 12, 10), ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var selection = new CheckBox { Tag = task.Id, IsChecked = _selectedTaskIds.Contains(task.Id), Width = 24, MinWidth = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(selection, $"Seleccionar tarea {task.Name}");
        selection.Checked += TaskSelection_Changed;
        selection.Unchecked += TaskSelection_Changed;
        grid.Children.Add(selection);
        var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Background = PageFactory.Brush("AccentSoftBrush"), Child = new FontIcon { Glyph = "\uE787", Foreground = PageFactory.Brush("AccentBrush"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        Grid.SetColumn(icon, 1); grid.Children.Add(icon);
        var source = task.Request.Sources.Count switch
        {
            0 when HasDatabases(task.Request) => DescribeDatabases(task.Request),
            0 => task.Request.SourceLocation ?? "Origen no disponible",
            1 when HasDatabases(task.Request) => $"1 archivo/carpeta + {DescribeDatabases(task.Request)}",
            1 => task.Request.Sources[0],
            var count when HasDatabases(task.Request) => $"{count} archivos/carpetas + {DescribeDatabases(task.Request)}",
            var count => $"{count} archivos y carpetas"
        };
        var days = task.Frequency == "Cada semana" ? $" · {FormatWeekdays(task.WeekdayMask, task.CreatedAt == default ? DateTime.Now.DayOfWeek : task.CreatedAt.LocalDateTime.DayOfWeek)}" : string.Empty;
        var missingFromScheduler = task.Enabled && _missingSchedulerTaskIds.Contains(task.Id);
        var schedule = missingFromScheduler
            ? "Error · No está registrada en el Programador de tareas de Windows"
            : task.Enabled ? $"Programada · {task.Frequency}{days} · {task.Time}" : "Manual · sin ejecución automática";
        var destination = task.Request.DestinationProvider switch
        {
            BackupDestinationProvider.OneDrive => $"OneDrive · {CloudStorageService.GetDestinationPath(CloudProvider.OneDrive, task.Name)}",
            BackupDestinationProvider.GoogleDrive => $"Google Drive · {CloudStorageService.GetDestinationPath(CloudProvider.GoogleDrive, task.Name)}",
            _ => Path.Combine(task.Request.Destination, BackupService.SafeTaskFolderName(task.Name))
        };
        if (task.Request.AdditionalDestinations is { Count: > 0 } additional)
        {
            var extraNames = additional.Select(target => target.Provider switch
            {
                BackupDestinationProvider.Local => $"Disco local · {Path.Combine(target.Destination ?? "", BackupService.SafeTaskFolderName(task.Name))}",
                BackupDestinationProvider.OneDrive => $"OneDrive · {CloudStorageService.GetDestinationPath(CloudProvider.OneDrive, task.Name)}",
                _ => $"Google Drive · {CloudStorageService.GetDestinationPath(CloudProvider.GoogleDrive, task.Name)}"
            });
            destination += " + " + string.Join(", ", extraNames);
        }
        var details = new StackPanel { Spacing = 3 };
        details.Children.Add(PageFactory.Text(task.Name, 12, true));
        details.Children.Add(PageFactory.Text(schedule, 10, missingFromScheduler, missingFromScheduler ? "RedBrush" : task.Enabled ? "AccentBrush" : "TextSecondaryBrush"));
        if (missingFromScheduler)
            details.Children.Add(PageFactory.Text("La tarea sigue guardada en YBackup, pero Windows no la ejecutará automáticamente. Puedes volver a registrarla.", 10, false, "TextSecondaryBrush"));
        details.Children.Add(PageFactory.Text($"Origen: {source} · Destino: {destination}", 10, false, "TextSecondaryBrush"));
        var isRunning = _runningTaskIds.Contains(task.Id);
        var isStopping = _stoppingTaskIds.Contains(task.Id);
        if (isRunning)
            details.Children.Add(PageFactory.Text(isStopping ? "Deteniendo ejecución…" : "Ejecución en curso…", 10, true, "AccentBrush"));
        var taskRuns = TaskRunHistory.GetForTask(task.Id);
        var lastRun = taskRuns.FirstOrDefault();
        if (lastRun is not null)
            details.Children.Add(PageFactory.Text($"Última ejecución: {lastRun.Outcome.ToLowerInvariant()} · {lastRun.FinishedAt.LocalDateTime:dd/MM/yyyy HH:mm} · {FormatDuration(TimeSpan.FromSeconds(lastRun.DurationSeconds))}", 10, false, lastRun.Outcome == "Correcta" ? "GreenBrush" : lastRun.Outcome == "Fallida" ? "RedBrush" : "TextSecondaryBrush"));
        Grid.SetColumn(details, 2); grid.Children.Add(details);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var history = PageFactory.Secondary($"Historial ({taskRuns.Count})", History_Click); history.Tag = task.Id; history.Height = 40; history.MinHeight = 40; actions.Children.Add(history);
        var run = TaskActionIcon(isRunning ? "\uE71A" : "\uE768", isStopping ? "Deteniendo…" : isRunning ? "Detener" : "Ejecutar ahora", isRunning ? StopTask_Click : RunNow_Click, task.Id);
        run.IsEnabled = !isStopping;
        actions.Children.Add(run);
        var edit = TaskActionIcon("\uE70F", "Editar", (_, _) =>
        {
            try { EditTask(task); }
            catch (Exception ex)
            {
                ActivityLog.Add($"No se pudo abrir la tarea «{task.Name}» para editarla: {ex}", "Error", "Interfaz");
                ShowError($"No se pudo abrir la tarea para editarla. Se registró el error.\n{ex.Message}");
            }
        }); actions.Children.Add(edit);
        var duplicate = TaskActionIcon("\uE8C8", "Duplicar", DuplicateTask_Click, task.Id); actions.Children.Add(duplicate);
        var toggle = missingFromScheduler
            ? TaskActionIcon("\uE72C", "Reparar programación", RepairSchedule_Click, task.Id)
            : TaskActionIcon(task.Enabled ? "\uE769" : "\uE768", task.Enabled ? "Pausar" : "Programar", ToggleSchedule_Click, task.Id);
        actions.Children.Add(toggle);
        var remove = TaskActionIcon("\uE74D", "Eliminar", async (_, _) =>
        {
            if (!await ConfirmTaskRemovalAsync("Eliminar tarea", $"Se eliminará la tarea «{task.Name}» y su programación de Windows. ¿Quieres continuar?")) return;
            try { ScheduleService.RemoveBackup(task.Id); _selectedTaskIds.Remove(task.Id); if (_editingTaskId == task.Id) ResetForm(); LoadSchedules(); }
            catch (Exception ex) { ShowError(ex.Message); }
        }); actions.Children.Add(remove);
        Grid.SetColumn(actions, 3); grid.Children.Add(actions);
        return new Border
        {
            Background = PageFactory.Brush("SurfaceAltBrush"),
            BorderBrush = PageFactory.Brush("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 6),
            Child = grid
        };
    }

    private static Button TaskActionIcon(string glyph, string label, RoutedEventHandler click, Guid? taskId = null)
    {
        var button = PageFactory.Secondary("", click);
        button.Content = new FontIcon { Glyph = glyph, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe MDL2 Assets"), FontSize = 15 };
        button.Width = 38;
        button.MinWidth = 38;
        button.Height = 40;
        button.MinHeight = 40;
        button.Padding = new Thickness(0);
        if (taskId is Guid id) button.Tag = id;
        var localizedLabel = LocalizationService.Translate(label);
        ToolTipService.SetToolTip(button, localizedLabel);
        AutomationProperties.SetName(button, localizedLabel);
        return button;
    }

    private async void DuplicateTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        var task = ScheduleService.LoadBackups().FirstOrDefault(item => item.Id == id);
        if (task is null) { ShowError("La tarea seleccionada ya no existe."); return; }

        string? password = null;
        if (task.Enabled)
        {
            var passwordBox = new PasswordBox { PlaceholderText = "Contraseña de Windows" };
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(PageFactory.Text($"La copia conservará la programación de «{task.Name}». Windows necesita la contraseña de {task.RunAsUser ?? WindowsIdentity.GetCurrent().Name} para registrar esta tarea; YBackup no la guarda.", 12));
            content.Children.Add(passwordBox);
            var dialog = new ContentDialog
            {
                Title = "Duplicar tarea programada",
                Content = content,
                PrimaryButtonText = "Duplicar",
                CloseButtonText = "Cancelar",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = MainWindow.ActiveTheme,
                XamlRoot = XamlRoot
            };
            if (await dialog.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
            password = passwordBox.Password;
            if (string.IsNullOrEmpty(password)) { ShowError("Introduce la contraseña de Windows para registrar la copia programada."); return; }
        }

        try
        {
            var duplicate = ScheduleService.DuplicateBackup(id, password);
            ActivityLog.Add($"Tarea «{task.Name}» duplicada como «{duplicate.Name}».", "Información", "Programación");
            LoadSchedules();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError($"No se pudo duplicar «{task.Name}»: {ex.Message}");
        }
    }

    private async void History_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        var task = ScheduleService.LoadBackups().FirstOrDefault(item => item.Id == id);
        if (task is null) { ShowError("La tarea seleccionada ya no existe."); return; }
        var records = TaskRunHistory.GetForTask(id).ToList();
        var selectedRunIds = new HashSet<Guid>();
        var entries = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
        var confirmBeforeDelete = !bool.TryParse(Preferences.Get("Behavior.ConfirmDeletion", "true"), out var confirmSetting) || confirmSetting;
        var confirmationText = PageFactory.Text("", 12, false, "TextPrimaryBrush");
        var statusText = PageFactory.Text("", 12, false, "RedBrush");
        statusText.Visibility = Visibility.Collapsed;
        Func<Task>? pendingDelete = null;
        var confirmationPanel = new StackPanel { Spacing = 8, Padding = new Thickness(12), Visibility = Visibility.Collapsed };
        confirmationPanel.Children.Add(confirmationText);
        var confirmationButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var confirmDeleteButton = PageFactory.Primary("Borrar", async (_, _) =>
        {
            var action = pendingDelete;
            pendingDelete = null;
            confirmationPanel.Visibility = Visibility.Collapsed;
            if (action is not null) await action();
        });
        var cancelDeleteButton = PageFactory.Secondary("Cancelar", (_, _) =>
        {
            pendingDelete = null;
            confirmationPanel.Visibility = Visibility.Collapsed;
        });
        confirmationButtons.Children.Add(confirmDeleteButton);
        confirmationButtons.Children.Add(cancelDeleteButton);
        confirmationPanel.Children.Add(confirmationButtons);
        void AskToDelete(string prompt, Func<Task> action)
        {
            statusText.Visibility = Visibility.Collapsed;
            if (!confirmBeforeDelete)
            {
                _ = action();
                return;
            }
            confirmationText.Text = prompt;
            pendingDelete = action;
            confirmationPanel.Visibility = Visibility.Visible;
        }
        Button removeSelected = null!;
        Button removeAll = null!;
        async Task DeleteSelectedAsync(Guid[] runIds)
        {
            try
            {
                TaskRunHistory.RemoveForTask(id, runIds);
                records.RemoveAll(record => runIds.Contains(record.Id));
                selectedRunIds.Clear();
                RefreshHistoryRows();
                LoadSchedules();
            }
            catch (Exception ex)
            {
                statusText.Text = $"No se pudieron borrar las ejecuciones: {ex.Message}";
                statusText.Visibility = Visibility.Visible;
            }
            await Task.CompletedTask;
        }
        async Task DeleteAllAsync()
        {
            try
            {
                TaskRunHistory.ClearForTask(id);
                records.Clear();
                selectedRunIds.Clear();
                RefreshHistoryRows();
                LoadSchedules();
            }
            catch (Exception ex)
            {
                statusText.Text = $"No se pudo borrar el historial: {ex.Message}";
                statusText.Visibility = Visibility.Visible;
            }
            await Task.CompletedTask;
        }
        removeSelected = PageFactory.Secondary("Borrar seleccionados", async (_, _) =>
        {
            var ids = selectedRunIds.ToArray();
            if (ids.Length == 0) return;
            AskToDelete($"Se eliminarán {ids.Length} ejecución(es) del historial de «{task.Name}». ¿Quieres continuar?", () => DeleteSelectedAsync(ids));
        });
        removeSelected.IsEnabled = false;
        removeAll = PageFactory.Secondary("Borrar todos", async (_, _) =>
        {
            if (records.Count == 0) return;
            AskToDelete($"Se borrarán todas las ejecuciones registradas de «{task.Name}». ¿Quieres continuar?", DeleteAllAsync);
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(removeSelected);
        actions.Children.Add(removeAll);
        const double contentWidth = 552;
        var scroll = new ScrollViewer
        {
            Content = entries,
            MaxHeight = 420,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 0, 16, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled
        };
        ScrollWheelSupport.Attach(scroll);
        var content = new Grid { RowSpacing = 10, MaxWidth = contentWidth, HorizontalAlignment = HorizontalAlignment.Stretch };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(actions);
        Grid.SetRow(confirmationPanel, 1);
        content.Children.Add(confirmationPanel);
        Grid.SetRow(statusText, 2);
        content.Children.Add(statusText);
        Grid.SetRow(scroll, 3);
        content.Children.Add(scroll);
        void RefreshHistoryRows()
        {
            entries.Children.Clear();
            removeSelected.IsEnabled = selectedRunIds.Count > 0;
            removeAll.IsEnabled = records.Count > 0;
            if (records.Count == 0)
            {
                entries.Children.Add(PageFactory.Text("Esta tarea todavía no tiene ejecuciones registradas. Al ejecutarla manualmente o por horario, aquí aparecerán sus resultados.", 12, false, "TextSecondaryBrush"));
                return;
            }
            foreach (var record in records)
            {
                var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
                var selection = new CheckBox { Tag = record.Id, IsChecked = selectedRunIds.Contains(record.Id), Width = 28, MinWidth = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, VerticalContentAlignment = VerticalAlignment.Top };
                selection.Checked += (_, _) => { selectedRunIds.Add(record.Id); removeSelected.IsEnabled = selectedRunIds.Count > 0; };
                selection.Unchecked += (_, _) => { selectedRunIds.Remove(record.Id); removeSelected.IsEnabled = selectedRunIds.Count > 0; };
                var card = new StackPanel { Spacing = 5 };
                card.Children.Add(PageFactory.Text($"{record.Outcome} · {record.StartedAt.LocalDateTime:dd/MM/yyyy HH:mm:ss}", 12, true, record.Outcome == "Correcta" ? "GreenBrush" : record.Outcome == "Fallida" ? "RedBrush" : "TextPrimaryBrush"));
                card.Children.Add(PageFactory.Text($"Inicio: {record.StartedAt.LocalDateTime:dd/MM/yyyy HH:mm:ss}     Fin: {record.FinishedAt.LocalDateTime:dd/MM/yyyy HH:mm:ss}", 11, false, "TextSecondaryBrush"));
                card.Children.Add(PageFactory.Text($"Duración: {FormatDuration(TimeSpan.FromSeconds(record.DurationSeconds))}" + (record.FilesProcessed is int count ? $"     Archivos procesados: {count:N0}" : ""), 11, false, "TextSecondaryBrush"));
                card.Children.Add(PageFactory.Text(record.Summary, 11, false, "TextSecondaryBrush"));
                if (!string.IsNullOrWhiteSpace(record.OutputPath)) card.Children.Add(PageFactory.Text($"Archivo o destino: {record.OutputPath}", 10, false, "TextSecondaryBrush"));
                var rowActions = new Grid { ColumnSpacing = 0, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch, RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }, new RowDefinition { Height = GridLength.Auto } } };
                rowActions.Children.Add(selection);
                if (ExecutionDetailsLog.Find(record.Id) is not null)
                {
                    var more = PageFactory.Secondary("Más información", async (_, _) => await RunDetailsDialog.ShowAsync(XamlRoot, record.Id, $"Archivos de la ejecución · {record.TaskName}"));
                    more.HorizontalAlignment = HorizontalAlignment.Right;
                    Grid.SetRow(more, 2);
                    rowActions.Children.Add(more);
                }
                row.Children.Add(card);
                Grid.SetColumn(rowActions, 1);
                row.Children.Add(rowActions);
                entries.Children.Add(PageFactory.Card(row, new Thickness(14)));
            }
        }
        RefreshHistoryRows();
        scroll.UpdateLayout();
        var owner = App.CurrentWindow;
        if (owner is not null) await owner.ShowCenteredModalAsync($"Historial de «{task.Name}»", content);
        LoadSchedules();
    }

    private static string FormatDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? $"{(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}"
        : $"{duration.Minutes:00}:{duration.Seconds:00}";

    private static string FormatElapsed(TimeSpan duration) => $"{(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";

    private void TaskSelection_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: Guid id } checkBox)
        {
            if (checkBox.IsChecked == true) _selectedTaskIds.Add(id);
            else _selectedTaskIds.Remove(id);
            UpdateTaskRemovalButtons();
        }
    }

    private void UpdateTaskRemovalButtons()
    {
        if (_removeSelectedTasks is not null) _removeSelectedTasks.IsEnabled = _selectedTaskIds.Count > 0;
        if (_removeAllTasks is not null) _removeAllTasks.IsEnabled = _list.Items.Count > 0;
        if (_exportSelectedTasks is not null) _exportSelectedTasks.IsEnabled = _selectedTaskIds.Count > 0;
    }

    private async void ExportSelectedTasks_Click(object sender, RoutedEventArgs e)
    {
        var ids = _selectedTaskIds.ToArray();
        if (ids.Length == 0) return;
        try
        {
            var window = App.CurrentWindow ?? throw new InvalidOperationException("No se encontró la ventana principal.");
            var picker = new FileSavePicker { SuggestedFileName = $"YBackup-tareas-{DateTime.Now:yyyyMMdd-HHmm}" };
            picker.FileTypeChoices.Add("Tareas de YBackup", new List<string> { ".ybtasks" });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            var export = ScheduleService.CreateExport(ids);
            await File.WriteAllTextAsync(file.Path, JsonSerializer.Serialize(export, new JsonSerializerOptions { WriteIndented = true }));
            await new ContentDialog
            {
                Title = "Tareas exportadas",
                Content = $"Se exportaron {export.Tasks.Count} tareas. Por seguridad, el archivo no incluye la contraseña del ZIP, las credenciales de las bases de datos ni la contraseña de Windows. Las tareas importadas quedarán sin programar.",
                CloseButtonText = "Entendido", XamlRoot = XamlRoot
            }.PrepareForLanguage().ShowAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            ShowError($"No se pudieron exportar las tareas: {ex.Message}");
        }
    }

    private async void ImportTasks_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var window = App.CurrentWindow ?? throw new InvalidOperationException("No se encontró la ventana principal.");
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".ybtasks");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            var info = new FileInfo(file.Path);
            if (info.Length > 2 * 1024 * 1024) throw new InvalidDataException("El archivo de tareas supera el tamaño máximo de 2 MB.");
            var document = JsonSerializer.Deserialize<ScheduledBackupExport>(await File.ReadAllTextAsync(file.Path))
                ?? throw new InvalidDataException("El archivo no contiene una exportación válida de YBackup.");
            if (document.Version != 1 || document.Tasks is null || document.Tasks.Count is < 1 or > 200)
                throw new InvalidDataException("El archivo no contiene entre 1 y 200 tareas compatibles.");
            var confirmation = new ContentDialog
            {
                Title = "Importar tareas",
                Content = $"Se importarán {document.Tasks.Count} tareas como tareas manuales. Las conexiones de bases de datos y contraseñas ZIP se han omitido por seguridad; revisa cada tarea y completa esas credenciales antes de ejecutarla. ¿Quieres continuar?",
                PrimaryButtonText = "Importar tareas", CloseButtonText = "Cancelar",
                DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot
            };
            if (await confirmation.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
            var imported = ScheduleService.ImportExport(document);
            _selectedTaskIds.Clear();
            LoadSchedules();
            await new ContentDialog { Title = "Importación completada", Content = $"Se importaron {imported.Count} tareas. No se programarán en Windows hasta que las revises y las actives.", CloseButtonText = "Entendido", XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException)
        {
            ShowError($"No se pudieron importar las tareas: {ex.Message}");
        }
    }

    private async void RemoveSelectedTasks_Click(object sender, RoutedEventArgs e)
    {
        var selected = _selectedTaskIds.ToArray();
        if (selected.Length == 0 || !await ConfirmTaskRemovalAsync("Quitar tareas seleccionadas", $"Se eliminarán {selected.Length} tarea(s) guardada(s) y su programación de Windows. ¿Quieres continuar?")) return;
        try
        {
            foreach (var id in selected) ScheduleService.RemoveBackup(id);
            if (_editingTaskId is Guid editingId && selected.Contains(editingId)) ResetForm();
            _selectedTaskIds.Clear();
            LoadSchedules();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async void RemoveAllTasks_Click(object sender, RoutedEventArgs e)
    {
        var tasks = ScheduleService.LoadBackups();
        if (tasks.Count == 0 || !await ConfirmTaskRemovalAsync("Quitar todas las tareas", $"Se eliminarán las {tasks.Count} tareas guardadas y sus programaciones de Windows. ¿Quieres continuar?")) return;
        try
        {
            foreach (var task in tasks) ScheduleService.RemoveBackup(task.Id);
            if (_editingTaskId is not null) ResetForm();
            _selectedTaskIds.Clear();
            LoadSchedules();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async Task<bool> ConfirmTaskRemovalAsync(string title, string message)
    {
        if (bool.TryParse(Preferences.Get("Behavior.ConfirmDeletion", "true"), out var enabled) && !enabled) return true;
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            PrimaryButtonText = "Quitar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        return await dialog.PrepareForLanguage().ShowAsync() == ContentDialogResult.Primary;
    }

    private void EditTask(ScheduledBackup task)
    {
        _editingTaskId = task.Id;
        _editingCreatedAt = task.CreatedAt;
        _name.Text = task.Name;
        ClearSources();
        var savedSources = task.Request.Sources.Count > 0 ? task.Request.Sources : string.IsNullOrWhiteSpace(task.Request.SourceLocation) ? Array.Empty<string>() : new[] { task.Request.SourceLocation };
        foreach (var source in savedSources)
        {
            AddSource(source);
            if (task.Request.NonRecursiveSources?.Contains(source, StringComparer.OrdinalIgnoreCase) == true) _recursiveSources[source] = false;
        }
        RefreshSourceList();
        _destinationProvider.SelectedIndex = task.Request.DestinationProvider switch { BackupDestinationProvider.OneDrive => 1, BackupDestinationProvider.GoogleDrive => 2, _ => 0 };
        if (task.Request.DestinationProvider != BackupDestinationProvider.Local) _localDestinationValue = "";
        _destination.Text = task.Request.DestinationProvider == BackupDestinationProvider.Local ? task.Request.Destination : CloudStorageService.StageDirectory(task.Request.DestinationProvider == BackupDestinationProvider.OneDrive ? CloudProvider.OneDrive : CloudProvider.GoogleDrive);
        _preScript.Text = task.Request.PreScript ?? "";
        _preScriptArguments.Text = task.Request.PreScriptArguments ?? "";
        _postScript.Text = task.Request.PostScript ?? "";
        _postScriptArguments.Text = task.Request.PostScriptArguments ?? "";
        _sendEmail.IsChecked = task.Request.SendEmailOnCompletion;
        _emailRecipients.Text = task.Request.EmailRecipients ?? "";
        _emailRecipients.IsEnabled = task.Request.SendEmailOnCompletion;
        _retention.Text = task.Request.RetentionCount.ToString();
        _frequency.SelectedIndex = task.Frequency switch { "Cada semana" => 1, "Cada mes" => 2, _ => 0 };
        foreach (var day in _weekdayChecks) day.IsChecked = false;
        if (task.Frequency == "Cada semana")
        {
            var fallbackDay = task.CreatedAt == default ? DateTime.Now.DayOfWeek : task.CreatedAt.LocalDateTime.DayOfWeek;
            SetWeekdayMask(task.WeekdayMask, fallbackDay);
        }
        UpdateWeekdayOptions(selectDefault: false);
        SetTime(task.Time);
        _runAsUser.Text = task.RunAsUser ?? WindowsIdentity.GetCurrent().Name;
        _windowsPassword.Password = "";
        _enabled.IsChecked = task.Enabled;
        _format.SelectedIndex = task.Request.Compression == CompressionKind.Zip ? 0 : 1;
        _level.SelectedIndex = task.Request.Level switch { CompressionLevel.Fast => 1, CompressionLevel.Maximum => 2, _ => 0 };
        _editingZipPassword = task.Request.Password;
        _protectZip.IsChecked = !string.IsNullOrEmpty(_editingZipPassword);
        _zipPassword.Password = "";
        _kind.SelectedIndex = task.Request.Kind switch { BackupKind.Differential => 1, BackupKind.Incremental => 2, _ => 0 };
        _databaseSelections.Clear();
        if (task.Request.DatabaseSelections is { Count: > 0 }) _databaseSelections.AddRange(task.Request.DatabaseSelections);
        else if (task.Request.DatabaseEngine != DatabaseEngine.None && !string.IsNullOrWhiteSpace(task.Request.ConnectionString) && !string.IsNullOrWhiteSpace(task.Request.DatabaseName))
            _databaseSelections.Add(new DatabaseBackupSelection(task.Request.DatabaseEngine, task.Request.ConnectionString, new[] { task.Request.DatabaseName }));
        _sqlServerPicker.LoadSelections(_databaseSelections);
        _mySqlPicker.LoadSelections(_databaseSelections);
        RefreshDatabaseSelections();
        UpdateDatabaseFields();
        UpdateZipEncryptionFields();
        UpdateDestinationFields();
        _additionalDestinations.Load(task.Request.AdditionalDestinations);
        _format.IsEnabled = task.Request.Kind == BackupKind.Full;
        _saveButton.Content = "Guardar cambios";
        UpdateScheduleControls();
        _name.Focus(FocusState.Programmatic);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_sqlServerPicker.HasStaleSelection || _mySqlPicker.HasStaleSelection) { ShowError("Has cambiado una conexión después de cargar sus bases. Vuelve a cargar las bases de ese servidor antes de guardar la tarea."); return; }
        var databaseSelections = _sqlServerPicker.Selections.Concat(_mySqlPicker.Selections).ToArray();
        var databaseTask = databaseSelections.Length > 0;
        if (string.IsNullOrWhiteSpace(_name.Text) || string.IsNullOrWhiteSpace(_destination.Text) || (!databaseTask && _sources.Count == 0))
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(_name.Text)) missing.Add("un nombre para la tarea");
            if (!databaseTask && _sources.Count == 0) missing.Add("al menos un archivo o carpeta de origen");
            if (string.IsNullOrWhiteSpace(_destination.Text)) missing.Add(_destinationProvider.SelectedIndex == 0 ? "la carpeta de destino local" : "la cuenta cloud autorizada/configurada en Destinos");
            ShowError("Completa estos campos antes de crear la tarea:\n• " + string.Join("\n• ", missing));
            return;
        }
        if (_sources.Any(path => !File.Exists(path) && !Directory.Exists(path))) { ShowError("Uno o más orígenes ya no existen. Quita las rutas que faltan y vuelve a añadirlas."); return; }
        if (_enabled.IsChecked == true && !TimeOnly.TryParse(CurrentTime, out _)) { ShowError("Indica una hora válida (HH:mm) para programar la tarea."); return; }
        if (_enabled.IsChecked == true && string.IsNullOrEmpty(_windowsPassword.Password)) { ShowError("Introduce la contraseña de Windows de tu cuenta. Windows la necesita para ejecutar esta tarea cuando la sesión esté cerrada."); return; }
        if (_format.SelectedIndex == 0 && _level.SelectedIndex < 0) { ShowError("Selecciona un nivel de compresión."); return; }
        var frequency = _frequency.SelectedItem?.ToString() ?? "Todos los días";
        var weekdayMask = frequency == "Cada semana" ? GetSelectedWeekdayMask() : 0;
        if (frequency == "Cada semana" && weekdayMask == 0) { ShowError("Selecciona al menos un día para la tarea semanal."); return; }
        ScheduledBackup? taskToSave = null;
        try
        {
            if (!int.TryParse(_retention.Text, out var retention) || retention < 1) { ShowError("El número de copias a conservar debe ser al menos 1."); return; }
            var kind = _kind.SelectedIndex switch { 1 => BackupKind.Differential, 2 => BackupKind.Incremental, _ => BackupKind.Full };
            if (databaseTask && kind != BackupKind.Full) { ShowError("Las copias incrementales y diferenciales solo están disponibles para archivos y carpetas."); return; }
            if (kind != BackupKind.Full && _format.SelectedIndex != 0) { ShowError("Las copias incrementales y diferenciales requieren el formato ZIP."); return; }
            var protectZip = _format.SelectedIndex == 0 && _protectZip.IsChecked == true;
            string? zipPassword = null;
            if (protectZip)
            {
                if (!string.IsNullOrEmpty(_zipPassword.Password))
                {
                    if (_zipPassword.Password.Length < 8) { ShowError("Usa una contraseña de al menos 8 caracteres para proteger el ZIP."); return; }
                    zipPassword = _zipPassword.Password;
                }
                else if (_editingTaskId is not null && !string.IsNullOrEmpty(_editingZipPassword)) zipPassword = _editingZipPassword;
                else { ShowError("Escribe una contraseña de al menos 8 caracteres para cifrar el ZIP con AES-256."); return; }
            }
            var sourcePaths = _sources.ToArray();
            var sourcePath = sourcePaths.FirstOrDefault();
            var destinationProvider = _destinationProvider.SelectedIndex switch { 1 => BackupDestinationProvider.OneDrive, 2 => BackupDestinationProvider.GoogleDrive, _ => BackupDestinationProvider.Local };
            var additionalDestinations = _additionalDestinations.GetTargets();
            if (additionalDestinations.Any(target => target.Provider == BackupDestinationProvider.Local && string.IsNullOrWhiteSpace(target.Destination))) { ShowError("Indica la carpeta del destino local adicional."); return; }
            foreach (var target in additionalDestinations.Where(target => target.Provider != BackupDestinationProvider.Local))
            {
                var additionalProvider = target.Provider == BackupDestinationProvider.OneDrive ? CloudProvider.OneDrive : CloudProvider.GoogleDrive;
                if (!CloudStorageService.IsConnected(additionalProvider)) { ShowError($"Conecta tu cuenta de {CloudStorageService.ProviderName(additionalProvider)} en Destinos antes de crear esta tarea."); return; }
            }
            if (destinationProvider != BackupDestinationProvider.Local)
            {
                var provider = destinationProvider == BackupDestinationProvider.OneDrive ? CloudProvider.OneDrive : CloudProvider.GoogleDrive;
                if (!CloudStorageService.IsConnected(provider)) { ShowError($"Conecta tu cuenta de {CloudStorageService.ProviderName(provider)} en Destinos antes de crear esta tarea."); return; }
            }
            if (_enabled.IsChecked == true)
            {
                var localDestinations = new List<(string Label, string Path)>();
                if (destinationProvider == BackupDestinationProvider.Local)
                    localDestinations.Add(("Destino principal", _destination.Text.Trim()));
                localDestinations.AddRange(additionalDestinations
                    .Where(target => target.Provider == BackupDestinationProvider.Local && !string.IsNullOrWhiteSpace(target.Destination))
                    .Select((target, index) => ($"Destino local adicional {index + 1}", target.Destination)));
                if (!await ConfirmScheduledDestinationAccessAsync(localDestinations)) return;
            }
            if (_sendEmail.IsChecked == true && string.IsNullOrWhiteSpace(_emailRecipients.Text)) { ShowError("Indica al menos una dirección para recibir el resumen de la tarea."); return; }
            if (_sendEmail.IsChecked == true && !TaskEmailService.HasAccount()) { ShowError("Configura primero una cuenta SMTP en Ajustes para enviar los resúmenes de tareas."); return; }
            var nonRecursiveSources = sourcePaths.Where(path => Directory.Exists(path) && _recursiveSources.TryGetValue(path, out var recursive) && !recursive).ToArray();
            var request = new BackupRequest(_name.Text.Trim(), sourcePaths, _destination.Text.Trim(), _format.SelectedIndex == 0 ? CompressionKind.Zip : CompressionKind.None, _level.SelectedIndex switch { 1 => CompressionLevel.Fast, 2 => CompressionLevel.Maximum, _ => CompressionLevel.Balanced }, zipPassword, SourceLocation: sourcePath, Kind: kind, RetentionCount: retention, PreScript: _preScript.Text.Trim(), PostScript: _postScript.Text.Trim(), SendEmailOnCompletion: _sendEmail.IsChecked == true, EmailRecipients: _emailRecipients.Text.Trim(), DestinationProvider: destinationProvider, NonRecursiveSources: nonRecursiveSources, PreScriptArguments: _preScriptArguments.Text.Trim(), PostScriptArguments: _postScriptArguments.Text.Trim(), AdditionalDestinations: additionalDestinations, DatabaseSelections: databaseSelections);
            var task = new ScheduledBackup(_editingTaskId ?? Guid.NewGuid(), _name.Text.Trim(), request, frequency, TimeOnly.TryParse(CurrentTime, out var parsedTime) ? parsedTime.ToString("HH:mm") : "22:00", _enabled.IsChecked == true, _editingCreatedAt == default ? DateTimeOffset.Now : _editingCreatedAt, _runAsUser.Text.Trim(), weekdayMask);
            taskToSave = task;
            if (_editingTaskId is null) ScheduleService.AddBackup(task, _windowsPassword.Password); else ScheduleService.UpdateBackup(task, _windowsPassword.Password);
            _missingSchedulerTaskIds.Remove(task.Id);
            _windowsPassword.Password = "";
            ResetForm();
            LoadSchedules();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (taskToSave is not null && _enabled.IsChecked == true &&
                unchecked((uint)(ex.InnerException ?? ex).HResult) == 0x80070005)
                await OfferElevatedSaveAsync(taskToSave, ex.Message);
            else ShowError(ex.Message);
        }
    }

    private async Task OfferElevatedSaveAsync(ScheduledBackup task, string message)
    {
        var dialog = new ContentDialog
        {
            Title = "No se pudo programar",
            Content = message,
            PrimaryButtonText = "Ejecutar como administrador",
            PrimaryButtonStyle = (Style)Application.Current.Resources["PrimaryButtonStyle"],
            CloseButtonText = "Cerrar",
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        if (await dialog.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            await ElevatedTaskRegistration.RegisterAsync(task, _windowsPassword.Password, _editingTaskId is null);
            _missingSchedulerTaskIds.Remove(task.Id);
            _windowsPassword.Password = "";
            ResetForm();
            LoadSchedules();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user cancelled the Windows elevation prompt; keep the form intact.
        }
        catch (Exception ex)
        {
            ShowError($"No se pudieron guardar los cambios con permisos de administrador. {ex.Message}");
        }
    }

    private async Task<bool> ConfirmScheduledDestinationAccessAsync(IReadOnlyCollection<(string Label, string Path)> destinations)
    {
        if (destinations.Count == 0) return true;
        var failures = destinations
            .Select(destination => (destination.Label, destination.Path, Result: DestinationAvailability.CheckWritable(destination.Path)))
            .Where(item => !item.Result.Writable)
            .ToArray();
        if (failures.Length == 0) return true;

        var problems = string.Join("\n", failures.Select(item => $"• {item.Label} ({item.Path}): {item.Result.Message}"));
        var account = string.IsNullOrWhiteSpace(_runAsUser.Text) ? "la cuenta actual de Windows" : $"la cuenta «{_runAsUser.Text}»";
        var message = $"Windows no ha podido confirmar que la tarea pueda guardar en estos destinos:\n\n{problems}\n\nQué puedes hacer:\n• Comprueba que el disco esté conectado y aparezca en el Explorador de archivos.\n• Elige una carpeta donde {account} pueda guardar archivos.\n• Si Windows indica que no tienes permiso, pide a la persona que administra el equipo que conceda permiso para esa carpeta.\n\nNota: abrir YBackup como administrador no eleva automáticamente la tarea programada. La tarea se ejecutará con permisos normales de {account}. Puedes volver al formulario para revisar el destino o guardar la tarea de todos modos y comprobarla después.";
        var dialog = new ContentDialog
        {
            Title = "No se pudo confirmar el acceso al destino",
            Content = message,
            PrimaryButtonText = "Guardar de todos modos",
            CloseButtonText = "Revisar destino",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        return await dialog.PrepareForLanguage().ShowAsync() == ContentDialogResult.Primary;
    }

    private async void RunNow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        var processRunning = WindowsTaskScheduler.IsTaskRunning(id);
        if (processRunning && !_activeRunCancellations.ContainsKey(id))
        {
            LoadSchedules();
            ShowError("Esta tarea ya está ejecutándose en segundo plano. Puedes detenerla desde el botón de su fila.");
            return;
        }
        if (!processRunning) _runningTaskIds.Remove(id);
        if (!_runningTaskIds.Add(id)) return;

        using var cancellation = new CancellationTokenSource();
        _activeRunCancellations[id] = cancellation;
        var task = ScheduleService.LoadBackups().FirstOrDefault(item => item.Id == id);
        var taskName = task?.Name ?? "la tarea";
        var startedAt = DateTimeOffset.Now;
        var message = PageFactory.Text($"Ejecutando «{taskName}». La copia puede tardar según el tamaño de los datos y el destino.", 12, false, "TextSecondaryBrush");
        message.TextWrapping = TextWrapping.Wrap;
        var startInfo = PageFactory.Text($"Inicio: {startedAt:dd/MM/yyyy HH:mm:ss}", 12, false, "TextSecondaryBrush");
        var elapsedInfo = PageFactory.Text("Tiempo transcurrido: 00:00:00", 12, true, "AccentBrush");
        var currentItemInfo = PageFactory.Text("Archivo actual: —", 11, false, "TextSecondaryBrush");
        var progressDetails = new StackPanel { Spacing = 8 };
        progressDetails.Children.Add(message);
        progressDetails.Children.Add(startInfo);
        progressDetails.Children.Add(elapsedInfo);
        progressDetails.Children.Add(currentItemInfo);
        var progressContent = new Grid
        {
            ColumnSpacing = 14,
            MaxWidth = 540,
            Padding = new Thickness(0, 8, 0, 8),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } }
        };
        progressContent.Children.Add(new ProgressRing { IsActive = true, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Top });
        Grid.SetColumn(progressDetails, 1);
        progressContent.Children.Add(progressDetails);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => elapsedInfo.Text = $"Tiempo transcurrido: {FormatElapsed(DateTimeOffset.Now - startedAt)}";
        var progress = new ContentDialog
        {
            Title = "Copia en curso",
            Content = progressContent,
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        var finished = false;
        void RequestCancellation()
        {
            if (cancellation.IsCancellationRequested) return;
            message.Text = "Cancelando la copia… Espera a que termine de forma segura.";
            cancellation.Cancel();
        }
        progress.Closing += (_, args) =>
        {
            if (!finished)
            {
                args.Cancel = true;
                RequestCancellation();
            }
        };
        progress.CloseButtonClick += (_, args) =>
        {
            args.Cancel = true;
            RequestCancellation();
        };
        var shown = progress.PrepareForLanguage().ShowAsync();
        timer.Start();
        await Task.Yield();

        string? error = null;
        var cancelled = false;
        try
        {
            ScheduleService.RunNow(id);
            await WindowsTaskScheduler.RunAsync(id, cancellation.Token, manualRun: true, progress: line =>
            {
                if (BackupProgressDisplay.CurrentItem(line) is not { } item) return;
                App.CurrentWindow?.DispatcherQueue.TryEnqueue(() => currentItemInfo.Text = item);
            });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            timer.Stop();
            finished = true;
            progress.Hide();
            await shown;
            _activeRunCancellations.Remove(id);
            _runningTaskIds.Remove(id);
            LoadSchedules();
        }

        if (error is not null)
            await new ContentDialog { Title = "No se pudo ejecutar la tarea", Content = error, CloseButtonText = "Cerrar", RequestedTheme = MainWindow.ActiveTheme, XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
        else if (cancelled)
            await new ContentDialog { Title = "Ejecución cancelada", Content = "La tarea se canceló. Consulta su historial para ver el resultado y los archivos procesados antes de cancelar.", CloseButtonText = "Entendido", RequestedTheme = MainWindow.ActiveTheme, XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
        else
            await new ContentDialog { Title = "Tarea completada", Content = "La ejecución terminó. Pulsa «Historial» en la fila de la tarea para ver el inicio, el fin, la duración y el resultado.", CloseButtonText = "Entendido", RequestedTheme = MainWindow.ActiveTheme, XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
    }

    private void StopTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        try
        {
            if (_activeRunCancellations.TryGetValue(id, out var localCancellation))
                localCancellation.Cancel();
            else if (!WindowsTaskScheduler.RequestStop(id))
            {
                LoadSchedules();
                ShowError("La tarea ya no aparece en ejecución o todavía está iniciándose. Actualiza la lista y vuelve a intentarlo.");
                return;
            }
            RefreshExecutionStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError($"No se pudo solicitar la detención de la tarea.\n{ex.Message}");
        }
    }

    private async void ToggleSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        var task = ScheduleService.LoadBackups().FirstOrDefault(item => item.Id == id);
        if (task is null) { ShowError("La tarea seleccionada ya no existe."); return; }
        string? password = null;
        if (!task.Enabled)
        {
            var passwordBox = new PasswordBox { PlaceholderText = "Contraseña de Windows" };
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(PageFactory.Text($"Windows ejecutará «{task.Name}» como {task.RunAsUser ?? WindowsIdentity.GetCurrent().Name}, aunque esa cuenta no haya iniciado sesión. La contraseña se entrega al Programador de tareas y YBackup no la guarda.", 12));
            content.Children.Add(passwordBox);
            var dialog = new ContentDialog { Title = "Programar tarea desatendida", Content = content, PrimaryButtonText = "Programar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot };
            if (await dialog.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
            password = passwordBox.Password;
            if (string.IsNullOrEmpty(password)) { ShowError("Introduce la contraseña de Windows de la cuenta indicada."); return; }
        }
        try
        {
            ScheduleService.SetBackupEnabled(id, !task.Enabled, password);
            LoadSchedules();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError(ex.Message);
        }
    }

    private async void RepairSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        var task = ScheduleService.LoadBackups().FirstOrDefault(item => item.Id == id);
        if (task is null) { ShowError("La tarea seleccionada ya no existe."); return; }
        var passwordBox = new PasswordBox { PlaceholderText = "Contraseña de Windows" };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(PageFactory.Text($"Windows ya no tiene registrada la programación de «{task.Name}». YBackup conservará su configuración y volverá a crear la tarea con el horario guardado. Introduce la contraseña de {task.RunAsUser ?? WindowsIdentity.GetCurrent().Name}.", 12));
        content.Children.Add(passwordBox);
        var dialog = new ContentDialog
        {
            Title = "Reparar programación",
            Content = content,
            PrimaryButtonText = "Volver a registrar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        if (await dialog.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
        if (string.IsNullOrEmpty(passwordBox.Password)) { ShowError("Introduce la contraseña de Windows para volver a registrar la tarea."); return; }
        try
        {
            ScheduleService.SetBackupEnabled(id, true, passwordBox.Password);
            _missingSchedulerTaskIds.Remove(id);
            ActivityLog.Add($"Se volvió a registrar en Windows la tarea «{task.Name}».", "Información", "Programación");
            LoadSchedules();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError($"No se pudo reparar la programación de «{task.Name}»: {ex.Message}");
        }
    }

    private void ResetForm()
    {
        _editingTaskId = null;
        _editingCreatedAt = default;
        _name.Text = "";
        ClearSources();
        _sqlServerPicker.Clear();
        _mySqlPicker.Clear();
        _databaseSelections.Clear();
        RefreshDatabaseSelections();
        ClearDatabaseChoices();
        _localDestinationValue = "";
        _destinationProvider.SelectedIndex = 0;
        _destination.Text = "";
        UpdateDestinationFields();
        _additionalDestinations.Load(null);
        _preScript.Text = "";
        _preScriptArguments.Text = "";
        _postScript.Text = "";
        _postScriptArguments.Text = "";
        _sendEmail.IsChecked = false;
        _emailRecipients.Text = "";
        _emailRecipients.IsEnabled = false;
        _retention.Text = "10";
        _frequency.SelectedIndex = 0;
        foreach (var day in _weekdayChecks) day.IsChecked = false;
        SetTime("22:00");
        _runAsUser.Text = WindowsIdentity.GetCurrent().Name;
        _windowsPassword.Password = "";
        _enabled.IsChecked = true;
        _kind.SelectedIndex = 0;
        _format.SelectedIndex = 0;
        _format.IsEnabled = true;
        _level.SelectedIndex = 0;
        _editingZipPassword = null;
        _protectZip.IsChecked = false;
        _zipPassword.Password = "";
        _saveButton.Content = "Crear tarea";
        UpdateScheduleControls();
        UpdateWeekdayOptions(selectDefault: false);
        UpdateDatabaseFields();
        UpdateZipEncryptionFields();
    }

    private void UpdateDatabaseFields()
    {
        var isDatabase = _sqlServerPicker.HasSelections || _mySqlPicker.HasSelections;
        _sourceField.Visibility = Visibility.Visible;
        _databasePanel.Visibility = Visibility.Visible;
        var row = 4;
        foreach (var field in _postDatabaseFields)
            PlaceDatabaseField(field, visible: true, ref row);
        _fieldsGrid.RowDefinitions.Clear();
        for (var index = 0; index < row; index++)
            _fieldsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _kind.IsEnabled = !isDatabase;
        if (isDatabase) _kind.SelectedIndex = 0;
        _format.IsEnabled = _kind.SelectedIndex == 0;
        UpdateZipEncryptionFields();
    }

    private void UpdateZipEncryptionFields()
    {
        var available = _format.SelectedIndex == 0;
        _protectZip.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        _zipPassword.Visibility = available && _protectZip.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _zipPasswordHint.Visibility = available && _protectZip.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _zipPassword.PlaceholderText = _editingTaskId is not null && !string.IsNullOrEmpty(_editingZipPassword)
            ? "Guardada; deja vacío para conservarla"
            : "Contraseña (mínimo 8 caracteres)";
    }

    private async void ShowBackupKindsHelp(object sender, RoutedEventArgs e)
    {
        var content = new StackPanel { Spacing = 10, MaxWidth = 520 };
        content.Children.Add(PageFactory.Text("Completa: guarda todos los archivos del origen. Es la base de las otras modalidades y la más sencilla de restaurar.", 12));
        content.Children.Add(PageFactory.Text("Diferencial: guarda los cambios desde la última copia completa. Para restaurar hacen falta la completa y la diferencial elegida.", 12));
        content.Children.Add(PageFactory.Text("Incremental: guarda los cambios desde la copia anterior, sea completa o incremental. Para restaurar hacen falta la completa y todas las incrementales posteriores, en orden. Ocupa menos por ejecución, pero depende de conservar la cadena completa.", 12));
        content.Children.Add(PageFactory.Text("Incrementales y diferenciales requieren archivos/carpetas y ZIP. Si falta una copia de la cadena, crea una nueva completa.", 11, false, "TextSecondaryBrush"));
        await new ContentDialog { Title = "Tipos de copia", Content = content, CloseButtonText = "Cerrar", RequestedTheme = MainWindow.ActiveTheme, XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
    }

    private static void PlaceDatabaseField(FrameworkElement field, bool visible, ref int row)
    {
        field.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(field, 0);
        Grid.SetColumnSpan(field, 2);
        if (visible) Grid.SetRow(field, row++);
    }

    private void UpdateDestinationFields()
    {
        var provider = _destinationProvider.SelectedIndex switch { 1 => CloudProvider.OneDrive, 2 => CloudProvider.GoogleDrive, _ => (CloudProvider?)null };
        var primaryProvider = _destinationProvider.SelectedIndex switch { 1 => BackupDestinationProvider.OneDrive, 2 => BackupDestinationProvider.GoogleDrive, _ => BackupDestinationProvider.Local };
        _additionalDestinations.SetPrimary(primaryProvider);
        _browseDestination.IsEnabled = provider is null;
        if (provider is null)
        {
            if (_destination.IsReadOnly) _destination.Text = _localDestinationValue;
            _destination.IsReadOnly = false;
            _destination.PlaceholderText = "Carpeta de destino";
            _destinationStatus.Text = "La carpeta local recibirá los archivos de copia.";
            return;
        }
        if (!_destination.IsReadOnly) _localDestinationValue = _destination.Text;
        _destination.Text = CloudStorageService.StageDirectory(provider.Value);
        _destination.IsReadOnly = true;
        _destination.PlaceholderText = "Área temporal interna";
        _destinationStatus.Text = CloudStorageService.Status(provider.Value) + " Las copias terminadas se cargarán directamente a la cuenta." + (_sqlServerPicker.HasSelections || _databaseSelections.Any(selection => selection.Engine == DatabaseEngine.SqlServer) ? " SQL Server necesita una ruta UNC temporal configurada en Ajustes." : "");
        _destinationStatus.Foreground = PageFactory.Brush(CloudStorageService.IsConnected(provider.Value) ? "GreenBrush" : "OrangeBrush");
    }

    private async void BrowseDestination_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await PageFactory.PickFolderAsync(App.CurrentWindow!, _destination.Text);
            if (folder is not null)
            {
                _localDestinationValue = folder;
                _destination.Text = folder;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await ShowSourcePickerErrorAsync(ex);
        }
    }

    private async void LoadDatabases_Click(object sender, RoutedEventArgs e)
    {
        var engine = _databaseEngine.SelectedIndex switch { 1 => DatabaseEngine.SqlServer, 2 => DatabaseEngine.MySql, _ => DatabaseEngine.None };
        if (engine == DatabaseEngine.None) { ShowError("Selecciona SQL Server o MySQL antes de cargar las bases."); return; }
        if (engine == DatabaseEngine.SqlServer && !_databaseConnection.Text.Contains('=') && _sqlAuthentication.SelectedIndex == 1 && (string.IsNullOrWhiteSpace(_sqlUser.Text) || string.IsNullOrEmpty(_sqlPassword.Password))) { ShowError("Indica el usuario y la contraseña de SQL Server."); return; }
        var loadButton = sender as Control;
        if (loadButton is not null) loadButton.IsEnabled = false;
        if (_addDatabaseSelection is not null) _addDatabaseSelection.IsEnabled = false;
        _databaseEngine.IsEnabled = false;
        _databaseConnection.IsEnabled = false;
        _sqlAuthentication.IsEnabled = false;
        _sqlUser.IsEnabled = false;
        _sqlPassword.IsEnabled = false;
        try
        {
            var cs = engine == DatabaseEngine.SqlServer && !_databaseConnection.Text.Contains('=')
                ? BuildSqlServerConnection()
                : _databaseConnection.Text.Trim();
            var databases = await DatabaseBackupService.ListDatabasesAsync(engine, cs);
            _databaseNamesPanel.Children.Clear();
            _databaseChecks.Clear();
            foreach (var database in databases)
            {
                var check = new CheckBox { Content = database, Tag = database, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 32, Padding = new Thickness(4, 2, 4, 2) };
                check.Checked += (_, _) => UpdateDatabaseAddButton();
                check.Unchecked += (_, _) => UpdateDatabaseAddButton();
                _databaseChecks.Add(check);
                _databaseNamesPanel.Children.Add(check);
            }
            if (databases.Count == 0)
            {
                _databaseNamesPanel.Children.Add(PageFactory.Text("No se encontraron bases disponibles con esa conexión.", 11, false, "TextSecondaryBrush"));
                ShowError("No se encontraron bases disponibles con esa conexión.");
            }
            UpdateDatabaseAddButton();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _databaseNamesPanel.Children.Clear();
            _databaseChecks.Clear();
            _databaseNamesPanel.Children.Add(PageFactory.Text("No se pudieron cargar las bases.", 11, false, "TextSecondaryBrush"));
            ShowError($"No se pudieron cargar las bases de datos. Comprueba el servidor y las credenciales.\n{ex.Message}");
        }
        finally
        {
            _databaseEngine.IsEnabled = true;
            _databaseConnection.IsEnabled = true;
            _sqlAuthentication.IsEnabled = true;
            _sqlUser.IsEnabled = true;
            _sqlPassword.IsEnabled = true;
            if (loadButton is not null) loadButton.IsEnabled = true;
            UpdateDatabaseAddButton();
        }
    }

    private void AddDatabaseSelection_Click(object sender, RoutedEventArgs e)
    {
        var engine = _databaseEngine.SelectedIndex switch { 1 => DatabaseEngine.SqlServer, 2 => DatabaseEngine.MySql, _ => DatabaseEngine.None };
        var selected = _databaseChecks.Where(check => check.IsChecked == true).Select(check => check.Tag?.ToString()).Where(name => !string.IsNullOrWhiteSpace(name)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (engine == DatabaseEngine.None || selected.Length == 0) { ShowError("Selecciona un motor y marca una o varias bases de datos."); return; }
        if (string.IsNullOrWhiteSpace(_databaseConnection.Text)) { ShowError("Indica el servidor o la cadena de conexión."); return; }
        if (engine == DatabaseEngine.SqlServer && !_databaseConnection.Text.Contains('=') && _sqlAuthentication.SelectedIndex == 1 && (string.IsNullOrWhiteSpace(_sqlUser.Text) || string.IsNullOrEmpty(_sqlPassword.Password))) { ShowError("Indica el usuario y la contraseña de SQL Server."); return; }
        var connectionString = engine == DatabaseEngine.SqlServer && !_databaseConnection.Text.Contains('=') ? BuildSqlServerConnection() : _databaseConnection.Text.Trim();
        var existingIndex = _databaseSelections.FindIndex(item => item.Engine == engine && string.Equals(item.ConnectionString, connectionString, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            var existing = _databaseSelections[existingIndex];
            _databaseSelections[existingIndex] = existing with { DatabaseNames = existing.DatabaseNames.Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() };
        }
        else _databaseSelections.Add(new DatabaseBackupSelection(engine, connectionString, selected));
        foreach (var check in _databaseChecks) check.IsChecked = false;
        RefreshDatabaseSelections();
    }

    private void RemoveDatabaseSelection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int index } || index < 0 || index >= _databaseSelections.Count) return;
        _databaseSelections.RemoveAt(index);
        RefreshDatabaseSelections();
    }

    private void RefreshDatabaseSelections()
    {
        _databaseSelectionItems.Children.Clear();
        var databases = _databaseSelections.Sum(selection => selection.DatabaseNames.Count);
        _databaseSelectionCount.Text = databases == 0 ? "No se han añadido bases de datos." : $"{databases} base(s) en {_databaseSelections.Count} servidor(es)/conexión(es).";
        for (var index = 0; index < _databaseSelections.Count; index++)
        {
            var selection = _databaseSelections[index];
            var server = GetDatabaseServerLabel(selection);
            var row = new Grid { ColumnSpacing = 8, Margin = new Thickness(8, 5, 4, 5), ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
            row.Children.Add(PageFactory.Text($"{selection.Engine} · {server}\n{string.Join(", ", selection.DatabaseNames)}", 11));
            var remove = PageFactory.Secondary("Quitar", RemoveDatabaseSelection_Click); remove.Tag = index; Grid.SetColumn(remove, 1); row.Children.Add(remove);
            _databaseSelectionItems.Children.Add(new Border { Background = PageFactory.Brush("SurfaceAltBrush"), BorderBrush = PageFactory.Brush("StrokeBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = row });
        }
        UpdateDatabaseAddButton();
    }

    private void ClearDatabaseChoices()
    {
        _databaseChecks.Clear();
        _databaseNamesPanel.Children.Clear();
        _databaseNamesPanel.Children.Add(PageFactory.Text("Pulsa «Cargar bases» para consultar el servidor.", 11, false, "TextSecondaryBrush"));
        UpdateDatabaseAddButton();
    }

    private void UpdateDatabaseAddButton()
    {
        // The legacy single-engine picker was replaced by the two DatabaseSourcePicker
        // controls. RefreshDatabaseSelections can still call this helper while editing;
        // the old button is no longer created in the form.
        if (_addDatabaseSelection is null) return;
        _addDatabaseSelection.IsEnabled = _databaseEngine.SelectedIndex > 0 && _databaseChecks.Any(check => check.IsChecked == true);
    }

    private static bool HasDatabases(BackupRequest request) => request.DatabaseSelections is { Count: > 0 } || request.DatabaseEngine != DatabaseEngine.None;

    private static string DescribeDatabases(BackupRequest request)
    {
        if (request.DatabaseSelections is { Count: > 0 } selections)
            return string.Join("; ", selections.Select(item => $"{item.Engine} ({item.DatabaseNames.Count})"));
        return $"{request.DatabaseEngine} · {request.DatabaseName}";
    }

    private static string GetDatabaseServerLabel(DatabaseBackupSelection selection)
    {
        try
        {
            return selection.Engine == DatabaseEngine.SqlServer
                ? new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(selection.ConnectionString).DataSource
                : new MySqlConnector.MySqlConnectionStringBuilder(selection.ConnectionString).Server;
        }
        catch (ArgumentException) { return selection.Engine.ToString(); }
    }

    private void UpdateScheduleControls()
    {
        var scheduled = _enabled.IsChecked == true;
        _frequency.IsEnabled = scheduled;
        _timeHour.IsEnabled = scheduled;
        _timeMinute.IsEnabled = scheduled;
        _runAsUser.IsEnabled = scheduled;
        _windowsPassword.IsEnabled = scheduled;
        foreach (var day in _weekdayChecks) day.IsEnabled = scheduled;
    }

    private void UpdateWeekdayOptions(bool selectDefault)
    {
        var weekly = _frequency.SelectedItem?.ToString() == "Cada semana";
        _weekdayPanel.Visibility = weekly ? Visibility.Visible : Visibility.Collapsed;
        if (weekly && selectDefault && GetSelectedWeekdayMask() == 0)
        {
            var today = DateTime.Today.DayOfWeek;
            var currentDay = _weekdayChecks.FirstOrDefault(check => check.Tag is DayOfWeek day && day == today);
            (currentDay ?? _weekdayChecks[0]).IsChecked = true;
        }
    }

    private int GetSelectedWeekdayMask() => _weekdayChecks.Aggregate(0, (mask, check) =>
        check.IsChecked == true && check.Tag is DayOfWeek day ? mask | (1 << (int)day) : mask);

    private void SetWeekdayMask(int mask, DayOfWeek fallbackDay)
    {
        if (mask == 0) mask = 1 << (int)fallbackDay;
        foreach (var check in _weekdayChecks)
            check.IsChecked = check.Tag is DayOfWeek day && (mask & (1 << (int)day)) != 0;
    }

    private static string FormatWeekdays(int mask, DayOfWeek fallbackDay)
    {
        if (mask == 0) mask = 1 << (int)fallbackDay;
        var labels = new (DayOfWeek Day, string Label)[]
        {
            (DayOfWeek.Monday, "Lun"), (DayOfWeek.Tuesday, "Mar"), (DayOfWeek.Wednesday, "Mié"),
            (DayOfWeek.Thursday, "Jue"), (DayOfWeek.Friday, "Vie"), (DayOfWeek.Saturday, "Sáb"), (DayOfWeek.Sunday, "Dom")
        };
        return string.Join(", ", labels.Where(item => (mask & (1 << (int)item.Day)) != 0).Select(item => LocalizationService.Translate(item.Label)));
    }

    private async void BrowseSourceFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await PageFactory.PickFolderAsync(App.CurrentWindow!, _sources.LastOrDefault());
            if (folder is not null) AddSource(folder);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await ShowSourcePickerErrorAsync(ex);
        }
    }

    private async void BrowseSourceFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var files = await PageFactory.PickFilesAsync(App.CurrentWindow!);
            var invalidPaths = 0;
            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file)) { invalidPaths++; continue; }
                try { AddSource(file); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    ActivityLog.Add($"No se pudo añadir el origen '{file}': {ex}", "Error", "Interfaz");
                    await ShowSourcePickerErrorAsync(new InvalidOperationException($"No se pudo añadir '{file}'. {ex.Message}", ex));
                    break;
                }
            }
            if (invalidPaths > 0)
            {
                var message = invalidPaths == files.Count
                    ? "Windows devolvió los archivos seleccionados sin una ruta válida. Vuelve a abrir el selector y selecciónalos de nuevo."
                    : $"Se omitieron {invalidPaths} elemento(s) sin una ruta válida; los demás se añadieron.";
                _destinationStatus.Text = message;
                await new ContentDialog { Title = "Selección de archivos incompleta", Content = message, CloseButtonText = "Cerrar", XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ActivityLog.Add($"No se pudo abrir el selector de archivos de tareas: {ex}", "Error", "Interfaz");
            await ShowSourcePickerErrorAsync(ex);
        }
    }

    private async Task ShowSourcePickerErrorAsync(Exception ex)
    {
        _destinationStatus.Text = $"No se pudieron añadir los orígenes: {ex.Message}";
        await new ContentDialog
        {
            Title = "No se pudieron añadir los orígenes",
            Content = ex.Message,
            CloseButtonText = "Cerrar",
            XamlRoot = XamlRoot
        }.PrepareForLanguage().ShowAsync();
    }

    private void AddSource(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path.Trim());
        if (_sources.Contains(fullPath, StringComparer.OrdinalIgnoreCase)) return;
        _sources.Add(fullPath);
        if (Directory.Exists(fullPath)) _recursiveSources[fullPath] = true;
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

    private void ClearSources()
    {
        _sources.Clear();
        _recursiveSources.Clear();
        _selectedSources.Clear();
        RefreshSourceList();
    }

    private void RefreshSourceList()
    {
        _sourceItems.Children.Clear();
        foreach (var path in _sources)
        {
            var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(8, 3, 8, 3), MinHeight = 48, VerticalAlignment = VerticalAlignment.Center };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var selection = new CheckBox { Tag = path, IsChecked = _selectedSources.Contains(path), MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            selection.Checked += SourceSelection_Changed;
            selection.Unchecked += SourceSelection_Changed;
            row.Children.Add(selection);
            var text = PageFactory.Text(path, 11, false, "TextPrimaryBrush");
            text.TextWrapping = TextWrapping.Wrap;
            text.HorizontalAlignment = HorizontalAlignment.Stretch;
            text.TextAlignment = TextAlignment.Left;
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            if (Directory.Exists(path))
            {
                var recursive = new CheckBox { Content = "Incluir subcarpetas", Tag = path, IsChecked = !_recursiveSources.TryGetValue(path, out var enabled) || enabled, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                recursive.Checked += RecursiveSource_Changed;
                recursive.Unchecked += RecursiveSource_Changed;
                Grid.SetColumn(recursive, 2);
                row.Children.Add(recursive);
            }
            var remove = PageFactory.Secondary("Quitar", RemoveSource_Click);
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Tag = path;
            Grid.SetColumn(remove, 3);
            row.Children.Add(remove);
            _sourceItems.Children.Add(new Border { Background = PageFactory.Brush("SurfaceBrush"), CornerRadius = new CornerRadius(8), Child = row });
        }
        _sourceCount.Text = _sources.Count == 0 ? "No hay orígenes añadidos." : $"{_sources.Count} origen{(_sources.Count == 1 ? "" : "es")} seleccionado{(_sources.Count == 1 ? "" : "s")}.";
        UpdateSourceRemovalButtons();
    }

    private void RecursiveSource_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: string path } checkBox) _recursiveSources[path] = checkBox.IsChecked == true;
    }

    private string BuildSqlServerConnection()
    {
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = _databaseConnection.Text.Trim(),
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

    private async void ShowError(string message) => await new ContentDialog { Title = "No se pudo programar", Content = message, CloseButtonText = "Cerrar", RequestedTheme = MainWindow.ActiveTheme, XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();

    private static UIElement ScriptField(string label, TextBox input, TextBox arguments)
    {
        var panel = new StackPanel { Spacing = 6 }; panel.Children.Add(PageFactory.Label(label));
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        row.Children.Add(input);
        var browse = PageFactory.Secondary("Examinar…", async (_, _) =>
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker(); picker.FileTypeFilter.Add(".ps1"); picker.FileTypeFilter.Add(".cmd"); picker.FileTypeFilter.Add(".bat");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.CurrentWindow!));
            var file = await picker.PickSingleFileAsync(); if (file is not null) input.Text = file.Path;
        });
        Grid.SetColumn(browse, 1); row.Children.Add(browse); panel.Children.Add(row);
        panel.Children.Add(PageFactory.Field("PARÁMETROS DEL SCRIPT (OPCIONAL)", arguments));
        return panel;
    }
}
