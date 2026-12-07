using Microsoft.Maui.ApplicationModel.Communication;

namespace GoMad.Services;

public static class HelpCall
{
    /// <summary>
    /// Pide confirmación antes de llamar, para evitar llamadas por un toque accidental.
    /// </summary>
    public static async Task ConfirmAndCallAsync(Page page)
    {
        bool call = await page.DisplayAlertAsync(
            "Llamar para pedir ayuda",
            "Vamos a llamar a una persona de GoMad. ¿Quieres llamar ahora?\n\n" +
            "Si es una emergencia o te encuentras mal, llama al 112.",
            "Sí, llamar",
            "No");
        if (!call)
            return;

        try
        {
            if (PhoneDialer.Default.IsSupported)
                PhoneDialer.Default.Open(AppConfig.HelpPhoneNumber);
            else
                await page.DisplayAlertAsync("No se puede llamar",
                    $"Este dispositivo no puede hacer llamadas. Puedes llamar al {AppConfig.HelpPhoneNumber} desde otro teléfono.",
                    "Entendido");
        }
        catch (Exception)
        {
            await page.DisplayAlertAsync("No se puede llamar",
                $"No hemos podido abrir el teléfono. Puedes llamar al {AppConfig.HelpPhoneNumber}.",
                "Entendido");
        }
    }
}
