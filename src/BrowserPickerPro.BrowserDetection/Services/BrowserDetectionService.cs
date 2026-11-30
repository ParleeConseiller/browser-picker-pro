// Browser Picker Pro — Created by Parlee Conseiller, Inc.
// File: BrowserDetectionService.cs
// Description: Finds installed browsers: known install folders first, then the browsers
//              registered with Windows under StartMenuInternet in BOTH HKCU (per-user
//              installs, e.g. Vivaldi / Opera GX installed to a custom folder) and HKLM.
// Author: Jose-Jorge HERNANDEZ
// Company: Parlee Conseiller, Inc.
// Date: 2026-06-12
// Last edit date: 2026-11-30
// Version: 2.0.0
using BrowserPickerPro.Core.Enums;
using BrowserPickerPro.Core.Interfaces;
using BrowserPickerPro.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BrowserPickerPro.BrowserDetection.Services;

public class BrowserDetectionService : IBrowserDetectionService
{
    private readonly ILogger<BrowserDetectionService> _logger;

    // Default install locations, relative to Program Files / LocalAppData. Browsers installed
    // anywhere else are still found through their Windows registration (ReadRegisteredClients).
    private static readonly IReadOnlyList<BrowserDefinition> KnownBrowsers = new List<BrowserDefinition>
    {
        new("Google Chrome",   BrowserType.Chrome,   @"Google\Chrome\Application\chrome.exe",    @"SOFTWARE\Google\Chrome\BLBeacon"),
        new("Microsoft Edge",  BrowserType.Edge,     @"Microsoft\Edge\Application\msedge.exe",   @"SOFTWARE\Microsoft\Edge\BLBeacon"),
        new("Mozilla Firefox", BrowserType.Firefox,  @"Mozilla Firefox\firefox.exe",             @"SOFTWARE\Mozilla\Mozilla Firefox"),
        new("Brave",           BrowserType.Brave,    @"BraveSoftware\Brave-Browser\Application\brave.exe",  @"SOFTWARE\BraveSoftware\Brave-Browser\BLBeacon"),
        new("Vivaldi",         BrowserType.Vivaldi,  @"Vivaldi\Application\vivaldi.exe",         @"SOFTWARE\Vivaldi"),
        new("Opera",           BrowserType.Opera,    @"Opera Software\Opera Stable\opera.exe",   @"SOFTWARE\Opera Software"),
        new("Opera GX",        BrowserType.OperaGX,  @"Opera Software\Opera GX Stable\opera.exe", null),
        new("Waterfox",        BrowserType.Waterfox, @"Waterfox\waterfox.exe",                   null),
        new("LibreWolf",       BrowserType.LibreWolf,@"LibreWolf\librewolf.exe",                 null),
        new("Zen Browser",     BrowserType.Zen,      @"Zen Browser\zen.exe",                     null),
        new("Floorp",          BrowserType.Floorp,   @"Floorp\floorp.exe",                       null),
        new("Arc",             BrowserType.Arc,      @"Arc\app\Arc.exe",                         null),
        new("Chromium",        BrowserType.Chromium, @"Chromium\Application\chrome.exe",         null),
    };

    // Where Windows keeps the "browsers you can pick as default" list, in both registry views.
    private static readonly string[] StartMenuInternetPaths =
    {
        @"SOFTWARE\Clients\StartMenuInternet",
        @"SOFTWARE\WOW6432Node\Clients\StartMenuInternet",
    };

    public BrowserDetectionService(ILogger<BrowserDetectionService> logger)
    {
        _logger = logger;
    }

    public async Task<IReadOnlyList<Browser>> DetectInstalledBrowsersAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() => DetectBrowsersSync(), cancellationToken);
    }

    private List<Browser> DetectBrowsersSync()
    {
        var browsers = new List<Browser>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Read the Windows browser registrations once per detection (HKCU + HKLM).
        var clients = ReadRegisteredClients();

        foreach (var definition in KnownBrowsers)
        {
            var exePath = FindExecutable(definition, clients);
            if (exePath == null || seen.Contains(exePath)) continue;

            seen.Add(exePath);
            var version = GetFileVersion(exePath);
            var browser = new Browser
            {
                Name = definition.Name,
                DisplayName = definition.Name,
                ExecutablePath = exePath,
                Version = version ?? string.Empty,
                BrowserType = definition.Type,
                IsEnabled = true,
                OrderIndex = browsers.Count,
            };
            browser.Profiles = DetectProfilesSync(browser);
            browsers.Add(browser);
            _logger.LogInformation("Detected browser: {Name} v{Version} at {Path}", browser.Name, browser.Version, browser.ExecutablePath);
        }

        DetectFromRegisteredHandlers(browsers, seen, clients);
        return browsers;
    }

    private string? FindExecutable(BrowserDefinition def, IReadOnlyList<RegisteredClient> clients)
    {
        var programDirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };

        foreach (var dir in programDirs)
        {
            var candidate = Path.Combine(dir, def.RelativePath);
            if (File.Exists(candidate)) return candidate;
        }

        if (def.RegistryPath != null)
        {
            var path = TryRegistryPath(def.RegistryPath, Path.GetFileName(def.RelativePath));
            if (path != null) return path;
        }

        // Registered with Windows (any folder, any drive). Matching on the inferred type —
        // not "name contains" — keeps the "Opera" entry from grabbing "Opera GX Stable".
        return clients.FirstOrDefault(c => BrowserTypeInference.Infer(c.Name, c.ExePath) == def.Type)?.ExePath;
    }

    // Some vendors write their install folder under HKLM\SOFTWARE\<Vendor>. That value is a
    // FOLDER (before v2.2 it was returned as if it were the .exe), so it is only usable once
    // combined with the executable's file name.
    private static string? TryRegistryPath(string regPath, string exeName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(regPath);
            if (key?.GetValue("version") == null) return null;

            var installPath = key.GetValue("InstallLocation")?.ToString();
            if (string.IsNullOrWhiteSpace(installPath)) return null;
            if (File.Exists(installPath)) return installPath;
            var candidate = Path.Combine(installPath, exeName);
            return File.Exists(candidate) ? candidate : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Every browser registered with Windows under <c>Clients\StartMenuInternet</c>: HKCU first
    /// (per-user installs, like Vivaldi or Opera GX in a custom folder, only register there),
    /// then HKLM, both registry views. Entries whose executable no longer exists are skipped.
    /// </summary>
    private List<RegisteredClient> ReadRegisteredClients()
    {
        var clients = new List<RegisteredClient>();
        var hives = new[] { Registry.CurrentUser, Registry.LocalMachine };

        foreach (var hive in hives)
        foreach (var basePath in StartMenuInternetPaths)
        {
            try
            {
                using var key = hive.OpenSubKey(basePath);
                if (key == null) continue;

                foreach (var subKeyName in key.GetSubKeyNames())
                {
                    using var subKey = key.OpenSubKey(subKeyName);
                    using var commandKey = subKey?.OpenSubKey(@"shell\open\command");
                    var exePath = ExtractExecutable(commandKey?.GetValue(null)?.ToString());
                    if (exePath == null || !File.Exists(exePath)) continue;

                    var name = subKey?.GetValue(null)?.ToString();
                    if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(exePath);
                    clients.Add(new RegisteredClient(name, exePath));
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read {Hive}\\{Path}", hive.Name, basePath);
            }
        }
        return clients;
    }

    // The open command is either "C:\path\browser.exe" [args] or an unquoted path.
    private static string? ExtractExecutable(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var quoted = Regex.Match(command, "\"([^\"]+)\"");
        if (quoted.Success) return quoted.Groups[1].Value;
        var exeEnd = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exeEnd > 0 ? command[..(exeEnd + 4)].Trim() : null;
    }

    // Registered browsers that none of the known definitions claimed (e.g. a fork we don't
    // list yet) are still offered, with the type inferred so profiles work when possible.
    private void DetectFromRegisteredHandlers(List<Browser> browsers, HashSet<string> seen, IReadOnlyList<RegisteredClient> clients)
    {
        foreach (var client in clients)
        {
            // The same browser is often registered in several hives/views: keep the first.
            if (!seen.Add(client.ExePath)) continue;

            var browser = new Browser
            {
                Name = client.Name,
                DisplayName = client.Name,
                ExecutablePath = client.ExePath,
                Version = GetFileVersion(client.ExePath) ?? string.Empty,
                BrowserType = BrowserTypeInference.Infer(client.Name, client.ExePath),
                IsEnabled = true,
                OrderIndex = browsers.Count,
            };
            browser.Profiles = DetectProfilesSync(browser);
            browsers.Add(browser);
            _logger.LogInformation("Detected browser from registry: {Name} at {Path}", client.Name, client.ExePath);
        }
    }

    private List<BrowserProfile> DetectProfilesSync(Browser browser)
    {
        return browser.BrowserType switch
        {
            BrowserType.Chrome => DetectChromiumProfiles(browser, "Google\\Chrome\\User Data"),
            BrowserType.Edge => DetectChromiumProfiles(browser, "Microsoft\\Edge\\User Data"),
            BrowserType.Brave => DetectChromiumProfiles(browser, "BraveSoftware\\Brave-Browser\\User Data"),
            BrowserType.Vivaldi => DetectChromiumProfiles(browser, "Vivaldi\\User Data"),
            BrowserType.Firefox => DetectFirefoxProfiles(browser),
            _ => new List<BrowserProfile>()
        };
    }

    private List<BrowserProfile> DetectChromiumProfiles(Browser browser, string relPath)
    {
        var profiles = new List<BrowserProfile>();
        try
        {
            var userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), relPath);
            if (!Directory.Exists(userDataDir)) return profiles;

            foreach (var dir in Directory.GetDirectories(userDataDir))
            {
                var dirName = Path.GetFileName(dir);
                if (dirName != "Default" && !dirName.StartsWith("Profile")) continue;

                var prefsFile = Path.Combine(dir, "Preferences");
                string profileName = dirName == "Default" ? "Default" : dirName;

                if (File.Exists(prefsFile))
                {
                    try
                    {
                        var prefs = System.Text.Json.JsonDocument.Parse(File.ReadAllText(prefsFile));
                        if (prefs.RootElement.TryGetProperty("profile", out var profileElem) &&
                            profileElem.TryGetProperty("name", out var nameElem))
                        {
                            profileName = nameElem.GetString() ?? profileName;
                        }
                    }
                    catch { }
                }

                profiles.Add(new BrowserProfile
                {
                    BrowserId = browser.Id,
                    Name = profileName,
                    ProfileArgument = $"--profile-directory=\"{dirName}\""
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error detecting Chromium profiles for {Browser}", browser.Name);
        }
        return profiles;
    }

    private List<BrowserProfile> DetectFirefoxProfiles(Browser browser)
    {
        var profiles = new List<BrowserProfile>();
        try
        {
            var appDataRoaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var profilesIni = Path.Combine(appDataRoaming, "Mozilla", "Firefox", "profiles.ini");
            if (!File.Exists(profilesIni)) return profiles;

            var lines = File.ReadAllLines(profilesIni);
            string? currentName = null;
            string? currentPath = null;

            foreach (var line in lines)
            {
                if (line.StartsWith("[Profile"))
                {
                    if (currentName != null && currentPath != null)
                        profiles.Add(new BrowserProfile { BrowserId = browser.Id, Name = currentName, ProfileArgument = $"-P \"{currentName}\"" });
                    currentName = null;
                    currentPath = null;
                }
                else if (line.StartsWith("Name=")) currentName = line[5..];
                else if (line.StartsWith("Path=")) currentPath = line[5..];
            }
            if (currentName != null && currentPath != null)
                profiles.Add(new BrowserProfile { BrowserId = browser.Id, Name = currentName, ProfileArgument = $"-P \"{currentName}\"" });
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error detecting Firefox profiles");
        }
        return profiles;
    }

    private static string? GetFileVersion(string exePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            return info.ProductVersion ?? info.FileVersion;
        }
        catch { return null; }
    }

    public Task<Browser?> GetBrowserByIdAsync(string id, CancellationToken cancellationToken = default)
        => Task.FromResult<Browser?>(null);

    public Task<string?> GetBrowserVersionAsync(string executablePath, CancellationToken cancellationToken = default)
        => Task.FromResult(GetFileVersion(executablePath));

    public Task<IReadOnlyList<BrowserProfile>> GetProfilesAsync(Browser browser, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<BrowserProfile>>(DetectProfilesSync(browser));

    private record BrowserDefinition(string Name, BrowserType Type, string RelativePath, string? RegistryPath);

    // One StartMenuInternet registration: its display name and the executable it opens.
    private sealed record RegisteredClient(string Name, string ExePath);
}
