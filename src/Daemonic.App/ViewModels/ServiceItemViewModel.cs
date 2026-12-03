using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Daemonic.Systemd;

namespace Daemonic.App.ViewModels;

public enum StateFilter
{
    All,
    Running,
    Failed,
    Inactive,
    Favorites,
}

/// <summary>One service in the list.</summary>
public partial class ServiceItemViewModel : ViewModelBase
{
    private readonly Action<ServiceItemViewModel> _toggleFavorite;
    private readonly Action<ServiceItemViewModel> _select;

    public ServiceItemViewModel(ServiceInfo info, bool isFavorite,
        Action<ServiceItemViewModel> toggleFavorite, Action<ServiceItemViewModel> select)
    {
        Name = info.Name;
        Bus = info.Bus;
        IsFavorite = isFavorite;
        _toggleFavorite = toggleFavorite;
        _select = select;
        Update(info);
    }

    public string Name { get; }

    public SystemdBus Bus { get; }

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsFailed), nameof(IsTransitioning), nameof(StateText))]
    public partial string ActiveState { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial string SubState { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LoadState { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEnable), nameof(CanDisable))]
    public partial string UnitFileState { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteGlyph))]
    public partial bool IsFavorite { get; set; }

    public bool IsActive => ActiveState is "active" or "reloading" or "refreshing";

    public bool IsFailed => ActiveState == "failed";

    public bool IsTransitioning => ActiveState is "activating" or "deactivating" or "reloading" or "refreshing";

    public bool CanEnable => UnitFileState == "disabled";

    public bool CanDisable => UnitFileState is "enabled" or "enabled-runtime";

    public string StateText => string.IsNullOrEmpty(SubState) ? ActiveState : $"{ActiveState} ({SubState})";

    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    [RelayCommand]
    private void ToggleFavorite() => _toggleFavorite(this);

    [RelayCommand]
    private void Select() => _select(this);

    public void Update(ServiceInfo info)
    {
        if (!string.IsNullOrEmpty(info.Description))
        {
            Description = info.Description;
        }
        ActiveState = info.ActiveState;
        SubState = info.SubState;
        LoadState = info.LoadState;
        if (!string.IsNullOrEmpty(info.UnitFileState))
        {
            UnitFileState = info.UnitFileState;
        }
    }

    public bool Matches(string search, StateFilter filter)
    {
        bool stateMatches = filter switch
        {
            StateFilter.Running => IsActive || IsTransitioning,
            StateFilter.Failed => IsFailed,
            StateFilter.Inactive => !IsActive && !IsFailed && !IsTransitioning,
            StateFilter.Favorites => IsFavorite,
            _ => true,
        };
        if (!stateMatches)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(search)
            || Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            || Description.Contains(search, StringComparison.OrdinalIgnoreCase);
    }
}
