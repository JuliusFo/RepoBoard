using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using RepoBoard.Core;
using RepoBoard.Core.Repos;

namespace RepoBoard.App.Services;

/// <summary>
/// Light/dark for the whole window (from FerretSharp): native chrome (title bar, background behind the WebView) and the
/// WebView's <c>prefers-color-scheme</c>, which the CSS follows. The scheme comes from the settings and can change at
/// runtime (WP-28); <c>--theme=dark|light</c> overrides it for the session (tests, screenshots).
/// </summary>
public sealed class WindowTheme
{
    private const int DwmUseImmersiveDarkMode = 20;
    private static readonly Color DarkBackground = Color.FromRgb(0x14, 0x15, 0x18);
    private static readonly Color LightBackground = Color.FromRgb(0xf4, 0xf4, 0xf6);

    private Window? _window;
    private Microsoft.Web.WebView2.Wpf.WebView2? _webView;

    private WindowTheme(bool? sessionOverride) => SessionOverride = sessionOverride;

    /// <summary>true/false when forced via <c>--theme=dark|light</c>; null otherwise.</summary>
    public bool? SessionOverride { get; }

    /// <summary>The saved choice (System follows Windows); set from the settings before the window exists.</summary>
    public ColorScheme Scheme { get; private set; }

    public bool IsDark => SessionOverride ?? Scheme switch
    {
        ColorScheme.Dark => true,
        ColorScheme.Light => false,
        _ => IsSystemDark(),
    };

    public static WindowTheme Create(IEnumerable<string> args) =>
        new(CommandLine.ThemeOverride(args) switch
        {
            ColorScheme.Dark => true,
            ColorScheme.Light => false,
            _ => null,
        });

    /// <summary>Must run before the WebView2 environment is created: no white flash on startup.</summary>
    public void PrepareWebViewBackground()
    {
        var c = IsDark ? DarkBackground : LightBackground;
        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", $"FF{c.R:X2}{c.G:X2}{c.B:X2}");
    }

    public void Attach(Window window)
    {
        _window = window;
        ApplyWindow();
        window.SourceInitialized += (_, _) => ApplyWindow();

        // With System the title bar follows Windows; the WebView does so by itself (PreferredColorScheme.Auto).
        UserPreferenceChangedEventHandler handler = (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General)
            {
                window.Dispatcher.Invoke(() =>
                {
                    ApplyWindow();
                    ApplyWebView();
                });
            }
        };
        SystemEvents.UserPreferenceChanged += handler;
        window.Closed += (_, _) => SystemEvents.UserPreferenceChanged -= handler;
    }

    /// <summary>The control, not only its <see cref="CoreWebView2"/>: its background follows a scheme chosen at runtime.</summary>
    public void AttachWebView(Microsoft.Web.WebView2.Wpf.WebView2 webView)
    {
        _webView = webView;
        // Read once, when the environment was created: every program started afterwards inherited it – Explorer, the
        // terminal, VS Code, git's hooks – and a WebView2 app started from the terminal got RepoBoard's background (review
        // 1.3.0, A20). From here on DefaultBackgroundColor sets it.
        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", null);
        ApplyWebView();
    }

    /// <summary>Switches at once (UI thread). With a session override the window keeps the forced scheme.</summary>
    public void SetScheme(ColorScheme scheme)
    {
        Scheme = scheme;
        ApplyWindow();
        ApplyWebView();
    }

    private void ApplyWindow()
    {
        if (_window is not { } window)
        {
            return;
        }

        var dark = IsDark;
        window.Background = new SolidColorBrush(dark ? DarkBackground : LightBackground);
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var value = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref value, sizeof(int));
        }
    }

    /// <summary>
    /// Also from a change of Windows' settings, which may come while RepoBoard ends: a WebView already gone is left alone
    /// (second pass of the code review WP-28) – the exception went back into the thread of <see cref="SystemEvents"/>.
    /// </summary>
    private void ApplyWebView()
    {
        if (_webView?.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            ApplyWebView(_webView);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or COMException)
        {
            Serilog.Log.Warning(ex, "Applying the color scheme to the WebView failed");
        }
    }

    private void ApplyWebView(Microsoft.Web.WebView2.Wpf.WebView2 webView)
    {
        // The background behind the page – the empty frame when shown from the notification area (ADR 0020) – in the scheme
        // shown now: WEBVIEW2_DEFAULT_BACKGROUND_COLOR is read once, at the start (code review WP-28).
        var c = IsDark ? DarkBackground : LightBackground;
        webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        webView.CoreWebView2.Profile.PreferredColorScheme = SessionOverride switch
        {
            true => CoreWebView2PreferredColorScheme.Dark,
            false => CoreWebView2PreferredColorScheme.Light,
            null => Scheme switch
            {
                ColorScheme.Dark => CoreWebView2PreferredColorScheme.Dark,
                ColorScheme.Light => CoreWebView2PreferredColorScheme.Light,
                _ => CoreWebView2PreferredColorScheme.Auto,
            },
        };
    }

    private static bool IsSystemDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
