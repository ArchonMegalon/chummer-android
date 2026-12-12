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
            "Current rules total; wounds and supported effects are already included. Situational choices, limits and damage are handled separately." => ("Gesamtwert der aktuellen Regeln; Wunden und unterstützte Effekte sind bereits enthalten. Situative Entscheidungen, Limits und Schaden werden getrennt behandelt.", "Total de las reglas actuales; las heridas y los efectos compatibles ya están incluidos. Las opciones situacionales, los límites y el daño se gestionan por separado."),
            "Effective skill rating: {0}; attribute: {1}." => ("Effektive Fertigkeitsstufe: {0}; Attribut: {1}.", "Nivel efectivo de habilidad: {0}; atributo: {1}."),
            "Current wound modifier: {0} (already included)." => ("Aktueller Wundmodifikator: {0} (bereits enthalten).", "Modificador actual por heridas: {0} (ya incluido)."),
            "Current sustaining modifier: {0} (already included)." => ("Aktueller Aufrechterhaltungsmodifikator: {0} (bereits enthalten).", "Modificador actual por mantenimiento: {0} (ya incluido)."),
            "Weapon focus dice: {0} (already included)." => ("Waffenfokuswürfel: {0} (bereits enthalten).", "Dados del foco de arma: {0} (ya incluidos)."),
            "Only source-backed ordinary melee pools are currently available here. Other weapon tests need additional rules support." => ("Hier sind derzeit nur regelgestützte gewöhnliche Nahkampfpools verfügbar. Andere Waffenproben benötigen zusätzliche Regelunterstützung.", "Aquí solo están disponibles las reservas de combate cuerpo a cuerpo ordinarias verificadas por las reglas. Las demás pruebas de armas necesitan soporte adicional."),
            _ => null
        };
        return (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName switch
        {
            "de" when translated is { } pair => pair.de,
            "es" when translated is { } pair => pair.es,
            _ => source
        };
    }

    public static string Format(string source, params object?[] values)
        => string.Format(CultureInfo.CurrentCulture, Text(source), values);
}
