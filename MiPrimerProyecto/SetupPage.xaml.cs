using CommunityToolkit.Maui.Media;
using GoMad.Services;
using Microsoft.Maui.Accessibility;
using Microsoft.Maui.ApplicationModel;

namespace GoMad;

/// <summary>
/// Registro (primera vez) y edición de los datos de la persona: nombre, teléfono y dirección.
/// </summary>
public partial class SetupPage : ContentPage
{
    readonly bool isEditing;
    bool isSaving;

    /// <param name="isEditing">true si se abre desde la pantalla principal para cambiar los datos.</param>
    public SetupPage(bool isEditing = false)
    {
        InitializeComponent();
        this.isEditing = isEditing;

        var profile = UserProfile.Load();
        NameEntry.Text = profile.Name;
        PhoneEntry.Text = profile.Phone;
        PostalCodeEntry.Text = profile.PostalCode;
        StreetEntry.Text = profile.Street;
        FloorEntry.Text = profile.Floor;
        DirectionsEntry.Text = profile.Directions;

        NameEntry.Completed += (_, _) => PhoneEntry.Focus();
        PhoneEntry.Completed += (_, _) => PostalCodeEntry.Focus();
        PostalCodeEntry.Completed += (_, _) => StreetEntry.Focus();
        StreetEntry.Completed += (_, _) => FloorEntry.Focus();
        FloorEntry.Completed += (_, _) => DirectionsEntry.Focus();
        DirectionsEntry.Completed += (_, _) => OnContinueClicked(ContinueButton, EventArgs.Empty);
        HelpButton.IsVisible = AppConfig.HasHelpPhone;

        if (isEditing)
        {
            TitleLabel.Text = "Mis datos";
            ContinueButton.Text = "Guardar cambios";
        }

        // Privacidad y acceso de voluntarios solo en el primer registro; «Borrar mis datos» solo en «Mis datos».
        PrivacyCard.IsVisible = !isEditing;
        VolunteerSection.IsVisible = !isEditing;
        MyDataSection.IsVisible = isEditing;
        PrivacyPolicyButton.IsVisible = AppConfig.PrivacyPolicyUrl is not null;
    }

    async void OnPrivacyPolicyClicked(object? sender, EventArgs e)
    {
        if (AppConfig.PrivacyPolicyUrl is not { } url)
        {
            await DisplayAlertAsync("Política de privacidad",
                "La política de privacidad está en la web de GoMad.", "Entendido");
            return;
        }
        try
        {
            await Browser.Default.OpenAsync(url, BrowserLaunchMode.SystemPreferred);
        }
        catch (Exception)
        {
            await DisplayAlertAsync("No se puede abrir", $"Puedes leerla en {url}", "Entendido");
        }
    }

    /// <summary>
    /// Derecho de supresión (RGPD art. 17): borra sus pedidos del servidor y todo lo guardado en el teléfono, y vuelve
    /// al registro. Si no hay conexión no borra nada (para no dejar pedidos en el servidor sin que lo sepa).
    /// </summary>
    async void OnDeleteDataClicked(object? sender, EventArgs e)
    {
        bool sure = await DisplayAlertAsync("¿Borrar todos tus datos?",
            "Se borrarán tu nombre, teléfono y dirección y todos tus pedidos, de este teléfono y de GoMad. " +
            "Los pedidos que aún no se hayan entregado se cancelarán. No se puede deshacer.",
            "Sí, borrar todo", "No");
        if (!sure)
            return;

        DeleteDataButton.IsEnabled = false;
        bool deleted = await OrderService.DeleteMyDataAsync();
        DeleteDataButton.IsEnabled = true;

        if (!deleted)
        {
            await DisplayAlertAsync("No se ha podido borrar",
                "No hay conexión con GoMad. Inténtalo otra vez en un momento.", "Entendido");
            return;
        }

        await DisplayAlertAsync("Datos borrados", "Hemos borrado todos tus datos de GoMad.", "Vale");
        App.SetRootPage(new SetupPage());
    }

    void OnPrivacyLabelTapped(object? sender, TappedEventArgs e) => PrivacyCheck.IsChecked = !PrivacyCheck.IsChecked;

    void OnPrivacyCheckedChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (e.Value && ErrorLabel.IsVisible && ErrorLabel.Text.Contains("casilla"))
            ErrorLabel.IsVisible = false;
    }

    async void OnVolunteerClicked(object? sender, EventArgs e) => await VolunteerPage.OpenAsync(this);

    async void OnEmergencyContactClicked(object? sender, EventArgs e) => await Navigation.PushAsync(new ContactRequestPage());

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.Microphone>();
            UpdateMicButton(status == PermissionStatus.Granted);
        }
        catch (Exception)
        {
            // Plataforma sin permiso de micrófono declarado: se deja el botón para pedirlo.
            UpdateMicButton(false);
        }
    }

    void UpdateMicButton(bool granted)
    {
        MicPermissionButton.Text = granted ? "✔  Micrófono permitido" : "Permitir el micrófono";
        MicPermissionButton.IsEnabled = !granted;
        SemanticProperties.SetDescription(MicPermissionButton,
            granted ? "Micrófono permitido" : "Permitir el micrófono");
    }

    async void OnGrantMicPermission(object? sender, EventArgs e)
    {
        bool granted;
        try
        {
            granted = await SpeechToText.Default.RequestPermissions(CancellationToken.None);
        }
        catch (Exception)
        {
            granted = false;
        }
        UpdateMicButton(granted);

        if (granted)
        {
            SemanticScreenReader.Announce("Micrófono permitido");
        }
        else
        {
            await DisplayAlertAsync("Micrófono no permitido",
                "Sin el micrófono no podrás pedir hablando, pero sí escribiendo. Puedes permitirlo más tarde en los ajustes del teléfono.",
                "Entendido");
        }
    }

    async void OnContinueClicked(object? sender, EventArgs e)
    {
        if (isSaving)
            return;

        var profile = new UserProfile(
            NameEntry.Text ?? string.Empty,
            PhoneEntry.Text ?? string.Empty,
            PostalCodeEntry.Text ?? string.Empty,
            StreetEntry.Text ?? string.Empty)
        {
            Floor = FloorEntry.Text ?? string.Empty,
            Directions = DirectionsEntry.Text ?? string.Empty,
        }.Normalized();

        if (profile.Validate() is { } problem)
        {
            ShowError(problem.Message);
            EntryFor(problem.Field).Focus();
            return;
        }

        if (!isEditing && !PrivacyCheck.IsChecked)
        {
            ShowError("Marca la casilla para aceptar que guardemos tus datos. Sin ellos no podemos llevarte el pedido.");
            PrivacyCheck.Focus();
            return;
        }

        isSaving = true;
        ErrorLabel.IsVisible = false;
        try
        {
            // Durante el piloto solo se admiten los códigos postales de Galapagar (pregunta S6). Si no hay conexión se
            // deja seguir: el servidor lo comprobará al enviar el pedido.
            ContinueButton.IsEnabled = false;
            if (await OrderService.CheckZoneAsync(profile.PostalCode) is { Servida: false } zone)
            {
                ShowError(zone.Mensaje ?? "GoMad todavía no está disponible en tu municipio. Revisa que el código postal sea correcto.");
                PostalCodeEntry.Focus();
                return;
            }
        }
        finally
        {
            ContinueButton.IsEnabled = true;
            isSaving = false;
        }

        isSaving = true;
        profile.Save();

        if (isEditing)
        {
            SemanticScreenReader.Announce("Datos guardados");
            await Navigation.PopAsync();
        }
        else
        {
            App.SetRootPage(new MainClientPage());
        }
    }

    void ShowError(string message)
    {
        ErrorLabel.Text = "⚠  " + message;
        ErrorLabel.IsVisible = true;
        SemanticScreenReader.Announce(message);
    }

    Entry EntryFor(ProfileField field) => field switch
    {
        ProfileField.Name => NameEntry,
        ProfileField.Phone => PhoneEntry,
        ProfileField.PostalCode => PostalCodeEntry,
        ProfileField.Floor => FloorEntry,
        ProfileField.Directions => DirectionsEntry,
        _ => StreetEntry,
    };

    async void OnHelpCallClicked(object? sender, EventArgs e) => await HelpCall.ConfirmAndCallAsync(this);
}
