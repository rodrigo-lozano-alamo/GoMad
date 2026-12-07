using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace GoMad.Services;

/// <summary>
/// Pedido tal y como lo ve un voluntario (GET /pedidos). Hasta que pulsa «Lo llevo yo» solo ve la lista de la compra,
/// el código postal y cuánto lleva esperando; al aceptarlo aparecen el nombre, el teléfono y la dirección.
/// </summary>
public sealed record VolunteerOrder(
    Guid Id,
    DateTime CreatedAt,
    string Text,
    string PostalCode,
    bool Delivered,
    DateTime? AcceptedAt,
    bool ContainsAlcohol,
    string? Estado,
    bool Mine,
    int HoursWaiting,
    string? Name,
    string? Phone,
    string? Street,
    string? Floor,
    string? Directions,
    List<EmergencyContact>? EmergencyContacts)
{
    [JsonIgnore] public bool IsAvailable => !Mine && !Delivered;
    [JsonIgnore] public bool IsMineInProgress => Mine && !Delivered;
    [JsonIgnore] public string NameDisplay => string.IsNullOrWhiteSpace(Name) ? "Sin nombre" : Name;
    [JsonIgnore] public string PhoneDisplay => UserProfile.FormatPhone(Phone ?? "");

    [JsonIgnore]
    public string AddressDisplay => Street is null
        ? $"CP {PostalCode}"
        : $"{Street}{(string.IsNullOrWhiteSpace(Floor) ? "" : ", " + Floor)} · CP {PostalCode}";

    [JsonIgnore] public bool HasDirections => !string.IsNullOrWhiteSpace(Directions);
    [JsonIgnore] public string DirectionsDisplay => $"🧭 {Directions}";

    [JsonIgnore]
    public string WaitingDisplay =>
        $"🕒 {CreatedAt.ToLocalTime():dd/MM HH:mm}" + (HoursWaiting >= 24 ? $" · ⚠ lleva {HoursWaiting} horas esperando" : "");

    [JsonIgnore] public bool HasContacts => EmergencyContacts is { Count: > 0 };

    [JsonIgnore]
    public string ContactsDisplay => HasContacts
        ? "🆘 Contactos de emergencia: " + string.Join(", ", EmergencyContacts!.Select(c => $"{c.Name} ({UserProfile.FormatPhone(c.Phone)})"))
        : "";

    /// <summary>Para el modo de prueba sin servidor: los pedidos del propio teléfono, como si fueran suyos.</summary>
    public static VolunteerOrder FromLocal(Order o) => new(o.Id, o.CreatedAt, o.Text, o.PostalCode, o.IsDelivered, null,
        false, o.Status, Mine: true, (int)(DateTime.UtcNow - o.CreatedAt).TotalHours, o.Name, o.Phone, o.Street, o.Floor,
        o.Directions, []);
}

public sealed record EmergencyContact(string Name, string Phone);

public sealed record VolunteerOrdersResult(ServerStatus Status, IReadOnlyList<VolunteerOrder> Orders);

/// <summary>Resultado de «Lo llevo yo», «Ya no puedo llevarlo» o «Entregado».</summary>
public sealed record VolunteerActionResult(ServerStatus Status, VolunteerOrder? Order = null, string? Message = null);

/// <summary>Sesión de voluntario que devuelve el servidor (dura 12 horas).</summary>
public sealed record VolunteerSession(string Token, string Usuario, string Municipio, string NombreMunicipio)
{
    /// <summary>Nombre que ve la persona («Lucía»).</summary>
    public string? Nombre { get; init; }

    /// <summary>Teléfono del coordinador de voluntarios del ayuntamiento (protocolo de entrega). Vacío si no hay.</summary>
    public string? TelefonoCoordinador { get; init; }
}

/// <summary>GET /voluntarios/resumen: pedidos entregados y horas (para los certificados de voluntariado).</summary>
public sealed record VolunteerSummary(string? Nombre, int Entregados, double Horas, string? TelefonoCoordinador);

public sealed record DeliveryUpdate(bool Delivered);
public sealed record IncidentReport(string Tipo, string? Nota);

public enum VolunteerLoginStatus { Ok, WrongCredentials, WrongMunicipality, TooManyAttempts, Unreachable }

public sealed record VolunteerLogin(string Usuario, string Contrasena, string Municipio);
public sealed record LoginError(string? Error);

/// <summary>Tipos de incidencia del protocolo de entrega (los mismos que el servidor).</summary>
public static class IncidentKind
{
    public const string Emergency = "emergencia";
    public const string NoAnswer = "no_abre";
    public const string NobodyReached = "sin_localizar";
    public const string Other = "otra";
}

/// <summary>Lo que hace el voluntario: ver pedidos, «Lo llevo yo», entregar, avisar de incidencias.</summary>
public static class VolunteerService
{
    static HttpClient Http => Api.Http;

    /// <summary>
    /// Pedidos disponibles de su municipio y los que lleva él. Sin servidor, los de este dispositivo (solo para probar).
    /// </summary>
    public static async Task<VolunteerOrdersResult> GetOrdersAsync(string? token)
    {
        if (!Api.HasServer)
        {
            var local = (await OrderService.GetLocalAsync()).Where(o => !o.IsDelivered && !o.IsCancelled).Select(VolunteerOrder.FromLocal).ToList();
            return new(ServerStatus.NotConfigured, local);
        }

        try
        {
            using var request = Authorized(HttpMethod.Get, Api.OrdersUrl, token);
            using var response = await Http.SendAsync(request);
            if (response.StatusCode is HttpStatusCode.Unauthorized)
                return new(ServerStatus.Unauthorized, []);
            if (!response.IsSuccessStatusCode)
                return new(ServerStatus.Unreachable, []);
            var orders = await Api.ReadAsync(response, OrderJsonContext.Default.ListVolunteerOrder);
            return orders is null ? new(ServerStatus.Unreachable, []) : new(ServerStatus.Ok, orders.Where(o => !o.Delivered).ToList());
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[VolunteerService] No se pudieron leer los pedidos: {ex.Message}");
            return new(ServerStatus.Unreachable, []);
        }
    }

    /// <summary>«Lo llevo yo»: el primero que lo pulsa se lo queda. Devuelve el pedido con los datos de entrega.</summary>
    public static Task<VolunteerActionResult> AcceptAsync(VolunteerOrder order, string? token) =>
        ActAsync(HttpMethod.Post, $"{Api.OrdersUrl}/{order.Id}/aceptar", token, null);

    /// <summary>«Ya no puedo llevarlo»: vuelve a la lista para que lo lleve otro.</summary>
    public static Task<VolunteerActionResult> ReleaseAsync(VolunteerOrder order, string? token) =>
        ActAsync(HttpMethod.Post, $"{Api.OrdersUrl}/{order.Id}/soltar", token, null);

    public static async Task<VolunteerActionResult> MarkDeliveredAsync(VolunteerOrder order, string? token)
    {
        if (!Api.HasServer)
        {
            await OrderService.SetDeliveredLocallyAsync(order.Id);
            return new(ServerStatus.NotConfigured);
        }
        return await ActAsync(HttpMethod.Patch, $"{Api.OrdersUrl}/{order.Id}", token,
            JsonContent.Create(new DeliveryUpdate(true), OrderJsonContext.Default.DeliveryUpdate));
    }

    /// <summary>Deja constancia de una incidencia del protocolo de entrega. Si no hay conexión no pasa nada grave.</summary>
    public static async Task<ServerStatus> ReportIncidentAsync(VolunteerOrder order, string kind, string? note, string? token)
    {
        if (!Api.HasServer)
            return ServerStatus.NotConfigured;
        var result = await ActAsync(HttpMethod.Post, $"{Api.OrdersUrl}/{order.Id}/incidencia", token,
            JsonContent.Create(new IncidentReport(kind, note), OrderJsonContext.Default.IncidentReport));
        return result.Status;
    }

    public static async Task<VolunteerSummary?> GetSummaryAsync(string? token)
    {
        if (!Api.HasServer)
            return null;
        try
        {
            using var request = Authorized(HttpMethod.Get, $"{Api.BaseUrl}/voluntarios/resumen", token);
            using var response = await Http.SendAsync(request);
            return response.IsSuccessStatusCode ? await Api.ReadAsync(response, OrderJsonContext.Default.VolunteerSummary) : null;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            return null;
        }
    }

    /// <summary>Inicia sesión de voluntario (POST /voluntarios/sesion). Nunca lanza excepciones.</summary>
    public static async Task<(VolunteerLoginStatus Status, VolunteerSession? Session)> LoginAsync(string user, string password, string municipality)
    {
        try
        {
            using var response = await Http.PostAsJsonAsync($"{Api.BaseUrl}/voluntarios/sesion",
                new VolunteerLogin(user.Trim(), password, municipality.Trim()), OrderJsonContext.Default.VolunteerLogin);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var error = await Api.ReadAsync(response, OrderJsonContext.Default.LoginError);
                return (error?.Error == "municipio" ? VolunteerLoginStatus.WrongMunicipality : VolunteerLoginStatus.WrongCredentials, null);
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return (VolunteerLoginStatus.TooManyAttempts, null);
            if (!response.IsSuccessStatusCode)
                return (VolunteerLoginStatus.Unreachable, null);

            var session = await Api.ReadAsync(response, OrderJsonContext.Default.VolunteerSession);
            return session is { Token.Length: > 0 } ? (VolunteerLoginStatus.Ok, session) : (VolunteerLoginStatus.Unreachable, null);
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[VolunteerService] No se pudo iniciar sesión: {ex.Message}");
            return (VolunteerLoginStatus.Unreachable, null);
        }
    }

    /// <summary>Cierra la sesión en el servidor (si falla da igual: el teléfono la olvida igualmente).</summary>
    public static async Task LogoutAsync(string token)
    {
        try
        {
            using var request = Authorized(HttpMethod.Delete, $"{Api.BaseUrl}/voluntarios/sesion", token);
            using var response = await Http.SendAsync(request);
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[VolunteerService] No se pudo cerrar la sesión: {ex.Message}");
        }
    }

    static HttpRequestMessage Authorized(HttpMethod method, string url, string? token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? string.Empty);
        return request;
    }

    static async Task<VolunteerActionResult> ActAsync(HttpMethod method, string url, string? token, HttpContent? content)
    {
        try
        {
            using var request = Authorized(method, url, token);
            request.Content = content;
            using var response = await Http.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return new(ServerStatus.Unauthorized);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new(ServerStatus.NotFound, null, await Api.ReadMessageAsync(response));
            if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
                return new(ServerStatus.Refused, null, await Api.ReadMessageAsync(response));
            if (!response.IsSuccessStatusCode)
                return new(ServerStatus.Unreachable);
            var order = response.StatusCode == HttpStatusCode.NoContent
                ? null
                : await Api.ReadAsync(response, OrderJsonContext.Default.VolunteerOrder);
            return new(ServerStatus.Ok, order);
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[VolunteerService] Error de red: {ex.Message}");
            return new(ServerStatus.Unreachable);
        }
    }
}
