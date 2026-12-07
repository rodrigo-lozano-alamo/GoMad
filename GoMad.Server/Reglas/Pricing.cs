namespace GoMad.Server;

/// <summary>
/// Sección "Pagos" de appsettings.json. TODAVÍA NO SE COBRA NADA: esto prepara los cálculos para cuando se integre
/// Stripe (preguntas S1, S2, 3.7 y 5.x de docs/REGLAS-DE-NEGOCIO.md).
/// </summary>
public sealed class PricingOptions
{
    /// <summary>Importe máximo de la compra de un pedido, en euros (pregunta 3.7).</summary>
    public decimal ImporteMaximoPorPedido { get; set; } = 200m;

    /// <summary>Lo que cobra la pasarela de pago por operación: porcentaje (1,5 % = 1.5)…</summary>
    public decimal PorcentajePasarela { get; set; } = 1.5m;

    /// <summary>…más un fijo en euros (0,25 €).</summary>
    public decimal FijoPasarela { get; set; } = 0.25m;

    /// <summary>Lo que se añade para el mantenimiento del servicio (entre 0,50 € y 1 €; pendiente de decidir).</summary>
    public decimal Mantenimiento { get; set; } = 0.50m;

    /// <summary>Margen sobre la estimación de la IA para la reserva en la tarjeta (20 % = 20).</summary>
    public decimal MargenReservaPorcentaje { get; set; } = 20m;
}

/// <summary>Cálculos de dinero de un pedido. Funciones puras: se prueban sin Stripe.</summary>
public sealed class Pricing(PricingOptions options)
{
    public PricingOptions Options => options;

    /// <summary>
    /// Comisión de GoMad para una compra de <paramref name="purchase"/> euros: cubre exactamente lo que cobra la
    /// pasarela sobre el TOTAL cobrado (compra + comisión) más el mantenimiento. Redondeada al céntimo hacia arriba.
    /// Ejemplo con los valores por defecto: compra de 20 € → comisión de 1,07 €.
    /// </summary>
    public decimal Fee(decimal purchase)
    {
        if (purchase <= 0)
            return 0;
        // total = compra + comisión;  comisión = total·p + fijo + mantenimiento  →  total = (compra + fijo + mant.) / (1 − p)
        var p = options.PorcentajePasarela / 100m;
        var total = (purchase + options.FijoPasarela + options.Mantenimiento) / (1 - p);
        return CeilingCents(total - purchase);
    }

    /// <summary>
    /// Importe que se bloquea en la tarjeta al hacer el pedido (S2, paso 2): la estimación de la IA con margen,
    /// redondeada al euro hacia arriba, más la comisión. Sin estimación no se puede reservar (null).
    /// </summary>
    public decimal? HoldAmount(decimal? estimatedPurchase)
    {
        if (estimatedPurchase is not > 0)
            return null;
        var withMargin = Math.Ceiling(estimatedPurchase.Value * (1 + options.MargenReservaPorcentaje / 100m));
        var purchase = Math.Min(withMargin, options.ImporteMaximoPorPedido);
        return purchase + Fee(purchase);
    }

    /// <summary>¿La compra estimada pasa del máximo por pedido?</summary>
    public bool ExceedsMaximum(decimal? estimatedPurchase) =>
        estimatedPurchase is { } e && e > options.ImporteMaximoPorPedido;

    static decimal CeilingCents(decimal value) => Math.Ceiling(value * 100m) / 100m;
}
