using GoMad.Services;
using Microsoft.Maui.Accessibility;

namespace GoMad;

/// <summary>
/// El familiar o vecino pide ser contacto de emergencia de alguien con su código GoMad (pregunta 7.1).
/// No hace falta que se registre en GoMad: se abre desde la pantalla de registro.
/// La persona tiene que aceptarlo en <see cref="EmergencyContactsPage"/>.
/// </summary>
public partial class ContactRequestPage : ContentPage
{
    public ContactRequestPage()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadRequestsAsync();
    }

    async void OnSendClicked(object? sender, EventArgs e)
    {
        ErrorLabel.IsVisible = false;
        var code = ContactService.NormalizeId(CodeEntry.Text);
        var name = (NameEntry.Text ?? "").Trim();
        var phone = (PhoneEntry.Text ?? "").Trim();

        string? error = code.Length != 8 ? "El código GoMad tiene 8 letras y números. Ejemplo: 7KQ4-X9PA."
            : name.Length < 2 ? "Escribe tu nombre."
            : phone.Count(char.IsDigit) < 9 ? "Escribe tu teléfono (al menos 9 números)."
            : null;
        if (error is not null)
        {
            ShowError(error);
            return;
        }
        if (!OrderService.HasServer)
        {
            ShowError("Esta versión de prueba no tiene conexión con GoMad.");
            return;
        }

        SendButton.IsEnabled = false;
        var result = await ContactService.SendRequestAsync(code, name, phone);
        SendButton.IsEnabled = true;

        switch (result)
        {
            case ContactRequestResult.Sent:
                CodeEntry.Text = "";
                await DisplayAlertAsync("Solicitud enviada",
                    "Ahora esa persona tiene que aceptarla en su teléfono, en «Mis contactos de emergencia». Aquí verás si la ha aceptado.",
                    "Entendido");
                await LoadRequestsAsync();
                break;
            case ContactRequestResult.NotFound:
                ShowError("No hay nadie con ese código. Revisa que esté bien escrito.");
                break;
            case ContactRequestResult.TooMany:
                ShowError("Has hecho demasiados intentos. Espera un rato y vuelve a probar.");
                break;
            default:
                ShowError("No hay conexión con GoMad. Inténtalo otra vez en un momento.");
                break;
        }
    }

    void ShowError(string text)
    {
        ErrorLabel.Text = text;
        ErrorLabel.IsVisible = true;
        SemanticScreenReader.Announce(text);
    }

    async Task LoadRequestsAsync()
    {
        var requests = await ContactService.GetMyRequestsAsync();
        RequestsList.Children.Clear();
        RequestsTitle.IsVisible = requests.Count > 0;

        foreach (var request in requests)
        {
            var status = OrderService.HasServer ? await ContactService.GetRequestStatusAsync(request) : null;
            var who = string.IsNullOrWhiteSpace(status?.BeneficiaryName)
                ? $"Código {ContactService.FormatId(request.BeneficiaryId)}"
                : $"{status.BeneficiaryName} ({ContactService.FormatId(request.BeneficiaryId)})";
            var state = status?.Status switch
            {
                "aceptado" => "✔ Te ha aceptado como contacto de emergencia",
                "pendiente" => "⏳ Todavía no la ha aceptado",
                null => "Sin datos: puede que no haya conexión o que la haya rechazado",
                _ => "✖ No la ha aceptado",
            };

            RequestsList.Children.Add(new Border
            {
                Style = (Style)Application.Current!.Resources["Card"],
                Content = new VerticalStackLayout
                {
                    Spacing = 6,
                    Children =
                    {
                        new Label { Text = who, FontSize = 20, FontFamily = "OpenSansSemibold" },
                        new Label { Text = state, Style = (Style)Application.Current.Resources["Caption"] },
                        new Label { Text = $"Enviada el {request.CreatedAt.ToLocalTime():dd/MM/yyyy}", Style = (Style)Application.Current.Resources["Caption"] },
                    },
                },
            });
        }
    }
}
