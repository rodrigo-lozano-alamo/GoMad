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
    }

    async void OnRepeatClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: Order order })
            return;

        onRepeat(order.Text);
        await Navigation.PopAsync();
    }
}
