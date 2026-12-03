using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Daemonic.App.Services;
using Daemonic.Systemd;

namespace Daemonic.App.ViewModels;

public partial class MainViewModel : ViewModelBase, IAsyncDisposable
{
    private readonly FavoritesStore _favorites;
    private readonly SettingsStore _settings;
    private readonly Dictionary<SystemdBus, SystemdManager> _managers;
    private readonly Dictionary<string, ServiceItemViewModel> _items = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingRefresh = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _refreshTimer;
    private bool _reloadPending;
    private bool _isFiltering;
    private CancellationTokenSource? _loadCts;

    public MainViewModel(FavoritesStore favorites, SettingsStore settings)
    {
        _favorites = favorites;
        _settings = settings;
        _managers = new Dictionary<SystemdBus, SystemdManager>
        {
            [SystemdBus.System] = new SystemdManager(SystemdBus.System),
            [SystemdBus.User] = new SystemdManager(SystemdBus.User),
        };
        foreach (SystemdManager manager in _managers.Values)
        {
            manager.UnitChanged += OnUnitChanged;
            manager.UnitFilesChanged += OnUnitFilesChanged;
        }

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _refreshTimer.Tick += OnRefreshTick;
    }

    /// <summary>Services matching the current search and filter.</summary>
    public ObservableCollection<ServiceItemViewModel> Services { get; } = [];

    /// <summary>Favorite services of the current bus.</summary>
    public ObservableCollection<ServiceItemViewModel> Favorites { get; } = [];

    public SystemdBus CurrentBus => IsUserBus ? SystemdBus.User : SystemdBus.System;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemBus), nameof(IsUserBusChecked), nameof(CurrentBus))]
    public partial bool IsUserBus { get; set; }

    /// <summary>Bound to the "System" toggle; unchecking the active toggle is ignored.</summary>
    public bool IsSystemBus
    {
        get => !IsUserBus;
        set
        {
            if (value)
            {
                IsUserBus = false;
            }
            else
            {
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Bound to the "User" toggle; unchecking the active toggle is ignored.</summary>
    public bool IsUserBusChecked
    {
        get => IsUserBus;
        set
        {
            if (value)
            {
                IsUserBus = true;
            }
            else
            {
                OnPropertyChanged();
            }
        }
    }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>Index into <see cref="StateFilter"/>; bound to a ComboBox.</summary>
    [ObservableProperty]
    public partial int FilterIndex { get; set; }

    [ObservableProperty]
    public partial ServiceItemViewModel? SelectedService { get; set; }

    [ObservableProperty]
    public partial ServiceDetailViewModel? Detail { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasFavorites { get; set; }

    /// <summary>Raised when the UI should show a toast.</summary>
    public event EventHandler<NotificationRequest>? NotificationRequested;

    /// <summary>Set by the view: shows the dialog and returns true if a service was created.</summary>
    public Func<NewServiceViewModel, Task<bool>>? ShowNewServiceDialog { get; set; }

    /// <summary>Set by the view: shows the settings dialog.</summary>
    public Func<SettingsViewModel, Task>? ShowSettingsDialog { get; set; }

    public Task InitializeAsync() => LoadAsync();

    partial void OnIsUserBusChanged(bool value)
    {
        SelectedService = null;
        _ = LoadAsync();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnFilterIndexChanged(int value) => ApplyFilter();

    partial void OnSelectedServiceChanged(ServiceItemViewModel? value)
    {
        // The list drops its selection when the selected item is filtered out; keep the detail pane then.
        if (value is null && _isFiltering)
        {
            return;
        }
        if (value is not null && ReferenceEquals(Detail?.Item, value))
        {
            return;
        }

        Detail?.Dispose();
        Detail = value is null ? null : new ServiceDetailViewModel(value, _managers[value.Bus], ReportError);
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        if (ShowSettingsDialog is not null)
        {
            await ShowSettingsDialog(new SettingsViewModel(_settings, ReportError));
        }
    }

    [RelayCommand]
    private async Task NewServiceAsync()
    {
        if (ShowNewServiceDialog is null)
        {
            return;
        }

        NewServiceViewModel dialog = new(CurrentBus, bus => _managers[bus]);
        if (!await ShowNewServiceDialog(dialog) || dialog.CreatedName is null)
        {
            return;
        }

        IsUserBus = dialog.Scope == SystemdBus.User;
        await LoadAsync();
        if (_items.TryGetValue(dialog.CreatedName, out ServiceItemViewModel? created))
        {
            Select(created);
        }

        AppLog.Info($"Created service {dialog.CreatedName} at {dialog.CreatedPath}");
        if (dialog.Warning is { } warning)
        {
            AppLog.Warning($"Service {dialog.CreatedName} created, but setup failed: {warning}");
            NotificationRequested?.Invoke(this, new NotificationRequest($"{dialog.CreatedName} created with problems", warning, true));
        }
        else
        {
            NotificationRequested?.Invoke(this, new NotificationRequest("Service created", dialog.CreatedPath ?? dialog.CreatedName, false));
        }
    }

    public async ValueTask DisposeAsync()
    {
        _refreshTimer.Stop();
        Detail?.Dispose();
        foreach (SystemdManager manager in _managers.Values)
        {
            await manager.DisposeAsync();
        }
    }

    // ----------------------------------------------------------------- loading

    private async Task LoadAsync()
    {
        _loadCts?.Cancel();
        CancellationTokenSource cts = new();
        _loadCts = cts;
        SystemdBus bus = CurrentBus;
        IsLoading = true;
        try
        {
            IReadOnlyList<ServiceInfo> services = await _managers[bus].ListServicesAsync(cts.Token);
            if (cts.IsCancellationRequested || bus != CurrentBus)
            {
                return;
            }

            Dictionary<string, ServiceItemViewModel> previous = new(_items, StringComparer.Ordinal);
            _items.Clear();
            foreach (ServiceInfo info in services)
            {
                if (previous.TryGetValue(info.Name, out ServiceItemViewModel? item) && item.Bus == bus)
                {
                    item.Update(info);
                }
                else
                {
                    item = new ServiceItemViewModel(info, _favorites.IsFavorite(bus, info.Name), ToggleFavorite, Select);
                }
                _items[info.Name] = item;
            }

            ApplyFilter();
            RebuildFavorites();
            AppLog.Debug($"Loaded {_items.Count} {bus.ToString().ToLowerInvariant()} services");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ReportError("Could not load services", ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                IsLoading = false;
            }
        }
    }

    private void ApplyFilter()
    {
        StateFilter filter = (StateFilter)Math.Clamp(FilterIndex, 0, (int)StateFilter.Favorites);
        string search = SearchText.Trim();
        List<ServiceItemViewModel> matches = _items.Values
            .Where(i => i.Matches(search, filter))
            .OrderByDescending(i => i.IsFavorite)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _isFiltering = true;
        try
        {
            CollectionSync.Sync(Services, matches);
        }
        finally
        {
            _isFiltering = false;
        }

        int running = _items.Values.Count(i => i.IsActive);
        int failed = _items.Values.Count(i => i.IsFailed);
        StatusText = $"{_items.Count} services · {running} running · {failed} failed";
    }

    private void RebuildFavorites()
    {
        List<ServiceItemViewModel> favorites = _items.Values
            .Where(i => i.IsFavorite)
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        CollectionSync.Sync(Favorites, favorites);
        HasFavorites = Favorites.Count > 0;
    }

    private void ToggleFavorite(ServiceItemViewModel item)
    {
        item.IsFavorite = !item.IsFavorite;
        AppLog.Info($"{(item.IsFavorite ? "Added" : "Removed")} favorite {item.Name} ({item.Bus})");
        try
        {
            _favorites.Set(item.Bus, item.Name, item.IsFavorite);
        }
        catch (Exception ex)
        {
            ReportError("Could not save favorites", ex);
        }
        RebuildFavorites();
        ApplyFilter();
    }

    private void Select(ServiceItemViewModel item)
    {
        if (!Services.Contains(item))
        {
            SearchText = string.Empty;
            FilterIndex = (int)StateFilter.All;
        }
        SelectedService = item;
    }

    // ----------------------------------------------------------------- live updates

    private void OnUnitChanged(object? sender, UnitChangedEventArgs e)
    {
        SystemdBus bus = ((SystemdManager)sender!).Bus;
        Dispatcher.UIThread.Post(() =>
        {
            if (bus == CurrentBus && _items.ContainsKey(e.UnitName))
            {
                _pendingRefresh.Add(e.UnitName);
                _refreshTimer.Start();
            }
        });
    }

    private void OnUnitFilesChanged(object? sender, EventArgs e)
    {
        SystemdBus bus = ((SystemdManager)sender!).Bus;
        Dispatcher.UIThread.Post(() =>
        {
            if (bus == CurrentBus)
            {
                _reloadPending = true;
                _refreshTimer.Start();
            }
        });
    }

    private async void OnRefreshTick(object? sender, EventArgs e)
    {
        _refreshTimer.Stop();
        string[] names = _pendingRefresh.ToArray();
        _pendingRefresh.Clear();

        if (_reloadPending)
        {
            _reloadPending = false;
            await LoadAsync();
        }
        else
        {
            SystemdManager manager = _managers[CurrentBus];
            foreach (string name in names)
            {
                if (!_items.TryGetValue(name, out ServiceItemViewModel? item))
                {
                    continue;
                }
                try
                {
                    item.Update(await manager.GetServiceAsync(name));
                }
                catch (SystemdException)
                {
                    // Unit vanished in the meantime; the next full reload will drop it.
                }
            }
            ApplyFilter();
        }

        if (Detail is { } detail && names.Contains(detail.Item.Name))
        {
            await detail.RefreshAsync();
        }
    }

    private void ReportError(string title, Exception ex)
    {
        AppLog.Error(title, ex);
        NotificationRequested?.Invoke(this, new NotificationRequest(title, ex.Message, true));
    }
}
