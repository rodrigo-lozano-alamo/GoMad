using GoMad.Services;

namespace GoMad;

/// <summary>
/// Historial de pedidos hechos desde este teléfono. Permite repetir un pedido anterior
/// (útil para la compra habitual: pan, leche, medicinas...).
/// </summary>
public partial class MyOrdersPage : ContentPage
{
    readonly Action<string> onRepeat;

    /// <param name="onRepeat">Se llama con el texto del pedido elegido para repetirlo.</param>
    public MyOrdersPage(Action<string> onRepeat)
    {
        InitializeComponent();
        this.onRepeat = onRepeat;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        OrdersList.ItemsSource = await OrderService.GetLocalAsync();
        // Se pregunta al servidor cómo van y se vuelve a pintar si algo ha cambiado.
        if ((await OrderService.RefreshStatusesAsync()).Count > 0)
            OrdersList.ItemsSource = await OrderService.GetLocalAsync();
    }

    /// <summary>Cancelar: solo mientras ningún voluntario lo haya aceptado (pregunta 4.7).</summary>
    async void OnCancelClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: Order order } button)
            return;

        bool sure = await DisplayAlertAsync("¿Cancelar el pedido?", $"{order.Text}\n\nNo se te cobrará nada.", "Sí, cancelar", "No");
        if (!sure)
            return;

        button.IsEnabled = false;
        var (result, message) = await OrderService.CancelAsync(order);
        button.IsEnabled = true;
        switch (result)
        {
            case CancelResult.Cancelled:
                await Speaker.SpeakAsync("Pedido cancelado.");
                break;
            case CancelResult.AlreadyAccepted:
                await DisplayAlertAsync("Ya no se puede cancelar",
                    message ?? "Un voluntario ya se está encargando de tu pedido. Si necesitas cambiar algo, díselo cuando te llame.", "Entendido");
                break;
            case CancelResult.NotFound:
                await DisplayAlertAsync("No se ha podido cancelar", "Ese pedido ya no existe en GoMad.", "Entendido");
                break;
            default:
                await DisplayAlertAsync("No se ha podido cancelar", "No hay conexión con GoMad. Inténtalo otra vez en un momento.", "Entendido");
                break;
        }
        OrdersList.ItemsSource = await OrderService.GetLocalAsync();
    }

    async void OnRepeatClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: Order order })
            return;

        onRepeat(order.Text);
        await Navigation.PopAsync();
    }
}
