namespace GoMad;

/// <summary>
/// Ajustes generales de la app en un único sitio.
/// </summary>
public static class AppConfig
{
    /// <summary>
    /// Teléfono al que llama el botón «Llamar para pedir ayuda» (dudas sobre la app, incidencias y quejas; nunca
    /// emergencias, que van al 112). Decisión del equipo (pregunta 8.1): de momento NO hay teléfono de ayuda y el botón
    /// no aparece. Cuando el ayuntamiento confirme uno (por ejemplo, el del coordinador de voluntarios), ponerlo aquí.
    /// </summary>
    public const string HelpPhoneNumber = "";

    /// <summary>¿Se enseña el botón «Llamar para pedir ayuda»?</summary>
    public static bool HasHelpPhone => !string.IsNullOrWhiteSpace(HelpPhoneNumber);

    /// <summary>
    /// Dirección del servidor de pedidos (proyecto GoMad.Server) cuando se compila en Debug (pruebas).
    /// Si se deja vacía, los pedidos solo se guardan en el propio dispositivo (modo de prueba).
    /// Ejemplos:
    ///   Túnel (puerto 8080):        "https://xxxx-8080.euw.devtunnels.ms/pedidos"  (URL del túnel + /pedidos)
    ///   Servidor local + emulador:  "http://10.0.2.2:8080/pedidos"   (Android)
    ///   Servidor local + Windows:   "http://localhost:8080/pedidos"
    /// </summary>
    const string DevelopmentApiUrl = "";

    /// <summary>
    /// Dirección del servidor en la nube, la que usa la app publicada en las tiendas (compilación Release).
    /// Siempre HTTPS. Ejemplo: "https://gomad-servidor-xxxxx-ew.a.run.app/pedidos" o "https://api.gomad.es/pedidos".
    /// ⚠ Rellenar antes de publicar: vacía, la app de la tienda funcionaría solo en modo de prueba.
    /// </summary>
    const string ProductionApiUrl = "";

    /// <summary>
    /// Servidor de pedidos: enviar (POST), interpretar (POST /interpretar), leer y marcar entregados (voluntarios).
    /// </summary>
#if DEBUG
    public const string OrdersApiUrl = DevelopmentApiUrl;
#else
    public const string OrdersApiUrl = ProductionApiUrl;
#endif

    /// <summary>
    /// Política de privacidad (la sirve el propio servidor: GoMad.Server/wwwroot/privacidad.html).
    /// Null en modo de prueba sin servidor.
    /// </summary>
    public static string? PrivacyPolicyUrl =>
        string.IsNullOrWhiteSpace(OrdersApiUrl) ? null
        : OrdersApiUrl.TrimEnd('/') is var u && u.EndsWith("/pedidos", StringComparison.OrdinalIgnoreCase)
            ? u[..^"/pedidos".Length] + "/privacidad.html"
            : u + "/privacidad.html";

    /// <summary>Idioma usado para reconocer la voz y para leer en voz alta.</summary>
    public const string SpeechCulture = "es-ES";

    /// <summary>País de las direcciones de entrega (para abrir el mapa a los voluntarios).</summary>
    public const string DeliveryCountry = "España";
}
