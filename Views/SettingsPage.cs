using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using YBackup.Services;

namespace YBackup.Views;

public sealed class SettingsPage : UserControl
{
    private readonly Action<ElementTheme> _changeTheme;
    private readonly Action<double> _changeZoom;
    private readonly Action _resetWindowBounds;
    private readonly Action<string> _changeLanguage;
    private readonly TextBox _smtpServer = PageFactory.Input("smtp.example.com");
    private readonly TextBox _smtpPort = PageFactory.Input("587", "587");
    private readonly ComboBox _smtpSecurity = PageFactory.Combo("STARTTLS", "SSL/TLS");
    private readonly TextBox _smtpSender = PageFactory.Input("copias@example.com");
    private readonly TextBox _smtpUsername = PageFactory.Input("Usuario SMTP");
    private readonly PasswordBox _smtpPassword = new() { PlaceholderText = "Contraseña SMTP" };
    private readonly TextBox _testRecipient = PageFactory.Input("Dirección para la prueba");
    private readonly TextBox _sqlStaging = PageFactory.Input("\\\\servidor\\recurso\\YBackup");
    private readonly ComboBox _sqlStagingMode = PageFactory.Combo("Ruta local (equipo con SQL Server)", "Ruta UNC (recurso compartido)");
    private readonly TextBlock _sqlStagingLabel = PageFactory.Text("RUTA UNC", 10, true);
    private readonly TextBox _mySqlDumpPath = PageFactory.Input("Ruta de mysqldump.exe o mariadb-dump.exe");
    private readonly TextBlock _smtpStatus = new() { Text = "", FontSize = 11, Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _smtpFields = new() { Spacing = 12 };
    private readonly TextBlock _oauthStatus = new() { TextWrapping = TextWrapping.Wrap };
    private Button _disconnectOAuth = null!;
    private Button _connectGoogleMail = null!;
    private Button _connectMicrosoftMail = null!;
    private readonly TextBlock _stagingStatus = PageFactory.Text("", 11, false, "TextSecondaryBrush");

    public SettingsPage(Action<ElementTheme> changeTheme, Action<double> changeZoom, Action resetWindowBounds, Action<string> changeLanguage)
    {
        _changeTheme = changeTheme;
        _changeZoom = changeZoom;
        _resetWindowBounds = resetWindowBounds;
        _changeLanguage = changeLanguage;
        var root = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Stretch };
        root.Children.Add(PageFactory.Text("Personaliza el aspecto y el comportamiento de YBackup en este equipo.", 12, false, "TextSecondaryBrush"));
        var theme = PageFactory.Combo("Sistema", "Claro", "Oscuro");
        theme.SelectedIndex = Preferences.Get("Theme", "Default") switch { "Light" => 1, "Dark" => 2, _ => 0 };
        theme.SelectionChanged += (_, _) => { var selected = theme.SelectedIndex switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default }; Preferences.Set("Theme", selected.ToString()); _changeTheme(selected); };
        var accentNames = new[] { "Default", "Blue", "Purple", "Green", "Orange", "Pink", "Red", "White", "Silver", "Gray", "DarkGray", "Cyan" };
        var accentLabels = new[] { "Predeterminado", "Azul", "Morado", "Verde", "Naranja", "Rosa", "Rojo", "Blanco", "Gris claro", "Gris", "Gris oscuro", "Turquesa" };
        var accentSwatches = new[] { "#0078D4", "#0078D4", "#684DD7", "#16794B", "#A44A00", "#B4235A", "#D13438", "#FFFFFF", "#D6D6D6", "#858585", "#414141", "#00B7C3" };
        var savedAccent = Preferences.Get("Accent", "Default");
        var selectedAccentIndex = Array.IndexOf(accentNames, savedAccent);
        if (selectedAccentIndex < 0) selectedAccentIndex = 0;
        var accentSelectedSwatch = new Border
        {
            Width = 15, Height = 15, CornerRadius = new CornerRadius(8),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ParseSwatch(accentSwatches[selectedAccentIndex])),
            BorderBrush = PageFactory.Brush("StrokeBrush"), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        var accentValue = PageFactory.Text(accentLabels[selectedAccentIndex], 13);
        var accentSelectedContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center, Children = { accentSelectedSwatch, accentValue } };
        var accentButtonContent = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } },
            Children = { accentSelectedContent }
        };
        var accentChevron = new FontIcon { Glyph = "\uE70D", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Foreground = PageFactory.Brush("TextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(accentChevron, 1);
        accentButtonContent.Children.Add(accentChevron);
        var accentButton = new Button
        {
            Content = accentButtonContent,
            Style = (Style)Application.Current.Resources["SecondaryButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            // Match the native theme ComboBox after layout measures it. A fixed
            // button height is larger than WinUI's ComboBox at some DPI scales.
            Height = double.NaN,
            MinHeight = 0,
            Padding = new Thickness(12, 0, 12, 0)
        };
        void MatchAccentSelectorHeight()
        {
            if (theme.ActualHeight > 0)
                accentButton.Height = theme.ActualHeight;
        }
        theme.SizeChanged += (_, _) => MatchAccentSelectorHeight();
        accentButton.Loaded += (_, _) => MatchAccentSelectorHeight();
        var accentGrid = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 4,
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } }
        };
        Flyout? accentFlyout = null;
        for (var row = 0; row < 6; row++) accentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var index = 0; index < accentNames.Length; index++)
        {
            var colorIndex = index;
            var swatchColor = ParseSwatch(accentSwatches[index]);
            var buttonContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            buttonContent.Children.Add(new Border
            {
                Width = 15, Height = 15, CornerRadius = new CornerRadius(8),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(swatchColor),
                BorderBrush = PageFactory.Brush("StrokeBrush"), BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center
            });
            buttonContent.Children.Add(PageFactory.Text(accentLabels[index], 13));
            var colorButton = new Button
            {
                Content = buttonContent,
                MinHeight = 36,
                Padding = new Thickness(10, 4, 10, 4),
                Background = index == selectedAccentIndex ? PageFactory.Brush("SurfaceAltBrush") : PageFactory.Brush("SurfaceBrush"),
                BorderThickness = new Thickness(index == selectedAccentIndex ? 1 : 0),
                BorderBrush = index == selectedAccentIndex ? PageFactory.Brush("AccentBrush") : PageFactory.Brush("StrokeBrush"),
                Style = (Style)Application.Current.Resources["AccentOptionButtonStyle"]
            };
            Grid.SetRow(colorButton, index / 2);
            Grid.SetColumn(colorButton, index % 2);
            accentGrid.Children.Add(colorButton);
            colorButton.Click += (_, _) =>
            {
                selectedAccentIndex = colorIndex;
                accentValue.Text = LocalizationService.Translate(accentLabels[colorIndex]);
                accentSelectedSwatch.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ParseSwatch(accentSwatches[colorIndex]));
                Preferences.Set("Accent", accentNames[colorIndex]);
                PageFactory.ApplyAccent(accentNames[colorIndex]);
                accentFlyout?.Hide();
                for (var childIndex = 0; childIndex < accentGrid.Children.Count; childIndex++)
                {
                    if (accentGrid.Children[childIndex] is Button item)
                    {
                        item.Background = childIndex == selectedAccentIndex ? PageFactory.Brush("SurfaceAltBrush") : PageFactory.Brush("SurfaceBrush");
                        item.BorderThickness = new Thickness(childIndex == selectedAccentIndex ? 1 : 0);
                        item.BorderBrush = childIndex == selectedAccentIndex ? PageFactory.Brush("AccentBrush") : PageFactory.Brush("StrokeBrush");
                    }
                }
            };
        }
        var accentSurface = new Border
        {
            Padding = new Thickness(8),
            Background = PageFactory.Brush("SurfaceBrush"),
            BorderBrush = PageFactory.Brush("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = accentGrid
        };
        var accentScroll = new ScrollViewer
        {
            Content = accentSurface,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled
        };
        ScrollWheelSupport.Attach(accentScroll);
        accentFlyout = new Flyout { Content = accentScroll, Placement = FlyoutPlacementMode.Bottom };
        accentButton.Click += (_, _) =>
        {
            accentScroll.Width = accentButton.ActualWidth;
            accentScroll.MaxHeight = Math.Max(140, XamlRoot.Size.Height - 120);
            accentFlyout.ShowAt(accentButton);
        };
        var zoom = new NumberBox
        {
            Minimum = 90,
            Maximum = 125,
            SmallChange = 5,
            LargeChange = 10,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Value = double.TryParse(Preferences.Get("Interface.Zoom", "100"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var savedZoom)
                ? Math.Clamp(Math.Round(savedZoom / 5) * 5, 90, 125)
                : 100,
            Width = 150,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var suppressZoomChange = false;
        zoom.ValueChanged += (_, args) =>
        {
            if (suppressZoomChange) return;
            if (!double.IsFinite(args.NewValue)) return;
            var value = Math.Clamp(Math.Round(args.NewValue / 5) * 5, 90, 125);
            if (zoom.Value != value) zoom.Value = value;
            Preferences.Set("Interface.Zoom", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _changeZoom(value);
        };
        var zoomControl = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } } };
        zoomControl.Children.Add(zoom);
        var percent = PageFactory.Text("%", 13, false, "TextSecondaryBrush"); percent.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(percent, 1); zoomControl.Children.Add(percent);
        var zoomInfo = PageFactory.Text("ⓘ", 13, false, "TextSecondaryBrush");
        zoomInfo.VerticalAlignment = VerticalAlignment.Center;
        zoomInfo.Margin = new Thickness(2, 0, 0, 0);
        ToolTipService.SetToolTip(zoomInfo, LocalizationService.Translate("Ajusta toda la interfaz entre 90 % y 125 %, en pasos de 5 %. Ctrl+Alt+R vuelve al 100 %."));
        Grid.SetColumn(zoomInfo, 2);
        zoomControl.Children.Add(zoomInfo);
        var appearance = new StackPanel { Spacing = 13 };
        appearance.Children.Add(PageFactory.Section("Apariencia y comportamiento", "Elige el tema, el color, el zoom, el idioma y las preferencias de ventana."));
        var appearanceFields = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        appearanceFields.Children.Add(PageFactory.Field("TEMA", theme));
        var accentField = PageFactory.Field("COLOR DE ÉNFASIS", accentButton); Grid.SetColumn(accentField, 1); appearanceFields.Children.Add(accentField);
        var zoomDetails = new StackPanel { Spacing = 6 };
        zoomDetails.Children.Add(zoomControl);
        var zoomField = PageFactory.Field("ZOOM DE INTERFAZ", zoomDetails); Grid.SetColumn(zoomField, 2); appearanceFields.Children.Add(zoomField);
        appearance.Children.Add(appearanceFields);
        var language = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left, Width = 250 };
        foreach (var (code, name) in new[] { ("es", "Español"), ("ca", "Català"), ("en", "English"), ("fr", "Français"), ("it", "Italiano"), ("pt", "Português") })
            language.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        language.SelectedIndex = Array.FindIndex(new[] { "es", "ca", "en", "fr", "it", "pt" }, code => code == Preferences.Get("Language", "es"));
        if (language.SelectedIndex < 0) language.SelectedIndex = 0;
        language.SelectionChanged += (_, _) =>
        {
            if (language.SelectedItem is ComboBoxItem { Tag: string code })
            {
                Preferences.Set("Language", code);
                _changeLanguage(code);
            }
        };
        var languageField = PageFactory.Field("IDIOMA", language);
        languageField.HorizontalAlignment = HorizontalAlignment.Left;
        languageField.Width = 250;
        appearance.Children.Add(languageField);
        var confirmDeletes = new CheckBox
        {
            Content = "Pedir confirmación antes de borrar copias programadas o el historial",
            IsChecked = !bool.TryParse(Preferences.Get("Behavior.ConfirmDeletion", "true"), out var confirmDeletion) || confirmDeletion,
            MinHeight = 32,
            VerticalAlignment = VerticalAlignment.Center
        };
        confirmDeletes.Checked += (_, _) => Preferences.Set("Behavior.ConfirmDeletion", "true");
        confirmDeletes.Unchecked += (_, _) => Preferences.Set("Behavior.ConfirmDeletion", "false");
        var confirmationGroup = new StackPanel { Spacing = 6 };
        confirmationGroup.Children.Add(PageFactory.Label("CONFIRMACIÓN"));
        confirmationGroup.Children.Add(confirmDeletes);
        appearance.Children.Add(confirmationGroup);
        var resetWindow = PageFactory.Secondary("Restablecer tamaño y posición", (_, _) =>
        {
            // Resize first, then apply zoom against the new viewport. Applying
            // zoom before MoveAndResize can leave WinUI with stale layout sizes.
            suppressZoomChange = true;
            zoom.Value = 100;
            suppressZoomChange = false;
            Preferences.Set("Interface.Zoom", "100");
            _resetWindowBounds();
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                () => _changeZoom(100));
        });
        ToolTipService.SetToolTip(resetWindow, "Centra YBackup y restaura el tamaño de ventana inicial.");
        resetWindow.HorizontalAlignment = HorizontalAlignment.Left;
        var windowGroup = new Grid { ColumnSpacing = 16, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        var windowDescription = new StackPanel { Spacing = 4 };
        windowDescription.Children.Add(PageFactory.Label("VENTANA"));
        windowDescription.Children.Add(PageFactory.Text("Recupera el tamaño y la posición iniciales de YBackup.", 10, false, "TextSecondaryBrush"));
        windowGroup.Children.Add(windowDescription);
        Grid.SetColumn(resetWindow, 1);
        windowGroup.Children.Add(resetWindow);
        appearance.Children.Add(windowGroup);
        root.Children.Add(PageFactory.Card(appearance));

        var mail = new StackPanel { Spacing = 12 };
        var mailHeader = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto }
            }
        };
        mailHeader.Children.Add(PageFactory.Section("Cuenta de correo", "Se usa para enviar el resumen cuando termina cada tarea que lo tenga activado."));
        var mailHelp = new Button
        {
            Content = new FontIcon { Glyph = "\uE897", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18 },
            Style = (Style)Application.Current.Resources["SecondaryButtonStyle"],
            Width = 40,
            Height = 40,
            MinWidth = 40,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(mailHelp, "Ayuda sobre la configuración del correo");
        ToolTipService.SetToolTip(mailHelp, "Ayuda sobre la configuración del correo");
        mailHelp.Click += async (_, _) =>
        {
            if (App.CurrentWindow is { } window) await window.ShowMailHelpAsync();
        };
        mailHelp.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(mailHelp, 1);
        mailHeader.Children.Add(mailHelp);
        mail.Children.Add(mailHeader);
        var oauthActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _connectGoogleMail = PageFactory.Secondary("Conectar con Google", async (_, _) => await ConnectMailAsync(CloudProvider.GoogleDrive));
        _connectMicrosoftMail = PageFactory.Secondary("Conectar con Microsoft", async (_, _) => await ConnectMailAsync(CloudProvider.OneDrive));
        oauthActions.Children.Add(_connectGoogleMail);
        oauthActions.Children.Add(_connectMicrosoftMail);
        var mailConfiguration = new Button
        {
            Content = "Configurar OAuth de correo",
            Style = (Style)Application.Current.Resources["SecondaryButtonStyle"]
        };
        var registrations = new MenuFlyout();
        foreach (var provider in new[] { CloudProvider.GoogleDrive, CloudProvider.OneDrive })
        {
            var item = new MenuFlyoutItem { Text = OAuthEmailService.ProviderName(provider) };
            item.Click += async (_, _) => await ConfigureMailRegistrationAsync(provider);
            registrations.Items.Add(item);
        }
        mailConfiguration.Flyout = registrations;
        oauthActions.Children.Add(mailConfiguration);
        mail.Children.Add(oauthActions);
        mail.Children.Add(PageFactory.Text("Configura el registro de correo para activar el botón del proveedor. Puedes copiar un registro de Destinos.", 11, false, "TextSecondaryBrush"));
        mail.Children.Add(_oauthStatus);
        _disconnectOAuth = PageFactory.Secondary("Desconectar cuenta de correo", (_, _) =>
        {
            try
            {
                OAuthEmailService.Disconnect();
                _smtpStatus.Visibility = Visibility.Collapsed;
                UpdateMailMode();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetSmtpError(ex.Message); }
        });
        mail.Children.Add(_disconnectOAuth);
        _smtpSecurity.SelectedIndex = 0;
        _smtpSecurity.SelectionChanged += (_, _) =>
        {
            if (_smtpSecurity.SelectedIndex == 1 && _smtpPort.Text == "587") _smtpPort.Text = "465";
            else if (_smtpSecurity.SelectedIndex == 0 && _smtpPort.Text == "465") _smtpPort.Text = "587";
        };
        LoadSmtpAccount();
        _smtpServer.TextChanged += (_, _) => UpdateSmtpPasswordHint();
        _smtpUsername.TextChanged += (_, _) => UpdateSmtpPasswordHint();
        UpdateSmtpPasswordHint();
        _smtpPort.Width = 140;
        _smtpSecurity.Width = 210;
        _smtpPort.HorizontalAlignment = HorizontalAlignment.Left;
        _smtpSecurity.HorizontalAlignment = HorizontalAlignment.Left;
        var serverRow = new Grid { ColumnSpacing = 14, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } } };
        serverRow.Children.Add(PageFactory.Field("SERVIDOR SMTP", _smtpServer));
        var portField = PageFactory.Field("PUERTO SMTP", _smtpPort); Grid.SetColumn(portField, 1); serverRow.Children.Add(portField);
        var securityField = PageFactory.Field("SEGURIDAD", _smtpSecurity); Grid.SetColumn(securityField, 2); serverRow.Children.Add(securityField);
        _smtpFields.Children.Add(serverRow);
        _smtpFields.Children.Add(PageFactory.Field("DIRECCIÓN DEL REMITENTE", _smtpSender));
        _smtpFields.Children.Add(TwoFields(PageFactory.Field("USUARIO SMTP", _smtpUsername), PageFactory.Field("CONTRASEÑA SMTP", _smtpPassword)));
        _smtpFields.Children.Add(PageFactory.Text("Usa la contraseña SMTP que indique tu proveedor. Para Gmail y Yahoo, genera una contraseña de aplicación. Si cambias de servidor o usuario, introduce la nueva contraseña.", 11, false, "TextSecondaryBrush"));
        _smtpFields.Children.Add(PageFactory.Primary("Guardar cuenta", SaveSmtp_Click));
        mail.Children.Add(_smtpFields);
        mail.Children.Add(PageFactory.Field("DESTINATARIO PARA PROBAR", _testRecipient));
        var mailActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        mailActions.Children.Add(PageFactory.Secondary("Enviar prueba", TestSmtp_Click));
        mail.Children.Add(mailActions);
        mail.Children.Add(_smtpStatus);
        UpdateMailMode();
        root.Children.Add(PageFactory.Card(mail, new Thickness(20, 16, 20, 10)));

        var security = new StackPanel { Spacing = 10 }; security.Children.Add(PageFactory.Section("Seguridad")); security.Children.Add(PageFactory.Text("Las contraseñas de ZIP no se guardan. Las conexiones de bases de datos y la contraseña SMTP de las tareas se protegen con DPAPI para la cuenta de Windows que las creó. Los ZIP cifrados usan AES-256.", 12, false, "TextSecondaryBrush"));
        security.Children.Add(PageFactory.Text("El correo de finalización usa la seguridad SMTP configurada. La notificación se intenta al terminar la copia y el script posterior, tanto si la copia finaliza correctamente como si falla.", 10, false, "TextSecondaryBrush"));
        root.Children.Add(PageFactory.Card(security));
        var db = new StackPanel { Spacing = 10 };
        db.Children.Add(PageFactory.Section("MySQL / MariaDB"));
        db.Children.Add(PageFactory.Text("Configura el cliente para exportar bases de datos MySQL / MariaDB. Si la ruta no existe o está vacía, se usará el incluido con YBackup.", 12, false, "TextSecondaryBrush"));
        _mySqlDumpPath.Text = Preferences.Get("Database.MySqlDumpPath", "");
        var dumpPathRow = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Bottom, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        dumpPathRow.Children.Add(PageFactory.Field("CLIENTE DE EXPORTACIÓN (OPCIONAL)", _mySqlDumpPath));
        var browseDump = PageFactory.Secondary("Examinar…", BrowseMySqlDump_Click);
        browseDump.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(browseDump, 1);
        dumpPathRow.Children.Add(browseDump);
        db.Children.Add(dumpPathRow);
        var dumpPathStatus = PageFactory.Text("", 11, false, "TextSecondaryBrush");
        db.Children.Add(dumpPathStatus);
        db.Children.Add(PageFactory.Primary("Guardar cliente MySQL", (_, _) =>
        {
            var value = _mySqlDumpPath.Text.Trim().Trim('"');
            if (value.Length > 0 && !File.Exists(value))
            {
                dumpPathStatus.Text = "No se encuentra el archivo. Se usará el cliente incluido con YBackup hasta que indiques una ruta válida.";
                dumpPathStatus.Foreground = PageFactory.Brush("OrangeBrush");
                return;
            }
            Preferences.Set("Database.MySqlDumpPath", value.Length == 0 ? "" : Path.GetFullPath(value));
            dumpPathStatus.Text = value.Length == 0 ? "Se usará el cliente incluido con YBackup." : "Cliente MySQL guardado.";
            dumpPathStatus.Foreground = PageFactory.Brush("TextSecondaryBrush");
        }));
        root.Children.Add(PageFactory.Card(db));
        _sqlStaging.Text = Preferences.Get("Database.SqlServerStagingPath", "");
        var savedStagingMode = Preferences.Get("Database.SqlServerStagingMode", "");
        _sqlStagingMode.SelectedIndex = savedStagingMode switch
        {
            "Local" => 0,
            "UNC" => 1,
            _ => _sqlStaging.Text.TrimStart().StartsWith("\\\\", StringComparison.Ordinal) ? 1 : 0
        };
        _sqlStagingMode.Width = 380;
        _sqlStagingMode.HorizontalAlignment = HorizontalAlignment.Left;
        var staging = new StackPanel { Spacing = 10 };
        var stagingHeader = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } }
        };
        var stagingHeaderText = new StackPanel { Spacing = 5, Children =
        {
            PageFactory.Text("Carpeta temporal de SQL Server", 15, true),
            PageFactory.Text("SQL Server guarda aquí el archivo .bak temporal antes de que YBackup lo procese.", 12, false, "TextSecondaryBrush")
        } };
        stagingHeader.Children.Add(stagingHeaderText);
        var stagingHelp = new Button
        {
            Content = new FontIcon { Glyph = "\uE897", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18 },
            Style = (Style)Application.Current.Resources["SecondaryButtonStyle"],
            Width = 40, Height = 40, MinWidth = 40, Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(stagingHelp, "Ayuda sobre el área temporal de SQL Server");
        ToolTipService.SetToolTip(stagingHelp, "Ayuda sobre el área temporal de SQL Server");
        stagingHelp.Click += async (_, _) => await ShowSqlStagingHelpAsync();
        Grid.SetColumn(stagingHelp, 1);
        stagingHeader.Children.Add(stagingHelp);
        staging.Children.Add(stagingHeader);
        staging.Children.Add(PageFactory.Field("TIPO DE RUTA", _sqlStagingMode));
        void UpdateSqlStagingLabel() => _sqlStagingLabel.Text = LocalizationService.Translate(_sqlStagingMode.SelectedIndex == 0 ? "RUTA LOCAL" : "RUTA UNC");
        _sqlStagingMode.SelectionChanged += (_, _) => UpdateSqlStagingLabel();
        UpdateSqlStagingLabel();
        var stagingPathRow = new Grid
        {
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Bottom,
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } }
        };
        stagingPathRow.Children.Add(_sqlStaging);
        var browseStaging = PageFactory.Secondary("Examinar…", BrowseSqlStaging_Click);
        Grid.SetColumn(browseStaging, 1);
        stagingPathRow.Children.Add(browseStaging);
        var stagingPathField = new StackPanel { Spacing = 5, Children = { _sqlStagingLabel, stagingPathRow } };
        staging.Children.Add(stagingPathField);
        staging.Children.Add(_stagingStatus);
        staging.Children.Add(PageFactory.Primary("Guardar ruta temporal", (_, _) =>
        {
            var value = _sqlStaging.Text.Trim();
            var isUnc = value.StartsWith("\\\\", StringComparison.Ordinal);
            var wantsUnc = _sqlStagingMode.SelectedIndex == 1;
            if (string.IsNullOrWhiteSpace(value))
            {
                _stagingStatus.Text = "Indica una carpeta temporal.";
                _stagingStatus.Foreground = PageFactory.Brush("OrangeBrush");
                return;
            }
            if (wantsUnc != isUnc)
            {
                _stagingStatus.Text = wantsUnc
                    ? "La ruta UNC debe empezar por \\\\. Ejemplo: \\\\servidor\\recurso\\YBackup."
                    : "La ruta local debe ser una carpeta de disco, por ejemplo C:\\Temp\\SQL, no una ruta UNC."
                ;
                _stagingStatus.Foreground = PageFactory.Brush("OrangeBrush");
                return;
            }
            try
            {
                Preferences.Set("Database.SqlServerStagingPath", Path.GetFullPath(value));
                Preferences.Set("Database.SqlServerStagingMode", wantsUnc ? "UNC" : "Local");
                _stagingStatus.Text = "Ruta temporal SQL Server guardada.";
                _stagingStatus.Foreground = PageFactory.Brush("GreenBrush");
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { _stagingStatus.Text = ex.Message; _stagingStatus.Foreground = PageFactory.Brush("OrangeBrush"); }
        }));
        root.Children.Add(PageFactory.Card(staging));
        Content = root;
    }

    private static Grid TwoFields(FrameworkElement left, FrameworkElement right)
    {
        var grid = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        grid.Children.Add(left); Grid.SetColumn(right, 1); grid.Children.Add(right); return grid;
    }

    private async void BrowseMySqlDump_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".exe");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.CurrentWindow!));
        var file = await picker.PickSingleFileAsync();
        if (file is not null) _mySqlDumpPath.Text = file.Path;
    }

    private async Task ShowSqlStagingHelpAsync()
    {
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(PageFactory.Text("Cuando el destino final es una unidad en la nube, SQL Server crea aquí el archivo .bak y YBackup lo empaqueta antes de subirlo. Esta carpeta temporal es distinta de la carpeta de destino. Para destinos locales, el archivo .bak se escribe directamente en el destino.", 12, false, "TextSecondaryBrush"));
        content.Children.Add(PageFactory.Section("Ruta local", "Úsala si SQL Server está instalado en este mismo equipo."));
        content.Children.Add(PageFactory.Text("Ejemplo: C:\\Temp\\SQL. SQL Server escribe en el disco local del equipo donde se ejecuta el servicio. Concede permiso de modificación a la identidad del servicio SQL Server y a la cuenta de Windows que ejecuta YBackup.", 11, false, "TextSecondaryBrush"));
        content.Children.Add(PageFactory.Text("En la instancia predeterminada, la identidad suele ser NT SERVICE\\MSSQLSERVER; comprueba el nombre real en SQL Server Configuration Manager o con la consulta sys.dm_server_services.", 11, false, "TextSecondaryBrush"));
        content.Children.Add(PageFactory.Section("Ruta UNC", "Úsala si SQL Server está en otro equipo o si necesitas una carpeta compartida."));
        content.Children.Add(PageFactory.Text("Ejemplo: \\\\servidor\\recurso\\YBackup. La identidad del servicio SQL Server necesita permiso de escritura en el recurso compartido y en Seguridad (NTFS). La cuenta que ejecuta YBackup también necesita acceso para leer y limpiar los archivos temporales. Las unidades de red asignadas, como Z:, no suelen estar disponibles para los servicios.", 11, false, "TextSecondaryBrush"));
        content.Children.Add(PageFactory.Text("Si usa una cuenta virtual, en la red el servicio puede identificarse con la cuenta del equipo, como DOMINIO\\EQUIPO$. Comprueba la identidad exacta antes de conceder permisos.", 11, false, "TextSecondaryBrush"));
        content.Children.Add(PageFactory.Text("Si eliges una ruta local, el servidor SQL debe ser este equipo. Si el servidor es remoto, elige UNC y usa una ruta que el servicio de SQL Server pueda alcanzar.", 11, false, "TextSecondaryBrush"));
        var dialog = new ContentDialog
        {
            Title = "Ayuda: área temporal de SQL Server",
            Content = PageFactory.HelpScroll(content, Math.Clamp(XamlRoot.Size.Height * 0.55, 220, 460)),
            RequestedTheme = MainWindow.ActiveTheme,
            CloseButtonText = "Cerrar",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        var helpScroll = (ScrollView)dialog.Content;
        dialog.Opened += (_, _) => helpScroll.Focus(FocusState.Programmatic);
        using var wheel = new HelpWheelInput(helpScroll);
        await dialog.PrepareForLanguage().ShowAsync();
    }

    private async void BrowseSqlStaging_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FolderPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder,
            ViewMode = Windows.Storage.Pickers.PickerViewMode.List
        };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.CurrentWindow!));
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null) _sqlStaging.Text = folder.Path;
    }

    private static Windows.UI.Color ParseSwatch(string value) => Windows.UI.Color.FromArgb(
        255, Convert.ToByte(value.Substring(1, 2), 16), Convert.ToByte(value.Substring(3, 2), 16), Convert.ToByte(value.Substring(5, 2), 16));

    private void LoadSmtpAccount()
    {
        var account = TaskEmailService.LoadAccount();
        if (account is null) return;
        _smtpServer.Text = account.Server;
        _smtpPort.Text = account.Port.ToString();
        _smtpSender.Text = account.Sender;
        _smtpUsername.Text = account.Username;
        _smtpSecurity.SelectedIndex = account.Security == "SslTls" || account.Port == 465 ? 1 : 0;
        _smtpPassword.PlaceholderText = "Guardada; deja vacío para conservarla";
    }

    private void UpdateMailMode()
    {
        var account = OAuthEmailService.Load();
        _smtpFields.Visibility = account is null ? Visibility.Visible : Visibility.Collapsed;
        _disconnectOAuth.Visibility = account is null ? Visibility.Collapsed : Visibility.Visible;
        _oauthStatus.Visibility = account is null ? Visibility.Collapsed : Visibility.Visible;
        _oauthStatus.Foreground = PageFactory.Brush("GreenBrush");
        _oauthStatus.Text = account is null ? "" : $"{LocalizationService.Translate("Cuenta conectada")} · {OAuthEmailService.ProviderName(account.Provider)} · {account.Address}";
        _connectGoogleMail.IsEnabled = account?.Provider != CloudProvider.GoogleDrive &&
            OAuthEmailService.LoadRegistration(CloudProvider.GoogleDrive) is not null;
        _connectMicrosoftMail.IsEnabled = account?.Provider != CloudProvider.OneDrive &&
            OAuthEmailService.LoadRegistration(CloudProvider.OneDrive) is not null;
    }

    private async Task ConfigureMailRegistrationAsync(CloudProvider provider)
    {
        var google = provider == CloudProvider.GoogleDrive;
        var saved = OAuthEmailService.LoadRegistration(provider);
        var destination = OAuthEmailService.GetDestinationRegistration(provider);
        var client = PageFactory.Input(saved is null ? "Client ID" : "Client ID guardado");
        var secret = new PasswordBox { PlaceholderText = LocalizationService.Translate(saved is null ? "Secreto del cliente" : "Secreto del cliente guardado") };
        var description = google
            ? "Activa la API de Gmail en Google Cloud. Usa un cliente OAuth de tipo Aplicación de escritorio."
            : "En Microsoft Entra, permite cuentas personales y de trabajo, añade http://localhost como retorno de escritorio y concede Mail.Send y User.Read como permisos delegados de Microsoft Graph.";
        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(PageFactory.Text(description, 12, false, "TextSecondaryBrush"));
        form.Children.Add(new HyperlinkButton
        {
            Content = google ? "Google Cloud Console" : "Microsoft Entra",
            NavigateUri = new Uri(google ? "https://console.cloud.google.com/apis/library/gmail.googleapis.com" : "https://entra.microsoft.com/")
        });
        var credentials = new StackPanel { Spacing = 10 };
        credentials.Children.Add(PageFactory.Field("CLIENT ID", client));
        if (google) credentials.Children.Add(PageFactory.Field("Secreto del cliente", secret));
        var copyRegistration = new CheckBox
        {
            Content = google ? "Copiar el registro de Google Drive" : "Copiar el registro de OneDrive"
        };
        if (destination is not null)
        {
            copyRegistration.Checked += (_, _) => credentials.Visibility = Visibility.Collapsed;
            copyRegistration.Unchecked += (_, _) => credentials.Visibility = Visibility.Visible;
            form.Children.Add(copyRegistration);
        }
        form.Children.Add(credentials);
        var dialog = new ContentDialog
        {
            Title = LocalizationService.Translate("Configurar OAuth de correo") + " · " + OAuthEmailService.ProviderName(provider),
            Content = form,
            PrimaryButtonText = "Guardar y conectar",
            SecondaryButtonText = "Guardar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        var error = PageFactory.Text("", 11, false, "RedBrush");
        form.Children.Add(error);
        bool SaveRegistration()
        {
            try
            {
                var source = copyRegistration.IsChecked == true ? destination : saved;
                var id = copyRegistration.IsChecked == true || string.IsNullOrWhiteSpace(client.Text)
                    ? source?.ClientId ?? "" : client.Text.Trim();
                var clientSecret = copyRegistration.IsChecked == true ? "" : secret.Password;
                if (google && string.IsNullOrWhiteSpace(clientSecret) && source is not null && id == source.ClientId)
                    clientSecret = TaskSecretProtector.UnprotectValue(source.ProtectedClientSecret);
                OAuthEmailService.SaveRegistration(provider, id, clientSecret);
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                error.Text = LocalizationService.Translate(ex.Message);
                return false;
            }
        }
        dialog.PrimaryButtonClick += (_, args) => args.Cancel = !SaveRegistration();
        dialog.SecondaryButtonClick += (_, args) => args.Cancel = !SaveRegistration();
        var choice = await dialog.PrepareForLanguage().ShowAsync();
        if (choice == ContentDialogResult.None) return;

        UpdateMailMode();
        if (choice == ContentDialogResult.Primary)
            await ConnectMailAsync(provider);
        else
        {
            _smtpStatus.Text = LocalizationService.Translate(OAuthEmailService.Load()?.Provider == provider
                ? "Registro OAuth guardado."
                : "Registro OAuth guardado. Pulsa Conectar para autorizar el envío.");
            _smtpStatus.Visibility = Visibility.Visible;
            _smtpStatus.Foreground = PageFactory.Brush("TextSecondaryBrush");
        }
    }

    private async Task ConnectMailAsync(CloudProvider provider)
    {
        var google = provider == CloudProvider.GoogleDrive;
        var name = OAuthEmailService.ProviderName(provider);
        var registration = OAuthEmailService.LoadRegistration(provider);
        if (registration is null) return;

        using var cancellation = new CancellationTokenSource();
        var progress = new ContentDialog
        {
            Title = google ? "Conectar con Google" : "Conectar con Microsoft",
            Content = PageFactory.Text("Completa la autorización en el navegador y vuelve a YBackup.", 13, false, "TextSecondaryBrush"),
            CloseButtonText = "Cancelar",
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        progress.CloseButtonClick += (_, args) =>
        {
            args.Cancel = true;
            cancellation.Cancel();
        };
        var operation = progress.PrepareForLanguage().ShowAsync();
        try
        {
            await OAuthEmailService.ConnectAsync(provider, registration, cancellation.Token);
            UpdateMailMode();
            _smtpStatus.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _smtpStatus.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or IOException or
            TimeoutException or OperationCanceledException or System.Net.Http.HttpRequestException or
            System.Net.Sockets.SocketException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            SetSmtpError($"{name} · {LocalizationService.Translate(ex.Message)}");
        }
        finally
        {
            progress.Hide();
            await operation;
        }
    }

    private void SaveSmtp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!int.TryParse(_smtpPort.Text, out var port)) throw new ArgumentException("El puerto SMTP debe ser un número.");
            var password = _smtpPassword.Password;
            if (string.IsNullOrEmpty(password) && CanReuseSmtpPassword() is { } existing)
                password = TaskSecretProtector.UnprotectValue(existing.ProtectedPassword);
            TaskEmailService.SaveAccount(_smtpServer.Text, port, _smtpSender.Text, _smtpUsername.Text, password, _smtpSecurity.SelectedIndex == 1 ? "SslTls" : "StartTls");
            _smtpPassword.Password = "";
            UpdateSmtpPasswordHint();
            _smtpStatus.Text = "Cuenta SMTP guardada de forma protegida.";
            _smtpStatus.Visibility = Visibility.Visible;
            _smtpStatus.Foreground = PageFactory.Brush("GreenBrush");
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetSmtpError(ex.Message);
        }
    }

    private SmtpAccount? CanReuseSmtpPassword()
    {
        var account = TaskEmailService.LoadAccount();
        return account is not null && string.Equals(account.Server, _smtpServer.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(account.Username, _smtpUsername.Text.Trim(), StringComparison.OrdinalIgnoreCase) ? account : null;
    }

    private void UpdateSmtpPasswordHint()
    {
        _smtpPassword.PlaceholderText = CanReuseSmtpPassword() is not null
            ? "Guardada; deja vacío para conservarla"
            : "Introduce la contraseña SMTP para esta cuenta";
    }

    private async void TestSmtp_Click(object sender, RoutedEventArgs e)
    {
        ContentDialog? progressDialog = null;
        Windows.Foundation.IAsyncOperation<ContentDialogResult>? progressOperation = null;
        using var cancelTest = new CancellationTokenSource();
        var userCancelled = false;
        try
        {
            var oauth = OAuthEmailService.Load();
            var port = 0;
            if (oauth is null && !int.TryParse(_smtpPort.Text, out port)) throw new ArgumentException("El puerto SMTP debe ser un número.");
            var password = _smtpPassword.Password;
            if (oauth is null && string.IsNullOrEmpty(password) && CanReuseSmtpPassword() is { } existing)
                password = TaskSecretProtector.UnprotectValue(existing.ProtectedPassword);

            var progressContent = new StackPanel { Spacing = 14, MinWidth = 360, Padding = new Thickness(8, 12, 8, 12) };
            progressContent.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4 });
            var progressText = PageFactory.Text("Enviando un correo de prueba… (máximo 30 segundos)", 13, false, "TextSecondaryBrush");
            progressContent.Children.Add(progressText);
            progressDialog = new ContentDialog
            {
                Title = "Probando la cuenta de correo",
                Content = progressContent,
                CloseButtonText = "Cancelar prueba",
                RequestedTheme = MainWindow.ActiveTheme,
                XamlRoot = XamlRoot
            };
            progressDialog.CloseButtonClick += (_, args) =>
            {
                args.Cancel = true;
                userCancelled = true;
                progressText.Text = LocalizationService.Translate("Cancelando la prueba…");
                cancelTest.Cancel();
            };
            progressOperation = progressDialog.PrepareForLanguage().ShowAsync();
            await Task.Delay(100);

            var recipient = string.IsNullOrWhiteSpace(_testRecipient.Text) ? oauth?.Address ?? _smtpSender.Text : _testRecipient.Text.Trim();
            if (oauth is null)
                await TaskEmailService.SendTestAsync(_smtpServer.Text, port, _smtpSender.Text, _smtpUsername.Text, password, recipient, _smtpSecurity.SelectedIndex == 1 ? "SslTls" : "StartTls", cancelTest.Token);
            else
            {
                using var message = new System.Net.Mail.MailMessage(oauth.Address, recipient,
                    LocalizationService.Translate("Prueba de correo de YBackup"),
                    LocalizationService.Translate("La configuración de correo de YBackup funciona."));
                await OAuthEmailService.SendMailAsync(oauth, message, cancelTest.Token);
            }
            _smtpStatus.Text = LocalizationService.Translate("Correo de prueba enviado.");
            _smtpStatus.Visibility = Visibility.Visible;
            _smtpStatus.Foreground = PageFactory.Brush("GreenBrush");
        }
        catch (OperationCanceledException) when (userCancelled)
        {
            _smtpStatus.Text = LocalizationService.Translate("Prueba cancelada.");
            _smtpStatus.Visibility = Visibility.Visible;
            _smtpStatus.Foreground = PageFactory.Brush("TextSecondaryBrush");
        }
        catch (OperationCanceledException)
        {
            SetSmtpError("La prueba de correo superó el límite de 30 segundos.");
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or System.ComponentModel.Win32Exception or InvalidOperationException or System.Net.Mail.SmtpException or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException or IOException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException)
        {
            SetSmtpError(DescribeSmtpError(ex));
        }
        finally
        {
            if (progressDialog is not null)
            {
                progressDialog.Hide();
                if (progressOperation is not null) await progressOperation;
            }
        }
    }

    private static string DescribeSmtpError(Exception exception) => exception switch
    {
        System.Net.Mail.SmtpException smtp when smtp.Message.Contains("5.7.9", StringComparison.OrdinalIgnoreCase) || smtp.Message.Contains("InvalidSecondFactor", StringComparison.OrdinalIgnoreCase) => "Google exige una contraseña de aplicación para SMTP. Crea una en la seguridad de tu cuenta de Google y escríbela en Contraseña SMTP; si el campo está vacío, YBackup conserva la contraseña guardada. Detalle: " + smtp.Message,
        System.Net.Mail.SmtpException smtp when smtp.Message.Contains("5.7.14", StringComparison.OrdinalIgnoreCase) => "Google necesita que inicies sesión en la cuenta desde el navegador antes de permitir SMTP. Completa la verificación de la cuenta y vuelve a probar. Detalle: " + smtp.Message,
        System.Net.Mail.SmtpException smtp when smtp.StatusCode == System.Net.Mail.SmtpStatusCode.GeneralFailure && (smtp.Message.Contains("rechazó la autenticación", StringComparison.OrdinalIgnoreCase) || smtp.Message.Contains("535", StringComparison.OrdinalIgnoreCase) || smtp.Message.Contains("authentication", StringComparison.OrdinalIgnoreCase) || smtp.Message.Contains("credentials", StringComparison.OrdinalIgnoreCase)) => "El servidor SMTP rechazó la autenticación. Comprueba que el usuario sea la dirección completa del buzón y que la contraseña sea la de ese buzón. Detalle: " + smtp.Message,
        System.Net.Mail.SmtpException smtp when smtp.StatusCode == System.Net.Mail.SmtpStatusCode.GeneralFailure => "No se pudo completar el envío SMTP. Comprueba servidor, puerto, cifrado y credenciales. Detalle: " + smtp.Message,
        System.Net.Mail.SmtpException smtp when (int)smtp.StatusCode is >= 500 and < 600 => "El servidor SMTP rechazó el envío. Comprueba usuario, contraseña y que el remitente esté autorizado para esa cuenta. El proveedor respondió: " + smtp.Message,
        System.Net.Mail.SmtpException smtp => "El servidor SMTP no pudo aceptar el mensaje. Comprueba la configuración de la cuenta. Detalle del proveedor: " + smtp.Message,
        System.Net.Sockets.SocketException => "No se pudo alcanzar el servidor SMTP. Comprueba el nombre del servidor, la conexión a Internet y que el puerto no esté bloqueado.",
        System.ComponentModel.Win32Exception => "Windows no pudo recuperar la contraseña SMTP cifrada para esta cuenta. Vuelve a introducirla y guarda la cuenta desde el mismo usuario de Windows.",
        _ => exception.Message
    };

    private void SetSmtpError(string message)
    {
        _smtpStatus.Text = LocalizationService.Translate(message);
        _smtpStatus.Visibility = Visibility.Visible;
        _smtpStatus.Foreground = PageFactory.Brush("OrangeBrush");
    }
}
