using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace SmartTV.Services;

/// <summary>
/// Manages Windows startup registration (HKCU Run with --background),
/// lightweight System Tray icon (hidden in the ^ overflow tray), and RAM trimming.
/// </summary>
public sealed class TrayStartupService : IDisposable
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "SmartTV";

    private WinForms.NotifyIcon? _notifyIcon;
    private bool _disposed;

    public static void ApplyStartupRegistration(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key == null) return;

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppValueName, $"\"{exePath}\" --background", RegistryValueKind.String);
                }
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Best-effort registry update
        }
    }

    public void InitializeTrayIcon(Action onOpen, Action onExit)
    {
        if (_notifyIcon != null) return;

        Icon? appIcon = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
            {
                appIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
            }
        }
        catch { }

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Abrir SmartTV", null, (_, _) => onOpen());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Sair do SmartTV", null, (_, _) => onExit());

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = appIcon ?? SystemIcons.Application,
            Text = "SmartTV — Clique para abrir",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => onOpen();
        _notifyIcon.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left)
            {
                onOpen();
            }
        };
    }

    public static void TrimWorkingSet()
    {
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
            using var proc = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(proc.Handle, -1, -1);
        }
        catch
        {
            // Ignore
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
        }
        catch { }
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr proc, nint min, nint max);
}
