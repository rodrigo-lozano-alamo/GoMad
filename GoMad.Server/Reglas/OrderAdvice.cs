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
            var understood = result.Productos.Count > 0
                ? $"He entendido: {RuleBasedOrderInterpreter.Describe(result.Productos)}. "
                : "";
            respuesta = understood + ProductRules.Explain(excluded) + " Después toca Enviar pedido.";
        }
        if (pricing.ExceedsMaximum(result.ImporteEstimado))
        {
            respuesta += $" Ojo: esta compra puede pasar de {pricing.Options.ImporteMaximoPorPedido:0} euros, que es lo máximo " +
                         "de un pedido. Pide una parte ahora y el resto en otro pedido.";
        }

        return result with { Respuesta = respuesta.Trim(), Excluidos = excluded, ContieneAlcohol = alcohol };
    }
}
