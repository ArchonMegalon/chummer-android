using System.Globalization;

namespace Chummer.Android.Platform;

internal sealed record OriginChapterNotificationCopy(string Title, string Body, string Channel, string Loading, string Unavailable)
{
    internal static OriginChapterNotificationCopy Resolve() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
    {
        "de" => new("Dein Kapitel ist bereit", "Öffne Chummer, um dein neues Kapitel zu lesen.",
            "Neue Origin-Kapitel", "Kapitel wird geladen …", "Dieses Kapitel ist nicht mehr verfügbar. Öffne dein Buch in Chummer."),
        "es" => new("Tu capítulo está listo", "Abre Chummer para leer tu nuevo capítulo.",
            "Nuevos capítulos de Origen", "Cargando el capítulo…", "Este capítulo ya no está disponible. Abre tu libro en Chummer."),
        _ => new("Your chapter is ready", "Open Chummer to read your new chapter.",
            "New Origin chapters", "Loading your chapter…", "This chapter is no longer available. Open your book in Chummer.")
    };
}
