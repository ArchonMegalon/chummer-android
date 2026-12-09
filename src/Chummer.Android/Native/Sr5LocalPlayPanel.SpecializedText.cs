using System.Globalization;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    // Translate presentation-owned copy only. Names, source identities and rule
    // values remain typed arguments; missing entries retain the existing copy.
    private static string PlayText(string englishSource)
        => PhoneStrings.Get("PlayPanel." + englishSource, Sr5CareerFlowStrings.Text(englishSource));

    private static string PlayFormat(string englishSource, params object?[] arguments)
        => string.Format(CultureInfo.CurrentCulture, PlayText(englishSource), arguments);
}
