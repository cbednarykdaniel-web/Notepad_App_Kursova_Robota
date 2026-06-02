using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Notepad.Models;

namespace Notepad.Services
{
    public class NoteService
    {
        private static readonly string NotesFolder = Path.Combine(AppContext.BaseDirectory, "Data", "Notes");
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public List<Note> LoadAll()
        {
            Directory.CreateDirectory(NotesFolder);

            return Directory
                .EnumerateFiles(NotesFolder, "*.json")
                .Select(LoadNote)
                .Where(note => note != null)
                .Cast<Note>()
                .ToList();
        }

        public void Save(Note note)
        {
            Directory.CreateDirectory(NotesFolder);
            var json = JsonSerializer.Serialize(note, JsonOptions);
            File.WriteAllText(GetNotePath(note.Id), json);
        }

        public void Delete(Note note)
        {
            var path = GetNotePath(note.Id);
            if (File.Exists(path))
                File.Delete(path);
        }

        private static Note? LoadNote(string path)
        {
            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<Note>(json);
            }
            catch
            {
                return null;
            }
        }

        private static string GetNotePath(Guid noteId) =>
            Path.Combine(NotesFolder, $"{noteId:N}.json");
    }
}
