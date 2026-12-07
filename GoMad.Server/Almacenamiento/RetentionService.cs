namespace GoMad.Server;

/// <summary>
/// Sección "Privacidad" de appsettings.json: cuánto tiempo se guardan los datos (principio de limitación del plazo
/// de conservación del RGPD). ⚠ Si se cambian, hay que cambiarlos también en wwwroot/privacidad.html.
///
/// Decisión del equipo (pregunta S7 y 10.2): el historial de pedidos se guarda MIENTRAS LA CUENTA EXISTA, para que la
/// persona pueda consultarlo; se borra entero con «Borrar mis datos». Por eso los dos plazos de pedidos valen 0
/// (= no se borran solos). Las solicitudes de contacto rechazadas sí se borran a los 30 días.
/// </summary>
public sealed class RetentionOptions
{
    /// <summary>Días que se guarda un pedido después de entregarlo. 0 = mientras exista la cuenta.</summary>
    public int DiasPedidosEntregados { get; set; }

    /// <summary>Días que se guarda un pedido que nadie entregó (pendiente o cancelado). 0 = mientras exista la cuenta.</summary>
    public int DiasPedidosSinEntregar { get; set; }

    /// <summary>Días que se guarda una solicitud de contacto de emergencia rechazada.</summary>
    public int DiasSolicitudesRechazadas { get; set; } = 30;
}

/// <summary>
/// Borra los datos que ya han cumplido su plazo: al arrancar el servidor y luego cada 6 horas.
/// En Cloud Run (que apaga el servidor cuando no hay tráfico) se ejecuta cada vez que arranca una instancia, que es
/// suficiente; si se quiere a hora fija, ver docs/NUBE.md.
/// </summary>
public sealed class RetentionService(
    IOrderStore orders, IContactStore contacts, RetentionOptions options, ILogger<RetentionService> logger) : BackgroundService
{
    static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await RunOnceAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Que un fallo puntual (sin conexión con la base de datos…) no tumbe el servidor: se reintenta luego.
                logger.LogError(ex, "No se han podido borrar los datos caducados; se reintentará en {Horas} horas.", Interval.TotalHours);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync()
    {
        var now = DateTime.UtcNow;
        int deletedOrders = 0;
        if (options.DiasPedidosEntregados > 0 || options.DiasPedidosSinEntregar > 0)
        {
            // 0 en uno de los dos = ese tipo no se borra (fecha mínima: nada es anterior).
            static DateTime Before(DateTime now, int days) => days > 0 ? now.AddDays(-days) : DateTime.MinValue;
            deletedOrders = await orders.DeleteExpiredAsync(
                Before(now, options.DiasPedidosEntregados), Before(now, options.DiasPedidosSinEntregar));
        }
        var deletedRequests = options.DiasSolicitudesRechazadas > 0
            ? await contacts.DeleteRejectedBeforeAsync(now.AddDays(-options.DiasSolicitudesRechazadas))
            : 0;
        if (deletedOrders + deletedRequests > 0)
            logger.LogInformation("Plazo de conservación: borrados {Pedidos} pedidos y {Solicitudes} solicitudes de contacto.",
                deletedOrders, deletedRequests);
    }
}
