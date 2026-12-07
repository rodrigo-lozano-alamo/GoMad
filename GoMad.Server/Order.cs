namespace GoMad.Server;

/// <summary>
/// Pedido tal y como lo envía la app. Los campos que la app manda y aquí no aparecen
/// (por ejemplo "sentToServer") se ignoran.
/// </summary>
public sealed record Order(
    Guid Id,
    DateTime CreatedAt,
    string Text,
    string? Name,
    string Phone,
    string PostalCode,
    string Street)
{
    public bool Delivered { get; init; }
    public DateTime? DeliveredAt { get; init; }

    /// <summary>Identificador GoMad de quien pide (opcional): sirve para mostrar sus contactos de emergencia al voluntario.</summary>
    public string? BeneficiaryId { get; init; }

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
        if (BeneficiaryId is not null && !GoMadId.IsValid(BeneficiaryId))
            return "El identificador GoMad no es válido.";
        return null;
    }
}

/// <summary>Cuerpo del PATCH para marcar un pedido como entregado (o deshacerlo).</summary>
public sealed record DeliveryUpdate(bool Delivered);

/// <summary>Cuerpo de POST /pedidos/borrar: los pedidos del historial del dispositivo que hay que borrar.</summary>
public sealed record DeleteOrdersRequest(List<Guid>? Ids);
