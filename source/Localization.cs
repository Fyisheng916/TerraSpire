using System.Globalization;
using System.Text.Json;
using MegaCrit.Sts2.Core.Localization;

namespace TerraSpire;

public static partial class TLoc
{
    // Keep Chinese source text as the fallback. The game can load models before
    // selecting a locale, so resolve the language when the table is requested.
    private static readonly Dictionary<string, string> English = LoadEnglish();
    private static Dictionary<string, string> LoadEnglish()
    {
        using var data = typeof(TLoc).Assembly.GetManifestResourceStream("TerraSpire.localization.eng.json")
            ?? throw new InvalidOperationException("Missing TerraSpire English text.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(data)
            ?? throw new InvalidDataException("Empty TerraSpire English text.");
    }

    private static bool UseEnglish => LocManager.Instance?.Language is { Length: > 0 } language
        && !language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    private static string Translate(string text) => English.GetValueOrDefault(text, text);
    internal static string Localize(string text) => UseEnglish ? Translate(text) : text;

    // Translate the template before formatting. Never parse a rendered number,
    // card title or player-specific value back out of the tooltip.
    internal static string Format(FormattableString text) =>
        UseEnglish && English.TryGetValue(text.Format, out var format)
            ? string.Format(CultureInfo.InvariantCulture, format, text.GetArguments())
            : text.ToString(CultureInfo.CurrentCulture);
}
