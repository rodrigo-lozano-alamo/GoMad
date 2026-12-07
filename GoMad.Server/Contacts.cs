using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GoMad.Server;

// Contactos de emergencia
// ───────────────────────
// 1. Cada persona que pide tiene un «identificador GoMad» de letras y números (Beneficiary) y una clave
//    secreta que solo guarda su navegador/teléfono.
// 2. Un familiar, vecino o amigo envía una solicitud con su nombre, su teléfono y ese identificador (ContactRequest).
//    Recibe su propia clave para consultar después cómo va la solicitud.
// 3. La persona ve la solicitud en su pantalla y la acepta o la rechaza.
// 4. Los contactos aceptados aparecen en los pedidos de esa persona para que el voluntario pueda avisarles.

/// <summary>
/// Identificador GoMad: 8 letras y números (p. ej. "7KQ4-X9PA"). Sin 0/O, 1/I/L para que no se confundan al
/// dictarlo. 31^8 ≈ 850.000 millones de combinaciones: no se puede adivinar probando, al contrario que un teléfono.
/// </summary>
public static class GoMadId
{
    const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
    const int Length = 8;

    public static string New() =>
        string.Concat(Enumerable.Range(0, Length).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]));

    /// <summary>Quita espacios y guiones y pasa a mayúsculas ("7kq4 x9pa" → "7KQ4X9PA").</summary>
    public static string Normalize(string? value) =>
        string.Concat((value ?? "").Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    public static bool IsValid(string? value) =>
        value is { Length: Length } && value.All(Alphabet.Contains);
}

public sealed record Beneficiary(string Id, string Name, string TokenHash, DateTime CreatedAt);

public sealed record ContactRequest(
    Guid Id,
    string BeneficiaryId,
    string Name,
    string Phone,
    string TokenHash,
    DateTime CreatedAt)
{
    /// <summary>"pendiente", "aceptado" o "rechazado".</summary>
    public string Status { get; init; } = ContactStatus.Pending;
}

public static class ContactStatus
{
    public const string Pending = "pendiente";
    public const string Accepted = "aceptado";
    public const string Rejected = "rechazado";
}

// Cuerpos de las peticiones
public sealed record NewBeneficiary(string? Name);
public sealed record NewContactRequest(string BeneficiaryId, string Name, string Phone)
{
    public string? Validate()
    {
        if (!GoMadId.IsValid(BeneficiaryId))
            return "El identificador GoMad tiene 8 letras y números.";
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length < 2 || Name.Length > 100)
            return "Escribe tu nombre.";
        if (string.IsNullOrWhiteSpace(Phone) || Phone.Length > 30 || Phone.Count(char.IsDigit) < 9)
            return "El teléfono no es válido.";
        return null;
    }
}
public sealed record ContactDecision(bool Accept);

/// <summary>Lo que se devuelve al cliente (nunca el hash de la clave).</summary>
public sealed record ContactView(Guid Id, string Name, string Phone, string Status, DateTime CreatedAt)
{
    public static ContactView From(ContactRequest r) => new(r.Id, r.Name, r.Phone, r.Status, r.CreatedAt);
}


/// <summary>Todos los datos de contactos (formato del fichero contactos.json; también se usa al migrar a la nube).</summary>
public sealed class ContactData
{
    public List<Beneficiary> Beneficiaries { get; set; } = [];
    public List<ContactRequest> Requests { get; set; } = [];
}

/// <summary>Claves secretas: se generan al azar y solo se guarda su hash (si roban la base de datos, no sirven).</summary>
public static class SecretTokens
{
    /// <summary>Solicitudes pendientes como máximo por persona (frena el spam).</summary>
    public const int MaxPendingPerBeneficiary = 20;

    public static string New() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static string Hash(string? token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token ?? "")));

    public static bool Matches(string? token, string hash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(hash));
}
