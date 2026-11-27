using PaymentTracker.App.ViewModels;
using ZXing.Net.Maui;

namespace PaymentTracker.App.Views;

public partial class ScanPage : ContentPage
{
    private readonly ScanViewModel _vm;

    public ScanPage(ScanViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _vm = viewModel;
        BarcodeScanner.Options = new BarcodeReaderOptions
        {
            Formats = BarcodeFormat.QrCode,
            AutoRotate = true,
            Multiple = false
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await Permissions.RequestAsync<Permissions.Camera>();
        }
        catch
        {
            // Ignore on platforms without runtime permission prompt
        }
        _vm.IsScanning = !_vm.HasResult;
    }

    protected override void OnDisappearing()
    {
        _vm.IsScanning = false;
        base.OnDisappearing();
    }

    private void OnBarcodesDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        var first = e.Results?.FirstOrDefault()?.Value;
        if (string.IsNullOrWhiteSpace(first)) return;

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await _vm.ProcessPayloadAsync(first);
        });
    }
}
