using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Daemonic.App.Services;
using Daemonic.Systemd;

namespace Daemonic.App.ViewModels;

public sealed record PropertyRow(string Label, string Value);

/// <summary>Right-hand pane: actions, properties and logs of the selected service.</summary>
public partial class ServiceDetailViewModel : ViewModelBase, IDisposable
{
    private readonly SystemdManager _manager;
    private readonly Action<string, Exception> _reportError;
    private readonly CancellationTokenSource _cts = new();

    public ServiceDetailViewModel(ServiceItemViewModel item, SystemdManager manager, Action<string, Exception> reportError)
    {
        Item = item;
        _manager = manager;
        _reportError = reportError;
        Log = new LogViewModel(item.Name, item.Bus, reportError);
        Item.PropertyChanged += OnItemPropertyChanged;

        _ = RefreshAsync();
        Log.Start();
    }

    public ServiceItemViewModel Item { get; }

    public LogViewModel Log { get; }

    public ObservableCollection<PropertyRow> Properties { get; } = [];

    public string ScopeText => Item.Bus == SystemdBus.System ? "system" : "user";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(RestartCommand),
        nameof(EnableCommand), nameof(DisableCommand))]
    public partial bool IsBusy { get; set; }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync() => RunAsync("Start", () => _manager.StartAsync(Item.Name));

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopAsync() => RunAsync("Stop", () => _manager.StopAsync(Item.Name));

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private Task RestartAsync() => RunAsync("Restart", () => _manager.RestartAsync(Item.Name));

    [RelayCommand(CanExecute = nameof(CanEnable))]
    private Task EnableAsync() => RunAsync("Enable", () => _manager.EnableAsync(Item.Name));

    [RelayCommand(CanExecute = nameof(CanDisable))]
    private Task DisableAsync() => RunAsync("Disable", () => _manager.DisableAsync(Item.Name));

    private bool CanStart() => !IsBusy && !Item.IsActive && !Item.IsTransitioning;

    private bool CanStop() => !IsBusy && (Item.IsActive || Item.IsTransitioning);

    private bool CanRestart() => !IsBusy;

    private bool CanEnable() => !IsBusy && Item.CanEnable;

    private bool CanDisable() => !IsBusy && Item.CanDisable;

    /// <summary>Reloads runtime properties (PID, memory, ...).</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            ServiceDetails details = await _manager.GetDetailsAsync(Item.Name, _cts.Token);
            if (_cts.IsCancellationRequested)
            {
                return;
            }
            Item.Update(details.Info);
            FillProperties(details);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!_cts.IsCancellationRequested)
            {
                _reportError($"Could not read {Item.Name}", ex);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        Item.PropertyChanged -= OnItemPropertyChanged;
        Log.Dispose();
    }

    private async Task RunAsync(string action, Func<Task> operation)
    {
        IsBusy = true;
        AppLog.Info($"{action} {Item.Name} ({Item.Bus})");
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            _reportError($"{action} {Item.Name} failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        EnableCommand.NotifyCanExecuteChanged();
        DisableCommand.NotifyCanExecuteChanged();
    }

    private void FillProperties(ServiceDetails d)
    {
        Properties.Clear();
        Add("State", string.IsNullOrEmpty(d.Info.SubState) ? d.Info.ActiveState : $"{d.Info.ActiveState} ({d.Info.SubState})");
        Add("Unit file", d.Info.UnitFileState);
        Add("Loaded", d.Info.LoadState);
        if (d.MainPid > 0)
        {
            Add("Main PID", d.MainPid.ToString());
        }
        if (d.MemoryBytes is { } memory)
        {
            Add("Memory", FormatBytes(memory));
        }
        if (d.TasksCurrent is { } tasks)
        {
            Add("Tasks", tasks.ToString());
        }
        if (Item.IsActive && d.ActiveEnterTimestamp is { } since)
        {
            Add("Active since", FormatTime(since));
        }
        else if (!Item.IsActive && d.InactiveEnterTimestamp is { } inactiveSince)
        {
            Add("Inactive since", FormatTime(inactiveSince));
        }
        Add("Result", d.Result);
        Add("Path", d.FragmentPath);
        Add("ExecStart", d.ExecStart);
    }

    private void Add(string label, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            Properties.Add(new PropertyRow(label, value));
        }
    }

    private static string FormatBytes(ulong bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.0} {units[unit]}";
    }

    private static string FormatTime(DateTimeOffset time)
    {
        TimeSpan ago = DateTimeOffset.Now - time;
        string relative = ago.TotalMinutes < 1 ? "just now"
            : ago.TotalHours < 1 ? $"{(int)ago.TotalMinutes} min ago"
            : ago.TotalDays < 1 ? $"{(int)ago.TotalHours} h {ago.Minutes} min ago"
            : $"{(int)ago.TotalDays} days ago";
        return $"{time:yyyy-MM-dd HH:mm:ss} ({relative})";
    }
}
