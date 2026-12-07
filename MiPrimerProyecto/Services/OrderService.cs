using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace GoMad.Services;

/// <summary>
/// Pedido de una persona, tal y como se guarda en su teléfono. Se entrega en su dirección.
/// </summary>
public record Order(
    Guid Id,
    DateTime CreatedAt,
    string Text,
    string? Name,
    string Phone,
    string PostalCode,
    string Street,
    bool SentToServer)
{
    /// <summary>Piso y puerta («2º B»).</summary>
    public string? Floor { get; init; }

    /// <summary>Indicaciones para llegar (urbanización, cómo llamar al timbre…).</summary>
    public string? Directions { get; init; }

    /// <summary>Identificador GoMad (contactos de emergencia): el voluntario podrá llamar a sus contactos.</summary>
    public string? BeneficiaryId { get; init; }

    /// <summary>No se pudo enviar (sin internet): se reintentará automáticamente.</summary>
    public bool Pending { get; init; }

    /// <summary>Un voluntario ya lo ha entregado.</summary>
    public bool Delivered { get; init; }

    /// <summary>Estado según el servidor: "pendiente", "aceptado", "entregado" o "cancelado" (null = aún no se sabe).</summary>
    public string? Status { get; init; }

    /// <summary>Nombre del voluntario que lo lleva («Lucía»).</summary>
    public string? VolunteerName { get; init; }

    /// <summary>El servidor no lo ha admitido (zona sin servicio, producto excluido…): por qué. Ya no se reintenta.</summary>
    public string? RejectedReason { get; init; }

    [JsonIgnore]
    public bool IsDelivered => Delivered || Status == OrderStatus.Delivered;

    [JsonIgnore]
    public bool IsCancelled => Status == OrderStatus.Cancelled;

    /// <summary>Esperando a un voluntario o con un voluntario en camino (hay que preguntar al servidor cómo va).</summary>
    [JsonIgnore]
    public bool IsInProgress => SentToServer && !IsDelivered && !IsCancelled;

    /// <summary>Se puede cancelar desde la app: enviado y sin voluntario todavía (pregunta 4.7).</summary>
    [JsonIgnore]
    public bool CanCancel => IsInProgress && Status is null or OrderStatus.Pending;

    [JsonIgnore]
    public string CreatedAtDisplay => CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    [JsonIgnore]
    public string AddressDisplay => $"{Street}{(string.IsNullOrWhiteSpace(Floor) ? "" : ", " + Floor)} · CP {PostalCode}";

    [JsonIgnore]
    public string PhoneDisplay => UserProfile.FormatPhone(Phone);

    /// <summary>Nombre para mostrar (los pedidos antiguos no lo guardaban).</summary>
    [JsonIgnore]
    public string NameDisplay => string.IsNullOrWhiteSpace(Name) ? "Sin nombre" : Name;

    [JsonIgnore]
    public string StatusDisplay =>
        RejectedReason is not null ? $"✖ No se ha enviado: {RejectedReason}"
        : IsCancelled ? "✖ Cancelado"
        : IsDelivered ? "✔ Entregado"
        : Status == OrderStatus.Accepted ? $"🙋 {VolunteerName ?? "Un voluntario"} te lo lleva"
        : SentToServer ? "📨 Enviado. Esperando a que un voluntario lo coja"
        : Pending ? "⏳ Se enviará solo en cuanto haya internet"
        : "📱 Guardado en este teléfono";
}

public static class OrderStatus
{
    public const string Pending = "pendiente";
    public const string Accepted = "aceptado";
    public const string Delivered = "entregado";
    public const string Cancelled = "cancelado";
}

public enum SendResult
{
    /// <summary>El servidor ha recibido el pedido.</summary>
    Sent,
    /// <summary>No hay servidor configurado: el pedido solo se ha guardado en el dispositivo.</summary>
    SavedOnDevice,
    /// <summary>No se ha podido enviar ahora, pero queda guardado y se enviará solo más tarde.</summary>
    Queued,
    /// <summary>El servidor no lo admite (zona sin servicio, producto excluido…): hay que cambiarlo.</summary>
    Rejected,
    /// <summary>No se ha podido ni enviar ni guardar.</summary>
    Failed,
}

/// <param name="Message">Con <see cref="SendResult.Sent"/>, cuándo llegará; con <see cref="SendResult.Rejected"/>, por qué.</param>
/// <param name="Message">Cuándo llegará (o, si se ha rechazado, por qué).</param>
/// <param name="Notice">Lo que se ha quitado del pedido porque GoMad no puede llevarlo («He quitado el tabaco…»).</param>
public sealed record SendOutcome(SendResult Result, string? Message = null, string? Notice = null);

/// <param name="Sent">Pedidos que estaban guardados sin internet y ya se han enviado.</param>
/// <param name="Rejection">Si el servidor ha rechazado alguno, por qué.</param>
public sealed record RetryOutcome(int Sent, string? Rejection);

/// <summary>Un pedido ha cambiado de estado desde la última vez (para avisar a la persona).</summary>
public sealed record StatusChange(Order Before, Order After);

public enum CancelResult { Cancelled, AlreadyAccepted, Unreachable, NotFound }

public enum ServerStatus
{
    Ok,
    /// <summary>No hay servidor: se trabaja solo con los pedidos de este dispositivo.</summary>
    NotConfigured,
    /// <summary>La sesión de voluntario no es válida o ha caducado.</summary>
    Unauthorized,
    /// <summary>No se ha podido conectar (sin internet, servidor caído...).</summary>
    Unreachable,
    /// <summary>El pedido ya no existe en el servidor.</summary>
    NotFound,
    /// <summary>No se puede hacer (otro voluntario lo lleva, ya está entregado…): el servidor explica por qué.</summary>
    Refused,
}

/// <summary>
/// Pedidos de la persona: los envía al servidor (si hay uno configurado en <see cref="AppConfig.OrdersApiUrl"/>),
/// guarda una copia en el dispositivo, reintenta los que no se pudieron enviar y pregunta cómo van.
/// </summary>
public static class OrderService
{
    /// <summary>Máximo de pedidos que se guardan en el teléfono (los más antiguos se descartan).</summary>
    const int MaxStoredOrders = 200;

    static readonly SemaphoreSlim FileLock = new(1, 1);
    static readonly SemaphoreSlim RetryLock = new(1, 1);
    static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "pedidos.json");

    public static bool HasServer => Api.HasServer;
    static HttpClient Http => Api.Http;

    public static Order Create(string text, UserProfile profile, string? beneficiaryId) => new(
        Guid.NewGuid(),
        DateTime.UtcNow,
        text.Trim(),
        profile.Name,
        profile.Phone,
        profile.PostalCode,
        profile.Street,
        SentToServer: false)
    {
        Floor = string.IsNullOrWhiteSpace(profile.Floor) ? null : profile.Floor,
        BeneficiaryId = beneficiaryId,
    };

    // ───────────── Enviar ─────────────

    public static async Task<SendOutcome> SendAsync(Order order)
    {
        if (!HasServer)
            return new(await TryAddLocalAsync(order) ? SendResult.SavedOnDevice : SendResult.Failed);

        var (post, message, created) = await TryPostAsync(order);
        switch (post)
        {
            case PostResult.Ok:
                // El pedido ya está en el servidor: si la copia local falla no es un error para la persona.
                // Se guarda tal y como lo verá el voluntario (sin lo que se haya quitado, como el tabaco).
                var text = string.IsNullOrWhiteSpace(created?.Texto) ? order.Text : created.Texto;
                await TryAddLocalAsync(order with { Text = text, SentToServer = true, Status = OrderStatus.Pending });
                return new(SendResult.Sent, message, created?.Aviso);
            case PostResult.Rejected:
                return new(SendResult.Rejected, message);
            default:
                return new(await TryAddLocalAsync(order with { Pending = true }) ? SendResult.Queued : SendResult.Failed);
        }
    }

    /// <summary>
    /// Reintenta enviar los pedidos que se quedaron sin enviar. Seguro de llamar en cualquier momento
    /// y desde cualquier sitio (nunca lanza excepciones).
    /// </summary>
    public static async Task<RetryOutcome> RetryPendingAsync()
    {
        if (!HasServer || !await RetryLock.WaitAsync(0))
            return new(0, null); // Sin servidor o ya hay un reintento en marcha.

        try
        {
            var pending = (await GetLocalAsync()).Where(o => o.Pending).ToList();
            var sent = new Dictionary<Guid, string?>(); // Id → texto final (sin lo que el servidor haya quitado).
            var rejected = new Dictionary<Guid, string>();
            foreach (var order in pending)
            {
                var (post, message, created) = await TryPostAsync(order);
                if (post == PostResult.Offline)
                    break; // Si uno falla, seguramente sigue sin haber conexión.
                if (post == PostResult.Ok)
                    sent[order.Id] = created?.Texto;
                else
                    rejected[order.Id] = message ?? "revisa el pedido y vuelve a hacerlo.";
            }

            if (sent.Count + rejected.Count > 0)
            {
                await TryUpdateLocalAsync(orders =>
                {
                    for (int i = 0; i < orders.Count; i++)
                    {
                        if (sent.TryGetValue(orders[i].Id, out var finalText))
                            orders[i] = orders[i] with
                            {
                                Text = string.IsNullOrWhiteSpace(finalText) ? orders[i].Text : finalText,
                                SentToServer = true,
                                Pending = false,
                                Status = OrderStatus.Pending,
                            };
                        else if (rejected.TryGetValue(orders[i].Id, out var reason))
                            orders[i] = orders[i] with { Pending = false, RejectedReason = reason };
                    }
                    return true;
                });
            }
            return new(sent.Count, rejected.Values.FirstOrDefault());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OrderService] Error al reintentar: {ex.Message}");
            return new(0, null);
        }
        finally
        {
            RetryLock.Release();
        }
    }

    // ───────────── Cómo van mis pedidos ─────────────

    /// <summary>
    /// Pregunta al servidor cómo van los pedidos en curso (POST /pedidos/estado), guarda el estado nuevo y devuelve
    /// los que han cambiado, para avisar a la persona («Lucía te lleva tu pedido»). Nunca lanza excepciones.
    /// </summary>
    public static async Task<IReadOnlyList<StatusChange>> RefreshStatusesAsync()
    {
        if (!HasServer)
            return [];
        try
        {
            var inProgress = (await GetLocalAsync()).Where(o => o.IsInProgress).Take(50).ToList();
            if (inProgress.Count == 0)
                return [];

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{Api.OrdersUrl}/estado")
            {
                Content = JsonContent.Create(new OrderStatusRequest([.. inProgress.Select(o => o.Id)]), OrderJsonContext.Default.OrderStatusRequest),
            };
            request.Headers.Add("X-Client-Key", await DeviceKey.GetAsync());
            using var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                return [];
            var statuses = await Api.ReadAsync(response, OrderJsonContext.Default.ListOrderStatusView) ?? [];

            var changes = new List<StatusChange>();
            await TryUpdateLocalAsync(orders =>
            {
                foreach (var s in statuses)
                {
                    var index = orders.FindIndex(o => o.Id == s.Id);
                    if (index < 0)
                        continue;
                    var before = orders[index];
                    var after = before with
                    {
                        Status = s.Estado,
                        VolunteerName = s.Voluntario,
                        Delivered = before.Delivered || s.Estado == OrderStatus.Delivered,
                    };
                    if (after.Status != before.Status || after.VolunteerName != before.VolunteerName)
                    {
                        orders[index] = after;
                        changes.Add(new(before, after));
                    }
                }
                return changes.Count > 0;
            });
            return changes;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[OrderService] No se pudo consultar el estado: {ex.Message}");
            return [];
        }
    }

    /// <summary>Cancela un pedido que todavía no ha aceptado ningún voluntario (pregunta 4.7).</summary>
    public static async Task<(CancelResult Result, string? Message)> CancelAsync(Order order)
    {
        if (!HasServer || !order.SentToServer)
        {
            // Sin servidor (o aún sin enviar): basta con quitarlo de la cola del teléfono.
            await SetLocalAsync(order.Id, o => o with { Pending = false, Status = OrderStatus.Cancelled });
            return (CancelResult.Cancelled, null);
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{Api.OrdersUrl}/{order.Id}/cancelar");
            request.Headers.Add("X-Client-Key", await DeviceKey.GetAsync());
            using var response = await Http.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                await SetLocalAsync(order.Id, o => o with { Status = OrderStatus.Cancelled });
                return (CancelResult.Cancelled, null);
            }
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                var message = await Api.ReadMessageAsync(response);
                _ = RefreshStatusesAsync(); // Para que aparezca quién lo lleva.
                return (CancelResult.AlreadyAccepted, message);
            }
            return (response.StatusCode == HttpStatusCode.NotFound ? CancelResult.NotFound : CancelResult.Unreachable, null);
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[OrderService] No se pudo cancelar: {ex.Message}");
            return (CancelResult.Unreachable, null);
        }
    }

    /// <summary>Pedidos guardados en este dispositivo, del más reciente al más antiguo.</summary>
    public static async Task<IReadOnlyList<Order>> GetLocalAsync()
    {
        await FileLock.WaitAsync();
        try
        {
            return await ReadFileAsync();
        }
        finally
        {
            FileLock.Release();
        }
    }

    // ───────────── Registro e interpretación ─────────────

    /// <summary>
    /// ¿GoMad reparte en este código postal? (GET /zonas/{cp}). null si no hay servidor o no responde: en ese caso
    /// se deja continuar y el servidor lo comprobará al enviar el pedido.
    /// </summary>
    public static async Task<ZoneCheck?> CheckZoneAsync(string postalCode)
    {
        if (!HasServer)
            return null;
        try
        {
            using var response = await Http.GetAsync($"{Api.BaseUrl}/zonas/{Uri.EscapeDataString(postalCode)}");
            return response.IsSuccessStatusCode ? await Api.ReadAsync(response, OrderJsonContext.Default.ZoneCheck) : null;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[OrderService] No se pudo comprobar la zona: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Pregunta al servidor qué ha querido decir la persona: si es un pedido, qué productos pide y qué decirle
    /// (POST /pedidos/interpretar, ver GoMad.Server/Ia). Devuelve null si no hay servidor o no responde: en ese caso
    /// la app sigue como siempre (añade lo oído y la persona lo revisa). Nunca lanza excepciones.
    /// </summary>
    public static async Task<OrderInterpretation?> InterpretAsync(string text)
    {
        if (!HasServer)
            return null;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response = await Http.PostAsJsonAsync($"{Api.OrdersUrl}/interpretar", new InterpretRequest(text),
                OrderJsonContext.Default.InterpretRequest, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return null;
            return await response.Content.ReadFromJsonAsync(OrderJsonContext.Default.OrderInterpretation, timeout.Token);
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[OrderService] No se pudo interpretar el pedido: {ex.Message}");
            return null;
        }
    }

    // ───────────── Borrar mis datos ─────────────

    /// <summary>
    /// «Borrar mis datos»: borra del servidor los pedidos de este registro (POST /pedidos/borrar con su clave) y su
    /// identificador GoMad con sus contactos de emergencia, y después todo lo guardado en el teléfono (perfil,
    /// historial, sesión de voluntario). Devuelve false si no ha podido hablar con el servidor; en ese caso no borra nada.
    /// </summary>
    public static async Task<bool> DeleteMyDataAsync()
    {
        if (HasServer)
        {
            var ids = (await GetLocalAsync()).Select(o => o.Id).ToList();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{Api.OrdersUrl}/borrar")
                {
                    Content = JsonContent.Create(new DeleteOrdersRequest(ids), OrderJsonContext.Default.DeleteOrdersRequest),
                };
                request.Headers.Add("X-Client-Key", await DeviceKey.GetAsync());
                using var response = await Http.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                    return false;
            }
            catch (Exception ex) when (Api.IsNetworkError(ex))
            {
                Debug.WriteLine($"[OrderService] No se pudieron borrar los pedidos del servidor: {ex.Message}");
                return false;
            }

            if (!await ContactService.DeleteBeneficiaryAsync())
                return false;
        }

        await FileLock.WaitAsync();
        try
        {
            if (File.Exists(FilePath))
                File.Delete(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[OrderService] No se pudo borrar el historial: {ex.Message}");
        }
        finally
        {
            FileLock.Release();
        }

        Preferences.Default.Clear();
        try
        {
            SecureStorage.Default.RemoveAll();
        }
        catch (Exception)
        {
        }
        DeviceKey.Forget();
        return true;
    }

    // ───────────── Internos ─────────────

    enum PostResult { Ok, Rejected, Offline }

    static async Task<(PostResult Result, string? Message, OrderCreated? Created)> TryPostAsync(Order order)
    {
        try
        {
            var body = new NewOrderRequest(order.Id, order.CreatedAt, order.Text, order.Name, order.Phone, order.PostalCode,
                order.Street, order.Floor, null, order.BeneficiaryId, await DeviceKey.GetAsync());
            using var response = await Http.PostAsJsonAsync(Api.OrdersUrl, body, OrderJsonContext.Default.NewOrderRequest);
            if (response.IsSuccessStatusCode)
            {
                var created = await Api.ReadAsync(response, OrderJsonContext.Default.OrderCreated);
                return (PostResult.Ok, created?.MensajeEntrega, created);
            }
            if (response.StatusCode is HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest)
            {
                return (PostResult.Rejected, await Api.ReadMessageAsync(response)
                    ?? "Hay algún dato que no es correcto. Revisa «Mis datos» y vuelve a intentarlo.", null);
            }
            Debug.WriteLine($"[OrderService] El servidor respondió {(int)response.StatusCode}");
            return (PostResult.Offline, null, null);
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[OrderService] Error de red: {ex.Message}");
            return (PostResult.Offline, null, null);
        }
    }

    /// <summary>Marca como entregado en el historial del teléfono (modo de prueba sin servidor).</summary>
    internal static Task SetDeliveredLocallyAsync(Guid id) =>
        SetLocalAsync(id, o => o with { Delivered = true, Status = OrderStatus.Delivered });

    static Task<bool> SetLocalAsync(Guid id, Func<Order, Order> change) => TryUpdateLocalAsync(orders =>
    {
        var index = orders.FindIndex(o => o.Id == id);
        if (index < 0)
            return false;
        orders[index] = change(orders[index]);
        return true;
    });

    static Task<bool> TryAddLocalAsync(Order order) => TryUpdateLocalAsync(orders =>
    {
        orders.Insert(0, order);
        // Se descartan los más antiguos, pero nunca uno que aún no se ha enviado.
        while (orders.Count > MaxStoredOrders && orders.FindLastIndex(o => !o.Pending) is var last and >= 0)
            orders.RemoveAt(last);
        return true;
    });

    /// <summary>Lee, modifica y guarda el historial. <paramref name="mutate"/> devuelve false si no hay cambios.</summary>
    static async Task<bool> TryUpdateLocalAsync(Func<List<Order>, bool> mutate)
    {
        await FileLock.WaitAsync();
        try
        {
            var orders = await ReadFileAsync();
            if (!mutate(orders))
                return true;

            // Se escribe primero en un fichero temporal y luego se reemplaza:
            // si la app se cierra a mitad, no se corrompe el historial.
            var tempPath = FilePath + ".tmp";
            await using (var stream = File.Create(tempPath))
                await JsonSerializer.SerializeAsync(stream, orders, OrderJsonContext.Default.ListOrder);
            File.Move(tempPath, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[OrderService] No se pudo guardar el historial: {ex.Message}");
            return false;
        }
        finally
        {
            FileLock.Release();
        }
    }

    static async Task<List<Order>> ReadFileAsync()
    {
        if (!File.Exists(FilePath))
            return [];

        try
        {
            await using var stream = File.OpenRead(FilePath);
            return await JsonSerializer.DeserializeAsync(stream, OrderJsonContext.Default.ListOrder) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[OrderService] No se pudo leer el historial: {ex.Message}");
            return [];
        }
    }
}

// ───────────── Mensajes con el servidor (mismo formato que GoMad.Server) ─────────────

/// <summary>Cuerpo de POST /pedidos.</summary>
public sealed record NewOrderRequest(
    Guid Id, DateTime CreatedAt, string Text, string? Name, string Phone, string PostalCode, string Street,
    string? Floor, string? Directions, string? BeneficiaryId, string ClientKey);

/// <summary>Respuesta de POST /pedidos.</summary>
/// <param name="Texto">El pedido tal y como lo verá el voluntario.</param>
/// <param name="Aviso">Lo que el servidor ha quitado porque no se puede llevar, o null.</param>
public sealed record OrderCreated(Guid Id, string? Estado, string? MensajeEntrega, string? Texto = null, string? Aviso = null);

public sealed record OrderStatusRequest(List<Guid> Ids);

/// <summary>Cómo va un pedido (POST /pedidos/estado).</summary>
public sealed record OrderStatusView(Guid Id, string Estado, string? Voluntario);

/// <summary>Respuesta de GET /zonas/{cp}.</summary>
public sealed record ZoneCheck(bool Servida, string? Municipio, string? Mensaje);

/// <summary>Errores del servidor: un código y un mensaje para la persona.</summary>
public sealed record ServerError(string? Error, string? Mensaje);

public sealed record DeleteOrdersRequest(List<Guid> Ids);

public sealed record InterpretRequest(string Texto);
public sealed record OrderItem(string Producto, string? Cantidad);
public sealed record Exclusion(string Categoria, string Motivo);

/// <summary>Respuesta de POST /pedidos/interpretar (mismo formato que GoMad.Server.Ia.OrderInterpretation).</summary>
public sealed record OrderInterpretation(string Tipo, List<OrderItem>? Productos, string? TextoCorregido, string? Respuesta, string? Motor)
{
    /// <summary>Productos que GoMad no puede llevar (tabaco, lotería, butano, medicamentos con receta…).</summary>
    public List<Exclusion>? Excluidos { get; init; }

    public bool IsOrder => Tipo == "pedido";
    public bool IsNotAnOrder => Tipo == "no_es_pedido";
    public bool IsUnclear => Tipo == "dudoso";
    public bool HasExclusions => Excluidos is { Count: > 0 };
}

/// <summary>
/// Serialización JSON generada en compilación: funciona aunque Release recorte código
/// (Android/iOS) y es más rápida. Usa camelCase (formato web) y lee también los ficheros
/// antiguos en PascalCase porque no distingue mayúsculas.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Order))]
[JsonSerializable(typeof(List<Order>))]
[JsonSerializable(typeof(NewOrderRequest))]
[JsonSerializable(typeof(OrderCreated))]
[JsonSerializable(typeof(OrderStatusRequest))]
[JsonSerializable(typeof(List<OrderStatusView>))]
[JsonSerializable(typeof(ZoneCheck))]
[JsonSerializable(typeof(ServerError))]
[JsonSerializable(typeof(DeleteOrdersRequest))]
[JsonSerializable(typeof(InterpretRequest))]
[JsonSerializable(typeof(OrderInterpretation))]
[JsonSerializable(typeof(DeliveryUpdate))]
[JsonSerializable(typeof(IncidentReport))]
[JsonSerializable(typeof(VolunteerLogin))]
[JsonSerializable(typeof(LoginError))]
[JsonSerializable(typeof(VolunteerSession))]
[JsonSerializable(typeof(VolunteerOrder))]
[JsonSerializable(typeof(List<VolunteerOrder>))]
[JsonSerializable(typeof(VolunteerSummary))]
[JsonSerializable(typeof(BeneficiaryCredentials))]
[JsonSerializable(typeof(NewBeneficiary))]
[JsonSerializable(typeof(List<ContactView>))]
[JsonSerializable(typeof(ContactDecision))]
[JsonSerializable(typeof(NewContactRequest))]
[JsonSerializable(typeof(ContactRequestCredentials))]
[JsonSerializable(typeof(List<ContactRequestCredentials>))]
[JsonSerializable(typeof(ContactRequestStatus))]
internal partial class OrderJsonContext : JsonSerializerContext;
