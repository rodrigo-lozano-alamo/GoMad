namespace GoMad.Server.Ia;

// Interpretación de pedidos dictados
// ──────────────────────────────────
// El teléfono convierte la voz en texto (reconocimiento de voz del propio dispositivo: gratis y sin enviar el audio
// a GoMad). Ese texto llega aquí y se interpreta:
//   · ¿Quería de verdad hacer un pedido, o ha pulsado el botón sin querer / se ha arrepentido / está probando?
//   · ¿Qué productos pide y en qué cantidad? (con las palabras mal reconocidas corregidas, si es evidente)
//
// Hay dos motores con la misma interfaz (IOrderInterpreter):
//   · RuleBasedOrderInterpreter: reglas sencillas, sin coste, sin internet. Es el que se usa hoy.
//   · ClaudeOrderInterpreter:    la API de Claude (Anthropic). Se activa poniendo la clave en la configuración
//                                (sección "IA", ver docs/IA.md). Si falla, se usan las reglas automáticamente.

/// <summary>Tipos de resultado. Se envían como texto para que la app y la web los entiendan sin enums.</summary>
public static class InterpretationKind
{
    /// <summary>Quiere hacer un pedido.</summary>
    public const string Order = "pedido";
    /// <summary>No quería pedir nada: botón pulsado sin querer, «me he equivocado», una prueba, un saludo…</summary>
    public const string NotAnOrder = "no_es_pedido";
    /// <summary>No está claro: hay que preguntarle a la persona.</summary>
    public const string Unclear = "dudoso";
}

/// <summary>Cuerpo de POST /pedidos/interpretar.</summary>
public sealed record InterpretRequest(string? Texto);

/// <summary>Un producto del pedido. La cantidad va como texto porque la gente dice «media docena», «un kilo», «un par»…</summary>
public sealed record OrderItem(string Producto, string? Cantidad);

/// <summary>Resultado de interpretar lo que ha dicho la persona.</summary>
/// <param name="Tipo">Uno de <see cref="InterpretationKind"/>.</param>
/// <param name="Productos">Lista de la compra (vacía si no es un pedido).</param>
/// <param name="TextoCorregido">El pedido escrito de forma clara, listo para que lo lea el voluntario.</param>
/// <param name="Respuesta">Frase corta y amable para leer en voz alta a la persona.</param>
/// <param name="Motor">"claude" o "reglas": quién lo ha interpretado (para depurar y medir).</param>
public sealed record OrderInterpretation(
    string Tipo,
    IReadOnlyList<OrderItem> Productos,
    string TextoCorregido,
    string Respuesta,
    string Motor)
{
    /// <summary>
    /// Cuánto puede costar la compra, en euros, redondeado al alza (solo con Claude; las reglas no saben precios).
    /// Servirá para la reserva en la tarjeta cuando haya pagos (ver Reglas/Pricing.cs).
    /// </summary>
    public decimal? ImporteEstimado { get; init; }

    /// <summary>Productos que GoMad no puede llevar (tabaco, lotería…). Los añade el servidor tras interpretar.</summary>
    public IReadOnlyList<ProductRules.Exclusion> Excluidos { get; init; } = [];

    /// <summary>Lleva alcohol: solo lo podrá aceptar un voluntario mayor de edad.</summary>
    public bool ContieneAlcohol { get; init; }
}

public interface IOrderInterpreter
{
    Task<OrderInterpretation> InterpretAsync(string text, CancellationToken cancellationToken = default);
}
