using System;
using System.IO;
using System.Text.Json;

namespace TwoMice
{
    sealed class Settings
    {
        public string SecondDevice { get; set; } = "";
        public int SpeedPercent { get; set; } = 100;
        public ClickMode Mode { get; set; } = ClickMode.Auto;

        public static string Folder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TwoMice");
        static string FilePath => Path.Combine(Folder, "settings.json");

        public static Settings Load()
        {
            try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
            catch (Exception) { return new Settings(); }
        }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
