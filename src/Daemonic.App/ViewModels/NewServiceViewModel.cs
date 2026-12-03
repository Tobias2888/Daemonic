using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Daemonic.Systemd;

namespace Daemonic.App.ViewModels;

/// <summary>Form for creating a new service unit.</summary>
public partial class NewServiceViewModel : ViewModelBase
{
    private static readonly HashSet<string> DerivedProperties =
    [
        nameof(Preview), nameof(ErrorText), nameof(IsBusy), nameof(TargetPath), nameof(IsSystemScope), nameof(IsUserScopeChecked), nameof(Scope),
    ];

    private readonly Func<SystemdBus, SystemdManager> _managers;

    public NewServiceViewModel(SystemdBus bus, Func<SystemdBus, SystemdManager> managers)
    {
        _managers = managers;
        IsUserScope = bus == SystemdBus.User;
        UpdatePreview();
    }

    public IReadOnlyList<string> ServiceTypes { get; } = ["simple", "exec", "forking", "oneshot", "notify", "idle"];

    public IReadOnlyList<string> RestartPolicies { get; } = ["no", "on-failure", "on-abnormal", "on-abort", "always"];

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExecStart { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WorkingDirectory { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string User { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ServiceType { get; set; } = "simple";

    [ObservableProperty]
    public partial string Restart { get; set; } = "on-failure";

    /// <summary>One <c>KEY=VALUE</c> per line.</summary>
    [ObservableProperty]
    public partial string EnvironmentText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WantedBy { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemScope), nameof(IsUserScopeChecked), nameof(Scope), nameof(TargetPath))]
    public partial bool IsUserScope { get; set; }

    /// <summary>Bound to the "System service" toggle; unchecking the active toggle is ignored.</summary>
    public bool IsSystemScope
    {
        get => !IsUserScope;
        set
        {
            if (value)
            {
                IsUserScope = false;
            }
            else
            {
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Bound to the "User service" toggle; unchecking the active toggle is ignored.</summary>
    public bool IsUserScopeChecked
    {
        get => IsUserScope;
        set
        {
            if (value)
            {
                IsUserScope = true;
            }
            else
            {
                OnPropertyChanged();
            }
        }
    }

    public SystemdBus Scope => IsUserScope ? SystemdBus.User : SystemdBus.System;

    public string TargetPath => Path.Combine(UnitFileWriter.GetUnitDirectory(Scope),
        string.IsNullOrWhiteSpace(Name) ? "<name>.service" : UnitFileWriter.NormalizeName(Name));

    [ObservableProperty]
    public partial bool EnableAfterCreate { get; set; } = true;

    [ObservableProperty]
    public partial bool StartAfterCreate { get; set; } = true;

    [ObservableProperty]
    public partial string Preview { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ErrorText { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Set after the unit file was written.</summary>
    public string? CreatedName { get; private set; }

    public string? CreatedPath { get; private set; }

    /// <summary>Set when the file was written but a later step (reload, enable, start) failed.</summary>
    public string? Warning { get; private set; }

    /// <summary>Raised to close the dialog; the argument says whether a service was created.</summary>
    public event EventHandler<bool>? CloseRequested;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not null && !DerivedProperties.Contains(e.PropertyName))
        {
            if (e.PropertyName == nameof(Name))
            {
                OnPropertyChanged(nameof(TargetPath));
            }
            UpdatePreview();
        }
    }

    private bool CanCreate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateAsync()
    {
        (NewServiceSpec spec, List<string> errors) = BuildSpec();
        errors.AddRange(UnitFileWriter.Validate(spec));
        if (errors.Count > 0)
        {
            ErrorText = string.Join(Environment.NewLine, errors);
            return;
        }

        IsBusy = true;
        ErrorText = null;
        SystemdBus scope = Scope;
        string name = UnitFileWriter.NormalizeName(spec.Name);
        try
        {
            CreatedPath = await UnitFileWriter.InstallAsync(spec, scope);
            CreatedName = name;
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
            IsBusy = false;
            return;
        }

        // The file exists now; failures from here on are reported but the dialog closes.
        try
        {
            SystemdManager manager = _managers(scope);
            await manager.ReloadAsync();
            if (EnableAfterCreate)
            {
                await manager.EnableAsync(name);
            }
            if (StartAfterCreate)
            {
                await manager.StartAsync(name);
            }
        }
        catch (Exception ex)
        {
            Warning = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }

        CloseRequested?.Invoke(this, true);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, false);

    private void UpdatePreview()
    {
        (NewServiceSpec spec, _) = BuildSpec();
        Preview = UnitFileWriter.Build(spec, Scope);
    }

    private (NewServiceSpec Spec, List<string> Errors) BuildSpec()
    {
        List<string> errors = [];
        List<KeyValuePair<string, string>> environment = [];
        string[] lines = EnvironmentText.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0)
            {
                errors.Add($"Environment line '{line}' must have the form KEY=VALUE.");
                continue;
            }
            environment.Add(new KeyValuePair<string, string>(line[..eq].Trim(), line[(eq + 1)..]));
        }

        NewServiceSpec spec = new()
        {
            Name = Name,
            Description = Description,
            ExecStart = ExecStart,
            WorkingDirectory = NullIfBlank(WorkingDirectory),
            User = IsUserScope ? null : NullIfBlank(User),
            Type = ServiceType,
            Restart = Restart,
            Environment = environment,
            WantedBy = NullIfBlank(WantedBy),
        };
        return (spec, errors);
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
