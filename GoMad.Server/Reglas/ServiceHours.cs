namespace GoMad.Server;

/// <summary>
/// Horario del servicio de un municipio (pregunta 4.5). Los pedidos se pueden hacer a cualquier hora, pero se
/// entregan dentro de este horario. Propuesta para Galapagar, PENDIENTE DE ACORDAR con el ayuntamiento:
/// de lunes a sábado, de 9:00 a 20:00.
/// </summary>
public sealed class ServiceHoursConfig
{
    /// <summary>Días con servicio: «lunes», «martes», «miércoles», «jueves», «viernes», «sábado», «domingo».</summary>
    public List<string>? Dias { get; set; }

    /// <summary>Hora de apertura, «09:00».</summary>
    public string Apertura { get; set; } = "09:00";

    /// <summary>Hora de cierre, «20:00».</summary>
    public string Cierre { get; set; } = "20:00";
}

/// <summary>Qué decirle a la persona sobre cuándo llegará su pedido.</summary>
public sealed class ServiceHours
{
    static readonly string[] DayNames = ["domingo", "lunes", "martes", "miercoles", "jueves", "viernes", "sabado"];
    static readonly string[] DayDisplay = ["domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado"];
    static readonly TimeZoneInfo Spain = FindSpainTimeZone();

    readonly HashSet<DayOfWeek> days;
    readonly TimeOnly open;
    readonly TimeOnly close;

    public ServiceHours(ServiceHoursConfig? config)
    {
        config ??= new();
        var names = config.Dias is { Count: > 0 } d ? d : ["lunes", "martes", "miercoles", "jueves", "viernes", "sabado"];
        days = names.Select(n => Array.IndexOf(DayNames, PlainText.Simplify(n)))
            .Where(i => i >= 0).Select(i => (DayOfWeek)i).ToHashSet();
        open = TimeOnly.TryParse(config.Apertura, out var o) ? o : new TimeOnly(9, 0);
        close = TimeOnly.TryParse(config.Cierre, out var c) && c > open ? c : new TimeOnly(20, 0);
    }

    public bool IsOpen(DateTime utcNow)
    {
        var local = ToSpain(utcNow);
        var time = TimeOnly.FromDateTime(local);
        return days.Contains(local.DayOfWeek) && time >= open && time < close;
    }

    /// <summary>
    /// «Un voluntario lo recogerá en cuanto pueda: normalmente llega hoy o mañana.» o, fuera de horario,
    /// «Ahora no hay reparto. Un voluntario lo recogerá a partir de mañana a las 9:00.».
    /// </summary>
    public string DeliveryMessage(DateTime utcNow)
    {
        if (days.Count == 0)
            return "Un voluntario lo recogerá en cuanto pueda.";
        if (IsOpen(utcNow))
            return "Un voluntario lo recogerá en cuanto pueda: normalmente llega hoy o mañana.";

        var local = ToSpain(utcNow);
        for (int add = 0; add <= 7; add++)
        {
            var day = local.Date.AddDays(add);
            if (!days.Contains(day.DayOfWeek) || (add == 0 && TimeOnly.FromDateTime(local) >= open))
                continue;
            var when = add switch
            {
                0 => "de hoy",
                1 => "de mañana",
                _ => $"del {DayDisplay[(int)day.DayOfWeek]}",
            };
            return $"Ahora no hay reparto. Un voluntario lo recogerá a partir {when} a las {open:H\\:mm}.";
        }
        return "Un voluntario lo recogerá en cuanto pueda.";
    }

    static DateTime ToSpain(DateTime utcNow) => TimeZoneInfo.ConvertTimeFromUtc(UtcDates.AsUtc(utcNow), Spain);

    static TimeZoneInfo FindSpainTimeZone()
    {
        foreach (var id in new[] { "Europe/Madrid", "Romance Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
            }
        }
        // Sin base de datos de zonas horarias (contenedor mínimo): hora de invierno de la península.
        return TimeZoneInfo.CreateCustomTimeZone("Spain", TimeSpan.FromHours(1), "España", "España");
    }
}
