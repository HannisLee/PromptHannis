using Microsoft.Win32;
using System;
using System.IO;

namespace PromptHannis;

// This preference belongs to the local Windows account, never to an exported profile.
internal sealed class LoginStartup(string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    internal const string Argument = "--startup";
    private const string Name = "PromptHannis";
    private static string Command => $"\"{Environment.ProcessPath ?? throw new IOException()}\" {Argument}";

    internal enum Registration { Off, Current, Other }

    internal Registration Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        var value = key?.GetValue(Name);
        if (value == null) return Registration.Off;
        return string.Equals(value as string, Command, StringComparison.OrdinalIgnoreCase)
            ? Registration.Current : Registration.Other;
    }

    internal void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        if (enabled)
        {
            if (Command.Length > 260) throw new PathTooLongException();
            key.SetValue(Name, Command, RegistryValueKind.String);
        }
        else if (Read() == Registration.Current) key.DeleteValue(Name, false);
    }
}
