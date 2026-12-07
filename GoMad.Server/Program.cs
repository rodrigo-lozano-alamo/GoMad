using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using GoMad.Server;
using Microsoft.AspNetCore.HttpOverrides;

// Servidor de pedidos de GoMad.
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
builder.Services.AddSingleton<VolunteerDirectory>();

var dataFile = Path.Combine(
    builder.Configuration["DataDirectory"] ?? Path.Combine(builder.Environment.ContentRootPath, "datos"),
    "pedidos.json");
builder.Services.AddSingleton(sp => new OrderStore(dataFile, sp.GetRequiredService<ILogger<OrderStore>>()));
builder.Services.AddSingleton(sp => new ContactStore(
    Path.Combine(Path.GetDirectoryName(dataFile)!, "contactos.json"), sp.GetRequiredService<ILogger<ContactStore>>()));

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
});

// Detrás de un túnel (OpenTunnel, VS Code Dev Tunnels, ngrok…) todas las peticiones llegan desde
// localhost. Se toma la IP real del cliente de X-Forwarded-For para que el límite de peticiones siga
// siendo por persona y no compartido por todos. Solo se confía en esa cabecera si viene de loopback.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

var app = builder.Build();
app.UseForwardedHeaders();

if (app.Services.GetRequiredService<VolunteerDirectory>().AccountCount == 0)
    app.Logger.LogWarning("No hay voluntarios configurados (sección 'Voluntarios' de appsettings): nadie podrá ver los pedidos.");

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

orders.MapPost("", async (Order order, OrderStore store) =>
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

app.MapPost("/voluntarios/sesion", (VolunteerLogin login, VolunteerDirectory directory) =>
{
    var (token, session, error) = directory.Login(login);
    if (session is null)
        return Results.Json(new { error }, statusCode: StatusCodes.Status401Unauthorized);
    return Results.Ok(new { token, usuario = session.Usuario, municipio = session.MunicipalityCode, nombreMunicipio = session.MunicipalityName });
})
.RequireRateLimiting("login");

app.MapDelete("/voluntarios/sesion", (HttpRequest req, VolunteerDirectory directory) =>
{
    directory.Logout(BearerToken(req));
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
        var session = ctx.HttpContext.RequestServices.GetRequiredService<VolunteerDirectory>().Find(BearerToken(ctx.HttpContext.Request));
        if (session is null)
            return Results.Unauthorized();
        ctx.HttpContext.Items[nameof(VolunteerSession)] = session;
        return await next(ctx);
    });

static VolunteerSession SessionOf(HttpContext ctx) => (VolunteerSession)ctx.Items[nameof(VolunteerSession)]!;

// Solo los pedidos de su municipio. Cada uno va con los contactos de emergencia aceptados de esa persona.
volunteers.MapGet("", async (HttpContext ctx, OrderStore store, ContactStore contacts, bool? todos) =>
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

volunteers.MapPatch("{id:guid}", async (HttpContext ctx, Guid id, DeliveryUpdate update, OrderStore store) =>
{
    // Un voluntario no puede tocar pedidos de otro municipio.
    var order = (await store.GetAllAsync(includeDelivered: true)).FirstOrDefault(o => o.Id == id);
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

var contactsApi = app.MapGroup("/contactos");

contactsApi.MapPost("beneficiarios", async (NewBeneficiary body, ContactStore store) =>
{
    var (id, token) = await store.CreateBeneficiaryAsync(body.Name);
    return Results.Ok(new { id, token });
})
.RequireRateLimiting("pedidos");

contactsApi.MapGet("beneficiarios/{id}", async (string id, HttpRequest req, ContactStore store) =>
    await store.GetContactsAsync(id, req.Headers["X-Beneficiary-Token"].ToString()) is { } list
        ? Results.Ok(list)
        : Results.Unauthorized())
.RequireRateLimiting("voluntarios");

contactsApi.MapPatch("beneficiarios/{id}/solicitudes/{requestId:guid}",
    async (string id, Guid requestId, ContactDecision decision, HttpRequest req, ContactStore store) =>
        await store.DecideAsync(id, req.Headers["X-Beneficiary-Token"].ToString(), requestId, decision.Accept) switch
        {
            "unauthorized" => Results.Unauthorized(),
            "notfound" => Results.NotFound(),
            _ => Results.NoContent(),
        })
.RequireRateLimiting("voluntarios");

contactsApi.MapPost("solicitudes", async (NewContactRequest body, ContactStore store) =>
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

contactsApi.MapGet("solicitudes/{requestId:guid}", async (Guid requestId, HttpRequest req, ContactStore store) =>
    await store.GetRequestStatusAsync(requestId, req.Headers["X-Contact-Token"].ToString()) is { } status
        ? Results.Ok(status)
        : Results.NotFound())
.RequireRateLimiting("voluntarios");

app.Run();

/// <summary>Visible para pruebas de integración.</summary>
public partial class Program;
