using System.Globalization;

namespace Chummer.Android.Native;

internal static class Sr5QuickDiceRollText
{
    internal static string Text(string en) => Text(en, CultureInfo.CurrentUICulture);
    internal static string Text(string en, CultureInfo culture)
    {
        var pair = en switch
        {
            "Dice" => ("Würfel", "Dados"),
            "Roll" => ("Würfeln", "Lanzar"),
            "Pool" => ("Würfelpool", "Reserva"),
            "Free dice" => ("Freier Würfelwurf", "Tirada libre"),
            "Dice result" => ("Würfelergebnis", "Resultado de dados"),
            "{0} die · {1} hit" => ("{0} Würfel · {1} Erfolg", "{0} dado · {1} éxito"),
            "{0} die · {1} hits" => ("{0} Würfel · {1} Erfolge", "{0} dado · {1} éxitos"),
            "{0} dice · {1} hit" => ("{0} Würfel · {1} Erfolg", "{0} dados · {1} éxito"),
            "{0} dice · {1} hits" => ("{0} Würfel · {1} Erfolge", "{0} dados · {1} éxitos"),
            "No glitch" => ("Kein Patzer", "Sin fallo"),
            "Glitch" => ("Patzer", "Fallo"),
            "Critical glitch" => ("Kritischer Patzer", "Fallo crítico"),
            "Individual faces" => ("Einzelne Würfel", "Caras individuales"),
            "Die {0}: {1}" => ("Würfel {0}: {1}", "Dado {0}: {1}"),
            "Dice {0}–{1}: {2}" => ("Würfel {0}–{1}: {2}", "Dados {0}–{1}: {2}"),
            "Animate dice" => ("Würfel animieren", "Animar dados"),
            "System motion is off. Results appear immediately." => ("Systemanimationen sind aus. Ergebnisse erscheinen sofort.", "Las animaciones del sistema están desactivadas. Los resultados aparecen al instante."),
            "Close" => ("Schließen", "Cerrar"),
            "The dice roller needs an updated SR5 rules component." => ("Der Würfelwurf benötigt eine aktualisierte SR5-Regelkomponente.", "La tirada necesita un componente de reglas SR5 actualizado."),
            _ => (en, en)
        };
        return culture.TwoLetterISOLanguageName switch { "de" => pair.Item1, "es" => pair.Item2, _ => en };
    }

    internal static string Summary(Sr5QuickDiceRollResult result)
    {
        var summary = result.Summary;
        string format = (summary.DicePool, summary.Hits) switch
        {
            (1, 1) => "{0} die · {1} hit",
            (1, _) => "{0} die · {1} hits",
            (_, 1) => "{0} dice · {1} hit",
            _ => "{0} dice · {1} hits"
        };
        return string.Format(CultureInfo.CurrentUICulture, Text(format), summary.DicePool, summary.Hits);
    }

    internal static string Outcome(Sr5QuickDiceRollResult result)
        => Text(result.Summary.CriticalGlitch ? "Critical glitch" : result.Summary.Glitch ? "Glitch" : "No glitch");
}
