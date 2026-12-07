using GoMad.Services;

namespace GoMad;

public partial class LoadingPage : ContentPage
{
    bool started;

    public LoadingPage()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (started)
            return;
        started = true;

        await Task.WhenAll(Logo.FadeToAsync(1, 600, Easing.CubicOut), Task.Delay(1500));

        Page next = UserProfile.IsRegistered ? new MainClientPage() : new SetupPage();
        App.SetRootPage(next);
    }
}
