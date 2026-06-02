using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

/*
## 
 * */


namespace Notepad.Models
{
    public class Note : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Guid Id { get; set; } = Guid.NewGuid();

        private string _title = string.Empty;
        public string Title
        {
            get => _title;
            set { if (_title != value) { _title = value; OnPropertyChanged(); } }
        }

        private string _content = string.Empty;
        public string Content
        {
            get => _content;
            set { if (_content != value) { _content = value; OnPropertyChanged(); } }
        }

        private List<string> _tags = new();
        public List<string> Tags
        {
            get => _tags;
            set
            {
                _tags = value ?? new List<string>();
                OnPropertyChanged();
                OnPropertyChanged(nameof(TagsDisplay));
            }
        }

        [JsonIgnore]
        public string TagsDisplay => Tags.Count == 0 ? string.Empty : "#" + string.Join("  #", Tags);

        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime ModifiedAt { get; set; } = DateTime.Now;

        public string FontFamily { get; set; } = "Consolas";
        public double FontSize { get; set; } = 14;
        public List<TextFormatSegment> FormatSegments { get; set; } = new();

        public bool HasTagMatch(string searchText) =>
            searchText.StartsWith("#", StringComparison.Ordinal) &&
            Tags.Any(tag => tag.Contains(searchText.TrimStart('#'), StringComparison.OrdinalIgnoreCase));

        public Note Clone() => new Note
        {
            Id = Id,
            Title = Title,
            Content = Content,
            Tags = Tags.ToList(),
            CreatedAt = CreatedAt,
            ModifiedAt = ModifiedAt,
            FontFamily = FontFamily,
            FontSize = FontSize,
            FormatSegments = FormatSegments.Select(segment => segment.Clone()).ToList()
        };
    }

    public class TextFormatSegment
    {
        public int Start { get; set; }
        public int Length { get; set; }
        public bool IsBold { get; set; }
        public bool IsItalic { get; set; }
        public bool IsUnderline { get; set; }
        public bool IsHeading { get; set; }
        public string? TextColor { get; set; }
        public string? Link { get; set; }

        public TextFormatSegment Clone() => new()
        {
            Start = Start,
            Length = Length,
            IsBold = IsBold,
            IsItalic = IsItalic,
            IsUnderline = IsUnderline,
            IsHeading = IsHeading,
            TextColor = TextColor,
            Link = Link
        };
    }
}

