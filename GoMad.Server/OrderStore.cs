using System.Text.Json;

namespace GoMad.Server;

/// <summary>
/// Guarda los pedidos en un fichero JSON. Suficiente para un barrio o una asociación;
/// si el volumen crece, sustituir por una base de datos (SQLite, PostgreSQL...) con la misma interfaz.
/// </summary>
public sealed class OrderStore(string filePath, ILogger<OrderStore> logger)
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

            orders.Add(order with { Delivered = false, DeliveredAt = null });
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

    /// <summary>Cambia el estado de entrega. Devuelve el pedido actualizado o null si no existe.</summary>
    public async Task<Order?> SetDeliveredAsync(Guid id, bool delivered)
    {
        await gate.WaitAsync();
        try
        {
            var orders = await LoadAsync();
            var index = orders.FindIndex(o => o.Id == id);
            if (index < 0)
                return null;

            var updated = orders[index] with { Delivered = delivered, DeliveredAt = delivered ? DateTime.UtcNow : null };
            orders[index] = updated;
            await SaveAsync(orders);
            return updated;
        }
        finally
        {
            gate.Release();
        }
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
