using System;
using Avalonia.Controls;
using Daemonic.App.ViewModels;

namespace Daemonic.App.Views;

public partial class NewServiceWindow : Window
{
    private NewServiceViewModel? _viewModel;

    public NewServiceWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
        }

        _viewModel = DataContext as NewServiceViewModel;
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested += OnCloseRequested;
        }
    }

    private void OnCloseRequested(object? sender, bool created) => Close(created);
}
