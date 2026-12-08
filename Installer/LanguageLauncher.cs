using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("YBackup Setup")]
[assembly: AssemblyProduct("YBackup")]

internal static class LanguageLauncher
{
    private const string InstallerFileName = "YBackup-Install.exe";
    private static readonly string[,] Languages =
    {
        { "es", "Español", "Idioma de instalación", "Elige el idioma del asistente.", "Continuar", "Cancelar" },
        { "ca", "Català", "Idioma de la instal·lació", "Tria l’idioma de l’assistent.", "Continua", "Cancel·la" },
        { "en", "English", "Setup language", "Choose the language for the installer.", "Continue", "Cancel" },
        { "fr", "Français", "Langue d’installation", "Choisissez la langue de l’assistant.", "Continuer", "Annuler" },
        { "it", "Italiano", "Lingua di installazione", "Scegli la lingua della procedura guidata.", "Continua", "Annulla" },
        { "pt", "Português", "Idioma de instalação", "Escolha o idioma do assistente.", "Continuar", "Cancelar" }
    };

    [STAThread]
    private static int Main(string[] args)
    {
        bool silent = args.Any(arg => Matches(arg, "/SILENT") || Matches(arg, "/VERYSILENT"));
        bool skipLanguageDialog = silent || args.Any(arg => arg.StartsWith("/LANG=", StringComparison.OrdinalIgnoreCase)
            || Matches(arg, "/HELP") || Matches(arg, "/?"));
        string commandLine = Environment.CommandLine.TrimStart();
        int executableEnd = commandLine.StartsWith("\"") ? commandLine.IndexOf('"', 1) + 1
            : commandLine.IndexOfAny(new[] { ' ', '\t' });
        string arguments = executableEnd < 0 ? "" : commandLine.Substring(executableEnd).TrimStart();

        if (!skipLanguageDialog)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string language = ChooseLanguage();
            if (language == null)
                return 2;
            arguments = "/LANG=" + language + " " + arguments;
        }

        string temporaryDirectory = Path.Combine(Path.GetTempPath(), "YBackup-Setup-" + Guid.NewGuid().ToString("N"));
        string installerPath = Path.Combine(temporaryDirectory, InstallerFileName);
        try
        {
            Directory.CreateDirectory(temporaryDirectory);
            using (var payload = typeof(LanguageLauncher).Assembly.GetManifestResourceStream(InstallerFileName))
            using (var extractedInstaller = new FileStream(installerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                payload.CopyTo(extractedInstaller);

            var startInfo = new ProcessStartInfo(installerPath, arguments) { UseShellExecute = false };
            using (var installer = Process.Start(startInfo))
            {
                installer.WaitForExit();
                return installer.ExitCode;
            }
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception))
                throw;
            if (!silent)
                MessageBox.Show(ex.Message, "YBackup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            try
            {
                File.Delete(installerPath);
                if (Directory.Exists(temporaryDirectory))
                    Directory.Delete(temporaryDirectory);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool Matches(string argument, string option)
    {
        return string.Equals(argument, option, StringComparison.OrdinalIgnoreCase);
    }

    private static string ChooseLanguage()
    {
        using (var dialog = new Form())
        {
            dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
            dialog.StartPosition = FormStartPosition.CenterScreen;
            dialog.MaximizeBox = false;
            dialog.MinimizeBox = false;
            dialog.AutoScaleMode = AutoScaleMode.Font;
            dialog.AutoSize = true;
            dialog.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            dialog.Font = SystemFonts.MessageBoxFont;
            dialog.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            var prompt = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 9) };
            var languages = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, Margin = new Padding(0) };
            var continueButton = new Button { AutoSize = true, DialogResult = DialogResult.OK };
            var cancelButton = new Button { AutoSize = true, DialogResult = DialogResult.Cancel };
            dialog.AcceptButton = continueButton;
            dialog.CancelButton = cancelButton;

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 14, 0, 0) };
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(continueButton);

            var fields = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill, Padding = new Padding(20), MinimumSize = new Size(340, 0) };
            fields.Controls.Add(prompt, 0, 0);
            fields.Controls.Add(languages, 0, 1);
            fields.Controls.Add(buttons, 0, 2);
            dialog.Controls.Add(fields);

            string preferred = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            int defaultIndex = 0;
            for (int index = 0; index < Languages.GetLength(0); index++)
            {
                languages.Items.Add(Languages[index, 1]);
                if (Languages[index, 0] == preferred)
                    defaultIndex = index;
            }
            languages.SelectedIndexChanged += (_, __) =>
            {
                int index = languages.SelectedIndex;
                dialog.Text = "YBackup — " + Languages[index, 2];
                prompt.Text = Languages[index, 3];
                languages.AccessibleName = Languages[index, 2];
                continueButton.Text = Languages[index, 4];
                cancelButton.Text = Languages[index, 5];
            };
            languages.SelectedIndex = defaultIndex;
            dialog.ActiveControl = languages;
            return dialog.ShowDialog() == DialogResult.OK ? Languages[languages.SelectedIndex, 0] : null;
        }
    }
}
