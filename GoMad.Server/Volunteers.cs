using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace GoMad.Server;

// Voluntarios
// ───────────
// Cada voluntario entra con el usuario y la contraseña que le da GoMad y el código del municipio en el que reparte:
// un número de 5 cifras elegido al azar por GoMad (no es el código postal).
// Solo ve (y solo puede marcar como entregados) los pedidos de los códigos postales de ese municipio.
//
// Todo se configura en appsettings.json (o appsettings.Development.json):
//
//   "Municipios": {
//     "80634": { "Nombre": "Galapagar", "CodigosPostales": [ "28260", "28420" ],
//                "TelefonoCoordinador": "", "Horario": { "Dias": [ "lunes", …, "sábado" ], "Apertura": "09:00", "Cierre": "20:00" } },
//     "12345": { "Nombre": "Otro",      "CodigosPostales": [ "280" ] }   ← "280" = todos los 280xx (prefijo)
//   },
//   "Voluntarios": [
//     { "Usuario": "voluntariogomad1@gmail.com", "Nombre": "Lucía", "MayorDeEdad": true,
//       "Contrasena": "pbkdf2$…", "Municipios": [ "43817" ] }
//   ]
//
// La contraseña NUNCA se guarda tal cual: se guarda su hash. Para calcularlo:
//   dotnet run --project GoMad.Server -- hash-contrasena "LaContraseña"

public sealed class MunicipalityConfig
{
    public string Nombre { get; set; } = "";
    public List<string> CodigosPostales { get; set; } = [];

    /// <summary>
    /// Teléfono del coordinador de voluntarios del ayuntamiento: el voluntario le llama si no localiza a nadie en una
    /// entrega (protocolo de la pregunta 6.4). Vacío = todavía no hay (la app le dice que avise al coordinador).
    /// </summary>
    public string TelefonoCoordinador { get; set; } = "";

    /// <summary>Días y horas de reparto (pregunta 4.5). Sin configurar: lunes a sábado de 9:00 a 20:00.</summary>
    public ServiceHoursConfig? Horario { get; set; }
}

public sealed class VolunteerAccountConfig
{
    public string Usuario { get; set; } = "";
    /// <summary>Hash de la contraseña (formato pbkdf2$iteraciones$sal$hash).</summary>
    public string Contrasena { get; set; } = "";
    /// <summary>Códigos de los municipios en los que puede repartir.</summary>
    public List<string> Municipios { get; set; } = [];

    /// <summary>Nombre que verá la persona que hace el pedido («Lucía te lleva tu pedido»). Mejor solo el nombre de pila.</summary>
    public string Nombre { get; set; } = "";

    /// <summary>
    /// false para voluntarios menores de edad (programa de becas, con autorización): no ven ni pueden aceptar pedidos
    /// con alcohol (pregunta 6.2).
    /// </summary>
    public bool MayorDeEdad { get; set; } = true;
}

public sealed record VolunteerLogin(string? Usuario, string? Contrasena, string? Municipio);

public sealed record VolunteerSession(string Usuario, string MunicipalityCode, string MunicipalityName, string[] PostalCodes, DateTime ExpiresAt)
{
    /// <summary>¿Este código postal es de su municipio? Las entradas de menos de 5 cifras valen como prefijo.</summary>
    public bool Covers(string postalCode) => PostalCodes.Any(p => postalCode.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Nombre para la persona. Se lee de la cuenta en cada petición (no se guarda en la sesión).</summary>
    public string DisplayName { get; init; } = "Un voluntario";

    /// <summary>Mayor de edad: puede llevar pedidos con alcohol. Se lee de la cuenta en cada petición.</summary>
    public bool IsAdult { get; init; } = true;
}

public static class PasswordHasher
{
    const int Iterations = 100_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts is not ["pbkdf2", var iter, var salt, var hash] || !int.TryParse(iter, out var iterations))
            return false;
        try
        {
            var expected = Convert.FromBase64String(hash);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>Comprueba usuarios y abre, busca y cierra sesiones (guardadas en <see cref="ISessionStore"/>).</summary>
public sealed class VolunteerDirectory
{
    static readonly TimeSpan SessionLength = TimeSpan.FromHours(12);

    readonly Dictionary<string, MunicipalityConfig> municipalities;
    readonly List<VolunteerAccountConfig> accounts;
    readonly ISessionStore sessions;
    // Para que comprobar un usuario inexistente tarde lo mismo que uno real (no se puede saber qué usuarios existen).
    readonly string dummyHash = PasswordHasher.Hash("no-existe");

    public VolunteerDirectory(IConfiguration config, ISessionStore sessions)
    {
        this.sessions = sessions;
        municipalities = new(StringComparer.OrdinalIgnoreCase);
        foreach (var section in config.GetSection("Municipios").GetChildren())
            municipalities[section.Key] = section.Get<MunicipalityConfig>() ?? new();
        accounts = config.GetSection("Voluntarios").Get<List<VolunteerAccountConfig>>() ?? [];
    }

    public int AccountCount => accounts.Count;

    /// <summary>¿Hay algún municipio con voluntarios que reparta en este código postal?</summary>
    public string? MunicipalityFor(string postalCode) => MunicipalityConfigFor(postalCode)?.Nombre;

    MunicipalityConfig? MunicipalityConfigFor(string postalCode) =>
        municipalities.Values.FirstOrDefault(m => m.CodigosPostales.Any(p => postalCode.StartsWith(p, StringComparison.Ordinal)));

    /// <summary>Horario de reparto del municipio de ese código postal.</summary>
    public ServiceHours HoursFor(string postalCode) => new(MunicipalityConfigFor(postalCode)?.Horario);

    /// <summary>Teléfono del coordinador de voluntarios de un municipio (vacío si no hay).</summary>
    public string CoordinatorPhone(string municipalityCode) =>
        municipalities.TryGetValue(municipalityCode, out var m) ? m.TelefonoCoordinador.Trim() : "";

    /// <summary>La sesión con el nombre y la edad actuales de la cuenta (si cambian en la configuración, se aplica ya).</summary>
    static VolunteerSession WithAccount(VolunteerSession session, VolunteerAccountConfig account) => session with
    {
        DisplayName = string.IsNullOrWhiteSpace(account.Nombre) ? "Un voluntario" : account.Nombre.Trim(),
        IsAdult = account.MayorDeEdad,
    };

    /// <summary>Devuelve (token, sesión), o un error: "credenciales" o "municipio".</summary>
    public async Task<(string? Token, VolunteerSession? Session, string? Error)> LoginAsync(VolunteerLogin login)
    {
        var user = (login.Usuario ?? "").Trim();
        var account = accounts.FirstOrDefault(a => string.Equals(a.Usuario, user, StringComparison.OrdinalIgnoreCase));
        var passwordOk = PasswordHasher.Verify(login.Contrasena ?? "", account?.Contrasena ?? dummyHash);
        if (account is null || !passwordOk)
            return (null, null, "credenciales");

        var code = string.Concat((login.Municipio ?? "").Where(char.IsAsciiDigit));
        if (code.Length != 5
            || !municipalities.TryGetValue(code, out var municipality)
            || !account.Municipios.Contains(code, StringComparer.OrdinalIgnoreCase))
            return (null, null, "municipio");

        var token = SecretTokens.New();
        var session = new VolunteerSession(account.Usuario, code, municipality.Nombre,
            [.. municipality.CodigosPostales], DateTime.UtcNow + SessionLength);
        await sessions.SaveAsync(SecretTokens.Hash(token), session);
        return (token, WithAccount(session, account), null);
    }

    public async Task<VolunteerSession?> FindAsync(string? token)
    {
        if (string.IsNullOrEmpty(token))
            return null;
        var key = SecretTokens.Hash(token);
        var session = await sessions.FindAsync(key);
        if (session is null)
            return null;
        // Si se ha dado de baja al voluntario (o se le ha quitado ese municipio), su sesión deja de valer al momento,
        // aunque no haya caducado y aunque esté guardada en Firestore.
        var account = accounts.FirstOrDefault(a => string.Equals(a.Usuario, session.Usuario, StringComparison.OrdinalIgnoreCase));
        bool stillAllowed = account is not null
            && account.Municipios.Contains(session.MunicipalityCode, StringComparer.OrdinalIgnoreCase)
            && municipalities.ContainsKey(session.MunicipalityCode);
        if (stillAllowed && session.ExpiresAt > DateTime.UtcNow)
            return WithAccount(session, account!);
        await sessions.RemoveAsync(key);
        return null;
    }

    public async Task LogoutAsync(string? token)
    {
        if (!string.IsNullOrEmpty(token))
            await sessions.RemoveAsync(SecretTokens.Hash(token));
    }
}

/// <summary>Sesiones en la memoria del servidor: al reiniciarlo, los voluntarios tienen que volver a entrar.</summary>
public sealed class InMemorySessionStore : ISessionStore
{
    readonly ConcurrentDictionary<string, VolunteerSession> sessions = new();

    public Task SaveAsync(string key, VolunteerSession session)
    {
        foreach (var (k, s) in sessions)
            if (s.ExpiresAt <= DateTime.UtcNow)
                sessions.TryRemove(k, out _);
        sessions[key] = session;
        return Task.CompletedTask;
    }

    public Task<VolunteerSession?> FindAsync(string key) =>
        Task.FromResult(sessions.TryGetValue(key, out var s) ? s : null);

    public Task RemoveAsync(string key)
    {
        sessions.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}
