using System.Collections.ObjectModel;
using System.Text.Json;
using GoMad.Services;
using Microsoft.Maui.Accessibility;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Microsoft.Maui.Storage;

namespace GoMad;

/// <summary>
/// Pantalla de los voluntarios: pedidos pendientes de su municipio con la dirección de entrega de cada persona.
/// Solo se entra desde la pantalla de registro (antes de rellenar datos de usuario) y, si hay servidor,
/// iniciando sesión (<see cref="VolunteerLoginPage"/>). La sesión dura 12 horas y se recuerda en el teléfono.
/// </summary>
public partial class VolunteerPage : ContentPage
{
    const string SessionStorageName = "VolunteerSession";

    readonly VolunteerSession? session;
    bool isLoading;
    readonly ObservableCollection<Order> orders = [];

    public VolunteerPage(VolunteerSession? session)
    {
        InitializeComponent();
        this.session = session;
        OrdersList.ItemsSource = orders;
        ExitButton.IsVisible = OrderService.HasServer;
        if (session is not null)
            Title = $"Voluntarios · {session.NombreMunicipio}";
    }

    /// <summary>Abre los pedidos si ya hay una sesión guardada; si no, el inicio de sesión.</summary>
    public static async Task OpenAsync(Page from)
    {
        if (!OrderService.HasServer)
        {
            await from.Navigation.PushAsync(new VolunteerPage(null));
            return;
        }

        var saved = await LoadSessionAsync();
        await from.Navigation.PushAsync(saved is null ? new VolunteerLoginPage() : new VolunteerPage(saved));
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadOrdersAsync();
    }

    async void OnRefreshing(object? sender, EventArgs e)
    {
        await LoadOrdersAsync();
        Refresher.IsRefreshing = false;
    }

    async Task LoadOrdersAsync()
    {
        if (isLoading)
            return;
        isLoading = true;
        try
        {
            var result = await OrderService.GetPendingDeliveriesAsync(session?.Token);
            switch (result.Status)
            {
                case ServerStatus.Unauthorized:
                    await ExpiredSessionAsync();
                    return;
                case ServerStatus.Unreachable:
                    SourceLabel.Text = "⚠ Sin conexión con GoMad. Desliza hacia abajo para reintentar.";
                    return; // Se deja la lista que hubiera.
                case ServerStatus.NotConfigured:
                    SourceLabel.Text = "Modo de prueba (sin servidor): pedidos hechos en este teléfono.";
                    break;
                default:
                    SourceLabel.Text = $"{session?.NombreMunicipio} · Actualizado a las {DateTime.Now:HH:mm}.";
                    break;
            }

            orders.Clear();
            foreach (var order in result.Orders)
                orders.Add(order);
        }
        finally
        {
            isLoading = false;
        }
    }

    async void OnDirectionsClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: Order order })
            return;

        try
        {
            var placemark = new Placemark
            {
                Thoroughfare = order.Street,
                PostalCode = order.PostalCode,
                CountryName = AppConfig.DeliveryCountry,
            };
            await Map.Default.OpenAsync(placemark, new MapLaunchOptions { Name = order.NameDisplay });
        }
        catch (Exception)
        {
            await DisplayAlertAsync("No se puede abrir el mapa",
                $"La dirección es: {order.Street}, {order.PostalCode}.", "Entendido");
        }
    }

    async void OnCallClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: Order order } || string.IsNullOrWhiteSpace(order.Phone))
            return;

        try
        {
            if (PhoneDialer.Default.IsSupported)
            {
                PhoneDialer.Default.Open(order.Phone);
                return;
            }
        }
        catch (Exception)
        {
            // Se informa abajo.
        }

        await DisplayAlertAsync("No se puede llamar",
            $"Este dispositivo no puede hacer llamadas. El teléfono es {order.PhoneDisplay}.", "Entendido");
    }

    async void OnDeliveredClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: Order order } button)
            return;

        bool confirm = await DisplayAlertAsync("¿Pedido entregado?",
            $"{order.NameDisplay}\n{order.AddressDisplay}\n\n{order.Text}", "Sí, entregado", "No");
        if (!confirm)
            return;

        button.IsEnabled = false;
        var status = await OrderService.MarkDeliveredAsync(order, session?.Token);
        switch (status)
        {
            case ServerStatus.Ok or ServerStatus.NotConfigured or ServerStatus.NotFound:
                orders.Remove(order);
                SemanticScreenReader.Announce("Pedido marcado como entregado");
                break;
            case ServerStatus.Unauthorized:
                await ExpiredSessionAsync();
                break;
            default:
                button.IsEnabled = true;
                await DisplayAlertAsync("No se ha podido guardar",
                    "No hay conexión con GoMad. Inténtalo otra vez en un momento.", "Entendido");
                break;
        }
    }

    async void OnExitClicked(object? sender, EventArgs e)
    {
        if (session is not null)
            await OrderService.LogoutVolunteerAsync(session.Token);
        RemoveSession();
        await Navigation.PopAsync();
    }

    /// <summary>La sesión ha caducado (dura 12 horas) o el servidor se ha reiniciado.</summary>
    async Task ExpiredSessionAsync()
    {
        RemoveSession();
        await DisplayAlertAsync("Vuelve a entrar",
            "Tu sesión de voluntario ha caducado. Entra otra vez con tu usuario, tu contraseña y el código de tu municipio.", "Entendido");
        Navigation.InsertPageBefore(new VolunteerLoginPage(), this);
        await Navigation.PopAsync();
    }

    // La sesión se guarda cifrada (SecureStorage). Si el dispositivo no lo permite, simplemente se pedirá cada vez.
    static async Task<VolunteerSession?> LoadSessionAsync()
    {
        try
        {
            var json = await SecureStorage.Default.GetAsync(SessionStorageName);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize(json, OrderJsonContext.Default.VolunteerSession);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static async Task SaveSessionAsync(VolunteerSession session)
    {
        try
        {
            await SecureStorage.Default.SetAsync(SessionStorageName, JsonSerializer.Serialize(session, OrderJsonContext.Default.VolunteerSession));
        }
        catch (Exception)
        {
        }
    }

    static void RemoveSession()
    {
        try
        {
            SecureStorage.Default.Remove(SessionStorageName);
            SecureStorage.Default.Remove("VolunteerKey"); // Código de versiones antiguas de la app.
        }
        catch (Exception)
        {
        }
    }
}
