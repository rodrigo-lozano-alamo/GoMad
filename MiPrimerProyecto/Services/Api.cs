using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Maui.Storage;

namespace GoMad.Services;

/// <summary>
/// Conexión con el servidor de GoMad (GoMad.Server), compartida por la persona que pide, los voluntarios y los
/// contactos de emergencia. Si no hay servidor configurado (<see cref="AppConfig.OrdersApiUrl"/> vacía), la app
/// funciona en modo de prueba, solo con el teléfono.
/// </summary>
static class Api
{
    public static readonly HttpClient Http = CreateHttpClient();

    static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        // Si el servidor se expone con un túnel de VS Code (devtunnels.ms), evita su página de aviso.
        // En cualquier otro servidor esta cabecera simplemente se ignora.
        http.DefaultRequestHeaders.Add("X-Tunnel-Skip-AntiPhishing-Page", "true");
        return http;
    }

    public static bool HasServer => !string.IsNullOrWhiteSpace(AppConfig.OrdersApiUrl);

    /// <summary>".../pedidos"</summary>
    public static string OrdersUrl => AppConfig.OrdersApiUrl.TrimEnd('/');

    /// <summary>Raíz de la API: OrdersApiUrl sin el "/pedidos" final ("https://api.gomad.es/pedidos" → "https://api.gomad.es").</summary>
    public static string BaseUrl => OrdersUrl.EndsWith("/pedidos", StringComparison.OrdinalIgnoreCase) ? OrdersUrl[..^"/pedidos".Length] : OrdersUrl;

    /// <summary>¿Es un fallo de red o de formato (no un error de programación)? Esos se tratan como «sin conexión».</summary>
    public static bool IsNetworkError(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException;

    /// <summary>Lee el «mensaje» que el servidor pone en sus errores (para enseñarlo o leerlo en voz alta tal cual).</summary>
    public static async Task<string?> ReadMessageAsync(HttpResponseMessage response)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync(OrderJsonContext.Default.ServerError);
            return string.IsNullOrWhiteSpace(error?.Mensaje) ? null : error.Mensaje;
        }
        catch (Exception ex) when (IsNetworkError(ex))
        {
            return null;
        }
    }

    public static async Task<T?> ReadAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> type)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync(type);
        }
        catch (Exception ex) when (IsNetworkError(ex))
        {
            Debug.WriteLine($"[Api] Respuesta no válida: {ex.Message}");
            return default;
        }
    }
}

/// <summary>
/// Clave secreta de este registro (pregunta S3): se crea al azar la primera vez y solo la guarda este teléfono. Con
/// ella la persona consulta el estado de sus pedidos, los cancela y los borra; nadie más puede hacerlo. En el
/// servidor solo se guarda su hash. Cuando haya pagos, el método de pago se ligará a este registro.
/// </summary>
static class DeviceKey
{
    const string StorageName = "GoMadClientKey";
    static string? cached;

    public static async Task<string> GetAsync()
    {
        if (cached is not null)
            return cached;

        // Cifrada (SecureStorage). Si el teléfono no lo permite, en las preferencias de la app: lo importante es no
        // perderla, porque sin ella no se ve el estado de los pedidos ya hechos.
        string? key = null;
        try
        {
            key = await SecureStorage.Default.GetAsync(StorageName);
        }
        catch (Exception)
        {
        }
        key ??= Preferences.Default.Get<string?>(StorageName, null);

        if (string.IsNullOrEmpty(key))
        {
            key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
                .Replace('+', '-').Replace('/', '_').TrimEnd('=');
            try
            {
                await SecureStorage.Default.SetAsync(StorageName, key);
            }
            catch (Exception)
            {
                Preferences.Default.Set(StorageName, key);
            }
        }
        return cached = key;
    }

    /// <summary>Al borrar los datos: la próxima vez será un registro nuevo.</summary>
    public static void Forget() => cached = null;
}
