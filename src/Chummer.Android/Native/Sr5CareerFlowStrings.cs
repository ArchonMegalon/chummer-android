using System.Globalization;
using System.Resources;

namespace Chummer.Android.Native;

/// <summary>
/// Resource-backed product copy for the typed SR5 Career transaction flows.
/// The English source phrase is also the stable resource key so callers can
/// localize presentation-owned copy without translating Core-projected names,
/// blockers, IDs, digests, or receipt values.
/// </summary>
public static class Sr5CareerFlowStrings
{
    private static readonly ResourceManager Resources = new(
        "Chummer.Android.Resources.Localization.Sr5CareerFlowStrings",
        typeof(Sr5CareerFlowStrings).Assembly);

    public static string Text(string englishSource)
        => Text(englishSource, CultureInfo.CurrentUICulture);

    public static string Text(string englishSource, CultureInfo culture)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(englishSource);
        ArgumentNullException.ThrowIfNull(culture);
        if (LocalPlayProjectionText(englishSource, culture) is { } projectionText) return projectionText;
        if (BeforeRunGearText(englishSource, culture) is { } gearText) return gearText;
        try
        {
            // ResGen folds key case. Stand-alone labels have separate translations
            // from lower-case fragments, including grammatical gender in Spanish.
            string key = englishSource switch
            {
                "None" or "Unavailable" or "Stable" => "Standalone." + englishSource,
                "Not stable" => "Standalone.NotStable",
                "rounds" => "Inline.Rounds",
                "Learn a knowledge skill" => "Action.LearnKnowledgeSkill",
                _ => englishSource
            };
            return Resources.GetString(key, culture) is { Length: > 0 } value
                ? value
                : englishSource;
        }
        catch (MissingManifestResourceException)
        {
            return englishSource;
        }
    }

    // Fixed projection diagnostics only; never translate external failure text.
    private static string? LocalPlayProjectionText(string source, CultureInfo culture)
    {
        (string German, string Spanish)? text = source switch
        {
            "The original direct cast was not applied. No damage or drain was applied. Choose Reload current local play to continue." => ("Der ursprüngliche direkte Zauber wurde nicht angewendet. Es wurde weder Schaden noch Entzug angewendet. Wähle Aktuellen Spielstand neu laden, um fortzufahren.", "El lanzamiento directo original no se aplicó. No se aplicaron daño ni drenaje. Elige Volver a cargar la partida actual para continuar."),
            "The original condition change was not applied. Your condition tracks were not changed. Choose Reload current local play to continue." => ("Die ursprüngliche Zustandsänderung wurde nicht angewendet. Deine Zustandsmonitore wurden nicht verändert. Wähle Aktuellen Spielstand neu laden, um fortzufahren.", "El cambio de condición original no se aplicó. Tus monitores de condición no cambiaron. Elige Volver a cargar la partida actual para continuar."),
            "Runner ownership could not be verified. Reopen this runner from the roster before reviewing Edge. No action was sent." => ("Der Besitzer des Runners konnte nicht bestätigt werden. Öffne diesen Runner erneut aus der Liste, bevor du Edge prüfst. Es wurde keine Aktion gesendet.", "No se pudo verificar el propietario del runner. Vuelve a abrir este runner desde la lista antes de revisar Edge. No se envió ninguna acción."),
            "The runner's saved rules and current Play authority do not match. Open Career and check the selected rules, then reopen Local play. History was not replaced." => ("Die gespeicherten Regeln des Runners passen nicht zur aktuellen Spielgrundlage. Öffne Karriere, prüfe die ausgewählten Regeln und öffne dann Lokales Spiel erneut. Der Verlauf wurde nicht ersetzt.", "Las reglas guardadas del runner no coinciden con la autoridad actual de juego. Abre Carrera, comprueba las reglas seleccionadas y vuelve a abrir Juego local. No se sustituyó el historial."),
            "Preparing the runner's saved rules exceeded its review window. Choose Reload current local play for a new rules check, then review Edge again. No action was sent." => ("Das Vorbereiten der gespeicherten Regeln hat das Prüfzeitfenster überschritten. Wähle Aktuelles lokales Spiel neu laden für eine neue Regelprüfung und prüfe danach Edge erneut. Es wurde keine Aktion gesendet.", "La preparación de las reglas guardadas superó el plazo de revisión. Elige Recargar juego local actual para comprobar las reglas de nuevo y después revisa Edge. No se envió ninguna acción."),
            "Saving the runner's rule sources needs recovery. Open Career to reconcile the saved source state before reopening Local play. No Edge request was sent." => ("Das Speichern der Regelquellen muss wiederhergestellt werden. Öffne Karriere, um den gespeicherten Quellenstand abzugleichen, bevor du Lokales Spiel erneut öffnest. Es wurde keine Edge-Anfrage gesendet.", "Es necesario recuperar el guardado de las fuentes de reglas. Abre Carrera para conciliar las fuentes guardadas antes de volver a abrir Juego local. No se envió ninguna solicitud de Edge."),
            "The saved runner changed while its rule sources were being prepared. Reopen the runner from the roster, then review current Local play. No action was sent." => ("Der gespeicherte Runner hat sich beim Vorbereiten seiner Regelquellen geändert. Öffne ihn erneut aus der Liste und prüfe dann das aktuelle lokale Spiel. Es wurde keine Aktion gesendet.", "El runner guardado cambió mientras se preparaban sus fuentes de reglas. Vuelve a abrirlo desde la lista y revisa el juego local actual. No se envió ninguna acción."),
            "The runner's source review was interrupted. Reopen the runner from the roster, then start a new Local play review. No action was sent." => ("Die Quellenprüfung des Runners wurde unterbrochen. Öffne ihn erneut aus der Liste und starte eine neue Prüfung im lokalen Spiel. Es wurde keine Aktion gesendet.", "Se interrumpió la revisión de las fuentes del runner. Vuelve a abrirlo desde la lista e inicia una nueva revisión de Juego local. No se envió ninguna acción."),
            "The runner's saved rule sources could not be verified. Open Career and check its saved rules before reopening Local play. No action was sent." => ("Die gespeicherten Regelquellen des Runners konnten nicht bestätigt werden. Öffne Karriere und prüfe die gespeicherten Regeln, bevor du Lokales Spiel erneut öffnest. Es wurde keine Aktion gesendet.", "No se pudieron verificar las fuentes de reglas guardadas del runner. Abre Carrera y comprueba sus reglas guardadas antes de volver a abrir Juego local. No se envió ninguna acción."),
            "Local play needs a verified saved Career runner. Open Career, finish or recover the pending save, then reopen Local play. No action was sent." => ("Lokales Spiel benötigt einen bestätigten, gespeicherten Karriere-Runner. Öffne Karriere, schließe den ausstehenden Speichervorgang ab oder stelle ihn wieder her und öffne Lokales Spiel erneut. Es wurde keine Aktion gesendet.", "Juego local necesita un runner de Carrera guardado y verificado. Abre Carrera, completa o recupera el guardado pendiente y vuelve a abrir Juego local. No se envió ninguna acción."),
            "A saved Play request needs recovery. Recover the original request before reviewing another action." => ("Eine gespeicherte Spielanfrage muss wiederhergestellt werden. Stelle die ursprüngliche Anfrage wieder her, bevor du eine weitere Aktion prüfst.", "Una solicitud de juego guardada necesita recuperación. Recupera la solicitud original antes de revisar otra acción."),
            "Local play storage is busy or unavailable. When the current load finishes, choose Reload current local play. Recover any saved original request before another action." => ("Der lokale Spielspeicher ist belegt oder nicht verfügbar. Wähle nach dem aktuellen Ladevorgang Aktuelles lokales Spiel neu laden. Stelle gespeicherte ursprüngliche Anfragen vor einer weiteren Aktion wieder her.", "El almacenamiento de Juego local está ocupado o no disponible. Cuando termine la carga actual, elige Recargar juego local actual. Recupera cualquier solicitud original guardada antes de otra acción."),
            "Local play history could not be verified. Reopen the runner and recover its saved original request before reviewing Edge. History was not replaced." => ("Der lokale Spielverlauf konnte nicht bestätigt werden. Öffne den Runner erneut und stelle seine gespeicherte ursprüngliche Anfrage wieder her, bevor du Edge prüfst. Der Verlauf wurde nicht ersetzt.", "No se pudo verificar el historial de Juego local. Vuelve a abrir el runner y recupera su solicitud original guardada antes de revisar Edge. No se sustituyó el historial."),
            "Saved Physical or Stun damage is missing. In Windows, review and save both damage tracks on the original runner, then export it again and import the new file here. Other Career tools remain available where supported. No action was sent." => ("Gespeicherte Werte für körperlichen Schaden oder Betäubungsschaden fehlen. Prüfe und speichere in Windows beide Schadensleisten des ursprünglichen Runners. Exportiere ihn danach erneut und importiere die neue Datei hier. Andere Karrierefunktionen bleiben verfügbar, soweit sie unterstützt werden. Es wurde keine Aktion gesendet.", "Faltan valores guardados de daño físico o de aturdimiento. En Windows, revisa y guarda ambos monitores de daño del runner original. Después, expórtalo de nuevo e importa aquí el nuevo archivo. Las demás herramientas de Carrera siguen disponibles donde sean compatibles. No se envió ninguna acción."),
            "Core could not validate the runner's Play sources. Open Career and check its saved rules before reopening Local play. No action was sent." => ("Core konnte die Spielquellen des Runners nicht prüfen. Öffne Karriere und prüfe die gespeicherten Regeln, bevor du Lokales Spiel erneut öffnest. Es wurde keine Aktion gesendet.", "Core no pudo validar las fuentes de juego del runner. Abre Carrera y comprueba sus reglas guardadas antes de volver a abrir Juego local. No se envió ninguna acción."),
            "Core could not verify current Local play. Reopen the runner and review its saved rules and history before choosing another action. No action was sent." => ("Core konnte das aktuelle lokale Spiel nicht bestätigen. Öffne den Runner erneut und prüfe seine gespeicherten Regeln und den Verlauf, bevor du eine weitere Aktion wählst. Es wurde keine Aktion gesendet.", "Core no pudo verificar el juego local actual. Vuelve a abrir el runner y revisa sus reglas guardadas y su historial antes de elegir otra acción. No se envió ninguna acción."),
            "Edge review stopped because the saved Play projection could not be verified. Follow the reason below, then choose Spend 1 Edge again. No Edge was spent." => ("Die Edge-Prüfung wurde gestoppt, weil der gespeicherte Spielstand nicht bestätigt werden konnte. Beachte den Grund unten und wähle danach erneut 1 Edge ausgeben. Es wurde kein Edge ausgegeben.", "La revisión de Edge se detuvo porque no se pudo verificar la proyección guardada de juego. Sigue las indicaciones del motivo que aparece abajo y vuelve a elegir Gastar 1 Edge. No se gastó Edge."),
            "The runner's saved damage and Play condition sources could not be verified. Open Career and review saved Physical and Stun damage before reopening Local play. No action was sent." => ("Der gespeicherte Schaden und die Zustandsquellen des Runners konnten nicht bestätigt werden. Öffne Karriere und prüfe den gespeicherten körperlichen und geistigen Schaden, bevor du Lokales Spiel erneut öffnest. Es wurde keine Aktion gesendet.", "No se pudieron verificar el daño guardado y las fuentes de condición del runner. Abre Carrera y revisa el daño físico y de aturdimiento guardado antes de volver a abrir Juego local. No se envió ninguna acción."),
            "Learned Spellcasting and positive source-derived Magic are required." => ("Zum Zaubern brauchst du die Fertigkeit Spruchzauberei und mindestens 1 Punkt Magie.", "Para lanzar hechizos necesitas la habilidad Lanzamiento de hechizos y al menos 1 punto de Magia."),
            "Sustained effects updated." => ("Aufrechterhaltene Zauber aktualisiert.", "Hechizos sostenidos actualizados."),
            "Sustained effects updated. Reload Play to see your active spells." => ("Aufrechterhaltene Zauber aktualisiert. Lade die Spielansicht neu, um deine aktiven Zauber zu sehen.", "Hechizos sostenidos actualizados. Vuelve a cargar la vista de juego para ver tus hechizos activos."),
            _ => null
        };
        return culture.TwoLetterISOLanguageName switch
        {
            "de" => text?.German,
            "es" => text?.Spanish,
            _ => null
        };
    }

    // Keep the phone loading states together for the supported phone languages.
    private static string? BeforeRunGearText(string englishSource, CultureInfo culture)
    {
        (string? German, string? Spanish) text = englishSource switch
        {
            "{0} · Copy {1} of {2}" => ("{0} · Exemplar {1} von {2}", "{0} · Copia {1} de {2}"),
            "Still working. {0} s elapsed." => ("Noch in Arbeit. {0} s vergangen.", "Sigue en curso. Han pasado {0} s."),
            "You can leave this preview. Edge is only spent after confirmation." => ("Du kannst diese Vorschau verlassen. Edge wird erst nach Bestätigung ausgegeben.", "Puedes salir de esta vista previa. Edge solo se gasta tras confirmar."),
            "Edge review queued. Confirm later to spend Edge; cancel or leave without spending it." => ("Edge-Prüfung vorgemerkt. Bestätige später, um Edge auszugeben; Abbrechen oder Verlassen verbraucht kein Edge.", "Revisión de Edge pendiente. Confirma después para gastar Edge; cancelar o salir no lo gasta."),
            "Checking saved actions…" => ("Gespeicherte Aktionen werden geprüft…", "Comprobando acciones guardadas…"),
            "Recovery options could not be loaded. Choose Reload saved recovery to continue." =>
                ("Genesungsoptionen konnten nicht geladen werden. Wähle Gespeicherte Genesung neu laden, um fortzufahren.",
                 "No se pudieron cargar las opciones de recuperación. Elige Recargar recuperación guardada para continuar."),
            "Choose Reload saved recovery to check the original result. Do not repeat the action." =>
                ("Wähle Gespeicherte Genesung neu laden, um das ursprüngliche Ergebnis zu prüfen. Wiederhole die Aktion nicht.",
                 "Elige Recargar recuperación guardada para comprobar el resultado original. No repitas la acción."),
            "Reading runner rules…" => ("Runner-Regeln werden gelesen…", "Leyendo reglas del runner…"),
            "Checking runner readiness…" => ("Runner-Bereitschaft wird geprüft…", "Comprobando disponibilidad del runner…"),
            "Preparing runner actions…" => ("Runner-Aktionen werden vorbereitet…", "Preparando acciones del runner…"),
            "Save runner and reload" => ("Runner speichern und neu laden", "Guardar runner y recargar"),
            "Saving runner…" => ("Runner wird gespeichert…", "Guardando runner…"),
            "Runner saved on this device." => ("Runner auf diesem Gerät gespeichert.", "Runner guardado en este dispositivo."),
            "Save could not be verified here. Return to the runner to review or recover the save before trying again." =>
                ("Speicherung hier nicht bestätigt. Kehre zum Runner zurück, um die Speicherung vor einem erneuten Versuch zu prüfen oder wiederherzustellen.",
                 "No se pudo verificar el guardado aquí. Vuelve al runner para revisar o recuperar el guardado antes de intentarlo de nuevo."),
            "Return to the runner to resolve its pending operation or changed account before saving." =>
                ("Kehre zum Runner zurück und kläre vor dem Speichern den ausstehenden Vorgang oder den Kontowechsel.",
                 "Vuelve al runner para resolver la operación pendiente o el cambio de cuenta antes de guardar."),
            "Loading owned gear." => ("Ausrüstung wird geladen.", "Cargando equipo."),
            "Refreshing owned gear." => ("Ausrüstung wird aktualisiert.", "Actualizando equipo."),
            "Choose an item from the updated gear list." => ("Wähle einen Gegenstand aus der aktualisierten Ausrüstungsliste.",
                "Elige un objeto de la lista de equipo actualizada."),
            "Your equipment changed. Choose the weapon again to review this swap." =>
                ("Deine Ausrüstung hat sich geändert. Wähle die Waffe erneut aus, um den Tausch zu prüfen.",
                 "Tu equipo ha cambiado. Vuelve a elegir el arma para revisar el intercambio."),
            "Loading armor." => ("Panzerung wird geladen.", "Cargando armadura."),
            "Refreshing armor." => ("Panzerung wird aktualisiert.", "Actualizando armadura."),
            "Gear could not be loaded. Try again." => ("Ausrüstung konnte nicht geladen werden. Erneut versuchen.",
                "No se pudo cargar el equipo. Inténtalo de nuevo."),
            "No gear is available to equip for this runner." => ("Für diesen Runner ist keine Ausrüstung verfügbar.",
                "Este runner no tiene equipo disponible."),
            "The runner or account changed. Return to Before the run and reopen gear." =>
                ("Runner oder Konto geändert. Zurück zu Vor dem Run und Ausrüstung erneut öffnen.",
                 "El runner o la cuenta ha cambiado. Vuelve a Antes de la misión y abre el equipo de nuevo."),
            _ => (null, null)
        };
        return culture.TwoLetterISOLanguageName switch
        {
            "de" => text.German,
            "es" => text.Spanish,
            _ => null
        };
    }

    public static string Format(string englishTemplate, params object?[] arguments)
        => string.Format(
            CultureInfo.CurrentUICulture,
            Text(englishTemplate, CultureInfo.CurrentUICulture),
            arguments);

    public static string Format(
        CultureInfo culture,
        string englishTemplate,
        params object?[] arguments)
        => string.Format(culture, Text(englishTemplate, culture), arguments);
}
