using System.Runtime.CompilerServices;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace YBackup.Services;

/// <summary>Lightweight runtime localization for the app's shared UI labels.</summary>
public static class LocalizationService
{
    private sealed class OriginalValues
    {
        public string? Text;
        public string? Placeholder;
        public string[]? ComboItems;
        public bool TextCallbackRegistered;
        public bool IsUpdatingText;
        public bool ContentCallbackRegistered;
        public bool IsUpdatingContent;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, OriginalValues> Originals = new();
    private static readonly IReadOnlyDictionary<string, string[]> Translations = BuildTranslations();
    private static readonly IReadOnlyDictionary<string, string> CatalanTranslations = BuildCatalanTranslations();

    public static string Language { get; private set; } = "es";

    public static void SetLanguage(string? language)
    {
        Language = language is "ca" or "en" or "fr" or "it" or "pt" ? language : "es";
        var culture = CultureInfo.GetCultureInfo(Language switch { "ca" => "ca-ES", "en" => "en-US", "fr" => "fr-FR", "it" => "it-IT", "pt" => "pt-PT", _ => "es-ES" });
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    public static string Translate(string value)
    {
        if (Language == "es") return value;
        // The task history button includes a runtime count, so translate its
        // stable label while leaving the count intact.
        var historyCount = System.Text.RegularExpressions.Regex.Match(value, @"^Historial \((\d+)\)$");
        if (historyCount.Success) return $"{Translate("Historial")} ({historyCount.Groups[1].Value})";
        if (Language == "ca")
        {
            if (CatalanTranslations.TryGetValue(value, out var catalan)) return catalan;
            if (Translations.TryGetValue(value, out var catalanVariants)) return catalanVariants[0];
            return TranslateDynamic(value);
        }
        if (!Translations.TryGetValue(value, out var variants)) return TranslateDynamic(value);
        return variants[Language switch { "ca" => 0, "en" => 1, "fr" => 2, "it" => 3, _ => 4 }];
    }

    private static string TranslateDynamic(string value)
    {
        var languageIndex = Language switch { "ca" => 0, "en" => 1, "fr" => 2, "it" => 3, _ => 4 };
        foreach (var (source, translations) in DynamicFragments.OrderByDescending(item => item.Source.Length))
            value = value.Replace(source, translations[languageIndex], StringComparison.Ordinal);
        return value;
    }

    public static void ApplyTo(DependencyObject? root)
    {
        if (root is null) return;
        ApplyTo(root, new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance));
    }

    public static ContentDialog PrepareForLanguage(this ContentDialog dialog)
    {
        if (dialog.Title is string title) dialog.Title = Translate(GetSource(title));
        if (!string.IsNullOrWhiteSpace(dialog.PrimaryButtonText)) dialog.PrimaryButtonText = Translate(GetSource(dialog.PrimaryButtonText));
        if (!string.IsNullOrWhiteSpace(dialog.SecondaryButtonText)) dialog.SecondaryButtonText = Translate(GetSource(dialog.SecondaryButtonText));
        if (!string.IsNullOrWhiteSpace(dialog.CloseButtonText)) dialog.CloseButtonText = Translate(GetSource(dialog.CloseButtonText));
        if (dialog.Content is string text) dialog.Content = Translate(GetSource(text));
        else if (dialog.Content is DependencyObject content) ApplyTo(content);
        return dialog;
    }

    private static void ApplyTo(DependencyObject root, HashSet<DependencyObject> visited)
    {
        if (!visited.Add(root)) return;
        if (root is FrameworkElement element)
        {
            var original = Originals.GetValue(element, _ => new OriginalValues());
            if (element is TextBlock textBlock && !textBlock.Inlines.OfType<Hyperlink>().Any())
            {
                UpdateOriginal(ref original.Text, textBlock.Text);
                ObserveTextBlock(textBlock, original);
                textBlock.Text = Translate(original.Text ?? "");
            }
            else if (element is TextBox textBox)
            {
                UpdateOriginal(ref original.Placeholder, textBox.PlaceholderText);
                textBox.PlaceholderText = Translate(original.Placeholder ?? "");
            }
            else if (element is PasswordBox passwordBox)
            {
                UpdateOriginal(ref original.Placeholder, passwordBox.PlaceholderText);
                passwordBox.PlaceholderText = Translate(original.Placeholder ?? "");
            }
            else if (element is ContentControl content && content.Content is string contentText)
            {
                UpdateOriginal(ref original.Text, contentText);
                ObserveContentControl(content, original);
                content.Content = Translate(original.Text ?? "");
            }
            else if (element is ComboBox combo)
            {
                original.ComboItems ??= combo.Items.Cast<object>().Select(item => GetSource(item as string ?? "")).ToArray();
                var selectedIndex = combo.SelectedIndex;
                for (var index = 0; index < combo.Items.Count; index++)
                {
                    if (combo.Items[index] is string && index < original.ComboItems.Length)
                        combo.Items[index] = Translate(original.ComboItems[index]);
                }
                if (selectedIndex >= 0 && selectedIndex < combo.Items.Count && combo.SelectedIndex != selectedIndex)
                    combo.SelectedIndex = selectedIndex;
            }

            var automationName = AutomationProperties.GetName(element);
            if (!string.IsNullOrEmpty(automationName))
                AutomationProperties.SetName(element, Translate(GetSource(automationName)));
            if (ToolTipService.GetToolTip(element) is string tooltip && !string.IsNullOrEmpty(tooltip))
                ToolTipService.SetToolTip(element, Translate(GetSource(tooltip)));
        }

        // Walk the XAML object tree as well as the realized visual tree. Pages
        // are assembled in code and their children (notably closed ComboBox
        // items) are not necessarily in the visual tree on the first frame.
        if (root is Panel panel)
            foreach (var child in panel.Children) ApplyTo(child, visited);
        if (root is ContentControl contentControl && contentControl.Content is DependencyObject contentNode)
            ApplyTo(contentNode, visited);
        if (root is Border border && border.Child is { } borderChild)
            ApplyTo(borderChild, visited);
        if (root is ItemsControl itemsControl)
            foreach (var item in itemsControl.Items.OfType<DependencyObject>()) ApplyTo(item, visited);

        try
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
                ApplyTo(VisualTreeHelper.GetChild(root, index), visited);
        }
        catch (InvalidOperationException) { }
    }

    public static void Track(TextBlock textBlock)
    {
        var original = Originals.GetValue(textBlock, _ => new OriginalValues());
        UpdateOriginal(ref original.Text, textBlock.Text);
        ObserveTextBlock(textBlock, original);
        textBlock.Text = Translate(original.Text ?? "");
    }

    private static void ObserveTextBlock(TextBlock textBlock, OriginalValues original)
    {
        if (original.TextCallbackRegistered) return;
        textBlock.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            if (original.IsUpdatingText) return;
            UpdateOriginal(ref original.Text, textBlock.Text);
            var translated = Translate(original.Text ?? "");
            if (translated == textBlock.Text) return;
            original.IsUpdatingText = true;
            try { textBlock.Text = translated; }
            finally { original.IsUpdatingText = false; }
        });
        original.TextCallbackRegistered = true;
    }

    private static void ObserveContentControl(ContentControl content, OriginalValues original)
    {
        if (original.ContentCallbackRegistered) return;
        content.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) =>
        {
            if (original.IsUpdatingContent || content.Content is not string value) return;
            UpdateOriginal(ref original.Text, value);
            var translated = Translate(original.Text ?? "");
            if (translated == value) return;
            original.IsUpdatingContent = true;
            try { content.Content = translated; }
            finally { original.IsUpdatingContent = false; }
        });
        original.ContentCallbackRegistered = true;
    }

    private static string GetSource(string value)
    {
        var historyCount = System.Text.RegularExpressions.Regex.Match(value, @"^(Historial|History|Historique|Cronologia|Histórico) \((\d+)\)$");
        if (historyCount.Success) return $"Historial ({historyCount.Groups[2].Value})";
        foreach (var (source, translation) in CatalanTranslations)
            if (string.Equals(translation, value, StringComparison.Ordinal)) return source;
        foreach (var (source, translations) in Translations)
            if (translations.Contains(value, StringComparer.Ordinal)) return source;
        // A complete source label takes precedence over translated fragments inside it.
        if (Translations.ContainsKey(value) || CatalanTranslations.ContainsKey(value)) return value;
        foreach (var (source, translations) in DynamicFragments.OrderByDescending(item => item.Source.Length))
            foreach (var translated in translations)
                if (!string.IsNullOrEmpty(translated) && translated != source)
                    value = RestoreFragment(value, source, translated);
        foreach (var (source, catalan) in DynamicCatalanFragments.OrderByDescending(item => item.Source.Length))
            value = RestoreFragment(value, source, catalan);
        return value;
    }

    private static string RestoreFragment(string value, string source, string translation)
    {
        if (source == translation) return value;
        if (!source.Contains(translation, StringComparison.Ordinal))
            return value.Replace(translation, source, StringComparison.Ordinal);

        // Match the complete source first so "Informació" doesn't rewrite "Información".
        var alternatives = System.Text.RegularExpressions.Regex.Escape(source) + "|" +
            System.Text.RegularExpressions.Regex.Escape(translation);
        return System.Text.RegularExpressions.Regex.Replace(value, alternatives, _ => source);
    }

    private static void UpdateOriginal(ref string? original, string current)
    {
        if (original is null) { original = GetSource(current); return; }
        if (current == original || current == Translate(original)) return;
        var source = GetSource(current);
        if (source != current) { original = source; return; }
        if ((Translations.TryGetValue(original, out var variants) && variants.Contains(current, StringComparer.Ordinal)) ||
            (CatalanTranslations.TryGetValue(original, out var catalan) && current == catalan) ||
            (TranslateCatalanDynamic(original) == current)) return;
        original = GetSource(current);
    }

    private static string TranslateCatalanDynamic(string value)
    {
        var result = value;
        foreach (var (source, catalan) in DynamicCatalanFragments.OrderByDescending(item => item.Source.Length))
            result = result.Replace(source, catalan, StringComparison.Ordinal);
        return result;
    }

    private static readonly (string Source, string Catalan)[] DynamicCatalanFragments =
    [
        ("Mostrando todos los eventos (", "Es mostren tots els esdeveniments ("),
        ("Mostrando ", "Es mostren "),
        (" eventos", " esdeveniments"),
        (" este mes", " aquest mes"),
        ("evento(s)", "esdeveniment(s)"),
        ("Inicio: ", "Inici: "), ("Fin: ", "Final: "), ("Duración: ", "Durada: "), ("Tiempo transcurrido: ", "Temps transcorregut: "),
        ("Archivos procesados: ", "Fitxers processats: "),
        ("Última ejecución:", "Darrera execució:"),
        ("Origen: ", "Origen: "), (" archivos y carpetas", " fitxers i carpetes"),
        (" · Destino: ", " · Destinació: "),
        ("No se pudo abrir la sección", "No s'ha pogut obrir la secció"),
        ("Interfaz", "Interfície"),
        ("Se inició la copia «", "S'ha iniciat la còpia «"), ("Copia «", "Còpia «"), ("La copia «", "La còpia «"), ("Tarea «", "Tasca «"),
        ("Copia ·", "Còpia ·"), ("Tarea ·", "Tasca ·"), ("Restauración ·", "Restauració ·"), ("Información", "Informació"),
        (" sigue en curso", " continua en curs"),
        ("Cada semana", "Cada setmana"), ("Cada mes", "Cada mes"), ("Todos los días", "Cada dia"),
        ("Ruta configurada · no disponible", "Camí configurat · no disponible"),
        ("Destino cloud:", "Destinació al núvol:"), ("(configúralo en Destinos).", "(configura-ho a Destinacions)."),
        ("Cuenta autorizada para esta cuenta de Windows.", "Compte autoritzat per a aquest compte del Windows."),
        ("Tareas de copia", "Tasques de còpia"), ("Copias de seguridad", "Còpies de seguretat"),
        ("Organiza qué quieres proteger y dónde guardar tus copias.", "Organitza què vols protegir i on desar les còpies."),
        ("Correcta", "Correcta"), ("Cancelada", "Cancel·lada"), ("cancelada", "cancel·lada"),
        ("Error", "Error"),
        ("Programada ·", "Programada ·"),
        ("El sistema no puede encontrar el archivo especificado.", "El sistema no troba el fitxer especificat."),
        ("La operación se canceló por solicitud del usuario.", "L'operació s'ha cancel·lat a petició de l'usuari."),
        ("copias · ", "còpies · "), (" destinos disponibles", " destinacions disponibles"),
        ("Último error · ", "Darrer error · "), ("Última copia correcta · ", "Darrera còpia correcta · "),
        ("Última copia · ", "Darrera còpia · "), ("Última ejecución: ", "Darrera execució: "),
        ("Hay una incidencia", "Hi ha una incidència"), ("Consulta el registro de actividad", "Consulta el registre d'activitat"),
        ("Protección activa", "Protecció activa"), ("Aún no hay copias", "Encara no hi ha còpies"),
        ("Crea una copia para empezar", "Crea una còpia per començar"),
        ("Buenos días,", "Bon dia,"), ("Buenas tardes,", "Bona tarda,"), ("Buenas noches,", "Bona nit,"),
        ("Todavía no hay actividad. Cuando ejecutes una copia, aquí aparecerá su resultado.", "Encara no hi ha activitat. Quan executis una còpia, aquí n'apareixerà el resultat."),
        ("No hay eventos en el intervalo seleccionado.", "No hi ha esdeveniments en l'interval seleccionat."),
        ("Todavía no hay eventos registrados. Tus futuras copias aparecerán aquí.", "Encara no hi ha esdeveniments registrats. Les còpies futures apareixeran aquí."),
        ("A task was canceled.", "La tasca s'ha cancel·lat.")
        , ("No hay tareas activas", "No hi ha tasques actives")
        , ("Programar", "Programa")
        , ("Manual · sin ejecución automática", "Manual · sense execució automàtica")
        , ("Origen no disponible", "Origen no disponible")
        , ("Ejecutando ahora…", "S'està executant…")
        , ("Seleccionar tarea ", "Selecciona la tasca ")
        , ("La copia conservará la programación de «", "La còpia conservarà la programació de «")
        , ("».", "».")
    ];

    // Translates the stable UI wording around runtime data such as names,
    // counts, timestamps and file paths. User-provided values remain intact.
    private static readonly (string Source, string[] Translations)[] DynamicFragments =
    [
        ("Google no concedió el permiso de envío de Gmail. Pulsa Conectar con Google y acepta el permiso para enviar correo.", ["Google no ha concedit el permís d’enviament de Gmail. Prem Connecta amb Google i accepta el permís per enviar correu.", "Google did not grant permission to send Gmail messages. Select Connect with Google and allow sending email.", "Google n’a pas accordé l’autorisation d’envoi Gmail. Cliquez sur Connecter avec Google et autorisez l’envoi d’e-mails.", "Google non ha concesso l’autorizzazione per inviare email da Gmail. Seleziona Connetti con Google e consenti l’invio.", "A Google não concedeu a permissão de envio do Gmail. Selecione Ligar com Google e autorize o envio de correio."]),
        ("Activa la API de Gmail en el mismo proyecto de Google Cloud donde creaste el Client ID y vuelve a enviar la prueba.", ["Activa l’API de Gmail al mateix projecte de Google Cloud on has creat el Client ID i torna a enviar la prova.", "Enable the Gmail API in the Google Cloud project where you created the client ID, then send another test.", "Activez l’API Gmail dans le projet Google Cloud où vous avez créé le Client ID, puis renvoyez le message de test.", "Abilita l’API Gmail nel progetto Google Cloud in cui hai creato il Client ID, poi ripeti la prova.", "Ative a API do Gmail no projeto Google Cloud onde criou o Client ID e volte a enviar o teste."]),
        ("La organización de Google Workspace bloqueó el envío desde YBackup. Pide al administrador que autorice la aplicación.", ["L’organització de Google Workspace ha bloquejat l’enviament des de YBackup. Demana a l’administrador que autoritzi l’aplicació.", "Your Google Workspace organization blocked sending from YBackup. Ask your administrator to authorize the app.", "Votre organisation Google Workspace a bloqué l’envoi depuis YBackup. Demandez à votre administrateur d’autoriser l’application.", "La tua organizzazione Google Workspace ha bloccato l’invio da YBackup. Chiedi all’amministratore di autorizzare l’app.", "A organização do Google Workspace bloqueou o envio pelo YBackup. Peça ao administrador para autorizar a aplicação."]),
        ("Google ha aplicado un límite de envío. Revisa las cuotas de Gmail antes de volver a intentarlo.", ["Google ha aplicat un límit d’enviament. Revisa les quotes de Gmail abans de tornar-ho a provar.", "Google applied a sending limit. Check your Gmail quotas before trying again.", "Google a appliqué une limite d’envoi. Vérifiez les quotas Gmail avant de réessayer.", "Google ha applicato un limite di invio. Controlla le quote di Gmail prima di riprovare.", "A Google aplicou um limite de envio. Verifique as quotas do Gmail antes de tentar novamente."]),
        ("El proveedor de correo rechazó la solicitud OAuth. Comprueba los permisos de envío.", ["El proveïdor de correu ha rebutjat la sol·licitud OAuth. Comprova els permisos d’enviament.", "The email provider rejected the OAuth request. Check the sending permissions.", "Le fournisseur de messagerie a rejeté la requête OAuth. Vérifiez les autorisations d’envoi.", "Il fornitore di posta ha rifiutato la richiesta OAuth. Controlla le autorizzazioni di invio.", "O fornecedor de correio rejeitou o pedido OAuth. Verifique as permissões de envio."]),
        ("Mostrando todos los eventos (", ["Es mostren tots els esdeveniments (", "Showing all events (", "Affichage de tous les événements (", "Visualizzazione di tutti gli eventi (", "A mostrar todos os eventos ("]),
        ("Mostrando ", ["Es mostren ", "Showing ", "Affichage de ", "Visualizzazione di ", "A mostrar "]),
        (" eventos", [" esdeveniments", " events", " événements", " eventi", " eventos"]),
        ("Inicio: ", ["Inici: ", "Start: ", "Début : ", "Inizio: ", "Início: "]),
        ("Fin: ", ["Final: ", "End: ", "Fin : ", "Fine: ", "Fim: "]),
        ("Duración: ", ["Durada: ", "Duration: ", "Durée : ", "Durata: ", "Duração: "]),
        ("Tiempo transcurrido: ", ["Temps transcorregut: ", "Elapsed time: ", "Temps écoulé : ", "Tempo trascorso: ", "Tempo decorrido: "]),
        ("Archivos procesados: ", ["Fitxers processats: ", "Files processed: ", "Fichiers traités : ", "File elaborati: ", "Ficheiros processados: "]),
        ("Could not find file '", ["No s'ha trobat el fitxer «", "Could not find file '", "Fichier introuvable «", "Impossibile trovare il file «", "Não foi possível encontrar o ficheiro «"]),
        ("'.", ["».", "'.", "».", "».", "»."]),
        ("YBackup no puede crear el identificador ", ["El YBackup no pot crear l'identificador ", "YBackup cannot create the identifier ", "YBackup ne peut pas créer l’identifiant ", "YBackup non può creare l’identificatore ", "O YBackup não consegue criar o identificador "]),
        (" en la raíz «", [" a l'arrel «", " at the root “", " à la racine «", " nella radice «", " na raiz «"]),
        ("». Elige una unidad donde tu cuenta pueda escribir en la raíz.", ["». Tria una unitat on el teu compte pugui escriure a l'arrel.", "”. Choose a drive where your account can write to its root.", " ». Choisissez un lecteur dont votre compte peut écrire à la racine.", "». Scegli un'unità nella cui radice il tuo account possa scrivere.", "». Escolha uma unidade cuja raiz permita escrita à sua conta."]),
        ("Archivo o destino: ", ["Fitxer o destinació: ", "File or destination: ", "Fichier ou destination : ", "File o destinazione: ", "Ficheiro ou destino: "]),
        ("Origen: ", ["Origen: ", "Source: ", "Source : ", "Origine: ", "Origem: "]),
        ("Archivo actual: ", ["Fitxer actual: ", "Current file: ", "Fichier actuel : ", "File corrente: ", "Ficheiro atual: "]),
        ("Base de datos actual: ", ["Base de dades actual: ", "Current database: ", "Base de données actuelle : ", "Database corrente: ", "Base de dados atual: "]),
        (" archivos y carpetas", [" fitxers i carpetes", " files and folders", " fichiers et dossiers", " file e cartelle", " ficheiros e pastas"]),
        (" · Destino: ", [" · Destinació: ", " · Destination: ", " · Destination : ", " · Destinazione: ", " · Destino: "]),
        ("Última ejecución:", ["Darrera execució:", "Last run:", "Dernière exécution :", "Ultima esecuzione:", "Última execução:"]),
        ("Historial de «", ["Historial de «", "History of «", "Historique de «", "Cronologia di «", "Histórico de «"]),
        ("Última copia correcta", ["Darrera còpia correcta", "Last successful backup", "Dernière sauvegarde réussie", "Ultimo backup riuscito", "Última cópia concluída com êxito"]),
        ("Última copia", ["Darrera còpia", "Last backup", "Dernière sauvegarde", "Ultimo backup", "Última cópia"]),
        ("Último error", ["Darrer error", "Last error", "Dernière erreur", "Ultimo errore", "Último erro"]),
        ("Correcta ·", ["Correcta ·", "Successful ·", "Réussie ·", "Completata ·", "Concluída ·"]),
        ("Con avisos ·", ["Amb avisos ·", "With warnings ·", "Avec avertissements ·", "Con avvisi ·", "Com avisos ·"]),
        ("Copia con avisos", ["Còpia amb avisos", "Backup with warnings", "Sauvegarde avec avertissements", "Backup con avvisi", "Cópia com avisos"]),
        ("Fallida ·", ["Fallida ·", "Failed ·", "Échec ·", "Non riuscita ·", "Falhada ·"]),
        ("Cancelada ·", ["Cancel·lada ·", "Cancelled ·", "Annulée ·", "Annullata ·", "Cancelada ·"]),
        ("Programada", ["Programada", "Scheduled", "Planifiée", "Pianificata", "Agendada"]),
        ("Cada semana", ["Cada setmana", "Weekly", "Chaque semaine", "Ogni settimana", "Todas as semanas"]),
        ("Todos los días", ["Cada dia", "Every day", "Tous les jours", "Ogni giorno", "Todos os dias"]),
        ("La operación se canceló por solicitud del usuario.", ["L'operació s'ha cancel·lat a petició de l'usuari.", "The operation was cancelled at the user's request.", "L’opération a été annulée à la demande de l’utilisateur.", "L’operazione è stata annullata su richiesta dell’utente.", "A operação foi cancelada a pedido do utilizador."]),
        ("Windows no ha podido confirmar que la tarea pueda guardar en estos destinos:\n\n", ["El Windows no ha pogut confirmar que la tasca pugui desar en aquestes destinacions:\n\n", "Windows could not confirm that the task can save to these destinations:\n\n", "Windows n’a pas pu confirmer que la tâche peut enregistrer dans ces destinations :\n\n", "Windows non ha potuto confermare che l’attività possa salvare in queste destinazioni:\n\n", "O Windows não conseguiu confirmar que a tarefa pode guardar nestes destinos:\n\n"]),
        ("Qué puedes hacer:\n", ["Què pots fer:\n", "What you can do:\n", "Que pouvez-vous faire ?\n", "Cosa puoi fare:\n", "O que pode fazer:\n"]),
        ("• Comprueba que el disco esté conectado y aparezca en el Explorador de archivos.\n", ["• Comprova que el disc estigui connectat i aparegui a l’Explorador de fitxers.\n", "• Make sure the drive is connected and appears in File Explorer.\n", "• Vérifiez que le disque est connecté et apparaît dans l’Explorateur de fichiers.\n", "• Verifica che il disco sia collegato e visibile in Esplora file.\n", "• Confirme que o disco está ligado e aparece no Explorador de Ficheiros.\n"]),
        ("• Elige una carpeta donde ", ["• Tria una carpeta on ", "• Choose a folder where ", "• Choisissez un dossier dans lequel ", "• Scegli una cartella in cui ", "• Escolha uma pasta onde "]),
        (" pueda guardar archivos.\n", [" pugui desar fitxers.\n", " can save files.\n", " peut enregistrer des fichiers.\n", " possa salvare i file.\n", " possa guardar ficheiros.\n"]),
        ("• Si Windows indica que no tienes permiso, pide a la persona que administra el equipo que conceda permiso para esa carpeta.\n\n", ["• Si el Windows indica que no tens permís, demana a la persona que administra l’equip que et concedeixi permís per a aquesta carpeta.\n\n", "• If Windows says you do not have permission, ask the person who manages the computer to grant access to that folder.\n\n", "• Si Windows indique que vous n’avez pas l’autorisation, demandez à la personne qui gère l’ordinateur de vous accorder l’accès à ce dossier.\n\n", "• Se Windows indica che non hai l’autorizzazione, chiedi alla persona che amministra il computer di concederti l’accesso a quella cartella.\n\n", "• Se o Windows indicar que não tem permissão, peça à pessoa responsável pelo computador que lhe dê acesso a essa pasta.\n\n"]),
        ("Nota: abrir YBackup como administrador no eleva automáticamente la tarea programada. La tarea se ejecutará con permisos normales de ", ["Nota: obrir el YBackup com a administrador no eleva automàticament la tasca programada. La tasca s’executarà amb els permisos normals de ", "Note: opening YBackup as an administrator does not automatically elevate the scheduled task. The task will run with the normal permissions of ", "Remarque : ouvrir YBackup en tant qu’administrateur n’élève pas automatiquement la tâche planifiée. La tâche s’exécutera avec les autorisations normales de ", "Nota: aprire YBackup come amministratore non eleva automaticamente l’attività pianificata. L’attività verrà eseguita con i permessi normali di ", "Nota: abrir o YBackup como administrador não eleva automaticamente a tarefa agendada. A tarefa será executada com as permissões normais de "]),
        (". Puedes volver al formulario para revisar el destino o guardar la tarea de todos modos y comprobarla después.", [". Pots tornar al formulari per revisar la destinació o desar la tasca igualment i comprovar-la més endavant.", ". You can return to the form to review the destination, or save the task anyway and check it later.", ". Vous pouvez revenir au formulaire pour vérifier la destination, ou enregistrer quand même la tâche et la contrôler plus tard.", ". Puoi tornare al modulo per controllare la destinazione oppure salvare comunque l’attività e verificarla in seguito.", ". Pode voltar ao formulário para rever o destino ou guardar a tarefa mesmo assim e verificá-la mais tarde."]),
        ("A task was canceled.", ["La tasca s'ha cancel·lat.", "A task was cancelled.", "Une tâche a été annulée.", "Un’attività è stata annullata.", "Uma tarefa foi cancelada."]),
        ("Se inició la copia «", ["S'ha iniciat la còpia «", "Backup started: “", "Sauvegarde démarrée : «", "Backup avviato: «", "Cópia iniciada: «"]),
        ("La copia «", ["La còpia «", "Backup “", "La sauvegarde «", "Il backup «", "A cópia «"]),
        (" sigue en curso", [" continua en curs", " is still running", " est toujours en cours", " è ancora in corso", " continua em execução"]),
        ("Ejecución en curso…", ["Execució en curs…", "Run in progress…", "Exécution en cours…", "Esecuzione in corso…", "Execução em curso…"]),
        ("Incluir subcarpetas", ["Inclou subcarpetes", "Include subfolders", "Inclure les sous-dossiers", "Includi sottocartelle", "Incluir subpastas"]),
        ("No se pudieron cargar las bases.", ["No s’han pogut carregar les bases.", "Could not load databases.", "Impossible de charger les bases de données.", "Impossibile caricare i database.", "Não foi possível carregar as bases de dados."]),
        ("No se encontraron bases disponibles", ["No s’han trobat bases disponibles", "No databases were found", "Aucune base de données disponible", "Nessun database disponibile", "Não foram encontradas bases de dados"]),
        ("Origen no disponible", ["Origen no disponible", "Source unavailable", "Source indisponible", "Origine non disponibile", "Origem indisponível"]),
        ("Hay una incidencia", ["Hi ha una incidència", "An issue needs attention", "Un problème nécessite votre attention", "È necessario intervenire", "Existe um problema"]),
        ("Consulta el registro de actividad", ["Consulta el registre d'activitat", "Check the activity log", "Consultez le journal d’activité", "Consulta il registro attività", "Consulte o registo de atividade"]),
        ("Protección activa", ["Protecció activa", "Protection active", "Protection active", "Protezione attiva", "Proteção ativa"]),
        ("Aún no hay copias", ["Encara no hi ha còpies", "No backups yet", "Aucune sauvegarde pour le moment", "Nessun backup presente", "Ainda não existem cópias"]),
        ("Crea una copia para empezar", ["Crea una còpia per començar", "Create a backup to get started", "Créez une sauvegarde pour commencer", "Crea un backup per iniziare", "Crie uma cópia para começar"]),
        ("Todavía no hay actividad. Cuando ejecutes una copia, aquí aparecerá su resultado.", ["Encara no hi ha activitat. Quan executis una còpia, aquí n'apareixerà el resultat.", "There is no activity yet. Run a backup and its result will appear here.", "Aucune activité pour le moment. Le résultat apparaîtra ici après une sauvegarde.", "Ancora nessuna attività. Esegui un backup per visualizzarne qui il risultato.", "Ainda não há atividade. Execute uma cópia e o resultado aparecerá aqui."]),
        ("No hay eventos en el intervalo seleccionado.", ["No hi ha esdeveniments en l'interval seleccionat.", "No events in the selected range.", "Aucun événement sur la période sélectionnée.", "Nessun evento nell’intervallo selezionato.", "Não há eventos no intervalo selecionado."]),
        ("No hay tareas activas", ["No hi ha tasques actives", "No active tasks", "Aucune tâche active", "Nessuna attività attiva", "Não existem tarefas ativas"]),
        ("Manual · sin ejecución automática", ["Manual · sense execució automàtica", "Manual · no automatic run", "Manuel · aucune exécution automatique", "Manuale · nessuna esecuzione automatica", "Manual · sem execução automática"]),
        ("Ejecutando ahora…", ["S'està executant…", "Running now…", "Exécution en cours…", "Esecuzione in corso…", "A executar agora…"])
        , (" copias · ", [" còpies · ", " backups · ", " sauvegardes · ", " backup · ", " cópias · "])
        , (" destinos disponibles", [" destinacions disponibles", " destinations available", " destinations disponibles", " destinazioni disponibili", " destinos disponíveis"])
        , (" este mes", [" aquest mes", " this month", " ce mois-ci", " questo mese", " este mês"])
        , ("Último error · ", ["Darrer error · ", "Last error · ", "Dernière erreur · ", "Ultimo errore · ", "Último erro · "])
        , ("Última ejecución correcta · ", ["Darrera execució correcta · ", "Last successful run · ", "Dernière exécution réussie · ", "Ultima esecuzione riuscita · ", "Última execução bem-sucedida · "])
        , ("Última copia correcta · ", ["Darrera còpia correcta · ", "Last successful backup · ", "Dernière sauvegarde réussie · ", "Ultimo backup riuscito · ", "Última cópia concluída com êxito · "])
        , ("Última copia · ", ["Darrera còpia · ", "Last backup · ", "Dernière sauvegarde · ", "Ultimo backup · ", "Última cópia · "])
        , ("Mañana", ["Demà", "Tomorrow", "Demain", "Domani", "Amanhã"])
        , ("Hoy", ["Avui", "Today", "Aujourd’hui", "Oggi", "Hoje"])
        , ("Buenas tardes", ["Bona tarda", "Good afternoon", "Bon après-midi", "Buon pomeriggio", "Boa tarde"])
        , ("Buenos días", ["Bon dia", "Good morning", "Bonjour", "Buongiorno", "Bom dia"])
        , ("Buenas noches", ["Bona nit", "Good evening", "Bonsoir", "Buonasera", "Boa noite"])
        , (" en curso", [" en curs", " in progress", " en cours", " in corso", " em curso"])
        , ("Revisa el registro", ["Revisa el registre", "Review the log", "Consultez le journal", "Controlla il registro", "Consulte o registo"])
        , ("Todo en orden", ["Tot en ordre", "Everything is fine", "Tout est en ordre", "Tutto in ordine", "Tudo em ordem"])
        , ("Ruta configurada · no disponible", ["Camí configurat · no disponible", "Configured path · unavailable", "Chemin configuré · indisponible", "Percorso configurato · non disponibile", "Caminho configurado · indisponível"])
        , ("No hay tareas activas", ["No hi ha tasques actives", "No active tasks", "Aucune tâche active", "Nessuna attività attiva", "Não existem tarefas ativas"])
        , ("Carpeta consultada: ", ["Carpeta consultada: ", "Folder checked: ", "Dossier consulté : ", "Cartella consultata: ", "Pasta consultada: "])
        , ("Respaldo completo de ", ["Còpia completa de ", "Full backup of ", "Sauvegarde complète de ", "Backup completo di ", "Cópia completa de "])
        , ("Introduce conexión y nombre de destino.", ["Introdueix la connexió i el nom de destinació.", "Enter a connection and destination name.", "Saisissez une connexion et un nom de destination.", "Inserisci una connessione e il nome di destinazione.", "Introduza a ligação e o nome de destino."])
        , (" archivos más. Para evitar una restauración parcial, la selección individual se desactiva en copias de más de 100 archivos.", [" fitxers més. Per evitar una restauració parcial, la selecció individual es desactiva en còpies de més de 100 fitxers.", " more files. To avoid a partial restore, individual selection is disabled for backups with more than 100 files.", " fichiers supplémentaires. Pour éviter une restauration partielle, la sélection individuelle est désactivée pour les sauvegardes de plus de 100 fichiers.", " altri file. Per evitare un ripristino parziale, la selezione individuale è disabilitata per i backup con più di 100 file.", " ficheiros adicionais. Para evitar um restauro parcial, a seleção individual é desativada em cópias com mais de 100 ficheiros."])
        , ("La copia conservará la programación de «", ["La còpia conservarà la programació de «", "The backup will keep the schedule for “", "La sauvegarde conservera la planification de «", "Il backup manterrà la pianificazione di «", "A cópia manterá a agenda de «"])
        , ("». Windows necesita la contraseña de ", ["». Windows necessita la contrasenya de ", "”. Windows requires the password for ", "». Windows a besoin du mot de passe de ", "». Windows richiede la password di ", "». O Windows precisa da palavra-passe de "])
        , (" para registrar esta tarea; YBackup no la guarda.", [" per registrar aquesta tasca; YBackup no la desa.", " to register this task; YBackup does not store it.", " pour enregistrer cette tâche ; YBackup ne la stocke pas.", " per registrare questa attività; YBackup non la salva.", " para registar esta tarefa; o YBackup não a guarda."])
        , ("Ejecutando «", ["S'està executant «", "Running “", "Exécution de «", "Esecuzione di «", "A executar «"])
        , ("». La copia puede tardar según el tamaño de los datos y el destino.", ["». La còpia pot trigar segons la mida de les dades i la destinació.", "”. The backup may take time depending on data size and destination.", "». La sauvegarde peut prendre du temps selon le volume de données et la destination.", "». Il backup può richiedere tempo in base alla quantità di dati e alla destinazione.", "». A cópia pode demorar consoante o volume de dados e o destino."])
        , ("Windows ejecutará «", ["El Windows executarà «", "Windows will run “", "Windows exécutera «", "Windows eseguirà «", "O Windows executará «"])
        , ("Windows ya no tiene registrada la programación de «", ["El Windows ja no té registrada la programació de «", "Windows no longer has the schedule registered for “", "Windows n’a plus la planification enregistrée pour «", "Windows non ha più registrato la pianificazione di «", "O Windows já não tem a agenda registada para «"])
        , ("YBackup conservará su configuración y volverá a crear la tarea con el horario guardado.", ["YBackup conservarà la configuració i tornarà a crear la tasca amb l’horari desat.", "YBackup will keep its settings and recreate the task with the saved schedule.", "YBackup conservera sa configuration et recréera la tâche selon la planification enregistrée.", "YBackup manterrà la configurazione e ricreerà l’attività con la pianificazione salvata.", "O YBackup manterá a configuração e voltará a criar a tarefa com a agenda guardada."])
        , ("La contraseña se entrega al Programador de tareas y YBackup no la guarda.", ["La contrasenya es lliura al Programador de tasques i YBackup no la desa.", "The password is passed to Task Scheduler and is not stored by YBackup.", "Le mot de passe est transmis au Planificateur de tâches et n’est pas stocké par YBackup.", "La password viene fornita all’Utilità di pianificazione e non è salvata da YBackup.", "A palavra-passe é fornecida ao Programador de Tarefas e não é guardada pelo YBackup."])
        , ("Registro exportado: ", ["Registre exportat: ", "Log exported: ", "Journal exporté : ", "Registro esportato: ", "Registo exportado: "])
        , (". Configura el servidor SMTP para enviarlo como adjunto. La contraseña solo se usa para este envío.", [". Configura el servidor SMTP per enviar-lo com a adjunt. La contrasenya només es fa servir per a aquest enviament.", ". Configure SMTP to send it as an attachment. The password is only used for this message.", ". Configurez le serveur SMTP pour l’envoyer en pièce jointe. Le mot de passe ne sert qu’à cet envoi.", ". Configura il server SMTP per inviarlo come allegato. La password viene usata solo per questo invio.", ". Configure o servidor SMTP para o enviar como anexo. A palavra-passe só é usada neste envio."])
        , ("YBackup se conecta directamente a ", ["YBackup es connecta directament a ", "YBackup connects directly to ", "YBackup se connecte directement à ", "YBackup si connette direttamente a ", "O YBackup liga-se diretamente a "])
        , (" mediante OAuth. Sigue estos pasos para registrar tu aplicación y después autoriza tu cuenta desde Destinos.", [" mitjançant OAuth. Segueix aquests passos per registrar l’aplicació i després autoritza el compte des de Destinacions.", " through OAuth. Follow these steps to register your app, then authorize your account from Destinations.", " via OAuth. Suivez ces étapes pour enregistrer votre application, puis autorisez votre compte depuis Destinations.", " tramite OAuth. Segui questi passaggi per registrare l’applicazione e poi autorizza l’account da Destinazioni.", " através de OAuth. Siga estes passos para registar a aplicação e depois autorize a sua conta em Destinos."])
        , ("Destino cloud: ", ["Destinació al núvol: ", "Cloud destination: ", "Destination cloud : ", "Destinazione cloud: ", "Destino na nuvem: "])
        , (" (configúralo en Destinos). Cuenta autorizada para esta cuenta de Windows.", [" (configura-ho a Destinacions). Compte autoritzat per a aquest compte del Windows.", " (configure it in Destinations). Account authorized for this Windows account.", " (à configurer dans Destinations). Compte autorisé pour ce compte Windows.", " (configuralo in Destinazioni). Account autorizzato per questo account Windows.", " (configure em Destinos). Conta autorizada para esta conta do Windows."])
        , ("No se pudo abrir la sección «", ["No s’ha pogut obrir la secció «", "Could not open the “", "Impossible d’ouvrir «", "Impossibile aprire «", "Não foi possível abrir «"])
        , ("Tareas de copia»", ["Tasques de còpia»", "Backup tasks”", "Tâches de sauvegarde »", "Attività di backup»", "Tarefas de cópia»"])
        , ("Copias de seguridad»", ["Còpies de seguretat»", "Backups”", "Sauvegardes »", "Backup»", "Cópias de segurança»"])
        , ("Copia ·", ["Còpia ·", "Backup ·", "Sauvegarde ·", "Backup ·", "Cópia ·"])
        , ("Restauración ·", ["Restauració ·", "Restore ·", "Restauration ·", "Ripristino ·", "Restauro ·"])
        , ("Tarea ·", ["Tasca ·", "Task ·", "Tâche ·", "Attività ·", "Tarefa ·"])
        , ("Interfaz ·", ["Interfície ·", "Interface ·", "Interface ·", "Interfaccia ·", "Interface ·"])
        , (" · Error", [" · Error", " · Error", " · Erreur", " · Errore", " · Erro"])
        , ("Añadidas ", ["S'han afegit ", "Added ", "Ajout de ", "Aggiunte ", "Adicionadas "])
        , (" bases de ", [" bases de ", " databases from ", " bases de ", " basi di ", " bases de "])
    ];

    private static IReadOnlyDictionary<string, string> BuildCatalanTranslations() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["YBackup — Protección de datos"] = "YBackup — Protecció de dades", ["PROTECCIÓN DE DATOS"] = "PROTECCIÓ DE DADES",
        ["Buenas noches"] = "Bona nit", ["Buenas tardes"] = "Bona tarda", ["Buenos días"] = "Bon dia",
        ["Personaliza el aspecto y las confirmaciones de YBackup."] = "Personalitza l'aspecte i les confirmacions del YBackup.",
        ["Personaliza el aspecto y el comportamiento de YBackup en este equipo."] = "Personalitza l'aspecte i el comportament del YBackup en aquest equip.",
        ["Ajusta toda la interfaz entre 90 % y 125 %, en pasos de 5 %. Ctrl+Alt+R vuelve al 100 %."] = "Ajusta tota la interfície entre el 90 % i el 125 %, en passos del 5 %. Ctrl+Alt+R torna al 100 %.",
        ["Pedir confirmación antes de borrar copias programadas o el historial"] = "Demana confirmació abans d'eliminar còpies programades o l'historial",
        ["Restablecer tamaño y posición"] = "Restableix la mida i la posició",
        ["Centra YBackup y restaura el tamaño de ventana inicial."] = "Centra el YBackup i restaura la mida inicial de la finestra.",
        ["Idioma"] = "Idioma",
        ["CONFIRMACIÓN"] = "CONFIRMACIÓ",
        ["VENTANA"] = "FINESTRA",
        ["Recupera el tamaño y la posición iniciales de YBackup."] = "Recupera la mida i la posició inicials del YBackup.",
        ["Elige el tema, el color, el zoom, el idioma y las preferencias de ventana."] = "Tria el tema, el color, el zoom, l'idioma i les preferències de la finestra.",
        ["Ajustes"] = "Configuració",
        ["Cuenta de correo"] = "Compte de correu",
        ["Se usa para enviar el resumen cuando termina cada tarea que lo tenga activado."] = "S'utilitza per enviar el resum quan acaba cada tasca que ho tingui activat.",
        ["TEMA"] = "TEMA", ["COLOR DE ÉNFASIS"] = "COLOR D'ACCENT", ["ZOOM DE INTERFAZ"] = "ZOOM DE LA INTERFÍCIE",
        ["SERVIDOR SMTP"] = "SERVIDOR SMTP", ["PUERTO SMTP"] = "PORT SMTP", ["SEGURIDAD"] = "SEGURETAT",
        ["DIRECCIÓN DEL REMITENTE"] = "ADREÇA DEL REMITENT", ["USUARIO SMTP"] = "USUARI SMTP", ["CONTRASEÑA SMTP"] = "CONTRASENYA SMTP",
        ["Resumen"] = "Resum", ["Aquí tienes el estado de tus copias de seguridad."] = "Aquí tens l'estat de les còpies de seguretat.",
        ["Consulta los detalles de cada copia, restauración y tarea."] = "Consulta els detalls de cada còpia, restauració i tasca.",
        ["Recupera una copia anterior de tus archivos o bases de datos."] = "Recupera una còpia anterior dels fitxers o de les bases de dades.",
        ["Selecciona un ZIP o un archivo .backup"] = "Selecciona un ZIP o un fitxer .backup",
        ["Selecciona una carpeta o fichero de recuperación"] = "Selecciona una carpeta o un fitxer de recuperació",
        ["Selecciona una copia…"] = "Selecciona una còpia…",
        ["Recupera ahora"] = "Recupera ara", ["Restaurar solo los elementos seleccionados"] = "Restaura només els elements seleccionats",
        ["Selecciona una copia para ver sus opciones de recuperación."] = "Selecciona una còpia per veure'n les opcions de recuperació.",
        ["Recupera archivos y bases de datos desde copias locales o en la nube."] = "Recupera fitxers i bases de dades des de còpies locals o al núvol.",
        ["Crea y administra tareas independientes, cada una con su propia configuración."] = "Crea i administra tasques independents, cadascuna amb la seva configuració.",
        ["Guarda una tarea y ejecútala ahora desde su fila, o asígnale una programación automática."] = "Desa una tasca i executa-la ara des de la seva fila, o assigna-li una programació automàtica.",
        ["Ejecutar ahora"] = "Executa ara", ["Editar"] = "Edita", ["Duplicar"] = "Duplica", ["Pausar"] = "Posa en pausa", ["Programar"] = "Programa", ["Eliminar"] = "Elimina",
        ["Explicación de los tipos de copia"] = "Explicació dels tipus de còpia",
        ["Origen no disponible"] = "Origen no disponible",
        ["Consulta el estado de las copias, tareas y restauraciones."] = "Consulta l'estat de les còpies, tasques i restauracions.",
        ["Organiza qué quieres proteger y dónde guardar tus copias."] = "Organitza què vols protegir i on desar les còpies.",
        ["Restaurar"] = "Restaura", ["Restaurar archivos"] = "Restaura fitxers", ["Tareas"] = "Tasques", ["Tareas de copia"] = "Tasques de còpia",
        ["Registro de actividad"] = "Registre d'activitat", ["Copias de seguridad"] = "Còpies de seguretat", ["Destinos"] = "Destinacions", 
        ["Actividad reciente"] = "Activitat recent", ["El estado de tus tareas más recientes"] = "Estat de les tasques més recents",
        ["Tus destinos"] = "Les teves destinacions", ["Almacenamiento conectado"] = "Emmagatzematge connectat", ["Disco local"] = "Disc local",
        ["Carpeta no configurada"] = "Carpeta no configurada", ["No configurado"] = "No configurat", ["En destinos configurados"] = "A les destinacions configurades",
        ["COPIAS REGISTRADAS"] = "CÒPIES REGISTRADES", ["ALMACENAMIENTO"] = "EMMAGATZEMATGE", ["PRÓXIMA EJECUCIÓN"] = "PROPERA EXECUCIÓ", ["ESTADO DEL SISTEMA"] = "ESTAT DEL SISTEMA",
        ["Sin copias registradas"] = "Sense còpies registrades", ["Sin programación"] = "Sense programació", ["Sin actividad"] = "Sense activitat",
        ["Revisa el registro"] = "Revisa el registre", ["Todo en orden"] = "Tot en ordre", ["ACTIVA"] = "ACTIVA",
        ["Hoy"] = "Avui", ["Mañana"] = "Demà", ["Lun"] = "Dl", ["Mar"] = "Dt", ["Mié"] = "Dc", ["Jue"] = "Dj", ["Vie"] = "Dv", ["Sáb"] = "Ds", ["Dom"] = "Dg",
        ["Cuando ejecutes una copia verás aquí su estado"] = "Quan executis una còpia, aquí en veuràs l'estat", ["Añade una tarea programada"] = "Afegeix una tasca programada",
        ["No hay tareas activas"] = "No hi ha tasques actives", ["Configura una programación"] = "Configura una programació", ["Gestionar"] = "Gestiona",
        ["Programación activa"] = "Programació activa", ["Automatiza las copias y mantén todo al día"] = "Automatitza les còpies i mantén-ho tot al dia",
        ["Consejo de seguridad"] = "Consell de seguretat", ["Protege tus copias"] = "Protegeix les còpies", ["Revisar ajustes"] = "Revisa la configuració",
        ["Activa el cifrado AES-256 para mantener tus archivos privados."] = "Activa el xifratge AES-256 per mantenir privats els teus fitxers.",
        ["Ver registro"] = "Mostra el registre", ["Nueva copia"] = "Còpia nova",  ["Ayuda"] = "Ajuda",
        ["¿Qué quieres proteger?"] = "Què vols protegir?", ["Configura los orígenes, el formato y el destino de tu nueva copia."] = "Configura els orígens, el format i la destinació de la còpia nova.",
        ["Pon un nombre para identificar esta copia."] = "Posa un nom per identificar aquesta còpia.", ["ARCHIVO O CARPETA"] = "FITXER O CARPETA",
        ["Selecciona una carpeta o archivo"] = "Selecciona una carpeta o un fitxer", ["Carpeta…"] = "Carpeta…", ["Archivos…"] = "Fitxers…",
        ["Los archivos se procesarán localmente antes de guardarse en el destino. El original no se modifica."] = "Els fitxers es processaran localment abans de desar-los a la destinació. L'original no es modifica.",
        ["Configura SQL Server, MySQL / MariaDB o ambos. Marca una o varias bases de cada servidor; también puedes añadir archivos en el panel de orígenes."] = "Configura SQL Server, MySQL / MariaDB o tots dos. Marca una o diverses bases de cada servidor; també pots afegir fitxers al tauler d'orígens.",
        ["Elige el destino principal y, si quieres, otros sitios donde guardar la misma copia."] = "Tria la destinació principal i, si vols, altres ubicacions on desar la mateixa còpia.",
        ["Activa AES-256 para introducir una contraseña"] = "Activa AES-256 per introduir una contrasenya", ["Listo para empezar."] = "A punt per començar.",
        ["Guardar también en disco local"] = "Desa també al disc local", ["Guardar también en OneDrive"] = "Desa també a OneDrive", ["Guardar también en Google Drive"] = "Desa també a Google Drive",
        ["Añade archivos o carpetas, o selecciona al menos una base de datos."] = "Afegeix fitxers o carpetes, o selecciona almenys una base de dades.",
        ["Añade varios archivos y carpetas. En modo ZIP se conserva la estructura de cada carpeta."] = "Afegeix diversos fitxers i carpetes. En mode ZIP es conserva l'estructura de cada carpeta.",
        ["Archivos y carpetas"] = "Fitxers i carpetes", ["Archivos y carpetas añadidos"] = "Fitxers i carpetes afegits", ["Archivos incluidos en la copia"] = "Fitxers inclosos a la còpia",
        ["Añadir carpeta…"] = "Afegeix una carpeta…", ["Añadir archivos…"] = "Afegeix fitxers…", ["Añadir archivos..."] = "Afegeix fitxers...", ["Añadir"] = "Afegeix",
        ["ARCHIVOS Y CARPETAS A INCLUIR (OPCIONAL SI AÑADES UNA BASE DE DATOS)"] = "FITXERS I CARPETES PER INCLOURE (OPCIONAL SI AFEGEIXES UNA BASE DE DADES)",
        ["No hay orígenes añadidos."] = "No s'han afegit orígens.", ["Quitar seleccionados"] = "Treu els seleccionats", ["Quitar todos"] = "Treu-ho tot", ["Quitar seleccionadas"] = "Treu les seleccionades",
        ["Selecciona dónde guardar la copia"] = "Selecciona on desar la còpia", ["Carpeta local adicional"] = "Carpeta local addicional", ["Selecciona un motor para ver los requisitos."] = "Selecciona un motor per veure'n els requisits.",
        ["BASE DE DATOS (PUEDES MARCAR VARIAS)"] = "BASES DE DADES (EN POTS MARCAR DIVERSES)", ["No se han añadido bases de datos."] = "No s'han afegit bases de dades.", ["Pulsa «Cargar bases» para consultar el servidor."] = "Prem «Carrega les bases» per consultar el servidor.",
        ["No se encontraron bases disponibles con esa conexión."] = "No s'han trobat bases disponibles amb aquesta connexió.", ["No se pudieron cargar las bases."] = "No s'han pogut carregar les bases.",
        ["BASES DE DATOS A INCLUIR (OPCIONAL)"] = "BASES DE DADES PER INCLOURE (OPCIONAL)", ["BASES DE DATOS (PUEDES MARCAR VARIAS)"] = "BASES DE DADES (EN POTS MARCAR DIVERSES)",
        ["SQL Server"] = "SQL Server", ["MySQL / MariaDB"] = "MySQL / MariaDB", ["SERVIDOR / CONEXIÓN"] = "SERVIDOR / CONNEXIÓ",
        ["Cargar bases"] = "Carrega les bases", ["Añadir bases marcadas"] = "Afegeix les bases marcades", ["Carga las bases y marca las que quieres incluir."] = "Carrega les bases i marca les que vols incloure.",
        ["Carga las bases disponibles y selecciona una o varias."] = "Carrega les bases disponibles i selecciona'n una o diverses.", ["AUTENTICACIÓN"] = "AUTENTICACIÓ", ["Autenticación de Windows"] = "Autenticació del Windows",
        ["Autenticación de SQL Server"] = "Autenticació de SQL Server", ["USUARIO"] = "USUARI", ["CONTRASEÑA"] = "CONTRASENYA", ["Usuario de SQL Server"] = "Usuari de SQL Server", ["Contraseña de SQL Server"] = "Contrasenya de SQL Server",
        ["No se encontraron bases disponibles."] = "No s'han trobat bases disponibles.",
        ["DÓNDE GUARDAR LA COPIA"] = "ON DESAR LA CÒPIA", ["Elige disco local, OneDrive o Google Drive. Este destino se aplica a todos los elementos incluidos en la tarea."] = "Tria disc local, OneDrive o Google Drive. Aquesta destinació s'aplica a tots els elements de la tasca.",
        ["La carpeta local recibirá los archivos de copia."] = "La carpeta local rebrà els fitxers de la còpia.", ["CARPETA LOCAL / ÁREA TEMPORAL"] = "CARPETA LOCAL / ÀREA TEMPORAL", ["Carpeta de destino"] = "Carpeta de destinació",
        ["DESTINOS ADICIONALES"] = "DESTINACIONS ADDICIONALS", ["Crea una copia igual en cualquiera de estos destinos adicionales."] = "Crea una còpia igual a qualsevol d'aquestes destinacions addicionals.",
        ["FORMATO"] = "FORMAT", ["COMPRESIÓN"] = "COMPRESSIÓ", ["Formato y compresión"] = "Format i compressió", ["NOMBRE DE LA COPIA"] = "NOM DE LA CÒPIA",
        ["TIPO DE COPIA"] = "TIPUS DE CÒPIA", ["COPIAS A CONSERVAR"] = "CÒPIES PER CONSERVAR", ["Completa"] = "Completa", ["Diferencial"] = "Diferencial", ["Incremental"] = "Incremental",
        ["Completa: guarda todos los archivos del origen. Es la base de las otras modalidades y la más sencilla de restaurar."] = "Completa: desa tots els fitxers de l'origen. És la base de les altres modalitats i la més senzilla de restaurar.",
        ["Diferencial: guarda los cambios desde la última copia completa. Para restaurar hacen falta la completa y la diferencial elegida."] = "Diferencial: desa els canvis des de l'última còpia completa. Per restaurar calen la completa i la diferencial triada.",
        ["Incremental: guarda los cambios desde la copia anterior, sea completa o incremental. Para restaurar hacen falta la completa y todas las incrementales posteriores, en orden. Ocupa menos por ejecución, pero depende de conservar la cadena completa."] = "Incremental: desa els canvis des de la còpia anterior, sigui completa o incremental. Per restaurar calen la completa i totes les còpies incrementals posteriors, en ordre. Ocupa menys per execució, però cal conservar tota la cadena.",
        ["Incrementales y diferenciales requieren archivos/carpetas y ZIP. Si falta una copia de la cadena, crea una nueva completa."] = "Les còpies incrementals i diferencials requereixen fitxers/carpetes i ZIP. Si falta una còpia de la cadena, crea'n una de completa nova.",
        ["Cifrar ZIP con AES-256"] = "Xifra el ZIP amb AES-256", ["Contraseña (mínimo 8 caracteres)"] = "Contrasenya (mínim 8 caràcters)",
        ["La contraseña cifra las entradas del ZIP. Guárdala: no puede recuperarse."] = "La contrasenya xifra les entrades del ZIP. Desa-la: no es pot recuperar.",
        ["La contraseña protege y cifra las entradas del ZIP con AES-256. Guárdala: no puede recuperarse."] = "La contrasenya protegeix i xifra les entrades del ZIP amb AES-256. Desa-la: no es pot recuperar.",
        ["Tareas guardadas"] = "Tasques desades", ["Configurar una tarea"] = "Configura una tasca", ["Crear tarea"] = "Crea una tasca", ["Crear copia ahora"] = "Crea la còpia ara",
        ["Cada tarea se ejecuta con la cuenta de Windows que la creó y puede editarse, duplicarse, ejecutarse ahora, pausarse o eliminarse."] = "Cada tasca s'executa amb el compte del Windows que l'ha creada i es pot editar, duplicar, executar ara, posar en pausa o eliminar.",
        ["Exportar seleccionadas…"] = "Exporta les seleccionades…", ["Importar tareas…"] = "Importa tasques…",
        ["Configuración del servidor SMTP"] = "Configuració del servidor SMTP", ["Dirección para la prueba"] = "Adreça per a la prova", ["DESTINATARIO PARA PROBAR"] = "DESTINATARI PER FER LA PROVA", ["Enviar prueba"] = "Envia una prova", ["Probando la configuración del servidor SMTP… (máximo 30 segundos)"] = "S'està provant la configuració del servidor SMTP… (màxim 30 segons)",
        ["Crea tareas independientes y ejecútalas también cuando su cuenta de Windows haya cerrado sesión. Programa cada tarea desde la cuenta que la utilizará; Windows guardará su contraseña y YBackup no la conservará."] = "Crea tasques independents i executa-les també quan el compte del Windows hagi tancat la sessió. Programa cada tasca des del compte que la farà servir; el Windows en desarà la contrasenya i el YBackup no la conservarà.",
        ["El correo de finalización usa la seguridad SMTP configurada. La notificación se intenta al terminar la copia y el script posterior, tanto si la copia finaliza correctamente como si falla."] = "El correu de finalització fa servir la seguretat SMTP configurada. S'intenta enviar la notificació quan acaben la còpia i l'script posterior, tant si la còpia acaba correctament com si falla.",
        ["Autenticación: contraseña normal del buzón (usuario SMTP + contraseña SMTP). Si la guardaste antes, deja el campo vacío para conservarla. El cifrado local no usa ni sustituye tu contraseña de Windows."] = "Autenticació: contrasenya normal de la bústia (usuari SMTP + contrasenya SMTP). Si ja l'havies desada, deixa el camp buit per conservar-la. El xifratge local no fa servir ni substitueix la contrasenya del Windows.",
        ["El registro se adjuntará automáticamente."] = "El registre s'adjuntarà automàticament.", ["Enviar registro"] = "Envia el registre", ["Registro exportado: "] = "Registre exportat: ",
        ["Esta tarea todavía no tiene ejecuciones registradas. Al ejecutarla manualmente o por horario, aquí aparecerán sus resultados."] = "Aquesta tasca encara no té execucions registrades. Quan l'executis manualment o segons l'horari, aquí n'apareixeran els resultats.",
        ["La tarea sigue guardada en YBackup, pero Windows no la ejecutará automáticamente. Puedes volver a registrarla."] = "La tasca continua desada al YBackup, però el Windows no l'executarà automàticament. La pots tornar a registrar.",
        ["Windows conservará la credencial de forma segura para ejecutar esta tarea aunque la cuenta cierre sesión. Cada usuario debe programar sus propias tareas desde su sesión."] = "El Windows conservarà la credencial de manera segura per executar aquesta tasca encara que el compte tanqui la sessió. Cada usuari ha de programar les seves tasques des de la seva sessió.",
        ["Las contraseñas de ZIP no se guardan. Las conexiones de bases de datos y la contraseña SMTP de las tareas se protegen con DPAPI para la cuenta de Windows que las creó. Los ZIP cifrados usan AES-256."] = "Les contrasenyes dels ZIP no es desen. Les connexions a bases de dades i la contrasenya SMTP de les tasques es protegeixen amb DPAPI per al compte del Windows que les ha creades. Els ZIP xifrats fan servir AES-256.",
        ["DESTINO PRINCIPAL"] = "DESTINACIÓ PRINCIPAL", ["CARPETA LOCAL"] = "CARPETA LOCAL", ["RUTA UNC"] = "CAMÍ UNC",
        ["ARCHIVO DE COPIA"] = "FITXER DE CÒPIA", ["ORIGEN DE LA COPIA"] = "ORIGEN DE LA CÒPIA", ["PUERTO"] = "PORT", ["REMITENTE"] = "REMETENT", ["DESTINATARIO"] = "DESTINATARI", ["Seguridad"] = "Seguretat",
        ["CLIENT ID DE LA APLICACIÓN"] = "CLIENT ID DE L'APLICACIÓ", ["SECRETO DEL CLIENTE DE ESCRITORIO"] = "SECRET DEL CLIENT D'ESCRIPTORI", ["Pega aquí el Client ID OAuth"] = "Enganxa aquí el Client ID OAuth",
        ["Ej. Backups/YBackup/Pruebas (vacío = carpeta YBackup)"] = "Ex. Backups/YBackup/Proves (buit = carpeta YBackup)", ["Esta carpeta se aplica a todas las copias que usen este proveedor."] = "Aquesta carpeta s'aplica a totes les còpies que facin servir aquest proveïdor.",
        ["Escribe la ruta relativa desde la raíz de tu unidad, por ejemplo Backups/YBackup/Pruebas. Se crearán las carpetas que falten. Si la dejas vacía, se usará YBackup."] = "Escriu el camí relatiu des de l'arrel de la unitat, per exemple Backups/YBackup/Proves. Es crearan les carpetes que faltin. Si el deixes buit, es farà servir YBackup.",
        ["Desconectar este equipo borra el token local. Para revocar el consentimiento de la cuenta, elimina YBackup desde la configuración de seguridad del proveedor."] = "Desconnectar aquest equip elimina el testimoni local. Per revocar el consentiment del compte, elimina YBackup des de la configuració de seguretat del proveïdor.",
        ["Configura el disco local o conecta directamente tu cuenta de nube mediante autorización OAuth. Las copias se envían a la API del proveedor; no necesitan una carpeta sincronizada."] = "Configura el disc local o connecta directament el compte del núvol amb l'autorització OAuth. Les còpies s'envien a l'API del proveïdor; no necessiten una carpeta sincronitzada.",
        ["Carpeta temporal de SQL Server"] = "Carpeta temporal de SQL Server", ["SQL Server guarda aquí el archivo .bak temporal antes de que YBackup lo procese."] = "SQL Server desa aquí el fitxer .bak temporal abans que YBackup el processi.", ["Guardar ruta temporal"] = "Desa el camí temporal",
        ["Cargar siguientes 250"] = "Carrega'n els 250 següents", ["Borrar"] = "Elimina", ["Borrar seleccionados"] = "Elimina els seleccionats", ["Borrar todos"] = "Elimina-ho tot",
        ["Desactivado: ejecución manual desde «Ejecutar ahora» en la lista de tareas."] = "Desactivat: execució manual amb «Executa ara» a la llista de tasques.", ["FRECUENCIA"] = "FREQÜÈNCIA", ["HORA DE INICIO"] = "HORA D'INICI", ["Todos los días"] = "Cada dia", ["Cada semana"] = "Cada setmana", ["Cada mes"] = "Cada mes", ["Días:"] = "Dies:",
        ["NOMBRE"] = "NOM", ["Ej. Documentos del equipo"] = "Ex. Documents de l'equip",  
        ["Selecciona un ZIP o fichero .backup"] = "Selecciona un ZIP o un fitxer .backup", ["Selecciona la carpeta de recuperación"] = "Selecciona la carpeta de recuperació",
        ["Servidor o cadena de conexión"] = "Servidor o cadena de connexió", ["Nombre de la base de destino"] = "Nom de la base de destinació",
        ["Autenticación SQL Server"] = "Autenticació SQL Server", ["Usuario SQL Server"] = "Usuari SQL Server", ["Contraseña SQL Server"] = "Contrasenya SQL Server", ["Contraseña ZIP"] = "Contrasenya del ZIP",
        ["AUTENTICACIÓN SQL SERVER"] = "AUTENTICACIÓ SQL SERVER", ["USUARIO SQL SERVER"] = "USUARI SQL SERVER", ["CONTRASEÑA SQL SERVER"] = "CONTRASENYA SQL SERVER", ["CONTRASEÑA ZIP"] = "CONTRASENYA ZIP",
        ["Servidor\\Instancia o cadena de conexión"] = "Servidor\\Instància o cadena de connexió", ["Cuenta de Windows"] = "Compte del Windows", ["Contraseña de Windows"] = "Contrasenya del Windows",
        ["Contraseña del ZIP (si se cifró)"] = "Contrasenya del ZIP (si s'ha xifrat)", ["Horas"] = "Hores", ["Minutos"] = "Minuts",
        ["Carpeta consultada: "] = "Carpeta consultada: ",
        ["Respaldo completo de "] = "Còpia completa de ", ["Introduce conexión y nombre de destino."] = "Introdueix la connexió i el nom de destinació.",
        ["SCRIPT ANTES DE LA COPIA"] = "SCRIPT ABANS DE LA CÒPIA", ["SCRIPT DESPUÉS DE LA COPIA"] = "SCRIPT DESPRÉS DE LA CÒPIA", ["PARÁMETROS DEL SCRIPT (OPCIONAL)"] = "PARÀMETRES DE L'SCRIPT (OPCIONAL)",
        ["Ruta del script previo (.ps1, .cmd o .bat)"] = "Camí de l'script previ (.ps1, .cmd o .bat)", ["Ruta del script posterior (.ps1, .cmd o .bat)"] = "Camí de l'script posterior (.ps1, .cmd o .bat)", ["Parámetros (opcional; usa comillas para valores con espacios)"] = "Paràmetres (opcional; posa entre cometes els valors amb espais)",
        ["Enviar resumen por correo al finalizar"] = "Envia un resum per correu en acabar", ["DIRECCIÓN(ES) DE DESTINO"] = "ADREÇA(ES) DE DESTINACIÓ", ["Destinatario(s), separados por coma o punto y coma"] = "Destinatari(s), separats per coma o punt i coma",
         ["El registro conserva los eventos y errores de las copias y restauraciones."] = "El registre conserva els esdeveniments i errors de les còpies i restauracions.", ["Eventos recientes"] = "Esdeveniments recents", ["Filtrar actividad por fecha"] = "Filtra l'activitat per data", ["Filtrar actividad por fecha y hora"] = "Filtra l'activitat per data i hora",
        ["Desde"] = "Des de", ["Hasta"] = "Fins a", ["Quitar filtro"] = "Treu el filtre", ["Mostrando todos los eventos."] = "Es mostren tots els esdeveniments.", ["Más información"] = "Més informació", ["Exportar / enviar por correo…"] = "Exporta / envia per correu…", ["Borrar todos los registros"] = "Elimina tots els registres",
        ["No hay eventos en el intervalo seleccionado."] = "No hi ha esdeveniments en l'interval seleccionat.", ["Todavía no hay eventos registrados. Tus futuras copias aparecerán aquí."] = "Encara no hi ha esdeveniments registrats. Les còpies futures apareixeran aquí.",
         ["Recupera desde un archivo local o desde OneDrive/Google Drive autorizados. Los archivos existentes se conservan; revisa los conflictos antes de reemplazarlos."] = "Recupera des d'un fitxer local o des del OneDrive/Google Drive autoritzat. Els fitxers existents es conserven; revisa els conflictes abans de substituir-los.",
        ["Selecciona una copia para restaurar."] = "Selecciona una còpia per restaurar.", ["Selecciona una copia local de la lista."] = "Selecciona una còpia local de la llista.", ["Selecciona una copia de la nube con el botón siguiente"] = "Selecciona una còpia del núvol amb el botó següent",
        ["Restaurar ahora"] = "Restaura ara", ["Seleccionar copia…"] = "Selecciona una còpia…", ["Buscar copias en nube…"] = "Cerca còpies al núvol…", ["Actualizar lista"] = "Actualitza la llista", ["Archivo de copia"] = "Fitxer de còpia", 
        ["BASE DE DATOS DE DESTINO"] = "BASE DE DADES DE DESTINACIÓ", ["DESTINO DE RECUPERACIÓN"] = "DESTINACIÓ DE RECUPERACIÓ", ["TIPO DE RESTAURACIÓN"] = "TIPUS DE RESTAURACIÓ", ["Origen de la recuperación"] = "Origen de la recuperació", ["Archivo local"] = "Fitxer local",
        ["No se encontraron copias locales aquí. Puedes examinar otra ubicación."] = "No s'han trobat còpies locals aquí. Pots cercar una altra ubicació.", ["Restaurando la copia…"] = "S'està restaurant la còpia…", ["Restauración cancelada."] = "Restauració cancel·lada.",
        ["Cancelando la restauración…"] = "S'està cancel·lant la restauració…", ["Cancelar"] = "Cancel·la", ["Cancelar edición"] = "Cancel·la l'edició", ["Continuar"] = "Continua", ["Continuar restauración"] = "Continua la restauració",
          
        ["Conectando y cargando bases…"] = "S'està connectant i carregant les bases…", ["Creando la copia…"] = "S'està creant la còpia…", ["Restaurando…"] = "S'està restaurant…", ["Ejecución en curso…"] = "Execució en curs…",
        ["Añadidas {names.Length} bases de {_engine}."] = "S'han afegit {names.Length} bases de {_engine}.", ["Indica el servidor o la cadena de conexión."] = "Indica el servidor o la cadena de connexió.",
        ["OneDrive"] = "OneDrive", ["Google Drive"] = "Google Drive", ["Guardar destino"] = "Desa la destinació", ["Guardar cuenta"] = "Desa el compte", ["Guardar cambios"] = "Desa els canvis", ["Guardar"] = "Desa",
        ["Cerrar"] = "Tanca", ["Entendido"] = "Entesos", ["Examinar…"] = "Navega…", ["Examinar archivo…"] = "Navega pels fitxers…", ["Quitar"] = "Treu",
        ["Copiar todo el registro"] = "Copia tot el registre", ["Registro completo copiado al portapapeles."] = "S'ha copiat tot el registre al porta-retalls.", ["No se pudo copiar el registro."] = "No s'ha pogut copiar el registre.",
         ["Carpeta local de copias"] = "Carpeta local de còpies", ["CARPETA DE COPIAS"] = "CARPETA DE CÒPIES", ["IDENTIFICAR UNIDAD"] = "IDENTIFICAR LA UNITAT",
        ["Guardar carpeta de destino"] = "Desa la carpeta de destinació", ["Autorizar cuenta"] = "Autoritza el compte", ["Desconectar este equipo"] = "Desconnecta aquest equip",
        ["Archivo en raíz"] = "Fitxer a l'arrel", ["CONTRASEÑA DE WINDOWS"] = "CONTRASENYA DEL WINDOWS", ["CUENTA DE WINDOWS"] = "COMPTE DEL WINDOWS", ["NIVEL DE COMPRESIÓN"] = "NIVELL DE COMPRESSIÓ",
        ["Resumen de la copia"] = "Resum de la còpia", ["servidor/instancia"] = "servidor/instància", ["STARTTLS"] = "STARTTLS",
        ["Tiempo transcurrido: 00:00:00"] = "Temps transcorregut: 00:00:00", ["Usuario SMTP (opcional)"] = "Usuari SMTP (opcional)",
        ["La nube usa autorización OAuth y carga directa al proveedor; no depende de la carpeta de sincronización del cliente."] = "El núvol fa servir l'autorització OAuth i puja directament al proveïdor; no depèn de la carpeta de sincronització del client.",
        ["SQL Server crea una copia nativa .bak. En servidores remotos, el servicio SQL debe tener acceso al destino UNC. YBackup incluye los clientes MySQL para exportar y restaurar bases de datos MySQL / MariaDB en servidores remotos; no necesitas instalar el servidor en este equipo. Si quieres usar otras herramientas, puedes indicar MYSQLDUMP_PATH y MYSQL_PATH."] = "SQL Server crea una còpia nativa .bak. En servidors remots, el servei SQL ha de tenir accés a la destinació UNC. YBackup inclou els clients MySQL per exportar i restaurar bases de dades MySQL / MariaDB en servidors remots; no cal instal·lar el servidor en aquest equip. Si vols fer servir altres eines, pots indicar MYSQLDUMP_PATH i MYSQL_PATH.",
        ["SQL Server escribe primero el .bak en una ruta UNC. Concede escritura a la identidad del servicio SQL Server en SMB y NTFS, y lectura/escritura a la cuenta de Windows que ejecuta YBackup. YBackup empaqueta el respaldo y lo carga a la nube al terminar."] = "SQL Server desa primer el fitxer .bak en un camí UNC. Concedeix permisos d'escriptura a la identitat del servei SQL Server a SMB i NTFS, i permisos de lectura i escriptura al compte del Windows que executa YBackup. YBackup empaqueta la còpia i la puja al núvol en acabar.",
        ["Sin base de datos"] = "Sense base de dades", ["ESPACIO DE TRABAJO"] = "ESPAI DE TREBALL", ["SISTEMA"] = "SISTEMA", ["Cargando estado…"] = "S'està carregant l'estat…", ["Completa estos campos antes de crear la tarea:\\n• "] = "Completa aquests camps abans de crear la tasca:\\n• ", ["No se pudo validar la copia. Comprueba la contraseña ZIP y vuelve a seleccionarla."] = "No s'ha pogut validar la còpia. Comprova la contrasenya ZIP i torna-la a seleccionar."
    };

    private static IReadOnlyDictionary<string, string[]> BuildTranslations() => new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["Destino guardado. Windows no permitió escribir en la raíz de la unidad; se identificará por su nombre de volumen «{0}»."] = ["S'ha desat la destinació. Windows no ha permès escriure a l'arrel de la unitat; s'identificarà pel nom del volum «{0}».", "Destination saved. Windows could not write to the drive root, so the volume label “{0}” will identify it.", "Destination enregistrée. Windows n’a pas autorisé l’écriture à la racine du lecteur ; le nom de volume « {0} » servira à l’identifier.", "Destinazione salvata. Windows non ha consentito la scrittura nella radice dell'unità; verrà identificata con il nome del volume «{0}».", "Destino guardado. O Windows não permitiu escrever na raiz da unidade; será identificado pelo nome do volume «{0}»."],
        ["Destino guardado. Identificador oculto verificado en la raíz de la unidad ({0})."] = ["S'ha desat la destinació. S'ha verificat l'identificador ocult a l'arrel de la unitat ({0}).", "Destination saved. The hidden identifier was verified in the drive root ({0}).", "Destination enregistrée. L’identifiant masqué a été vérifié à la racine du lecteur ({0}).", "Destinazione salvata. L'identificatore nascosto è stato verificato nella radice dell'unità ({0}).", "Destino guardado. O identificador oculto foi verificado na raiz da unidade ({0})."],
        ["Destino guardado. Se usará el nombre de volumen para reconocer la unidad."] = ["S'ha desat la destinació. S'utilitzarà el nom del volum per reconèixer la unitat.", "Destination saved. The volume label will identify the drive.", "Destination enregistrée. Le nom de volume servira à reconnaître le lecteur.", "Destinazione salvata. Il nome del volume verrà usato per riconoscere l'unità.", "Destino guardado. Será usado o nome do volume para reconhecer a unidade."],
        ["Indica una carpeta para las copias."] = ["Indica una carpeta per a les còpies.", "Choose a folder for backups.", "Indiquez un dossier pour les sauvegardes.", "Indica una cartella per i backup.", "Indique uma pasta para as cópias de segurança."],
        ["No se encontró el archivo «{0}»."] = ["No s'ha trobat el fitxer «{0}».", "Could not find file “{0}”.", "Fichier introuvable « {0} ».", "Impossibile trovare il file «{0}».", "Não foi possível encontrar o ficheiro «{0}»."] ,
        ["Archivo en la raíz: YBackup crea el archivo oculto {0}. La cuenta debe tener permiso para escribir en la raíz de la unidad."] = ["Fitxer a l'arrel: el YBackup crea el fitxer ocult {0}. El compte ha de tenir permís per escriure a l'arrel de la unitat.", "Root file: YBackup creates the hidden file {0}. The account needs permission to write to the drive root.", "Fichier à la racine : YBackup crée le fichier masqué {0}. Le compte doit pouvoir écrire à la racine du lecteur.", "File nella radice: YBackup crea il file nascosto {0}. L'account deve poter scrivere nella radice dell'unità.", "Ficheiro na raiz: o YBackup cria o ficheiro oculto {0}. A conta tem de poder escrever na raiz da unidade."],
        ["Escribe el nombre asignado a esta unidad en Windows. Debe coincidir con el nombre detectado y ser único; si cambia la letra, YBackup la buscará por ese nombre."] = ["Escriu el nom assignat a aquesta unitat al Windows. Ha de coincidir amb el nom detectat i ser únic; si canvia la lletra, el YBackup la cercarà per aquest nom.", "Enter the name assigned to this drive in Windows. It must match the detected name and be unique; if the drive letter changes, YBackup will find it by this name.", "Saisissez le nom attribué à ce lecteur dans Windows. Il doit correspondre au nom détecté et être unique ; si la lettre change, YBackup le retrouvera par ce nom.", "Inserisci il nome assegnato a questa unità in Windows. Deve corrispondere al nome rilevato ed essere univoco; se cambia la lettera, YBackup la troverà tramite questo nome.", "Introduza o nome atribuído a esta unidade no Windows. Tem de corresponder ao nome detetado e ser único; se a letra mudar, o YBackup irá encontrá-la por este nome."],
        ["Google rechazó las credenciales OAuth. Introduce el Client ID y el secreto del mismo cliente de escritorio en Google Cloud."] = ["Google ha rebutjat les credencials OAuth. Introdueix l’identificador i el secret del mateix client d’escriptori de Google Cloud.", "Google rejected the OAuth credentials. Enter the client ID and secret for the same desktop client in Google Cloud.", "Google a rejeté les identifiants OAuth. Saisissez l’identifiant et le secret du même client de bureau dans Google Cloud.", "Google ha rifiutato le credenziali OAuth. Inserisci l’ID e il segreto dello stesso client desktop in Google Cloud.", "A Google rejeitou as credenciais OAuth. Introduza o ID e o segredo do mesmo cliente de ambiente de trabalho no Google Cloud."],
        ["Secreto de escritorio guardado; deja vacío para conservarlo."] = ["Secret d’escriptori desat. Deixa el camp buit per conservar-lo.", "Desktop client secret saved. Leave blank to keep it.", "Secret du client de bureau enregistré. Laissez vide pour le conserver.", "Segreto del client desktop salvato. Lascia vuoto per mantenerlo.", "Segredo do cliente de ambiente de trabalho guardado. Deixe em branco para o manter."],
        ["Falta el secreto del cliente de escritorio de Google Cloud. Al desconectar, YBackup borra el secreto guardado junto con el Client ID."] = ["Falta el secret del client d’escriptori de Google Cloud. Quan desconnectes, el YBackup esborra el secret desat i el Client ID.", "The Google Cloud desktop client secret is missing. Disconnecting removes the saved secret and client ID.", "Le secret du client de bureau Google Cloud est manquant. La déconnexion supprime le secret enregistré et l’identifiant client.", "Manca il segreto del client desktop di Google Cloud. La disconnessione elimina il segreto salvato e il Client ID.", "Falta o segredo do cliente de ambiente de trabalho do Google Cloud. Desligar remove o segredo guardado e o ID do cliente."],
        ["Guardar y conectar"] = ["Desa i connecta", "Save and connect", "Enregistrer et connecter", "Salva e connetti", "Guardar e ligar"],
        ["Registro OAuth guardado."] = ["Registre OAuth desat.", "OAuth registration saved.", "Inscription OAuth enregistrée.", "Registrazione OAuth salvata.", "Registo OAuth guardado."],
        ["Registro OAuth guardado. Pulsa Conectar para autorizar el envío."] = ["Registre OAuth desat. Prem Connecta per autoritzar l’enviament.", "OAuth registration saved. Select Connect to authorize sending.", "Inscription OAuth enregistrée. Cliquez sur Connecter pour autoriser l’envoi.", "Registrazione OAuth salvata. Seleziona Connetti per autorizzare l’invio.", "Registo OAuth guardado. Selecione Ligar para autorizar o envio."],
        ["Configura el registro de correo para activar el botón del proveedor. Puedes copiar un registro de Destinos."] = ["Configura el registre de correu per activar el botó del proveïdor. Pots copiar un registre de Destinacions.", "Configure an email registration to enable the provider’s button. You can copy a registration from Destinations.", "Configurez une inscription de messagerie pour activer le bouton du fournisseur. Vous pouvez copier une inscription depuis Destinations.", "Configura una registrazione per la posta per attivare il pulsante del provider. Puoi copiare una registrazione da Destinazioni.", "Configure um registo de correio para ativar o botão do fornecedor. Pode copiar um registo de Destinos."],
        ["Copiar el registro de Google Drive"] = ["Copia el registre de Google Drive", "Copy the Google Drive registration", "Copier l’inscription Google Drive", "Copia la registrazione di Google Drive", "Copiar o registo do Google Drive"],
        ["Copiar el registro de OneDrive"] = ["Copia el registre de OneDrive", "Copy the OneDrive registration", "Copier l’inscription OneDrive", "Copia la registrazione di OneDrive", "Copiar o registo do OneDrive"],
        ["Configurar OAuth de correo"] = ["Configura l’OAuth del correu", "Configure email OAuth", "Configurer OAuth pour le courrier", "Configura OAuth per la posta", "Configurar OAuth de correio"],
        ["Client ID guardado"] = ["Identificador de client desat", "Client ID saved", "Identifiant client enregistré", "ID client salvato", "ID de cliente guardado"],
        ["Secreto del cliente guardado"] = ["Secret del client desat", "Client secret saved", "Secret client enregistré", "Segreto client salvato", "Segredo de cliente guardado"],
        ["Desconectar este equipo borra la autorización local y las credenciales de esta tarjeta. Para revocar el consentimiento, elimina YBackup en la configuración de seguridad del proveedor."] = ["Desconnectar aquest equip esborra l’autorització local i les credencials d’aquesta targeta. Per revocar el consentiment, elimina YBackup a la configuració de seguretat del proveïdor.", "Disconnecting this device removes the local authorization and credentials for this card. To revoke consent, remove YBackup in the provider’s security settings.", "La déconnexion efface l’autorisation locale et les identifiants de cette carte. Pour révoquer le consentement, supprimez YBackup dans les paramètres de sécurité du fournisseur.", "Disconnettere questo dispositivo elimina l’autorizzazione locale e le credenziali di questa scheda. Per revocare il consenso, rimuovi YBackup dalle impostazioni di sicurezza del provider.", "Desligar este dispositivo elimina a autorização local e as credenciais deste cartão. Para revogar o consentimento, remova o YBackup nas definições de segurança do fornecedor."],
        ["Nueva tarea"] = ["Tasca nova", "New task", "Nouvelle tâche", "Nuova attività", "Nova tarefa"],
        ["Acerca de"] = ["Quant a", "About", "À propos", "Informazioni", "Acerca de"],
        ["Acerca de YBackup"] = ["Quant al YBackup", "About YBackup", "À propos de YBackup", "Informazioni su YBackup", "Acerca do YBackup"],
        ["Copias de seguridad para Windows"] = ["Còpies de seguretat per al Windows", "Backups for Windows", "Sauvegardes pour Windows", "Backup per Windows", "Cópias de segurança para Windows"],
        ["Versión"] = ["Versió", "Version", "Version", "Versione", "Versão"],
        ["Compilación"] = ["Compilació", "Build", "Compilation", "Build", "Compilação"],
        ["Plataforma"] = ["Plataforma", "Platform", "Plateforme", "Piattaforma", "Plataforma"],
        ["Entorno de ejecución"] = ["Entorn d’execució", "Runtime", "Environnement d’exécution", "Ambiente di esecuzione", "Ambiente de execução"],
        ["Conectar con Google"] = ["Connecta amb Google", "Connect with Google", "Connecter avec Google", "Connetti con Google", "Ligar com Google"],
        ["Conectar con Microsoft"] = ["Connecta amb Microsoft", "Connect with Microsoft", "Connecter avec Microsoft", "Connetti con Microsoft", "Ligar com Microsoft"],
        ["Desconectar cuenta de correo"] = ["Desconnecta el compte de correu", "Disconnect email account", "Déconnecter le compte de messagerie", "Scollega account email", "Desligar conta de correio"],
        ["Cuenta conectada"] = ["Compte connectat", "Connected account", "Compte connecté", "Account collegato", "Conta ligada"],
        ["Secreto del cliente"] = ["Secret del client", "Client secret", "Secret client", "Segreto del client", "Segredo do cliente"],
        ["Activa la API de Gmail en Google Cloud. Usa un cliente OAuth de tipo Aplicación de escritorio."] = ["Activa l’API de Gmail a Google Cloud. Utilitza un client OAuth de tipus Aplicació d’escriptori.", "Enable the Gmail API in Google Cloud. Use a Desktop app OAuth client.", "Activez l’API Gmail dans Google Cloud. Utilisez un client OAuth de type Application de bureau.", "Abilita l’API Gmail in Google Cloud. Usa un client OAuth di tipo Applicazione desktop.", "Ative a API do Gmail no Google Cloud. Use um cliente OAuth do tipo Aplicação de ambiente de trabalho."],
        ["En Microsoft Entra, permite cuentas personales y de trabajo, añade http://localhost como retorno de escritorio y concede Mail.Send y User.Read como permisos delegados de Microsoft Graph."] = ["Al Microsoft Entra, permet comptes personals i de feina, afegeix http://localhost com a retorn d’escriptori i concedeix Mail.Send i User.Read com a permisos delegats del Microsoft Graph.", "In Microsoft Entra, allow personal and work accounts, add http://localhost as a desktop redirect and grant Mail.Send and User.Read as delegated Microsoft Graph permissions.", "Dans Microsoft Entra, autorisez les comptes personnels et professionnels, ajoutez http://localhost comme redirection de bureau et accordez les autorisations déléguées Microsoft Graph Mail.Send et User.Read.", "In Microsoft Entra, consenti gli account personali e aziendali, aggiungi http://localhost come reindirizzamento desktop e concedi Mail.Send e User.Read come autorizzazioni delegate di Microsoft Graph.", "No Microsoft Entra, permita contas pessoais e profissionais, adicione http://localhost como redirecionamento de ambiente de trabalho e conceda Mail.Send e User.Read como permissões delegadas do Microsoft Graph."],
        ["Completa la autorización en el navegador y vuelve a YBackup."] = ["Completa l’autorització al navegador i torna a YBackup.", "Complete authorization in your browser and return to YBackup.", "Terminez l’autorisation dans le navigateur, puis revenez dans YBackup.", "Completa l’autorizzazione nel browser e torna a YBackup.", "Conclua a autorização no navegador e volte ao YBackup."],
        ["Usa la contraseña SMTP que indique tu proveedor. Para Gmail y Yahoo, genera una contraseña de aplicación. Si cambias de servidor o usuario, introduce la nueva contraseña."] = ["Utilitza la contrasenya SMTP que indiqui el proveïdor. Per a Gmail i Yahoo, genera una contrasenya d’aplicació. Si canvies de servidor o d’usuari, introdueix la contrasenya nova.", "Use the SMTP password specified by your provider. For Gmail and Yahoo, generate an app password. Enter the new password if you change the server or username.", "Utilisez le mot de passe SMTP indiqué par votre fournisseur. Pour Gmail et Yahoo, générez un mot de passe d’application. Saisissez le nouveau mot de passe si vous changez de serveur ou d’identifiant.", "Usa la password SMTP indicata dal fornitore. Per Gmail e Yahoo, genera una password per l’app. Se cambi server o nome utente, inserisci la nuova password.", "Use a palavra-passe SMTP indicada pelo fornecedor. Para Gmail e Yahoo, gere uma palavra-passe de aplicação. Se alterar o servidor ou o utilizador, introduza a nova palavra-passe."],
        ["Enviando un correo de prueba… (máximo 30 segundos)"] = ["S’està enviant un correu de prova… (màxim 30 segons)", "Sending a test email… (up to 30 seconds)", "Envoi d’un e-mail de test… (30 secondes maximum)", "Invio di un’email di prova… (massimo 30 secondi)", "A enviar um e-mail de teste… (até 30 segundos)"],
        ["Cancelando la prueba…"] = ["S’està cancel·lant la prova…", "Canceling the test…", "Annulation du test…", "Annullamento della prova…", "A cancelar o teste…"],
        ["Prueba cancelada."] = ["Prova cancel·lada.", "Test canceled.", "Test annulé.", "Prova annullata.", "Teste cancelado."],
        ["La prueba de correo superó el límite de 30 segundos."] = ["La prova de correu ha superat el límit de 30 segons.", "The email test exceeded the 30-second limit.", "Le test d’envoi a dépassé la limite de 30 secondes.", "La prova di invio ha superato il limite di 30 secondi.", "O teste de envio excedeu o limite de 30 segundos."],
        ["Prueba de correo de YBackup"] = ["Prova de correu de YBackup", "YBackup test email", "E-mail de test de YBackup", "Email di prova di YBackup", "E-mail de teste do YBackup"],
        ["La configuración de correo de YBackup funciona."] = ["La configuració de correu de YBackup funciona.", "YBackup email is configured correctly.", "La configuration de messagerie de YBackup fonctionne.", "La configurazione email di YBackup funziona.", "A configuração de correio do YBackup está a funcionar."],
        ["Configura primero una cuenta de correo en Ajustes para enviar los resúmenes de tareas."] = ["Configura primer un compte de correu a Configuració per enviar els resums de tasques.", "Set up an email account in Settings to send task summaries.", "Configurez d’abord un compte de messagerie dans Paramètres pour envoyer les résumés de tâches.", "Configura un account email in Impostazioni per inviare i riepiloghi delle attività.", "Configure primeiro uma conta de correio em Definições para enviar os resumos das tarefas."],
        ["YBackup"] = ["YBackup", "YBackup", "YBackup", "YBackup", "YBackup"],
        ["Resumen"] = ["Resum", "Overview", "Vue d’ensemble", "Riepilogo", "Resumo"],
        ["Programación activa"] = ["Programació activa", "Active schedule", "Programmation active", "Programmazione attiva", "Programação ativa"],
        ["Aviso de copia atrasada"] = ["Avís de còpia endarrerida", "Overdue backup warning", "Alerte de sauvegarde en retard", "Avviso di backup in ritardo", "Aviso de cópia em atraso"],
        ["Estas tareas llevan al menos siete días sin una copia correcta."] = ["Aquestes tasques fa almenys set dies que no completen cap còpia correctament.", "These tasks have had no successful backup for at least seven days.", "Ces tâches n’ont pas réussi de sauvegarde depuis au moins sept jours.", "Queste attività non completano un backup da almeno sette giorni.", "Estas tarefas estão há pelo menos sete dias sem uma cópia concluída com êxito."],
        ["{0} · Sin ninguna copia correcta registrada"] = ["{0} · Cap còpia correcta registrada", "{0} · No successful backup recorded", "{0} · Aucune sauvegarde réussie enregistrée", "{0} · Nessun backup riuscito registrato", "{0} · Nenhuma cópia bem-sucedida registada"],
        ["{0} · Última copia correcta el {1:g}"] = ["{0} · Última còpia correcta el {1:g}", "{0} · Last successful backup on {1:g}", "{0} · Dernière sauvegarde réussie le {1:g}", "{0} · Ultimo backup riuscito il {1:g}", "{0} · Última cópia bem-sucedida em {1:g}"],
        ["Ver tareas"] = ["Mostra les tasques", "View tasks", "Voir les tâches", "Mostra attività", "Ver tarefas"],
        ["Automatiza las copias y mantén todo al día"] = ["Automatitza les còpies i mantén-ho tot al dia", "Automate backups and stay up to date", "Automatisez les sauvegardes et restez à jour", "Automatizza i backup e resta aggiornato", "Automatize as cópias de segurança e mantenha tudo atualizado"],
        ["Crea tareas independientes y ejecútalas también cuando su cuenta de Windows haya cerrado sesión. Programa cada tarea desde la cuenta que la utilizará; Windows guardará su contraseña y YBackup no la conservará."] = ["Crea tasques independents i executa-les també quan el compte del Windows hagi tancat la sessió. Programa cada tasca des del compte que la farà servir; el Windows en desarà la contrasenya i el YBackup no la conservarà.", "Create independent tasks that can also run when their Windows account is signed out. Schedule each task from the account that will use it; Windows stores its password and YBackup does not.", "Créez des tâches indépendantes qui peuvent aussi s’exécuter lorsque leur compte Windows est déconnecté. Planifiez chaque tâche depuis le compte qui l’utilisera ; Windows conserve son mot de passe, YBackup ne le stocke pas.", "Crea attività indipendenti eseguibili anche quando l’account Windows è disconnesso. Pianifica ogni attività dall’account che la userà; Windows conserva la password, YBackup no.", "Crie tarefas independentes que também podem ser executadas quando a respetiva conta Windows tiver terminado sessão. Agende cada tarefa na conta que a utilizará; o Windows guarda a palavra-passe e o YBackup não a conserva."],
        ["Copias de seguridad"] = ["Còpies de seguretat", "Backups", "Sauvegardes", "Backup", "Cópias de segurança"],
        ["Copia en curso"] = ["Còpia en curs", "Backup in progress", "Sauvegarde en cours", "Backup in corso", "Cópia em curso"],
        ["Copias"] = ["Còpies", "Backups", "Sauvegardes", "Backup", "Cópias"],
        ["Restaurar"] = ["Restaurar", "Restore", "Restaurer", "Ripristina", "Restaurar"],
        ["Restaurar archivos"] = ["Restaurar fitxers", "Restore files", "Restaurer les fichiers", "Ripristina file", "Restaurar ficheiros"],
        ["Tareas"] = ["Tasques", "Tasks", "Tâches", "Attività", "Tarefas"],
        ["Tareas de copia"] = ["Tasques de còpia", "Backup tasks", "Tâches de sauvegarde", "Attività di backup", "Tarefas de cópia"],
        ["Registro de actividad"] = ["Registre d’activitat", "Activity log", "Journal d’activité", "Registro attività", "Registo de atividade"],
        ["Destinos"] = ["Destinacions", "Destinations", "Destinations", "Destinazioni", "Destinos"],
        ["Destinos de almacenamiento"] = ["Destinacions d’emmagatzematge", "Storage destinations", "Destinations de stockage", "Destinazioni di archiviazione", "Destinos de armazenamento"],
        ["Ajustes"] = ["Configuració", "Settings", "Paramètres", "Impostazioni", "Definições"],
        ["Apariencia y comportamiento"] = ["Aparença i comportament", "Appearance and behavior", "Apparence et comportement", "Aspetto e comportamento", "Aparência e comportamento"],
        ["Personaliza el aspecto y las confirmaciones de YBackup."] = ["Personalitza l’aspecte i les confirmacions de YBackup.", "Customize YBackup's appearance and confirmations.", "Personnalisez l’apparence et les confirmations de YBackup.", "Personalizza l’aspetto e le conferme di YBackup.", "Personalize o aspeto e as confirmações do YBackup."],
        ["Personaliza el aspecto y el comportamiento de YBackup en este equipo."] = ["Personalitza l’aspecte i el comportament del YBackup en aquest equip.", "Customize YBackup's appearance and behavior on this computer.", "Personnalisez l’apparence et le comportement de YBackup sur cet ordinateur.", "Personalizza l’aspetto e il comportamento di YBackup su questo computer.", "Personalize o aspeto e o comportamento do YBackup neste computador."],
        ["TEMA"] = ["TEMA", "THEME", "THÈME", "TEMA", "TEMA"],
        ["COLOR DE ÉNFASIS"] = ["COLOR D’ÈMFASI", "ACCENT COLOR", "COULEUR D’ACCENT", "COLORE ACCENTO", "COR DE DESTAQUE"],
        ["ZOOM DE INTERFAZ"] = ["ZOOM DE LA INTERFÍCIE", "INTERFACE ZOOM", "ZOOM DE L’INTERFACE", "ZOOM INTERFACCIA", "ZOOM DA INTERFACE"],
        ["Idioma"] = ["Idioma", "Language", "Langue", "Lingua", "Idioma"],
        ["Contraseña ZIP"] = ["Contrasenya ZIP", "ZIP password", "Mot de passe ZIP", "Password ZIP", "Palavra-passe ZIP"],
        ["CONTRASEÑA ZIP"] = ["CONTRASENYA ZIP", "ZIP PASSWORD", "MOT DE PASSE ZIP", "PASSWORD ZIP", "PALAVRA-PASSE ZIP"],
        ["Contraseña del ZIP (si se cifró)"] = ["Contrasenya del ZIP (si s'ha xifrat)", "ZIP password (if encrypted)", "Mot de passe du ZIP (s’il est chiffré)", "Password ZIP (se crittografato)", "Palavra-passe do ZIP (se estiver encriptado)"],
        ["Sistema"] = ["Sistema", "System", "Système", "Sistema", "Sistema"],
        ["Claro"] = ["Clar", "Light", "Clair", "Chiaro", "Claro"],
        ["Oscuro"] = ["Fosc", "Dark", "Sombre", "Scuro", "Escuro"],
        ["Predeterminado"] = ["Per defecte", "Default", "Par défaut", "Predefinito", "Predefinido"],
        ["Azul"] = ["Blau", "Blue", "Bleu", "Blu", "Azul"],
        ["Morado"] = ["Lila", "Purple", "Violet", "Viola", "Roxo"],
        ["Verde"] = ["Verd", "Green", "Vert", "Verde", "Verde"],
        ["Naranja"] = ["Taronja", "Orange", "Orange", "Arancione", "Laranja"],
        ["Rosa"] = ["Rosa", "Pink", "Rose", "Rosa", "Rosa"],
        ["Rojo"] = ["Vermell", "Red", "Rouge", "Rosso", "Vermelho"],
        ["Blanco"] = ["Blanc", "White", "Blanc", "Bianco", "Branco"],
        ["Gris claro"] = ["Gris clar", "Light gray", "Gris clair", "Grigio chiaro", "Cinzento-claro"],
        ["Gris"] = ["Gris", "Gray", "Gris", "Grigio", "Cinzento"],
        ["Gris oscuro"] = ["Gris fosc", "Dark gray", "Gris foncé", "Grigio scuro", "Cinzento-escuro"],
        ["Turquesa"] = ["Turquesa", "Turquoise", "Turquoise", "Turchese", "Turquesa"],
        ["Ajusta el tamaño de toda la interfaz entre 90 % y 125 %, en pasos de 5 %. Pulsa Ctrl+Alt+R para volver al 100 % desde cualquier pantalla."] = ["Ajusta la mida de tota la interfície entre el 90 % i el 125 %, en passos del 5 %. Prem Ctrl+Alt+R per tornar al 100 % des de qualsevol pantalla.", "Set the interface size from 90% to 125% in 5% steps. Press Ctrl+Alt+R to return to 100% from any screen.", "Réglez la taille de l’interface entre 90 % et 125 %, par pas de 5 %. Appuyez sur Ctrl+Alt+R pour revenir à 100 % depuis n’importe quel écran.", "Regola la dimensione dell’interfaccia dal 90% al 125%, a incrementi del 5%. Premi Ctrl+Alt+R per tornare al 100% da qualsiasi schermata.", "Ajuste o tamanho da interface entre 90% e 125%, em passos de 5%. Prima Ctrl+Alt+R para voltar a 100% em qualquer ecrã."],
        ["Pedir confirmación antes de borrar copias programadas o el historial"] = ["Demanar confirmació abans d’esborrar còpies programades o l’historial", "Ask before deleting scheduled backups or history", "Demander confirmation avant de supprimer les sauvegardes planifiées ou l’historique", "Chiedi conferma prima di eliminare backup pianificati o cronologia", "Pedir confirmação antes de apagar cópias agendadas ou o histórico"],
        ["Restablecer tamaño y posición"] = ["Restablir la mida i la posició", "Reset size and position", "Rétablir la taille et la position", "Ripristina dimensioni e posizione", "Repor tamanho e posição"],
        ["Centra YBackup y restaura el tamaño de ventana inicial."] = ["Centra el YBackup i restaura la mida inicial de la finestra.", "Center YBackup and restore the initial window size.", "Centre YBackup et rétablit la taille initiale de la fenêtre.", "Centra YBackup e ripristina le dimensioni iniziali della finestra.", "Centra o YBackup e repõe o tamanho inicial da janela."],
        ["Archivos y carpetas"] = ["Fitxers i carpetes", "Files and folders", "Fichiers et dossiers", "File e cartelle", "Ficheiros e pastas"],
        ["Bases de datos"] = ["Bases de dades", "Databases", "Bases de données", "Database", "Bases de dados"],
        ["SQL Server"] = ["SQL Server", "SQL Server", "SQL Server", "SQL Server", "SQL Server"],
        ["MySQL / MariaDB"] = ["MySQL / MariaDB", "MySQL / MariaDB", "MySQL / MariaDB", "MySQL / MariaDB", "MySQL / MariaDB"],
        ["Añadir carpeta..."] = ["Afegeix una carpeta...", "Add folder...", "Ajouter un dossier...", "Aggiungi cartella...", "Adicionar pasta..."],
        ["Añadir archivos..."] = ["Afegeix fitxers...", "Add files...", "Ajouter des fichiers...", "Aggiungi file...", "Adicionar ficheiros..."],
        ["Quitar"] = ["Treu", "Remove", "Retirer", "Rimuovi", "Remover"],
        ["Quitar todos"] = ["Treu-ho tot", "Remove all", "Tout retirer", "Rimuovi tutto", "Remover tudo"],
        ["Quitar seleccionados"] = ["Treu els seleccionats", "Remove selected", "Retirer la sélection", "Rimuovi selezionati", "Remover selecionados"],
        ["Cerrar"] = ["Tanca", "Close", "Fermer", "Chiudi", "Fechar"],
        ["Guardar"] = ["Desa", "Save", "Enregistrer", "Salva", "Guardar"],
        ["Guardar destino"] = ["Desa la destinació", "Save destination", "Enregistrer la destination", "Salva destinazione", "Guardar destino"],
        ["Crear copia ahora"] = ["Crea una còpia ara", "Back up now", "Créer une sauvegarde", "Crea backup ora", "Criar cópia agora"],
        ["Crear tarea"] = ["Crea una tasca", "Create task", "Créer une tâche", "Crea attività", "Criar tarefa"],
        ["Editar"] = ["Edita", "Edit", "Modifier", "Modifica", "Editar"],
        ["Eliminar"] = ["Elimina", "Delete", "Supprimer", "Elimina", "Eliminar"],
        ["Duplicar"] = ["Duplica", "Duplicate", "Dupliquer", "Duplica", "Duplicar"],
        ["Pausar"] = ["Pausa", "Pause", "Mettre en pause", "Metti in pausa", "Pausar"],
        ["Ejecutar ahora"] = ["Executa ara", "Run now", "Exécuter maintenant", "Esegui ora", "Executar agora"],
        ["Historial"] = ["Historial", "History", "Historique", "Cronologia", "Histórico"],
        ["Copiar todo el registro"] = ["Copia tot el registre", "Copy entire log", "Copier tout le journal", "Copia tutto il registro", "Copiar todo o registo"],
        ["Registro completo copiado al portapapeles."] = ["S’ha copiat tot el registre al porta-retalls.", "The full log was copied to the clipboard.", "Le journal complet a été copié dans le presse-papiers.", "Il registro completo è stato copiato negli appunti.", "O registo completo foi copiado para a área de transferência."],
        ["No se pudo copiar el registro."] = ["No s’ha pogut copiar el registre.", "The log could not be copied.", "Impossible de copier le journal.", "Impossibile copiare il registro.", "Não foi possível copiar o registo."],
        ["Formato"] = ["Format", "Format", "Format", "Formato", "Formato"],
        ["ZIP comprimido"] = ["ZIP comprimit", "Compressed ZIP", "ZIP compressé", "ZIP compresso", "ZIP comprimido"],
        ["Sin comprimir"] = ["Sense comprimir", "Uncompressed", "Non compressé", "Non compresso", "Sem compressão"],
        ["Equilibrado"] = ["Equilibrat", "Balanced", "Équilibré", "Bilanciato", "Equilibrado"],
        ["Rápido"] = ["Ràpid", "Fast", "Rapide", "Veloce", "Rápido"],
        ["Máximo"] = ["Màxim", "Maximum", "Maximum", "Massimo", "Máximo"],
        ["Sin compresión"] = ["Sense compressió", "No compression", "Sans compression", "Nessuna compressione", "Sem compressão"],
        ["OneDrive"] = ["OneDrive", "OneDrive", "OneDrive", "OneDrive", "OneDrive"],
        ["Google Drive"] = ["Google Drive", "Google Drive", "Google Drive", "Google Drive", "Google Drive"],
        ["Disco local"] = ["Disc local", "Local disk", "Disque local", "Disco locale", "Disco local"],
        ["Cargar bases"] = ["Carrega les bases", "Load databases", "Charger les bases", "Carica database", "Carregar bases de dados"],
        ["Añadir bases marcadas"] = ["Afegeix les bases marcades", "Add selected databases", "Ajouter les bases sélectionnées", "Aggiungi database selezionati", "Adicionar bases selecionadas"],
        ["Incluir subcarpetas"] = ["Inclou subcarpetes", "Include subfolders", "Inclure les sous-dossiers", "Includi sottocartelle", "Incluir subpastas"],
        ["Archivos y carpetas añadidos"] = ["Fitxers i carpetes afegits", "Added files and folders", "Fichiers et dossiers ajoutés", "File e cartelle aggiunti", "Ficheiros e pastas adicionados"],
        ["Tareas guardadas"] = ["Tasques desades", "Saved tasks", "Tâches enregistrées", "Attività salvate", "Tarefas guardadas"],
        ["Eventos recientes"] = ["Esdeveniments recents", "Recent events", "Événements récents", "Eventi recenti", "Eventos recentes"],
        ["Filtrar actividad por fecha"] = ["Filtra l’activitat per data", "Filter activity by date", "Filtrer l’activité par date", "Filtra attività per data", "Filtrar atividade por data"],
        ["Filtrar actividad por fecha y hora"] = ["Filtra l’activitat per data i hora", "Filter activity by date and time", "Filtrer l’activité par date et heure", "Filtra attività per data e ora", "Filtrar atividade por data e hora"],
        ["Solo errores"] = ["Només errors", "Errors only", "Erreurs uniquement", "Solo errori", "Apenas erros"],
        ["Periodos rápidos"] = ["Períodes ràpids", "Quick date ranges", "Périodes rapides", "Periodi rapidi", "Períodos rápidos"],
        ["Más recientes primero"] = ["Més recents primer", "Newest first", "Plus récents d’abord", "Più recenti prima", "Mais recentes primeiro"],
        ["Más antiguos primero"] = ["Més antics primer", "Oldest first", "Plus anciens d’abord", "Meno recenti prima", "Mais antigos primeiro"],
        ["Ayer"] = ["Ahir", "Yesterday", "Hier", "Ieri", "Ontem"],
        ["Últimos 7 días"] = ["Últims 7 dies", "Last 7 days", "7 derniers jours", "Ultimi 7 giorni", "Últimos 7 dias"],
        ["Errores encontrados: {0}."] = ["Errors trobats: {0}.", "Errors found: {0}.", "Erreurs trouvées : {0}.", "Errori trovati: {0}.", "Erros encontrados: {0}."],
        ["No hay errores con los filtros seleccionados."] = ["No hi ha errors amb els filtres seleccionats.", "No errors match the selected filters.", "Aucune erreur ne correspond aux filtres sélectionnés.", "Nessun errore corrisponde ai filtri selezionati.", "Nenhum erro corresponde aos filtros selecionados."],
        ["Desde"] = ["Des de", "From", "Du", "Da", "Desde"],
        ["Hasta"] = ["Fins a", "To", "Au", "A", "Até"],
        ["Quitar filtro"] = ["Treu el filtre", "Clear filter", "Effacer le filtre", "Rimuovi filtro", "Limpar filtro"],
        ["Siguiente"] = ["Següent", "Next", "Suivant", "Avanti", "Seguinte"],
        ["Anterior"] = ["Anterior", "Previous", "Précédent", "Precedente", "Anterior"],
        ["Ayuda"] = ["Ajuda", "Help", "Aide", "Aiuto", "Ajuda"],
        ["Guardar como PDF…"] = ["Desa com a PDF…", "Save as PDF…", "Enregistrer en PDF…", "Salva come PDF…", "Guardar como PDF…"],
        ["Imprimir…"] = ["Imprimeix…", "Print…", "Imprimer…", "Stampa…", "Imprimir…"],
        ["Español"] = ["Español", "Spanish", "Espagnol", "Spagnolo", "Espanhol"],
        ["Català"] = ["Català", "Catalan", "Catalan", "Catalano", "Catalão"],
        ["English"] = ["Anglès", "English", "Anglais", "Inglese", "Inglês"],
        ["Français"] = ["Francès", "French", "Français", "Francese", "Francês"],
        ["Italiano"] = ["Italià", "Italian", "Italien", "Italiano", "Italiano"],
        ["Português"] = ["Portuguès", "Portuguese", "Portugais", "Portoghese", "Português"]
        , ["Cuenta de correo"] = ["Compte de correu", "Email account", "Compte e-mail", "Account email", "Conta de correio"]
        , ["Se usa para enviar el resumen cuando termina cada tarea que lo tenga activado."] = ["S’utilitza per enviar el resum quan acaba cada tasca que ho tingui activat.", "Used to send a summary when a task with this option enabled finishes.", "Utilisé pour envoyer un récapitulatif à la fin de chaque tâche concernée.", "Usato per inviare un riepilogo al termine di ogni attività che lo ha attivato.", "Usada para enviar um resumo quando termina cada tarefa com esta opção ativa."]
        , ["SERVIDOR SMTP"] = ["SERVIDOR SMTP", "SMTP SERVER", "SERVEUR SMTP", "SERVER SMTP", "SERVIDOR SMTP"]
        , ["PUERTO SMTP"] = ["PORT SMTP", "SMTP PORT", "PORT SMTP", "PORTA SMTP", "PORTA SMTP"]
        , ["SEGURIDAD"] = ["SEGURETAT", "SECURITY", "SÉCURITÉ", "SICUREZZA", "SEGURANÇA"]
        , ["DIRECCIÓN DEL REMITENTE"] = ["ADREÇA DEL REMITENT", "SENDER ADDRESS", "ADRESSE DE L’EXPÉDITEUR", "INDIRIZZO MITTENTE", "ENDEREÇO DO REMETENTE"]
        , ["USUARIO SMTP"] = ["USUARI SMTP", "SMTP USERNAME", "IDENTIFIANT SMTP", "UTENTE SMTP", "UTILIZADOR SMTP"]
        , ["CONTRASEÑA SMTP"] = ["CONTRASENYA SMTP", "SMTP PASSWORD", "MOT DE PASSE SMTP", "PASSWORD SMTP", "PALAVRA-PASSE SMTP"]
        , ["Autenticación: contraseña normal del buzón (usuario SMTP + contraseña SMTP). Si la guardaste antes, deja el campo vacío para conservarla. El cifrado local no usa ni sustituye tu contraseña de Windows."] = ["Autenticació: contrasenya normal de la bústia (usuari SMTP + contrasenya SMTP). Si ja l’havies desada, deixa el camp buit per conservar-la. El xifrat local no utilitza ni substitueix la contrasenya de Windows.", "Authentication uses your mailbox password (SMTP username + password). Leave the field empty to keep a saved password. Local encryption does not use or replace your Windows password.", "Authentification : mot de passe habituel de la boîte mail (identifiant SMTP + mot de passe SMTP). Laissez le champ vide pour conserver le mot de passe enregistré. Le chiffrement local ne remplace pas votre mot de passe Windows.", "Autenticazione: password della casella (nome utente SMTP + password SMTP). Lascia il campo vuoto per mantenere quella salvata. La cifratura locale non usa né sostituisce la password di Windows.", "Autenticação: palavra-passe normal da caixa de correio (utilizador SMTP + palavra-passe SMTP). Deixe o campo vazio para manter a palavra-passe guardada. A encriptação local não usa nem substitui a palavra-passe do Windows."]
        , ["DESTINATARIO PARA PROBAR"] = ["DESTINATARI DE PROVA", "TEST RECIPIENT", "DESTINATAIRE DE TEST", "DESTINATARIO DI PROVA", "DESTINATÁRIO DE TESTE"]
        , ["Guardar cuenta"] = ["Desa el compte", "Save account", "Enregistrer le compte", "Salva account", "Guardar conta"]
        , ["Enviar prueba"] = ["Envia una prova", "Send test", "Envoyer un test", "Invia prova", "Enviar teste"]
        , ["Las contraseñas de ZIP no se guardan. Las conexiones de bases de datos y la contraseña SMTP de las tareas se protegen con DPAPI para la cuenta de Windows que las creó. Los ZIP cifrados usan AES-256."] = ["Les contrasenyes ZIP no es desen. Les connexions de bases de dades i la contrasenya SMTP de les tasques es protegeixen amb DPAPI per al compte de Windows que les va crear. Els ZIP xifrats utilitzen AES-256.", "ZIP passwords are not stored. Database connections and task SMTP passwords are protected with DPAPI for the Windows account that created them. Encrypted ZIP files use AES-256.", "Les mots de passe ZIP ne sont pas enregistrés. Les connexions aux bases de données et les mots de passe SMTP des tâches sont protégés par DPAPI pour le compte Windows qui les a créés. Les ZIP chiffrés utilisent AES-256.", "Le password ZIP non vengono salvate. Le connessioni ai database e le password SMTP delle attività sono protette con DPAPI per l’account Windows che le ha create. Gli ZIP cifrati usano AES-256.", "As palavras-passe ZIP não são guardadas. As ligações a bases de dados e as palavras-passe SMTP das tarefas são protegidas com DPAPI para a conta Windows que as criou. Os ZIP cifrados usam AES-256."]
        , ["El correo de finalización usa la seguridad SMTP configurada. La notificación se intenta al terminar la copia y el script posterior, tanto si la copia finaliza correctamente como si falla."] = ["El correu de finalització utilitza la seguretat SMTP configurada. S’intenta enviar la notificació quan acaba la còpia i l’script posterior, tant si la còpia té èxit com si falla.", "Completion email uses the configured SMTP security. YBackup attempts to send it after the backup and post-script finish, whether the backup succeeds or fails.", "L’e-mail de fin utilise la sécurité SMTP configurée. L’envoi est tenté après la sauvegarde et le script postérieur, que la sauvegarde réussisse ou non.", "L’email di completamento usa la sicurezza SMTP configurata. L’invio viene tentato dopo il backup e lo script successivo, sia in caso di successo sia di errore.", "O email de conclusão usa a segurança SMTP configurada. O envio é tentado após a cópia e o script posterior, quer a cópia termine com sucesso ou com erro."]
        , ["Carpeta temporal de SQL Server"] = ["Carpeta temporal de SQL Server", "SQL Server temporary folder", "Dossier temporaire SQL Server", "Cartella temporanea SQL Server", "Pasta temporária do SQL Server"]
        , ["SQL Server guarda aquí el archivo .bak temporal antes de que YBackup lo procese."] = ["SQL Server desa aquí el fitxer .bak temporal abans que YBackup el processi.", "SQL Server stores the temporary .bak file here before YBackup processes it.", "SQL Server enregistre ici le fichier .bak temporaire avant que YBackup ne le traite.", "SQL Server salva qui il file .bak temporaneo prima che YBackup lo elabori.", "O SQL Server guarda aqui o ficheiro .bak temporário antes de o YBackup o processar."]
        , ["SQL Server escribe primero el .bak en una ruta UNC. Concede escritura a la identidad del servicio SQL Server en SMB y NTFS, y lectura/escritura a la cuenta de Windows que ejecuta YBackup. YBackup empaqueta el respaldo y lo carga a la nube al terminar."] = ["SQL Server desa primer el fitxer .bak en una ruta UNC. Concedeix escriptura a la identitat del servei SQL Server a SMB i NTFS, i lectura/escriptura al compte de Windows que executa YBackup. YBackup empaqueta la còpia i la puja al núvol.", "SQL Server first writes the .bak file to a UNC path. Grant write access to the SQL Server service identity on SMB and NTFS, and read/write access to the Windows account running YBackup. YBackup packages the backup and uploads it to the cloud.", "SQL Server écrit d’abord le fichier .bak dans un chemin UNC. Accordez l’écriture à l’identité du service SQL Server sur SMB et NTFS, et l’accès en lecture/écriture au compte Windows qui exécute YBackup. YBackup empaquette la sauvegarde puis l’envoie dans le cloud.", "SQL Server scrive prima il file .bak in un percorso UNC. Concedi l’accesso in scrittura all’identità del servizio SQL Server su SMB e NTFS e l’accesso in lettura/scrittura all’account Windows che esegue YBackup. YBackup prepara il backup e lo carica nel cloud.", "O SQL Server grava primeiro o ficheiro .bak num caminho UNC. Conceda escrita à identidade do serviço SQL Server em SMB e NTFS, e leitura/escrita à conta Windows que executa o YBackup. O YBackup empacota a cópia e envia-a para a nuvem."]
        , ["Personaliza la protección y el comportamiento de YBackup."] = ["Personalitza la protecció i el comportament del YBackup.", "Customize YBackup's protection and behavior.", "Personnalisez la protection et le comportement de YBackup.", "Personalizza la protezione e il comportamento di YBackup.", "Personalize a proteção e o comportamento do YBackup."]
        , ["Ajusta toda la interfaz entre 90 % y 125 %, en pasos de 5 %. Ctrl+Alt+R vuelve al 100 %."] = ["Ajusta tota la interfície entre el 90 % i el 125 %, en passos del 5 %. Ctrl+Alt+R torna al 100 %.", "Set the interface size from 90% to 125% in 5% steps. Ctrl+Alt+R resets it to 100%.", "Réglez la taille de l’interface de 90 % à 125 %, par pas de 5 %. Ctrl+Alt+R rétablit 100 %.", "Regola la dimensione dell’interfaccia dal 90% al 125%, a incrementi del 5%. Ctrl+Alt+R ripristina il 100%.", "Ajuste o tamanho da interface entre 90% e 125%, em passos de 5%. Ctrl+Alt+R repõe os 100%."]
        , ["Recupera el tamaño y la posición iniciales de YBackup."] = ["Recupera la mida i la posició inicials del YBackup.", "Restore YBackup's initial window size and position.", "Rétablit la taille et la position initiales de YBackup.", "Ripristina dimensioni e posizione iniziali di YBackup.", "Repõe o tamanho e a posição iniciais do YBackup."]
        , ["Elige el tema, el color, el zoom, el idioma y las preferencias de ventana."] = ["Tria el tema, el color, el zoom, l’idioma i les preferències de la finestra.", "Choose the theme, accent color, zoom, language, and window preferences.", "Choisissez le thème, la couleur, le zoom, la langue et les préférences de la fenêtre.", "Scegli tema, colore, zoom, lingua e preferenze della finestra.", "Escolha o tema, a cor, o zoom, o idioma e as preferências da janela."]
        , ["VENTANA"] = ["FINESTRA", "WINDOW", "FENÊTRE", "FINESTRA", "JANELA"]
        , ["NOMBRE DE LA COPIA"] = ["NOM DE LA CÒPIA", "BACKUP NAME", "NOM DE LA SAUVEGARDE", "NOME DEL BACKUP", "NOME DA CÓPIA"]
        , ["Archivo en raíz"] = ["Fitxer a l’arrel", "File at root", "Fichier à la racine", "File nella radice", "Ficheiro na raiz"]
        , ["Nombre de volumen"] = ["Nom del volum", "Volume name", "Nom du volume", "Nome volume", "Nome do volume"]
        , ["NOMBRE DEL VOLUMEN"] = ["NOM DEL VOLUM", "VOLUME LABEL", "NOM DU VOLUME", "ETICHETTA DEL VOLUME", "NOME DO VOLUME"]
        , ["Nombre del volumen (tal como aparece en Windows)"] = ["Nom del volum (tal com apareix al Windows)", "Volume label (as shown in Windows)", "Nom du volume (tel qu’affiché dans Windows)", "Etichetta del volume (come appare in Windows)", "Nome do volume (tal como aparece no Windows)"]
        , ["Escribe el nombre asignado a esta unidad en Windows. Debe coincidir con el nombre detectado y ser único; si cambia la letra, YBackup la buscará por ese nombre."] = ["Escriu el nom assignat a aquesta unitat al Windows. Ha de coincidir amb el nom detectat i ser únic; si canvia la lletra, YBackup la cercarà per aquest nom.", "Enter the name assigned to this drive in Windows. It must match the detected name and be unique; if the drive letter changes, YBackup will find it by this name.", "Saisissez le nom attribué à ce lecteur dans Windows. Il doit correspondre au nom détecté et être unique ; si la lettre change, YBackup le recherchera avec ce nom.", "Inserisci il nome assegnato a questa unità in Windows. Deve corrispondere al nome rilevato ed essere univoco; se cambia la lettera, YBackup la cercherà con questo nome.", "Introduza o nome atribuído a esta unidade no Windows. Tem de corresponder ao nome detetado e ser único; se a letra mudar, o YBackup irá procurá-la por este nome."]
        , ["Dirección para la prueba"] = ["Adreça per a la prova", "Test address", "Adresse de test", "Indirizzo di prova", "Endereço de teste"]
        , ["Usuario SMTP"] = ["Usuari SMTP", "SMTP username", "Identifiant SMTP", "Utente SMTP", "Utilizador SMTP"]
        , ["Contraseña SMTP"] = ["Contrasenya SMTP", "SMTP password", "Mot de passe SMTP", "Password SMTP", "Palavra-passe SMTP"]
        , ["Guardada; deja vacío para conservarla"] = ["Desada; deixa-ho buit per conservar-la", "Saved; leave empty to keep it", "Enregistré ; laissez vide pour le conserver", "Salvata; lascia vuoto per mantenerla", "Guardada; deixe vazio para a manter"]
        , ["Guardar ruta temporal"] = ["Desa el camí temporal", "Save staging path", "Enregistrer le chemin temporaire", "Salva percorso temporaneo", "Guardar caminho temporário"]
        , ["SQL Server crea una copia nativa .bak. En servidores remotos, el servicio SQL debe tener acceso al destino UNC. YBackup incluye los clientes MySQL para exportar y restaurar bases de datos MySQL / MariaDB en servidores remotos; no necesitas instalar el servidor en este equipo. Si quieres usar otras herramientas, puedes indicar MYSQLDUMP_PATH y MYSQL_PATH."] = ["SQL Server crea una còpia nativa .bak. En servidors remots, el servei SQL ha de tenir accés a la destinació UNC. YBackup inclou els clients MySQL per exportar i restaurar bases de dades MySQL / MariaDB en servidors remots; no cal instal·lar el servidor en aquest equip. Si vols fer servir altres eines, pots indicar MYSQLDUMP_PATH i MYSQL_PATH.", "SQL Server creates a native .bak backup. On remote servers, the SQL service must have access to the UNC destination. YBackup includes MySQL clients for exporting and restoring MySQL / MariaDB databases on remote servers; you do not need to install the server on this computer. You can set MYSQLDUMP_PATH and MYSQL_PATH to use other tools.", "SQL Server crée une sauvegarde native .bak. Sur les serveurs distants, le service SQL doit accéder au chemin UNC de destination. YBackup inclut les clients MySQL pour exporter et restaurer des bases MySQL / MariaDB à distance ; aucun serveur n’a besoin d’être installé sur cet ordinateur. Vous pouvez définir MYSQLDUMP_PATH et MYSQL_PATH pour utiliser d’autres outils.", "SQL Server crea un backup nativo .bak. Sui server remoti, il servizio SQL deve poter accedere alla destinazione UNC. YBackup include i client MySQL per esportare e ripristinare database MySQL / MariaDB remoti; non è necessario installare il server su questo computer. Per usare altri strumenti, imposta MYSQLDUMP_PATH e MYSQL_PATH.", "O SQL Server cria uma cópia nativa .bak. Em servidores remotos, o serviço SQL tem de aceder ao destino UNC. O YBackup inclui os clientes MySQL para exportar e restaurar bases de dados MySQL / MariaDB remotas; não precisa de instalar o servidor neste computador. Pode definir MYSQLDUMP_PATH e MYSQL_PATH para usar outras ferramentas."]
        , ["Seguridad"] = ["Seguretat", "Security", "Sécurité", "Sicurezza", "Segurança"]
        , ["Elige el destino principal y, si quieres, otros sitios donde guardar la misma copia."] = ["Tria la destinació principal i, si vols, altres ubicacions on desar la mateixa còpia.", "Choose a primary destination and optionally other locations for the same backup.", "Choisissez une destination principale et, si vous le souhaitez, d’autres emplacements pour la même sauvegarde.", "Scegli la destinazione principale e, se vuoi, altre posizioni per lo stesso backup.", "Escolha o destino principal e, se quiser, outras localizações para a mesma cópia."]
        , ["DESTINO PRINCIPAL"] = ["DESTINACIÓ PRINCIPAL", "PRIMARY DESTINATION", "DESTINATION PRINCIPALE", "DESTINAZIONE PRINCIPALE", "DESTINO PRINCIPAL"]
        , ["DESTINOS ADICIONALES"] = ["DESTINACIONS ADDICIONALS", "ADDITIONAL DESTINATIONS", "DESTINATIONS SUPPLÉMENTAIRES", "DESTINAZIONI AGGIUNTIVE", "DESTINOS ADICIONAIS"]
        , ["Guardar también en disco local"] = ["Desa també al disc local", "Also save to local disk", "Enregistrer aussi sur le disque local", "Salva anche sul disco locale", "Guardar também no disco local"]
        , ["Guardar también en OneDrive"] = ["Desa també a OneDrive", "Also save to OneDrive", "Enregistrer aussi sur OneDrive", "Salva anche su OneDrive", "Guardar também no OneDrive"]
        , ["Guardar también en Google Drive"] = ["Desa també a Google Drive", "Also save to Google Drive", "Enregistrer aussi sur Google Drive", "Salva anche su Google Drive", "Guardar também no Google Drive"]
        , ["Crea una copia igual en cualquiera de estos destinos adicionales."] = ["Crea una còpia igual en qualsevol d’aquestes destinacions addicionals.", "Create an identical backup at any of these additional destinations.", "Créez une copie identique dans chacune de ces destinations supplémentaires.", "Crea una copia identica in una qualsiasi di queste destinazioni aggiuntive.", "Crie uma cópia igual em qualquer um destes destinos adicionais."]
        , ["Carpeta local adicional"] = ["Carpeta local addicional", "Additional local folder", "Dossier local supplémentaire", "Cartella locale aggiuntiva", "Pasta local adicional"]
        , ["La nube usa autorización OAuth y carga directa al proveedor; no depende de la carpeta de sincronización del cliente."] = ["El núvol utilitza l’autorització OAuth i puja directament al proveïdor; no depèn de la carpeta de sincronització del client.", "Cloud backups use OAuth and upload directly to the provider; they do not depend on the sync client folder.", "Le cloud utilise OAuth et envoie les fichiers directement au fournisseur ; aucun dossier de synchronisation du client n’est requis.", "Il cloud usa OAuth e carica direttamente sul provider; non dipende dalla cartella di sincronizzazione del client.", "A nuvem usa autorização OAuth e carrega diretamente para o fornecedor; não depende da pasta de sincronização do cliente."]
        , ["Configura los orígenes, el formato y el destino de tu nueva copia."] = ["Configura els orígens, el format i la destinació de la còpia nova.", "Configure the sources, format, and destination for your new backup.", "Configurez les sources, le format et la destination de votre nouvelle sauvegarde.", "Configura origini, formato e destinazione del nuovo backup.", "Configure as origens, o formato e o destino da nova cópia."]
        , ["¿Qué quieres proteger?"] = ["Què vols protegir?", "What do you want to protect?", "Que souhaitez-vous protéger ?", "Che cosa vuoi proteggere?", "O que pretende proteger?"]
        , ["Pon un nombre para identificar esta copia."] = ["Posa un nom per identificar aquesta còpia.", "Give this backup a name.", "Donnez un nom à cette sauvegarde.", "Assegna un nome a questo backup.", "Dê um nome a esta cópia."]
        , ["ARCHIVO O CARPETA"] = ["FITXER O CARPETA", "FILE OR FOLDER", "FICHIER OU DOSSIER", "FILE O CARTELLA", "FICHEIRO OU PASTA"]
        , ["Añade varios archivos y carpetas. En modo ZIP se conserva la estructura de cada carpeta."] = ["Afegeix diversos fitxers i carpetes. En mode ZIP es conserva l’estructura de cada carpeta.", "Add multiple files and folders. ZIP mode preserves each folder's structure.", "Ajoutez plusieurs fichiers et dossiers. Le mode ZIP conserve la structure de chaque dossier.", "Aggiungi più file e cartelle. La modalità ZIP mantiene la struttura di ogni cartella.", "Adicione vários ficheiros e pastas. O modo ZIP preserva a estrutura de cada pasta."]
        , ["No hay orígenes añadidos."] = ["No s’han afegit orígens.", "No sources have been added.", "Aucune source n’a été ajoutée.", "Nessuna origine aggiunta.", "Não foram adicionadas origens."]
        , ["Formato y compresión"] = ["Format i compressió", "Format and compression", "Format et compression", "Formato e compressione", "Formato e compressão"]
        , ["NIVEL DE COMPRESIÓN"] = ["NIVELL DE COMPRESSIÓ", "COMPRESSION LEVEL", "NIVEAU DE COMPRESSION", "LIVELLO DI COMPRESSIONE", "NÍVEL DE COMPRESSÃO"]
        , ["Cifrar ZIP con AES-256"] = ["Xifra el ZIP amb AES-256", "Encrypt ZIP with AES-256", "Chiffrer le ZIP avec AES-256", "Cifra ZIP con AES-256", "Cifrar ZIP com AES-256"]
        , ["La contraseña protege y cifra las entradas del ZIP con AES-256. Guárdala: no puede recuperarse."] = ["La contrasenya protegeix i xifra les entrades del ZIP amb AES-256. Desa-la: no es pot recuperar.", "The password protects and encrypts ZIP entries with AES-256. Keep it safe; it cannot be recovered.", "Le mot de passe protège et chiffre les fichiers ZIP avec AES-256. Conservez-le : il ne peut pas être récupéré.", "La password protegge e cifra i contenuti ZIP con AES-256. Conservala: non è recuperabile.", "A palavra-passe protege e cifra os conteúdos ZIP com AES-256. Guarde-a: não pode ser recuperada."]
        , ["Organiza qué quieres proteger y dónde guardar tus copias."] = ["Organitza què vols protegir i on desar les còpies.", "Organize what you want to protect and where to store backups.", "Organisez ce que vous souhaitez protéger et où stocker vos sauvegardes.", "Organizza cosa proteggere e dove salvare i backup.", "Organize o que pretende proteger e onde guardar as cópias."]
        , ["Configura SQL Server, MySQL / MariaDB o ambos. Marca una o varias bases de cada servidor; también puedes añadir archivos en el panel de orígenes."] = ["Configura SQL Server, MySQL / MariaDB o tots dos. Marca una o diverses bases de cada servidor; també pots afegir fitxers al tauler d’orígens.", "Configure SQL Server, MySQL / MariaDB, or both. Select one or more databases on each server; you can also add files in the sources panel.", "Configurez SQL Server, MySQL / MariaDB ou les deux. Sélectionnez une ou plusieurs bases sur chaque serveur ; vous pouvez aussi ajouter des fichiers dans le panneau des sources.", "Configura SQL Server, MySQL / MariaDB o entrambi. Seleziona uno o più database su ciascun server; puoi aggiungere file anche nel pannello delle origini.", "Configure o SQL Server, o MySQL / MariaDB ou ambos. Selecione uma ou mais bases em cada servidor; também pode adicionar ficheiros no painel de origens."]
        , ["Tipo de restauración"] = ["Tipus de restauració", "Restore type", "Type de restauration", "Tipo di ripristino", "Tipo de restauro"]
        , ["Origen de la recuperación"] = ["Origen de la recuperació", "Recovery source", "Source de récupération", "Origine del ripristino", "Origem do restauro"]
        , ["Recupera desde un archivo local o desde OneDrive/Google Drive autorizados. Los archivos existentes se conservan; revisa los conflictos antes de reemplazarlos."] = ["Recupera des d’un fitxer local o des del OneDrive/Google Drive autoritzats. Els fitxers existents es conserven; revisa els conflictes abans de substituir-los.", "Restore from a local file or an authorized OneDrive/Google Drive account. Existing files are kept; review conflicts before replacing them.", "Restaurez depuis un fichier local ou un compte OneDrive/Google Drive autorisé. Les fichiers existants sont conservés ; vérifiez les conflits avant de les remplacer.", "Ripristina da un file locale o da OneDrive/Google Drive autorizzati. I file esistenti vengono mantenuti; controlla i conflitti prima di sostituirli.", "Restaure a partir de um ficheiro local ou do OneDrive/Google Drive autorizado. Os ficheiros existentes são mantidos; reveja os conflitos antes de os substituir."]
        , ["ORIGEN DE LA COPIA"] = ["ORIGEN DE LA CÒPIA", "BACKUP SOURCE", "SOURCE DE LA SAUVEGARDE", "ORIGINE DEL BACKUP", "ORIGEM DA CÓPIA"]
        , ["ARCHIVO DE COPIA"] = ["FITXER DE CÒPIA", "BACKUP FILE", "FICHIER DE SAUVEGARDE", "FILE DI BACKUP", "FICHEIRO DA CÓPIA"]
        , ["DESTINO DE RECUPERACIÓN"] = ["DESTINACIÓ DE RECUPERACIÓ", "RESTORE DESTINATION", "DESTINATION DE RESTAURATION", "DESTINAZIONE RIPRISTINO", "DESTINO DO RESTAURO"]
        , ["TIPO DE RESTAURACIÓN"] = ["TIPUS DE RESTAURACIÓ", "RESTORE TYPE", "TYPE DE RESTAURATION", "TIPO DI RIPRISTINO", "TIPO DE RESTAURO"]
        , ["SERVIDOR / CONEXIÓN"] = ["SERVIDOR / CONNEXIÓ", "SERVER / CONNECTION", "SERVEUR / CONNEXION", "SERVER / CONNESSIONE", "SERVIDOR / LIGAÇÃO"]
        , ["AUTENTICACIÓN SQL SERVER"] = ["AUTENTICACIÓ SQL SERVER", "SQL SERVER AUTHENTICATION", "AUTHENTIFICATION SQL SERVER", "AUTENTICAZIONE SQL SERVER", "AUTENTICAÇÃO SQL SERVER"]
        , ["USUARIO SQL SERVER"] = ["USUARI SQL SERVER", "SQL SERVER USERNAME", "IDENTIFIANT SQL SERVER", "UTENTE SQL SERVER", "UTILIZADOR SQL SERVER"]
        , ["CONTRASEÑA SQL SERVER"] = ["CONTRASENYA SQL SERVER", "SQL SERVER PASSWORD", "MOT DE PASSE SQL SERVER", "PASSWORD SQL SERVER", "PALAVRA-PASSE SQL SERVER"]
        , ["BASE DE DATOS DE DESTINO"] = ["BASE DE DADES DE DESTINACIÓ", "TARGET DATABASE", "BASE DE DONNÉES DE DESTINATION", "DATABASE DI DESTINAZIONE", "BASE DE DADOS DE DESTINO"]
        , ["Archivos incluidos en la copia"] = ["Fitxers inclosos a la còpia", "Files included in the backup", "Fichiers inclus dans la sauvegarde", "File inclusi nel backup", "Ficheiros incluídos na cópia"]
        , ["Restaurar solo los elementos seleccionados"] = ["Restaura només els elements seleccionats", "Restore selected items only", "Restaurer uniquement les éléments sélectionnés", "Ripristina solo gli elementi selezionati", "Restaurar apenas os itens selecionados"]
        , ["Selecciona un ZIP o fichero .backup"] = ["Selecciona un ZIP o un fitxer .backup", "Select a ZIP or .backup file", "Sélectionnez un fichier ZIP ou .backup", "Seleziona un file ZIP o .backup", "Selecione um ficheiro ZIP ou .backup"]
        , ["Selecciona la carpeta de recuperación"] = ["Selecciona la carpeta de recuperació", "Select the restore folder", "Sélectionnez le dossier de restauration", "Seleziona la cartella di ripristino", "Selecione a pasta de restauro"]
        , ["Seleccionar copia…"] = ["Selecciona una còpia…", "Select backup…", "Sélectionner une sauvegarde…", "Seleziona backup…", "Selecionar cópia…"]
        , ["Restaurar ahora"] = ["Restaura ara", "Restore now", "Restaurer maintenant", "Ripristina ora", "Restaurar agora"]
        , ["Continuar"] = ["Continua", "Continue", "Continuer", "Continua", "Continuar"]
        , ["Cancelar"] = ["Cancel·la", "Cancel", "Annuler", "Annulla", "Cancelar"]
        , ["Entendido"] = ["Entesos", "Got it", "Compris", "Ho capito", "Compreendi"]
        , ["No se encontraron copias locales aquí. Puedes examinar otra ubicación."] = ["No s’han trobat còpies locals aquí. Pots examinar una altra ubicació.", "No local backups were found here. You can browse another location.", "Aucune sauvegarde locale n’a été trouvée ici. Vous pouvez choisir un autre emplacement.", "Nessun backup locale trovato qui. Puoi scegliere un’altra posizione.", "Não foram encontradas cópias locais aqui. Pode procurar noutra localização."]
        , ["Borrar todos"] = ["Esborra-ho tot", "Delete all", "Tout supprimer", "Elimina tutto", "Apagar tudo"]
        , ["Borrar seleccionados"] = ["Esborra els seleccionats", "Delete selected", "Supprimer la sélection", "Elimina selezionati", "Apagar selecionados"]
        , ["El registro conserva los eventos y errores de las copias y restauraciones."] = ["El registre conserva els esdeveniments i errors de les còpies i restauracions.", "The log keeps backup and restore events and errors.", "Le journal conserve les événements et les erreurs des sauvegardes et restaurations.", "Il registro conserva gli eventi e gli errori di backup e ripristino.", "O registo guarda os eventos e erros das cópias e dos restauros."]
        , ["Mostrando todos los eventos."] = ["Es mostren tots els esdeveniments.", "Showing all events.", "Tous les événements sont affichés.", "Sono mostrati tutti gli eventi.", "A mostrar todos os eventos."]
        , ["Todavía no hay eventos registrados. Tus futuras copias aparecerán aquí."] = ["Encara no hi ha esdeveniments registrats. Aquí apareixeran les còpies futures.", "No events have been recorded yet. Future backups will appear here.", "Aucun événement n’a encore été enregistré. Vos prochaines sauvegardes apparaîtront ici.", "Non ci sono ancora eventi registrati. I backup futuri appariranno qui.", "Ainda não há eventos registados. As próximas cópias aparecerão aqui."]
        , ["Exportar / enviar por correo…"] = ["Exporta / envia per correu…", "Export / email…", "Exporter / envoyer par e-mail…", "Esporta / invia via email…", "Exportar / enviar por email…"]
        , ["Más información"] = ["Més informació", "More information", "Plus d’informations", "Altre informazioni", "Mais informações"]
        , ["Cada tarea se ejecuta con la cuenta de Windows que la creó y puede editarse, duplicarse, ejecutarse ahora, pausarse o eliminarse."] = ["Cada tasca s’executa amb el compte del Windows que l’ha creada i es pot editar, duplicar, executar ara, posar en pausa o eliminar.", "Each task runs under the Windows account that created it and can be edited, duplicated, run now, paused, or deleted.", "Chaque tâche s’exécute avec le compte Windows qui l’a créée et peut être modifiée, dupliquée, exécutée, mise en pause ou supprimée.", "Ogni attività viene eseguita con l’account Windows che l’ha creata e può essere modificata, duplicata, eseguita, sospesa o eliminata.", "Cada tarefa é executada com a conta Windows que a criou e pode ser editada, duplicada, executada, pausada ou eliminada."]
        , ["Configurar una tarea"] = ["Configura una tasca", "Set up a task", "Configurer une tâche", "Configura un’attività", "Configurar uma tarefa"]
        , ["Guarda una tarea y ejecútala ahora desde su fila, o asígnale una programación automática."] = ["Desa una tasca i executa-la ara des de la seva fila, o assigna-li una programació automàtica.", "Save a task and run it from its row, or assign it an automatic schedule.", "Enregistrez une tâche et lancez-la depuis sa ligne, ou attribuez-lui une planification automatique.", "Salva un’attività ed eseguila dalla sua riga, oppure assegnale una pianificazione automatica.", "Guarde uma tarefa e execute-a a partir da respetiva linha, ou atribua-lhe uma agenda automática."]
        , ["FRECUENCIA"] = ["FREQÜÈNCIA", "FREQUENCY", "FRÉQUENCE", "FREQUENZA", "FREQUÊNCIA"]
        , ["HORA DE INICIO"] = ["HORA D’INICI", "START TIME", "HEURE DE DÉBUT", "ORA DI INIZIO", "HORA DE INÍCIO"]
        , ["Programar automáticamente"] = ["Programa automàticament", "Schedule automatically", "Planifier automatiquement", "Pianifica automaticamente", "Agendar automaticamente"]
        , ["Desactivado: ejecución manual desde «Ejecutar ahora» en la lista de tareas."] = ["Desactivat: execució manual amb «Executa ara» a la llista de tasques.", "Disabled: run manually using “Run now” in the task list.", "Désactivé : lancement manuel avec « Exécuter maintenant » dans la liste des tâches.", "Disattivato: avvio manuale con «Esegui ora» nell’elenco delle attività.", "Desativado: execução manual através de «Executar agora» na lista de tarefas."]
        , ["ORÍGENES DE ARCHIVOS Y CARPETAS"] = ["ORÍGENS DE FITXERS I CARPETES", "FILE AND FOLDER SOURCES", "SOURCES DE FICHIERS ET DOSSIERS", "ORIGINI DI FILE E CARTELLE", "ORIGENS DE FICHEIROS E PASTAS"]
        , ["BASES DE DATOS A INCLUIR (OPCIONAL)"] = ["BASES DE DADES PER INCLOURE (OPCIONAL)", "DATABASES TO INCLUDE (OPTIONAL)", "BASES DE DONNÉES À INCLURE (FACULTATIF)", "DATABASE DA INCLUDERE (OPZIONALE)", "BASES DE DADOS A INCLUIR (OPCIONAL)"]
        , ["ON GUARDAR LA COPIA"] = ["ON DESAR LA CÒPIA", "WHERE TO SAVE THE BACKUP", "OÙ ENREGISTRER LA SAUVEGARDE", "DOVE SALVARE IL BACKUP", "ONDE GUARDAR A CÓPIA"]
        , ["Elige dónde guardar las copias de seguridad."] = ["Tria on desar les còpies de seguretat.", "Choose where to store backups.", "Choisissez où enregistrer les sauvegardes.", "Scegli dove salvare i backup.", "Escolha onde guardar as cópias de segurança."]
        , ["Crea la tarea"] = ["Crea la tasca", "Create task", "Créer la tâche", "Crea attività", "Criar tarefa"]
        , ["Añade una carpeta…"] = ["Afegeix una carpeta…", "Add folder…", "Ajouter un dossier…", "Aggiungi cartella…", "Adicionar pasta…"]
        , ["Añade archivos…"] = ["Afegeix fitxers…", "Add files…", "Ajouter des fichiers…", "Aggiungi file…", "Adicionar ficheiros…"]
        , ["La carpeta local recibirá los archivos de copia."] = ["La carpeta local rebrà els fitxers de la còpia.", "The local folder will receive the backup files.", "Le dossier local recevra les fichiers de sauvegarde.", "La cartella locale riceverà i file di backup.", "A pasta local receberá os ficheiros da cópia."]
        , ["Origen: "] = ["Origen: ", "Source: ", "Source : ", "Origine: ", "Origem: "]
        , ["Destino: "] = ["Destinació: ", "Destination: ", "Destination : ", "Destinazione: ", "Destino: "]
        , ["Ejecución en curso…"] = ["Execució en curs…", "Run in progress…", "Exécution en cours…", "Esecuzione in corso…", "Execução em curso…"]
        , ["Esta tarea todavía no tiene ejecuciones registradas. Al ejecutarla manualmente o por horario, aquí aparecerán sus resultados."] = ["Aquesta tasca encara no té execucions registrades. Quan l’executis manualment o segons l’horari, aquí n’apareixeran els resultats.", "This task has no recorded runs yet. Results will appear here when you run it manually or on schedule.", "Cette tâche n’a pas encore d’exécutions enregistrées. Les résultats apparaîtront ici après un lancement manuel ou planifié.", "Questa attività non ha ancora esecuzioni registrate. I risultati appariranno qui dopo un avvio manuale o pianificato.", "Esta tarefa ainda não tem execuções registadas. Os resultados aparecerão aqui quando a executar manualmente ou pela agenda."]
        , ["Inicio:"] = ["Inici:", "Start:", "Début :", "Inizio:", "Início:"]
        , ["Fin:"] = ["Final:", "End:", "Fin :", "Fine:", "Fim:"]
        , ["Duración:"] = ["Durada:", "Duration:", "Durée :", "Durata:", "Duração:"]
        , ["Archivos procesados:"] = ["Fitxers processats:", "Files processed:", "Fichiers traités :", "File elaborati:", "Ficheiros processados:"]
        , ["Archivo o destino:"] = ["Fitxer o destinació:", "File or destination:", "Fichier ou destination :", "File o destinazione:", "Ficheiro ou destino:"]
        , ["No se encontraron bases disponibles."] = ["No s’han trobat bases disponibles.", "No databases were found.", "Aucune base de données disponible.", "Nessun database disponibile.", "Não foram encontradas bases de dados."]
        , ["No se pudieron cargar las bases."] = ["No s’han pogut carregar les bases.", "Could not load databases.", "Impossible de charger les bases de données.", "Impossibile caricare i database.", "Não foi possível carregar as bases de dados."]
        , ["Pulsa «Cargar bases» para consultar el servidor."] = ["Prem «Carrega les bases» per consultar el servidor.", "Select “Load databases” to query the server.", "Cliquez sur « Charger les bases » pour interroger le serveur.", "Premi «Carica database» per interrogare il server.", "Prima «Carregar bases de dados» para consultar o servidor."]
        , ["Área temporal interna"] = ["Àrea temporal interna", "Internal staging area", "Zone temporaire interne", "Area temporanea interna", "Área temporária interna"]
        , ["Carpeta de destino"] = ["Carpeta de destinació", "Destination folder", "Dossier de destination", "Cartella di destinazione", "Pasta de destino"]
        , ["No se pudo programar"] = ["No s’ha pogut programar", "Could not schedule", "Impossible de planifier", "Impossibile pianificare", "Não foi possível agendar"]
        , ["No se pudo confirmar el acceso al destino"] = ["No s’ha pogut confirmar l’accés a la destinació", "Could not confirm destination access", "Impossible de confirmer l’accès à la destination", "Impossibile confermare l’accesso alla destinazione", "Não foi possível confirmar o acesso ao destino"]
        , ["Guardar de todos modos"] = ["Desa igualment", "Save anyway", "Enregistrer quand même", "Salva comunque", "Guardar mesmo assim"]
        , ["Revisar destino"] = ["Revisa la destinació", "Review destination", "Vérifier la destination", "Controlla la destinazione", "Rever destino"]
        , ["ARCHIVOS Y CARPETAS A INCLUIR (OPCIONAL SI AÑADES UNA BASE DE DATOS)"] = ["FITXERS I CARPETES PER INCLOURE (OPCIONAL SI AFEGEIXES UNA BASE DE DADES)", "FILES AND FOLDERS TO INCLUDE (OPTIONAL IF YOU ADD A DATABASE)", "FICHIERS ET DOSSIERS À INCLURE (FACULTATIF SI VOUS AJOUTEZ UNE BASE DE DONNÉES)", "FILE E CARTELLE DA INCLUDERE (FACOLTATIVO SE AGGIUNGI UN DATABASE)", "FICHEIROS E PASTAS A INCLUIR (OPCIONAL SE ADICIONAR UMA BASE DE DADOS)"]
        , ["AUTENTICACIÓN"] = ["AUTENTICACIÓ", "AUTHENTICATION", "AUTHENTIFICATION", "AUTENTICAZIONE", "AUTENTICAÇÃO"]
        , ["Autenticación de Windows"] = ["Autenticació del Windows", "Windows authentication", "Authentification Windows", "Autenticazione di Windows", "Autenticação do Windows"]
        , ["Archivo local"] = ["Fitxer local", "Local file", "Fichier local", "File locale", "Ficheiro local"]
        , ["Archivos…"] = ["Fitxers…", "Files…", "Fichiers…", "File…", "Ficheiros…"]
        , ["Añadir"] = ["Afegeix", "Add", "Ajouter", "Aggiungi", "Adicionar"]
        , ["Añadir archivos…"] = ["Afegeix fitxers…", "Add files…", "Ajouter des fichiers…", "Aggiungi file…", "Adicionar ficheiros…"]
        , ["Añadir carpeta…"] = ["Afegeix una carpeta…", "Add folder…", "Ajouter un dossier…", "Aggiungi cartella…", "Adicionar pasta…"]
        , ["Borrar"] = ["Suprimeix", "Delete", "Supprimer", "Elimina", "Apagar"]
        , ["Buscar copias en nube…"] = ["Cerca còpies al núvol…", "Browse cloud backups…", "Rechercher des sauvegardes dans le cloud…", "Cerca backup nel cloud…", "Procurar cópias na nuvem…"]
        , ["CARPETA DE COPIAS"] = ["CARPETA DE CÒPIES", "BACKUP FOLDER", "DOSSIER DE SAUVEGARDE", "CARTELLA DI BACKUP", "PASTA DE CÓPIAS"]
        , ["CARPETA LOCAL"] = ["CARPETA LOCAL", "LOCAL FOLDER", "DOSSIER LOCAL", "CARTELLA LOCALE", "PASTA LOCAL"]
        , ["CARPETA LOCAL / ÁREA TEMPORAL"] = ["CARPETA LOCAL / ÀREA TEMPORAL", "LOCAL FOLDER / STAGING AREA", "DOSSIER LOCAL / ZONE TEMPORAIRE", "CARTELLA LOCALE / AREA TEMPORANEA", "PASTA LOCAL / ÁREA TEMPORÁRIA"]
        , ["CLIENT ID DE LA APLICACIÓN"] = ["ID DE CLIENT DE L’APLICACIÓ", "APPLICATION CLIENT ID", "ID CLIENT DE L’APPLICATION", "ID CLIENT DELL’APPLICAZIONE", "ID DE CLIENTE DA APLICAÇÃO"]
        , ["COMPRESIÓN"] = ["COMPRESSIÓ", "COMPRESSION", "COMPRESSION", "COMPRESSIONE", "COMPRESSÃO"]
        , ["CONTRASEÑA"] = ["CONTRASENYA", "PASSWORD", "MOT DE PASSE", "PASSWORD", "PALAVRA-PASSE"]
        , ["CONTRASEÑA DE WINDOWS"] = ["CONTRASENYA DEL WINDOWS", "WINDOWS PASSWORD", "MOT DE PASSE WINDOWS", "PASSWORD DI WINDOWS", "PALAVRA-PASSE DO WINDOWS"]
        , ["COPIAS A CONSERVAR"] = ["CÒPIES A CONSERVAR", "BACKUPS TO KEEP", "SAUVEGARDES À CONSERVER", "BACKUP DA CONSERVARE", "CÓPIAS A MANTER"]
        , ["Las copias de esta tarea se guardan en una subcarpeta con su nombre dentro de cada destino."] = ["Les còpies d’aquesta tasca es desen en una subcarpeta amb el seu nom dins de cada destinació.", "This task's backups are stored in a subfolder named after it within each destination.", "Les sauvegardes de cette tâche sont enregistrées dans un sous-dossier portant son nom dans chaque destination.", "I backup di questa attività vengono salvati in una sottocartella con il suo nome in ogni destinazione.", "As cópias desta tarefa são guardadas numa subpasta com o seu nome em cada destino."]
        , ["CUENTA DE WINDOWS"] = ["COMPTE DEL WINDOWS", "WINDOWS ACCOUNT", "COMPTE WINDOWS", "ACCOUNT WINDOWS", "CONTA DO WINDOWS"]
        , ["Cancelar edición"] = ["Cancel·la l’edició", "Cancel editing", "Annuler la modification", "Annulla modifica", "Cancelar edição"]
        , ["Carga las bases disponibles y selecciona una o varias."] = ["Carrega les bases disponibles i selecciona’n una o més.", "Load the available databases and select one or more.", "Chargez les bases disponibles et sélectionnez-en une ou plusieurs.", "Carica i database disponibili e selezionane uno o più.", "Carregue as bases de dados disponíveis e selecione uma ou várias."]
        , ["Carga las bases y marca las que quieres incluir."] = ["Carrega les bases i marca les que vols incloure.", "Load the databases and select the ones to include.", "Chargez les bases et cochez celles à inclure.", "Carica i database e seleziona quelli da includere.", "Carregue as bases de dados e marque as que pretende incluir."]
        , ["Cargar siguientes 250"] = ["Carrega les 250 següents", "Load next 250", "Charger les 250 suivantes", "Carica i successivi 250", "Carregar os 250 seguintes"]
        , ["Carpeta local de copias"] = ["Carpeta local de còpies", "Local backup folder", "Dossier local de sauvegarde", "Cartella locale dei backup", "Pasta local de cópias"]
        , ["Carpeta…"] = ["Carpeta…", "Folder…", "Dossier…", "Cartella…", "Pasta…"]
        , ["Completa"] = ["Completa", "Full", "Complète", "Completo", "Completa"]
        , ["Completa: guarda todos los archivos del origen. Es la base de las otras modalidades y la más sencilla de restaurar."] = ["Completa: desa tots els fitxers de l’origen. És la base de les altres modalitats i la més senzilla de restaurar.", "Full: saves all source files. It is the basis for the other modes and the easiest to restore.", "Complète : enregistre tous les fichiers source. C’est la base des autres modes et la plus simple à restaurer.", "Completo: salva tutti i file di origine. È la base delle altre modalità e la più semplice da ripristinare.", "Completa: guarda todos os ficheiros da origem. É a base das outras modalidades e a mais simples de restaurar."]
        , ["Configura el disco local o conecta directamente tu cuenta de nube mediante autorización OAuth. Las copias se envían a la API del proveedor; no necesitan una carpeta sincronizada."] = ["Configura el disc local o connecta directament el compte al núvol amb autorització OAuth. Les còpies s’envien a l’API del proveïdor; no necessiten una carpeta sincronitzada.", "Set up a local disk or connect your cloud account directly with OAuth. Backups are sent to the provider API and do not require a synced folder.", "Configurez un disque local ou connectez directement votre compte cloud avec OAuth. Les sauvegardes sont envoyées à l’API du fournisseur et ne nécessitent pas de dossier synchronisé.", "Configura un disco locale o collega direttamente l’account cloud tramite OAuth. I backup vengono inviati all’API del provider e non richiedono una cartella sincronizzata.", "Configure um disco local ou ligue diretamente a sua conta na nuvem através de OAuth. As cópias são enviadas para a API do fornecedor; não precisam de uma pasta sincronizada."]
        , ["Cuenta de Windows"] = ["Compte del Windows", "Windows account", "Compte Windows", "Account Windows", "Conta do Windows"]
        , ["DESTINATARIO"] = ["DESTINATARI", "RECIPIENT", "DESTINATAIRE", "DESTINATARIO", "DESTINATÁRIO"]
        , ["DIRECCIÓN(ES) DE DESTINO"] = ["ADREÇA(ES) DE DESTINACIÓ", "DESTINATION ADDRESS(ES)", "ADRESSE(S) DE DESTINATION", "INDIRIZZO/I DI DESTINAZIONE", "ENDEREÇO(S) DE DESTINO"]
        , ["Desconectar este equipo"] = ["Desconnecta aquest equip", "Disconnect this device", "Déconnecter cet appareil", "Disconnetti questo dispositivo", "Desligar este dispositivo"]
        , ["Desconectar este equipo borra el token local. Para revocar el consentimiento de la cuenta, elimina YBackup desde la configuración de seguridad del proveedor."] = ["Desconnectar aquest equip elimina el token local. Per revocar el consentiment, elimina YBackup de la configuració de seguretat del proveïdor.", "Disconnecting this device deletes the local token. To revoke account consent, remove YBackup in the provider’s security settings.", "La déconnexion de cet appareil supprime le jeton local. Pour révoquer le consentement, supprimez YBackup des paramètres de sécurité du fournisseur.", "Disconnettere questo dispositivo elimina il token locale. Per revocare il consenso, rimuovi YBackup dalle impostazioni di sicurezza del provider.", "Desligar este dispositivo apaga o token local. Para revogar o consentimento, remova o YBackup das definições de segurança do fornecedor."]
        , ["Destinatario(s), separados por coma o punto y coma"] = ["Destinatari(s), separats per coma o punt i coma", "Recipient(s), separated by commas or semicolons", "Destinataire(s), séparés par des virgules ou des points-virgules", "Destinatario/i, separati da virgole o punti e virgola", "Destinatário(s), separados por vírgulas ou ponto e vírgula"]
        , ["Diferencial: guarda los cambios desde la última copia completa. Para restaurar hacen falta la completa y la diferencial elegida."] = ["Diferencial: desa els canvis des de l’última còpia completa. Per restaurar calen la completa i la diferencial triada.", "Differential: saves changes since the last full backup. Restoring requires that full backup and the selected differential.", "Différentielle : enregistre les changements depuis la dernière sauvegarde complète. La restauration nécessite cette sauvegarde et la différentielle choisie.", "Differenziale: salva le modifiche dall’ultimo backup completo. Per il ripristino servono il completo e il differenziale scelto.", "Diferencial: guarda as alterações desde a última cópia completa. Para restaurar, são necessárias a cópia completa e a diferencial escolhida."]
        , ["DÓNDE GUARDAR LA COPIA"] = ["ON DESAR LA CÒPIA", "WHERE TO SAVE THE BACKUP", "OÙ ENREGISTRER LA SAUVEGARDE", "DOVE SALVARE IL BACKUP", "ONDE GUARDAR A CÓPIA"]
        , ["Ej. Backups/YBackup/Pruebas (vacío = carpeta YBackup)"] = ["Ex. Backups/YBackup/Proves (buit = carpeta YBackup)", "e.g. Backups/YBackup/Tests (blank = YBackup folder)", "Ex. Backups/YBackup/Essais (vide = dossier YBackup)", "Es. Backups/YBackup/Prove (vuoto = cartella YBackup)", "Ex.: Backups/YBackup/Testes (vazio = pasta YBackup)"]
        , ["Ej. Documentos del equipo"] = ["Ex. Documents de l’equip", "e.g. Computer documents", "Ex. Documents de l’ordinateur", "Es. Documenti del computer", "Ex.: Documentos do computador"]
        , ["El registro se adjuntará automáticamente."] = ["El registre s’adjuntarà automàticament.", "The log will be attached automatically.", "Le journal sera joint automatiquement.", "Il registro verrà allegato automaticamente.", "O registo será anexado automaticamente."]
        , ["Elige disco local, OneDrive o Google Drive. Este destino se aplica a todos los elementos incluidos en la tarea."] = ["Tria un disc local, OneDrive o Google Drive. Aquesta destinació s’aplica a tots els elements de la tasca.", "Choose a local disk, OneDrive, or Google Drive. This destination applies to all items in the task.", "Choisissez un disque local, OneDrive ou Google Drive. Cette destination s’applique à tous les éléments de la tâche.", "Scegli un disco locale, OneDrive o Google Drive. Questa destinazione si applica a tutti gli elementi dell’attività.", "Escolha um disco local, OneDrive ou Google Drive. Este destino aplica-se a todos os itens da tarefa."]
        , ["Enviar registro"] = ["Envia el registre", "Send log", "Envoyer le journal", "Invia registro", "Enviar registo"]
        , ["Escribe la ruta relativa desde la raíz de tu unidad, por ejemplo Backups/YBackup/Pruebas. Se crearán las carpetas que falten. Si la dejas vacía, se usará YBackup."] = ["Escriu la ruta relativa des de l’arrel de la unitat, per exemple Backups/YBackup/Proves. Es crearan les carpetes que faltin. Si la deixes buida, s’utilitzarà YBackup.", "Enter a path relative to the drive root, for example Backups/YBackup/Tests. Missing folders will be created. If blank, YBackup will be used.", "Saisissez un chemin relatif à la racine du lecteur, par exemple Backups/YBackup/Essais. Les dossiers manquants seront créés. Si le champ est vide, YBackup sera utilisé.", "Inserisci un percorso relativo alla radice dell’unità, ad esempio Backups/YBackup/Prove. Le cartelle mancanti verranno create. Se vuoto, verrà usato YBackup.", "Introduza o caminho relativo à raiz da unidade, por exemplo Backups/YBackup/Testes. As pastas em falta serão criadas. Se ficar vazio, será usada a pasta YBackup."]
        , ["Esta carpeta se aplica a todas las copias que usen este proveedor."] = ["Aquesta carpeta s’aplica a totes les còpies que utilitzin aquest proveïdor.", "This folder applies to all backups using this provider.", "Ce dossier s’applique à toutes les sauvegardes utilisant ce fournisseur.", "Questa cartella si applica a tutti i backup che usano questo provider.", "Esta pasta aplica-se a todas as cópias que utilizem este fornecedor."]
        , ["Exportar seleccionadas…"] = ["Exporta les seleccionades…", "Export selected…", "Exporter la sélection…", "Esporta selezionate…", "Exportar selecionadas…"]
        , ["FORMATO"] = ["FORMAT", "FORMAT", "FORMAT", "FORMATO", "FORMATO"]
        , ["Guardar carpeta de destino"] = ["Desa la carpeta de destinació", "Save destination folder", "Enregistrer le dossier de destination", "Salva cartella di destinazione", "Guardar pasta de destino"]
        , ["IDENTIFICAR UNIDAD"] = ["IDENTIFICAR LA UNITAT", "IDENTIFY DRIVE", "IDENTIFIER LE LECTEUR", "IDENTIFICA UNITÀ", "IDENTIFICAR UNIDADE"]
        , ["Importar tareas…"] = ["Importa tasques…", "Import tasks…", "Importer des tâches…", "Importa attività…", "Importar tarefas…"]
        , ["Incremental: guarda los cambios desde la copia anterior, sea completa o incremental. Para restaurar hacen falta la completa y todas las incrementales posteriores, en orden. Ocupa menos por ejecución, pero depende de conservar la cadena completa."] = ["Incremental: desa els canvis des de la còpia anterior, completa o incremental. Per restaurar calen la completa i totes les incrementals posteriors, en ordre. Ocupa menys per execució, però cal conservar tota la cadena.", "Incremental: saves changes since the previous full or incremental backup. Restoring requires the full backup and every later incremental in order. Each run is smaller, but the complete chain must be kept.", "Incrémentale : enregistre les changements depuis la sauvegarde précédente, complète ou incrémentale. La restauration nécessite la complète et toutes les incrémentales suivantes dans l’ordre. Chaque exécution est plus petite, mais toute la chaîne doit être conservée.", "Incrementale: salva le modifiche dal backup precedente, completo o incrementale. Per ripristinare servono il completo e tutti gli incrementali successivi, in ordine. Ogni esecuzione occupa meno spazio, ma va conservata l’intera catena.", "Incremental: guarda as alterações desde a cópia anterior, completa ou incremental. Para restaurar, são necessárias a completa e todas as incrementais seguintes, por ordem. Cada execução ocupa menos espaço, mas é necessário manter toda a cadeia."]
        , ["Incrementales y diferenciales requieren archivos/carpetas y ZIP. Si falta una copia de la cadena, crea una nueva completa."] = ["Les còpies incrementals i diferencials requereixen fitxers/carpetes i ZIP. Si falta una còpia de la cadena, crea’n una de completa.", "Incremental and differential backups require files/folders and ZIP. If a chain backup is missing, create a new full backup.", "Les sauvegardes incrémentielles et différentielles nécessitent des fichiers/dossiers et ZIP. Si un élément de la chaîne manque, créez une nouvelle sauvegarde complète.", "I backup incrementali e differenziali richiedono file/cartelle e ZIP. Se manca un backup della catena, creane uno completo.", "As cópias incrementais e diferenciais requerem ficheiros/pastas e ZIP. Se faltar uma cópia da cadeia, crie uma nova cópia completa."]
        , ["La contraseña cifra las entradas del ZIP. Guárdala: no puede recuperarse."] = ["La contrasenya xifra les entrades del ZIP. Desa-la: no es pot recuperar.", "The password encrypts ZIP entries. Keep it safe; it cannot be recovered.", "Le mot de passe chiffre les entrées ZIP. Conservez-le : il ne peut pas être récupéré.", "La password cifra le voci ZIP. Conservala: non può essere recuperata.", "A palavra-passe encripta as entradas ZIP. Guarde-a: não pode ser recuperada."]
        , ["La tarea sigue guardada en YBackup, pero Windows no la ejecutará automáticamente. Puedes volver a registrarla."] = ["La tasca continua desada a YBackup, però el Windows no l’executarà automàticament. Pots tornar-la a registrar.", "The task remains saved in YBackup, but Windows will not run it automatically. You can register it again.", "La tâche reste enregistrée dans YBackup, mais Windows ne l’exécutera pas automatiquement. Vous pouvez la réenregistrer.", "L’attività è ancora salvata in YBackup, ma Windows non la eseguirà automaticamente. Puoi registrarla di nuovo.", "A tarefa continua guardada no YBackup, mas o Windows não a executará automaticamente. Pode registá-la novamente."]
        , ["Los archivos se procesarán localmente antes de guardarse en el destino. El original no se modifica."] = ["Els fitxers es processaran localment abans de desar-se a la destinació. L’original no es modifica.", "Files are processed locally before being saved to the destination. The original is not modified.", "Les fichiers sont traités localement avant leur enregistrement à destination. L’original n’est pas modifié.", "I file vengono elaborati localmente prima di essere salvati nella destinazione. L’originale non viene modificato.", "Os ficheiros serão processados localmente antes de serem guardados no destino. O original não é alterado."]
        , ["No se han añadido bases de datos."] = ["No s’han afegit bases de dades.", "No databases have been added.", "Aucune base de données n’a été ajoutée.", "Non sono stati aggiunti database.", "Não foram adicionadas bases de dados."]
        , ["Nombre de la base de destino"] = ["Nom de la base de destinació", "Destination database name", "Nom de la base de destination", "Nome del database di destinazione", "Nome da base de dados de destino"]
        , ["PARÁMETROS DEL SCRIPT (OPCIONAL)"] = ["PARÀMETRES DE L’SCRIPT (OPCIONAL)", "SCRIPT PARAMETERS (OPTIONAL)", "PARAMÈTRES DU SCRIPT (FACULTATIF)", "PARAMETRI SCRIPT (OPZIONALI)", "PARÂMETROS DO SCRIPT (OPCIONAL)"]
        , ["Parámetros (opcional; usa comillas para valores con espacios)"] = ["Paràmetres (opcional; utilitza cometes per als valors amb espais)", "Parameters (optional; use quotes for values with spaces)", "Paramètres (facultatif ; utilisez des guillemets pour les valeurs contenant des espaces)", "Parametri (opzionali; usa le virgolette per i valori con spazi)", "Parâmetros (opcional; use aspas para valores com espaços)"]
        , ["Probando la configuración del servidor SMTP… (máximo 30 segundos)"] = ["S’està provant la configuració del servidor SMTP… (màxim 30 segons)", "Testing SMTP server settings… (up to 30 seconds)", "Test de la configuration du serveur SMTP… (30 secondes maximum)", "Verifica configurazione server SMTP… (massimo 30 secondi)", "A testar a configuração do servidor SMTP… (máximo de 30 segundos)"]
        , ["Quitar seleccionadas"] = ["Suprimeix les seleccionades", "Remove selected", "Supprimer la sélection", "Rimuovi selezionate", "Remover selecionadas"]
        , ["REMITENTE"] = ["REMITENT", "SENDER", "EXPÉDITEUR", "MITTENTE", "REMETENTE"]
        , ["RUTA UNC"] = ["CAMÍ UNC", "UNC PATH", "CHEMIN UNC", "PERCORSO UNC", "CAMINHO UNC"]
        , ["Restaurando la copia…"] = ["S’està restaurant la còpia…", "Restoring backup…", "Restauration de la sauvegarde…", "Ripristino del backup…", "A restaurar a cópia…"]
        , ["Resumen de la copia"] = ["Resum de la còpia", "Backup summary", "Résumé de la sauvegarde", "Riepilogo del backup", "Resumo da cópia"]
        , ["Ruta del script posterior (.ps1, .cmd o .bat)"] = ["Camí de l’script posterior (.ps1, .cmd o .bat)", "Post-script path (.ps1, .cmd, or .bat)", "Chemin du script après sauvegarde (.ps1, .cmd ou .bat)", "Percorso script post-copia (.ps1, .cmd o .bat)", "Caminho do script posterior (.ps1, .cmd ou .bat)"]
        , ["Ruta del script previo (.ps1, .cmd o .bat)"] = ["Camí de l’script previ (.ps1, .cmd o .bat)", "Pre-script path (.ps1, .cmd, or .bat)", "Chemin du script avant sauvegarde (.ps1, .cmd ou .bat)", "Percorso script pre-copia (.ps1, .cmd o .bat)", "Caminho do script prévio (.ps1, .cmd ou .bat)"]
        , ["SECRETO DEL CLIENTE DE ESCRITORIO"] = ["SECRET DEL CLIENT D’ESCRIPTORI", "DESKTOP CLIENT SECRET", "SECRET DU CLIENT DE BUREAU", "SEGRETO CLIENT DESKTOP", "SEGREDO DO CLIENTE DE COMPUTADOR"]
        , ["Selecciona dónde guardar la copia"] = ["Selecciona on desar la còpia", "Choose where to save the backup", "Choisissez où enregistrer la sauvegarde", "Scegli dove salvare il backup", "Selecione onde guardar a cópia"]
        , ["Selecciona una carpeta o archivo"] = ["Selecciona una carpeta o fitxer", "Select a folder or file", "Sélectionnez un dossier ou un fichier", "Seleziona una cartella o un file", "Selecione uma pasta ou ficheiro"]
        , ["Servidor o cadena de conexión"] = ["Servidor o cadena de connexió", "Server or connection string", "Serveur ou chaîne de connexion", "Server o stringa di connessione", "Servidor ou cadeia de ligação"]
        , ["Sin base de datos"] = ["Sense base de dades", "No database", "Aucune base de données", "Nessun database", "Sem base de dados"]
        , ["Tiempo transcurrido: 00:00:00"] = ["Temps transcorregut: 00:00:00", "Elapsed time: 00:00:00", "Temps écoulé : 00:00:00", "Tempo trascorso: 00:00:00", "Tempo decorrido: 00:00:00"]
        , ["Todos los días"] = ["Cada dia", "Every day", "Tous les jours", "Ogni giorno", "Todos os dias"]
        , ["USUARIO"] = ["USUARI", "USERNAME", "UTILISATEUR", "UTENTE", "UTILIZADOR"]
        , ["Usuario SMTP (opcional)"] = ["Usuari SMTP (opcional)", "SMTP username (optional)", "Utilisateur SMTP (facultatif)", "Utente SMTP (opzionale)", "Utilizador SMTP (opcional)"]
        , ["Usuario de SQL Server"] = ["Usuari de SQL Server", "SQL Server username", "Nom d’utilisateur SQL Server", "Utente SQL Server", "Utilizador do SQL Server"]
        , ["Windows conservará la credencial de forma segura para ejecutar esta tarea aunque la cuenta cierre sesión. Cada usuario debe programar sus propias tareas desde su sesión."] = ["El Windows conservarà la credencial de manera segura per executar aquesta tasca encara que el compte tanqui la sessió. Cada usuari ha de programar les seves tasques des de la seva sessió.", "Windows securely stores the credential to run this task even when the account is signed out. Each user must schedule their own tasks from their session.", "Windows conserve les identifiants en sécurité pour exécuter cette tâche même si le compte est déconnecté. Chaque utilisateur doit planifier ses tâches depuis sa session.", "Windows conserva in modo sicuro la credenziale per eseguire l’attività anche quando l’account è disconnesso. Ogni utente deve pianificare le proprie attività dalla propria sessione.", "O Windows guarda a credencial em segurança para executar esta tarefa mesmo que a conta termine sessão. Cada utilizador deve agendar as suas tarefas a partir da respetiva sessão."]
        , ["ALMACENAMIENTO"] = ["EMMAGATZEMATGE", "STORAGE", "STOCKAGE", "ARCHIVIAZIONE", "ARMAZENAMENTO"]
        , ["Almacenamiento conectado"] = ["Emmagatzematge connectat", "Connected storage", "Stockage connecté", "Archiviazione collegata", "Armazenamento ligado"]
        , ["Añade una tarea programada"] = ["Afegeix una tasca programada", "Add a scheduled task", "Ajoutez une tâche planifiée", "Aggiungi un’attività pianificata", "Adicione uma tarefa agendada"]
        , ["Aquí tienes el estado de tus copias de seguridad."] = ["Aquí tens l’estat de les còpies de seguretat.", "Here is the status of your backups.", "Voici l’état de vos sauvegardes.", "Ecco lo stato dei tuoi backup.", "Aqui está o estado das suas cópias de segurança."]
        , ["Cargando estado…"] = ["S’està carregant l’estat…", "Loading status…", "Chargement de l’état…", "Caricamento stato…", "A carregar o estado…"]
        , ["Configura una programación"] = ["Configura una programació", "Set up a schedule", "Configurez une planification", "Configura una pianificazione", "Configure uma agenda"]
        , ["Configurar destinos"] = ["Configura les destinacions", "Configure destinations", "Configurer les destinations", "Configura destinazioni", "Configurar destinos"]
        , ["Contraer menú lateral"] = ["Replega el menú lateral", "Collapse sidebar", "Réduire le volet latéral", "Comprimi barra laterale", "Recolher menu lateral"]
        , ["Cuando ejecutes una copia verás aquí su estado"] = ["Quan executis una còpia, aquí en veuràs l’estat", "Run a backup to see its status here", "L’état apparaîtra ici après une sauvegarde", "Esegui un backup per vederne qui lo stato", "Execute uma cópia para ver aqui o respetivo estado"]
        , ["En destinos configurados"] = ["A les destinacions configurades", "Across configured destinations", "Sur les destinations configurées", "Nelle destinazioni configurate", "Nos destinos configurados"]
        , ["Gestionar"] = ["Gestiona", "Manage", "Gérer", "Gestisci", "Gerir"]
        , ["No configurado"] = ["No configurat", "Not configured", "Non configuré", "Non configurato", "Não configurado"]
        , ["Nueva copia"] = ["Còpia nova", "New backup", "Nouvelle sauvegarde", "Nuovo backup", "Nova cópia"]
        , ["Sin actividad"] = ["Sense activitat", "No activity", "Aucune activité", "Nessuna attività", "Sem atividade"]
        , ["Sin copias registradas"] = ["Sense còpies registrades", "No backups recorded", "Aucune sauvegarde enregistrée", "Nessun backup registrato", "Sem cópias registadas"]
        , ["Sin programación"] = ["Sense programació", "No schedule", "Aucune planification", "Nessuna pianificazione", "Sem agenda"]
        , ["Tus destinos"] = ["Les teves destinacions", "Your destinations", "Vos destinations", "Le tue destinazioni", "Os seus destinos"]
        , ["Ver registro"] = ["Mostra el registre", "View log", "Afficher le journal", "Visualizza registro", "Ver registo"]
        , ["No se pudo abrir la sección"] = ["No s’ha pogut obrir la secció", "Could not open section", "Impossible d’ouvrir la section", "Impossibile aprire la sezione", "Não foi possível abrir a secção"]
        , ["No se pudo abrir «"] = ["No s’ha pogut obrir «", "Could not open “", "Impossible d’ouvrir «", "Impossibile aprire «", "Não foi possível abrir «"]
        , ["Volver al resumen"] = ["Torna al resum", "Back to overview", "Retour à l’aperçu", "Torna al riepilogo", "Voltar ao resumo"]
        , ["Buenas tardes,"] = ["Bona tarda,", "Good afternoon,", "Bon après-midi,", "Buon pomeriggio,", "Boa tarde,"]
        , ["Buenos días,"] = ["Bon dia,", "Good morning,", "Bonjour,", "Buongiorno,", "Bom dia,"]
        , ["Buenas noches,"] = ["Bona nit,", "Good evening,", "Bonsoir,", "Buonasera,", "Boa noite,"]
        , ["COPIAS REGISTRADAS"] = ["CÒPIES REGISTRADES", "BACKUPS RECORDED", "SAUVEGARDES ENREGISTRÉES", "BACKUP REGISTRATI", "CÓPIAS REGISTADAS"]
        , ["PRÓXIMA EJECUCIÓN"] = ["PROPERA EXECUCIÓ", "NEXT RUN", "PROCHAINE EXÉCUTION", "PROSSIMA ESECUZIONE", "PRÓXIMA EXECUÇÃO"]
        , ["ESTADO DEL SISTEMA"] = ["ESTAT DEL SISTEMA", "SYSTEM STATUS", "ÉTAT DU SYSTÈME", "STATO DEL SISTEMA", "ESTADO DO SISTEMA"]
        , ["Actividad reciente"] = ["Activitat recent", "Recent activity", "Activité récente", "Attività recente", "Atividade recente"]
        , ["El estado de tus tareas más recientes"] = ["L’estat de les tasques més recents", "Status of your most recent tasks", "État de vos tâches les plus récentes", "Stato delle attività più recenti", "Estado das tarefas mais recentes"]
        , ["Consejo de seguridad"] = ["Consell de seguretat", "Security tip", "Conseil de sécurité", "Suggerimento di sicurezza", "Dica de segurança"]
        , ["Protege tus copias"] = ["Protegeix les còpies", "Protect your backups", "Protégez vos sauvegardes", "Proteggi i tuoi backup", "Proteja as suas cópias"]
        , ["Activa el cifrado AES-256 para mantener tus archivos privados."] = ["Activa el xifratge AES-256 per mantenir privats els fitxers.", "Enable AES-256 encryption to keep your files private.", "Activez le chiffrement AES-256 pour préserver la confidentialité de vos fichiers.", "Attiva la crittografia AES-256 per mantenere privati i file.", "Ative a encriptação AES-256 para manter os ficheiros privados."]
        , ["Revisar ajustes"] = ["Revisa la configuració", "Review settings", "Vérifier les paramètres", "Controlla impostazioni", "Rever definições"]
        , ["ACTIVA"] = ["ACTIVA", "ACTIVE", "ACTIVE", "ATTIVA", "ATIVA"]
        , ["No hay eventos en el intervalo seleccionado."] = ["No hi ha esdeveniments en l’interval seleccionat.", "No events in the selected range.", "Aucun événement sur la période sélectionnée.", "Nessun evento nell’intervallo selezionato.", "Não há eventos no intervalo selecionado."]
        , ["YBackup — Protección de datos"] = ["YBackup — Protecció de dades", "YBackup — Data Protection", "YBackup — Protection des données", "YBackup — Protezione dei dati", "YBackup — Proteção de dados"]
        , ["PROTECCIÓN DE DATOS"] = ["PROTECCIÓ DE DADES", "DATA PROTECTION", "PROTECTION DES DONNÉES", "PROTEZIONE DEI DATI", "PROTEÇÃO DE DADOS"]
        , ["ESPACIO DE TRABAJO"] = ["ESPAI DE TREBALL", "WORKSPACE", "ESPACE DE TRAVAIL", "AREA DI LAVORO", "ESPAÇO DE TRABALHO"]
        , ["SISTEMA"] = ["SISTEMA", "SYSTEM", "SYSTÈME", "SISTEMA", "SISTEMA"]
        , ["Carpeta no configurada"] = ["Carpeta no configurada", "Folder not configured", "Dossier non configuré", "Cartella non configurata", "Pasta não configurada"]
        , ["No hay tareas activas"] = ["No hi ha tasques actives", "No active tasks", "Aucune tâche active", "Nessuna attività attiva", "Não existem tarefas ativas"]
        , ["Autorizar cuenta"] = ["Autoritza el compte", "Authorize account", "Autoriser le compte", "Autorizza account", "Autorizar conta"]
        , ["Examinar…"] = ["Navega…", "Browse…", "Parcourir…", "Sfoglia…", "Procurar…"]
        , ["IDIOMA"] = ["IDIOMA", "LANGUAGE", "LANGUE", "LINGUA", "IDIOMA"]
        , ["NOMBRE"] = ["NOM", "NAME", "NOM", "NOME", "NOME"]
        , ["No se encontraron bases disponibles con esa conexión."] = ["No s’han trobat bases disponibles amb aquesta connexió.", "No databases were found for this connection.", "Aucune base de données trouvée pour cette connexion.", "Nessun database trovato per questa connessione.", "Não foram encontradas bases de dados para esta ligação."]
        , ["PUERTO"] = ["PORT", "PORT", "PORT", "PORTA", "PORTA"]
        , ["SERVIDOR"] = ["SERVIDOR", "SERVER", "SERVEUR", "SERVER", "SERVIDOR"]
        , ["CADENA DE CONEXIÓN"] = ["CADENA DE CONNEXIÓ", "CONNECTION STRING", "CHAÎNE DE CONNEXION", "STRINGA DI CONNESSIONE", "CADEIA DE LIGAÇÃO"]
        , ["Usar cadena de conexión"] = ["Utilitza la cadena de connexió", "Use connection string", "Utiliser une chaîne de connexion", "Usa stringa di connessione", "Usar cadeia de ligação"]
        , ["Revisa la cadena de conexión antes de pasar a los campos."] = ["Revisa la cadena de connexió abans de passar als camps.", "Check the connection string before switching to fields.", "Vérifiez la chaîne de connexion avant de passer aux champs.", "Controlla la stringa di connessione prima di passare ai campi.", "Verifique a cadeia de ligação antes de passar para os campos."]
        , ["Servidor\\Instancia"] = ["Servidor\\Instància", "Server\\Instance", "Serveur\\Instance", "Server\\Istanza", "Servidor\\Instância"]
        , ["Indica la cadena de conexión."] = ["Indica la cadena de connexió.", "Enter the connection string.", "Saisissez la chaîne de connexion.", "Inserisci la stringa di connessione.", "Introduza a cadeia de ligação."]
        , ["Indica el servidor."] = ["Indica el servidor.", "Enter the server.", "Indiquez le serveur.", "Indica il server.", "Indique o servidor."]
        , ["Indica el usuario."] = ["Indica l’usuari.", "Enter the username.", "Indiquez le nom d’utilisateur.", "Indica il nome utente.", "Indique o utilizador."]
        , ["El puerto debe estar entre 1 y 65535."] = ["El port ha d’estar entre 1 i 65535.", "The port must be between 1 and 65535.", "Le port doit être compris entre 1 et 65535.", "La porta deve essere compresa tra 1 e 65535.", "A porta tem de estar entre 1 e 65535."]
        , ["Pega aquí el Client ID OAuth"] = ["Enganxa aquí el Client ID OAuth", "Paste the OAuth client ID here", "Collez ici l’identifiant client OAuth", "Incolla qui il Client ID OAuth", "Cole aqui o Client ID OAuth"]
        , ["Selecciona un motor para ver los requisitos."] = ["Selecciona un motor per veure’n els requisits.", "Select an engine to view its requirements.", "Sélectionnez un moteur pour afficher ses prérequis.", "Seleziona un motore per visualizzare i requisiti.", "Selecione um motor para ver os requisitos."]
        , ["Lun"] = ["Dl", "Mon", "Lun", "Lun", "Seg"]
        , ["Mar"] = ["Dt", "Tue", "Mar", "Mar", "Ter"]
        , ["Mié"] = ["Dc", "Wed", "Mer", "Mer", "Qua"]
        , ["Jue"] = ["Dj", "Thu", "Jeu", "Gio", "Qui"]
        , ["Vie"] = ["Dv", "Fri", "Ven", "Ven", "Sex"]
        , ["Sáb"] = ["Ds", "Sat", "Sam", "Sab", "Sáb"]
        , ["Dom"] = ["Dg", "Sun", "Dim", "Dom", "Dom"]
        , ["BASES DE DATOS (PUEDES MARCAR VARIAS)"] = ["BASES DE DADES (EN POTS MARCAR DIVERSES)", "DATABASES (SELECT MULTIPLE)", "BASES DE DONNÉES (SÉLECTION MULTIPLE)", "DATABASE (SELEZIONE MULTIPLA)", "BASES DE DADOS (PODE MARCAR VÁRIAS)"]
        , ["Servidor\\Instancia o cadena de conexión"] = ["Servidor\\Instància o cadena de connexió", "Server\\Instance or connection string", "Serveur\\Instance ou chaîne de connexion", "Server\\Istanza o stringa di connessione", "Servidor\\Instância ou cadeia de ligação"]
        , ["Activa AES-256 para introducir una contraseña"] = ["Activa AES-256 per introduir una contrasenya", "Enable AES-256 to enter a password", "Activez AES-256 pour saisir un mot de passe", "Attiva AES-256 per inserire una password", "Ative o AES-256 para introduzir uma palavra-passe"]
        , ["Listo para empezar."] = ["A punt per començar.", "Ready to start.", "Prêt à démarrer.", "Pronto per iniziare.", "Pronto para começar."]
        , ["Interfaz"] = ["Interfície", "Interface", "Interface", "Interfaccia", "Interface"]
        , ["Error"] = ["Error", "Error", "Erreur", "Errore", "Erro"]
        , ["Información"] = ["Informació", "Information", "Information", "Informazioni", "Informação"]
        , ["CONFIRMACIÓN"] = ["CONFIRMACIÓ", "CONFIRMATION", "CONFIRMATION", "CONFERMA", "CONFIRMAÇÃO"]
        , ["Consulta los detalles de cada copia, restauración y tarea."] = ["Consulta els detalls de cada còpia, restauració i tasca.", "View details for each backup, restore, and task.", "Consultez les détails de chaque sauvegarde, restauration et tâche.", "Consulta i dettagli di ogni backup, ripristino e attività.", "Consulte os detalhes de cada cópia, restauro e tarefa."]
        , ["Recupera una copia anterior de tus archivos o bases de datos."] = ["Recupera una còpia anterior dels fitxers o de les bases de dades.", "Restore an earlier backup of your files or databases.", "Restaurez une sauvegarde précédente de vos fichiers ou bases de données.", "Ripristina una copia precedente dei file o dei database.", "Recupere uma cópia anterior dos seus ficheiros ou bases de dados."]
        , ["Selecciona un ZIP o un archivo .backup"] = ["Selecciona un ZIP o un fitxer .backup", "Select a ZIP or .backup file", "Sélectionnez un ZIP ou un fichier .backup", "Seleziona un file ZIP o .backup", "Selecione um ZIP ou ficheiro .backup"]
        , ["Selecciona una carpeta o fichero de recuperación"] = ["Selecciona una carpeta o fitxer de recuperació", "Select a restore folder or file", "Sélectionnez un dossier ou fichier de restauration", "Seleziona una cartella o un file di ripristino", "Selecione uma pasta ou ficheiro de restauro"]
        , ["Selecciona una copia…"] = ["Selecciona una còpia…", "Select a backup…", "Sélectionnez une sauvegarde…", "Seleziona una copia…", "Selecione uma cópia…"]
        , ["Recupera ahora"] = ["Recupera ara", "Restore now", "Restaurer maintenant", "Ripristina ora", "Restaurar agora"]
        , ["Selecciona una copia para ver sus opciones de recuperación."] = ["Selecciona una còpia per veure les opcions de recuperació.", "Select a backup to view its restore options.", "Sélectionnez une sauvegarde pour afficher ses options de restauration.", "Seleziona una copia per visualizzare le opzioni di ripristino.", "Selecione uma cópia para ver as opções de restauro."]
        , ["Recupera archivos y bases de datos desde copias locales o en la nube."] = ["Recupera fitxers i bases de dades des de còpies locals o al núvol.", "Restore files and databases from local or cloud backups.", "Restaurez des fichiers et des bases de données depuis des sauvegardes locales ou cloud.", "Ripristina file e database da copie locali o nel cloud.", "Recupere ficheiros e bases de dados de cópias locais ou na nuvem."]
        , ["Crea y administra tareas independientes, cada una con su propia configuración."] = ["Crea i administra tasques independents, cadascuna amb la seva configuració.", "Create and manage independent tasks, each with its own settings.", "Créez et gérez des tâches indépendantes, chacune avec ses propres paramètres.", "Crea e gestisci attività indipendenti, ognuna con la propria configurazione.", "Crie e gira tarefas independentes, cada uma com a sua própria configuração."]
        , ["Programar"] = ["Programa", "Schedule", "Planifier", "Pianifica", "Agendar"]
        , ["Explicación de los tipos de copia"] = ["Explicació dels tipus de còpia", "Backup types explained", "Explication des types de sauvegarde", "Spiegazione dei tipi di backup", "Explicação dos tipos de cópia"]
        , ["Consulta el estado de las copias, tareas y restauraciones."] = ["Consulta l'estat de les còpies, tasques i restauracions.", "Check the status of backups, tasks, and restores.", "Consultez l’état des sauvegardes, tâches et restaurations.", "Controlla lo stato di backup, attività e ripristini.", "Consulte o estado das cópias, tarefas e restauros."]
        , ["Revisa el registro"] = ["Revisa el registre", "Review the log", "Consulter le journal", "Controlla il registro", "Consulte o registo"]
        , ["Todo en orden"] = ["Tot en ordre", "Everything is in order", "Tout est en ordre", "Tutto in ordine", "Tudo em ordem"]
        , ["Hoy"] = ["Avui", "Today", "Aujourd’hui", "Oggi", "Hoje"]
        , ["Mañana"] = ["Demà", "Tomorrow", "Demain", "Domani", "Amanhã"]
        , ["Añade archivos o carpetas, o selecciona al menos una base de datos."] = ["Afegeix fitxers o carpetes, o selecciona com a mínim una base de dades.", "Add files or folders, or select at least one database.", "Ajoutez des fichiers ou dossiers, ou sélectionnez au moins une base de données.", "Aggiungi file o cartelle oppure seleziona almeno un database.", "Adicione ficheiros ou pastas, ou selecione pelo menos uma base de dados."]
        , ["BASE DE DATOS (PUEDES MARCAR VARIAS)"] = ["BASE DE DADES (EN POTS MARCAR DIVERSES)", "DATABASE (YOU CAN SELECT MULTIPLE)", "BASE DE DONNÉES (SÉLECTION MULTIPLE)", "DATABASE (SELEZIONE MULTIPLA)", "BASE DE DADOS (PODE MARCAR VÁRIAS)"]
        , ["Autenticación de SQL Server"] = ["Autenticació de SQL Server", "SQL Server authentication", "Authentification SQL Server", "Autenticazione SQL Server", "Autenticação do SQL Server"]
        , ["Contraseña de SQL Server"] = ["Contrasenya de SQL Server", "SQL Server password", "Mot de passe SQL Server", "Password SQL Server", "Palavra-passe do SQL Server"]
        , ["TIPO DE COPIA"] = ["TIPUS DE CÒPIA", "BACKUP TYPE", "TYPE DE SAUVEGARDE", "TIPO DI BACKUP", "TIPO DE CÓPIA"]
        , ["Diferencial"] = ["Diferencial", "Differential", "Différentielle", "Differenziale", "Diferencial"]
        , ["Incremental"] = ["Incremental", "Incremental", "Incrémentielle", "Incrementale", "Incremental"]
        , ["Contraseña (mínimo 8 caracteres)"] = ["Contrasenya (mínim 8 caràcters)", "Password (at least 8 characters)", "Mot de passe (8 caractères minimum)", "Password (almeno 8 caratteri)", "Palavra-passe (mínimo de 8 caracteres)"]
        , ["Configuración del servidor SMTP"] = ["Configuració del servidor SMTP", "SMTP server settings", "Configuration du serveur SMTP", "Configurazione del server SMTP", "Configuração do servidor SMTP"]
        , ["SCRIPT ANTES DE LA COPIA"] = ["SCRIPT ABANS DE LA CÒPIA", "PRE-BACKUP SCRIPT", "SCRIPT AVANT LA SAUVEGARDE", "SCRIPT PRIMA DEL BACKUP", "SCRIPT ANTES DA CÓPIA"]
        , ["SCRIPT DESPUÉS DE LA COPIA"] = ["SCRIPT DESPRÉS DE LA CÒPIA", "POST-BACKUP SCRIPT", "SCRIPT APRÈS LA SAUVEGARDE", "SCRIPT DOPO IL BACKUP", "SCRIPT DEPOIS DA CÓPIA"]
        , ["Enviar resumen por correo al finalizar"] = ["Envia un resum per correu en acabar", "Email a summary when finished", "Envoyer un résumé par e-mail à la fin", "Invia un riepilogo via e-mail al termine", "Enviar um resumo por e-mail no final"]
        , ["Borrar todos los registros"] = ["Esborra tots els registres", "Delete all entries", "Supprimer toutes les entrées", "Elimina tutte le voci", "Apagar todos os registos"]
        , ["Selecciona una copia para restaurar."] = ["Selecciona una còpia per restaurar.", "Select a backup to restore.", "Sélectionnez une sauvegarde à restaurer.", "Seleziona una copia da ripristinare.", "Selecione uma cópia para restaurar."]
        , ["Selecciona una copia local de la lista."] = ["Selecciona una còpia local de la llista.", "Select a local backup from the list.", "Sélectionnez une sauvegarde locale dans la liste.", "Seleziona una copia locale dall’elenco.", "Selecione uma cópia local da lista."]
        , ["Selecciona una copia de la nube con el botón siguiente"] = ["Selecciona una còpia del núvol amb el botó següent", "Select a cloud backup using the button below", "Sélectionnez une sauvegarde cloud avec le bouton ci-dessous", "Seleziona una copia nel cloud con il pulsante seguente", "Selecione uma cópia na nuvem com o botão seguinte"]
        , ["Actualizar lista"] = ["Actualitza la llista", "Refresh list", "Actualiser la liste", "Aggiorna elenco", "Atualizar lista"]
        , ["Restauración cancelada."] = ["Restauració cancel·lada.", "Restore cancelled.", "Restauration annulée.", "Ripristino annullato.", "Restauro cancelado."]
        , ["Cancelando la restauración…"] = ["S'està cancel·lant la restauració…", "Cancelling restore…", "Annulation de la restauration…", "Annullamento del ripristino…", "A cancelar o restauro…"]
        , ["Continuar restauración"] = ["Continua la restauració", "Continue restore", "Continuer la restauration", "Continua il ripristino", "Continuar restauro"]
        , ["Conectando y cargando bases…"] = ["S'està connectant i carregant les bases…", "Connecting and loading databases…", "Connexion et chargement des bases…", "Connessione e caricamento dei database…", "A ligar e a carregar as bases de dados…"]
        , ["Creando la copia…"] = ["S'està creant la còpia…", "Creating backup…", "Création de la sauvegarde…", "Creazione del backup…", "A criar a cópia…"]
        , ["Restaurando…"] = ["S'està restaurant…", "Restoring…", "Restauration…", "Ripristino…", "A restaurar…"]
        , ["Indica el servidor o la cadena de conexión."] = ["Indica el servidor o la cadena de connexió.", "Enter the server or connection string.", "Indiquez le serveur ou la chaîne de connexion.", "Indica il server o la stringa di connessione.", "Indique o servidor ou a cadeia de ligação."]
        , ["Guardar cambios"] = ["Desa els canvis", "Save changes", "Enregistrer les modifications", "Salva modifiche", "Guardar alterações"]
        , ["Examinar archivo…"] = ["Navega pel fitxer…", "Browse for file…", "Parcourir le fichier…", "Sfoglia file…", "Procurar ficheiro…"]
        , ["Completa estos campos antes de crear la tarea:\\n• "] = ["Completa aquests camps abans de crear la tasca:\\n• ", "Complete these fields before creating the task:\\n• ", "Complétez ces champs avant de créer la tâche :\\n• ", "Completa questi campi prima di creare l’attività:\\n• ", "Preencha estes campos antes de criar a tarefa:\\n• "]
        , ["No se pudo validar la copia. Comprueba la contraseña ZIP y vuelve a seleccionarla."] = ["No s'ha pogut validar la còpia. Comprova la contrasenya ZIP i torna-la a seleccionar.", "The backup could not be validated. Check the ZIP password and select it again.", "Impossible de valider la sauvegarde. Vérifiez le mot de passe ZIP et sélectionnez-la à nouveau.", "Impossibile convalidare la copia. Controlla la password ZIP e selezionala di nuovo.", "Não foi possível validar a cópia. Verifique a palavra-passe ZIP e selecione-a novamente."]
        , ["Días:"] = ["Dies:", "Days:", "Jours :", "Giorni:", "Dias:"]
        , ["Horas"] = ["Hores", "Hours", "Heures", "Ore", "Horas"]
        , ["Minutos"] = ["Minuts", "Minutes", "Minutes", "Minuti", "Minutos"]
        , ["servidor/instancia"] = ["servidor/instància", "server/instance", "serveur/instance", "server/istanza", "servidor/instância"]
        , ["Copias de seguridad del Puesto1"] = ["Còpies de seguretat del Puesto1", "Puesto1 backups", "Sauvegardes de Puesto1", "Backup di Puesto1", "Cópias de segurança do Puesto1"]
        , ["Cada semana"] = ["Cada setmana", "Every week", "Chaque semaine", "Ogni settimana", "Todas as semanas"]
        , ["Cada mes"] = ["Cada mes", "Every month", "Chaque mois", "Ogni mese", "Todos os meses"]
        , ["Autenticación SQL Server"] = ["Autenticació SQL Server", "SQL Server authentication", "Authentification SQL Server", "Autenticazione SQL Server", "Autenticação do SQL Server"]
        , ["Usuario SQL Server"] = ["Usuari SQL Server", "SQL Server username", "Identifiant SQL Server", "Utente SQL Server", "Utilizador do SQL Server"]
        , ["Contraseña SQL Server"] = ["Contrasenya SQL Server", "SQL Server password", "Mot de passe SQL Server", "Password SQL Server", "Palavra-passe do SQL Server"]
        , ["Contraseña de Windows"] = ["Contrasenya del Windows", "Windows password", "Mot de passe Windows", "Password di Windows", "Palavra-passe do Windows"]
        , ["Ayuda de YBackup"] = ["Ajuda del YBackup", "YBackup help", "Aide de YBackup", "Guida di YBackup", "Ajuda do YBackup"]
        , ["Vista previa de la ayuda"] = ["Previsualització de l’ajuda", "Help preview", "Aperçu de l’aide", "Anteprima della guida", "Pré-visualização da ajuda"]
        , ["Elegir impresora…"] = ["Tria una impressora…", "Choose printer…", "Choisir une imprimante…", "Scegli stampante…", "Escolher impressora…"]
        , ["Imprimir directamente"] = ["Imprimeix directament", "Print directly", "Imprimer directement", "Stampa direttamente", "Imprimir diretamente"]
        , ["Generando PDF de la ayuda — YBackup"] = ["S’està generant el PDF de l’ajuda — YBackup", "Generating help PDF — YBackup", "Génération du PDF d’aide — YBackup", "Creazione del PDF della guida — YBackup", "A gerar o PDF da ajuda — YBackup"]
        , ["Archivo de copia"] = ["Fitxer de còpia", "Backup file", "Fichier de sauvegarde", "File di backup", "Ficheiro de cópia"]
        , ["Configura el cliente para exportar bases de datos MySQL / MariaDB. Si la ruta no existe o está vacía, se usará el incluido con YBackup."] = ["Configura el client per exportar bases de dades MySQL / MariaDB. Si la ruta no existeix o és buida, s’utilitzarà el client inclòs amb YBackup.", "Choose the client used to export MySQL / MariaDB databases. If the path does not exist or is empty, YBackup uses its bundled client.", "Choisissez le client utilisé pour exporter les bases MySQL / MariaDB. Si le chemin n’existe pas ou est vide, YBackup utilise son client intégré.", "Scegli il client usato per esportare database MySQL / MariaDB. Se il percorso non esiste o è vuoto, YBackup usa il client incluso.", "Escolha o cliente usado para exportar bases de dados MySQL / MariaDB. Se o caminho não existir ou estiver vazio, o YBackup usa o cliente incluído."]
        , ["CLIENTE DE EXPORTACIÓN (OPCIONAL)"] = ["CLIENT D’EXPORTACIÓ (OPCIONAL)", "EXPORT CLIENT (OPTIONAL)", "CLIENT D’EXPORT (FACULTATIF)", "CLIENT DI ESPORTAZIONE (OPZIONALE)", "CLIENTE DE EXPORTAÇÃO (OPCIONAL)"]
        , ["Ruta de mysqldump.exe o mariadb-dump.exe"] = ["Ruta de mysqldump.exe o mariadb-dump.exe", "Path to mysqldump.exe or mariadb-dump.exe", "Chemin de mysqldump.exe ou mariadb-dump.exe", "Percorso di mysqldump.exe o mariadb-dump.exe", "Caminho de mysqldump.exe ou mariadb-dump.exe"]
        , ["Guardar cliente MySQL"] = ["Desa el client MySQL", "Save MySQL client", "Enregistrer le client MySQL", "Salva client MySQL", "Guardar cliente MySQL"]
        , ["TIPO DE RUTA"] = ["TIPUS DE CAMÍ", "PATH TYPE", "TYPE DE CHEMIN", "TIPO DI PERCORSO", "TIPO DE CAMINHO"]
        , ["RUTA LOCAL"] = ["CAMÍ LOCAL", "LOCAL PATH", "CHEMIN LOCAL", "PERCORSO LOCALE", "CAMINHO LOCAL"]
        , ["Ruta local (equipo con SQL Server)"] = ["Camí local (equip amb SQL Server)", "Local path (computer running SQL Server)", "Chemin local (ordinateur avec SQL Server)", "Percorso locale (computer con SQL Server)", "Caminho local (computador com SQL Server)"]
        , ["Ruta UNC (recurso compartido)"] = ["Camí UNC (recurs compartit)", "UNC path (shared folder)", "Chemin UNC (dossier partagé)", "Percorso UNC (cartella condivisa)", "Caminho UNC (pasta partilhada)"]
        , ["Carpeta temporal de SQL Server"] = ["Carpeta temporal de SQL Server", "SQL Server temporary folder", "Dossier temporaire SQL Server", "Cartella temporanea SQL Server", "Pasta temporária do SQL Server"]
        , ["SQL Server guarda aquí el archivo .bak temporal antes de que YBackup lo procese."] = ["SQL Server desa aquí el fitxer .bak temporal abans que YBackup el processi.", "SQL Server stores the temporary .bak file here before YBackup processes it.", "SQL Server enregistre ici le fichier .bak temporaire avant que YBackup ne le traite.", "SQL Server salva qui il file .bak temporaneo prima che YBackup lo elabori.", "O SQL Server guarda aqui o ficheiro .bak temporário antes de o YBackup o processar."]
        , ["Ayuda sobre el área temporal de SQL Server"] = ["Ajuda sobre l’àrea temporal de SQL Server", "Help about the SQL Server staging folder", "Aide sur le dossier temporaire SQL Server", "Guida sulla cartella temporanea SQL Server", "Ajuda sobre a pasta temporária do SQL Server"]
        , ["Ayuda: área temporal de SQL Server"] = ["Ajuda: àrea temporal de SQL Server", "Help: SQL Server staging folder", "Aide : dossier temporaire SQL Server", "Guida: cartella temporanea SQL Server", "Ajuda: pasta temporária do SQL Server"]
        , ["Cuando el destino final es una unidad en la nube, SQL Server crea aquí el archivo .bak y YBackup lo empaqueta antes de subirlo. Esta carpeta temporal es distinta de la carpeta de destino. Para destinos locales, el archivo .bak se escribe directamente en el destino."] = ["Quan el destí final és una unitat al núvol, SQL Server crea aquí el fitxer .bak i YBackup l’empaqueta abans de pujar-lo. Aquesta carpeta temporal és diferent de la carpeta de destinació. Per als destins locals, el fitxer .bak s’escriu directament al destí.", "When the final destination is cloud storage, SQL Server creates the .bak file here and YBackup packages it before uploading. This temporary folder is separate from the destination folder. For local destinations, the .bak file is written directly to the destination.", "Lorsque la destination finale est un espace cloud, SQL Server crée ici le fichier .bak et YBackup le compresse avant l’envoi. Ce dossier temporaire est distinct du dossier de destination. Pour une destination locale, le fichier .bak est écrit directement dans celle-ci.", "Quando la destinazione finale è un'unità cloud, SQL Server crea qui il file .bak e YBackup lo comprime prima del caricamento. Questa cartella temporanea è distinta da quella di destinazione. Per le destinazioni locali, il file .bak viene scritto direttamente nella destinazione.", "Quando o destino final é uma unidade na nuvem, o SQL Server cria aqui o ficheiro .bak e o YBackup empacota-o antes do envio. Esta pasta temporária é diferente da pasta de destino. Nos destinos locais, o ficheiro .bak é escrito diretamente no destino."]
        , ["Ruta local"] = ["Camí local", "Local path", "Chemin local", "Percorso locale", "Caminho local"]
        , ["Úsala si SQL Server está instalado en este mismo equipo."] = ["Fes-la servir si el SQL Server està instal·lat en aquest mateix equip.", "Use it when SQL Server is installed on this computer.", "Utilisez-le si SQL Server est installé sur cet ordinateur.", "Usala se SQL Server è installato su questo computer.", "Use-a se o SQL Server estiver instalado neste computador."]
        , ["Ejemplo: C:\\Temp\\SQL. SQL Server escribe en el disco local del equipo donde se ejecuta el servicio. Concede permiso de modificación a la identidad del servicio SQL Server y a la cuenta de Windows que ejecuta YBackup."] = ["Exemple: C:\\Temp\\SQL. SQL Server escriu al disc local de l’equip on s’executa el servei. Concedeix permís de modificació a la identitat del servei SQL Server i al compte de Windows que executa YBackup.", "Example: C:\\Temp\\SQL. SQL Server writes to the local disk of the computer running its service. Grant Modify permission to the SQL Server service identity and to the Windows account running YBackup.", "Exemple : C:\\Temp\\SQL. SQL Server écrit sur le disque local de l’ordinateur qui exécute son service. Accordez l’autorisation Modification à l’identité du service SQL Server et au compte Windows qui exécute YBackup.", "Esempio: C:\\Temp\\SQL. SQL Server scrive sul disco locale del computer che esegue il servizio. Concedi l’autorizzazione Modifica all’identità del servizio SQL Server e all’account Windows che esegue YBackup.", "Exemplo: C:\\Temp\\SQL. O SQL Server grava no disco local do computador onde o serviço é executado. Conceda permissão de Modificação à identidade do serviço SQL Server e à conta Windows que executa o YBackup."]
        , ["Ruta UNC"] = ["Camí UNC", "UNC path", "Chemin UNC", "Percorso UNC", "Caminho UNC"]
        , ["Úsala si SQL Server está en otro equipo o si necesitas una carpeta compartida."] = ["Fes-la servir si el SQL Server és en un altre equip o necessites una carpeta compartida.", "Use it when SQL Server runs on another computer or you need a shared folder.", "Utilisez-le si SQL Server se trouve sur un autre ordinateur ou si vous avez besoin d’un dossier partagé.", "Usala se SQL Server è su un altro computer o se serve una cartella condivisa.", "Use-a se o SQL Server estiver noutro computador ou precisar de uma pasta partilhada."]
        , ["Ejemplo: \\\\servidor\\recurso\\YBackup. La identidad del servicio SQL Server necesita permiso de escritura en el recurso compartido y en Seguridad (NTFS). La cuenta que ejecuta YBackup también necesita acceso para leer y limpiar los archivos temporales. Las unidades de red asignadas, como Z:, no suelen estar disponibles para los servicios."] = ["Exemple: \\\\servidor\\recurs\\YBackup. La identitat del servei SQL Server necessita permís d’escriptura al recurs compartit i a Seguretat (NTFS). El compte que executa YBackup també necessita accés per llegir i netejar els fitxers temporals. Les unitats de xarxa assignades, com ara Z:, normalment no estan disponibles per als serveis.", "Example: \\\\server\\share\\YBackup. The SQL Server service identity needs write permission on both the share and its Security (NTFS) permissions. The account running YBackup also needs access to read and clean up temporary files. Mapped drives such as Z: are usually unavailable to services.", "Exemple : \\\\serveur\\partage\\YBackup. L’identité du service SQL Server doit pouvoir écrire dans le partage et dans ses autorisations de sécurité (NTFS). Le compte qui exécute YBackup doit aussi pouvoir lire et supprimer les fichiers temporaires. Les lecteurs réseau mappés, comme Z:, ne sont généralement pas accessibles aux services.", "Esempio: \\\\server\\condivisione\\YBackup. L’identità del servizio SQL Server deve poter scrivere nella condivisione e nelle autorizzazioni di sicurezza (NTFS). Anche l’account che esegue YBackup deve poter leggere e cancellare i file temporanei. Le unità di rete mappate, come Z:, di solito non sono disponibili per i servizi.", "Exemplo: \\\\servidor\\partilha\\YBackup. A identidade do serviço SQL Server precisa de permissão de escrita na partilha e em Segurança (NTFS). A conta que executa o YBackup também precisa de acesso para ler e limpar os ficheiros temporários. Unidades de rede mapeadas, como Z:, normalmente não estão disponíveis para serviços."]
        , ["Si eliges una ruta local, el servidor SQL debe ser este equipo. Si el servidor es remoto, elige UNC y usa una ruta que el servicio de SQL Server pueda alcanzar."] = ["Si tries un camí local, el servidor SQL ha de ser aquest equip. Si és remot, tria UNC i fes servir un camí accessible per al servei SQL Server.", "A local path only works when SQL Server is on this computer. For a remote server, choose UNC and use a path the SQL Server service can access.", "Un chemin local ne fonctionne que si SQL Server est sur cet ordinateur. Pour un serveur distant, choisissez UNC et un chemin accessible au service SQL Server.", "Un percorso locale funziona solo se SQL Server è su questo computer. Per un server remoto, scegli UNC e un percorso accessibile al servizio SQL Server.", "Um caminho local só funciona se o SQL Server estiver neste computador. Para um servidor remoto, escolha UNC e um caminho acessível ao serviço SQL Server."]
        , ["Indica una carpeta temporal."] = ["Indica una carpeta temporal.", "Enter a staging folder.", "Indiquez un dossier temporaire.", "Indica una cartella temporanea.", "Indique uma pasta temporária."]
        , ["La ruta UNC debe empezar por \\\\. Ejemplo: \\\\servidor\\recurso\\YBackup."] = ["El camí UNC ha de començar per \\\\. Exemple: \\\\servidor\\recurs\\YBackup.", "A UNC path must start with \\\\. Example: \\\\server\\share\\YBackup.", "Un chemin UNC doit commencer par \\\\. Exemple : \\\\serveur\\partage\\YBackup.", "Un percorso UNC deve iniziare con \\\\. Esempio: \\\\server\\condivisione\\YBackup.", "Um caminho UNC tem de começar por \\\\. Exemplo: \\\\servidor\\partilha\\YBackup."]
        , ["La ruta local debe ser una carpeta de disco, por ejemplo C:\\Temp\\SQL, no una ruta UNC."] = ["El camí local ha de ser una carpeta del disc, per exemple C:\\Temp\\SQL, no un camí UNC.", "The local path must be a disk folder, such as C:\\Temp\\SQL, not a UNC path.", "Le chemin local doit être un dossier sur un disque, par exemple C:\\Temp\\SQL, et non un chemin UNC.", "Il percorso locale deve essere una cartella su disco, ad esempio C:\\Temp\\SQL, non un percorso UNC.", "O caminho local tem de ser uma pasta num disco, como C:\\Temp\\SQL, não um caminho UNC."]
        , ["La ruta temporal local solo sirve si SQL Server está en este equipo. Este servidor parece remoto; cambia el tipo de ruta a UNC en Ajustes."] = ["El camí temporal local només serveix si SQL Server és en aquest equip. Aquest servidor sembla remot; canvia el tipus de camí a UNC a Configuració.", "A local staging path only works if SQL Server is on this computer. This server appears remote; change the path type to UNC in Settings.", "Un chemin temporaire local ne fonctionne que si SQL Server est sur cet ordinateur. Ce serveur semble distant ; choisissez UNC dans les paramètres.", "Un percorso temporaneo locale funziona solo se SQL Server è su questo computer. Questo server sembra remoto; cambia il tipo di percorso in UNC nelle Impostazioni.", "Um caminho temporário local só funciona se o SQL Server estiver neste computador. Este servidor parece remoto; altere o tipo de caminho para UNC nas Definições."]
        , ["El tipo de ruta temporal de SQL Server no coincide con la ruta guardada. Revísalo en Ajustes."] = ["El tipus de camí temporal de SQL Server no coincideix amb el camí desat. Revisa-ho a Configuració.", "The SQL Server staging path type does not match the saved path. Check Settings.", "Le type de chemin temporaire SQL Server ne correspond pas au chemin enregistré. Vérifiez les paramètres.", "Il tipo di percorso temporaneo SQL Server non corrisponde al percorso salvato. Controlla le Impostazioni.", "O tipo de caminho temporário do SQL Server não corresponde ao caminho guardado. Verifique as Definições."]
        , ["La carpeta temporal no está accesible desde este equipo: {0}. Comprueba que exista y que la cuenta de Windows que ejecuta YBackup tenga acceso."] = ["La carpeta temporal no és accessible des d’aquest equip: {0}. Comprova que existeixi i que el compte de Windows que executa YBackup hi tingui accés.", "The staging folder is not accessible from this computer: {0}. Check that it exists and that the Windows account running YBackup can access it.", "Le dossier temporaire n’est pas accessible depuis cet ordinateur : {0}. Vérifiez qu’il existe et que le compte Windows qui exécute YBackup y a accès.", "La cartella temporanea non è accessibile da questo computer: {0}. Verifica che esista e che l’account Windows che esegue YBackup possa accedervi.", "A pasta temporária não está acessível neste computador: {0}. Confirme que existe e que a conta Windows que executa o YBackup lhe pode aceder."]
        , ["En la instancia predeterminada, la identidad suele ser NT SERVICE\\MSSQLSERVER; comprueba el nombre real en SQL Server Configuration Manager o con la consulta sys.dm_server_services."] = ["A la instància predeterminada, la identitat sol ser NT SERVICE\\MSSQLSERVER; comprova el nom real al SQL Server Configuration Manager o amb la consulta sys.dm_server_services.", "For the default instance, the identity is usually NT SERVICE\\MSSQLSERVER; confirm the actual name in SQL Server Configuration Manager or with the sys.dm_server_services query.", "Pour l’instance par défaut, l’identité est généralement NT SERVICE\\MSSQLSERVER ; vérifiez son nom dans SQL Server Configuration Manager ou avec la requête sys.dm_server_services.", "Per l’istanza predefinita, l’identità è di solito NT SERVICE\\MSSQLSERVER; verifica il nome effettivo in SQL Server Configuration Manager o con la query sys.dm_server_services.", "Na instância predefinida, a identidade costuma ser NT SERVICE\\MSSQLSERVER; confirme o nome no SQL Server Configuration Manager ou com a consulta sys.dm_server_services."]
        , ["Si usa una cuenta virtual, en la red el servicio puede identificarse con la cuenta del equipo, como DOMINIO\\EQUIPO$. Comprueba la identidad exacta antes de conceder permisos."] = ["Si fa servir un compte virtual, a la xarxa el servei es pot identificar amb el compte de l’equip, com ara DOMINI\\EQUIP$. Comprova la identitat exacta abans de concedir permisos.", "With a virtual account, the service may identify itself on the network as the computer account, such as DOMAIN\\COMPUTER$. Confirm the exact identity before granting permissions.", "Avec un compte virtuel, le service peut s’identifier sur le réseau avec le compte de l’ordinateur, par exemple DOMAINE\\ORDINATEUR$. Vérifiez l’identité exacte avant d’accorder des autorisations.", "Con un account virtuale, il servizio può identificarsi in rete con l’account del computer, ad esempio DOMINIO\\COMPUTER$. Verifica l’identità esatta prima di concedere autorizzazioni.", "Com uma conta virtual, o serviço pode identificar-se na rede com a conta do computador, como DOMÍNIO\\COMPUTADOR$. Confirme a identidade exata antes de conceder permissões."]
        , ["Para subir una copia SQL Server a la nube, configura primero una carpeta temporal local o UNC en Ajustes. El servicio SQL Server necesita permiso de escritura y la cuenta que ejecuta YBackup necesita acceso para empaquetar el archivo."] = ["Per pujar una còpia SQL Server al núvol, configura primer una carpeta temporal local o UNC a Configuració. El servei SQL Server necessita permís d’escriptura i el compte que executa YBackup hi ha de poder accedir per empaquetar el fitxer.", "To upload a SQL Server backup to the cloud, first configure a local or UNC staging folder in Settings. The SQL Server service needs write permission, and the account running YBackup needs access to package the file.", "Pour envoyer une sauvegarde SQL Server vers le cloud, configurez d’abord un dossier temporaire local ou UNC dans les paramètres. Le service SQL Server doit pouvoir écrire et le compte qui exécute YBackup doit pouvoir accéder au fichier pour le compresser.", "Per caricare un backup SQL Server sul cloud, configura prima una cartella temporanea locale o UNC nelle Impostazioni. Il servizio SQL Server deve poter scrivere e l’account che esegue YBackup deve poter accedere al file per comprimerlo.", "Para enviar uma cópia SQL Server para a nuvem, configure primeiro uma pasta temporária local ou UNC nas Definições. O serviço SQL Server precisa de permissão de escrita e a conta que executa o YBackup precisa de acesso para empacotar o ficheiro."]
    };
}
