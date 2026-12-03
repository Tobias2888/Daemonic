using System;
using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Daemonic.App.Services;

namespace Daemonic.App.ViewModels;

/// <summary>One selectable accent swatch.</summary>
public partial class AccentOptionViewModel : ViewModelBase
{
    public AccentOptionViewModel(string id, string name, Color color)
    {
        Id = id;
        Name = name;
        Brush = new ImmutableSolidColorBrush(color);
    }

    public string Id { get; }

    public string Name { get; }

    [ObservableProperty]
    public partial IBrush Brush { get; set; }
}

/// <summary>Settings dialog. Changes are applied and saved immediately.</summary>
public partial class SettingsViewModel : ViewModelBase
{
    private readonly SettingsStore _store;
    private readonly Action<string, Exception> _reportError;
    private readonly AccentOptionViewModel _customOption;
    private bool _loading;

    public SettingsViewModel(SettingsStore store, Action<string, Exception> reportError)
    {
        _store = store;
        _reportError = reportError;

        List<AccentOptionViewModel> options = [new AccentOptionViewModel(AccentPresets.SystemId, "System", AccentPresets.SystemColor)];
        foreach (AccentPreset preset in AccentPresets.All)
        {
            options.Add(new AccentOptionViewModel(preset.Id, preset.Name, preset.Color));
        }
        _customOption = new AccentOptionViewModel(AccentPresets.CustomId, "Custom", ParseOr(store.Settings.CustomAccent, Colors.Gray));
        options.Add(_customOption);
        AccentOptions = options;

        _loading = true;
        CustomHex = store.Settings.CustomAccent;
        SelectedAccent = options.Find(o => o.Id == store.Settings.Accent) ?? options[0];
        _loading = false;
    }

    public IReadOnlyList<AccentOptionViewModel> AccentOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomSelected))]
    public partial AccentOptionViewModel? SelectedAccent { get; set; }

    [ObservableProperty]
    public partial string CustomHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCustomHexInvalid { get; set; }

    public bool IsCustomSelected => SelectedAccent?.Id == AccentPresets.CustomId;

    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? CloseRequested;

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    partial void OnSelectedAccentChanged(AccentOptionViewModel? value)
    {
        if (value is not null && !_loading)
        {
            _store.Settings.Accent = value.Id;
            ApplyAndSave();
        }
    }

    partial void OnCustomHexChanged(string value)
    {
        string hex = value.Trim();
        if (hex.Length > 0 && hex[0] != '#')
        {
            hex = "#" + hex;
        }

        bool valid = hex.Length == 7 && Color.TryParse(hex, out Color color);
        IsCustomHexInvalid = !valid;
        if (!valid || _loading)
        {
            return;
        }

        _customOption.Brush = new ImmutableSolidColorBrush(Color.Parse(hex));
        _store.Settings.CustomAccent = hex.ToUpperInvariant();
        if (IsCustomSelected)
        {
            ApplyAndSave();
        }
        else
        {
            SelectedAccent = _customOption; // typing a colour selects "Custom"
        }
    }

    private void ApplyAndSave()
    {
        AppLog.Info($"Accent colour set to {_store.Settings.Accent}"
            + (_store.Settings.Accent == AccentPresets.CustomId ? $" ({_store.Settings.CustomAccent})" : string.Empty));
        AccentPresets.Apply(_store.Settings);
        try
        {
            _store.Save();
        }
        catch (Exception ex)
        {
            _reportError("Could not save settings", ex);
        }
    }

    private static Color ParseOr(string hex, Color fallback) => Color.TryParse(hex, out Color color) ? color : fallback;
}
