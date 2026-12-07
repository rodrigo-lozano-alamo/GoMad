using Google.Cloud.Firestore;
using Grpc.Core;

namespace GoMad.Server;

// Google Cloud Firestore (la base de datos de Firebase)
// ────────────────────────────────────────────────────
// Colecciones:
//   pedidos/{id}                      un documento por pedido
//   beneficiarios/{identificadorGoMad} personas que piden (solo el hash de su clave)
//   solicitudesContacto/{id}          solicitudes de contactos de emergencia
//   sesionesVoluntarios/{hashToken}   sesiones abiertas (con caducidad: ver docs/NUBE.md → TTL)
//
// Solo el servidor accede a Firestore (con su cuenta de servicio). La app y la web NUNCA hablan directamente con
// la base de datos: las reglas de firestore.rules lo bloquean todo para los clientes.
//
// Los nombres de campo están en camelCase, igual que en la API y en los ficheros JSON.

/// <summary>Configuración "Almacenamiento:Firestore" de appsettings.json.</summary>
public sealed class FirestoreOptions
{
    /// <summary>Id del proyecto de Firebase / Google Cloud (p. ej. "gomad-produccion").</summary>
    public string ProyectoId { get; set; } = "";

    /// <summary>Base de datos de Firestore. "(default)" salvo que se haya creado otra.</summary>
    public string BaseDeDatos { get; set; } = "(default)";

    /// <summary>
    /// Para probar en el PC sin tocar la nube: dirección del emulador de Firebase (p. ej. "localhost:8081").
    /// Vacío = Firestore de verdad.
    /// </summary>
    public string? Emulador { get; set; }

    public FirestoreDb CreateDb()
    {
        if (string.IsNullOrWhiteSpace(ProyectoId))
            throw new InvalidOperationException("Falta Almacenamiento:Firestore:ProyectoId en la configuración.");
        var builder = new FirestoreDbBuilder { ProjectId = ProyectoId, DatabaseId = BaseDeDatos };
        if (!string.IsNullOrWhiteSpace(Emulador))
        {
            Environment.SetEnvironmentVariable("FIRESTORE_EMULATOR_HOST", Emulador);
            builder.EmulatorDetection = Google.Api.Gax.EmulatorDetection.EmulatorOnly;
        }
        return builder.Build();
    }
}

static class FirestoreErrors
{
    public static bool IsAlreadyExists(RpcException ex) => ex.StatusCode == StatusCode.AlreadyExists;
    public static bool IsNotFound(RpcException ex) => ex.StatusCode == StatusCode.NotFound;
}

public sealed class FirestoreOrderStore(FirestoreDb db) : IOrderStore
{
    CollectionReference Orders => db.Collection("pedidos");

    public async Task<bool> AddAsync(Order order)
    {
        try
        {
            // CreateAsync falla si ya existe: así un reenvío de la app nunca duplica el pedido.
            await Orders.Document(order.Id.ToString()).CreateAsync(ToDocument(order));
            return true;
        }
        catch (RpcException ex) when (FirestoreErrors.IsAlreadyExists(ex))
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<Order>> GetAllAsync(bool includeDelivered)
    {
        Query query = includeDelivered ? Orders : Orders.WhereEqualTo("delivered", false);
        var snapshot = await query.GetSnapshotAsync();
        // Se ordena aquí para no necesitar un índice compuesto. Cuando haya miles de pedidos, filtrar también por
        // código postal en la consulta (y crear el índice que pida Firestore).
        return snapshot.Documents.Select(FromDocument).OrderByDescending(o => o.CreatedAt).ToList();
    }

    public async Task<Order?> GetAsync(Guid id)
    {
        var snapshot = await Orders.Document(id.ToString()).GetSnapshotAsync();
        return snapshot.Exists ? FromDocument(snapshot) : null;
    }

    public Task<OrderChange> UpdateAsync(Guid id, Func<Order, OrderChange> change)
    {
        var doc = Orders.Document(id.ToString());
        // Transacción: si otro voluntario cambia el pedido a la vez, Firestore la repite con los datos nuevos.
        return db.RunTransactionAsync(async tx =>
        {
            var snapshot = await tx.GetSnapshotAsync(doc);
            if (!snapshot.Exists)
                return OrderChange.Fail(OrderError.NotFound);
            var current = FromDocument(snapshot);
            var result = change(current);
            if (result.Updated is { } updated && !ReferenceEquals(updated, current))
                tx.Set(doc, ToDocument(updated with { Id = id }));
            return result;
        });
    }

    public async Task<int> DeleteByClientKeyHashAsync(string clientKeyHash)
    {
        var snapshot = await Orders.WhereEqualTo("clientKeyHash", clientKeyHash).GetSnapshotAsync();
        return await DeleteAllAsync(snapshot.Documents.Select(d => Guid.Parse(d.Id)));
    }

    public async Task<int> DeleteExpiredAsync(DateTime deliveredBefore, DateTime pendingCreatedBefore)
    {
        var expired = (await Orders.GetSnapshotAsync()).Documents
            .Select(FromDocument)
            .Where(o => o.Delivered ? (o.DeliveredAt ?? o.CreatedAt) < deliveredBefore : o.CreatedAt < pendingCreatedBefore)
            .Select(o => o.Id);
        return await DeleteAllAsync(expired);
    }

    public async Task<int> DeleteByBeneficiaryAsync(string beneficiaryId)
    {
        var snapshot = await Orders.WhereEqualTo("beneficiaryId", beneficiaryId).GetSnapshotAsync();
        return await DeleteAllAsync(snapshot.Documents.Select(d => Guid.Parse(d.Id)));
    }

    public async Task<int> DeleteByIdsAsync(IReadOnlyCollection<Guid> ids)
    {
        // Solo se cuentan los que existían (borrar uno que no existe no da error en Firestore).
        int existing = 0;
        foreach (var id in ids)
            if ((await Orders.Document(id.ToString()).GetSnapshotAsync()).Exists)
                existing++;
        await DeleteAllAsync(ids);
        return existing;
    }

    async Task<int> DeleteAllAsync(IEnumerable<Guid> ids)
    {
        int count = 0;
        // Firestore admite hasta 500 operaciones por lote.
        foreach (var chunk in ids.Chunk(400))
        {
            var batch = db.StartBatch();
            foreach (var id in chunk)
                batch.Delete(Orders.Document(id.ToString()));
            await batch.CommitAsync();
            count += chunk.Length;
        }
        return count;
    }

    /// <summary>Copia un pedido tal cual (con su estado de entrega). Solo para migrar desde los ficheros JSON.</summary>
    public Task ImportAsync(Order order) => Orders.Document(order.Id.ToString()).SetAsync(ToDocument(order));

    static Dictionary<string, object?> ToDocument(Order o) => new()
    {
        ["id"] = o.Id.ToString(),
        ["createdAt"] = UtcDates.AsUtc(o.CreatedAt),
        ["text"] = o.Text,
        ["name"] = o.Name,
        ["phone"] = o.Phone,
        ["postalCode"] = o.PostalCode,
        ["street"] = o.Street,
        ["floor"] = o.Floor,
        ["directions"] = o.Directions,
        ["beneficiaryId"] = o.BeneficiaryId,
        ["clientKeyHash"] = o.ClientKeyHash,
        ["delivered"] = o.Delivered,
        ["deliveredAt"] = Utc(o.DeliveredAt),
        ["deliveredBy"] = o.DeliveredBy,
        ["acceptedBy"] = o.AcceptedBy,
        ["acceptedByName"] = o.AcceptedByName,
        ["acceptedAt"] = Utc(o.AcceptedAt),
        ["cancelledAt"] = Utc(o.CancelledAt),
        ["containsAlcohol"] = o.ContainsAlcohol,
        ["incidents"] = (o.Incidents ?? []).Select(i => new Dictionary<string, object?>
        {
            ["kind"] = i.Kind,
            ["at"] = UtcDates.AsUtc(i.At),
            ["volunteer"] = i.Volunteer,
            ["note"] = i.Note,
        }).ToList(),
    };

    static DateTime? Utc(DateTime? value) => value is { } v ? UtcDates.AsUtc(v) : null;

    // Los pedidos antiguos no tienen los campos nuevos: se leen con un valor por defecto.
    static T? Optional<T>(DocumentSnapshot d, string field) => d.TryGetValue<T>(field, out var value) ? value : default;

    static Order FromDocument(DocumentSnapshot d) => new(
        Guid.Parse(d.Id),
        d.GetValue<DateTime>("createdAt"),
        d.GetValue<string>("text"),
        Optional<string?>(d, "name"),
        d.GetValue<string>("phone"),
        d.GetValue<string>("postalCode"),
        d.GetValue<string>("street"))
    {
        Floor = Optional<string?>(d, "floor"),
        Directions = Optional<string?>(d, "directions"),
        BeneficiaryId = Optional<string?>(d, "beneficiaryId"),
        ClientKeyHash = Optional<string?>(d, "clientKeyHash"),
        Delivered = Optional<bool>(d, "delivered"),
        DeliveredAt = Optional<DateTime?>(d, "deliveredAt"),
        DeliveredBy = Optional<string?>(d, "deliveredBy"),
        AcceptedBy = Optional<string?>(d, "acceptedBy"),
        AcceptedByName = Optional<string?>(d, "acceptedByName"),
        AcceptedAt = Optional<DateTime?>(d, "acceptedAt"),
        CancelledAt = Optional<DateTime?>(d, "cancelledAt"),
        ContainsAlcohol = Optional<bool>(d, "containsAlcohol"),
        Incidents = (Optional<List<Dictionary<string, object>>>(d, "incidents") ?? [])
            .Select(i => new OrderIncident(
                i.GetValueOrDefault("kind") as string ?? IncidentKind.Other,
                i.GetValueOrDefault("at") is Timestamp t ? t.ToDateTime() : DateTime.MinValue,
                i.GetValueOrDefault("volunteer") as string ?? "",
                i.GetValueOrDefault("note") as string))
            .ToList(),
    };
}

public sealed class FirestoreContactStore(FirestoreDb db) : IContactStore
{
    CollectionReference Beneficiaries => db.Collection("beneficiarios");
    CollectionReference Requests => db.Collection("solicitudesContacto");

    public async Task<(string Id, string Token)> CreateBeneficiaryAsync(string? name)
    {
        var token = SecretTokens.New();
        var cleanName = (name ?? "").Trim() is { Length: > 0 and <= 100 } n ? n : "";
        // El identificador es aleatorio; si (casi imposible) ya existe, se prueba otro.
        for (int attempt = 0; ; attempt++)
        {
            var id = GoMadId.New();
            try
            {
                await Beneficiaries.Document(id).CreateAsync(ToDocument(new Beneficiary(id, cleanName, SecretTokens.Hash(token), DateTime.UtcNow)));
                return (id, token);
            }
            catch (RpcException ex) when (FirestoreErrors.IsAlreadyExists(ex) && attempt < 5)
            {
            }
        }
    }

    public async Task<List<ContactView>?> GetContactsAsync(string beneficiaryId, string token)
    {
        if (await GetAuthorizedBeneficiaryAsync(beneficiaryId, token) is null)
            return null;
        var snapshot = await Requests.WhereEqualTo("beneficiaryId", beneficiaryId).GetSnapshotAsync();
        return snapshot.Documents.Select(RequestFromDocument)
            .Where(r => r.Status != ContactStatus.Rejected)
            .OrderBy(r => r.CreatedAt)
            .Select(ContactView.From)
            .ToList();
    }

    public async Task<string> DecideAsync(string beneficiaryId, string token, Guid requestId, bool accept)
    {
        if (await GetAuthorizedBeneficiaryAsync(beneficiaryId, token) is null)
            return "unauthorized";
        var doc = Requests.Document(requestId.ToString());
        var snapshot = await doc.GetSnapshotAsync();
        if (!snapshot.Exists || snapshot.GetValue<string>("beneficiaryId") != beneficiaryId)
            return "notfound";
        await doc.UpdateAsync("status", accept ? ContactStatus.Accepted : ContactStatus.Rejected);
        return "ok";
    }

    public async Task<(string Result, Guid Id, string Token)> CreateRequestAsync(NewContactRequest req)
    {
        if (!(await Beneficiaries.Document(req.BeneficiaryId).GetSnapshotAsync()).Exists)
            return ("notfound", Guid.Empty, "");

        var pending = await Requests
            .WhereEqualTo("beneficiaryId", req.BeneficiaryId)
            .WhereEqualTo("status", ContactStatus.Pending)
            .Count()
            .GetSnapshotAsync();
        if (pending.Count >= SecretTokens.MaxPendingPerBeneficiary)
            return ("toomany", Guid.Empty, "");

        var token = SecretTokens.New();
        var request = new ContactRequest(Guid.NewGuid(), req.BeneficiaryId, req.Name.Trim(), req.Phone.Trim(), SecretTokens.Hash(token), DateTime.UtcNow);
        await Requests.Document(request.Id.ToString()).CreateAsync(ToDocument(request));
        return ("ok", request.Id, token);
    }

    public async Task<object?> GetRequestStatusAsync(Guid requestId, string token)
    {
        var snapshot = await Requests.Document(requestId.ToString()).GetSnapshotAsync();
        if (!snapshot.Exists)
            return null;
        var r = RequestFromDocument(snapshot);
        if (!SecretTokens.Matches(token, r.TokenHash))
            return null;
        string? name = null;
        if (r.Status == ContactStatus.Accepted)
        {
            var b = await Beneficiaries.Document(r.BeneficiaryId).GetSnapshotAsync();
            name = b.Exists ? b.GetValue<string>("name") : null;
        }
        return new { r.Status, BeneficiaryName = name };
    }

    public async Task<Dictionary<string, List<ContactView>>> GetAcceptedAsync(IEnumerable<string> beneficiaryIds)
    {
        var result = new Dictionary<string, List<ContactView>>();
        // Firestore admite como mucho 30 valores en un "in": se consulta por tandas.
        foreach (var chunk in beneficiaryIds.Distinct().Chunk(30))
        {
            var snapshot = await Requests
                .WhereIn("beneficiaryId", chunk)
                .WhereEqualTo("status", ContactStatus.Accepted)
                .GetSnapshotAsync();
            foreach (var r in snapshot.Documents.Select(RequestFromDocument))
            {
                if (!result.TryGetValue(r.BeneficiaryId, out var list))
                    result[r.BeneficiaryId] = list = [];
                list.Add(ContactView.From(r));
            }
        }
        return result;
    }

    public async Task<string> DeleteBeneficiaryAsync(string beneficiaryId, string token)
    {
        if (await GetAuthorizedBeneficiaryAsync(beneficiaryId, token) is null)
            return "unauthorized";
        var requests = await Requests.WhereEqualTo("beneficiaryId", beneficiaryId).GetSnapshotAsync();
        var batch = db.StartBatch();
        foreach (var r in requests.Documents)
            batch.Delete(r.Reference);
        batch.Delete(Beneficiaries.Document(beneficiaryId));
        await batch.CommitAsync();
        return "ok";
    }

    public async Task<int> DeleteRejectedBeforeAsync(DateTime createdBefore)
    {
        var rejected = await Requests.WhereEqualTo("status", ContactStatus.Rejected).GetSnapshotAsync();
        var old = rejected.Documents.Where(d => d.GetValue<DateTime>("createdAt") < createdBefore).ToList();
        foreach (var chunk in old.Chunk(400))
        {
            var batch = db.StartBatch();
            foreach (var d in chunk)
                batch.Delete(d.Reference);
            await batch.CommitAsync();
        }
        return old.Count;
    }

    /// <summary>Copia todos los contactos tal cual. Solo para migrar desde los ficheros JSON.</summary>
    public async Task ImportAsync(ContactData data)
    {
        foreach (var b in data.Beneficiaries)
            await Beneficiaries.Document(b.Id).SetAsync(ToDocument(b));
        foreach (var r in data.Requests)
            await Requests.Document(r.Id.ToString()).SetAsync(ToDocument(r));
    }

    async Task<Beneficiary?> GetAuthorizedBeneficiaryAsync(string id, string token)
    {
        if (!GoMadId.IsValid(id))
            return null;
        var snapshot = await Beneficiaries.Document(id).GetSnapshotAsync();
        if (!snapshot.Exists)
            return null;
        var b = new Beneficiary(snapshot.Id, snapshot.GetValue<string>("name"), snapshot.GetValue<string>("tokenHash"), snapshot.GetValue<DateTime>("createdAt"));
        return SecretTokens.Matches(token, b.TokenHash) ? b : null;
    }

    static Dictionary<string, object?> ToDocument(Beneficiary b) => new()
    {
        ["id"] = b.Id,
        ["name"] = b.Name,
        ["tokenHash"] = b.TokenHash,
        ["createdAt"] = UtcDates.AsUtc(b.CreatedAt),
    };

    static Dictionary<string, object?> ToDocument(ContactRequest r) => new()
    {
        ["id"] = r.Id.ToString(),
        ["beneficiaryId"] = r.BeneficiaryId,
        ["name"] = r.Name,
        ["phone"] = r.Phone,
        ["tokenHash"] = r.TokenHash,
        ["createdAt"] = UtcDates.AsUtc(r.CreatedAt),
        ["status"] = r.Status,
    };

    static ContactRequest RequestFromDocument(DocumentSnapshot d) => new(
        Guid.Parse(d.Id),
        d.GetValue<string>("beneficiaryId"),
        d.GetValue<string>("name"),
        d.GetValue<string>("phone"),
        d.GetValue<string>("tokenHash"),
        d.GetValue<DateTime>("createdAt"))
    {
        Status = d.GetValue<string>("status"),
    };
}

public sealed class FirestoreSessionStore(FirestoreDb db) : ISessionStore
{
    CollectionReference Sessions => db.Collection("sesionesVoluntarios");

    public Task SaveAsync(string key, VolunteerSession session) => Sessions.Document(key).SetAsync(new Dictionary<string, object>
    {
        ["usuario"] = session.Usuario,
        ["municipio"] = session.MunicipalityCode,
        ["nombreMunicipio"] = session.MunicipalityName,
        ["codigosPostales"] = session.PostalCodes,
        // Con una política TTL sobre este campo, Firestore borra solo las sesiones caducadas (ver docs/NUBE.md).
        ["expiresAt"] = UtcDates.AsUtc(session.ExpiresAt),
    });

    public async Task<VolunteerSession?> FindAsync(string key)
    {
        var d = await Sessions.Document(key).GetSnapshotAsync();
        return d.Exists
            ? new VolunteerSession(
                d.GetValue<string>("usuario"),
                d.GetValue<string>("municipio"),
                d.GetValue<string>("nombreMunicipio"),
                d.GetValue<string[]>("codigosPostales"),
                d.GetValue<DateTime>("expiresAt"))
            : null;
    }

    public Task RemoveAsync(string key) => Sessions.Document(key).DeleteAsync();
}
