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

public sealed class ContactStore(string filePath, ILogger<ContactStore> logger)
{
    /// <summary>Solicitudes pendientes como máximo por persona (frena el spam).</summary>
    const int MaxPendingPerBeneficiary = 20;

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    readonly SemaphoreSlim gate = new(1, 1);
    Data? cache;

    sealed class Data
    {
        public List<Beneficiary> Beneficiaries { get; set; } = [];
        public List<ContactRequest> Requests { get; set; } = [];
    }

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token ?? "")));

    static bool Matches(string token, string hash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(hash));

    /// <summary>Da de alta a una persona. Devuelve su identificador GoMad y su clave (la clave solo se ve esta vez).</summary>
    public Task<(string Id, string Token)> CreateBeneficiaryAsync(string? name) => WithDataAsync(data =>
    {
        string id;
        do
            id = GoMadId.New();
        while (data.Beneficiaries.Any(b => b.Id == id));

        var token = NewToken();
        data.Beneficiaries.Add(new Beneficiary(id, (name ?? "").Trim() is { Length: > 0 and <= 100 } n ? n : "", Hash(token), DateTime.UtcNow));
        return (true, (id, token));
    });

    /// <summary>Contactos de la persona (pendientes y aceptados). Null si la clave no es correcta.</summary>
    public Task<List<ContactView>?> GetContactsAsync(string beneficiaryId, string token) => WithDataAsync(data =>
    {
        var b = data.Beneficiaries.FirstOrDefault(x => x.Id == beneficiaryId);
        if (b is null || !Matches(token, b.TokenHash))
            return (false, (List<ContactView>?)null);
        return (false, data.Requests
            .Where(r => r.BeneficiaryId == beneficiaryId && r.Status != ContactStatus.Rejected)
            .OrderBy(r => r.CreatedAt)
            .Select(ContactView.From)
            .ToList());
    });

    /// <summary>Acepta o rechaza (o quita, si ya estaba aceptado). "unauthorized", "notfound" u "ok".</summary>
    public Task<string> DecideAsync(string beneficiaryId, string token, Guid requestId, bool accept) => WithDataAsync(data =>
    {
        var b = data.Beneficiaries.FirstOrDefault(x => x.Id == beneficiaryId);
        if (b is null || !Matches(token, b.TokenHash))
            return (false, "unauthorized");
        var index = data.Requests.FindIndex(r => r.Id == requestId && r.BeneficiaryId == beneficiaryId);
        if (index < 0)
            return (false, "notfound");
        data.Requests[index] = data.Requests[index] with { Status = accept ? ContactStatus.Accepted : ContactStatus.Rejected };
        return (true, "ok");
    });

    /// <summary>Un familiar pide ser contacto. "notfound", "toomany" u "ok" (con su id y su clave).</summary>
    public Task<(string Result, Guid Id, string Token)> CreateRequestAsync(NewContactRequest req) => WithDataAsync(data =>
    {
        if (!data.Beneficiaries.Any(b => b.Id == req.BeneficiaryId))
            return (false, ("notfound", Guid.Empty, ""));
        if (data.Requests.Count(r => r.BeneficiaryId == req.BeneficiaryId && r.Status == ContactStatus.Pending) >= MaxPendingPerBeneficiary)
            return (false, ("toomany", Guid.Empty, ""));

        var token = NewToken();
        var request = new ContactRequest(Guid.NewGuid(), req.BeneficiaryId, req.Name.Trim(), req.Phone.Trim(), Hash(token), DateTime.UtcNow);
        data.Requests.Add(request);
        return (true, ("ok", request.Id, token));
    });

    /// <summary>Estado de una solicitud para quien la hizo (y el nombre de la persona si ya la ha aceptado).</summary>
    public Task<object?> GetRequestStatusAsync(Guid requestId, string token) => WithDataAsync(data =>
    {
        var r = data.Requests.FirstOrDefault(x => x.Id == requestId);
        if (r is null || !Matches(token, r.TokenHash))
            return (false, (object?)null);
        var name = r.Status == ContactStatus.Accepted
            ? data.Beneficiaries.FirstOrDefault(b => b.Id == r.BeneficiaryId)?.Name
            : null;
        return (false, (object?)new { r.Status, BeneficiaryName = name });
    });

    /// <summary>Contactos aceptados de varias personas a la vez (para la lista de los voluntarios).</summary>
    public Task<Dictionary<string, List<ContactView>>> GetAcceptedAsync(IEnumerable<string> beneficiaryIds)
    {
        var ids = beneficiaryIds.ToHashSet();
        return WithDataAsync(data => (false, data.Requests
            .Where(r => r.Status == ContactStatus.Accepted && ids.Contains(r.BeneficiaryId))
            .GroupBy(r => r.BeneficiaryId)
            .ToDictionary(g => g.Key, g => g.Select(ContactView.From).ToList())));
    }

    async Task<T> WithDataAsync<T>(Func<Data, (bool Changed, T Result)> action)
    {
        await gate.WaitAsync();
        try
        {
            var data = await LoadAsync();
            var (changed, result) = action(data);
            if (changed)
                await SaveAsync(data);
            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    async Task<Data> LoadAsync()
    {
        if (cache is not null)
            return cache;
        if (!File.Exists(filePath))
            return cache = new Data();
        try
        {
            await using var stream = File.OpenRead(filePath);
            return cache = await JsonSerializer.DeserializeAsync<Data>(stream, Json) ?? new Data();
        }
        catch (JsonException ex)
        {
            var broken = filePath + $".danado-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(filePath, broken);
            logger.LogError(ex, "Fichero de contactos dañado; movido a {Broken}", broken);
            return cache = new Data();
        }
    }

    async Task SaveAsync(Data data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var temp = filePath + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, data, Json);
        File.Move(temp, filePath, overwrite: true);
    }
}
