using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using YBackup.Services;

namespace YBackup.Views;

public sealed class DestinationsPage : UserControl
{
    private readonly TextBox _local = PageFactory.Input("Carpeta local de copias");
    private readonly TextBlock _localStatus = PageFactory.Text("", 10, false, "TextSecondaryBrush");
    private readonly TextBlock _identityHint = PageFactory.Text("", 10, false, "TextSecondaryBrush");
    private readonly ComboBox _localIdentityMode = PageFactory.Combo("Archivo en raíz", "Nombre de volumen");
    private readonly TextBox _localVolumeLabel = PageFactory.Input("Nombre del volumen (tal como aparece en Windows)");
    private readonly UIElement _volumeLabelField;

    public DestinationsPage()
    {
        _local.Text = Preferences.Get("Destination.Local", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YBackup"));
        var root = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Stretch };
        root.Children.Add(PageFactory.Text("Configura el disco local o conecta directamente tu cuenta de nube mediante autorización OAuth. Las copias se envían a la API del proveedor; no necesitan una carpeta sincronizada.", 12, false, "TextSecondaryBrush"));
        var local = new StackPanel { Spacing = 13 };
        local.Children.Add(PageFactory.Section("Disco local", "Destino disponible en este equipo."));
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        row.Children.Add(_local);
        var browse = PageFactory.Secondary("Examinar…", Browse_Click);
        Grid.SetColumn(browse, 1);
        row.Children.Add(browse);
        local.Children.Add(PageFactory.Field("CARPETA DE COPIAS", row));
        var identityRow = new Grid
        {
            ColumnSpacing = 18,
            VerticalAlignment = VerticalAlignment.Center,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(320) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
            }
        };
        identityRow.Children.Add(PageFactory.Field("IDENTIFICAR UNIDAD", _localIdentityMode));
        // The left cell includes both its label and combo. Offset the hint by
        // the label height so its text is centered against the combo itself.
        _identityHint.VerticalAlignment = VerticalAlignment.Center;
        _identityHint.Margin = new Thickness(0, 20, 0, 0);
        Grid.SetColumn(_identityHint, 1);
        identityRow.Children.Add(_identityHint);
        local.Children.Add(identityRow);
        _volumeLabelField = PageFactory.Field("NOMBRE DEL VOLUMEN", _localVolumeLabel);
        _volumeLabelField.Visibility = Visibility.Collapsed;
        local.Children.Add(_volumeLabelField);
        local.Children.Add(_localStatus);
        local.Children.Add(PageFactory.Primary("Guardar destino", SaveLocal_Click));
        root.Children.Add(PageFactory.Card(local));
        _localIdentityMode.SelectedIndex = LocalDestinationBinding.IdentityMode == "Label" ? 1 : 0;
        _volumeLabelField.Visibility = _localIdentityMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        UpdateIdentityHint();
        _localIdentityMode.SelectionChanged += async (_, _) =>
        {
            Preferences.Set(LocalDestinationBinding.IdentityModePreference, _localIdentityMode.SelectedIndex == 1 ? "Label" : "Marker");
            _volumeLabelField.Visibility = _localIdentityMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            UpdateIdentityHint();
            await RefreshVolumeLabelAsync();
        };
        root.Children.Add(CloudCard(CloudProvider.OneDrive));
        root.Children.Add(CloudCard(CloudProvider.GoogleDrive));
        Content = root;
        _ = RefreshVolumeLabelAsync();
    }

    private async Task ShowOAuthHelpAsync(CloudProvider provider)
    {
        var content = new StackPanel { Spacing = 14, MaxWidth = 720 };
        var google = provider == CloudProvider.GoogleDrive;
        if (LocalizationService.Language != "es")
        {
            var translated = GetLocalizedOAuthHelp(google, LocalizationService.Language);
            content.Children.Add(PageFactory.Text(translated.Intro, 12, false, "TextSecondaryBrush"));
            AddHelpSection(content, translated.SetupTitle, translated.Steps);
            AddHelpSection(content, translated.ErrorsTitle, translated.Errors);
            AddHelpSection(content, translated.AfterTitle, translated.After);
            content.Margin = new Thickness(0, 0, 0, 12);
            var localizedLinks = new Grid { ColumnSpacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, MinHeight = 48 };
            for (var index = 0; index < 3; index++) localizedLinks.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            localizedLinks.Children.Add(HelpLink(google ? "Google Cloud" : "Microsoft Entra", google ? "https://console.cloud.google.com/" : "https://entra.microsoft.com/", 0));
            localizedLinks.Children.Add(HelpLink(translated.OAuthLink, google ? "https://developers.google.com/identity/protocols/oauth2/native-app" : "https://learn.microsoft.com/en-us/entra/identity-platform/scenario-desktop-app-registration", 1));
            localizedLinks.Children.Add(HelpLink(translated.ErrorsLink, google ? "https://developers.google.com/workspace/drive/api/guides/handle-errors" : "https://learn.microsoft.com/en-us/graph/errors", 2));
            var localizedScroll = PageFactory.HelpScroll(content, Math.Clamp(XamlRoot.Size.Height * 0.6, 240, 520));
            var localizedDialog = new ContentDialog
            {
                Title = translated.DialogTitle,
                Content = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, Children = { localizedScroll, localizedLinks } },
                RequestedTheme = MainWindow.ActiveTheme,
                CloseButtonText = translated.Close,
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };
            localizedDialog.Opened += (_, _) => localizedScroll.Focus(FocusState.Programmatic);
            using var localizedWheel = new HelpWheelInput(localizedScroll);
            await localizedDialog.ShowAsync();
            return;
        }
        content.Children.Add(PageFactory.Text($"YBackup se conecta directamente a {CloudStorageService.ProviderName(provider)} mediante OAuth. Sigue estos pasos para registrar tu aplicación y después autoriza tu cuenta desde Destinos.", 12, false, "TextSecondaryBrush"));

        if (google) AddHelpSection(content, "Google Drive · crear cliente OAuth", [
            "1. Abre https://console.cloud.google.com/ e inicia sesión. Crea o selecciona un proyecto dedicado a YBackup.",
            "2. Habilita Google Drive API desde https://console.cloud.google.com/apis/library/drive.googleapis.com (APIs y servicios > Biblioteca).",
            "3. Configura Google Auth Platform > Información de marca con el nombre de la aplicación y un correo de soporte. En Audiencia, elige Externo si conectarás cuentas Google personales. Si la aplicación está en modo Pruebas, añade la cuenta que vas a conectar como usuario de prueba.",
            "4. Abre https://console.cloud.google.com/auth/clients y, en Clientes > Crear cliente, selecciona Aplicación de escritorio. No elijas Aplicación web: YBackup abre el navegador del sistema y recibe la respuesta en un puerto local temporal usando PKCE.",
            "5. Copia el Client ID y el secreto que genera Google y pégalos en los campos de esta tarjeta. Google indica que las aplicaciones instaladas no pueden mantener secreto el secreto de cliente; YBackup cifra la copia local con DPAPI.",
            "6. Vuelve a Destinos y pulsa Autorizar cuenta en la tarjeta Google Drive. Elige la cuenta correcta y acepta el consentimiento. Las copias se guardan en YBackup o en la subcarpeta que configures en esta tarjeta.",
            "7. En modo Pruebas, Google limita la vigencia de los refresh tokens para los ámbitos de Drive; para uso continuado revisa publicación, verificación y audiencia en Google Auth Platform."
        ]);
        if (google) AddHelpSection(content, "Errores frecuentes de Google Drive", [
            "403 SERVICE_DISABLED / accessNotConfigured: habilita Google Drive API en el mismo proyecto de Google Cloud al que pertenece el Client ID guardado en Destinos. Espera unos minutos y vuelve a intentar. La subida fallida no llega a guardarse en Drive.",
            "401 o Invalid Credentials: comprueba que el Client ID y el secreto sean los del cliente OAuth de tipo Aplicación de escritorio. En Destinos, desconecta y vuelve a autorizar la cuenta para renovar el consentimiento.",
            "403 de permisos: confirma que estás autorizando la cuenta correcta y que no has revocado el acceso de YBackup en Google. Si cambiaste proyecto o credenciales, vuelve a autorizar después de actualizar esos datos.",
            "429 / userRateLimitExceeded: se alcanzó un límite de solicitudes. Espera antes de repetir la operación y revisa Cuotas de Google Drive API en el proyecto.",
            "Errores 5xx o de conexión: comprueba Internet, espera unos minutos y prueba otra vez. Abre Registro de actividad para consultar el diagnóstico concreto; no compartas tokens ni secretos."
        ]);
        else AddHelpSection(content, "OneDrive · registrar aplicación Microsoft", [
            "1. Abre https://entra.microsoft.com/ e inicia sesión con la cuenta Microsoft propietaria de la aplicación.",
            "2. Ve a Identidad > Aplicaciones > Registros de aplicaciones > Nuevo registro. Ponle un nombre, por ejemplo YBackup.",
            "3. En Tipos de cuenta admitidos, selecciona cuentas de cualquier directorio organizativo y cuentas Microsoft personales. Así funcionará con cuentas personales de OneDrive y cuentas de trabajo compatibles.",
            "4. Crea el registro y copia el Id. de aplicación (cliente). Pégalo en el campo CLIENT ID DE LA APLICACIÓN de esta tarjeta de OneDrive.",
            "5. En Autenticación, agrega la plataforma Aplicaciones móviles y de escritorio y el URI http://localhost. YBackup usa un puerto local temporal junto con PKCE; no crees una plataforma Web ni un secreto de cliente.",
            "6. En Permisos de API > Agregar un permiso > Microsoft Graph > Permisos delegados, agrega Files.ReadWrite y User.Read. El flujo también solicita offline_access para mantener la autorización entre ejecuciones. En organizaciones puede ser necesario que un administrador conceda consentimiento.",
            "7. Vuelve a Destinos y pulsa Autorizar cuenta en la tarjeta OneDrive. Inicia sesión, revisa el consentimiento y acepta. Las copias se guardan en YBackup o en la subcarpeta que configures en esta tarjeta."
        ]);
        if (!google) AddHelpSection(content, "Errores frecuentes de OneDrive", [
            "401 / Unauthorized: la sesión OAuth puede haber caducado o revocado. En Destinos pulsa Desconectar este equipo y vuelve a autorizar la cuenta.",
            "403 / Forbidden: revisa que el Client ID corresponda al registro correcto y que tenga Microsoft Graph delegado Files.ReadWrite y User.Read con consentimiento. En cuentas de empresa pueden aplicar políticas del administrador o acceso condicional.",
            "AADSTS700016 / invalid client: confirma que pegaste el Id. de aplicación (cliente) del registro de Microsoft Entra, no el Id. de objeto ni el Id. de directorio; comprueba también que el registro no esté deshabilitado.",
            "AADSTS50011 / URI de retorno: en Autenticación del registro, agrega la plataforma Aplicaciones móviles y de escritorio y el retorno http://localhost. No configures YBackup como aplicación Web.",
            "429 / Too Many Requests: Microsoft Graph está limitando temporalmente las solicitudes; espera el intervalo indicado por Microsoft y vuelve a intentar. Para errores 5xx o de conexión, revisa Internet y prueba más tarde.",
            "Si el código no coincide con estos casos, consulta Registro de actividad y la guía oficial de errores. No compartas tokens, contraseñas ni secretos OAuth."
        ]);
        AddHelpSection(content, "Después de conectar", [
            $"En Copias de seguridad o Tareas, elige {CloudStorageService.ProviderName(provider)} como destino. La primera conexión y la creación/subida de la copia necesitan Internet.",
            "Cada usuario de Windows debe registrar sus Client IDs y autorizar su propia cuenta. Los tokens se protegen con DPAPI para ese perfil; otra cuenta de Windows no puede reutilizarlos.",
            "Para comprobarlo con seguridad, usa primero un archivo pequeño de prueba, verifica que aparece en YBackup y en la subcarpeta indicada en Destinos, y restáuralo en una carpeta temporal. No pruebes retención con copias que quieras conservar: puede eliminar versiones antiguas de esa tarea."
        ]);

        content.Margin = new Thickness(0, 0, 0, 12);
        var links = new Grid { ColumnSpacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, MinHeight = 48 };
        for (var index = 0; index < 3; index++) links.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (google)
        {
            links.Children.Add(HelpLink("Google Cloud", "https://console.cloud.google.com/", 0));
            links.Children.Add(HelpLink("Guía OAuth", "https://developers.google.com/identity/protocols/oauth2/native-app", 1));
            links.Children.Add(HelpLink("Errores de Drive", "https://developers.google.com/workspace/drive/api/guides/handle-errors", 2));
        }
        else
        {
            links.Children.Add(HelpLink("Microsoft Entra", "https://entra.microsoft.com/", 0));
            links.Children.Add(HelpLink("Guía OAuth", "https://learn.microsoft.com/en-us/entra/identity-platform/scenario-desktop-app-registration", 1));
            links.Children.Add(HelpLink("Errores de Graph", "https://learn.microsoft.com/en-us/graph/errors", 2));
        }
        var helpScroll = PageFactory.HelpScroll(content, Math.Clamp(XamlRoot.Size.Height * 0.6, 240, 520));
        var dialogContent = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, Children = { helpScroll, links } };
        var dialog = new ContentDialog
        {
            Title = $"Cómo conectar {CloudStorageService.ProviderName(provider)}",
            Content = dialogContent,
            RequestedTheme = MainWindow.ActiveTheme,
            CloseButtonText = "Cerrar",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        dialog.Opened += (_, _) => helpScroll.Focus(FocusState.Programmatic);
        using var wheel = new HelpWheelInput(helpScroll);
        await dialog.PrepareForLanguage().ShowAsync();
    }

    private sealed record LocalizedOAuthHelp(string DialogTitle, string Intro, string SetupTitle, string[] Steps, string ErrorsTitle, string[] Errors, string AfterTitle, string[] After, string OAuthLink, string ErrorsLink, string Close);

    private static LocalizedOAuthHelp GetLocalizedOAuthHelp(bool google, string language)
    {
        var index = language switch { "ca" => 0, "en" => 1, "fr" => 2, "it" => 3, _ => 4 };
        string[][] googleText =
        [
            ["Com connectar Google Drive", "YBackup es connecta directament a Google Drive amb OAuth. Crea un client d’escriptori i després autoritza el compte des de Destinacions.", "Google Drive · Configuració OAuth", "1. Obre Google Cloud Console, crea o tria el projecte de YBackup i habilita Google Drive API.", "2. A Google Auth Platform, configura la pantalla de consentiment. Per a comptes personals, tria Extern; si l’app és en mode de proves, afegeix el teu compte com a usuari de prova.", "3. Crea un client OAuth d’aplicació d’escriptori. No triïs Web: YBackup usa PKCE i el retorn local. Copia el Client ID i el secret.", "4. Enganxa les credencials a Destinacions > Google Drive i prem Autoritzar compte. Tria el compte correcte i accepta el consentiment.", "Errors freqüents", "403: comprova que Drive API estigui habilitada al mateix projecte. 401: revisa les credencials i torna a autoritzar el compte.", "429: espera abans de reintentar. En mode de proves, revisa els usuaris de prova i la vigència del token.", "Després de connectar", "Tria Google Drive com a destí a Còpies o Tasques. Configura la ruta remota a Destinacions; la primera connexió necessita Internet.", "Prova primer amb un fitxer petit i restaura’l en una carpeta temporal per verificar-lo.", "Guia OAuth", "Errors de Drive", "Tanca"],
            ["Connect Google Drive", "YBackup connects directly to Google Drive with OAuth. Create a desktop client, then authorize your account under Destinations.", "Google Drive · OAuth setup", "1. Open Google Cloud Console, create or select the YBackup project, and enable Google Drive API.", "2. Configure the consent screen in Google Auth Platform. Choose External for personal accounts; while in Testing, add your account as a test user.", "3. Create an OAuth client for a Desktop app. Do not choose Web: YBackup uses PKCE and a local return address. Copy the Client ID and secret.", "4. Paste the credentials under Destinations > Google Drive and select Authorize account. Choose the right account and accept consent.", "Common errors", "403: make sure Drive API is enabled in the same project. 401: check the credentials and authorize the account again.", "429: wait before retrying. In Testing mode, check test users and token lifetime.", "After connecting", "Choose Google Drive as the destination in Backups or Tasks. Set the remote folder under Destinations; the first connection needs Internet.", "Start with a small file and restore it to a temporary folder to verify it.", "OAuth guide", "Drive errors", "Close"],
            ["Connecter Google Drive", "YBackup se connecte directement à Google Drive avec OAuth. Créez un client pour ordinateur, puis autorisez votre compte dans Destinations.", "Google Drive · Configuration OAuth", "1. Ouvrez Google Cloud Console, créez ou sélectionnez le projet YBackup et activez Google Drive API.", "2. Configurez l’écran de consentement dans Google Auth Platform. Choisissez Externe pour les comptes personnels ; en mode test, ajoutez votre compte comme utilisateur test.", "3. Créez un client OAuth pour ordinateur. Ne choisissez pas Web : YBackup utilise PKCE et une adresse de retour locale. Copiez le Client ID et le secret.", "4. Collez les identifiants dans Destinations > Google Drive et choisissez Autoriser le compte. Sélectionnez le bon compte et acceptez le consentement.", "Erreurs fréquentes", "403 : vérifiez que Drive API est activée dans le même projet. 401 : vérifiez les identifiants et autorisez de nouveau le compte.", "429 : attendez avant de réessayer. En mode test, vérifiez les utilisateurs test et la durée du jeton.", "Après la connexion", "Choisissez Google Drive comme destination dans Sauvegardes ou Tâches. Définissez le dossier distant dans Destinations ; la première connexion nécessite Internet.", "Commencez par un petit fichier et restaurez-le dans un dossier temporaire pour le vérifier.", "Guide OAuth", "Erreurs Drive", "Fermer"],
            ["Collega Google Drive", "YBackup si collega direttamente a Google Drive tramite OAuth. Crea un client desktop e autorizza l’account da Destinazioni.", "Google Drive · Configurazione OAuth", "1. Apri Google Cloud Console, crea o seleziona il progetto YBackup e abilita Google Drive API.", "2. Configura la schermata di consenso in Google Auth Platform. Scegli Esterno per gli account personali; in modalità di test aggiungi il tuo account come utente di prova.", "3. Crea un client OAuth per app desktop. Non scegliere Web: YBackup usa PKCE e un indirizzo di ritorno locale. Copia Client ID e segreto.", "4. Incolla le credenziali in Destinazioni > Google Drive e scegli Autorizza account. Seleziona l’account corretto e accetta il consenso.", "Errori comuni", "403: verifica che Drive API sia attiva nello stesso progetto. 401: controlla le credenziali e autorizza di nuovo l’account.", "429: attendi prima di riprovare. In modalità di test, controlla utenti di prova e durata del token.", "Dopo la connessione", "Scegli Google Drive come destinazione in Backup o Attività. Imposta la cartella remota in Destinazioni; la prima connessione richiede Internet.", "Inizia con un file piccolo e ripristinalo in una cartella temporanea per verificarlo.", "Guida OAuth", "Errori Drive", "Chiudi"],
            ["Ligar o Google Drive", "O YBackup liga-se diretamente ao Google Drive através de OAuth. Crie um cliente para computador e autorize a conta em Destinos.", "Google Drive · Configuração OAuth", "1. Abra a Google Cloud Console, crie ou selecione o projeto YBackup e ative a Google Drive API.", "2. Configure o ecrã de consentimento no Google Auth Platform. Escolha Externo para contas pessoais; em modo de testes, adicione a sua conta como utilizador de teste.", "3. Crie um cliente OAuth para aplicação de ambiente de trabalho. Não escolha Web: o YBackup usa PKCE e um endereço de retorno local. Copie o Client ID e o segredo.", "4. Cole as credenciais em Destinos > Google Drive e selecione Autorizar conta. Escolha a conta correta e aceite o consentimento.", "Erros frequentes", "403: confirme que a Drive API está ativa no mesmo projeto. 401: verifique as credenciais e volte a autorizar a conta.", "429: aguarde antes de tentar novamente. Em modo de testes, reveja os utilizadores de teste e a validade do token.", "Depois de ligar", "Escolha Google Drive como destino em Cópias ou Tarefas. Configure a pasta remota em Destinos; a primeira ligação precisa de Internet.", "Comece com um ficheiro pequeno e restaure-o numa pasta temporária para o verificar.", "Guia OAuth", "Erros do Drive", "Fechar"]
        ];
        string[][] oneDriveText =
        [
            ["Com connectar OneDrive", "YBackup es connecta a OneDrive mitjançant Microsoft Entra i OAuth. Registra una aplicació d’escriptori i autoritza el compte des de Destinacions.", "OneDrive · Registre de l’aplicació", "1. Obre Microsoft Entra i crea un registre d’aplicació per a YBackup.", "2. Tria els tipus de compte que faran servir l’aplicació. Inclou comptes personals Microsoft si també vols OneDrive personal.", "3. A Autenticació, afegeix la plataforma Aplicacions mòbils i d’escriptori amb http://localhost. No creïs una aplicació Web ni un secret.", "4. Afegeix Microsoft Graph delegat Files.ReadWrite i User.Read. Copia l’Id. d’aplicació a Destinacions i prem Autoritzar compte.", "Errors freqüents", "401: desconnecta el compte a Destinacions i torna a autoritzar. 403: revisa Client ID, permisos i consentiment.", "AADSTS50011: comprova el retorn http://localhost. A organitzacions pot caldre el consentiment de l’administrador.", "Després de connectar", "Tria OneDrive com a destí a Còpies o Tasques. Configura la ruta remota a Destinacions; la primera connexió necessita Internet.", "Prova primer amb un fitxer petit i restaura’l en una carpeta temporal per verificar-lo.", "Guia OAuth", "Errors de Graph", "Tanca"],
            ["Connect OneDrive", "YBackup connects to OneDrive through Microsoft Entra and OAuth. Register a desktop app, then authorize your account under Destinations.", "OneDrive · Register the app", "1. Open Microsoft Entra and create an app registration for YBackup.", "2. Choose which account types can use the app. Include personal Microsoft accounts if you use personal OneDrive.", "3. Under Authentication, add the Mobile and desktop applications platform with http://localhost. Do not create a Web app or a client secret.", "4. Add delegated Microsoft Graph permissions Files.ReadWrite and User.Read. Copy the Application (client) ID to Destinations and authorize the account.", "Common errors", "401: disconnect the account in Destinations and authorize again. 403: check the Client ID, permissions and consent.", "AADSTS50011: check the http://localhost return address. Your organization may require admin consent.", "After connecting", "Choose OneDrive as the destination in Backups or Tasks. Set the remote folder under Destinations; the first connection needs Internet.", "Start with a small file and restore it to a temporary folder to verify it.", "OAuth guide", "Graph errors", "Close"],
            ["Connecter OneDrive", "YBackup se connecte à OneDrive avec Microsoft Entra et OAuth. Enregistrez une application de bureau, puis autorisez votre compte dans Destinations.", "OneDrive · Enregistrer l’application", "1. Ouvrez Microsoft Entra et créez un enregistrement d’application pour YBackup.", "2. Choisissez les types de comptes autorisés. Incluez les comptes Microsoft personnels si vous utilisez OneDrive personnel.", "3. Dans Authentification, ajoutez la plateforme Applications mobiles et de bureau avec http://localhost. Ne créez pas d’application Web ni de secret client.", "4. Ajoutez les autorisations déléguées Microsoft Graph Files.ReadWrite et User.Read. Copiez l’ID d’application dans Destinations et autorisez le compte.", "Erreurs fréquentes", "401 : déconnectez le compte dans Destinations puis autorisez-le de nouveau. 403 : vérifiez le Client ID, les autorisations et le consentement.", "AADSTS50011 : vérifiez l’adresse de retour http://localhost. Votre organisation peut exiger le consentement d’un administrateur.", "Après la connexion", "Choisissez OneDrive comme destination dans Sauvegardes ou Tâches. Définissez le dossier distant dans Destinations ; la première connexion nécessite Internet.", "Commencez par un petit fichier et restaurez-le dans un dossier temporaire pour le vérifier.", "Guide OAuth", "Erreurs Graph", "Fermer"],
            ["Collega OneDrive", "YBackup si collega a OneDrive tramite Microsoft Entra e OAuth. Registra un’app desktop e autorizza l’account da Destinazioni.", "OneDrive · Registrazione app", "1. Apri Microsoft Entra e crea una registrazione dell’app per YBackup.", "2. Scegli i tipi di account consentiti. Includi gli account Microsoft personali se usi OneDrive personale.", "3. In Autenticazione aggiungi la piattaforma App mobili e desktop con http://localhost. Non creare un’app Web o un segreto client.", "4. Aggiungi i permessi delegati Microsoft Graph Files.ReadWrite e User.Read. Copia l’ID applicazione in Destinazioni e autorizza l’account.", "Errori comuni", "401: disconnetti l’account in Destinazioni e autorizzalo di nuovo. 403: controlla Client ID, permessi e consenso.", "AADSTS50011: verifica l’indirizzo di ritorno http://localhost. L’organizzazione potrebbe richiedere il consenso dell’amministratore.", "Dopo la connessione", "Scegli OneDrive come destinazione in Backup o Attività. Imposta la cartella remota in Destinazioni; la prima connessione richiede Internet.", "Inizia con un file piccolo e ripristinalo in una cartella temporanea per verificarlo.", "Guida OAuth", "Errori Graph", "Chiudi"],
            ["Ligar o OneDrive", "O YBackup liga-se ao OneDrive através do Microsoft Entra e OAuth. Registe uma aplicação para computador e autorize a conta em Destinos.", "OneDrive · Registar a aplicação", "1. Abra o Microsoft Entra e crie um registo de aplicação para o YBackup.", "2. Escolha os tipos de conta autorizados. Inclua contas Microsoft pessoais se usar o OneDrive pessoal.", "3. Em Autenticação, adicione a plataforma Aplicações móveis e de ambiente de trabalho com http://localhost. Não crie uma aplicação Web nem um segredo.", "4. Adicione as permissões delegadas Microsoft Graph Files.ReadWrite e User.Read. Copie o ID da aplicação para Destinos e autorize a conta.", "Erros frequentes", "401: desligue a conta em Destinos e autorize novamente. 403: reveja o Client ID, as permissões e o consentimento.", "AADSTS50011: confirme o endereço de retorno http://localhost. A organização pode exigir consentimento de administrador.", "Depois de ligar", "Escolha OneDrive como destino em Cópias ou Tarefas. Configure a pasta remota em Destinos; a primeira ligação precisa de Internet.", "Comece com um ficheiro pequeno e restaure-o numa pasta temporária para o verificar.", "Guia OAuth", "Erros do Graph", "Fechar"]
        ];
        var text = (google ? googleText : oneDriveText)[index];
        var steps = new[] { text[3], text[4], text[5], text[6] };
        AddLocalizedSetupLinks(steps, google);
        return new LocalizedOAuthHelp(text[0], text[1], text[2], steps, text[7], [text[8], text[9]], text[10], [text[11], text[12]], text[13], text[14], text[15]);
    }

    private static void AddLocalizedSetupLinks(string[] steps, bool google)
    {
        if (google)
        {
            steps[0] += " https://console.cloud.google.com/";
            steps[1] += " https://console.cloud.google.com/apis/library/drive.googleapis.com";
            steps[2] += " https://console.cloud.google.com/auth/branding";
            steps[3] += " https://console.cloud.google.com/auth/clients";
        }
        else
        {
            steps[0] += " https://entra.microsoft.com/";
            steps[2] += " https://entra.microsoft.com/";
            steps[3] += " https://learn.microsoft.com/en-us/graph/permissions-reference";
        }
    }

    private static Button HelpLink(string text, string uri, int column)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, Foreground = PageFactory.Brush("AccentBrush"), TextDecorations = Windows.UI.Text.TextDecorations.Underline, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
            Style = (Style)Application.Current.Resources["HelpLinkButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
            MinHeight = 44,
            Padding = new Thickness(6, 8, 6, 8)
        };
        ToolTipService.SetToolTip(button, uri);
        button.Click += async (_, _) => await ExternalLinkService.OpenAsync(new Uri(uri));
        Grid.SetColumn(button, column);
        return button;
    }

    private static void AddHelpSection(Panel panel, string title, string[] steps)
    {
        var section = new StackPanel { Spacing = 6 };
        section.Children.Add(PageFactory.Text(title, 15, true));
        foreach (var step in steps) section.Children.Add(PageFactory.HelpParagraph(step, 11));
        panel.Children.Add(new Border
        {
            Background = PageFactory.Brush("SurfaceAltBrush"),
            BorderBrush = PageFactory.Brush("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            Child = section
        });
    }

    private UIElement CloudCard(CloudProvider provider)
    {
        var google = provider == CloudProvider.GoogleDrive;
        const string googleSecretKey = "Cloud.GoogleDrive.ClientSecret";
        var clientIdKey = CloudStorageService.ClientIdKey(provider);
        var status = PageFactory.Text(CloudStorageService.Status(provider), 11, false, "TextSecondaryBrush");
        status.Foreground = PageFactory.Brush(CloudStorageService.IsConnected(provider) ? "GreenBrush" : "OrangeBrush");
        var clientId = PageFactory.Input("Pega aquí el Client ID OAuth", CloudStorageService.IsConnected(provider)
            ? Preferences.Get(clientIdKey, "") : "");
        var subfolder = PageFactory.Input("Ej. Backups/YBackup/Pruebas (vacío = carpeta YBackup)", CloudStorageService.GetSubfolder(provider));
        var pathStatus = PageFactory.Text("Esta carpeta se aplica a todas las copias que usen este proveedor.", 10, false, "TextSecondaryBrush");
        var clientSecret = new PasswordBox { PlaceholderText = "Secreto del cliente de escritorio" };
        var panel = new StackPanel { Spacing = 11 };
        var header = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        var headerText = new StackPanel { Spacing = 5, Children =
        {
            PageFactory.Text(google ? "Google Drive" : "OneDrive", 17, true),
            PageFactory.Text(google
                ? "Autorización OAuth directa. Las copias se guardan en la ruta configurada desde la raíz de Mi unidad."
                : "Autorización OAuth directa. Las copias se guardan en la ruta configurada desde la raíz de tu unidad.", 12, false, "TextSecondaryBrush")
        } };
        header.Children.Add(headerText);
        var help = new Button
        {
            Content = new FontIcon { Glyph = "\uE897", FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe MDL2 Assets"), FontSize = 18 },
            Style = (Style)Application.Current.Resources["SecondaryButtonStyle"],
            Width = 40,
            Height = 40,
            MinWidth = 40,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var helpLabel = google ? "Ayuda para configurar Google Drive" : "Ayuda para configurar OneDrive";
        AutomationProperties.SetName(help, helpLabel);
        ToolTipService.SetToolTip(help, helpLabel);
        help.Click += async (_, _) => await ShowOAuthHelpAsync(provider);
        Grid.SetColumn(help, 1);
        header.Children.Add(help);
        panel.Children.Add(header);
        panel.Children.Add(PageFactory.Field(google ? "RUTA DE DESTINO EN GOOGLE DRIVE" : "RUTA DE DESTINO EN ONEDRIVE", subfolder));
        panel.Children.Add(PageFactory.Text("Escribe la ruta relativa desde la raíz de tu unidad, por ejemplo Backups/YBackup/Pruebas. Se crearán las carpetas que falten. Si la dejas vacía, se usará YBackup.", 11, false, "TextSecondaryBrush"));
        panel.Children.Add(PageFactory.Secondary("Guardar carpeta de destino", (_, _) =>
        {
            try
            {
                var normalized = CloudStorageService.NormalizeSubfolder(subfolder.Text);
                CloudStorageService.SaveSubfolder(provider, normalized);
                subfolder.Text = normalized;
                pathStatus.Text = $"Destino guardado en la raíz de {CloudStorageService.ProviderName(provider)}: {CloudStorageService.GetDestinationPath(provider)}. Se aplica a todas las copias de este proveedor.";
                pathStatus.Foreground = PageFactory.Brush("GreenBrush");
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                pathStatus.Text = ex.Message;
                pathStatus.Foreground = PageFactory.Brush("OrangeBrush");
            }
        }));
        panel.Children.Add(pathStatus);
        panel.Children.Add(PageFactory.Field("CLIENT ID DE LA APLICACIÓN", clientId));
        if (google) panel.Children.Add(PageFactory.Field("SECRETO DEL CLIENTE DE ESCRITORIO", clientSecret));
        var credentialHint = PageFactory.Text(google
            ? "Pega aquí las credenciales de OAuth de Google Cloud. Al autorizar, el secreto se cifra y queda guardado para esta cuenta de Windows."
            : "Pega aquí el Client ID de Microsoft Entra. Se guarda para esta cuenta de Windows al autorizar.", 11, false, "TextSecondaryBrush");
        panel.Children.Add(credentialHint);
        panel.Children.Add(PageFactory.Text("Desconectar este equipo borra la autorización local y las credenciales de esta tarjeta. Para revocar el consentimiento, elimina YBackup en la configuración de seguridad del proveedor.", 10, false, "TextSecondaryBrush"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var disconnect = PageFactory.Secondary("Desconectar este equipo", (sender, _) =>
        {
            try
            {
                CloudStorageService.Disconnect(provider);
                clientId.Text = "";
                clientSecret.Password = "";
                status.Text = CloudStorageService.Status(provider);
                status.Foreground = PageFactory.Brush("OrangeBrush");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = ex.Message;
                status.Foreground = PageFactory.Brush("RedBrush");
            }
            finally { ((Button)sender).IsEnabled = CloudStorageService.IsConnected(provider); }
        });
        disconnect.IsEnabled = CloudStorageService.IsConnected(provider);
        var authorize = PageFactory.Primary("Autorizar cuenta", async (sender, _) =>
        {
            var button = (Button)sender;
            button.IsEnabled = disconnect.IsEnabled = clientId.IsEnabled = clientSecret.IsEnabled = false;
            try
            {
                var id = clientId.Text.Trim();
                if (id.Length == 0) throw new InvalidOperationException("Pega el Client ID en el campo de esta tarjeta.");
                var googleSecret = google ? clientSecret.Password.Trim() : "";
                if (google && googleSecret.Length == 0 && CanReuseGoogleSecret())
                    googleSecret = TaskSecretProtector.UnprotectValue(Preferences.Get(googleSecretKey, ""));
                await CloudStorageService.ConnectAsync(provider, id, googleSecret);
                Preferences.Set(clientIdKey, id);
                if (google) Preferences.Set(googleSecretKey, TaskSecretProtector.ProtectValue(googleSecret));
                clientSecret.Password = "";
                status.Text = CloudStorageService.Status(provider);
                status.Foreground = PageFactory.Brush("GreenBrush");
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or HttpRequestException or IOException or UnauthorizedAccessException or TimeoutException or TaskCanceledException or System.ComponentModel.Win32Exception or System.Net.Sockets.SocketException or System.Security.Cryptography.CryptographicException)
            {
                status.Text = ex.Message;
                status.Foreground = PageFactory.Brush("RedBrush");
            }
            finally
            {
                clientId.IsEnabled = clientSecret.IsEnabled = true;
                disconnect.IsEnabled = CloudStorageService.IsConnected(provider);
                UpdateAuthorizationState(button);
            }
        });
        bool CanReuseGoogleSecret() => google && CloudStorageService.IsConnected(provider) &&
            clientId.Text.Trim() == Preferences.Get(clientIdKey, "") && !string.IsNullOrWhiteSpace(Preferences.Get(googleSecretKey, ""));
        void UpdateAuthorizationState(Button button)
        {
            var hasClientId = !string.IsNullOrWhiteSpace(clientId.Text);
            var hasSavedSecret = CanReuseGoogleSecret();
            var needsSecret = google && !hasSavedSecret && string.IsNullOrWhiteSpace(clientSecret.Password);
            button.IsEnabled = clientId.IsEnabled && hasClientId && !needsSecret;
            if (!google) return;

            clientSecret.PlaceholderText = LocalizationService.Translate(hasSavedSecret
                ? "Secreto de escritorio guardado; deja vacío para conservarlo."
                : "Secreto del cliente de escritorio");
            credentialHint.Text = LocalizationService.Translate(hasClientId && needsSecret
                ? "Falta el secreto del cliente de escritorio de Google Cloud. Al desconectar, YBackup borra el secreto guardado junto con el Client ID."
                : "Pega aquí las credenciales de OAuth de Google Cloud. Al autorizar, el secreto se cifra y queda guardado para esta cuenta de Windows.");
            credentialHint.Foreground = PageFactory.Brush(hasClientId && needsSecret ? "OrangeBrush" : "TextSecondaryBrush");
        }
        clientId.TextChanged += (_, _) => UpdateAuthorizationState(authorize);
        clientSecret.PasswordChanged += (_, _) => UpdateAuthorizationState(authorize);
        UpdateAuthorizationState(authorize);
        actions.Children.Add(authorize);
        actions.Children.Add(disconnect);
        panel.Children.Add(actions);
        panel.Children.Add(status);
        return PageFactory.Card(panel);
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var path = await PageFactory.PickFolderAsync(App.CurrentWindow!, _local.Text);
        if (path is not null)
        {
            _local.Text = path;
            await RefreshVolumeLabelAsync();
        }
    }

    private async Task RefreshVolumeLabelAsync()
    {
        if (_localIdentityMode.SelectedIndex != 1) return;

        var path = _local.Text;
        var previousLabel = _localVolumeLabel.Text;
        var label = await Task.Run(() => LocalDestinationBinding.GetVolumeLabel(path));
        if (_localIdentityMode.SelectedIndex == 1 && _local.Text == path && _localVolumeLabel.Text == previousLabel)
            _localVolumeLabel.Text = label ?? "";
    }

    private void SaveLocal_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_local.Text)) { _localStatus.Text = "Indica una carpeta para las copias."; return; }
            var destination = _local.Text.Trim();
            string fullPath;
            var usedVolumeLabelFallback = false;
            try
            {
                fullPath = LocalDestinationBinding.Bind(
                    destination,
                    _localIdentityMode.SelectedIndex == 1 ? _localVolumeLabel.Text.Trim() : null);
            }
            catch (UnauthorizedAccessException) when (_localIdentityMode.SelectedIndex == 0)
            {
                // Some drives allow writes in the backup folder but protect their root.
                // Use the volume label when available so saving the destination does not
                // require granting YBackup write access to the drive root.
                var volumeLabel = LocalDestinationBinding.GetVolumeLabel(destination);
                if (string.IsNullOrWhiteSpace(volumeLabel)) throw;
                Preferences.Set(LocalDestinationBinding.IdentityModePreference, "Label");
                try { fullPath = LocalDestinationBinding.Bind(destination, volumeLabel); }
                catch
                {
                    Preferences.Set(LocalDestinationBinding.IdentityModePreference, "Marker");
                    throw;
                }
                _localIdentityMode.SelectedIndex = 1;
                _localVolumeLabel.Text = volumeLabel;
                usedVolumeLabelFallback = true;
            }
            Preferences.Set("Destination.Local", fullPath);
            _local.Text = fullPath;
            _localStatus.Text = usedVolumeLabelFallback
                ? string.Format(LocalizationService.Translate("Destino guardado. Windows no permitió escribir en la raíz de la unidad; se identificará por su nombre de volumen «{0}»."), _localVolumeLabel.Text)
                : _localIdentityMode.SelectedIndex == 0
                ? string.Format(LocalizationService.Translate("Destino guardado. Identificador oculto verificado en la raíz de la unidad ({0})."), LocalDestinationBinding.MarkerFileName)
                : LocalizationService.Translate("Destino guardado. Se usará el nombre de volumen para reconocer la unidad.");
            _localStatus.Foreground = PageFactory.Brush("GreenBrush");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            _localStatus.Text = ex is FileNotFoundException { FileName: { } missingFile }
                ? string.Format(LocalizationService.Translate("No se encontró el archivo «{0}»."), missingFile)
                : LocalizationService.Translate(ex.Message);
            _localStatus.Foreground = PageFactory.Brush("OrangeBrush");
        }
    }

    private void UpdateIdentityHint() => _identityHint.Text = _localIdentityMode.SelectedIndex == 1
        ? LocalizationService.Translate("Escribe el nombre asignado a esta unidad en Windows. Debe coincidir con el nombre detectado y ser único; si cambia la letra, YBackup la buscará por ese nombre.")
        : string.Format(LocalizationService.Translate("Archivo en la raíz: YBackup crea el archivo oculto {0}. La cuenta debe tener permiso para escribir en la raíz de la unidad."), LocalDestinationBinding.MarkerFileName);
}
