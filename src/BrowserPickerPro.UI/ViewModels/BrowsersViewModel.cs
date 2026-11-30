// Browser Picker Pro — Created by Parlee Conseiller, Inc.
// File: BrowsersViewModel.cs
// Description: Settings → Browsers page: lists detected + user-added browsers, lets the user
//              enable/disable them, add any browser executable by hand and remove entries.
// Author: Jose-Jorge HERNANDEZ
// Company: Parlee Conseiller, Inc.
// Date: 2026-06-12
// Last edit date: 2026-11-30
// Version: 2.0.0
using BrowserPickerPro.BrowserDetection.Services;
using BrowserPickerPro.Core.Interfaces;
using BrowserPickerPro.Core.Models;
using BrowserPickerPro.UI.Helpers;
using BrowserPickerPro.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Media;

namespace BrowserPickerPro.UI.ViewModels;

public partial class BrowsersViewModel : ObservableObject
{
    private readonly IBrowserDetectionService _detectionService;
    private readonly ISettingsService _settingsService;
    private readonly DialogService _dialogService;
    private readonly ILogger<BrowsersViewModel> _logger;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<BrowserEntryViewModel> Browsers { get; } = new();

    public BrowsersViewModel(
        IBrowserDetectionService detectionService,
        ISettingsService settingsService,
        DialogService dialogService,
        ILogger<BrowsersViewModel> logger)
    {
        _detectionService = detectionService;
        _settingsService = settingsService;
        _dialogService = dialogService;
        _logger = logger;
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        StatusMessage = "Detecting browsers...";
        try
        {
            var saved = await _settingsService.LoadBrowsersAsync();
            var detected = await _detectionService.DetectInstalledBrowsersAsync();

            // Same merge as the picker: keeps the user's order, flags and profile ids, so the
            // list shown here is exactly the one the picker uses.
            var merged = BrowserListMerger.Merge(saved.ToList(), detected.ToList());
            ShowBrowsers(merged);
            await SaveListAsync();

            StatusMessage = CountMessage();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load browsers");
            StatusMessage = "Error loading browsers";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsLoading = true;
        StatusMessage = "Refreshing...";
        try
        {
            var detected = await _detectionService.DetectInstalledBrowsersAsync();
            var merged = BrowserListMerger.Merge(Browsers.Select(b => b.Browser).ToList(), detected.ToList());
            ShowBrowsers(merged);
            await SaveListAsync();
            StatusMessage = CountMessage();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to refresh browsers");
            StatusMessage = "Error refreshing browsers";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Lets the user pick any browser executable (portable builds, unusual install folders,
    /// browsers we don't know yet) and adds it to the picker.
    /// </summary>
    [RelayCommand]
    private async Task AddBrowserAsync()
    {
        var path = _dialogService.ShowOpenFileDialog("Add a browser", "Programs (*.exe)|*.exe");
        if (string.IsNullOrEmpty(path)) return;

        // The executable path is a browser's identity (see BrowserListMerger).
        var duplicate = Browsers.FirstOrDefault(b =>
            string.Equals(b.ExecutablePath, path, StringComparison.OrdinalIgnoreCase));
        if (duplicate != null)
        {
            StatusMessage = $"{duplicate.DisplayName} is already in the list";
            return;
        }

        try
        {
            var name = FriendlyName(path);
            var browser = new Browser
            {
                Name = name,
                DisplayName = name,
                ExecutablePath = path,
                Version = await _detectionService.GetBrowserVersionAsync(path) ?? string.Empty,
                BrowserType = BrowserTypeInference.Infer(name, path),
                IsEnabled = true,
                IsUserAdded = true,
                // Appended after everything else, like newly detected browsers.
                OrderIndex = Browsers.Count == 0 ? 0 : Browsers.Max(b => b.Browser.OrderIndex) + 1,
            };
            browser.Profiles = (await _detectionService.GetProfilesAsync(browser)).ToList();

            Browsers.Add(new BrowserEntryViewModel(browser));
            await SaveListAsync();
            StatusMessage = $"Added {name} · {CountMessage()}";
            _logger.LogInformation("User added browser {Name} at {Path}", name, path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add browser {Path}", path);
            StatusMessage = "Could not add that browser";
        }
    }

    /// <summary>
    /// Removes a hand-added or no-longer-installed browser. Installed, detected browsers are
    /// hidden with their toggle instead — removing them would just bring them back on Refresh.
    /// </summary>
    [RelayCommand]
    private async Task RemoveBrowserAsync(BrowserEntryViewModel? entry)
    {
        if (entry == null || !entry.CanRemove) return;
        Browsers.Remove(entry);
        await SaveListAsync();
        StatusMessage = $"Removed {entry.DisplayName} · {CountMessage()}";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        await SaveListAsync();
        StatusMessage = "Saved";
    }

    private Task SaveListAsync() => _settingsService.SaveBrowsersAsync(Browsers.Select(b => b.Browser));

    private void ShowBrowsers(IEnumerable<Browser> list)
    {
        Browsers.Clear();
        foreach (var b in list.OrderBy(x => x.OrderIndex))
            Browsers.Add(new BrowserEntryViewModel(b));
    }

    private string CountMessage()
        => $"{Browsers.Count} browser{(Browsers.Count == 1 ? "" : "s")} found";

    // "Vivaldi" from the exe's version info when it has one; otherwise the file name.
    private static string FriendlyName(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(info.ProductName)) return info.ProductName.Trim();
            if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
        }
        catch { /* unreadable version resource: fall back to the file name */ }
        return System.IO.Path.GetFileNameWithoutExtension(path);
    }
}

public partial class BrowserEntryViewModel : ObservableObject
{
    public Browser Browser { get; }

    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private string _displayName;

    public string Name => Browser.Name;
    public string Version => Browser.Version;
    public string ExecutablePath => Browser.ExecutablePath;
    public bool IsInstalled => Browser.IsInstalled;
    public bool IsUserAdded => Browser.IsUserAdded;
    /// <summary>Only hand-added or missing browsers can be removed (detected ones would come back).</summary>
    public bool CanRemove => Browser.IsUserAdded || !Browser.IsInstalled;
    public int ProfileCount => Browser.Profiles.Count;
    public ImageSource? Icon => IconHelper.GetBrowserIcon(Browser.ExecutablePath);

    public BrowserEntryViewModel(Browser browser)
    {
        Browser = browser;
        _isEnabled = browser.IsEnabled;
        _displayName = browser.DisplayName;
    }

    partial void OnIsEnabledChanged(bool value) => Browser.IsEnabled = value;
    partial void OnDisplayNameChanged(string value) => Browser.DisplayName = value;
}
