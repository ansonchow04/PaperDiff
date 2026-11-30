using System.Windows;
using Microsoft.Win32;

namespace PaperDiff.App.Services;

public static class ThemeManager
{
    private static ResourceDictionary? _themeDictionary;

    public static bool IsDark { get; private set; }

    public static bool DetectSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int intValue && intValue == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void Apply(bool dark)
    {
        var app = Application.Current;
        if (app is null)
            return;
        if (_themeDictionary is not null)
            app.Resources.MergedDictionaries.Remove(_themeDictionary);

        var source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative);
        _themeDictionary = new ResourceDictionary { Source = source };
        app.Resources.MergedDictionaries.Insert(0, _themeDictionary);
        IsDark = dark;
    }
}
