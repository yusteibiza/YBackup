using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YBackup.Services;

namespace YBackup.Views;

public sealed class SettingsPage : UserControl
{
    private readonly Action<ElementTheme> _changeTheme;
    public SettingsPage(Action<ElementTheme> changeTheme)
    {
        _changeTheme = changeTheme;
        var root = new StackPanel { Spacing = 16, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(PageFactory.Text("Personaliza el aspecto y el comportamiento de YBackup en este equipo.", 12, false, "TextSecondaryBrush"));
        var theme = PageFactory.Combo("Sistema", "Claro", "Oscuro");
        theme.SelectedIndex = Preferences.Get("Theme", "Default") switch { "Light" => 1, "Dark" => 2, _ => 0 };
        theme.SelectionChanged += (_, _) => { var selected = theme.SelectedIndex switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default }; Preferences.Set("Theme", selected.ToString()); _changeTheme(selected); };
        var appearance = new StackPanel { Spacing = 13 }; appearance.Children.Add(PageFactory.Section("Apariencia", "El modo sistema sigue las preferencias de Windows.")); appearance.Children.Add(PageFactory.Field("TEMA", theme));
        root.Children.Add(PageFactory.Card(appearance));
        var security = new StackPanel { Spacing = 10 }; security.Children.Add(PageFactory.Section("Seguridad")); security.Children.Add(PageFactory.Text("Las contraseñas de ZIP se usan durante la operación y no se guardan en el registro. Las copias cifradas usan AES-256.", 12, false, "TextSecondaryBrush"));
        var email = PageFactory.Input("servidor SMTP, remitente y destinatario"); email.IsEnabled = false;
        security.Children.Add(PageFactory.Text("La exportación genera un archivo de texto y abre un borrador de correo; adjunta el archivo desde tu aplicación de correo.", 10, false, "TextSecondaryBrush"));
        root.Children.Add(PageFactory.Card(security));
        var db = new StackPanel { Spacing = 10 }; db.Children.Add(PageFactory.Section("Bases de datos")); db.Children.Add(PageFactory.Text("SQL Server y MySQL se exportan como sentencias INSERT por tabla. Para bases grandes, conviene configurar los clientes oficiales (sqlcmd / mysqldump) y límites de memoria adaptados.", 12, false, "TextSecondaryBrush")); root.Children.Add(PageFactory.Card(db));
        Content = root;
    }
}
