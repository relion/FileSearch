using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace FileSearch
{
    /// <summary>
    /// Adds/removes "Search via FileSearch" in Explorer's right-click menu.
    /// Written under HKEY_CURRENT_USER, so no administrator rights are needed
    /// and it affects only the current Windows user.
    /// </summary>
    public static class ExplorerMenu
    {
        const string VerbName = "FileSearch";
        public const string MenuText = "Search via FileSearch";

        // (key under HKCU\Software\Classes, placeholder Explorer passes for the folder)
        static readonly (string Key, string Arg)[] Targets =
        {
            (@"Software\Classes\Directory\shell\" + VerbName, "%1"),            // right-click on a folder
            (@"Software\Classes\Directory\Background\shell\" + VerbName, "%V"), // right-click inside a folder
            (@"Software\Classes\Drive\shell\" + VerbName, "%1"),                // right-click on a drive
        };

        public static string ExePath => Process.GetCurrentProcess().MainModule.FileName;

        static string CommandFor(string arg) => $"\"{ExePath}\" \"{arg}\"";

        public static void Register()
        {
            foreach (var (key, arg) in Targets)
            {
                using var k = Registry.CurrentUser.CreateSubKey(key);
                k.SetValue("", MenuText);
                k.SetValue("Icon", $"\"{ExePath}\",0");
                using var cmd = k.CreateSubKey("command");
                cmd.SetValue("", CommandFor(arg));
            }
        }

        public static void Unregister()
        {
            foreach (var (key, _) in Targets)
                Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }

        /// <summary>True when every entry exists and points at this exe.</summary>
        public static bool IsRegistered()
        {
            foreach (var (key, arg) in Targets)
            {
                using var cmd = Registry.CurrentUser.OpenSubKey(key + @"\command");
                if (!string.Equals(cmd?.GetValue("") as string, CommandFor(arg), StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        /// <summary>Brings the registry in line with the setting (also fixes the path if the exe was moved).</summary>
        public static void Sync(bool enabled)
        {
            try
            {
                if (enabled) { if (!IsRegistered()) Register(); }
                else Unregister();
            }
            catch { /* registry blocked by policy: ignore */ }
        }
    }
}
