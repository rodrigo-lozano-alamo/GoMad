using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GoMad.Server.Ia;

/// <summary>
/// Interpretación con reglas sencillas: gratis, instantánea y sin enviar nada fuera. Detecta los casos claros
/// («me he equivocado», «nada», silencio, un saludo) y separa la lista por comas e «y». Lo que no entiende bien
/// lo marca como pedido igualmente, porque la persona siempre revisa y confirma antes de enviar.
/// </summary>
public sealed partial class RuleBasedOrderInterpreter : IOrderInterpreter
{
    public const string EngineName = "reglas";

    // Frases que indican que NO quería pedir (comparadas sin tildes y en minúsculas).
    static readonly string[] CancelPhrases =
    [
        "me he equivocado", "me equivoque", "me equivocado", "equivocacion", "sin querer", "le he dado sin querer",
        "no queria", "no quiero nada", "no necesito nada", "no me hace falta nada", "nada nada", "cancelar", "cancela",
        "anular", "anula", "olvidalo", "olvida lo", "dejalo", "deja lo", "da igual", "era una prueba", "es una prueba",
        "estoy probando", "probando probando", "no era nada", "no era para ti", "perdon no", "no no no",
    ];

    // Palabras que solas no son un pedido (saludos, muletillas, ruido del reconocedor).
    static readonly HashSet<string> FillerWords =
    [
        "hola", "eh", "ehh", "em", "emm", "mmm", "mm", "ah", "oh", "pues", "bueno", "vale", "si", "no", "a", "ver",
        "oye", "oiga", "nada", "gracias", "adios", "buenas", "buenos", "dias", "tardes", "noches", "que", "como",
        "esto", "este", "o", "y", "ya", "perdon", "hija", "hijo", "mira", "uy", "ay", "huy", "ups", "vaya", "jo", "ostras",
    ];

    // Inicio de frase que no forma parte del producto: «quiero», «tráeme», «por favor»…
    [GeneratedRegex(@"^(?:(?:pues|bueno|hola|oye|oiga|mira|a ver|por favor|porfa|y|tambi[eé]n|adem[aá]s)\s*,?\s*)*(?:(?:yo\s+)?(?:quiero|quer[ií]a|querr[ií]a|necesito|necesitar[ií]a|me hace falta|me hacen falta|me falta|me faltan|tr[aá]eme|tr[aá]igame|me traes|me trae|me tra[eé]is|me pod[eé]is traer|me puedes traer|me puede traer|p[oó]nme|p[oó]ngame|compra|c[oó]mprame|comprar|pedir|quisiera)(?:\s+|$))?", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingRequestWords();

    [GeneratedRegex(@"\s*(?:,|;|\.|\by adem[aá]s\b|\badem[aá]s\b|\btambi[eé]n\b|\by luego\b|\bluego\b|\by\b|\be\b)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex ItemSeparators();

    [GeneratedRegex(@"\s*(?:por favor|porfa|gracias|muchas gracias)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingPoliteness();

    // Cantidad al principio: «2», «dos», «media docena de», «un kilo de», «un par de»…
    // (las expresiones largas van antes que las cortas: «un par» antes que «un»).
    [GeneratedRegex(@"^(?<cantidad>(?:\d+(?:[.,]\d+)?|un par|un cuarto|tres cuartos|kilo y medio|un|una|uno|dos|tres|cuatro|cinco|seis|siete|ocho|nueve|diez|once|doce|quince|veinte|medio|media|cuarto)(?:\s+(?:docena|docenas|kilo|kilos|kg|gramos|g|litro|litros|l|barra|barras|paquete|paquetes|caja|cajas|bote|botes|botella|botellas|lata|latas|bolsa|bolsas|tarro|tarros|pieza|piezas|brick|bricks|cartón|carton|cartones|sobre|sobres|tableta|tabletas|rebanada|rebanadas|filete|filetes|unidad|unidades|cuarto|kilo y medio))?(?:\s+de)?)\s+(?<producto>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex QuantityPrefix();

    public Task<OrderInterpretation> InterpretAsync(string text, CancellationToken cancellationToken = default) =>
        Task.FromResult(Interpret(text));

    public static OrderInterpretation Interpret(string? text)
    {
        var original = (text ?? "").Trim();
        var plain = Simplify(original);
        var words = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 0 || words.All(FillerWords.Contains))
            return NotAnOrder(original);

        var items = SplitItems(original);
        bool cancels = CancelPhrases.Any(p => ContainsPhrase(plain, p));

        if (cancels)
        {
            // «Me he equivocado» a secas → no es un pedido. «Pan y leche… no, me he equivocado, solo pan» → dudoso:
            // las reglas no saben qué parte vale, así que se le pregunta.
            bool onlyCancel = items.All(i => CancelPhrases.Any(p => ContainsPhrase(Simplify(i.Producto), p))
                                             || Simplify(i.Producto).Split(' ').All(FillerWords.Contains));
            return onlyCancel
                ? NotAnOrder(original)
                : new(InterpretationKind.Unclear, items, original,
                    "No sé si quieres hacer el pedido. Revisa el texto: si está bien, toca Enviar pedido. Si no, toca Borrar.",
                    EngineName);
        }

        if (items.Count == 0)
            return NotAnOrder(original);

        return new(InterpretationKind.Order, items, original,
            $"He entendido: {Describe(items)}. Si está bien, toca Enviar pedido.", EngineName);
    }

    static OrderInterpretation NotAnOrder(string original) => new(
        InterpretationKind.NotAnOrder, [], original,
        "Parece que no querías hacer un pedido. No pasa nada: no se ha enviado nada.",
        EngineName);

    static List<OrderItem> SplitItems(string text)
    {
        var items = new List<OrderItem>();
        foreach (var raw in ItemSeparators().Split(text))
        {
            var part = TrailingPoliteness().Replace(LeadingRequestWords().Replace(raw.Trim(), ""), "").Trim(' ', '.', ',', '¿', '?', '¡', '!');
            if (part.Length < 2 || Simplify(part).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(FillerWords.Contains))
                continue;

            // «Me he equivocado» o «perdón, no» en mitad de la lista no son productos.
            if (CancelPhrases.Any(p => ContainsPhrase(Simplify(part), p)))
                continue;

            var match = QuantityPrefix().Match(part);
            items.Add(match.Success
                ? new OrderItem(Capitalize(match.Groups["producto"].Value.Trim()), WithoutTrailingDe(match.Groups["cantidad"].Value))
                : new OrderItem(Capitalize(part), null));
        }
        return items;
    }

    static string WithoutTrailingDe(string quantity)
    {
        quantity = quantity.Trim().ToLowerInvariant();
        return quantity.EndsWith(" de", StringComparison.Ordinal) ? quantity[..^3] : quantity;
    }

    /// <summary>«una barra de pan, leche y dos huevos».</summary>
    public static string Describe(IReadOnlyList<OrderItem> items)
    {
        // «dos litros» + «leche» → «dos litros de leche»; «dos» + «huevos» → «dos huevos».
        static bool HasUnit(string quantity) => quantity.Contains(' ');
        var parts = items.Select(i => string.IsNullOrWhiteSpace(i.Cantidad)
            ? i.Producto.ToLowerInvariant()
            : $"{i.Cantidad} {(HasUnit(i.Cantidad) ? "de " : "")}{i.Producto.ToLowerInvariant()}").ToList();
        return parts.Count switch
        {
            0 => "",
            1 => parts[0],
            _ => string.Join(", ", parts[..^1]) + " y " + parts[^1],
        };
    }

    static bool ContainsPhrase(string plain, string phrase) =>
        $" {plain} ".Contains($" {phrase} ", StringComparison.Ordinal);

    /// <summary>Minúsculas, sin tildes ni signos: «¡Me he EQUIVOCADO!» → «me he equivocado».</summary>
    static string Simplify(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.GetCultureInfo("es-ES")) + s[1..];
}
