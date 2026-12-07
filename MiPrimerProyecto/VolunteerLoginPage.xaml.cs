using GoMad.Services;
using Microsoft.Maui.Accessibility;

namespace GoMad;

/// <summary>
/// Inicio de sesión de voluntarios: usuario, contraseña y código del municipio (5 cifras al azar que da GoMad).
/// Si es correcto, abre la lista de pedidos de ese municipio en lugar de esta pantalla.
/// </summary>
public partial class VolunteerLoginPage : ContentPage
{
    bool isBusy;

    public VolunteerLoginPage()
    {
        InitializeComponent();
        UserEntry.Completed += (_, _) => PasswordEntry.Focus();
        PasswordEntry.Completed += (_, _) => MunicipalityEntry.Focus();
    }

    async void OnLoginClicked(object? sender, EventArgs e)
    {
        if (isBusy)
            return;

        var user = UserEntry.Text?.Trim() ?? "";
        var password = PasswordEntry.Text ?? "";
        var municipality = MunicipalityEntry.Text?.Trim() ?? "";
        if (user.Length == 0 || password.Length == 0 || municipality.Length != 5 || !municipality.All(char.IsAsciiDigit))
        {
            ShowError("Rellena el usuario, la contraseña y el código de 5 cifras de tu municipio.");
            return;
        }

        SetBusy(true);
        var (status, session) = await OrderService.LoginVolunteerAsync(user, password, municipality);
        SetBusy(false);

        switch (status)
        {
            case VolunteerLoginStatus.Ok when session is not null:
                await VolunteerPage.SaveSessionAsync(session);
                // Se sustituye esta pantalla por la de pedidos: «Atrás» vuelve al inicio, no al formulario.
                var page = new VolunteerPage(session);
                Navigation.InsertPageBefore(page, this);
                await Navigation.PopAsync();
                break;
            case VolunteerLoginStatus.WrongCredentials:
                PasswordEntry.Text = "";
                ShowError("El usuario o la contraseña no son correctos.");
                break;
            case VolunteerLoginStatus.WrongMunicipality:
                ShowError("Ese código de municipio no es correcto o no es uno de los tuyos. Recuerda: no es el código postal.");
                break;
            case VolunteerLoginStatus.TooManyAttempts:
                ShowError("Demasiados intentos seguidos. Espera un minuto y vuelve a probar.");
                break;
            default:
                ShowError("No se puede conectar con GoMad. Comprueba que tienes internet e inténtalo otra vez.");
                break;
        }
    }

    void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorLabel.IsVisible = true;
        SemanticScreenReader.Announce(message);
    }

    void SetBusy(bool busy)
    {
        isBusy = busy;
        BusyIndicator.IsVisible = busy;
        BusyIndicator.IsRunning = busy;
        LoginButton.IsEnabled = !busy;
        LoginButton.Text = busy ? "Comprobando…" : "Entrar";
        if (busy)
            ErrorLabel.IsVisible = false;
    }
}
