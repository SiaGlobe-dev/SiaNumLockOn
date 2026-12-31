/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using SiaGlobe.UI.Kit.Contracts;

namespace SiaNumLockOn;

public sealed class NumLockProgramHost : ISiaProgramHost
{
    private readonly Dictionary<string, Dictionary<string, string>> _tables = new(StringComparer.OrdinalIgnoreCase);
    private string _language = "ru";
    public Action<bool>? TrayVisibilityRequested { get; set; }

    public NumLockProgramHost(string langDir)
    {
        foreach (string code in new[] { "ru", "en", "zh" })
        {
            string p = Path.Combine(langDir, code + ".json");
            if (!File.Exists(p)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(p));
                var t = new Dictionary<string, string>(StringComparer.Ordinal);
                if (doc.RootElement.TryGetProperty("strings", out var s))
                    foreach (var prop in s.EnumerateObject()) t[prop.Name] = prop.Value.GetString() ?? prop.Name;
                _tables[code] = t;
            }
            catch { }
        }
    }
    public string this[string key]
    {
        get
        {
            if (_tables.TryGetValue(_language, out var t) && t.TryGetValue(key, out var v)) return v;
            if (_tables.TryGetValue("ru", out var ru) && ru.TryGetValue(key, out var r)) return r;
            return key;
        }
    }
    public string ApplicationId => "SiaNumLockOn";
    public string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.30";
    public string BuildMode
    {
        get
        {
#if DEBUG
            return "debug";
#else
            return "release";
#endif
        }
    }
    public string BuildTime
    {
        get
        {
            try { return File.GetLastWriteTime(Environment.ProcessPath ?? AppContext.BaseDirectory).ToString("dd.MM.yyyy HH:mm"); }
            catch { return "—"; }
        }
    }
    public string BookNumber => "SiaNumLockOn";
    public string GetText(string key) => this[key];
    public string FormatText(string key, params object[] args)
    {
        try { return string.Format(CultureInfo.InvariantCulture, this[key], args); } catch { return this[key]; }
    }
    public void SetLanguage(string language)
    {
        string code = (language ?? "").Trim().ToLowerInvariant();
        if (_tables.ContainsKey(code)) _language = code;
    }
    public string PipeName => "sia.numlockon";
    public int CommandCount => 0;
    public event Action<int>? CommandCountChanged { add { } remove { } }
    public string? ExecuteCommand(string command)
    {
        if (command != SiaBuiltInCommands.UpdatesCheck) return null;
        return SetupLauncher.TryOpen() ? this["settings.update_started"] : this["settings.update_missing"];
    }
    public void WriteLog(string message) => HostLog.Write(message);
}

internal static class HostLog
{
    public static void Write(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "SiaNumLockOn.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}", System.Text.Encoding.UTF8);
        }
        catch { }
    }
}

internal static class SetupLauncher
{
    public static bool TryOpen()
    {
        try
        {
            string appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            string installDir = Directory.GetParent(appDir)?.FullName ?? appDir;
            string setup = Path.Combine(installDir, "SiaSetup-Utils-User.exe");
            if (!File.Exists(setup)) { HostLog.Write("обновление: SiaSetup-Utils-User.exe не найден в папке комплекта"); return false; }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(setup) { WorkingDirectory = installDir, UseShellExecute = true });
            HostLog.Write("обновление: открыт SiaSetup из папки комплекта");
            return true;
        }
        catch (Exception ex) { HostLog.Write("обновление: " + ex.Message); return false; }
    }
}
