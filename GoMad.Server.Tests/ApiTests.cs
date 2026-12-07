using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GoMad.Server.Tests;

/// <summary>
/// El servidor de verdad, en memoria, con las cuentas de prueba de appsettings.Development.json y los pedidos en una
/// carpeta temporal. Todo en una sola clase: el límite de peticiones (5 inicios de sesión por minuto) es compartido.
/// </summary>
public sealed class ApiTests : IClassFixture<ApiTests.Server>
{
    public sealed class Server : IDisposable
    {
        readonly string dataDirectory = Path.Combine(Path.GetTempPath(), "gomad-tests-" + Guid.NewGuid().ToString("N"));
        public WebApplicationFactory<Program> Factory { get; }

        public Server()
        {
            // Program lee DataDirectory al arrancar: la forma fiable de pasárselo es una variable de entorno.
            Environment.SetEnvironmentVariable("DataDirectory", dataDirectory);
            Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Development"));
        }

        public void Dispose()
        {
            Factory.Dispose();
            Environment.SetEnvironmentVariable("DataDirectory", null);
            try { Directory.Delete(dataDirectory, recursive: true); } catch (IOException) { }
        }
    }

    const string Galapagar = "80634";
    readonly WebApplicationFactory<Program> factory;

    public ApiTests(Server server) => factory = server.Factory;

    static object Order(Guid id, string text, string postalCode, string clientKey) => new
    {
        id, createdAt = DateTime.UtcNow, text, name = "Carmen", phone = "612345678", postalCode,
        street = "Calle Real 3", floor = "2º B", directions = "Timbre roto", clientKey,
    };

    async Task<HttpClient> VolunteerAsync(string user)
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/voluntarios/sesion", new { usuario = user, contrasena = "1234asdfASDF", municipio = Galapagar });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Ciclo_completo_de_un_pedido()
    {
        var person = factory.CreateClient();
        var key = "clave-secreta-del-telefono-" + Guid.NewGuid().ToString("N");
        person.DefaultRequestHeaders.Add("X-Client-Key", key);

        // Zona no servida: se rechaza con un mensaje para la persona.
        var outside = await person.PostAsJsonAsync("/pedidos", Order(Guid.NewGuid(), "pan", "28400", key));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, outside.StatusCode);

        // Producto excluido: se quita del pedido y se avisa. Si no queda nada que llevar, se rechaza.
        var tobacco = await person.PostAsJsonAsync("/pedidos", Order(Guid.NewGuid(), "pan y tabaco", "28260", key));
        Assert.Equal(HttpStatusCode.Created, tobacco.StatusCode);
        var tobaccoBody = await tobacco.Content.ReadAsStringAsync();
        Assert.Contains("\"texto\":\"Pan\"", tobaccoBody);
        Assert.Contains("He quitado el tabaco", tobaccoBody);
        var onlyTobacco = await person.PostAsJsonAsync("/pedidos", Order(Guid.NewGuid(), "un paquete de tabaco", "28260", key));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, onlyTobacco.StatusCode);

        var id = Guid.NewGuid();
        var created = await person.PostAsJsonAsync("/pedidos", Order(id, "pan, leche y una botella de vino", "28420", key));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Contains("mensajeEntrega", await created.Content.ReadAsStringAsync());

        var lucia = await VolunteerAsync("voluntariogomad1@gmail.com");
        var carlos = await VolunteerAsync("voluntariogomad2@gmail.com");
        var marta = await VolunteerAsync("voluntariogomad3@gmail.com"); // menor de edad

        // Antes de aceptarlo no se ven los datos personales; la menor ni siquiera lo ve (lleva vino).
        var available = await lucia.GetStringAsync("/pedidos");
        Assert.Contains(id.ToString(), available);
        Assert.DoesNotContain("Calle Real", available);
        Assert.DoesNotContain(id.ToString(), await marta.GetStringAsync("/pedidos"));

        // Dos voluntarios pulsan «Lo llevo yo» a la vez: solo uno se lo queda.
        var results = await Task.WhenAll(
            lucia.PostAsync($"/pedidos/{id}/aceptar", null),
            carlos.PostAsync($"/pedidos/{id}/aceptar", null));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = results[0].IsSuccessStatusCode ? lucia : carlos;
        Assert.Contains("Calle Real", await (results[0].IsSuccessStatusCode ? results[0] : results[1]).Content.ReadAsStringAsync());

        // La persona ve quién lo lleva y ya no puede cancelarlo.
        var status = await person.PostAsJsonAsync("/pedidos/estado", new { ids = new[] { id } });
        var view = (await status.Content.ReadFromJsonAsync<JsonElement>())[0];
        Assert.Equal("aceptado", view.GetProperty("estado").GetString());
        Assert.False(string.IsNullOrEmpty(view.GetProperty("voluntario").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, (await person.PostAsync($"/pedidos/{id}/cancelar", null)).StatusCode);

        // Otro teléfono no ve el estado.
        var stranger = factory.CreateClient();
        stranger.DefaultRequestHeaders.Add("X-Client-Key", "otra-clave-que-no-es-la-suya-" + Guid.NewGuid().ToString("N"));
        Assert.Equal("[]", await (await stranger.PostAsJsonAsync("/pedidos/estado", new { ids = new[] { id } })).Content.ReadAsStringAsync());

        // Entrega.
        var delivered = await winner.PatchAsJsonAsync($"/pedidos/{id}", new { delivered = true });
        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        status = await person.PostAsJsonAsync("/pedidos/estado", new { ids = new[] { id } });
        Assert.Equal("entregado", (await status.Content.ReadFromJsonAsync<JsonElement>())[0].GetProperty("estado").GetString());

        // «Borrar mis datos» borra todos sus pedidos con la clave del teléfono (el de vino y el de «pan y tabaco»).
        var deleted = await person.PostAsJsonAsync("/pedidos/borrar", new { ids = Array.Empty<Guid>() });
        Assert.Equal(2, (await deleted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("borrados").GetInt32());
    }
}
