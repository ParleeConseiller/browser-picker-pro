// Browser Picker Pro — Created by Parlee Conseiller, Inc.
// File: BrowserTypeInference.cs
// Description: Works out which BrowserType a browser is from its registered name and/or
//              executable path. Used by registry detection (so browsers found only through
//              StartMenuInternet still get profiles and the right identity) and by the
//              "Add browser" button for executables the user picks by hand.
// Author: Jose-Jorge HERNANDEZ
// Company: Parlee Conseiller, Inc.
// Date: 2026-11-30
// Last edit date: 2026-11-30
// Version: 1.0.0
using BrowserPickerPro.Core.Enums;

namespace BrowserPickerPro.BrowserDetection.Services;

public static class BrowserTypeInference
{
    // Ordered rules: the more specific product must come before the one whose name it
    // contains ("Opera GX" contains "Opera"; Chromium ships a chrome.exe; several Gecko
    // forks mention Firefox). Each rule lists name keywords (matched inside the registered
    // name or a single folder name) and the executable file names that identify it.
    private static readonly (BrowserType Type, string[] Keywords, string[] Exes)[] Rules =
    {
        (BrowserType.OperaGX,   new[] { "Opera GX", "OperaGX" },        Array.Empty<string>()),
        (BrowserType.Opera,     new[] { "Opera" },                      new[] { "opera.exe" }),
        (BrowserType.Vivaldi,   new[] { "Vivaldi" },                    new[] { "vivaldi.exe" }),
        (BrowserType.Brave,     new[] { "Brave" },                      new[] { "brave.exe" }),
        (BrowserType.Edge,      new[] { "Microsoft Edge" },             new[] { "msedge.exe" }),
        (BrowserType.Chromium,  new[] { "Chromium" },                   Array.Empty<string>()),
        (BrowserType.Chrome,    new[] { "Google Chrome" },              new[] { "chrome.exe" }),
        (BrowserType.Zen,       new[] { "Zen Browser" },                new[] { "zen.exe" }),
        (BrowserType.Waterfox,  new[] { "Waterfox" },                   new[] { "waterfox.exe" }),
        (BrowserType.LibreWolf, new[] { "LibreWolf" },                  new[] { "librewolf.exe" }),
        (BrowserType.Floorp,    new[] { "Floorp" },                     new[] { "floorp.exe" }),
        (BrowserType.Arc,       Array.Empty<string>(),                  new[] { "arc.exe" }),
        (BrowserType.Firefox,   new[] { "Mozilla Firefox" },            new[] { "firefox.exe" }),
    };

    /// <summary>
    /// Returns the best <see cref="BrowserType"/> for a browser called <paramref name="name"/>
    /// (may be empty) living at <paramref name="exePath"/>, or <see cref="BrowserType.Unknown"/>.
    /// </summary>
    public static BrowserType Infer(string? name, string? exePath)
    {
        var exe = Path.GetFileName(exePath ?? string.Empty);
        // Folder names are compared one by one (never the whole path as one string), so a
        // folder like "Knowledge" or "Cooperative" can't pass for "Edge" or "Opera".
        var folders = (Path.GetDirectoryName(exePath ?? string.Empty) ?? string.Empty)
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

        foreach (var (type, keywords, _) in Rules)
        {
            foreach (var keyword in keywords)
            {
                if (ContainsWord(name, keyword)) return type;
                if (folders.Any(f => ContainsWord(f, keyword))) return type;
            }
        }
        // Executable names last: opera.exe is shared by Opera and Opera GX, so the name and
        // folder checks above must get the first chance to tell them apart.
        foreach (var (type, _, exes) in Rules)
            if (exes.Any(e => string.Equals(e, exe, StringComparison.OrdinalIgnoreCase))) return type;

        return BrowserType.Unknown;
    }

    // True when keyword appears in text as a whole word (or word run): "Opera GX Stable"
    // contains "Opera", "OperaGX" contains "OperaGX", but "Cooperative" does not contain "Opera".
    private static bool ContainsWord(string? text, string keyword)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var start = 0;
        while ((start = text.IndexOf(keyword, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var end = start + keyword.Length;
            var leftOk = start == 0 || !char.IsLetter(text[start - 1]);
            // A following capital letter starts a new word ("OperaGX" → "Opera"+"GX").
            var rightOk = end == text.Length || !char.IsLower(text[end]);
            if (leftOk && rightOk) return true;
            start = end;
        }
        return false;
    }
}
