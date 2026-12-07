using PaymentTracker.App.ViewModels;

namespace PaymentTracker.App.Views;

public partial class HomePage : ContentPage
{
    private readonly HomeViewModel _vm;
    private IDispatcherTimer? _clockTimer;

    public HomePage(HomeViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _vm = viewModel;
        SizeChanged += OnPageSizeChanged;
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        _vm.FolderGridSpan = Width >= 1100 ? 3 : (Width >= 700 ? 2 : 1);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        StartClockTimer();
        try
        {
            await _vm.LoadAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"HomePage OnAppearing error: {ex}");
        }
    }

    protected override void OnDisappearing()
    {
        StopClockTimer();
        base.OnDisappearing();
    }

    private void StartClockTimer()
    {
        if (_clockTimer is null)
        {
            _clockTimer = Dispatcher.CreateTimer();
            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            _clockTimer.Tick += (_, _) => _vm.UpdateClockTick();
        }
        if (!_clockTimer.IsRunning)
        {
            _clockTimer.Start();
        }
    }

    private void StopClockTimer()
    {
        if (_clockTimer is not null && _clockTimer.IsRunning)
        {
            _clockTimer.Stop();
        }
    }
}
