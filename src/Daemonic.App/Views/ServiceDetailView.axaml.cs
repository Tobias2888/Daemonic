using System;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Daemonic.App.ViewModels;

namespace Daemonic.App.Views;

public partial class ServiceDetailView : UserControl
{
    private ServiceDetailViewModel? _viewModel;

    public ServiceDetailView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.Log.LinesAppended -= OnLinesAppended;
        }

        _viewModel = DataContext as ServiceDetailViewModel;
        if (_viewModel is not null)
        {
            _viewModel.Log.LinesAppended += OnLinesAppended;
        }
    }

    private void OnLinesAppended(object? sender, EventArgs e)
    {
        if (_viewModel is not { Log.Follow: true } || _viewModel.Log.Lines.Count == 0)
        {
            return;
        }

        // Scroll after layout so the new items exist.
        Dispatcher.UIThread.Post(() =>
        {
            int last = LogList.ItemCount - 1;
            if (last >= 0)
            {
                LogList.ScrollIntoView(last);
            }
        }, DispatcherPriority.Background);
    }

    private async void OnCopyLogClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }
        await clipboard.SetTextAsync(_viewModel.Log.GetText());
    }
}
