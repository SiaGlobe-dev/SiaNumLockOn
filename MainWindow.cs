/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Win32;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Windows;

namespace SiaNumLockOn;

public sealed class MainWindow : SiaShellWindow
{
    private readonly SiaUiRuntime _runtime;
    private readonly NumLockProgramHost _host;
    private readonly JsonObject _config;
    private readonly string _configPath;
    private readonly string _logPath;
    private readonly TextBlock _status = new();
    private readonly TextBlock _blocked = new();
    private readonly TextBlock _hint = new();
    private readonly TextBlock _log = new();
    private readonly CheckBox _watch = new();
    private readonly CheckBox _tray = new();
    private readonly CheckBox _auto = new();
    private readonly CheckBox _min = new();
    private readonly CheckBox _exit = new();
    private readonly Button _sec1 = new(), _sec5 = new(), _sec30 = new();
    private DispatcherTimer? _statusTick;
    private DispatcherTimer? _watchTick;
    private System.Net.HttpListener? _http;
    private bool _loading;
    private bool? _lastOn;

    public MainWindow(SiaUiRuntime runtime, NumLockProgramHost host, bool trayWanted) : base(runtime)
    {
        _runtime = runtime; _host = host;
        _configPath = Path.Combine(AppContext.BaseDirectory, "config.json");
        _logPath = Path.Combine(AppContext.BaseDirectory, "SiaNumLockOn.log");
        _config = LoadConfig();
        Width = 1180; Height = 880; MinWidth = 920; MinHeight = 680;
        Body = BuildBody();
        _loading = true;
        _watch.IsChecked = Bool("watch", true);
        _tray.IsChecked = trayWanted;
        _auto.IsChecked = AutostartOn();
        _min.IsChecked = Bool("start_minimized", true);
        _exit.IsChecked = Bool("exit_after_start", false);
        _loading = false;
        ApplyTexts(); MarkInterval(); RefreshStatus(true);
        _statusTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusTick.Tick += (_, _) => RefreshStatus();
        _statusTick.Start();
        RebuildWatchTimer();
        StartApi();
        Opened += (_, _) => RefreshStatus(true);
        Closing += (_, e) =>
        {
            if (App.IsShuttingDown) return;
            if (_tray.IsChecked == true) { e.Cancel = true; Hide(); }
        };
    }

    protected override void OnRuntimeChanged()
    {
        base.OnRuntimeChanged();
        ApplyTexts(); MarkInterval(); RefreshStatus(true);
    }

    private CheckBox Check(string key)
    {
        var c = new CheckBox { FontSize = 18 };
        c.IsCheckedChanged += OnModesChanged;
        _labels.Add((c, key));
        return c;
    }
    private readonly System.Collections.Generic.List<(CheckBox Box, string Key)> _labels = new();
    private readonly System.Collections.Generic.List<(Button Button, string Key)> _buttons = new();

    private Control BuildBody()
    {
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24), Spacing = 10 };
        root.Children.Add(new TextBlock { Text = "Num Lock", FontSize = 30, FontWeight = FontWeight.Bold });
        _status.FontSize = 20; _status.FontWeight = FontWeight.SemiBold;
        _blocked.FontSize = 20; _blocked.FontWeight = FontWeight.SemiBold;
        _hint.FontSize = 17; _hint.TextWrapping = TextWrapping.Wrap;
        _log.FontSize = 14; _log.TextWrapping = TextWrapping.Wrap;
        root.Children.Add(_status); root.Children.Add(_blocked); root.Children.Add(_hint);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var on = new Button { Content = "Включить Num Lock", Classes = { "primary" }, FontSize = 18, FontWeight = FontWeight.Bold, Padding = new Thickness(20, 12) };
        on.Click += (_, _) => { bool turned = NumLock.TurnOn(); Say(_host[turned ? "main.turned_on" : "main.already_on"]); HostLog.Write(turned ? "Num Lock включён по кнопке" : "Num Lock уже был включён"); RefreshStatus(); };
        _buttons.Add((on, "main.turn_on"));
        actions.Children.Add(on);
        root.Children.Add(actions);

        root.Children.Add(Check("main.watch"));
        var intervals = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (btn, seconds, key) in new[] { (_sec1, 1, "main.interval_1"), (_sec5, 5, "main.interval_5"), (_sec30, 30, "main.interval_30") })
        {
            btn.Padding = new Thickness(18, 8); btn.Click += (_, _) => SetInterval(seconds); _buttons.Add((btn, key)); intervals.Children.Add(btn);
        }
        root.Children.Add(intervals);
        root.Children.Add(Check("main.tray"));
        root.Children.Add(Check("main.autostart"));
        root.Children.Add(Check("main.minimized"));
        root.Children.Add(Check("main.exit"));

        var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var block = new Button { Classes = { "soft" }, Padding = new Thickness(16, 10) }; block.Click += (_, _) => DoElevated("apply-block", _host["main.blocked_ok"]); _buttons.Add((block, "main.block")); keys.Children.Add(block);
        var unblock = new Button { Classes = { "soft" }, Padding = new Thickness(16, 10) }; unblock.Click += (_, _) => DoElevated("remove-block", _host["main.unblocked_ok"]); _buttons.Add((unblock, "main.unblock")); keys.Children.Add(unblock);
        var restore = new Button { Classes = { "soft" }, Padding = new Thickness(16, 10) }; restore.Click += (_, _) => DoElevated("restore", _host["main.restored_ok"]); _buttons.Add((restore, "main.restore")); keys.Children.Add(restore);
        root.Children.Add(keys);
        _log.MaxHeight = 190; _log.FontFamily = new FontFamily("Consolas");
        root.Children.Add(_log);
        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    }

    private void ApplyTexts()
    {
        foreach (var (c, key) in _labels) c.Content = _host[key];
        foreach (var (b, key) in _buttons) b.Content = _host[key];
        _hint.Text = _host["main.ready"];
    }

    private JsonObject LoadConfig()
    {
        JsonObject cfg = new();
        try { if (File.Exists(_configPath)) cfg = JsonNode.Parse(File.ReadAllText(_configPath, Encoding.UTF8)) as JsonObject ?? new JsonObject(); } catch { cfg = new JsonObject(); }
        cfg["port"] ??= 48895; cfg["watch"] ??= true; cfg["watch_seconds"] ??= 5; cfg["tray_icon"] ??= true; cfg["autostart"] ??= false; cfg["start_minimized"] ??= true; cfg["exit_after_start"] ??= false;
        return cfg;
    }
    private bool Bool(string key, bool fallback) { try { return _config[key]?.GetValue<bool>() ?? fallback; } catch { return fallback; } }
    private int Num(string key, int fallback) { try { return _config[key]?.GetValue<int>() ?? fallback; } catch { return fallback; } }
    private void SaveConfig() { try { File.WriteAllText(_configPath, _config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false)); } catch (Exception ex) { Say(ex.Message); } }
    private void Say(string text) => _hint.Text = text;

    private void OnModesChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        _config["watch"] = _watch.IsChecked == true; _config["tray_icon"] = _tray.IsChecked == true; _config["autostart"] = _auto.IsChecked == true; _config["start_minimized"] = _min.IsChecked == true; _config["exit_after_start"] = _exit.IsChecked == true;
        SaveConfig(); ApplyAutostart(); RebuildWatchTimer(); _host.TrayVisibilityRequested?.Invoke(_tray.IsChecked == true); RefreshStatus();
    }
    private void SetInterval(int seconds) { _config["watch_seconds"] = seconds; SaveConfig(); MarkInterval(); RebuildWatchTimer(); }
    private void MarkInterval()
    {
        int s = Num("watch_seconds", 5); _sec1.Classes.Set("chosen", s == 1); _sec5.Classes.Set("chosen", s == 5); _sec30.Classes.Set("chosen", s == 30);
    }
    private void RebuildWatchTimer()
    {
        _watchTick?.Stop();
        if (!Bool("watch", true)) return;
        int seconds = Math.Clamp(Num("watch_seconds", 5), 1, 60);
        _watchTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _watchTick.Tick += (_, _) => { if (!Bool("watch", true) || NumLock.IsOn) return; NumLock.TurnOn(); HostLog.Write("сторож: Num Lock был выключен — включила обратно"); RefreshStatus(); };
        _watchTick.Start();
    }
    private void RefreshStatus(bool first = false)
    {
        bool on = NumLock.IsOn, blocked = NumLock.IsBlocked;
        _status.Text = _host[on ? "main.status_on" : "main.status_off"];
        _blocked.Text = _host[blocked ? "main.block_on" : "main.block_off"];
        if (_lastOn is { } was && was && !on) HostLog.Write("Num Lock выключился. Окно впереди: " + NumLock.ForegroundInfo());
        else if (_lastOn is { } was2 && !was2 && on && !first) HostLog.Write("Num Lock снова включён");
        _lastOn = on;
        if (!first) ShowLogTail();
    }
    private void ShowLogTail()
    {
        try { string[] lines = File.Exists(_logPath) ? File.ReadAllLines(_logPath, Encoding.UTF8) : Array.Empty<string>(); int n = Math.Min(10, lines.Length); _log.Text = n == 0 ? _host["main.no_log"] : string.Join(Environment.NewLine, lines[^n..]); } catch { }
    }
    private void DoElevated(string command, string success)
    {
        if (NumLock.IsElevated())
        {
            int code = NumLock.RunElevatedCommand(command); Say(code == 0 ? success : _host["main.failed"]); HostLog.Write($"реестр, {command}: {(code == 0 ? "готово" : "ошибка " + code)}"); RefreshStatus(); return;
        }
        if (!NumLock.RunElevated(command, out int exit)) { Say(_host["main.no_admin"]); return; }
        Say(exit == 0 ? success : _host["main.failed"]); HostLog.Write($"реестр, {command}: {(exit == 0 ? "готово" : "ошибка " + exit)}"); RefreshStatus();
    }
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static bool AutostartOn() { try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("SiaNumLockOn") is string; } catch { return false; } }
    private void ApplyAutostart()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (_auto.IsChecked == true) k.SetValue("SiaNumLockOn", $"\"{Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "SiaNumLockOn.exe")}\""); else k.DeleteValue("SiaNumLockOn", false);
            RefreshStatus();
        }
        catch (Exception ex) { HostLog.Write("автозапуск: " + ex.Message); Say(ex.Message); }
    }
    public void EnableNow() { NumLock.TurnOn(); RefreshStatus(); }
    public void StopWork() { _statusTick?.Stop(); _watchTick?.Stop(); try { _http?.Stop(); } catch { } _http = null; }

    private void StartApi()
    {
        try { _http = new System.Net.HttpListener(); _http.Prefixes.Add($"http://127.0.0.1:{Num("port", 48895)}/"); _http.Start(); _ = Task.Run(ApiLoopAsync); }
        catch (Exception ex) { HostLog.Write("API не поднялось: " + ex.Message); }
    }
    private async Task ApiLoopAsync()
    {
        while (_http is { IsListening: true })
        {
            System.Net.HttpListenerContext ctx; try { ctx = await _http.GetContextAsync(); } catch { break; }
            try
            {
                string path = ctx.Request.Url?.AbsolutePath ?? "/"; string body; int code = 200;
                switch (path)
                {
                    case "/api/state": body = new JsonObject { ["program"] = "SiaNumLockOn", ["version"] = _host.Version, ["mode"] = _host.BuildMode, ["numlock"] = NumLock.IsOn, ["blocked"] = NumLock.IsBlocked, ["watch"] = Bool("watch", true), ["watch_seconds"] = Num("watch_seconds", 5), ["autostart"] = AutostartOn() }.ToJsonString(); break;
                    case "/api/version": body = new JsonObject { ["program"] = "SiaNumLockOn", ["version"] = _host.Version }.ToJsonString(); break;
                    case "/api/window": Dispatcher.UIThread.Post(() => (Application.Current as App)?.ShowMainWindow()); body = "{\"ok\":true}"; break;
                    case "/api/numlock/on": Dispatcher.UIThread.Post(() => { NumLock.TurnOn(); RefreshStatus(); }); body = "{\"ok\":true}"; break;
                    case "/api/block": Dispatcher.UIThread.Post(() => DoElevated(ctx.Request.QueryString["on"] == "1" ? "apply-block" : "remove-block", _host["main.footer_ok"])); body = "{\"ok\":true}"; break;
                    case "/api/restore": Dispatcher.UIThread.Post(() => DoElevated("restore", _host["main.restored_ok"])); body = "{\"ok\":true}"; break;
                    case "/api/shot":
                        string outPath = ctx.Request.QueryString["out"] ?? "";
                        if (string.IsNullOrWhiteSpace(outPath)) { body = "{\"ok\":false,\"error\":\"out is required\"}"; code = 400; break; }
                        body = Dispatcher.UIThread.InvokeAsync(() => CaptureScreenshot(outPath)).GetAwaiter().GetResult().ToJsonString();
                        if (!body.Contains("\"ok\":true")) code = 500;
                        break;
                    default: body = "{\"ok\":false,\"error\":\"нет такого метода\"}"; code = 404; break;
                }
                byte[] bytes = Encoding.UTF8.GetBytes(body); ctx.Response.StatusCode = code; ctx.Response.ContentType = "application/json; charset=utf-8"; await ctx.Response.OutputStream.WriteAsync(bytes); ctx.Response.Close();
            }
            catch { try { ctx.Response.Close(); } catch { } }
        }
    }
    private JsonObject CaptureScreenshot(string path)
    {
        try
        {
            int w = Math.Max(1, (int)Math.Ceiling(Bounds.Width)), h = Math.Max(1, (int)Math.Ceiling(Bounds.Height));
            using var bmp = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96)); bmp.Render(this);
            string full = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(full)!); bmp.Save(full);
            return new JsonObject { ["ok"] = true, ["path"] = full, ["width"] = w, ["height"] = h };
        }
        catch (Exception ex) { return new JsonObject { ["ok"] = false, ["error"] = ex.Message }; }
    }
}
