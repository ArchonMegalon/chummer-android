using System.Globalization;

namespace Chummer.Android.Native;

internal static class Sr5QuickActionsText
{
    public static string Text(string source, CultureInfo? culture = null)
    {
        (string de, string es)? translated = source switch
        {
            "Favorites" => ("Favoriten", "Favoritos"),
            "Roll favorites with current pools or review other Play actions. Use After Run to save ammunition and wounds to the runner." => ("Würfle Favoriten mit aktuellen Pools oder prüfe weitere Spielaktionen. Speichere Munition und Wunden über Nach dem Run beim Runner.", "Tira los favoritos con las reservas actuales o revisa otras acciones de Juego. Usa Después de la misión para guardar la munición y las heridas del runner."),
            "Perception" => ("Wahrnehmung", "Percepción"),
            "Primary weapon" => ("Hauptwaffe", "Arma principal"),
            "Choose primary weapon" => ("Hauptwaffe auswählen", "Elegir arma principal"),
            "Manage favorites" => ("Favoriten verwalten", "Gestionar favoritos"),
            "Loading equipment…" => ("Ausrüstung wird geladen…", "Cargando equipo…"),
            "Checking dice pool…" => ("Würfelpool wird geprüft…", "Comprobando la reserva de dados…"),
            "Checking dice pool… {0} s" => ("Würfelpool wird geprüft… {0} s", "Comprobando la reserva de dados… {0} s"),
            "Equipment could not be loaded. Try again." => ("Ausrüstung konnte nicht geladen werden. Versuche es erneut.", "No se pudo cargar el equipo. Vuelve a intentarlo."),
            "Show equipped weapons" => ("Ausgerüstete Waffen anzeigen", "Mostrar armas equipadas"),
            "Loading equipped weapons…" => ("Ausgerüstete Waffen werden geladen…", "Cargando armas equipadas…"),
            "Equipment could not be loaded. Tap Show equipped weapons to try again." =>
                ("Ausrüstung konnte nicht geladen werden. Tippe auf „Ausgerüstete Waffen anzeigen“, um es erneut zu versuchen.",
                 "No se pudo cargar el equipo. Pulsa «Mostrar armas equipadas» para volver a intentarlo."),
            "Equipped weapons have not been loaded. Tap Show equipped weapons." =>
                ("Die ausgerüsteten Waffen wurden noch nicht geladen. Tippe auf „Ausgerüstete Waffen anzeigen“.",
                 "Aún no se han cargado las armas equipadas. Pulsa «Mostrar armas equipadas»."),
            "No equipped weapons available." => ("Keine Waffen ausgerüstet.", "No hay armas equipadas."),
            "Done" => ("Fertig", "Listo"),
            "Pin {0}" => ("{0} anheften", "Fijar {0}"),
            "Unpin {0}" => ("{0} lösen", "Desfijar {0}"),
            "Roll {0} · {1} dice" => ("{0} würfeln · {1} Würfel", "Tirar {0} · {1} dados"),
            "{0} · {1} dice" => ("{0} · {1} Würfel", "{0} · {1} dados"),
            "{0} · pool unavailable" => ("{0} · Pool nicht verfügbar", "{0} · reserva no disponible"),
            "Why {0}?" => ("Warum {0}?", "¿Por qué {0}?"),
            "Close" => ("Schließen", "Cerrar"),
            "No favorites yet. Pin Perception or choose an equipped primary weapon." => ("Noch keine Favoriten. Hefte Wahrnehmung an oder wähle eine ausgerüstete Hauptwaffe.", "Aún no hay favoritos. Fija Percepción o elige un arma principal equipada."),
            "Rolls do not spend ammunition or Edge and do not apply damage." => ("Würfe verbrauchen weder Munition noch Edge und verursachen keinen Schaden.", "Las tiradas no gastan munición ni Edge y no aplican daño."),
            "Current rules are unavailable. Reload Play." => ("Aktuelle Regeln sind nicht verfügbar. Lade Spiel neu.", "Las reglas actuales no están disponibles. Recarga Juego."),
            "This runner cannot act in the current condition." => ("Dieser Runner kann in seinem aktuellen Zustand nicht handeln.", "Este runner no puede actuar en su estado actual."),
            "The saved Perception action is unavailable. Choose it again after reloading." => ("Die gespeicherte Wahrnehmungsaktion ist nicht verfügbar. Wähle sie nach dem Neuladen erneut.", "La acción de Percepción guardada no está disponible. Elígela de nuevo después de recargar."),
            "The current rules cannot resolve this test." => ("Die aktuellen Regeln können diese Probe nicht auflösen.", "Las reglas actuales no pueden resolver esta prueba."),
            "Choose your primary weapon." => ("Wähle deine Hauptwaffe.", "Elige tu arma principal."),
            "The selected weapon is no longer equipped or available. Choose a primary weapon." => ("Die gewählte Waffe ist nicht mehr ausgerüstet oder verfügbar. Wähle eine Hauptwaffe.", "El arma seleccionada ya no está equipada o disponible. Elige un arma principal."),
            "A current attack pool is unavailable for this weapon." => ("Für diese Waffe ist kein aktueller Angriffspool verfügbar.", "No hay una reserva de ataque actual disponible para esta arma."),
            "The current pool is unknown." => ("Der aktuelle Pool ist unbekannt.", "La reserva actual es desconocida."),
            "The current pool is zero. Use the advanced dice and Edge flow." => ("Der aktuelle Pool ist null. Nutze den erweiterten Würfel- und Edge-Ablauf.", "La reserva actual es cero. Usa el flujo avanzado de dados y Edge."),
            "This pool needs the advanced dice flow." => ("Dieser Pool benötigt den erweiterten Würfelablauf.", "Esta reserva requiere el flujo avanzado de dados."),
            "Favorites could not be read or saved on this device." => ("Favoriten konnten auf diesem Gerät nicht gelesen oder gespeichert werden.", "No se pudieron leer o guardar los favoritos en este dispositivo."),
            "The runner or rules changed. Reload Play before rolling." => ("Runner oder Regeln haben sich geändert. Lade Spiel vor dem Würfeln neu.", "El runner o las reglas cambiaron. Recarga Juego antes de tirar."),
            "Unavailable" => ("Nicht verfügbar", "No disponible"),
            "Pool source: {0}." => ("Poolgrundlage: {0}.", "Base de la reserva: {0}."),
            "Pool source: {0} attack." => ("Poolgrundlage: Angriff mit {0}.", "Base de la reserva: ataque con {0}."),
            "Effective skill rating: {0}; attribute {1}: {2}." => ("Effektive Fertigkeitsstufe: {0}; Attribut {1}: {2}.", "Nivel efectivo de habilidad: {0}; atributo {1}: {2}."),
            "Skill rating and attribute contributions are unavailable for this weapon test." => ("Fertigkeitsstufe und Attributsbeitrag sind für diese Waffenprobe nicht verfügbar.", "El nivel de habilidad y la contribución del atributo no están disponibles para esta prueba de arma."),
            "Pool source attribution is unavailable for this action." => ("Die Poolgrundlage ist für diese Aktion nicht aufgeschlüsselt.", "La base de la reserva no está desglosada para esta acción."),
            "Attack pool before wounds and sustaining: {0} dice (includes weapon focus)." => ("Angriffspool vor Wunden und Aufrechterhaltung: {0} Würfel (Waffenfokus enthalten).", "Reserva de ataque antes de heridas y mantenimiento: {0} dados (incluye el foco de arma)."),
            "Attack pool before wounds, sustaining, range and specialization: {0} dice." => ("Angriffspool vor Wunden, Aufrechterhaltung, Reichweite und Spezialisierung: {0} Würfel.", "Reserva de ataque antes de heridas, mantenimiento, alcance y especialización: {0} dados."),
            "Specialization attribution is unavailable for this weapon test." => ("Der Spezialisierungsbeitrag ist für diese Waffenprobe nicht aufgeschlüsselt.", "La contribución de la especialización no está desglosada para esta prueba de arma."),
            "No specialization is applied to this ordinary Perception pool. Applicability needs a separate review." => ("Dieser gewöhnliche Wahrnehmungspool enthält keine Spezialisierung. Ob eine passt, muss gesondert geprüft werden.", "Esta reserva ordinaria de Percepción no incluye ninguna especialización. Su aplicabilidad requiere una revisión aparte."),
            "Applicable specialization bonus: {0} dice (already included)." => ("Bonus der passenden Spezialisierung: {0} Würfel (bereits enthalten).", "Bonificación de la especialización aplicable: {0} dados (ya incluida)."),
            "Range modifier: {0} (already included)." => ("Reichweitenmodifikator: {0} (bereits enthalten).", "Modificador de alcance: {0} (ya incluido)."),
            "Wound modifier attribution is unavailable for this action." => ("Der Wundmodifikator ist für diese Aktion nicht aufgeschlüsselt.", "El modificador por heridas no está desglosado para esta acción."),
            "Sustaining modifier attribution is unavailable for this action." => ("Der Aufrechterhaltungsmodifikator ist für diese Aktion nicht aufgeschlüsselt.", "El modificador por mantenimiento no está desglosado para esta acción."),
            "Amendment attribution is unavailable: this action does not identify which amendments affected its pool or by how much." => ("Der Einfluss von Regeländerungen ist nicht aufgeschlüsselt: Diese Aktion zeigt nicht, welche Regeländerungen ihren Pool um wie viel beeinflusst haben.", "La contribución de las enmiendas no está disponible: esta acción no identifica cuáles afectaron a su reserva ni en qué medida."),
            "Use the displayed total; do not add these contributions again. Limits and damage are handled separately." => ("Nutze den angezeigten Gesamtwert; addiere diese Beiträge nicht erneut. Limits und Schaden werden getrennt behandelt.", "Usa el total mostrado; no vuelvas a sumar estas contribuciones. Los límites y el daño se gestionan por separado."),
            "Pool source, specialization, wounds and amendment attribution are unavailable until this action has a current pool." => ("Poolgrundlage, Spezialisierung, Wunden und Regeländerungen sind erst aufschlüsselbar, wenn für diese Aktion ein aktueller Pool vorliegt.", "La base de la reserva, la especialización, las heridas y las enmiendas no se pueden desglosar hasta que esta acción tenga una reserva actual."),
            "Current wound modifier: {0} (already included)." => ("Aktueller Wundmodifikator: {0} (bereits enthalten).", "Modificador actual por heridas: {0} (ya incluido)."),
            "Current sustaining modifier: {0} (already included)." => ("Aktueller Aufrechterhaltungsmodifikator: {0} (bereits enthalten).", "Modificador actual por mantenimiento: {0} (ya incluido)."),
            "Weapon focus dice: {0} (already included)." => ("Waffenfokuswürfel: {0} (bereits enthalten).", "Dados del foco de arma: {0} (ya incluidos)."),
            "Only source-backed ordinary melee pools are currently available here. Other weapon tests need additional rules support." => ("Hier sind derzeit nur regelgestützte gewöhnliche Nahkampfpools verfügbar. Andere Waffenproben benötigen zusätzliche Regelunterstützung.", "Aquí solo están disponibles las reservas de combate cuerpo a cuerpo ordinarias verificadas por las reglas. Las demás pruebas de armas necesitan soporte adicional."),
            "Fire mode" => ("Feuermodus", "Modo de disparo"),
            "Range band" => ("Reichweitenbereich", "Banda de alcance"),
            "Applicable specialization" => ("Passende Spezialisierung", "Especialización aplicable"),
            "None" => ("Keine", "Ninguna"),
            "short" => ("Kurz", "Corto"),
            "medium" => ("Mittel", "Medio"),
            "long" => ("Weit", "Largo"),
            "extreme" => ("Extrem", "Extremo"),
            "{0} · up to {1} m · modifier {2}" => ("{0} · bis {1} m · Modifikator {2}", "{0} · hasta {1} m · modificador {2}"),
            "Minimum range: {0} m." => ("Mindestreichweite: {0} m.", "Alcance mínimo: {0} m."),
            "No prior recoil" => ("Kein vorheriger Rückstoß", "Sin retroceso previo"),
            "No ammunition test or range modifiers" => ("Keine Munitionsmodifikatoren für Probe oder Reichweite", "Sin modificadores de munición a la prueba ni al alcance"),
            "No other situational modifiers" => ("Keine weiteren situativen Modifikatoren", "Sin otros modificadores de situación"),
            "Review an ordinary single shot. These declarations do not confirm loaded ammunition." => ("Prüfe einen gewöhnlichen Einzelschuss. Diese Angaben bestätigen keine geladene Munition.", "Revisa un disparo ordinario de una sola bala. Estas declaraciones no confirman que haya munición cargada."),
            "The ranged attack context changed. Review the weapon and shot inputs again." => ("Der Kontext des Fernkampfangriffs hat sich geändert. Prüfe Waffe und Schussangaben erneut.", "El contexto del ataque a distancia cambió. Revisa de nuevo el arma y las opciones del disparo."),
            "Fire mode: {0}; range: {1}; specialization: {2}." => ("Feuermodus: {0}; Reichweite: {1}; Spezialisierung: {2}.", "Modo de disparo: {0}; alcance: {1}; especialización: {2}."),
            "Review the shot inputs if offered. Otherwise equip a supported weapon and reload Play; use advanced dice for unsupported tests." => ("Prüfe die angebotenen Schussangaben. Rüste andernfalls eine unterstützte Waffe aus und lade Spiel neu; nutze für andere Proben den erweiterten Würfelablauf.", "Revisa las opciones de disparo disponibles. Si no las hay, equipa un arma compatible y recarga Juego; usa dados avanzados para las pruebas no compatibles."),
            "Choose fire mode, range, specialization (or none), and ordinary-shot conditions." => ("Wähle Feuermodus, Reichweite, Spezialisierung (oder keine) und die Bedingungen für einen gewöhnlichen Schuss.", "Elige modo de disparo, alcance, especialización (o ninguna) y condiciones del disparo ordinario."),
            "Only one source-supported SS/SA shot without prior recoil, ammunition test modifiers or other situational modifiers is supported." => ("Unterstützt wird nur ein regelgestützter EM/HM-Schuss ohne vorherigen Rückstoß, Munitionsmodifikatoren oder weitere situative Modifikatoren.", "Solo se admite un disparo SS/SA respaldado por las reglas, sin retroceso previo ni modificadores de munición o de situación."),
            "Choose a supported source-resolved range band; out-of-range attacks are unavailable." => ("Wähle einen regelgestützten Reichweitenbereich; Angriffe außerhalb der Reichweite sind nicht verfügbar.", "Elige una banda de alcance válida según las reglas; los ataques fuera de alcance no están disponibles."),
            "The chosen specialization is not uniquely learned and supported by this weapon's current source." => ("Die gewählte Spezialisierung ist nicht eindeutig erlernt und durch die aktuellen Waffenregeln unterstützt.", "La especialización elegida no está aprendida de forma inequívoca y respaldada por las reglas actuales del arma."),
            "The selected weapon lacks current governed skill and source evidence." => ("Für diese Waffe fehlen aktuelle bestätigte Fertigkeits- und Regelgrundlagen.", "Faltan datos actuales y validados de habilidad y reglas para el arma elegida."),
            "The weapon and skill do not share the same current condition and sustaining projection." => ("Waffe und Fertigkeit verwenden nicht denselben aktuellen Zustand und dieselben Aufrechterhaltungseffekte.", "El arma y la habilidad no comparten la misma proyección actual de condición y mantenimiento."),
            "The current attack modifiers exceed the supported numerical range." => ("Die aktuellen Angriffsmodifikatoren überschreiten den unterstützten Zahlenbereich.", "Los modificadores actuales del ataque superan el intervalo numérico compatible."),
            "The selected owned weapon has no unique supported current equipped attack test." => ("Für die gewählte eigene Waffe fehlt eine eindeutige unterstützte aktuelle Angriffsprobe im ausgerüsteten Zustand.", "El arma propia elegida no tiene una prueba de ataque actual, única y compatible como arma equipada."),
            "Current rules cannot resolve this test. Reload Play or use advanced dice." => ("Die aktuellen Regeln können diese Probe nicht auflösen. Lade Spiel neu oder nutze den erweiterten Würfelablauf.", "Las reglas actuales no pueden resolver esta prueba. Recarga Juego o usa dados avanzados."),
            _ => null
        };
        return (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName switch
        {
            "de" when translated is { } pair => pair.de,
            "es" when translated is { } pair => pair.es,
            _ => source
        };
    }

    public static string EquipmentHint(bool attempted) => Text(attempted
        ? "Equipment could not be loaded. Tap Show equipped weapons to try again."
        : "Equipped weapons have not been loaded. Tap Show equipped weapons.");

    public static string Block(string source)
    {
        string translated = Text(source);
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "de" or "es" && translated == source
            ? Text("Current rules cannot resolve this test. Reload Play or use advanced dice.") : translated;
    }

    public static string Format(string source, params object?[] values)
        => string.Format(CultureInfo.CurrentCulture, Text(source), values);
}
