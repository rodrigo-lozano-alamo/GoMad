using System.Text.Json;
using Data = GoMad.Server.ContactData;
using static GoMad.Server.SecretTokens;

namespace GoMad.Server;

/// <summary>Contactos de emergencia en el fichero datos/contactos.json. En la nube: <see cref="FirestoreContactStore"/>.</summary>
public sealed class JsonContactStore(string filePath, ILogger<JsonContactStore> logger) : IContactStore
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    readonly SemaphoreSlim gate = new(1, 1);
    Data? cache;

    /// <summary>Lee un fichero de contactos sin modificarlo (para migrar los datos a la nube).</summary>
    public static async Task<ContactData> ReadFileAsync(string path)
    {
        if (!File.Exists(path))
            return new ContactData();
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<ContactData>(stream, Json) ?? new ContactData();
    }

    /// <summary>Da de alta a una persona. Devuelve su identificador GoMad y su clave (la clave solo se ve esta vez).</summary>
    public Task<(string Id, string Token)> CreateBeneficiaryAsync(string? name) => WithDataAsync(data =>
    {
        string id;
        do
            id = GoMadId.New();
        while (data.Beneficiaries.Any(b => b.Id == id));

        var token = SecretTokens.New();
        data.Beneficiaries.Add(new Beneficiary(id, (name ?? "").Trim() is { Length: > 0 and <= 100 } n ? n : "", Hash(token), DateTime.UtcNow));
        return (true, (id, token));
    });

    public Task<string> DeleteBeneficiaryAsync(string beneficiaryId, string token) => WithDataAsync(data =>
    {
        var b = data.Beneficiaries.FirstOrDefault(x => x.Id == beneficiaryId);
        if (b is null || !Matches(token, b.TokenHash))
            return (false, "unauthorized");
        data.Beneficiaries.Remove(b);
        data.Requests.RemoveAll(r => r.BeneficiaryId == beneficiaryId);
        return (true, "ok");
    });

    public Task<int> DeleteRejectedBeforeAsync(DateTime createdBefore) => WithDataAsync(data =>
    {
        var removed = data.Requests.RemoveAll(r => r.Status == ContactStatus.Rejected && r.CreatedAt < createdBefore);
        return (removed > 0, removed);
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

        var token = SecretTokens.New();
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
