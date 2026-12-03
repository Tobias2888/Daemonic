using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Daemonic.App.Services;
using Daemonic.App.ViewModels;

namespace Daemonic.App.Views;

public partial class MainWindow : Window
{
    private WindowNotificationManager? _notifications;
    private MainViewModel? _viewModel;
    private bool _disposed;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"Daemonic - {AppInfo.Version}";
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _notifications = new WindowNotificationManager(this)
        {
            Position = NotificationPosition.BottomRight,
            MaxItems = 4,
        };

        if (DataContext is MainViewModel viewModel)
        {
            _viewModel = viewModel;
            viewModel.NotificationRequested += OnNotificationRequested;
            viewModel.ShowNewServiceDialog = ShowNewServiceDialogAsync;
            viewModel.ShowSettingsDialog = ShowSettingsDialogAsync;
            await viewModel.InitializeAsync();
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_viewModel is not null && !_disposed)
        {
            _disposed = true;
            _viewModel.NotificationRequested -= OnNotificationRequested;
            await _viewModel.DisposeAsync();
        }
    }

    private void OnNotificationRequested(object? sender, NotificationRequest request)
    {
        _notifications?.Show(new Notification(
            request.Title,
            request.Message,
            request.IsError ? NotificationType.Error : NotificationType.Success,
            request.IsError ? TimeSpan.FromSeconds(8) : TimeSpan.FromSeconds(4)));
    }

    private async Task ShowSettingsDialogAsync(SettingsViewModel viewModel)
    {
        SettingsWindow dialog = new() { DataContext = viewModel };
        await dialog.ShowDialog(this);
    }

    private async Task<bool> ShowNewServiceDialogAsync(NewServiceViewModel viewModel)
    {
        NewServiceWindow dialog = new() { DataContext = viewModel };
        return await dialog.ShowDialog<bool>(this);
    }
}
