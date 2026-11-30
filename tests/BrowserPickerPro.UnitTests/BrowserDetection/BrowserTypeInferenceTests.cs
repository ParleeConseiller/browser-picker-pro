// Browser Picker Pro — Created by Parlee Conseiller, Inc.
// File: BrowserTypeInferenceTests.cs
// Description: BrowserType inference from registered names / executable paths, including
//              custom install folders and the Opera vs Opera GX split (both ship opera.exe).
// Author: Jose-Jorge HERNANDEZ
// Company: Parlee Conseiller, Inc.
// Date: 2026-11-30
// Last edit date: 2026-11-30
// Version: 1.0.0
using BrowserPickerPro.BrowserDetection.Services;
using BrowserPickerPro.Core.Enums;
using FluentAssertions;
using Xunit;

namespace BrowserPickerPro.UnitTests.BrowserDetection;

public class BrowserTypeInferenceTests
{
    [Theory]
    // Real registrations seen on a machine with per-user installs on another drive.
    [InlineData("Opera GX Stable", @"F:\Software\OperaGX\opera.exe", BrowserType.OperaGX)]
    [InlineData("Vivaldi", @"F:\Software\Vivaldi\Application\vivaldi.exe", BrowserType.Vivaldi)]
    [InlineData("Opera Stable", @"C:\Program Files\Opera\opera.exe", BrowserType.Opera)]
    [InlineData("Zen Browser", @"C:\Program Files\Zen Browser\zen.exe", BrowserType.Zen)]
    [InlineData("Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", BrowserType.Chrome)]
    [InlineData("Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", BrowserType.Edge)]
    // Default Opera GX folder, and a name-less lookup (Add browser… with no version info).
    [InlineData("", @"C:\Users\u\AppData\Local\Programs\Opera Software\Opera GX Stable\opera.exe", BrowserType.OperaGX)]
    [InlineData("", @"D:\Portable\Chromium\Application\chrome.exe", BrowserType.Chromium)]
    [InlineData(null, @"D:\Tools\vivaldi.exe", BrowserType.Vivaldi)]
    [InlineData("Internet Explorer", @"C:\Program Files\Internet Explorer\iexplore.exe", BrowserType.Unknown)]
    public void Infers_type(string? name, string path, BrowserType expected)
        => BrowserTypeInference.Infer(name, path).Should().Be(expected);

    [Theory]
    // Folder names that merely contain a product name must not be mistaken for it.
    [InlineData(@"D:\Cooperative\Tools\foo.exe")]
    [InlineData(@"D:\Knowledge\browser.exe")]
    public void Ignores_partial_words(string path)
        => BrowserTypeInference.Infer(null, path).Should().Be(BrowserType.Unknown);
}
