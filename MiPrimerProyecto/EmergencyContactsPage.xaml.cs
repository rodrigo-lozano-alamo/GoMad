using System.Collections.ObjectModel;
using GoMad.Services;
using Microsoft.Maui.Accessibility;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace GoMad;

/// <summary>
/// La persona que pide ve aquí su código GoMad y decide quién es su contacto de emergencia (preguntas 7.1–7.4).
/// Un familiar o vecino pide serlo desde su propio teléfono (<see cref="ContactRequestPage"/>) con ese código;
/// solo cuenta cuando la persona lo acepta aquí. El voluntario que lleva un pedido ve sus contactos aceptados.
/// </summary>
public partial class EmergencyContactsPage : ContentPage
{
    readonly ObservableCollection<ContactView> contacts = [];
    string? beneficiaryId;
    bool isLoading;

    public EmergencyContactsPage()
    {
        InitializeComponent();
        ContactsList.ItemsSource = contacts;
        ShareButton.IsVisible = false;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    async void OnRefreshing(object? sender, EventArgs e)
    {
        await LoadAsync();
        Refresher.IsRefreshing = false;
    }

    async Task LoadAsync()
    {
        if (isLoading)
            return;
        isLoading = true;
        try
        {
            if (!OrderService.HasServer)
            {
                IdLabel.Text = "—";
                IdHelpLabel.Text = "Los contactos de emergencia necesitan conexión con GoMad, y esta versión de prueba no la tiene.";
                return;
            }

            var me = await ContactService.EnsureBeneficiaryAsync(UserProfile.Load().Name);
            if (me is null)
            {
                IdLabel.Text = "—";
                ShowStatus("⚠ No hay conexión con GoMad. Desliza hacia abajo para reintentar.");
                return;
            }

            beneficiaryId = me.Id;
            IdLabel.Text = ContactService.FormatId(me.Id);
            SemanticProperties.SetDescription(IdLabel, "Tu código GoMad es " + string.Join(" ", me.Id.ToCharArray()));
            ShareButton.IsVisible = true;

            var list = await ContactService.GetContactsAsync();
            if (list is null)
            {
                ShowStatus("⚠ No se han podido leer tus contactos. Desliza hacia abajo para reintentar.");
                return;
            }

            StatusLabel.IsVisible = false;
            contacts.Clear();
            foreach (var contact in list.OrderBy(c => c.IsAccepted).ThenByDescending(c => c.CreatedAt))
                contacts.Add(contact);

            int pending = list.Count(c => c.IsPending);
            if (pending > 0)
                SemanticScreenReader.Announce(pending == 1
                    ? "Una persona quiere ser tu contacto de emergencia."
                    : $"{pending} personas quieren ser tu contacto de emergencia.");
        }
        finally
        {
            isLoading = false;
        }
    }

    void ShowStatus(string text)
    {
        StatusLabel.Text = text;
        StatusLabel.IsVisible = true;
    }

    async void OnShareClicked(object? sender, EventArgs e)
    {
        if (beneficiaryId is null)
            return;
        try
        {
            await Share.Default.RequestAsync(new ShareTextRequest
            {
                Title = "Mi código GoMad",
                Text = $"Mi código GoMad es {ContactService.FormatId(beneficiaryId)}. Para ser mi contacto de emergencia, "
                    + "abre GoMad y pulsa «Soy contacto de emergencias».",
            });
        }
        catch (Exception)
        {
            await DisplayAlertAsync("No se puede enviar", $"Tu código es {ContactService.FormatId(beneficiaryId)}. Díselo por teléfono.", "Entendido");
        }
    }

    async void OnAcceptClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: ContactView contact })
            return;
        bool confirm = await DisplayAlertAsync("¿Es de confianza?",
            $"{contact.Name} ({contact.PhoneDisplay}) será tu contacto de emergencia. Si el voluntario no consigue localizarte, "
            + "le llamará, y verá tu nombre y tu teléfono.",
            "Sí, aceptar", "No");
        if (confirm)
            await DecideAsync(contact, accept: true);
    }

    async void OnRejectClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: ContactView contact })
            await DecideAsync(contact, accept: false);
    }

    async void OnRemoveClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: ContactView contact })
            return;
        bool confirm = await DisplayAlertAsync("¿Quitar este contacto?",
            $"{contact.Name} dejará de ser tu contacto de emergencia.", "Sí, quitar", "No");
        if (confirm)
            await DecideAsync(contact, accept: false);
    }

    async Task DecideAsync(ContactView contact, bool accept)
    {
        if (!await ContactService.DecideAsync(contact, accept))
        {
            await DisplayAlertAsync("No se ha podido guardar", "No hay conexión con GoMad. Inténtalo otra vez en un momento.", "Entendido");
            return;
        }
        SemanticScreenReader.Announce(accept ? "Contacto aceptado" : "Contacto quitado");
        await LoadAsync();
    }
}
