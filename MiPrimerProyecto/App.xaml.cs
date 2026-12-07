using GoMad.Services;
using Microsoft.Maui.Networking;

namespace GoMad;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();

		// Tema claro fijo: los colores están elegidos para máximo contraste sobre fondo claro.
		UserAppTheme = AppTheme.Light;

		// Cuando vuelve internet, se envían los pedidos que se quedaron guardados.
		Connectivity.Current.ConnectivityChanged += (_, e) =>
		{
			if (e.NetworkAccess == NetworkAccess.Internet)
				_ = OrderService.RetryPendingAsync();
		};
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new LoadingPage()) { Title = "GoMad" };
	}

	protected override void OnResume()
	{
		base.OnResume();
		_ = OrderService.RetryPendingAsync();
	}

	/// <summary>
	/// Cambia la página raíz (sin dejar atrás la pantalla de carga o de registro
	/// a la que se podría volver por error con el botón "Atrás").
	/// </summary>
	public static void SetRootPage(Page page)
	{
		var window = Current?.Windows.FirstOrDefault();
		if (window is not null)
			window.Page = new NavigationPage(page);
	}
}
