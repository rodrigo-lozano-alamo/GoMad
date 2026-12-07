using System.Collections.ObjectModel;
using System.Text.Json;
using GoMad.Services;
using Microsoft.Maui.Accessibility;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Microsoft.Maui.Storage;

namespace GoMad;

/// <summary>
/// Pantalla de los voluntarios. Ven los pedidos disponibles de su municipio (solo la lista de la compra y el código
/// postal) y los que llevan ellos (con nombre, teléfono y dirección). El primero que pulsa «Lo llevo yo» se lo queda.
/// Solo se entra desde la pantalla de registro (antes de rellenar datos de usuario) y, si hay servidor,
/// iniciando sesión (<see cref="VolunteerLoginPage"/>). La sesión dura 12 horas y se recuerda en el teléfono.
/// </summary>
public partial class VolunteerPage : ContentPage
{
    const string SessionStorageName = "VolunteerSession";

    readonly VolunteerSession? session;
    readonly ObservableCollection<VolunteerOrder> orders = [];
    string coordinatorPhone;
    bool isLoading;

    public VolunteerPage(VolunteerSession? session)
    {
        InitializeComponent();
        this.session = session;
        coordinatorPhone = session?.TelefonoCoordinador ?? "";
        OrdersList.ItemsSource = orders;
        ExitButton.IsVisible = OrderService.HasServer;
        if (session is not null)
        {
            Title = $"Voluntarios · {session.NombreMunicipio}";
            if (!string.IsNullOrWhiteSpace(session.Nombre))
                WelcomeLabel.Text = $"¡Hola, {session.Nombre}!";
        }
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
        _ = LoadSummaryAsync();
    }

    async void OnRefreshing(object? sender, EventArgs e)
    {
        await LoadOrdersAsync();
        Refresher.IsRefreshing = false;
        _ = LoadSummaryAsync();
    }

    async Task LoadOrdersAsync()
    {
        if (isLoading)
            return;
        isLoading = true;
        try
        {
            var result = await VolunteerService.GetOrdersAsync(session?.Token);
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
                    int mine = result.Orders.Count(o => o.Mine);
                    SourceLabel.Text = $"{session?.NombreMunicipio} · Actualizado a las {DateTime.Now:HH:mm}. "
                        + $"Llevas {mine} · Disponibles {result.Orders.Count - mine}.";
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

    /// <summary>Pedidos entregados y horas (para los certificados de voluntariado) y teléfono del coordinador.</summary>
    async Task LoadSummaryAsync()
    {
        if (await VolunteerService.GetSummaryAsync(session?.Token) is not { } summary)
            return;
        coordinatorPhone = summary.TelefonoCoordinador ?? coordinatorPhone;
        SummaryLabel.IsVisible = true;
        SummaryLabel.Text = summary.Entregados == 0
            ? "Todavía no has entregado ningún pedido."
            : $"Has entregado {summary.Entregados} {(summary.Entregados == 1 ? "pedido" : "pedidos")} · "
              + (summary.Horas < 0.5 ? "menos de media hora de voluntariado." : $"unas {summary.Horas:0.#} horas de voluntariado.");
    }

    // ───────────── «Lo llevo yo» y «Ya no puedo llevarlo» ─────────────

    async void OnAcceptClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: VolunteerOrder order } button)
            return;

        bool confirm = await DisplayAlertAsync("¿Llevas tú este pedido?",
            $"{order.Text}\n\nVerás el nombre, el teléfono y la dirección de la persona, y ella verá tu nombre.",
            "Sí, lo llevo yo", "No");
        if (!confirm)
            return;

        button.IsEnabled = false;
        var result = await VolunteerService.AcceptAsync(order, session?.Token);
        button.IsEnabled = true;
        if (await HandleProblemAsync(result))
            return;
        SemanticScreenReader.Announce("Pedido aceptado. Ya puedes ver la dirección.");
        await LoadOrdersAsync();
    }

    async void OnReleaseClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: VolunteerOrder order })
            return;

        bool confirm = await DisplayAlertAsync("¿Dejas este pedido?",
            "Volverá a la lista para que lo lleve otro voluntario. Si ya has hablado con la persona, avísale.",
            "Sí, dejarlo", "No");
        if (!confirm)
            return;

        var result = await VolunteerService.ReleaseAsync(order, session?.Token);
        if (!await HandleProblemAsync(result))
            await LoadOrdersAsync();
    }

    // ───────────── Entrega ─────────────

    async void OnDirectionsClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: VolunteerOrder { Street: { } street } order })
            return;

        try
        {
            var placemark = new Placemark
            {
                Thoroughfare = street,
                PostalCode = order.PostalCode,
                CountryName = AppConfig.DeliveryCountry,
            };
            await Map.Default.OpenAsync(placemark, new MapLaunchOptions { Name = order.NameDisplay });
        }
        catch (Exception)
        {
            await DisplayAlertAsync("No se puede abrir el mapa", $"La dirección es: {order.AddressDisplay}.", "Entendido");
        }
    }

    async void OnCallClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: VolunteerOrder { Phone: { Length: > 0 } phone } })
            await CallAsync(phone);
    }

    async void OnDeliveredClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: VolunteerOrder order } button)
            return;

        bool confirm = await DisplayAlertAsync("¿Pedido entregado?",
            $"{order.NameDisplay}\n{order.AddressDisplay}\n\n{order.Text}\n\nRecuerda: la compra se entrega en mano, nunca se deja en la puerta.",
            "Sí, entregado en mano", "No");
        if (!confirm)
            return;

        button.IsEnabled = false;
        var result = await VolunteerService.MarkDeliveredAsync(order, session?.Token);
        button.IsEnabled = true;
        if (result.Status is ServerStatus.Ok or ServerStatus.NotConfigured or ServerStatus.NotFound)
        {
            orders.Remove(order);
            SemanticScreenReader.Announce("Pedido marcado como entregado");
            _ = LoadSummaryAsync();
            return;
        }
        await HandleProblemAsync(result);
    }

    // ───────────── Protocolo de entrega (pregunta 6.4) ─────────────
    // 1. Emergencia clara (caída, inconsciente, muy desorientada): primero el 112.
    // 2. No abre: llamarla. Si no contesta, llamar a su contacto de emergencia.
    // 3. No se localiza a nadie: avisar al coordinador de voluntarios del ayuntamiento, que decide los siguientes pasos.
    // La compra nunca se deja en la puerta sin entregarla en mano. Cada paso queda anotado en el pedido.
    // ⚠ Protocolo PROVISIONAL: el definitivo lo acordarán el ayuntamiento y sus servicios sociales.

    const string EmergencyOption = "🚑  Está caída, inconsciente o muy desorientada";
    const string NoAnswerOption = "🚪  No abre la puerta";
    const string OtherOption = "📝  Otro problema";

    async void OnProblemClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: VolunteerOrder order })
            return;

        var choice = await DisplayActionSheetAsync("¿Qué ocurre?", "Volver", null, EmergencyOption, NoAnswerOption, OtherOption);
        switch (choice)
        {
            case EmergencyOption:
                await EmergencyAsync(order);
                break;
            case NoAnswerOption:
                await NoAnswerAsync(order);
                break;
            case OtherOption:
                await OtherProblemAsync(order);
                break;
        }
    }

    async Task EmergencyAsync(VolunteerOrder order)
    {
        _ = VolunteerService.ReportIncidentAsync(order, IncidentKind.Emergency, null, session?.Token);
        bool call = await DisplayAlertAsync("Llama al 112 ahora",
            "Ante una emergencia, lo primero es llamar al 112 y seguir sus indicaciones. Quédate con la persona si puedes.",
            "📞  Llamar al 112", "Ya he llamado");
        if (call)
            await CallAsync("112");

        await DisplayAlertAsync("Después del 112",
            "Cuando puedas, avisa a su contacto de emergencia y al coordinador de voluntarios. Toca otra vez «Problema en la entrega» → «No abre la puerta» si necesitas sus teléfonos.",
            "Entendido");
    }

    async Task NoAnswerAsync(VolunteerOrder order)
    {
        // Paso 1: llamarla.
        const string callPerson = "📞  Llamarla por teléfono";
        const string noAnswer = "Ya la he llamado y no contesta";
        var step1 = await DisplayActionSheetAsync($"Primero, llama a {order.NameDisplay}", "Volver", null, callPerson, noAnswer);
        if (step1 == callPerson && order.Phone is { Length: > 0 } phone)
        {
            await CallAsync(phone);
            return; // Si sigue sin abrir, volverá aquí y elegirá «no contesta».
        }
        if (step1 != noAnswer)
            return;

        _ = VolunteerService.ReportIncidentAsync(order, IncidentKind.NoAnswer, null, session?.Token);

        // Paso 2: sus contactos de emergencia.
        if (order.EmergencyContacts is { Count: > 0 } contacts)
        {
            const string nobody = "No contesta nadie";
            var options = contacts.Select(c => $"📞  {c.Name} ({UserProfile.FormatPhone(c.Phone)})").Append(nobody).ToArray();
            var step2 = await DisplayActionSheetAsync("Llama a su contacto de emergencia", "Volver", null, options);
            var index = Array.IndexOf(options, step2);
            if (index >= 0 && index < contacts.Count)
            {
                await CallAsync(contacts[index].Phone);
                return;
            }
            if (step2 != nobody)
                return;
        }
        else
        {
            await DisplayAlertAsync("No tiene contactos de emergencia",
                "Esta persona no tiene contactos de emergencia en GoMad. Pasa al siguiente paso: avisar al coordinador.", "Entendido");
        }

        // Paso 3: el coordinador.
        _ = VolunteerService.ReportIncidentAsync(order, IncidentKind.NobodyReached, null, session?.Token);
        await NotifyCoordinatorAsync("No localizas a nadie. Avisa al coordinador de voluntarios del ayuntamiento: él decidirá los siguientes pasos.");
    }

    async Task OtherProblemAsync(VolunteerOrder order)
    {
        var note = await DisplayPromptAsync("Otro problema", "Cuéntanos qué ha pasado (por ejemplo, un trato inadecuado o una compra que no corresponde).",
            "Enviar", "Volver", maxLength: 500);
        if (string.IsNullOrWhiteSpace(note))
            return;
        var status = await VolunteerService.ReportIncidentAsync(order, IncidentKind.Other, note, session?.Token);
        if (status == ServerStatus.Unauthorized)
        {
            await ExpiredSessionAsync();
            return;
        }
        await NotifyCoordinatorAsync(status is ServerStatus.Ok or ServerStatus.NotConfigured
            ? "Lo hemos anotado. Si es algo grave, avisa también al coordinador de voluntarios."
            : "No hay conexión y no se ha podido anotar. Avisa al coordinador de voluntarios.");
    }

    async Task NotifyCoordinatorAsync(string message)
    {
        const string reminder = "\n\nRecuerda: no dejes la compra en la puerta sin entregarla en mano.";
        if (string.IsNullOrWhiteSpace(coordinatorPhone))
        {
            await DisplayAlertAsync("Coordinador de voluntarios", message + reminder, "Entendido");
            return;
        }
        if (await DisplayAlertAsync("Coordinador de voluntarios", message + reminder, "📞  Llamar al coordinador", "Ahora no"))
            await CallAsync(coordinatorPhone);
    }

    // ───────────── Comunes ─────────────

    async Task CallAsync(string phone)
    {
        try
        {
            if (PhoneDialer.Default.IsSupported)
            {
                PhoneDialer.Default.Open(phone);
                return;
            }
        }
        catch (Exception)
        {
            // Se informa abajo.
        }
        await DisplayAlertAsync("No se puede llamar",
            $"Este dispositivo no puede hacer llamadas. El teléfono es {UserProfile.FormatPhone(phone)}.", "Entendido");
    }

    /// <summary>Si algo ha ido mal, lo explica (y recarga la lista). Devuelve true si ha habido un problema.</summary>
    async Task<bool> HandleProblemAsync(VolunteerActionResult result)
    {
        switch (result.Status)
        {
            case ServerStatus.Ok or ServerStatus.NotConfigured:
                return false;
            case ServerStatus.Unauthorized:
                await ExpiredSessionAsync();
                return true;
            case ServerStatus.Refused or ServerStatus.NotFound:
                await DisplayAlertAsync("No se ha podido", result.Message ?? "Este pedido ha cambiado. Actualizamos la lista.", "Entendido");
                await LoadOrdersAsync();
                return true;
            default:
                await DisplayAlertAsync("No se ha podido guardar", "No hay conexión con GoMad. Inténtalo otra vez en un momento.", "Entendido");
                return true;
        }
    }

    async void OnExitClicked(object? sender, EventArgs e)
    {
        if (session is not null)
            await VolunteerService.LogoutAsync(session.Token);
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
