// Browser Picker Pro — Created by Parlee Conseiller, Inc.
// File: SettingsServiceTests.cs
// Description: Settings / browser-list persistence. Every test runs in its own temp folder —
//              never the real %APPDATA%\BrowserPickerPro (earlier versions overwrote the
//              user's real browsers.json with two fake browsers on every test run).
// Author: Jose-Jorge HERNANDEZ
// Company: Parlee Conseiller, Inc.
// Date: 2026-06-12
// Last edit date: 2026-11-30
// Version: 2.0.0
using BrowserPickerPro.Core.Enums;
using BrowserPickerPro.Core.Models;
using BrowserPickerPro.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using System.IO;
using Xunit;

namespace BrowserPickerPro.UnitTests.Infrastructure;

public class SettingsServiceTests : IDisposable
{
    private readonly SettingsService _service;
    private readonly string _dataDir;

    public SettingsServiceTests()
    {
        // xUnit creates a new instance per test, so each test gets a fresh, empty folder.
        _dataDir = Path.Combine(Path.GetTempPath(), "BrowserPickerPro.Tests", Guid.NewGuid().ToString("N"));
        _service = new SettingsService(NullLogger<SettingsService>.Instance, _dataDir);
    }

    [Fact]
    public async Task LoadAsync_without_a_file_returns_defaults()
    {
        var settings = await _service.LoadAsync();
        settings.Should().NotBeNull();
        settings.EnableSecurityCheck.Should().BeFalse();
        Enum.IsDefined(settings.Theme).Should().BeTrue();
    }

    [Fact]
    public async Task SaveAndLoad_RoundTrip()
    {
        var original = await _service.LoadAsync();
        original.Theme = AppTheme.Dark;
        original.EnableAnimations = false;

        await _service.SaveAsync(original);
        var loaded = await _service.LoadAsync();

        loaded.Theme.Should().Be(AppTheme.Dark);
        loaded.EnableAnimations.Should().BeFalse();
    }

    [Fact]
    public async Task SaveBrowsersAsync_PersistsBrowserList()
    {
        var browsers = new List<Browser>
        {
            new() { Name = "TestChrome", ExecutablePath = "C:\\chrome.exe", Version = "124.0" },
            new() { Name = "TestFirefox", ExecutablePath = "C:\\firefox.exe", Version = "126.0", IsUserAdded = true }
        };

        await _service.SaveBrowsersAsync(browsers);
        var loaded = await _service.LoadBrowsersAsync();

        loaded.Should().HaveCount(2);
        loaded.Any(b => b.Name == "TestChrome").Should().BeTrue();
        // The hand-added flag must survive the JSON round trip (it decides who can be removed).
        loaded.Single(b => b.Name == "TestFirefox").IsUserAdded.Should().BeTrue();
    }

    [Fact]
    public void Uses_the_folder_it_was_given()
    {
        _service.AppDataPath.Should().Be(_dataDir);
        Directory.Exists(_dataDir).Should().BeTrue();
    }

    [Fact]
    public void Default_constructor_points_at_the_real_data_folder()
    {
        // Only inspects the path — never saves through this instance.
        var real = new SettingsService(NullLogger<SettingsService>.Instance);
        real.AppDataPath.Should().EndWith("BrowserPickerPro");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataDir, recursive: true); } catch { /* best effort temp cleanup */ }
    }
}
