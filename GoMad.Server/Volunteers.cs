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
//     "79929": { "Nombre": "San Esteban de Gormaz", "CodigosPostales": [ "42330" ] },
//     "59027": { "Nombre": "Madrid",                "CodigosPostales": [ "280" ] }   ← "280" = todos los 280xx
//   },
//   "Voluntarios": [
//     { "Usuario": "voluntariogomad1@gmail.com", "Contrasena": "pbkdf2$…", "Municipios": [ "79929" ] }
//   ]
//
// La contraseña NUNCA se guarda tal cual: se guarda su hash. Para calcularlo:
//   dotnet run --project GoMad.Server -- hash-contrasena "LaContraseña"

public sealed class MunicipalityConfig
{
    public string Nombre { get; set; } = "";
    public List<string> CodigosPostales { get; set; } = [];
}

public sealed class VolunteerAccountConfig
{
    public string Usuario { get; set; } = "";
    /// <summary>Hash de la contraseña (formato pbkdf2$iteraciones$sal$hash).</summary>
    public string Contrasena { get; set; } = "";
    /// <summary>Códigos de los municipios en los que puede repartir.</summary>
    public List<string> Municipios { get; set; } = [];
}

public sealed record VolunteerLogin(string? Usuario, string? Contrasena, string? Municipio);

public sealed record VolunteerSession(string Usuario, string MunicipalityCode, string MunicipalityName, string[] PostalCodes, DateTime ExpiresAt)
{
    /// <summary>¿Este código postal es de su municipio? Las entradas de menos de 5 cifras valen como prefijo.</summary>
    public bool Covers(string postalCode) => PostalCodes.Any(p => postalCode.StartsWith(p, StringComparison.Ordinal));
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

/// <summary>Comprueba usuarios y guarda las sesiones abiertas (en memoria: al reiniciar el servidor hay que volver a entrar).</summary>
public sealed class VolunteerDirectory
{
    static readonly TimeSpan SessionLength = TimeSpan.FromHours(12);

    readonly Dictionary<string, MunicipalityConfig> municipalities;
    readonly List<VolunteerAccountConfig> accounts;
    readonly ConcurrentDictionary<string, VolunteerSession> sessions = new();
    // Para que comprobar un usuario inexistente tarde lo mismo que uno real (no se puede saber qué usuarios existen).
    readonly string dummyHash = PasswordHasher.Hash("no-existe");

    public VolunteerDirectory(IConfiguration config)
    {
        municipalities = new(StringComparer.OrdinalIgnoreCase);
        foreach (var section in config.GetSection("Municipios").GetChildren())
            municipalities[section.Key] = section.Get<MunicipalityConfig>() ?? new();
        accounts = config.GetSection("Voluntarios").Get<List<VolunteerAccountConfig>>() ?? [];
    }

    public int AccountCount => accounts.Count;

    /// <summary>¿Hay algún municipio con voluntarios que reparta en este código postal?</summary>
    public string? MunicipalityFor(string postalCode) =>
        municipalities.Values.FirstOrDefault(m => m.CodigosPostales.Any(p => postalCode.StartsWith(p, StringComparison.Ordinal)))?.Nombre;

    /// <summary>Devuelve (token, sesión), o un error: "credenciales" o "municipio".</summary>
    public (string? Token, VolunteerSession? Session, string? Error) Login(VolunteerLogin login)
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

        var token = ContactStore.NewToken();
        var session = new VolunteerSession(account.Usuario, code, municipality.Nombre,
            [.. municipality.CodigosPostales], DateTime.UtcNow + SessionLength);
        sessions[Hash(token)] = session;
        RemoveExpired();
        return (token, session, null);
    }

    public VolunteerSession? Find(string? token)
    {
        if (string.IsNullOrEmpty(token) || !sessions.TryGetValue(Hash(token), out var session))
            return null;
        if (session.ExpiresAt > DateTime.UtcNow)
            return session;
        sessions.TryRemove(Hash(token), out _);
        return null;
    }

    public void Logout(string? token)
    {
        if (!string.IsNullOrEmpty(token))
            sessions.TryRemove(Hash(token), out _);
    }

    void RemoveExpired()
    {
        foreach (var (key, s) in sessions)
            if (s.ExpiresAt <= DateTime.UtcNow)
                sessions.TryRemove(key, out _);
    }

    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
