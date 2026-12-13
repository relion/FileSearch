using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace FileSearch
{
    /// <summary>User settings, saved as JSON in %APPDATA%\FileSearch\settings.json.</summary>
    public class AppSettings
    {
        public List<string> NameHistory { get; set; } = new List<string>();
        public List<string> TextHistory { get; set; } = new List<string>();
        public List<string> LookHistory { get; set; } = new List<string>();
        public string LastLookIn { get; set; } = "";

        public bool UseExclude { get; set; } = true;
        public string ExcludeText { get; set; } = "node_modules\r\n.git";

        public string[] CustomTypes { get; set; } = { "", "", "", "" };

        public bool ExplorerContextMenu { get; set; }

        public string ViewMode { get; set; } = "Details";
        public bool ShowToolbar { get; set; } = true;
        public bool ShowStatusBar { get; set; } = true;

        public bool SearchSubfolders { get; set; } = true;
        public bool SearchHidden { get; set; }
        public bool SearchSystem { get; set; }
        public bool CaseSensitive { get; set; }
        public bool UseRegex { get; set; }
        public bool SearchDocuments { get; set; } = true;

        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public bool Maximized { get; set; }

        public static string FolderPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FileSearch");

        static string FilePath => Path.Combine(FolderPath, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                    if (s != null)
                    {
                        if (s.CustomTypes == null || s.CustomTypes.Length != 4) s.CustomTypes = new[] { "", "", "", "" };
                        return s;
                    }
                }
            }
            catch { /* corrupt settings: fall back to defaults */ }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(FolderPath);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* not critical */ }
        }
    }
}
