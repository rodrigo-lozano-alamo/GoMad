using System.Threading.RateLimiting;
using Anthropic;
using GoMad.Server;
using GoMad.Server.Ia;
using Microsoft.AspNetCore.HttpOverrides;

// Servidor de pedidos de GoMad.
//   POST  /pedidos/interpretar  {"texto"} → ¿es un pedido?, lista de productos y frase para leer en voz alta (Ia/).
//   POST  /pedidos              La app de la persona envía un pedido (abierto, con límite de peticiones).
//   GET   /pedidos              Pedidos pendientes DE SU MUNICIPIO (?todos=true incluye entregados). [voluntarios]
//   PATCH /pedidos/{id}         {"delivered": true|false}                                           [voluntarios]
//   POST  /voluntarios/sesion   {"usuario","contrasena","municipio"} → token de sesión (ver Volunteers.cs).
//   DELETE /voluntarios/sesion  Cerrar sesión.
//   GET   /zonas/{cp}           ¿GoMad reparte en ese código postal? (lo usa el registro).
// [voluntarios] = cabecera "Authorization: Bearer <token>" con el token que devuelve el inicio de sesión.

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

var orders = app.MapGroup("/pedidos");

// La app manda lo que ha entendido el reconocimiento de voz y recibe si es un pedido, la lista y qué decirle.
// No se guarda nada: el pedido solo se crea cuando la persona lo confirma (POST /pedidos).
orders.MapPost("interpretar", async (InterpretRequest body, IOrderInterpreter interpreter, CancellationToken ct) =>
{
    var text = body.Texto?.Trim() ?? "";
    if (text.Length > 2000)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["texto"] = ["El texto es demasiado largo."] });
    return Results.Ok(await interpreter.InterpretAsync(text, ct));
})
.RequireRateLimiting("ia");

// «Borrar mis datos» desde el dispositivo de la persona: manda los ids de los pedidos de su historial.
// El id de un pedido es aleatorio (no se puede adivinar) y solo lo conocen su teléfono y los voluntarios de su zona.
orders.MapPost("borrar", async (DeleteOrdersRequest body, IOrderStore store) =>
{
    var ids = body.Ids?.Distinct().Where(id => id != Guid.Empty).ToList() ?? [];
    if (ids.Count > 500)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["ids"] = ["Demasiados pedidos."] });
    return Results.Ok(new { borrados = await store.DeleteByIdsAsync(ids) });
})
.RequireRateLimiting("login");

orders.MapPost("", async (Order order, IOrderStore store) =>
{
    if (order.Validate() is { } error)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["pedido"] = [error] });

    var order2 = order with { Text = order.Text.Trim(), Street = order.Street.Trim(), Name = order.Name?.Trim() };
    return await store.AddAsync(order2)
        ? Results.Created($"/pedidos/{order2.Id}", order2)
        : Results.Ok(order2); // Ya lo teníamos (reintento de la app).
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
    return Results.Ok(new { token, usuario = session.Usuario, municipio = session.MunicipalityCode, nombreMunicipio = session.MunicipalityName });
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
        : Results.Ok(new { servida = false, municipio = (string?)null }))
.RequireRateLimiting("voluntarios");

var volunteers = orders.MapGroup("")
    .RequireRateLimiting("voluntarios")
    .AddEndpointFilter(async (ctx, next) =>
    {
        var session = await ctx.HttpContext.RequestServices.GetRequiredService<VolunteerDirectory>().FindAsync(BearerToken(ctx.HttpContext.Request));
        if (session is null)
            return Results.Unauthorized();
        ctx.HttpContext.Items[nameof(VolunteerSession)] = session;
        return await next(ctx);
    });

static VolunteerSession SessionOf(HttpContext ctx) => (VolunteerSession)ctx.Items[nameof(VolunteerSession)]!;

// Solo los pedidos de su municipio. Cada uno va con los contactos de emergencia aceptados de esa persona.
volunteers.MapGet("", async (HttpContext ctx, IOrderStore store, IContactStore contacts, bool? todos) =>
{
    var session = SessionOf(ctx);
    var list = (await store.GetAllAsync(includeDelivered: todos == true)).Where(o => session.Covers(o.PostalCode)).ToList();
    var accepted = await contacts.GetAcceptedAsync(list.Where(o => o.BeneficiaryId is not null).Select(o => o.BeneficiaryId!));
    return Results.Ok(list.Select(o => new
    {
        o.Id, o.CreatedAt, o.Text, o.Name, o.Phone, o.PostalCode, o.Street, o.Delivered, o.DeliveredAt,
        EmergencyContacts = o.BeneficiaryId is not null && accepted.TryGetValue(o.BeneficiaryId, out var c)
            ? c.Select(x => new { x.Name, x.Phone })
            : [],
    }));
});

volunteers.MapPatch("{id:guid}", async (HttpContext ctx, Guid id, DeliveryUpdate update, IOrderStore store) =>
{
    // Un voluntario no puede tocar pedidos de otro municipio.
    var order = await store.GetAsync(id);
    if (order is null || !SessionOf(ctx).Covers(order.PostalCode))
        return Results.NotFound();
    return await store.SetDeliveredAsync(id, update.Delivered) is { } updated ? Results.Ok(updated) : Results.NotFound();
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
