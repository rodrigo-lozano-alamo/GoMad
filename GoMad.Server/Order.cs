using System.Text.Json.Serialization;

namespace GoMad.Server;

// Ciclo de vida de un pedido (reglas de negocio: docs/REGLAS-DE-NEGOCIO.md)
// ──────────────────────────────────────────────────────────────────────────
//   pendiente ──«Lo llevo yo»──▶ aceptado ──«Entregado»──▶ entregado
//      │  ▲                        │
//      │  └──«Ya no puedo llevarlo»┘
//      └──la persona lo cancela──▶ cancelado      (solo mientras nadie lo haya aceptado)
//
// · Lo ven todos los voluntarios de la zona; el PRIMERO que pulsa «Lo llevo yo» se lo queda.
// · Hasta aceptarlo, el voluntario solo ve la lista de la compra y el código postal: el nombre, el teléfono y la
//   dirección aparecen al aceptarlo (cada voluntario ve solo los datos de los pedidos que lleva).
// · Un pedido con alcohol solo lo pueden aceptar voluntarios mayores de edad.

/// <summary>Pedido guardado en el servidor.</summary>
public sealed record Order(
    Guid Id,
    DateTime CreatedAt,
    string Text,
    string? Name,
    string Phone,
    string PostalCode,
    string Street)
{
    /// <summary>Piso y puerta (opcional): «2º B».</summary>
    public string? Floor { get; init; }

    /// <summary>Indicaciones para llegar (opcional): urbanización, cómo llamar al timbre…</summary>
    public string? Directions { get; init; }

    public bool Delivered { get; init; }
    public DateTime? DeliveredAt { get; init; }

    /// <summary>Identificador GoMad de quien pide (opcional): sirve para mostrar sus contactos de emergencia al voluntario.</summary>
    public string? BeneficiaryId { get; init; }

    /// <summary>
    /// Hash de la clave secreta del registro que hizo el pedido (la clave solo la guarda ese teléfono). Con ella la
    /// persona consulta el estado, cancela y borra sus pedidos. Los pedidos antiguos no la tienen.
    /// </summary>
    public string? ClientKeyHash { get; init; }

    /// <summary>Usuario del voluntario que lo lleva (null = nadie todavía).</summary>
    public string? AcceptedBy { get; init; }

    /// <summary>Nombre del voluntario que se le enseña a la persona («Lucía»).</summary>
    public string? AcceptedByName { get; init; }

    public DateTime? AcceptedAt { get; init; }

    /// <summary>Usuario del voluntario que lo entregó (para contar sus horas aunque luego otro lo hubiera soltado).</summary>
    public string? DeliveredBy { get; init; }

    public DateTime? CancelledAt { get; init; }

    /// <summary>Lleva alcohol: solo lo pueden aceptar voluntarios mayores de edad (se calcula en el servidor).</summary>
    public bool ContainsAlcohol { get; init; }

    /// <summary>Incidencias en la entrega (protocolo: la persona no abre, emergencia…).</summary>
    public List<OrderIncident>? Incidents { get; init; }

    [JsonIgnore]
    public string Status =>
        CancelledAt is not null ? OrderStatus.Cancelled
        : Delivered ? OrderStatus.Delivered
        : AcceptedBy is not null ? OrderStatus.Accepted
        : OrderStatus.Pending;

    [JsonIgnore]
    public bool IsClosed => Status is OrderStatus.Delivered or OrderStatus.Cancelled;
}

public static class OrderStatus
{
    public const string Pending = "pendiente";
    public const string Accepted = "aceptado";
    public const string Delivered = "entregado";
    public const string Cancelled = "cancelado";
}

/// <summary>Una incidencia en la entrega. <see cref="Kind"/> es uno de <see cref="IncidentKind"/>.</summary>
public sealed record OrderIncident(string Kind, DateTime At, string Volunteer, string? Note);

/// <summary>Tipos de incidencia del protocolo de entrega (pregunta 6.4).</summary>
public static class IncidentKind
{
    /// <summary>La persona está caída, inconsciente o muy desorientada: se ha llamado al 112.</summary>
    public const string Emergency = "emergencia";
    /// <summary>No abre la puerta (se le ha llamado y se avisa a su contacto de emergencia).</summary>
    public const string NoAnswer = "no_abre";
    /// <summary>No se ha localizado a nadie: se avisa al coordinador del ayuntamiento.</summary>
    public const string NobodyReached = "sin_localizar";
    /// <summary>Otra incidencia (trato inadecuado, compra que no corresponde…).</summary>
    public const string Other = "otra";

    public static readonly string[] All = [Emergency, NoAnswer, NobodyReached, Other];
}

/// <summary>
/// Cuerpo de POST /pedidos tal y como lo envía la app. Los campos que la app manda y aquí no aparecen
/// (por ejemplo "sentToServer" o "delivered") se ignoran: el estado lo decide siempre el servidor.
/// </summary>
public sealed record NewOrder(
    Guid Id,
    DateTime CreatedAt,
    string? Text,
    string? Name,
    string? Phone,
    string? PostalCode,
    string? Street,
    string? Floor = null,
    string? Directions = null,
    string? BeneficiaryId = null,
    string? ClientKey = null)
{
    /// <summary>Devuelve un mensaje de error si el pedido no es válido, o null si está bien.</summary>
    public string? Validate()
    {
        if (Id == Guid.Empty)
            return "Falta el identificador del pedido.";
        if (string.IsNullOrWhiteSpace(Text) || Text.Length > 2000)
            return "El texto del pedido está vacío o es demasiado largo.";
        if (Name is { Length: > 100 })
            return "El nombre es demasiado largo.";
        if (string.IsNullOrWhiteSpace(Phone) || Phone.Length > 30 || Phone.Count(char.IsDigit) < 9)
            return "El teléfono no es válido.";
        if (PostalCode is not { Length: 5 } || !PostalCode.All(char.IsAsciiDigit))
            return "El código postal no es válido.";
        if (string.IsNullOrWhiteSpace(Street) || Street.Length > 200)
            return "La dirección no es válida.";
        if (Floor is { Length: > 40 })
            return "El piso y la puerta son demasiado largos.";
        if (Directions is { Length: > 300 })
            return "Las indicaciones son demasiado largas.";
        if (BeneficiaryId is not null && !GoMadId.IsValid(BeneficiaryId))
            return "El identificador GoMad no es válido.";
        if (ClientKey is not null && ClientKey.Length is < 20 or > 200)
            return "La clave del dispositivo no es válida.";
        return null;
    }

    /// <summary>El pedido tal y como se guarda (sin la clave en claro: solo su hash).</summary>
    public Order ToOrder(DateTime now) => new(
        Id,
        // La fecha la pone el teléfono (puede ser un pedido guardado sin internet), pero nunca en el futuro.
        CreatedAt == default || UtcDates.AsUtc(CreatedAt) > now ? now : UtcDates.AsUtc(CreatedAt),
        Text!.Trim(),
        Clean(Name),
        Phone!.Trim(),
        PostalCode!,
        Street!.Trim())
    {
        Floor = Clean(Floor),
        Directions = Clean(Directions),
        BeneficiaryId = BeneficiaryId,
        ClientKeyHash = string.IsNullOrEmpty(ClientKey) ? null : SecretTokens.Hash(ClientKey),
        ContainsAlcohol = ProductRules.ContainsAlcohol(Text),
    };

    static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Cuerpo del PATCH para marcar un pedido como entregado (o deshacerlo).</summary>
public sealed record DeliveryUpdate(bool Delivered);

/// <summary>Cuerpo de POST /pedidos/borrar: los pedidos del historial del dispositivo que hay que borrar.</summary>
public sealed record DeleteOrdersRequest(List<Guid>? Ids);

/// <summary>Cuerpo de POST /pedidos/estado: los pedidos de los que la persona quiere saber cómo van.</summary>
public sealed record OrderStatusRequest(List<Guid>? Ids);

/// <summary>Cuerpo de POST /pedidos/{id}/incidencia.</summary>
public sealed record IncidentReport(string? Tipo, string? Nota);

/// <summary>Resultado de intentar cambiar un pedido: el pedido nuevo, o el motivo por el que no se puede.</summary>
public sealed record OrderChange(Order? Updated, string? Error)
{
    public static OrderChange To(Order order) => new(order, null);
    public static OrderChange Fail(string error) => new(null, error);
}

/// <summary>Motivos por los que no se puede cambiar un pedido (se traducen a códigos HTTP en Program.cs).</summary>
public static class OrderError
{
    public const string NotFound = "noexiste";
    /// <summary>Lo ha aceptado otro voluntario.</summary>
    public const string Taken = "ocupado";
    /// <summary>Ya está entregado o cancelado.</summary>
    public const string Closed = "cerrado";
    /// <summary>No es tuyo (otro voluntario, u otro teléfono).</summary>
    public const string NotYours = "noestuyo";
    /// <summary>Lleva alcohol y el voluntario es menor de edad.</summary>
    public const string Minor = "menor";
    /// <summary>Un voluntario ya lo ha aceptado: la persona no puede cancelarlo desde la app.</summary>
    public const string AlreadyAccepted = "aceptado";
}

/// <summary>
/// Reglas del ciclo de vida. Son funciones puras (reciben el pedido y devuelven el cambio): el almacenamiento las
/// aplica dentro de un bloqueo o una transacción, así que si dos voluntarios pulsan a la vez solo gana uno.
/// </summary>
public static class OrderLifecycle
{
    public static OrderChange Accept(Order o, VolunteerSession v, DateTime now)
    {
        if (!v.Covers(o.PostalCode))
            return OrderChange.Fail(OrderError.NotFound);
        if (o.IsClosed)
            return OrderChange.Fail(OrderError.Closed);
        if (o.AcceptedBy is not null)
            return IsMine(o, v) ? OrderChange.To(o) : OrderChange.Fail(OrderError.Taken);
        if (o.ContainsAlcohol && !v.IsAdult)
            return OrderChange.Fail(OrderError.Minor);
        return OrderChange.To(o with { AcceptedBy = v.Usuario, AcceptedByName = v.DisplayName, AcceptedAt = now });
    }

    /// <summary>«Ya no puedo llevarlo»: vuelve a la lista de pendientes para que lo coja otro.</summary>
    public static OrderChange Release(Order o, VolunteerSession v)
    {
        if (!v.Covers(o.PostalCode))
            return OrderChange.Fail(OrderError.NotFound);
        if (o.IsClosed)
            return OrderChange.Fail(OrderError.Closed);
        if (!IsMine(o, v))
            return OrderChange.Fail(OrderError.NotYours);
        return OrderChange.To(o with { AcceptedBy = null, AcceptedByName = null, AcceptedAt = null });
    }

    /// <summary>
    /// Marca como entregado (o lo deshace). Solo quien lo lleva. Si nadie lo había aceptado, quien lo entrega se lo
    /// queda (por ejemplo, un voluntario que lo llevó sin pulsar antes «Lo llevo yo»).
    /// </summary>
    public static OrderChange SetDelivered(Order o, VolunteerSession v, bool delivered, DateTime now)
    {
        if (!v.Covers(o.PostalCode))
            return OrderChange.Fail(OrderError.NotFound);
        if (o.CancelledAt is not null)
            return OrderChange.Fail(OrderError.Closed);
        if (o.AcceptedBy is not null && !IsMine(o, v))
            return OrderChange.Fail(OrderError.Taken);
        if (delivered && o.ContainsAlcohol && !v.IsAdult)
            return OrderChange.Fail(OrderError.Minor);

        var mine = o.AcceptedBy is null
            ? o with { AcceptedBy = v.Usuario, AcceptedByName = v.DisplayName, AcceptedAt = now }
            : o;
        return OrderChange.To(mine with
        {
            Delivered = delivered,
            DeliveredAt = delivered ? now : null,
            DeliveredBy = delivered ? v.Usuario : null,
        });
    }

    /// <summary>La persona cancela su pedido: solo con la clave de su teléfono y solo si nadie lo ha aceptado.</summary>
    public static OrderChange Cancel(Order o, string? clientKey, DateTime now)
    {
        if (!BelongsTo(o, clientKey))
            return OrderChange.Fail(OrderError.NotFound);
        if (o.CancelledAt is not null)
            return OrderChange.To(o); // Ya estaba cancelado: no es un error (reintento de la app).
        if (o.Delivered)
            return OrderChange.Fail(OrderError.Closed);
        if (o.AcceptedBy is not null)
            return OrderChange.Fail(OrderError.AlreadyAccepted);
        return OrderChange.To(o with { CancelledAt = now });
    }

    public static OrderChange AddIncident(Order o, VolunteerSession v, string kind, string? note, DateTime now)
    {
        if (!v.Covers(o.PostalCode))
            return OrderChange.Fail(OrderError.NotFound);
        if (!IsMine(o, v))
            return OrderChange.Fail(OrderError.NotYours);
        var incident = new OrderIncident(kind, now, v.Usuario, string.IsNullOrWhiteSpace(note) ? null : note.Trim());
        return OrderChange.To(o with { Incidents = [.. o.Incidents ?? [], incident] });
    }

    public static bool IsMine(Order o, VolunteerSession v) =>
        string.Equals(o.AcceptedBy, v.Usuario, StringComparison.OrdinalIgnoreCase);

    /// <summary>¿Este pedido lo hizo el teléfono que tiene esta clave?</summary>
    public static bool BelongsTo(Order o, string? clientKey) =>
        !string.IsNullOrEmpty(clientKey) && o.ClientKeyHash is { } hash && SecretTokens.Matches(clientKey, hash);
}
