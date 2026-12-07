using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GoMad.Server;

/// <summary>
/// Qué se puede pedir (pregunta 4.1 y 4.2 de docs/REGLAS-DE-NEGOCIO.md).
/// Se puede pedir cualquier producto de compra habitual, también pesado y también alcohol de forma puntual.
/// Quedan EXCLUIDOS: tabaco, lotería y apuestas, bombonas de butano, medicamentos con receta (durante el piloto) y
/// recados que no son compras.
///
/// Se detecta por palabras, así que puede fallar en casos raros: por eso el servidor rechaza el pedido con un
/// mensaje claro y la persona puede reformularlo. Con la IA contratada, Claude aplica las mismas reglas al interpretar.
/// </summary>
public static partial class ProductRules
{
    /// <summary>Una categoría excluida que aparece en el pedido.</summary>
    public sealed record Exclusion(string Categoria, string Motivo);

    sealed record Rule(string Category, string Reason, Regex Pattern);

    // Los patrones se aplican sobre el texto simplificado (minúsculas, sin tildes ni signos).
    static readonly Rule[] Excluded =
    [
        new("tabaco", "se vende en estancos y no forma parte de la compra habitual",
            new(@"\b(tabaco|cigarrillos?|cigarros?|cajetillas?|picadura|papel de liar|vaper|vapeador)\b")),
        new("lotería y apuestas", "GoMad no hace ese tipo de compras",
            new(@"\b(loteria|decimos? de loteria|primitiva|bonoloto|euromillon(es)?|quiniela|cupon(es)? de la once|apuestas?)\b")),
        new("bombonas de butano", "necesitan un transporte especial y ya tienen su propio reparto a domicilio",
            new(@"\b(butano|bombonas?)\b")),
        new("medicamentos con receta", "por ahora no podemos recogerlos, pero sí productos de farmacia sin receta",
            new(@"\b(recetas?|receta electronica|tarjeta sanitaria)\b")),
        new("recados que no son compras", "GoMad solo hace la compra, no gestiones en el banco o en correos",
            new(@"\b(sacar dinero|cajero|ir al banco|en el banco|oficina de correos|ir a correos|pagar (el|un|los) recibos?)\b")),
    ];

    static readonly Regex Alcohol = new(
        @"\b(cervezas?|birras?|vinos?|tinto de verano|calimocho|licor(es)?|whisky|whiskey|ron|ginebra|vodka|sidras?|cava|champan|champagne|vermut|vermu|cognac|conac|brandy|orujo|pacharan|tequila|anis del mono)\b");

    // «Cerveza sin alcohol», «vino sin alcohol» no cuentan como alcohol.
    static readonly Regex AlcoholFree = new(@"\b(cervezas?|vinos?|sidras?|cava)( \w+)? (sin alcohol|0 0|00|tostada 0 0)\b");

    /// <summary>Categorías excluidas que aparecen en el texto (vacío si se puede pedir todo).</summary>
    public static IReadOnlyList<Exclusion> FindExcluded(string? text)
    {
        var plain = PlainText.Simplify(text);
        return Excluded.Where(r => r.Pattern.IsMatch(plain)).Select(r => new Exclusion(r.Category, r.Reason)).ToList();
    }

    public static bool ContainsAlcohol(string? text) =>
        Alcohol.IsMatch(AlcoholFree.Replace(PlainText.Simplify(text), " "));

    /// <summary>Frase para la persona: «No podemos llevar tabaco: el tabaco se vende en estancos… Quítalo del pedido.».</summary>
    public static string Explain(IReadOnlyList<Exclusion> excluded) => excluded.Count switch
    {
        0 => "",
        1 => $"No podemos llevar {excluded[0].Categoria}: {excluded[0].Motivo}. Quítalo del pedido.",
        _ => "No podemos llevar " + string.Join(", ", excluded.Select(e => e.Categoria).ToArray()[..^1]) + " ni "
             + excluded[^1].Categoria + ". Quítalos del pedido.",
    };
}

/// <summary>Texto simplificado para comparar: minúsculas, sin tildes ni signos («¡Me he EQUIVOCADO!» → «me he equivocado»).</summary>
public static class PlainText
{
    public static string Simplify(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
