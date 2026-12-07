using System.Text.Json;

namespace GoMad.Server;

/// <summary>
/// Guarda los pedidos en un fichero JSON. Suficiente para un barrio o una asociación y para desarrollar;
/// en la nube se usa <see cref="FirestoreOrderStore"/> (misma interfaz).
/// </summary>
public sealed class JsonOrderStore(string filePath, ILogger<JsonOrderStore> logger) : IOrderStore
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    readonly SemaphoreSlim gate = new(1, 1);
    List<Order>? cache;

    /// <summary>Añade el pedido. Devuelve false si ya existía (la app reintenta envíos: no se duplica).</summary>
    public async Task<bool> AddAsync(Order order)
    {
        await gate.WaitAsync();
        try
        {
            var orders = await LoadAsync();
            if (orders.Any(o => o.Id == order.Id))
                return false;

            orders.Add(order);
            await SaveAsync(orders);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Pedidos del más reciente al más antiguo.</summary>
    public async Task<IReadOnlyList<Order>> GetAllAsync(bool includeDelivered)
    {
        await gate.WaitAsync();
        try
        {
            var orders = await LoadAsync();
            return orders
                .Where(o => includeDelivered || !o.Delivered)
                .OrderByDescending(o => o.CreatedAt)
                .ToList();
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<Order?> GetAsync(Guid id)
    {
        await gate.WaitAsync();
        try
        {
            return (await LoadAsync()).FirstOrDefault(o => o.Id == id);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<OrderChange> UpdateAsync(Guid id, Func<Order, OrderChange> change)
    {
        await gate.WaitAsync();
        try
        {
            var orders = await LoadAsync();
            var index = orders.FindIndex(o => o.Id == id);
            if (index < 0)
                return OrderChange.Fail(OrderError.NotFound);

            var result = change(orders[index]);
            if (result.Updated is { } updated && !ReferenceEquals(updated, orders[index]))
            {
                orders[index] = updated with { Id = id };
                await SaveAsync(orders);
            }
            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    public Task<int> DeleteByClientKeyHashAsync(string clientKeyHash) =>
        RemoveWhereAsync(o => o.ClientKeyHash == clientKeyHash);

    public Task<int> DeleteExpiredAsync(DateTime deliveredBefore, DateTime pendingCreatedBefore) =>
        RemoveWhereAsync(o => o.Delivered
            ? (o.DeliveredAt ?? o.CreatedAt) < deliveredBefore
            : o.CreatedAt < pendingCreatedBefore);

    public Task<int> DeleteByBeneficiaryAsync(string beneficiaryId) =>
        RemoveWhereAsync(o => o.BeneficiaryId == beneficiaryId);

    public Task<int> DeleteByIdsAsync(IReadOnlyCollection<Guid> ids)
    {
        var set = ids.ToHashSet();
        return RemoveWhereAsync(o => set.Contains(o.Id));
    }

    async Task<int> RemoveWhereAsync(Predicate<Order> match)
    {
        await gate.WaitAsync();
        try
        {
            var orders = await LoadAsync();
            var removed = orders.RemoveAll(match);
            if (removed > 0)
                await SaveAsync(orders);
            return removed;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Lee un fichero de pedidos sin modificarlo (para migrar los datos a la nube).</summary>
    public static async Task<List<Order>> ReadFileAsync(string path)
    {
        if (!File.Exists(path))
            return [];
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<Order>>(stream, Json) ?? [];
    }

    async Task<List<Order>> LoadAsync()
    {
        if (cache is not null)
            return cache;

        if (!File.Exists(filePath))
            return cache = [];

        try
        {
            await using var stream = File.OpenRead(filePath);
            return cache = await JsonSerializer.DeserializeAsync<List<Order>>(stream, Json) ?? [];
        }
        catch (JsonException ex)
        {
            // No se sobrescribe nada: se aparta el fichero dañado para poder revisarlo.
            var broken = filePath + $".danado-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(filePath, broken);
            logger.LogError(ex, "Fichero de pedidos dañado; movido a {Broken}", broken);
            return cache = [];
        }
    }

    async Task SaveAsync(List<Order> orders)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var temp = filePath + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, orders, Json);
        File.Move(temp, filePath, overwrite: true);
        cache = orders;
    }
}
