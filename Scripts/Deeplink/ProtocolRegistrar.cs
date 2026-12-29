using System;
using System.IO;
using Godot;
using Microsoft.Win32;

namespace Noobietoria.Deeplink;

/// <summary>
/// Đăng ký noobietoria:// cho người dùng hiện tại (không cần quyền admin).
/// macOS, Android, iOS phải khai báo scheme lúc export, không đăng ký được khi đang chạy.
/// </summary>
public static class ProtocolRegistrar
{
    public static void Register()
    {
        try
        {
            var exe = OS.GetExecutablePath();
            // Chạy từ editor thì exe là Godot nên phải kèm đường dẫn project.
            var project = OS.HasFeature("editor") ? $" --path \"{ProjectSettings.GlobalizePath("res://").TrimEnd('/')}\"" : "";

            if (OperatingSystem.IsWindows()) RegisterWindows(exe, project);
            else if (OperatingSystem.IsLinux() && !OS.HasFeature("android")) RegisterLinux(exe, project);
        }
        catch (Exception e)
        {
            GD.PushWarning($"Không đăng ký được deeplink: {e.Message}");
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RegisterWindows(string exe, string project)
    {
        using var root = Registry.CurrentUser.CreateSubKey(@"Software\Classes\noobietoria");
        root.SetValue("", "URL:Noobietoria");
        root.SetValue("URL Protocol", "");
        using var command = root.CreateSubKey(@"shell\open\command");
        // "++" để Godot coi link là tham số người dùng, không phải tham số engine.
        command.SetValue("", $"\"{exe.Replace('/', '\\')}\"{project} ++ \"%1\"");
    }

    private static void RegisterLinux(string exe, string project)
    {
        var dir = Path.Combine(OS.GetDataDir(), "applications");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "noobietoria-url.desktop");
        var content = "[Desktop Entry]\nType=Application\nName=Noobietoria\nNoDisplay=true\n" +
                      $"Exec=\"{exe}\"{project} ++ %u\nMimeType=x-scheme-handler/noobietoria;\n";
        if (File.Exists(file) && File.ReadAllText(file) == content) return;
        File.WriteAllText(file, content);
        OS.CreateProcess("xdg-mime", new[] { "default", "noobietoria-url.desktop", "x-scheme-handler/noobietoria" });
    }
}
