/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;

namespace SiaNumLockOn;

internal static class Program
{
    /// Аргумент запуска, с которым программу просят показать окно, минуя режимы запуска.
    /// Нужен, когда включён выход: иначе в настройки не попасть.
    internal static bool ShowSettingsRequested { get; private set; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int nVirtKey);

    private const int VkShift = 0x10;

    private static readonly string[] CrashLogs =
    {
        Path.Combine(AppContext.BaseDirectory, "crash.log"),
        Path.Combine(Path.GetTempPath(), "SiaNumLockOn.crash.log"),
    };

    private static void LogCrash(string where, Exception? ex)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
        foreach (var path in CrashLogs)
        {
            try { File.AppendAllText(path, line, System.Text.Encoding.UTF8); } catch { }
        }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        // Повышенный запуск: Windows спросила разрешение — делаем одну операцию с реестром и выходим.
        // Так права администратора нужны только на это действие, сама программа работает обычными.
        if (args.Length > 0 && args[0] is "--apply-block" or "--remove-block" or "--restore")
        {
            Environment.ExitCode = NumLock.RunElevatedCommand(args[0].TrimStart('-'));
            return;
        }

        // Один экземпляр: если программа уже живёт в трее — просим её показать окно и уходим.
        using var single = new System.Threading.Mutex(true, @"Local\SiaNumLockOn_SingleInstance", out var createdNew);
        if (!createdNew)
        {
            AskFirstInstanceToShowWindow();
            return;
        }

        // Показать настройки, минуя режимы запуска: аргумент --no-exit/--open или зажатый Shift.
        // Так человек всегда может попасть в окно, даже когда включён «выход после запуска».
        ShowSettingsRequested =
            Array.Exists(args, a => a is "--no-exit" or "--open") ||
            (GetAsyncKeyState(VkShift) & 0x8000) != 0;

        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => LogCrash("Task", e.Exception);

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception e)
        {
            LogCrash("Main", e);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    /// Вторая копия: попросить первую показать окно. Порт — из config.json рядом с программой.
    private static void AskFirstInstanceToShowWindow()
    {
        try
        {
            var cfg = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (!File.Exists(cfg)) return;

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cfg, System.Text.Encoding.UTF8));
            if (!doc.RootElement.TryGetProperty("port", out var portNode) || !portNode.TryGetInt32(out var port)) return;
            if (port <= 0) return;

            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            http.PostAsync($"http://127.0.0.1:{port}/api/window",
                new System.Net.Http.StringContent("{}", System.Text.Encoding.UTF8, "application/json"))
                .Wait(TimeSpan.FromSeconds(5));
        }
        catch { }
    }
}
