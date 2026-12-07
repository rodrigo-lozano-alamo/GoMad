using System.Globalization;
using System.Text;
using CommunityToolkit.Maui.Media;
using GoMad.Services;
using Microsoft.Maui.Accessibility;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;

namespace GoMad;

/// <summary>
/// Pantalla principal: la persona pulsa el micrófono, dice su pedido, se transcribe a texto
/// (reconocimiento de voz del propio teléfono, en español), lo revisa y lo envía.
/// </summary>
public partial class MainClientPage : ContentPage
{
    readonly ISpeechToText speech = SpeechToText.Default;
    readonly StringBuilder liveTranscript = new();

    bool isListening;
    bool isBusy;
    bool isSending;
    bool isPulsing;
    bool isInterpreting; // esperando a que el servidor interprete lo dictado
    string committedText = string.Empty; // texto que ya había antes de empezar a hablar
    TaskCompletionSource? recognitionCompleted;

    public MainClientPage()
    {
        InitializeComponent();
        SetListeningUi(false);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        speech.RecognitionResultUpdated += OnRecognitionUpdated;
        speech.RecognitionResultCompleted += OnRecognitionCompleted;

        // Puede haber cambiado en «Mis datos».
        var profile = UserProfile.Load();
        DeliveryAddressLabel.Text = $"🏠  Te lo llevamos a: {profile.Street} (CP {profile.PostalCode})";

        _ = SendPendingOrdersAsync();
    }

    /// <summary>Envía los pedidos que se quedaron guardados por falta de internet y avisa si se han enviado.</summary>
    async Task SendPendingOrdersAsync()
    {
        int sent = await OrderService.RetryPendingAsync();
        if (sent == 0 || isListening || isSending)
            return;

        var message = sent == 1
            ? "Tu pedido pendiente ya se ha enviado a los voluntarios."
            : $"Tus {sent} pedidos pendientes ya se han enviado a los voluntarios.";
        StatusLabel.Text = "✔ " + message;
        SemanticScreenReader.Announce(message);
    }

    protected override async void OnDisappearing()
    {
        base.OnDisappearing();
        speech.RecognitionResultUpdated -= OnRecognitionUpdated;
        speech.RecognitionResultCompleted -= OnRecognitionCompleted;
        Speaker.Stop();

        if (isListening)
        {
            await StopListenSafeAsync();
            FinishListening(liveTranscript.ToString(), speakResult: false);
        }
    }

    // ───────────── Micrófono ─────────────

    async void OnMicToggleClicked(object? sender, EventArgs e)
    {
        if (isBusy)
            return;
        isBusy = true;
        try
        {
            if (isListening)
                await StopListeningAsync();
            else
                await StartListeningAsync();
        }
        finally
        {
            isBusy = false;
        }
    }

    async Task StartListeningAsync()
    {
        // Que el teléfono no esté hablando mientras escuchamos (se grabaría a sí mismo).
        Speaker.Stop();

        bool granted = await speech.RequestPermissions(CancellationToken.None);
        if (!granted)
        {
            await DisplayAlertAsync("Necesitamos el micrófono",
                "Para pedir hablando, permite el micrófono en los ajustes del teléfono. Mientras tanto, puedes escribir tu pedido.",
                "Entendido");
            return;
        }

        committedText = OrderEditor.Text?.Trim() ?? string.Empty;
        liveTranscript.Clear();
        LiveTranscriptLabel.Text = string.Empty;
        recognitionCompleted = null;
        SetListeningUi(true);

        try
        {
            await speech.StartListenAsync(new SpeechToTextOptions
            {
                Culture = CultureInfo.GetCultureInfo(AppConfig.SpeechCulture),
                ShouldReportPartialResults = true,
                // Margen amplio para pausas al hablar; si la persona olvida pulsar "Parar", se para sola.
                AutoStopSilenceTimeout = TimeSpan.FromSeconds(4),
            }, CancellationToken.None);

            Vibrate();
        }
        catch (Exception)
        {
            SetListeningUi(false);
            await DisplayAlertAsync("No se puede usar la voz",
                "Este teléfono no permite reconocer la voz ahora mismo. Puedes escribir tu pedido o llamar para pedir ayuda.",
                "Entendido");
        }
    }

    async Task StopListeningAsync()
    {
        recognitionCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await StopListenSafeAsync();

        // El texto definitivo llega por el evento RecognitionResultCompleted.
        // Si tarda demasiado usamos lo que se haya reconocido hasta ahora.
        await Task.WhenAny(recognitionCompleted.Task, Task.Delay(2000));
        if (isListening)
            FinishListening(liveTranscript.ToString());
    }

    async Task StopListenSafeAsync()
    {
        try
        {
            await speech.StopListenAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            // Ya estaba parado.
        }
    }

    void OnRecognitionUpdated(object? sender, SpeechToTextRecognitionResultUpdatedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!isListening)
                return;
            // Según la plataforma llega solo el trozo nuevo o el texto acumulado: soportamos ambos.
            var partial = e.RecognitionResult ?? string.Empty;
            var current = liveTranscript.ToString().Trim();
            if (current.Length > 0 && partial.TrimStart().StartsWith(current, StringComparison.OrdinalIgnoreCase))
                liveTranscript.Clear();
            liveTranscript.Append(partial);
            LiveTranscriptLabel.Text = "«" + liveTranscript.ToString().Trim() + "…»";
        });
    }

    void OnRecognitionCompleted(object? sender, SpeechToTextRecognitionResultCompletedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            recognitionCompleted?.TrySetResult();
            if (!isListening)
                return;

            var result = e.RecognitionResult;
            var text = result.IsSuccessful && !string.IsNullOrWhiteSpace(result.Text)
                ? result.Text
                : liveTranscript.ToString();
            FinishListening(text);
        });
    }

    void FinishListening(string? heard, bool speakResult = true)
    {
        SetListeningUi(false);
        Vibrate();

        heard = heard?.Trim();
        if (string.IsNullOrEmpty(heard))
        {
            const string notHeard = "No te he oído bien. Toca «Hablar» e inténtalo otra vez, un poco más cerca del teléfono.";
            StatusLabel.Text = notHeard;
            if (speakResult)
                _ = Speaker.SpeakAsync(notHeard);
            return;
        }

        heard = char.ToUpper(heard[0], CultureInfo.CurrentCulture) + heard[1..];
        _ = ApplyHeardAsync(heard, speakResult);
    }

    /// <summary>
    /// El servidor interpreta lo dicho (¿es un pedido o ha pulsado sin querer?, ver GoMad.Server/Ia). Si no hay
    /// servidor o no responde, se sigue como siempre: se añade lo oído y la persona lo revisa antes de enviar.
    /// </summary>
    async Task ApplyHeardAsync(string heard, bool speakResult)
    {
        var previous = committedText;
        isInterpreting = true;
        UpdateActionButtons();
        StatusLabel.Text = "Un momento, estoy entendiendo tu pedido…";
        OrderInterpretation? result;
        try
        {
            result = await OrderService.InterpretAsync(heard);
        }
        finally
        {
            isInterpreting = false;
        }

        if (result is { IsNotAnOrder: true })
        {
            OrderEditor.Text = previous;
            UpdateActionButtons();
            StatusLabel.Text = previous.Length > 0
                ? "No he añadido nada. Tu pedido sigue como estaba."
                : "No se ha enviado nada. Cuando quieras pedir algo, toca «Hablar».";
            if (speakResult)
                _ = Speaker.SpeakAsync(string.IsNullOrWhiteSpace(result.Respuesta)
                    ? "Parece que no querías hacer un pedido. No se ha enviado nada."
                    : result.Respuesta);
            return;
        }

        var text = string.IsNullOrWhiteSpace(result?.TextoCorregido) ? heard : result.TextoCorregido.Trim();
        OrderEditor.Text = Combine(previous, text);
        UpdateActionButtons();

        if (result is { IsUnclear: true })
        {
            StatusLabel.Text = "No estoy seguro de haberte entendido. Revisa el texto: si está bien, toca «Enviar pedido»; si no, «Borrar».";
            if (speakResult)
                _ = Speaker.SpeakAsync(string.IsNullOrWhiteSpace(result.Respuesta)
                    ? "No estoy seguro de haberte entendido. Revisa tu pedido."
                    : result.Respuesta);
            return;
        }

        StatusLabel.Text = "¡Entendido! Revisa tu pedido y toca «Enviar pedido».";
        if (speakResult)
            _ = Speaker.SpeakAsync(!string.IsNullOrWhiteSpace(result?.Respuesta) && previous.Length == 0
                ? result.Respuesta
                : $"He entendido: {OrderEditor.Text}. Si está bien, toca Enviar pedido.");
    }

    void SetListeningUi(bool listening)
    {
        isListening = listening;

        MicButton.Text = listening ? "⏹\nParar" : "🎤\nHablar";
        MicButton.BackgroundColor = Res(listening ? "Danger" : "Primary");
        MicButton.TextColor = Colors.White;
        SemanticProperties.SetDescription(MicButton, listening ? "Parar de escuchar" : "Hablar para hacer un pedido");
        SemanticProperties.SetHint(MicButton, listening
            ? "Toca cuando hayas terminado de decir tu pedido"
            : "Toca y di en voz alta lo que necesitas");

        LiveTranscriptLabel.IsVisible = listening;
        if (listening)
        {
            StatusLabel.Text = "Te escucho… habla ahora.\nCuando termines, toca «Parar».";
            _ = PulseWhileListeningAsync();
        }
        else if (string.IsNullOrWhiteSpace(OrderEditor.Text))
        {
            StatusLabel.Text = "Toca el botón verde y di qué necesitas.";
        }
        else
        {
            StatusLabel.Text = "Si quieres añadir algo más, toca «Hablar» otra vez.";
        }

        UpdateActionButtons();
    }

    async Task PulseWhileListeningAsync()
    {
        if (isPulsing)
            return; // Ya hay una animación en marcha.
        isPulsing = true;
        try
        {
            PulseRing.Opacity = 1;
            while (isListening)
            {
                await PulseRing.ScaleToAsync(1.12, 650, Easing.SinInOut);
                await PulseRing.ScaleToAsync(0.95, 650, Easing.SinInOut);
            }
            await PulseRing.FadeToAsync(0, 200);
            PulseRing.Scale = 1;
        }
        finally
        {
            isPulsing = false;
        }
    }

    /// <summary>Junta el texto que ya había con el nuevo, separados por un punto.</summary>
    static string Combine(string previous, string addition)
    {
        previous = previous.Trim();
        return previous.Length == 0 ? addition : $"{previous.TrimEnd('.')}. {addition}";
    }

    // ───────────── Pedido ─────────────

    void OnOrderTextChanged(object? sender, TextChangedEventArgs e) => UpdateActionButtons();

    void UpdateActionButtons()
    {
        bool hasText = !string.IsNullOrWhiteSpace(OrderEditor.Text);
        bool idle = !isListening && !isSending && !isInterpreting;

        SendButton.IsEnabled = hasText && idle;
        ReadBackButton.IsEnabled = hasText && idle;
        ClearButton.IsEnabled = hasText && idle;
        OrderEditor.IsReadOnly = !idle;
        MicButton.IsEnabled = !isSending && !isInterpreting;
        MyOrdersButton.IsEnabled = idle;
    }

    async void OnReadBackClicked(object? sender, EventArgs e)
    {
        var text = OrderEditor.Text?.Trim();
        if (!string.IsNullOrEmpty(text))
            await Speaker.SpeakAsync($"Tu pedido es: {text}");
    }

    async void OnClearClicked(object? sender, EventArgs e)
    {
        bool clear = await DisplayAlertAsync("¿Borrar el pedido?",
            "Se borrará el texto y podrás empezar de nuevo.", "Sí, borrar", "No");
        if (!clear)
            return;

        Speaker.Stop();
        OrderEditor.Text = string.Empty;
        committedText = string.Empty;
        SetListeningUi(false);
        SemanticScreenReader.Announce("Pedido borrado");
    }

    async void OnSendClicked(object? sender, EventArgs e)
    {
        var text = OrderEditor.Text?.Trim();
        if (string.IsNullOrEmpty(text))
            return;

        Speaker.Stop();
        var profile = UserProfile.Load();
        bool confirm = await DisplayAlertAsync("¿Enviamos tu pedido?",
            $"{text}\n\nTe lo llevaremos a:\n{profile.Street} (CP {profile.PostalCode})",
            "Sí, enviar", "No, todavía no");
        if (!confirm)
            return;

        SetSending(true);
        SendResult result;
        try
        {
            result = await OrderService.SendAsync(OrderService.Create(text, profile));
        }
        catch (Exception)
        {
            result = SendResult.Failed;
        }
        finally
        {
            SetSending(false);
        }

        if (result == SendResult.Failed)
        {
            const string failed = "No se ha podido enviar. Comprueba que tienes internet e inténtalo otra vez. Si sigue sin funcionar, toca «Llamar para pedir ayuda».";
            _ = Speaker.SpeakAsync(failed);
            await DisplayAlertAsync("No se ha podido enviar", failed, "Entendido");
            return;
        }

        string title, message;
        if (result == SendResult.Queued)
        {
            title = "Pedido guardado";
            message = "Ahora mismo no hay internet. Tu pedido está guardado y se enviará solo en cuanto haya conexión. Puedes verlo en «Mis pedidos anteriores».";
        }
        else
        {
            title = "¡Pedido enviado!";
            message = $"Un voluntario te lo llevará a {profile.Street}."
                + (string.IsNullOrWhiteSpace(profile.Phone)
                    ? string.Empty
                    : $" Antes te llamará al {UserProfile.FormatPhone(profile.Phone)}.");
        }

        Vibrate();
        _ = Speaker.SpeakAsync($"{title}. {message}");
        await DisplayAlertAsync(title, message, "Vale");

        Speaker.Stop();
        OrderEditor.Text = string.Empty;
        committedText = string.Empty;
        SetListeningUi(false);
    }

    void SetSending(bool sending)
    {
        isSending = sending;
        SendingIndicator.IsVisible = sending;
        SendingIndicator.IsRunning = sending;
        SendButton.Text = sending ? "Enviando…" : "✔  Enviar pedido";
        UpdateActionButtons();
    }

    // ───────────── Otros ─────────────

    async void OnEditDataClicked(object? sender, EventArgs e) =>
        await Navigation.PushAsync(new SetupPage(isEditing: true));

    async void OnMyOrdersClicked(object? sender, EventArgs e) =>
        await Navigation.PushAsync(new MyOrdersPage(RepeatOrder));

    /// <summary>Copia un pedido anterior al editor (se añade a lo que ya hubiera escrito).</summary>
    void RepeatOrder(string text)
    {
        OrderEditor.Text = Combine(OrderEditor.Text ?? string.Empty, text);
        committedText = OrderEditor.Text;
        StatusLabel.Text = "Revisa tu pedido y toca «Enviar pedido».";
        SemanticScreenReader.Announce("Pedido copiado. Revísalo y toca Enviar pedido.");
    }

    async void OnHelpCallClicked(object? sender, EventArgs e) => await HelpCall.ConfirmAndCallAsync(this);

    static void Vibrate()
    {
        try
        {
            HapticFeedback.Default.Perform(HapticFeedbackType.LongPress);
        }
        catch (Exception)
        {
            // Sin vibración en este dispositivo.
        }
    }

    static Color Res(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color
            ? color
            : Colors.Black;
}
