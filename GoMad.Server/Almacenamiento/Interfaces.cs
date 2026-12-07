namespace GoMad.Server;

// Almacenamiento
// ──────────────
// El resto del servidor solo conoce estas interfaces. Hay dos implementaciones de cada una:
//   · Json*      → ficheros en GoMad.Server/datos (por defecto; ideal para desarrollo o un solo servidor).
//   · Firestore* → Google Cloud Firestore (la base de datos de Firebase), para la nube.
// Se elige en appsettings.json → "Almacenamiento": { "Proveedor": "Json" | "Firestore" }. Ver docs/NUBE.md.

public interface IOrderStore
{
    /// <summary>Añade el pedido. Devuelve false si ya existía (la app reintenta envíos: no se duplica).</summary>
    Task<bool> AddAsync(Order order);

    /// <summary>Pedidos del más reciente al más antiguo.</summary>
    Task<IReadOnlyList<Order>> GetAllAsync(bool includeDelivered);

    /// <summary>Un pedido, o null si no existe.</summary>
    Task<Order?> GetAsync(Guid id);

    /// <summary>
    /// Cambia un pedido de forma atómica: lee el pedido, llama a <paramref name="change"/> (una regla de
    /// <see cref="OrderLifecycle"/>) y guarda el resultado, todo dentro de un bloqueo o una transacción. Así, si dos
    /// voluntarios pulsan «Lo llevo yo» a la vez, solo uno se lo queda. <paramref name="change"/> puede ejecutarse más
    /// de una vez (Firestore reintenta las transacciones), así que no debe tener efectos secundarios.
    /// Devuelve el cambio aplicado, o <c>Fail(OrderError.NotFound)</c> si el pedido no existe.
    /// </summary>
    Task<OrderChange> UpdateAsync(Guid id, Func<Order, OrderChange> change);

    /// <summary>Borra todos los pedidos hechos con esta clave de dispositivo («Borrar mis datos»). Devuelve cuántos.</summary>
    Task<int> DeleteByClientKeyHashAsync(string clientKeyHash);

    /// <summary>
    /// Plazo de conservación (RGPD): borra los pedidos entregados antes de <paramref name="deliveredBefore"/> y los
    /// que nadie entregó (pendientes o cancelados) creados antes de <paramref name="pendingCreatedBefore"/>.
    /// Devuelve cuántos ha borrado. Hoy no se usa: el historial se guarda mientras la cuenta exista (pregunta S7).
    /// </summary>
    Task<int> DeleteExpiredAsync(DateTime deliveredBefore, DateTime pendingCreatedBefore);

    /// <summary>Borra todos los pedidos de una persona (derecho de supresión). Devuelve cuántos ha borrado.</summary>
    Task<int> DeleteByBeneficiaryAsync(string beneficiaryId);

    /// <summary>Borra estos pedidos (los que el dispositivo de la persona tiene en su historial). Devuelve cuántos.</summary>
    Task<int> DeleteByIdsAsync(IReadOnlyCollection<Guid> ids);
}

public interface IContactStore
{
    /// <summary>Da de alta a una persona. Devuelve su identificador GoMad y su clave (la clave solo se ve esta vez).</summary>
    Task<(string Id, string Token)> CreateBeneficiaryAsync(string? name);

    /// <summary>Contactos de la persona (pendientes y aceptados). Null si la clave no es correcta.</summary>
    Task<List<ContactView>?> GetContactsAsync(string beneficiaryId, string token);

    /// <summary>Acepta o rechaza (o quita, si ya estaba aceptado). "unauthorized", "notfound" u "ok".</summary>
    Task<string> DecideAsync(string beneficiaryId, string token, Guid requestId, bool accept);

    /// <summary>Un familiar pide ser contacto. "notfound", "toomany" u "ok" (con su id y su clave).</summary>
    Task<(string Result, Guid Id, string Token)> CreateRequestAsync(NewContactRequest req);

    /// <summary>Estado de una solicitud para quien la hizo (y el nombre de la persona si ya la ha aceptado).</summary>
    Task<object?> GetRequestStatusAsync(Guid requestId, string token);

    /// <summary>Contactos aceptados de varias personas a la vez (para la lista de los voluntarios).</summary>
    Task<Dictionary<string, List<ContactView>>> GetAcceptedAsync(IEnumerable<string> beneficiaryIds);

    /// <summary>
    /// Derecho de supresión: borra a la persona y todas sus solicitudes de contacto. "unauthorized" si la clave no
    /// es correcta, "ok" si se ha borrado.
    /// </summary>
    Task<string> DeleteBeneficiaryAsync(string beneficiaryId, string token);

    /// <summary>Plazo de conservación: borra las solicitudes rechazadas creadas antes de esa fecha. Devuelve cuántas.</summary>
    Task<int> DeleteRejectedBeforeAsync(DateTime createdBefore);
}

/// <summary>
/// Sesiones abiertas de voluntarios. En memoria basta con un solo servidor; en la nube (varias instancias que se
/// apagan y encienden solas) tienen que guardarse fuera, o los voluntarios tendrían que volver a entrar cada dos por tres.
/// </summary>
public interface ISessionStore
{
    /// <param name="key">Hash del token (el token en claro nunca se guarda).</param>
    Task SaveAsync(string key, VolunteerSession session);
    Task<VolunteerSession?> FindAsync(string key);
    Task RemoveAsync(string key);
}

/// <summary>Fechas siempre en UTC (Firestore las rechaza si no lo están y así no hay líos con el horario de verano).</summary>
public static class UtcDates
{
    public static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        _ => value.ToUniversalTime(),
    };
}
