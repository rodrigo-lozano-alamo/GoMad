namespace GoMad;

/// <summary>
/// Ajustes generales de la app en un único sitio.
/// </summary>
public static class AppConfig
{
    /// <summary>Teléfono al que llama el botón de ayuda. Cambiar por el número real.</summary>
    public const string HelpPhoneNumber = "+34123456789";

    /// <summary>
    /// Dirección del servidor de pedidos (proyecto GoMad.Server). Se usa para enviar (POST),
    /// leer (GET, voluntarios) y marcar entregados (PATCH {url}/{id}).
    /// Si se deja vacía, los pedidos solo se guardan en el propio dispositivo (modo de prueba).
    /// Ejemplos:
    ///   Producción:                 "https://api.gomad.es/pedidos"
    ///   Túnel (puerto 8080):        "https://xxxx-8080.euw.devtunnels.ms/pedidos"  (URL del túnel + /pedidos)
    ///   Servidor local + emulador:  "http://10.0.2.2:8080/pedidos"   (Android)
    ///   Servidor local + Windows:   "http://localhost:8080/pedidos"
    /// </summary>
    public const string OrdersApiUrl = "";

    /// <summary>Idioma usado para reconocer la voz y para leer en voz alta.</summary>
    public const string SpeechCulture = "es-ES";

    /// <summary>País de las direcciones de entrega (para abrir el mapa a los voluntarios).</summary>
    public const string DeliveryCountry = "España";
}
