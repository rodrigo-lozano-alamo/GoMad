using System.Collections.ObjectModel;
using GoMad.Services;
using Microsoft.Maui.Accessibility;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Microsoft.Maui.Storage;

namespace GoMad;

/// <summary>
/// Pantalla de los voluntarios: pedidos pendientes con la dirección de entrega de cada persona.
/// Solo se entra desde la pantalla de registro (antes de rellenar datos de usuario) y,
/// si hay servidor, con el código de voluntario.
/// </summary>
public partial class VolunteerPage : ContentPage
{
    const string KeyStorageName = "VolunteerKey";

    string? volunteerKey;
    bool isLoading;
    readonly ObservableCollection<Order> orders = [];

    VolunteerPage(string? volunteerKey)
    {
        InitializeComponent();
        this.volunteerKey = volunteerKey;
        OrdersList.ItemsSource = orders;
        ExitButton.IsVisible = OrderService.HasServer;
    }

    /// <summary>
    /// Pide el código de voluntario (si hace falta), lo comprueba y abre la pantalla.
    /// El código se recuerda en este teléfono para no tener que escribirlo cada vez.
    /// </summary>
    public static async Task OpenAsync(Page from)
    {
        if (!OrderService.HasServer)
        {
            await from.Navigation.PushAsync(new VolunteerPage(null));
            return;
        }

        var key = await LoadKeyAsync();
        string? message = null;
        while (true)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                key = await from.DisplayPromptAsync(
                    "Acceso de voluntarios",
                    message ?? "Escribe el código de voluntario que te ha dado GoMad.",
                    accept: "Entrar", cancel: "Cancelar",
                    placeholder: "Código", maxLength: 64, keyboard: Keyboard.Text);
                if (string.IsNullOrWhiteSpace(key))
                    return;
                key = key.Trim();
            }

            var result = await OrderService.GetPendingDeliveriesAsync(key);
            switch (result.Status)
            {
                case ServerStatus.Unauthorized:
                    RemoveKey();
                    key = null;
                    message = "El código no es correcto. Inténtalo de nuevo.";
                    continue;
                case ServerStatus.Unreachable:
                    await from.DisplayAlertAsync("Sin conexión",
                        "No se puede conectar con GoMad. Comprueba que tienes internet e inténtalo otra vez.", "Entendido");
                    return;
                default:
                    await SaveKeyAsync(key);
                    await from.Navigation.PushAsync(new VolunteerPage(key));
                    return;
            }
        }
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
            var result = await OrderService.GetPendingDeliveriesAsync(volunteerKey);
            switch (result.Status)
            {
                case ServerStatus.Unauthorized:
                    await ExpiredKeyAsync();
                    return;
                case ServerStatus.Unreachable:
                    SourceLabel.Text = "⚠ Sin conexión con GoMad. Desliza hacia abajo para reintentar.";
                    return; // Se deja la lista que hubiera.
                case ServerStatus.NotConfigured:
                    SourceLabel.Text = "Modo de prueba (sin servidor): pedidos hechos en este teléfono.";
                    break;
                default:
                    SourceLabel.Text = $"Actualizado a las {DateTime.Now:HH:mm}.";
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
        var status = await OrderService.MarkDeliveredAsync(order, volunteerKey);
        switch (status)
        {
            case ServerStatus.Ok or ServerStatus.NotConfigured or ServerStatus.NotFound:
                orders.Remove(order);
                SemanticScreenReader.Announce("Pedido marcado como entregado");
                break;
            case ServerStatus.Unauthorized:
                await ExpiredKeyAsync();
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
        RemoveKey();
        await Navigation.PopAsync();
    }

    /// <summary>El código ha dejado de valer (lo han cambiado en el servidor).</summary>
    async Task ExpiredKeyAsync()
    {
        RemoveKey();
        await DisplayAlertAsync("Código no válido",
            "El código de voluntario ha cambiado. Vuelve a entrar con el código nuevo.", "Entendido");
        await Navigation.PopAsync();
    }

    // El código se guarda cifrado (SecureStorage). Si el dispositivo no lo permite, simplemente se pedirá cada vez.
    static async Task<string?> LoadKeyAsync()
    {
        try
        {
            return await SecureStorage.Default.GetAsync(KeyStorageName);
        }
        catch (Exception)
        {
            return null;
        }
    }

    static async Task SaveKeyAsync(string key)
    {
        try
        {
            await SecureStorage.Default.SetAsync(KeyStorageName, key);
        }
        catch (Exception)
        {
        }
    }

    static void RemoveKey()
    {
        try
        {
            SecureStorage.Default.Remove(KeyStorageName);
        }
        catch (Exception)
        {
        }
    }
}
