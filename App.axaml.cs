/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Composition;

namespace SiaNumLockOn;

public partial class App : Application
{
    internal static bool IsShuttingDown;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private SiaUiRuntime? _runtime;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    internal static WindowIcon? LoadAppIcon()
    {
        try
        {
            using var raw = typeof(App).Assembly.GetManifestResourceStream("SiaNumLockOn.Assets.icon.ico");
            if (raw is null) return null;
            var ms = new MemoryStream(); raw.CopyTo(ms); ms.Position = 0;
            return new WindowIcon(ms);
        }
        catch { return null; }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            string baseDir = AppContext.BaseDirectory;
            var host = new NumLockProgramHost(Path.Combine(baseDir, "lang"));
            var assembly = typeof(App).Assembly;
            string mr = assembly.GetManifestResourceNames().Single(n => n.EndsWith("ui.manifest.json", StringComparison.Ordinal));
            string manifestJson;
            using (Stream stream = assembly.GetManifestResourceStream(mr) ?? throw new InvalidOperationException("ui.manifest.json не встроен"))
            using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8)) manifestJson = reader.ReadToEnd();
            _runtime = SiaUiBootstrap.Use(SiaManifestLoader.Load(manifestJson), host,
                Path.Combine(baseDir, "ui.json"), Path.Combine(baseDir, "config.json"));
            _runtime.ApplyToApplication();

            var config = _runtime.Host is null ? null : ReadConfig(baseDir);
            bool exitAfter = config is not null && Bool(config, "exit_after_start", false);
            bool startMin = config is not null && Bool(config, "start_minimized", true);
            bool trayWanted = config is null || Bool(config, "tray_icon", true);
            if (exitAfter && !Program.ShowSettingsRequested)
            {
                bool turned = NumLock.TurnOn();
                HostLog.Write(turned ? "запуск: Num Lock включён, выход по настройке" : "запуск: Num Lock уже был включён, выход по настройке");
                IsShuttingDown = true;
                desktop.Shutdown();
                base.OnFrameworkInitializationCompleted();
                return;
            }

            var icon = LoadAppIcon();
            _window = new MainWindow(_runtime, host, trayWanted);
            if (icon is not null) _window.Icon = icon;
            desktop.MainWindow = _window;
            host.TrayVisibilityRequested = visible =>
            {
                trayWanted = visible;
                if (_tray is not null) _tray.IsVisible = visible;
            };

            var menu = new NativeMenu();
            var open = new NativeMenuItem(host["tray.open"]);
            open.Click += (_, _) => ShowMainWindow();
            menu.Add(open);
            var enable = new NativeMenuItem(host["tray.enable"]);
            enable.Click += (_, _) => _window.EnableNow();
            menu.Add(enable);
            menu.Add(new NativeMenuItemSeparator());
            var exit = new NativeMenuItem(host["tray.exit"]);
            exit.Click += (_, _) =>
            {
                IsShuttingDown = true;
                desktop.Shutdown();
            };
            menu.Add(exit);
            _tray = new TrayIcon { Icon = icon, ToolTipText = host["tray.tooltip"], IsVisible = trayWanted, Menu = menu };
            _tray.Clicked += (_, _) => ShowMainWindow();
            var icons = new TrayIcons(); TrayIcon.SetIcons(this, icons); icons.Add(_tray);

            bool show = Program.ShowSettingsRequested || !startMin || !trayWanted;
            if (show) _window.Show(); else HostLog.Write("запуск: свёрнуто, окно не показывалось");
            desktop.Exit += (_, _) => { _window?.StopWork(); _tray?.Dispose(); _tray = null; };
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static JsonDocument? ReadConfig(string baseDir)
    {
        try { string p = Path.Combine(baseDir, "config.json"); return File.Exists(p) ? JsonDocument.Parse(File.ReadAllText(p)) : null; }
        catch { return null; }
    }
    private static bool Bool(JsonDocument config, string key, bool fallback)
    {
        try { return config.RootElement.TryGetProperty(key, out var v) ? v.GetBoolean() : fallback; } catch { return fallback; }
    }

    internal void ShowMainWindow()
    {
        if (_window is null) return;
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.WindowState = WindowState.Maximized;
        _window.Activate();
    }
}
