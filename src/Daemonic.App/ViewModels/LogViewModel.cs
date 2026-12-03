using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Daemonic.Systemd;

namespace Daemonic.App.ViewModels;

/// <summary>One journal line.</summary>
public sealed class LogLineViewModel(LogEntry entry)
{
    public string Time { get; } = entry.Timestamp == DateTimeOffset.MinValue ? string.Empty : entry.Timestamp.ToString("MMM dd HH:mm:ss");

    public string Source { get; } = entry.Pid is { } pid ? $"{entry.Identifier}[{pid}]" : entry.Identifier ?? string.Empty;

    public string Message { get; } = entry.Message;

    public bool IsError { get; } = entry.Priority <= 3;

    public bool IsWarning { get; } = entry.Priority == 4;

    public bool IsDebug { get; } = entry.Priority >= 7;

    public override string ToString() => $"{Time} {Source}: {Message}";
}

/// <summary>Journal view for one unit, optionally following new entries.</summary>
public partial class LogViewModel : ViewModelBase, IDisposable
{
    private const int InitialLines = 500;
    private const int MaxLines = 5000;

    private readonly string _unit;
    private readonly SystemdBus _bus;
    private readonly Action<string, Exception> _reportError;
    private LogRun? _run;

    public LogViewModel(string unit, SystemdBus bus, Action<string, Exception> reportError)
    {
        _unit = unit;
        _bus = bus;
        _reportError = reportError;
    }

    public ObservableCollection<LogLineViewModel> Lines { get; } = [];

    [ObservableProperty]
    public partial bool Follow { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>Raised on the UI thread after new lines were appended.</summary>
    public event EventHandler? LinesAppended;

    partial void OnFollowChanged(bool value) => Start();

    [RelayCommand]
    public void Start()
    {
        _run?.Cts.Cancel();
        LogRun run = new();
        _run = run;
        Lines.Clear();
        IsLoading = true;
        bool follow = Follow;
        _ = Task.Run(() => ReadLoopAsync(run, follow));
    }

    [RelayCommand]
    private void Clear() => Lines.Clear();

    public string GetText() => string.Join(Environment.NewLine, Lines.Select(l => l.ToString()));

    public void Dispose()
    {
        _run?.Cts.Cancel();
        _run = null;
    }

    private async Task ReadLoopAsync(LogRun run, bool follow)
    {
        CancellationToken ct = run.Cts.Token;
        try
        {
            await foreach (LogEntry entry in JournalReader.ReadAsync(_unit, _bus, InitialLines, follow, ct).ConfigureAwait(false))
            {
                run.Queue.Enqueue(new LogLineViewModel(entry));
                ScheduleFlush(run);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                Dispatcher.UIThread.Post(() => _reportError("Could not read logs", ex));
            }
        }
        finally
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_run, run))
                {
                    Flush(run);
                    IsLoading = false;
                }
            });
        }
    }

    private void ScheduleFlush(LogRun run)
    {
        if (Interlocked.Exchange(ref run.FlushScheduled, 1) == 1)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref run.FlushScheduled, 0);
            if (ReferenceEquals(_run, run))
            {
                Flush(run);
            }
        }, DispatcherPriority.Background);
    }

    private void Flush(LogRun run)
    {
        List<LogLineViewModel> batch = [];
        while (run.Queue.TryDequeue(out LogLineViewModel? line))
        {
            batch.Add(line);
        }
        if (batch.Count == 0)
        {
            return;
        }

        foreach (LogLineViewModel line in batch)
        {
            Lines.Add(line);
        }
        while (Lines.Count > MaxLines)
        {
            Lines.RemoveAt(0);
        }

        IsLoading = false;
        LinesAppended?.Invoke(this, EventArgs.Empty);
    }

    private sealed class LogRun
    {
        public readonly CancellationTokenSource Cts = new();
        public readonly ConcurrentQueue<LogLineViewModel> Queue = new();
        public int FlushScheduled;
    }
}
