namespace GoMad.Server;

/// <summary>
/// Sección "Privacidad" de appsettings.json: cuánto tiempo se guardan los datos (principio de limitación del plazo
/// de conservación del RGPD). ⚠ Si se cambian estos números, hay que cambiarlos también en wwwroot/privacidad.html.
/// </summary>
public sealed class RetentionOptions
{
    /// <summary>Días que se guarda un pedido después de entregarlo (por si hay alguna incidencia o reclamación).</summary>
    public int DiasPedidosEntregados { get; set; } = 30;

    /// <summary>Días que se guarda un pedido que nadie llegó a entregar, contados desde que se hizo.</summary>
    public int DiasPedidosSinEntregar { get; set; } = 30;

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
        var deletedOrders = await orders.DeleteExpiredAsync(
            now.AddDays(-options.DiasPedidosEntregados), now.AddDays(-options.DiasPedidosSinEntregar));
        var deletedRequests = await contacts.DeleteRejectedBeforeAsync(now.AddDays(-options.DiasSolicitudesRechazadas));
        if (deletedOrders + deletedRequests > 0)
            logger.LogInformation("Plazo de conservación: borrados {Pedidos} pedidos y {Solicitudes} solicitudes de contacto.",
                deletedOrders, deletedRequests);
    }
}
