/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace SiaNumLockOn;

/// Num Lock: включить сейчас и заблокировать выключение через реестр.
/// Всё, что требует прав администратора, — только запись в реестр; остальное работает обычно.
public static class NumLock
{
    private const int VkNumLock = 0x90;      // 144 — виртуальный код Num Lock
    private const byte ScNumLock = 0x45;     // скан-код Num Lock
    private const string LayoutKey = @"SYSTEM\CurrentControlSet\Control\Keyboard Layout";
    private const string ValueName = "Scancode Map";
    private const uint KeyUp = 0x0002;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int nVirtKey);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    /// Включён ли Num Lock сейчас.
    public static bool IsOn => (GetKeyState(VkNumLock) & 0x0001) != 0;

    /// Диагностика: что именно возвращают WinAPI (видно в /api/state).
    public static int RawAsync => GetAsyncKeyState(VkNumLock);
    public static int RawSync => GetKeyState(VkNumLock);

    /// Включить Num Lock, если выключен. Возвращает true, если теперь он включён.
    /// Между нажатием и отпусканием нужна пауза: без неё Windows «склеивает» события,
    /// и переключения не происходит вовсе (проверено на живой машине).
    public static bool TurnOn()
    {
        if (IsOn) return true;
        keybd_event((byte)VkNumLock, ScNumLock, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        keybd_event((byte)VkNumLock, ScNumLock, KeyUp, UIntPtr.Zero);
        System.Threading.Thread.Sleep(30);
        return IsOn;
    }

    // ------------------------------------------------------------------ реестр

    /// Сырое значение Scancode Map (null — значения нет).
    public static byte[]? ReadRaw()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(LayoutKey, writable: false);
            return key?.GetValue(ValueName) as byte[];
        }
        catch
        {
            return null;
        }
    }

    /// Записи переназначения: старшее слово — «откуда», младшее — «куда».
    public static List<uint> Parse(byte[]? raw)
    {
        var list = new List<uint>();
        if (raw is null || raw.Length < 16) return list;
        var count = BitConverter.ToInt32(raw, 8);
        if (count < 1) return list;
        var entries = Math.Min(count - 1, (raw.Length - 12) / 4);
        for (var i = 0; i < entries; i++)
        {
            var at = 12 + i * 4;
            if (at + 4 > raw.Length) break;
            list.Add(BitConverter.ToUInt32(raw, at));
        }
        return list;
    }

    /// Наша запись: Num Lock (0x45) → 0x00, то есть «клавиша отключена».
    public static uint OurEntry => ((uint)ScNumLock << 16) | 0x0000;

    /// Стоит ли наша блокировка.
    public static bool IsBlocked => Parse(ReadRaw()).Exists(e => (e >> 16) == ScNumLock && (e & 0xFFFF) == 0);

    private static byte[] Build(List<uint> entries)
    {
        var count = entries.Count + 1;
        var bytes = new byte[12 + entries.Count * 4 + 4];
        BitConverter.GetBytes(count).CopyTo(bytes, 8);
        for (var i = 0; i < entries.Count; i++)
            BitConverter.GetBytes(entries[i]).CopyTo(bytes, 12 + i * 4);
        return bytes;
    }

    /// Поставить или снять блокировку. Вызывать только с правами администратора.
    public static void WriteBlock(bool on)
    {
        var raw = ReadRaw();
        var entries = Parse(raw);
        entries.RemoveAll(e => (e >> 16) == ScNumLock);

        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(LayoutKey, writable: true)
                        ?? throw new InvalidOperationException("нет доступа к разделу клавиатуры");

        if (on)
        {
            SaveBackup(raw);
            entries.Add(OurEntry);
            key.SetValue(ValueName, Build(entries), RegistryValueKind.Binary);
        }
        else
        {
            if (entries.Count == 0) key.DeleteValue(ValueName, throwOnMissingValue: false);
            else key.SetValue(ValueName, Build(entries), RegistryValueKind.Binary);
        }
    }

    // ------------------------------------------------------------------ копия «как было»

    private static string BackupDir => AppContext.BaseDirectory;
    private static string BackupFile => Path.Combine(BackupDir, "scancode_backup.bin");
    private static string BackupNoneFile => Path.Combine(BackupDir, "scancode_backup.none");

    /// Сохранить прежнее значение один раз: чтобы «Вернуть как было» знало, куда возвращать.
    private static void SaveBackup(byte[]? raw)
    {
        try
        {
            if (File.Exists(BackupFile) || File.Exists(BackupNoneFile)) return;
            if (raw is null) File.WriteAllText(BackupNoneFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            else File.WriteAllBytes(BackupFile, raw);
        }
        catch { }
    }

    /// Вернуть прежнее значение Scancode Map (или убрать его, если до нас его не было).
    public static void Restore()
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(LayoutKey, writable: true)
                        ?? throw new InvalidOperationException("нет доступа к разделу клавиатуры");

        if (File.Exists(BackupFile))
        {
            key.SetValue(ValueName, File.ReadAllBytes(BackupFile), RegistryValueKind.Binary);
            File.Delete(BackupFile);
            if (File.Exists(BackupNoneFile)) File.Delete(BackupNoneFile);
            return;
        }

        // До нас значения не было — значит убираем своё, не трогая чужих переназначений.
        WriteBlock(false);
        if (File.Exists(BackupNoneFile)) File.Delete(BackupNoneFile);
    }

    // ------------------------------------------------------------------ права

    /// Работаем ли мы уже с правами администратора.
    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// Запустить себя с правами администратора для одной операции: apply-block | remove-block | restore.
    public static bool RunElevated(string command, out int exitCode)
    {
        exitCode = -1;
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;

            var psi = new ProcessStartInfo(exe, "--" + command)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            using var process = Process.Start(psi);
            if (process is null) return false;
            process.WaitForExit();
            exitCode = process.ExitCode;
            return true;
        }
        catch
        {
            // человек отказался от запроса прав — это не ошибка программы
            return false;
        }
    }

    // ------------------------------------------------------------------ операции для повышенного запуска

    /// Выполнить операцию в повышенном процессе. Возвращает код выхода: 0 — получилось.
    public static int RunElevatedCommand(string command)
    {
        try
        {
            switch (command)
            {
                case "apply-block":
                    WriteBlock(true);
                    return 0;
                case "remove-block":
                    WriteBlock(false);
                    return 0;
                case "restore":
                    Restore();
                    return 0;
                default:
                    return 2;
            }
        }
        catch (Exception e)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "elevated.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {command}: {e.Message}{Environment.NewLine}", Encoding.UTF8);
            }
            catch { }
            return 1;
        }
    }

    // ------------------------------------------------------------------ кто был впереди

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int count);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    /// Что было впереди в момент события: «Название окна» (процесс). Помогает понять, кто выключил.
    public static string ForegroundInfo()
    {
        try
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return "окно неизвестно";

            var sb = new System.Text.StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            var title = sb.ToString();

            GetWindowThreadProcessId(h, out var pid);
            var process = "?";
            try { process = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { }

            return string.IsNullOrWhiteSpace(title) ? $"«без названия» ({process}.exe)" : $"«{title}» ({process}.exe)";
        }
        catch
        {
            return "окно неизвестно";
        }
    }
}