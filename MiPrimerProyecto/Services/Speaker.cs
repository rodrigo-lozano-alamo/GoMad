using System.Diagnostics;
using System.Globalization;
using Microsoft.Maui.Media;

namespace GoMad.Services;

/// <summary>
/// Lee textos en voz alta en el idioma de <see cref="AppConfig.SpeechCulture"/>. Útil para personas
/// con poca visión y para confirmar el pedido sin tener que leer la pantalla.
/// Solo suena una frase a la vez: empezar otra corta la anterior.
/// </summary>
public static class Speaker
{
    static Task<Locale?>? localeTask;
    static CancellationTokenSource? current;

    public static async Task SpeakAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        Stop();
        var cts = new CancellationTokenSource();
        current = cts;

        try
        {
            var locale = await (localeTask ??= FindLocaleAsync());
            cts.Token.ThrowIfCancellationRequested();
            await TextToSpeech.Default.SpeakAsync(text, new SpeechOptions { Locale = locale, Volume = 1f }, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // Si el dispositivo no tiene voz instalada no bloqueamos la app.
            Debug.WriteLine($"[Speaker] No se pudo hablar: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(current, cts))
                current = null;
            cts.Dispose();
        }
    }

    public static void Stop()
    {
        var cts = current;
        current = null;
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    static async Task<Locale?> FindLocaleAsync()
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(AppConfig.SpeechCulture);
            var language = culture.TwoLetterISOLanguageName;
            var country = culture.Name.Split('-').ElementAtOrDefault(1) ?? string.Empty;

            var locales = (await TextToSpeech.Default.GetLocalesAsync()).ToList();
            return locales.FirstOrDefault(l => Same(l.Language, language) && Same(l.Country, country))
                ?? locales.FirstOrDefault(l => l.Language?.StartsWith(language, StringComparison.OrdinalIgnoreCase) == true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine($"[Speaker] No se pudieron leer las voces: {ex.Message}");
            return null; // Se usará la voz por defecto del sistema.
        }

        static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
