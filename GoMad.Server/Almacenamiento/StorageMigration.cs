namespace GoMad.Server;

/// <summary>
/// Copia los datos de los ficheros JSON (datos/pedidos.json y datos/contactos.json) a Firestore.
/// Se puede repetir sin miedo: cada documento se sobrescribe con el mismo contenido, nunca se duplica.
/// Las sesiones de voluntarios no se copian (basta con volver a iniciar sesión).
/// </summary>
public static class StorageMigration
{
    public static async Task JsonToFirestoreAsync(string dataDirectory, FirestoreOptions options)
    {
        var db = options.CreateDb();
        Console.WriteLine($"Migrando de {dataDirectory} a Firestore (proyecto {options.ProyectoId}, base de datos {options.BaseDeDatos})…");

        var orders = await JsonOrderStore.ReadFileAsync(Path.Combine(dataDirectory, "pedidos.json"));
        var orderStore = new FirestoreOrderStore(db);
        foreach (var order in orders)
            await orderStore.ImportAsync(order);
        Console.WriteLine($"  Pedidos: {orders.Count}");

        var contacts = await JsonContactStore.ReadFileAsync(Path.Combine(dataDirectory, "contactos.json"));
        await new FirestoreContactStore(db).ImportAsync(contacts);
        Console.WriteLine($"  Personas: {contacts.Beneficiaries.Count}. Solicitudes de contacto: {contacts.Requests.Count}");

        Console.WriteLine("Hecho. Cambia \"Almacenamiento:Proveedor\" a \"Firestore\" y reinicia el servidor.");
    }
}
