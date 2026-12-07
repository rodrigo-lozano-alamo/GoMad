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

        NameEntry.Completed += (_, _) => PhoneEntry.Focus();
        PhoneEntry.Completed += (_, _) => PostalCodeEntry.Focus();
        PostalCodeEntry.Completed += (_, _) => StreetEntry.Focus();
        StreetEntry.Completed += (_, _) => OnContinueClicked(ContinueButton, EventArgs.Empty);

        if (isEditing)
        {
            TitleLabel.Text = "Mis datos";
            ContinueButton.Text = "Guardar cambios";
        }

        // Privacidad y acceso de voluntarios solo en el primer registro.
        PrivacyCard.IsVisible = !isEditing;
        VolunteerSection.IsVisible = !isEditing;
    }

    void OnPrivacyLabelTapped(object? sender, TappedEventArgs e) => PrivacyCheck.IsChecked = !PrivacyCheck.IsChecked;

    void OnPrivacyCheckedChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (e.Value && ErrorLabel.IsVisible && ErrorLabel.Text.Contains("casilla"))
            ErrorLabel.IsVisible = false;
    }

    async void OnVolunteerClicked(object? sender, EventArgs e) => await VolunteerPage.OpenAsync(this);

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
            StreetEntry.Text ?? string.Empty).Normalized();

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
        _ => StreetEntry,
    };

    async void OnHelpCallClicked(object? sender, EventArgs e) => await HelpCall.ConfirmAndCallAsync(this);
}
