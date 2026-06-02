using System;
using System.IO;
using System.Text.Json;

namespace Notepad.Services
{
    public class UserSettings
    {
        public string Language { get; set; } = "en";
        public string Theme { get; set; } = "light";
        public Guid? LastNoteId { get; set; }
        public string SortField { get; set; } = "created";
        public string SortDirection { get; set; } = "desc";
    }

    public class UserSettingsService
    {
        private static readonly string SettingsFolder = Path.Combine(AppContext.BaseDirectory, "Data");
        private static readonly string SettingsPath = Path.Combine(SettingsFolder, "settings.json");
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public UserSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return new UserSettings();
                return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(SettingsPath)) ?? new UserSettings();
            }
            catch
            {
                return new UserSettings();
            }
        }

        public void Save(UserSettings settings)
        {
            Directory.CreateDirectory(SettingsFolder);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
    }
}
