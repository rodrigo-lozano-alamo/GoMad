using System.Threading.RateLimiting;
using Anthropic;
using GoMad.Server;
using GoMad.Server.Ia;
using Microsoft.AspNetCore.HttpOverrides;

// Servidor de pedidos de GoMad. Reglas de negocio: docs/REGLAS-DE-NEGOCIO.md. Ciclo de un pedido: Order.cs.
//
// Persona que pide ([persona] = cabecera "X-Client-Key" con la clave secreta que guarda su teléfono):
//   POST  /pedidos/interpretar      {"texto"} → ¿es un pedido?, productos, avisos y frase para leer en voz alta (Ia/).
//   POST  /pedidos                  Crea un pedido → {id, estado, mensajeEntrega}. 422 si la zona no está servida o
//                                   pide algo excluido (tabaco, lotería, butano, receta…).
//   POST  /pedidos/estado           {"ids": [...]} → cómo va cada pedido y qué voluntario lo lleva.        [persona]
//   POST  /pedidos/{id}/cancelar    Solo mientras ningún voluntario lo haya aceptado.                       [persona]
//   POST  /pedidos/borrar           «Borrar mis datos»: sus pedidos (por clave y por ids).                  [persona]
//   GET   /zonas/{cp}               ¿GoMad reparte en ese código postal? (lo usa el registro).
//
// Voluntarios ([voluntario] = cabecera "Authorization: Bearer <token>" del inicio de sesión):
//   POST  /voluntarios/sesion       {"usuario","contrasena","municipio"} → token de sesión (ver Volunteers.cs).
//   DELETE /voluntarios/sesion      Cerrar sesión.
//   GET   /voluntarios/resumen      Pedidos entregados, horas y teléfono del coordinador.                [voluntario]
//   GET   /pedidos                  Disponibles de su municipio (sin datos personales) + los que lleva él.  [voluntario]
//                                   ?todos=true incluye los que ya entregó.
//   POST  /pedidos/{id}/aceptar     «Lo llevo yo»: el primero que lo pulsa se lo queda. Devuelve los datos de entrega.
//   POST  /pedidos/{id}/soltar      «Ya no puedo llevarlo»: vuelve a estar disponible.
//   PATCH /pedidos/{id}             {"delivered": true|false}
//   POST  /pedidos/{id}/incidencia  {"tipo": "emergencia"|"no_abre"|"sin_localizar"|"otra", "nota"}

// Utilidad para dar de alta voluntarios: dotnet run --project GoMad.Server -- hash-contrasena "LaContraseña"
if (args is ["hash-contrasena", var plainPassword])
{
    Console.WriteLine(PasswordHasher.Hash(plainPassword));
    return;
}

var builder = WebApplication.CreateBuilder(args);

// En la nube (Cloud Run, Azure, Render…) el puerto lo decide la plataforma con la variable PORT.
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port)
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// ───────────── Almacenamiento: ficheros JSON (por defecto) o Firestore (ver docs/NUBE.md) ─────────────

var dataDirectory = builder.Configuration["DataDirectory"] ?? Path.Combine(builder.Environment.ContentRootPath, "datos");
var storageProvider = builder.Configuration["Almacenamiento:Proveedor"] ?? "Json";
var firestoreOptions = builder.Configuration.GetSection("Almacenamiento:Firestore").Get<FirestoreOptions>() ?? new();

if (storageProvider.Equals("Firestore", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton(_ => firestoreOptions.CreateDb());
    builder.Services.AddSingleton<IOrderStore, FirestoreOrderStore>();
    builder.Services.AddSingleton<IContactStore, FirestoreContactStore>();
    builder.Services.AddSingleton<ISessionStore, FirestoreSessionStore>();
}
else
{
    builder.Services.AddSingleton<IOrderStore>(sp => new JsonOrderStore(
        Path.Combine(dataDirectory, "pedidos.json"), sp.GetRequiredService<ILogger<JsonOrderStore>>()));
    builder.Services.AddSingleton<IContactStore>(sp => new JsonContactStore(
        Path.Combine(dataDirectory, "contactos.json"), sp.GetRequiredService<ILogger<JsonContactStore>>()));
    builder.Services.AddSingleton<ISessionStore, InMemorySessionStore>();
}
builder.Services.AddSingleton<VolunteerDirectory>();
builder.Services.AddSingleton(TimeProvider.System);

// Pagos (todavía no se cobra nada): importe máximo por pedido y cálculo de la comisión. Ver Reglas/Pricing.cs.
builder.Services.AddSingleton(builder.Configuration.GetSection("Pagos").Get<PricingOptions>() ?? new());
builder.Services.AddSingleton<Pricing>();

// Plazos de conservación (RGPD): los datos caducados se borran solos. Ver Almacenamiento/RetentionService.cs.
builder.Services.AddSingleton(builder.Configuration.GetSection("Privacidad").Get<RetentionOptions>() ?? new());
builder.Services.AddHostedService<RetentionService>();

// Copiar los datos de los ficheros JSON a Firestore (una sola vez, al pasar a la nube):
//   dotnet run --project GoMad.Server -- migrar-a-firestore
if (args is ["migrar-a-firestore", ..])
{
    await StorageMigration.JsonToFirestoreAsync(dataDirectory, firestoreOptions);
    return;
}

// ───────────── IA: interpretación de pedidos (ver Ia/ y docs/IA.md) ─────────────

var aiOptions = builder.Configuration.GetSection("IA").Get<AiOptions>() ?? new();
aiOptions.ClaveApi ??= Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
builder.Services.AddSingleton(aiOptions);
if (aiOptions.Proveedor.Equals("Claude", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(aiOptions.ClaveApi))
{
    builder.Services.AddSingleton(_ => new AnthropicClient { ApiKey = aiOptions.ClaveApi });
    builder.Services.AddSingleton<IOrderInterpreter, ClaudeOrderInterpreter>();
}
else
{
    builder.Services.AddSingleton<IOrderInterpreter, RuleBasedOrderInterpreter>();
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Por IP: suficiente para uso normal y frena abusos y pruebas de códigos a lo bruto.
    options.AddPolicy("pedidos", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("voluntarios", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
    // Inicio de sesión de voluntarios: pocos intentos para que no se puedan probar contraseñas a lo bruto.
    options.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
    // Interpretar con IA cuesta dinero: unas pocas por minuto bastan para una persona que dicta su pedido.
    options.AddPolicy("ia", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});

// Detrás de un túnel (OpenTunnel, VS Code Dev Tunnels, ngrok…) todas las peticiones llegan desde
// localhost. Se toma la IP real del cliente de X-Forwarded-For para que el límite de peticiones siga
// siendo por persona y no compartido por todos. Solo se confía en esa cabecera si viene de loopback,
// salvo que "Proxy:ConfiarEnProxyDeLaNube" sea true: en Cloud Run (y similares) el proxy de la plataforma
// no es loopback, pero es lo único que puede llegar al servidor, así que se toma la IP que él añade.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (builder.Configuration.GetValue<bool>("Proxy:ConfiarEnProxyDeLaNube"))
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.ForwardLimit = 1;
    }
});

var app = builder.Build();
app.UseForwardedHeaders();

if (app.Services.GetRequiredService<VolunteerDirectory>().AccountCount == 0)
    app.Logger.LogWarning("No hay voluntarios configurados (sección 'Voluntarios' de appsettings): nadie podrá ver los pedidos.");
app.Logger.LogInformation("Almacenamiento: {Storage}. Interpretación de pedidos: {Ai}.", storageProvider,
    app.Services.GetRequiredService<IOrderInterpreter>() is ClaudeOrderInterpreter ? $"Claude ({aiOptions.Modelo})" : "reglas");

// Cabeceras de seguridad para la web (wwwroot). La página solo carga sus propios ficheros
// y solo puede pedir el micrófono a sí misma.
app.Use(async (ctx, next) =>
{
    var headers = ctx.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] =
        "default-src 'self'; img-src 'self'; style-src 'self'; script-src 'self'; connect-src 'self'; " +
        "frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    headers["Permissions-Policy"] = "microphone=(self), camera=(), geolocation=()";
    await next();
});

// Versión web de la app (wwwroot/index.html) en la raíz: es lo que se ve al abrir la URL del túnel.
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

app.MapGet("/estado", () => Results.Text("GoMad: servidor de pedidos funcionando."));

// Respuestas de error con un mensaje que la app puede enseñar o leer en voz alta tal cual.
static IResult Problem(int status, string error, string mensaje, object? extra = null) =>
    Results.Json(new { error, mensaje, extra }, statusCode: status);

static IResult Fail(string? error) => error switch
{
    OrderError.NotFound => Problem(404, error, "Ese pedido ya no existe."),
    OrderError.Taken => Problem(409, error, "Otro voluntario ya lleva este pedido."),
    OrderError.Closed => Problem(409, error, "Este pedido ya está entregado o cancelado."),
    OrderError.NotYours => Problem(403, error, "Este pedido lo lleva otro voluntario."),
    OrderError.Minor => Problem(403, error, "Los pedidos con alcohol solo los pueden llevar voluntarios mayores de edad."),
    OrderError.AlreadyAccepted => Problem(409, error,
        "Ya no se puede cancelar: un voluntario se está encargando de tu pedido. Si necesitas cambiar algo, díselo cuando te llame."),
    _ => Problem(400, error ?? "desconocido", "No se ha podido hacer el cambio."),
};

static string? ClientKey(HttpRequest req) => req.Headers["X-Client-Key"].ToString() is { Length: > 0 } key ? key : null;

// Lo que ve la persona de su pedido: el estado y el nombre de pila del voluntario (nunca su teléfono ni su usuario).
static object PersonView(Order o) => new
{
    o.Id,
    Estado = o.Status,
    Voluntario = o.AcceptedBy is null ? null : o.AcceptedByName,
    AceptadoEn = o.AcceptedAt,
    EntregadoEn = o.DeliveredAt,
    CanceladoEn = o.CancelledAt,
};

var orders = app.MapGroup("/pedidos");

// La app manda lo que ha entendido el reconocimiento de voz y recibe si es un pedido, la lista y qué decirle.
// No se guarda nada: el pedido solo se crea cuando la persona lo confirma (POST /pedidos).
orders.MapPost("interpretar", async (InterpretRequest body, IOrderInterpreter interpreter, Pricing pricing, CancellationToken ct) =>
{
    var text = body.Texto?.Trim() ?? "";
    if (text.Length > 2000)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["texto"] = ["El texto es demasiado largo."] });
    return Results.Ok(OrderAdvice.Apply(await interpreter.InterpretAsync(text, ct), text, pricing));
})
.RequireRateLimiting("ia");

// «Borrar mis datos» desde el dispositivo de la persona: todos los pedidos hechos con su clave y, por si acaso, los
// ids de su historial (los pedidos de versiones antiguas de la app no tienen clave). El id de un pedido es aleatorio
// (no se puede adivinar) y solo lo conocen su teléfono y el voluntario que lo lleva.
orders.MapPost("borrar", async (DeleteOrdersRequest body, HttpRequest req, IOrderStore store) =>
{
    var ids = body.Ids?.Distinct().Where(id => id != Guid.Empty).ToList() ?? [];
    if (ids.Count > 500)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["ids"] = ["Demasiados pedidos."] });
    int deleted = await store.DeleteByIdsAsync(ids);
    if (ClientKey(req) is { } key)
        deleted += await store.DeleteByClientKeyHashAsync(SecretTokens.Hash(key));
    return Results.Ok(new { borrados = deleted });
})
.RequireRateLimiting("login");

orders.MapPost("", async (NewOrder body, IOrderStore store, VolunteerDirectory directory, TimeProvider clock) =>
{
    if (body.Validate() is { } error)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["pedido"] = [error] });

    // Solo los municipios del piloto (pregunta S6). La app ya lo comprueba al registrarse; esto es por si cambia.
    if (directory.MunicipalityFor(body.PostalCode!) is null)
        return Problem(422, "zona", "GoMad todavía no está disponible en tu municipio. Revisa que el código postal sea correcto.");

    // Productos que no se pueden pedir (pregunta 4.1): se quitan del pedido y se avisa. Solo se rechaza si no queda
    // nada que llevar o si no se puede separar lo excluido del resto.
    var clean = ProductRules.RemoveExcluded(body.Text);
    if (!clean.Complete || clean.Text.Length == 0)
        return Problem(422, "excluidos", clean.Text.Length == 0 && clean.Complete
            ? ProductRules.Explain(clean.Removed, askToRemove: false) + " Tu pedido no tiene nada más, así que no se ha enviado."
            : ProductRules.Explain(clean.Removed) + " Después vuelve a enviarlo.", clean.Removed);
    if (clean.Removed.Count > 0)
        body = body with { Text = clean.Text };

    var now = clock.GetUtcNow().UtcDateTime;
    var order = body.ToOrder(now);
    bool created = await store.AddAsync(order);
    var saved = created ? order : await store.GetAsync(order.Id) ?? order; // Si ya existía: reintento de la app.
    var response = new
    {
        saved.Id,
        Estado = saved.Status,
        MensajeEntrega = directory.HoursFor(saved.PostalCode).DeliveryMessage(now),
        Texto = saved.Text, // El pedido tal y como lo verá el voluntario (sin lo que se haya quitado).
        Aviso = clean.Removed.Count > 0 ? ProductRules.ExplainRemoved(clean.Removed) : null,
    };
    return created ? Results.Created($"/pedidos/{saved.Id}", response) : Results.Ok(response);
})
.RequireRateLimiting("pedidos");

// Cómo van los pedidos de la persona: «pendiente», «aceptado» (con el nombre del voluntario), «entregado» o «cancelado».
orders.MapPost("estado", async (OrderStatusRequest body, HttpRequest req, IOrderStore store) =>
{
    if (ClientKey(req) is not { } key)
        return Results.Unauthorized();
    var ids = body.Ids?.Distinct().ToList() ?? [];
    if (ids.Count > 50)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["ids"] = ["Demasiados pedidos."] });

    var result = new List<object>();
    foreach (var id in ids)
        if (await store.GetAsync(id) is { } o && OrderLifecycle.BelongsTo(o, key))
            result.Add(PersonView(o));
    return Results.Ok(result);
})
.RequireRateLimiting("voluntarios");

// La persona cancela su pedido (pregunta 4.7): solo si ningún voluntario lo ha aceptado todavía.
orders.MapPost("{id:guid}/cancelar", async (Guid id, HttpRequest req, IOrderStore store, TimeProvider clock) =>
{
    var key = ClientKey(req);
    var now = clock.GetUtcNow().UtcDateTime;
    var result = await store.UpdateAsync(id, o => OrderLifecycle.Cancel(o, key, now));
    return result.Updated is { } o ? Results.Ok(PersonView(o)) : Fail(result.Error);
})
.RequireRateLimiting("pedidos");

// ───────────── Voluntarios (ver Volunteers.cs) ─────────────

static string? BearerToken(HttpRequest req) =>
    req.Headers.Authorization.ToString() is var h && h.StartsWith("Bearer ", StringComparison.Ordinal) ? h[7..].Trim() : null;

app.MapPost("/voluntarios/sesion", async (VolunteerLogin login, VolunteerDirectory directory) =>
{
    var (token, session, error) = await directory.LoginAsync(login);
    if (session is null)
        return Results.Json(new { error }, statusCode: StatusCodes.Status401Unauthorized);
    return Results.Ok(new
    {
        token,
        usuario = session.Usuario,
        nombre = session.DisplayName,
        municipio = session.MunicipalityCode,
        nombreMunicipio = session.MunicipalityName,
        telefonoCoordinador = directory.CoordinatorPhone(session.MunicipalityCode),
    });
})
.RequireRateLimiting("login");

app.MapDelete("/voluntarios/sesion", async (HttpRequest req, VolunteerDirectory directory) =>
{
    await directory.LogoutAsync(BearerToken(req));
    return Results.NoContent();
});

app.MapGet("/zonas/{cp}", (string cp, VolunteerDirectory directory) =>
    directory.MunicipalityFor(cp) is { } name
        ? Results.Ok(new { servida = true, municipio = name })
        : Results.Ok(new
        {
            servida = false,
            municipio = (string?)null,
            mensaje = "GoMad todavía no está disponible en tu municipio. Revisa que el código postal sea correcto.",
        }))
.RequireRateLimiting("voluntarios");

static async ValueTask<object?> RequireVolunteer(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
{
    var session = await ctx.HttpContext.RequestServices.GetRequiredService<VolunteerDirectory>().FindAsync(BearerToken(ctx.HttpContext.Request));
    if (session is null)
        return Results.Unauthorized();
    ctx.HttpContext.Items[nameof(VolunteerSession)] = session;
    return await next(ctx);
}

static VolunteerSession SessionOf(HttpContext ctx) => (VolunteerSession)ctx.Items[nameof(VolunteerSession)]!;

// Lo que ve el voluntario. Hasta que acepta un pedido solo ve la lista de la compra, el código postal y cuánto lleva
// esperando; al aceptarlo, el nombre, el teléfono, la dirección, las indicaciones y los contactos de emergencia
// (pregunta 10.3: cada voluntario ve solo los datos de los pedidos que lleva).
static object VolunteerView(Order o, VolunteerSession s, Dictionary<string, List<ContactView>> contacts, DateTime now)
{
    bool mine = OrderLifecycle.IsMine(o, s);
    return new
    {
        o.Id, o.CreatedAt, o.Text, o.PostalCode, o.Delivered, o.DeliveredAt, o.AcceptedAt, o.ContainsAlcohol,
        Estado = o.Status,
        Mine = mine,
        HoursWaiting = Math.Max(0, (int)(now - o.CreatedAt).TotalHours),
        Name = mine ? o.Name : null,
        Phone = mine ? o.Phone : null,
        Street = mine ? o.Street : null,
        Floor = mine ? o.Floor : null,
        Directions = mine ? o.Directions : null,
        EmergencyContacts = mine && o.BeneficiaryId is not null && contacts.TryGetValue(o.BeneficiaryId, out var c)
            ? c.Select(x => new { x.Name, x.Phone })
            : [],
    };
}

async Task<IResult> VolunteerResult(OrderChange result, VolunteerSession s, IContactStore contacts, DateTime now)
{
    if (result.Updated is not { } o)
        return Fail(result.Error);
    var accepted = o.BeneficiaryId is { } b && OrderLifecycle.IsMine(o, s) ? await contacts.GetAcceptedAsync([b]) : [];
    return Results.Ok(VolunteerView(o, s, accepted, now));
}

var volunteerOrders = orders.MapGroup("").RequireRateLimiting("voluntarios").AddEndpointFilter(RequireVolunteer);

volunteerOrders.MapGet("", async (HttpContext ctx, IOrderStore store, IContactStore contacts, TimeProvider clock, bool? todos) =>
{
    var s = SessionOf(ctx);
    var now = clock.GetUtcNow().UtcDateTime;
    var list = (await store.GetAllAsync(includeDelivered: todos == true))
        .Where(o => s.Covers(o.PostalCode) && o.CancelledAt is null)
        // Los suyos (también entregados, con ?todos=true) y los que nadie ha cogido. Los menores no ven los de alcohol.
        .Where(o => OrderLifecycle.IsMine(o, s) || (o.AcceptedBy is null && !o.Delivered && (s.IsAdult || !o.ContainsAlcohol)))
        // Primero los suyos; después los que más llevan esperando.
        .OrderByDescending(o => OrderLifecycle.IsMine(o, s) && !o.Delivered)
        .ThenBy(o => o.CreatedAt)
        .ToList();
    var accepted = await contacts.GetAcceptedAsync(
        list.Where(o => OrderLifecycle.IsMine(o, s) && o.BeneficiaryId is not null).Select(o => o.BeneficiaryId!));
    return Results.Ok(list.Select(o => VolunteerView(o, s, accepted, now)));
});

volunteerOrders.MapPost("{id:guid}/aceptar", async (HttpContext ctx, Guid id, IOrderStore store, IContactStore contacts, TimeProvider clock) =>
{
    var s = SessionOf(ctx);
    var now = clock.GetUtcNow().UtcDateTime;
    return await VolunteerResult(await store.UpdateAsync(id, o => OrderLifecycle.Accept(o, s, now)), s, contacts, now);
});

volunteerOrders.MapPost("{id:guid}/soltar", async (HttpContext ctx, Guid id, IOrderStore store, IContactStore contacts, TimeProvider clock) =>
{
    var s = SessionOf(ctx);
    var now = clock.GetUtcNow().UtcDateTime;
    return await VolunteerResult(await store.UpdateAsync(id, o => OrderLifecycle.Release(o, s)), s, contacts, now);
});

volunteerOrders.MapPatch("{id:guid}", async (HttpContext ctx, Guid id, DeliveryUpdate update, IOrderStore store, IContactStore contacts, TimeProvider clock) =>
{
    var s = SessionOf(ctx);
    var now = clock.GetUtcNow().UtcDateTime;
    return await VolunteerResult(await store.UpdateAsync(id, o => OrderLifecycle.SetDelivered(o, s, update.Delivered, now)), s, contacts, now);
});

// Protocolo de entrega (pregunta 6.4): queda anotado en el pedido. Cuando haya notificaciones, aquí se avisará a los
// contactos de emergencia y al coordinador (pregunta 7.2).
volunteerOrders.MapPost("{id:guid}/incidencia", async (HttpContext ctx, Guid id, IncidentReport report, IOrderStore store, TimeProvider clock, ILogger<Program> logger) =>
{
    if (report.Tipo is not { } kind || !IncidentKind.All.Contains(kind) || report.Nota is { Length: > 500 })
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["incidencia"] = ["Tipo de incidencia no válido."] });
    var s = SessionOf(ctx);
    var now = clock.GetUtcNow().UtcDateTime;
    var result = await store.UpdateAsync(id, o => OrderLifecycle.AddIncident(o, s, kind, report.Nota, now));
    if (result.Updated is null)
        return Fail(result.Error);
    logger.LogWarning("Incidencia «{Tipo}» en el pedido {Pedido} ({Municipio}).", kind, id, s.MunicipalityName);
    return Results.NoContent();
});

// Para el propio voluntario (pregunta 6.9: horas para los certificados de las becas). Las horas se estiman con el
// tiempo entre aceptar y entregar cada pedido, con un máximo de 3 horas por pedido.
var volunteerApi = app.MapGroup("/voluntarios").RequireRateLimiting("voluntarios").AddEndpointFilter(RequireVolunteer);
volunteerApi.MapGet("resumen", async (HttpContext ctx, IOrderStore store, VolunteerDirectory directory) =>
{
    var s = SessionOf(ctx);
    var delivered = (await store.GetAllAsync(includeDelivered: true))
        .Where(o => o.Delivered && string.Equals(o.DeliveredBy, s.Usuario, StringComparison.OrdinalIgnoreCase))
        .ToList();
    var hours = delivered.Sum(o => o.AcceptedAt is { } a && o.DeliveredAt is { } d
        ? Math.Clamp((d - a).TotalHours, 0, 3)
        : 0.5);
    return Results.Ok(new
    {
        nombre = s.DisplayName,
        entregados = delivered.Count,
        horas = Math.Round(hours * 2, MidpointRounding.AwayFromZero) / 2,
        telefonoCoordinador = directory.CoordinatorPhone(s.MunicipalityCode),
    });
});

// ───────────── Contactos de emergencia (ver Contacts.cs) ─────────────
//   POST  /contactos/beneficiarios                       Alta de la persona: devuelve su identificador GoMad y su clave.
//   GET   /contactos/beneficiarios/{id}                  Sus contactos (pendientes y aceptados).       [X-Beneficiary-Token]
//   PATCH /contactos/beneficiarios/{id}/solicitudes/{s}  {"accept": true|false}                         [X-Beneficiary-Token]
//   POST  /contactos/solicitudes                         Un familiar pide ser contacto: devuelve id y clave.
//   GET   /contactos/solicitudes/{s}                     Estado de esa solicitud.                       [X-Contact-Token]
//   DELETE /contactos/beneficiarios/{id}                 «Borrar mis datos»: la persona, sus contactos y sus pedidos. [X-Beneficiary-Token]

var contactsApi = app.MapGroup("/contactos");

// Derecho de supresión (RGPD art. 17): solo con la clave que guarda el dispositivo de esa persona.
contactsApi.MapDelete("beneficiarios/{id}", async (string id, HttpRequest req, IContactStore contacts, IOrderStore orders) =>
{
    if (await contacts.DeleteBeneficiaryAsync(id, req.Headers["X-Beneficiary-Token"].ToString()) != "ok")
        return Results.Unauthorized();
    await orders.DeleteByBeneficiaryAsync(id);
    return Results.NoContent();
})
.RequireRateLimiting("login");

contactsApi.MapPost("beneficiarios", async (NewBeneficiary body, IContactStore store) =>
{
    var (id, token) = await store.CreateBeneficiaryAsync(body.Name);
    return Results.Ok(new { id, token });
})
.RequireRateLimiting("pedidos");

contactsApi.MapGet("beneficiarios/{id}", async (string id, HttpRequest req, IContactStore store) =>
    await store.GetContactsAsync(id, req.Headers["X-Beneficiary-Token"].ToString()) is { } list
        ? Results.Ok(list)
        : Results.Unauthorized())
.RequireRateLimiting("voluntarios");

contactsApi.MapPatch("beneficiarios/{id}/solicitudes/{requestId:guid}",
    async (string id, Guid requestId, ContactDecision decision, HttpRequest req, IContactStore store) =>
        await store.DecideAsync(id, req.Headers["X-Beneficiary-Token"].ToString(), requestId, decision.Accept) switch
        {
            "unauthorized" => Results.Unauthorized(),
            "notfound" => Results.NotFound(),
            _ => Results.NoContent(),
        })
.RequireRateLimiting("voluntarios");

contactsApi.MapPost("solicitudes", async (NewContactRequest body, IContactStore store) =>
{
    body = body with { BeneficiaryId = GoMadId.Normalize(body.BeneficiaryId) }; // "7kq4 x9pa" → "7KQ4X9PA"
    if (body.Validate() is { } error)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["solicitud"] = [error] });
    var (result, id, token) = await store.CreateRequestAsync(body);
    return result switch
    {
        "notfound" => Results.NotFound(),
        "toomany" => Results.StatusCode(StatusCodes.Status429TooManyRequests),
        _ => Results.Ok(new { id, token }),
    };
})
.RequireRateLimiting("pedidos");

contactsApi.MapGet("solicitudes/{requestId:guid}", async (Guid requestId, HttpRequest req, IContactStore store) =>
    await store.GetRequestStatusAsync(requestId, req.Headers["X-Contact-Token"].ToString()) is { } status
        ? Results.Ok(status)
        : Results.NotFound())
.RequireRateLimiting("voluntarios");

app.Run();

/// <summary>Visible para pruebas de integración.</summary>
public partial class Program;
