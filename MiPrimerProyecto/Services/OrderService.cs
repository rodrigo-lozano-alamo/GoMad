using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace GoMad.Services;

/// <summary>
/// Pedido de una persona. Se entrega en su dirección (<see cref="Street"/> y <see cref="PostalCode"/>).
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
    /// <summary>No se pudo enviar (sin internet): se reintentará automáticamente.</summary>
    public bool Pending { get; init; }

    /// <summary>Un voluntario ya lo ha entregado.</summary>
    public bool Delivered { get; init; }

    [JsonIgnore]
    public string CreatedAtDisplay => CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    [JsonIgnore]
    public string AddressDisplay => $"{Street} · CP {PostalCode}";

    [JsonIgnore]
    public string PhoneDisplay => UserProfile.FormatPhone(Phone);

    /// <summary>Nombre para mostrar (los pedidos antiguos no lo guardaban).</summary>
    [JsonIgnore]
    public string NameDisplay => string.IsNullOrWhiteSpace(Name) ? "Sin nombre" : Name;

    [JsonIgnore]
    public string StatusDisplay =>
        Delivered ? "✔ Entregado"
        : SentToServer ? "📨 Enviado a los voluntarios"
        : Pending ? "⏳ Se enviará solo en cuanto haya internet"
        : "📱 Guardado en este teléfono";
}

public enum SendResult
{
    /// <summary>El servidor ha recibido el pedido.</summary>
    Sent,
    /// <summary>No hay servidor configurado: el pedido solo se ha guardado en el dispositivo.</summary>
    SavedOnDevice,
    /// <summary>No se ha podido enviar ahora, pero queda guardado y se enviará solo más tarde.</summary>
    Queued,
    /// <summary>No se ha podido ni enviar ni guardar.</summary>
    Failed,
}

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
}

public sealed record OrdersResult(ServerStatus Status, IReadOnlyList<Order> Orders);

/// <summary>
/// Envía los pedidos al servidor (si hay uno configurado en <see cref="AppConfig.OrdersApiUrl"/>),
/// guarda una copia en el dispositivo y reintenta los que no se pudieron enviar.
/// </summary>
public static class OrderService
{
    /// <summary>Máximo de pedidos que se guardan en el teléfono (los más antiguos se descartan).</summary>
    const int MaxStoredOrders = 200;


    static readonly HttpClient Http = CreateHttpClient();

    static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        // Si el servidor se expone con un túnel de VS Code (devtunnels.ms), evita su página de aviso.
        // En cualquier otro servidor esta cabecera simplemente se ignora.
        http.DefaultRequestHeaders.Add("X-Tunnel-Skip-AntiPhishing-Page", "true");
        return http;
    }
    static readonly SemaphoreSlim FileLock = new(1, 1);
    static readonly SemaphoreSlim RetryLock = new(1, 1);
    static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "pedidos.json");

    public static bool HasServer => !string.IsNullOrWhiteSpace(AppConfig.OrdersApiUrl);
    static string ServerUrl => AppConfig.OrdersApiUrl.TrimEnd('/');

    public static Order Create(string text, UserProfile profile) => new(
        Guid.NewGuid(),
        DateTime.UtcNow,
        text.Trim(),
        profile.Name,
        profile.Phone,
        profile.PostalCode,
        profile.Street,
        SentToServer: false);

    // ───────────── Persona que pide ─────────────

    public static async Task<SendResult> SendAsync(Order order)
    {
        if (!HasServer)
            return await TryAddLocalAsync(order) ? SendResult.SavedOnDevice : SendResult.Failed;

        if (await TryPostAsync(order))
        {
            // El pedido ya está en el servidor: si la copia local falla no es un error para la persona.
            await TryAddLocalAsync(order with { SentToServer = true });
            return SendResult.Sent;
        }

        return await TryAddLocalAsync(order with { Pending = true }) ? SendResult.Queued : SendResult.Failed;
    }

    /// <summary>
    /// Reintenta enviar los pedidos que se quedaron sin enviar. Seguro de llamar en cualquier momento
    /// y desde cualquier sitio (nunca lanza excepciones). Devuelve cuántos se han enviado.
    /// </summary>
    public static async Task<int> RetryPendingAsync()
    {
        if (!HasServer || !await RetryLock.WaitAsync(0))
            return 0; // Sin servidor o ya hay un reintento en marcha.

        try
        {
            var pending = (await GetLocalAsync()).Where(o => o.Pending).ToList();
            var sent = new HashSet<Guid>();
            foreach (var order in pending)
            {
                if (!await TryPostAsync(order))
                    break; // Si uno falla, seguramente sigue sin haber conexión.
                sent.Add(order.Id);
            }

            if (sent.Count > 0)
            {
                await TryUpdateLocalAsync(orders =>
                {
                    for (int i = 0; i < orders.Count; i++)
                        if (sent.Contains(orders[i].Id))
                            orders[i] = orders[i] with { SentToServer = true, Pending = false };
                    return true;
                });
            }
            return sent.Count;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OrderService] Error al reintentar: {ex.Message}");
            return 0;
        }
        finally
        {
            RetryLock.Release();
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
            using var response = await Http.PostAsJsonAsync($"{ServerUrl}/interpretar", new InterpretRequest(text),
                OrderJsonContext.Default.InterpretRequest, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return null;
            return await response.Content.ReadFromJsonAsync(OrderJsonContext.Default.OrderInterpretation, timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            Debug.WriteLine($"[OrderService] No se pudo interpretar el pedido: {ex.Message}");
            return null;
        }
    }

    // ───────────── Voluntarios ─────────────

    /// <summary>
    /// Pedidos pendientes de entregar de su municipio. Con servidor se leen de allí (necesita la sesión de voluntario);
    /// sin servidor, los de este dispositivo (útil solo para probar).
    /// </summary>
    public static async Task<OrdersResult> GetPendingDeliveriesAsync(string? sessionToken)
    {
        if (!HasServer)
        {
            var local = (await GetLocalAsync()).Where(o => !o.Delivered).ToList();
            return new(ServerStatus.NotConfigured, local);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ServerUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken ?? string.Empty);
            using var response = await Http.SendAsync(request);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(ServerStatus.Unauthorized, []);
            if (!response.IsSuccessStatusCode)
            {
                Debug.WriteLine($"[OrderService] El servidor respondió {(int)response.StatusCode}");
                return new(ServerStatus.Unreachable, []);
            }

            var orders = await response.Content.ReadFromJsonAsync(OrderJsonContext.Default.ListOrder) ?? [];
            return new(ServerStatus.Ok, orders.Where(o => !o.Delivered).OrderByDescending(o => o.CreatedAt).ToList());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            Debug.WriteLine($"[OrderService] No se pudieron leer los pedidos del servidor: {ex.Message}");
            return new(ServerStatus.Unreachable, []);
        }
    }

    /// <summary>Marca un pedido como entregado (en el servidor si lo hay y, si existe, también en local).</summary>
    public static async Task<ServerStatus> MarkDeliveredAsync(Order order, string? sessionToken)
    {
        var status = ServerStatus.NotConfigured;
        if (HasServer)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Patch, $"{ServerUrl}/{order.Id}")
                {
                    Content = JsonContent.Create(new DeliveryUpdate(true), OrderJsonContext.Default.DeliveryUpdate),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken ?? string.Empty);
                using var response = await Http.SendAsync(request);

                status = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ServerStatus.Unauthorized,
                    HttpStatusCode.NotFound => ServerStatus.NotFound,
                    _ when response.IsSuccessStatusCode => ServerStatus.Ok,
                    _ => ServerStatus.Unreachable,
                };
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Debug.WriteLine($"[OrderService] No se pudo marcar como entregado: {ex.Message}");
                status = ServerStatus.Unreachable;
            }

            if (status != ServerStatus.Ok)
                return status;
        }

        await TryUpdateLocalAsync(orders =>
        {
            var index = orders.FindIndex(o => o.Id == order.Id);
            if (index < 0)
                return false;
            orders[index] = orders[index] with { Delivered = true };
            return true;
        });
        return status;
    }

    /// <summary>
    /// «Borrar mis datos»: borra del servidor los pedidos de este teléfono (POST /pedidos/borrar) y después todo lo
    /// guardado en el teléfono (perfil, historial, sesión de voluntario). Devuelve false si no ha podido hablar con el
    /// servidor; en ese caso no borra nada.
    /// </summary>
    public static async Task<bool> DeleteMyDataAsync()
    {
        var ids = (await GetLocalAsync()).Select(o => o.Id).ToList();
        if (HasServer && ids.Count > 0)
        {
            try
            {
                using var response = await Http.PostAsJsonAsync($"{ServerUrl}/borrar", new DeleteOrdersRequest(ids),
                    OrderJsonContext.Default.DeleteOrdersRequest);
                if (!response.IsSuccessStatusCode)
                    return false;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Debug.WriteLine($"[OrderService] No se pudieron borrar los pedidos del servidor: {ex.Message}");
                return false;
            }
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
        return true;
    }

    /// <summary>Raíz de la API: OrdersApiUrl sin el "/pedidos" final ("https://api.gomad.es/pedidos" → "https://api.gomad.es").</summary>
    static string ApiBaseUrl => ServerUrl.EndsWith("/pedidos", StringComparison.OrdinalIgnoreCase) ? ServerUrl[..^"/pedidos".Length] : ServerUrl;

    /// <summary>Inicia sesión de voluntario (POST /voluntarios/sesion). Nunca lanza excepciones.</summary>
    public static async Task<(VolunteerLoginStatus Status, VolunteerSession? Session)> LoginVolunteerAsync(string user, string password, string municipality)
    {
        try
        {
            using var response = await Http.PostAsJsonAsync($"{ApiBaseUrl}/voluntarios/sesion",
                new VolunteerLogin(user.Trim(), password, municipality.Trim()), OrderJsonContext.Default.VolunteerLogin);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var error = await response.Content.ReadFromJsonAsync(OrderJsonContext.Default.LoginError);
                return (error?.Error == "municipio" ? VolunteerLoginStatus.WrongMunicipality : VolunteerLoginStatus.WrongCredentials, null);
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return (VolunteerLoginStatus.TooManyAttempts, null);
            if (!response.IsSuccessStatusCode)
                return (VolunteerLoginStatus.Unreachable, null);

            var session = await response.Content.ReadFromJsonAsync(OrderJsonContext.Default.VolunteerSession);
            return session is { Token.Length: > 0 } ? (VolunteerLoginStatus.Ok, session) : (VolunteerLoginStatus.Unreachable, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            Debug.WriteLine($"[OrderService] No se pudo iniciar sesión: {ex.Message}");
            return (VolunteerLoginStatus.Unreachable, null);
        }
    }

    /// <summary>Cierra la sesión en el servidor (si falla da igual: el teléfono la olvida igualmente).</summary>
    public static async Task LogoutVolunteerAsync(string token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{ApiBaseUrl}/voluntarios/sesion");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await Http.SendAsync(request);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Debug.WriteLine($"[OrderService] No se pudo cerrar la sesión: {ex.Message}");
        }
    }

    // ───────────── Internos ─────────────

    static async Task<bool> TryPostAsync(Order order)
    {
        try
        {
            using var response = await Http.PostAsJsonAsync(ServerUrl, order, OrderJsonContext.Default.Order);
            if (response.IsSuccessStatusCode)
                return true;
            Debug.WriteLine($"[OrderService] El servidor respondió {(int)response.StatusCode}");
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Debug.WriteLine($"[OrderService] Error de red: {ex.Message}");
            return false;
        }
    }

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

public sealed record DeliveryUpdate(bool Delivered);

public enum VolunteerLoginStatus { Ok, WrongCredentials, WrongMunicipality, TooManyAttempts, Unreachable }

public sealed record VolunteerLogin(string Usuario, string Contrasena, string Municipio);
public sealed record LoginError(string? Error);

/// <summary>Sesión de voluntario que devuelve el servidor (dura 12 horas).</summary>
public sealed record VolunteerSession(string Token, string Usuario, string Municipio, string NombreMunicipio);

public sealed record DeleteOrdersRequest(List<Guid> Ids);

public sealed record InterpretRequest(string Texto);
public sealed record OrderItem(string Producto, string? Cantidad);

/// <summary>Respuesta de POST /pedidos/interpretar (mismo formato que GoMad.Server.Ia.OrderInterpretation).</summary>
public sealed record OrderInterpretation(string Tipo, List<OrderItem>? Productos, string? TextoCorregido, string? Respuesta, string? Motor)
{
    public bool IsOrder => Tipo == "pedido";
    public bool IsNotAnOrder => Tipo == "no_es_pedido";
    public bool IsUnclear => Tipo == "dudoso";
}

/// <summary>
/// Serialización JSON generada en compilación: funciona aunque Release recorte código
/// (Android/iOS) y es más rápida. Usa camelCase (formato web) y lee también los ficheros
/// antiguos en PascalCase porque no distingue mayúsculas.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Order))]
[JsonSerializable(typeof(List<Order>))]
[JsonSerializable(typeof(DeliveryUpdate))]
[JsonSerializable(typeof(VolunteerLogin))]
[JsonSerializable(typeof(LoginError))]
[JsonSerializable(typeof(VolunteerSession))]
[JsonSerializable(typeof(DeleteOrdersRequest))]
[JsonSerializable(typeof(InterpretRequest))]
[JsonSerializable(typeof(OrderInterpretation))]
internal partial class OrderJsonContext : JsonSerializerContext;
