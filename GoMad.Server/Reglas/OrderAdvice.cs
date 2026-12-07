using GoMad.Server.Ia;

namespace GoMad.Server;

/// <summary>
/// Aplica las reglas de negocio a lo que ha entendido la IA (o las reglas), sea cual sea el motor: productos
/// excluidos, alcohol e importe máximo. Así las dos formas de interpretar avisan igual.
/// </summary>
public static class OrderAdvice
{
    public static OrderInterpretation Apply(OrderInterpretation result, string originalText, Pricing pricing)
    {
        if (result.Tipo == InterpretationKind.NotAnOrder)
            return result;

        // Se mira lo que dijo y lo que entendió (la IA puede haber corregido «tabaco» mal reconocido, o al revés).
        var both = $"{originalText}\n{result.TextoCorregido}\n{string.Join('\n', result.Productos.Select(p => p.Producto))}";
        var excluded = ProductRules.FindExcluded(both);
        var alcohol = ProductRules.ContainsAlcohol(both);

        var respuesta = result.Respuesta;
        if (excluded.Count > 0)
        {
            // Lo que no se puede llevar se quita directamente y se avisa (no se le pide a la persona que lo quite).
            var clean = ProductRules.RemoveExcluded(string.IsNullOrWhiteSpace(result.TextoCorregido) ? originalText : result.TextoCorregido);
            var removedText = ProductRules.ExplainRemoved(excluded);
            if (!clean.Complete)
            {
                // Iba mezclado con otra cosa y no se ha podido separar: se le pide que lo quite.
                respuesta = ProductRules.Explain(excluded) + " Después toca Enviar pedido.";
            }
            else if (clean.Text.Length == 0)
            {
                // No quedaba nada que se pudiera llevar.
                return result with
                {
                    Tipo = InterpretationKind.NotAnOrder,
                    Productos = [],
                    TextoCorregido = "",
                    Respuesta = ProductRules.Explain(excluded, askToRemove: false) + " No he añadido nada a tu pedido.",
                    Excluidos = excluded,
                };
            }
            else
            {
                var products = result.Productos
                    .Where(p => ProductRules.FindExcluded($"{p.Cantidad} {p.Producto}").Count == 0)
                    .ToList();
                var understood = products.Count > 0 ? RuleBasedOrderInterpreter.Describe(products) : clean.Text;
                respuesta = $"He entendido: {understood}. {removedText} Si está bien, toca Enviar pedido.";
                result = result with { Productos = products, TextoCorregido = clean.Text };
            }
        }
        if (pricing.ExceedsMaximum(result.ImporteEstimado))
        {
            respuesta += $" Ojo: esta compra puede pasar de {pricing.Options.ImporteMaximoPorPedido:0} euros, que es lo máximo " +
                         "de un pedido. Pide una parte ahora y el resto en otro pedido.";
        }

        return result with { Respuesta = respuesta.Trim(), Excluidos = excluded, ContieneAlcohol = alcohol };
    }
}
