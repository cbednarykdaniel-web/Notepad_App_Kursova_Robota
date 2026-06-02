using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Markdig;
using Microsoft.Win32;
using Notepad.Commands;
using Notepad.Localization;
using Notepad.Models;
using Notepad.Services;

namespace Notepad.ViewModels
{
    public class MainViewModel : BaseViewModel
    {
        private const long MaxOpenFileBytes = 100L * 1024 * 1024;
        private readonly NoteService _noteService = new();
        private readonly UserSettingsService _userSettingsService = new();
        private readonly UserSettings _settings;
        private readonly Stack<Note> _undoStack = new();
        private readonly MarkdownPipeline _markdownPipeline = new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .UseSoftlineBreakAsHardlineBreak()
            .Build();

        public ObservableCollection<Note> Notes { get; } = new();
        public ObservableCollection<Note> FilteredNotes { get; } = new();
        public ObservableCollection<NoteLinkSuggestion> NoteLinkSuggestions { get; } = new();
        public List<SortOption> SortFields { get; } = new()
        {
            new("created", "Created date"),
            new("title", "Alphabet")
        };
        public List<SortOption> SortDirections { get; } = new()
        {
            new("desc", "Descending"),
            new("asc", "Ascending")
        };

        private Note? _selectedNote;
        public Note? SelectedNote
        {
            get => _selectedNote;
            set
            {
                if (SetProperty(ref _selectedNote, value))
                    RefreshNoteProperties();
            }
        }

        public bool HasSelectedNote => _selectedNote != null;

        // Formatted properties for direct binding (no converters needed)

        private string _noteTitle = string.Empty;
        public string NoteTitle
        {
            get => _noteTitle;
            set
            {
                if (SetProperty(ref _noteTitle, value) && _selectedNote != null)
                {
                    _selectedNote.Title = value;
                    OnPropertyChanged(nameof(MarkdownPreviewHtml));
                    // Do NOT call RefreshFilteredNotes() here - it rebuilds the collection
                    // and resets SelectedItem, closing the note on every keystroke.
                    // The list item text updates automatically via the Note object reference.
                }
            }
        }

        private string _noteContent = string.Empty;
        public string NoteContent
        {
            get => _noteContent;
            set
            {
                if (SetProperty(ref _noteContent, value))
                {
                    if (_selectedNote != null) _selectedNote.Content = value;
                    OnPropertyChanged(nameof(MarkdownPreviewHtml));
                }
            }
        }

        private string _noteTags = string.Empty;
        public string NoteTags
        {
            get => _noteTags;
            set
            {
                if (SetProperty(ref _noteTags, value) && _selectedNote != null)
                {
                    _selectedNote.Tags = ParseTags(value);
                    if (!string.IsNullOrWhiteSpace(_searchText)) RefreshFilteredNotes();
                }
            }
        }
        private string _noteFontFamily = "Consolas";
        public string NoteFontFamily
        {
            get => _noteFontFamily;
            set
            {
                if (SetProperty(ref _noteFontFamily, value))
                {
                    if (_selectedNote != null) _selectedNote.FontFamily = value;
                    OnPropertyChanged(nameof(MarkdownPreviewHtml));
                }
            }
        }

        private double _noteFontSize = 14;
        public double NoteFontSize
        {
            get => _noteFontSize;
            set
            {
                if (SetProperty(ref _noteFontSize, value))
                {
                    if (_selectedNote != null) _selectedNote.FontSize = value;
                    OnPropertyChanged(nameof(MarkdownPreviewHtml));
                }
            }
        }

        private bool _showNoteLinkSuggestions;
        public bool ShowNoteLinkSuggestions
        {
            get => _showNoteLinkSuggestions;
            private set => SetProperty(ref _showNoteLinkSuggestions, value);
        }

        public string MarkdownPreviewHtml => BuildMarkdownPreviewHtml();

        // Search
        private string _searchText = string.Empty;
        public string SearchText
        {
            get => _searchText;
            set { if (SetProperty(ref _searchText, value)) RefreshFilteredNotes(); }
        }

        private SortOption? _selectedSortField;
        public SortOption? SelectedSortField
        {
            get => _selectedSortField;
            set
            {
                if (SetProperty(ref _selectedSortField, value) && value != null)
                {
                    _settings.SortField = value.Key;
                    SaveSettings();
                    RefreshFilteredNotes();
                }
            }
        }

        private SortOption? _selectedSortDirection;
        public SortOption? SelectedSortDirection
        {
            get => _selectedSortDirection;
            set
            {
                if (SetProperty(ref _selectedSortDirection, value) && value != null)
                {
                    _settings.SortDirection = value.Key;
                    SaveSettings();
                    RefreshFilteredNotes();
                }
            }
        }

        // Language / theme
        private string _currentLanguage = "en";
        public string CurrentLanguage
        {
            get => _currentLanguage;
            set
            {
                if (SetProperty(ref _currentLanguage, value))
                {
                    LocalizationManager.Instance.ApplyLanguage(value);
                    _settings.Language = value;
                    SaveSettings();
                    OnPropertyChanged(nameof(StatusText));
                }
            }
        }

        private string _currentTheme = "light";
        public string CurrentTheme
        {
            get => _currentTheme;
            set
            {
                var normalized = string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
                if (SetProperty(ref _currentTheme, normalized))
                {
                    ApplyTheme(normalized);
                    _settings.Theme = normalized;
                    SaveSettings();
                    OnPropertyChanged(nameof(MarkdownPreviewHtml));
                }
            }
        }

        public string StatusText
        {
            get
            {
                if (_selectedNote == null) return LocalizationManager.Get("NoNoteSelected");
                return $"{LocalizationManager.Get("Modified")}: {_selectedNote.ModifiedAt:g}   {LocalizationManager.Get("Created")}: {_selectedNote.CreatedAt:g}";
            }
        }

        // Font / color lists
        public List<string> FontFamilies { get; } = new()
        {
            "Times New Roman",
            "Consolas",
            "Segoe Print"
        };

        public List<double> FontSizes { get; } = new() { 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 28, 32, 36, 48, 72 };

        public List<ColorItem> TextColors { get; } = new()
        {
            new("#212121", "Black"),
            new("#1565C0", "Blue"),
            new("#B71C1C", "Red"),
            new("#1B5E20", "Green"),
            new("#F57F17", "Orange"),
            new("#4A148C", "Purple"),
            new("#00838F", "Teal"),
            new("#37474F", "Gray"),
        };

        // Commands
        public ICommand NewNoteCommand { get; }
        public ICommand OpenFileCommand { get; }
        public ICommand SaveNoteCommand { get; }
        public ICommand ExportMarkdownCommand { get; }
        public ICommand DeleteNoteCommand { get; }
        public ICommand UndoNoteCommand { get; }
        public ICommand ExportPdfCommand { get; }
        public ICommand ChangeLanguageCommand { get; }
        public ICommand ChangeThemeCommand { get; }
        public ICommand SetColorCommand { get; }

        public event EventHandler? ExportPdfRequested;

        public MainViewModel()
        {
            _settings = _userSettingsService.Load();
            NewNoteCommand    = new RelayCommand(NewNote);
            OpenFileCommand   = new RelayCommand(OpenFile);
            SaveNoteCommand   = new RelayCommand(SaveNote,   () => HasSelectedNote);
            ExportMarkdownCommand = new RelayCommand(ExportMarkdown, () => HasSelectedNote);
            DeleteNoteCommand = new RelayCommand(DeleteNote, () => HasSelectedNote);
            UndoNoteCommand   = new RelayCommand(UndoNote,   () => _undoStack.Count > 0);
            ExportPdfCommand  = new RelayCommand(() => ExportPdfRequested?.Invoke(this, EventArgs.Empty), () => HasSelectedNote);
            ChangeLanguageCommand = new RelayCommand<string>(lang => CurrentLanguage = lang ?? "en");
            ChangeThemeCommand = new RelayCommand<string>(theme => CurrentTheme = theme ?? "light");
            SetColorCommand       = new RelayCommand<string>(_ => { });
            _currentLanguage = string.IsNullOrWhiteSpace(_settings.Language) ? "en" : _settings.Language;
            _currentTheme = string.Equals(_settings.Theme, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
            _selectedSortField = SortFields.FirstOrDefault(option => option.Key == _settings.SortField) ?? SortFields[0];
            _selectedSortDirection = SortDirections.FirstOrDefault(option => option.Key == _settings.SortDirection) ?? SortDirections[0];
            LocalizationManager.Instance.ApplyLanguage(_currentLanguage);
            ApplyTheme(_currentTheme);
            LoadNotes();
        }

        private void ExportMarkdown()
        {
            if (_selectedNote == null) return;

            var dialog = new SaveFileDialog
            {
                Filter = "Markdown files (*.md)|*.md",
                FileName = string.IsNullOrWhiteSpace(_noteTitle) ? "note.md" : $"{_noteTitle}.md",
                Title = LocalizationManager.Get("ExportMarkdown")
            };

            if (dialog.ShowDialog() != true) return;

            try
            {
                var titleLine = string.IsNullOrWhiteSpace(_noteTitle) ? string.Empty : $"# {_noteTitle}\n\n";
                File.WriteAllText(dialog.FileName, titleLine + (_noteContent ?? string.Empty));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, LocalizationManager.Get("ExportMarkdown"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public void EnsureSelectedNote()
        {
            if (SelectedNote != null) return;
            NewNote();
        }

        public void UpdateNoteLinkSuggestions(string query)
        {
            NoteLinkSuggestions.Clear();

            var matches = Notes
                .Where(note => SelectedNote == null || note.Id != SelectedNote.Id)
                .Where(note => string.IsNullOrWhiteSpace(query) || note.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Select(note => new NoteLinkSuggestion(note.Id, string.IsNullOrWhiteSpace(note.Title) ? LocalizationManager.Get("UntitledNote") : note.Title));

            foreach (var match in QuickSort(matches, (left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Title, right.Title)).Take(8))
                NoteLinkSuggestions.Add(match);

            ShowNoteLinkSuggestions = NoteLinkSuggestions.Count > 0;
        }

        public void HideNoteLinkSuggestions()
        {
            ShowNoteLinkSuggestions = false;
            NoteLinkSuggestions.Clear();
        }

        public bool SelectNoteByInternalUri(string uri)
        {
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || parsed.Scheme != "note") return false;

            var idText = parsed.Host;
            if (string.IsNullOrWhiteSpace(idText) && parsed.Segments.Length > 0)
                idText = parsed.Segments.Last().Trim('/');

            if (!Guid.TryParse(idText, out var noteId)) return false;

            var note = Notes.FirstOrDefault(n => n.Id == noteId);
            if (note == null) return false;

            SelectedNote = note;
            return true;
        }

        private void LoadNotes()
        {
            var notes = _noteService.LoadAll();
            Notes.Clear();
            foreach (var n in notes) Notes.Add(n);
            RefreshFilteredNotes();
            SelectStartupNote();
        }

        private void RefreshFilteredNotes()
        {
            var selectedId = SelectedNote?.Id;
            FilteredNotes.Clear();
            var query = string.IsNullOrWhiteSpace(_searchText)
                ? Notes
                : Notes.Where(n =>
                    _searchText.StartsWith("#", StringComparison.Ordinal)
                        ? n.HasTagMatch(_searchText)
                        : n.Title.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                          n.Content.Contains(_searchText, StringComparison.OrdinalIgnoreCase));
            foreach (var n in SortNotes(query))
                FilteredNotes.Add(n);

            if (selectedId.HasValue && FilteredNotes.All(n => n.Id != selectedId.Value))
                SelectedNote = FilteredNotes.FirstOrDefault();
        }

        private IEnumerable<Note> SortNotes(IEnumerable<Note> notes)
        {
            return QuickSort(notes, CompareNotes);
        }

        private int CompareNotes(Note left, Note right)
        {
            var result = SelectedSortField?.Key == "title"
                ? StringComparer.CurrentCultureIgnoreCase.Compare(left.Title, right.Title)
                : left.CreatedAt.CompareTo(right.CreatedAt);

            if (result == 0)
                result = left.Id.CompareTo(right.Id);

            return SelectedSortDirection?.Key == "asc" ? result : -result;
        }

        private static List<T> QuickSort<T>(IEnumerable<T> items, Comparison<T> comparison)
        {
            var list = items.ToList();
            QuickSort(list, 0, list.Count - 1, comparison);
            return list;
        }

        private static void QuickSort<T>(List<T> list, int left, int right, Comparison<T> comparison)
        {
            if (left >= right) return;

            var pivotIndex = Partition(list, left, right, comparison);
            QuickSort(list, left, pivotIndex - 1, comparison);
            QuickSort(list, pivotIndex + 1, right, comparison);
        }

        private static int Partition<T>(List<T> list, int left, int right, Comparison<T> comparison)
        {
            var pivot = list[right];
            var storeIndex = left;

            for (var i = left; i < right; i++)
            {
                if (comparison(list[i], pivot) > 0) continue;

                (list[storeIndex], list[i]) = (list[i], list[storeIndex]);
                storeIndex++;
            }

            (list[storeIndex], list[right]) = (list[right], list[storeIndex]);
            return storeIndex;
        }

        private void SelectStartupNote()
        {
            if (Notes.Count == 0)
            {
                NewNote();
                return;
            }

            var lastNote = _settings.LastNoteId.HasValue
                ? Notes.FirstOrDefault(note => note.Id == _settings.LastNoteId.Value)
                : null;

            SelectedNote = lastNote ?? SortNotes(Notes).FirstOrDefault();
        }

        private void RefreshNoteProperties()
        {
            var n = _selectedNote;
            _noteTitle      = n?.Title      ?? string.Empty;
            _noteContent    = n?.Content    ?? string.Empty;
            _noteTags      = n == null ? string.Empty : string.Join(" ", n.Tags.Select(tag => $"#{tag}"));
            _noteFontFamily = n?.FontFamily ?? "Consolas";
            _noteFontSize   = n?.FontSize   ?? 14;

            OnPropertyChanged(nameof(HasSelectedNote));
            OnPropertyChanged(nameof(NoteTitle));
            OnPropertyChanged(nameof(NoteContent));
            OnPropertyChanged(nameof(NoteTags));
            OnPropertyChanged(nameof(NoteFontFamily));
            OnPropertyChanged(nameof(NoteFontSize));
            OnPropertyChanged(nameof(MarkdownPreviewHtml));
            OnPropertyChanged(nameof(StatusText));
        }

        private void NewNote()
        {
            var note = new Note { Title = LocalizationManager.Get("UntitledNote") };
            Notes.Add(note);
            RefreshFilteredNotes();
            SelectedNote = note;
            _noteService.Save(note);
            SaveLastNote(note);
        }

        private void OpenFile()
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Markdown and text files (*.md;*.markdown;*.txt)|*.md;*.markdown;*.txt|All files (*.*)|*.*",
                Title = LocalizationManager.Get("OpenFile")
            };

            if (dialog.ShowDialog() != true) return;

            var fileInfo = new FileInfo(dialog.FileName);
            if (fileInfo.Length > MaxOpenFileBytes)
            {
                MessageBox.Show(
                    string.Format(LocalizationManager.Get("FileTooLarge"), MaxOpenFileBytes / 1024 / 1024),
                    LocalizationManager.Get("FileTooLargeTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            string content;
            try
            {
                content = File.ReadAllText(dialog.FileName);
            }
            catch (System.IO.FileNotFoundException)
            {
                var res = MessageBox.Show(LocalizationManager.Get("FileNotFoundCreateNote"), LocalizationManager.Get("OpenFile"), MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (res != MessageBoxResult.Yes) return;
                content = string.Empty;
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(LocalizationManager.Get("OpenFileFailed"), ex.Message), LocalizationManager.Get("OpenFile"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var note = new Note
            {
                Title = Path.GetFileNameWithoutExtension(dialog.FileName),
                Content = content,
                ModifiedAt = DateTime.Now
            };

            Notes.Add(note);
            RefreshFilteredNotes();
            SelectedNote = note;
            _noteService.Save(note);
            SaveLastNote(note);
        }

        private void SaveNote()
        {
            if (_selectedNote == null) return;
            _undoStack.Push(_selectedNote.Clone());
            _selectedNote.ModifiedAt = DateTime.Now;
            OnPropertyChanged(nameof(StatusText));
            try
            {
                _noteService.Save(_selectedNote);
                SaveLastNote(_selectedNote);
            }
            catch (Exception ex)
            {
                // If saving to internal storage fails (file removed or inaccessible), offer to save a copy
                var result = MessageBox.Show(LocalizationManager.Get("SaveFailedAskSaveCopy"), LocalizationManager.Get("SaveNote"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (result == MessageBoxResult.Yes)
                {
                    var sfd = new SaveFileDialog
                    {
                        Filter = "Markdown files (*.md)|*.md|Text files (*.txt)|*.txt|All files (*.*)|*.*",
                        FileName = string.IsNullOrWhiteSpace(_noteTitle) ? "note.md" : $"{_noteTitle}.md",
                        Title = LocalizationManager.Get("SaveNoteAs")
                    };
                    if (sfd.ShowDialog() == true)
                    {
                        try
                        {
                            var titleLine = string.IsNullOrWhiteSpace(_noteTitle) ? string.Empty : $"# {_noteTitle}\n\n";
                            File.WriteAllText(sfd.FileName, titleLine + (_noteContent ?? string.Empty));
                        }
                        catch (Exception ex2)
                        {
                            MessageBox.Show(ex2.Message, LocalizationManager.Get("SaveNoteAs"), MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    }
                }
                else
                {
                    MessageBox.Show(string.Format(LocalizationManager.Get("SaveFailed"), ex.Message), LocalizationManager.Get("SaveNote"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void DeleteNote()
        {
            if (_selectedNote == null) return;
            var result = MessageBox.Show(
                LocalizationManager.Get("ConfirmDelete"),
                LocalizationManager.Get("ConfirmDeleteTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;
            var noteToDelete = _selectedNote;
            Notes.Remove(noteToDelete);
            RefreshFilteredNotes();
            _noteService.Delete(noteToDelete);
            SelectedNote = FilteredNotes.FirstOrDefault();
            _settings.LastNoteId = SelectedNote?.Id;
            SaveSettings();
        }

        private void UndoNote()
        {
            if (_undoStack.Count == 0) return;
            var result = MessageBox.Show(
                LocalizationManager.Get("ConfirmUndo"),
                LocalizationManager.Get("ConfirmUndoTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;

            var prev = _undoStack.Pop();
            var existing = Notes.FirstOrDefault(n => n.Id == prev.Id);
            if (existing == null) return;
            var idx = Notes.IndexOf(existing);
            Notes[idx] = prev;
            RefreshFilteredNotes();
            if (SelectedNote?.Id == prev.Id) SelectedNote = prev;
            _noteService.Save(prev);
            SaveLastNote(prev);
        }

        private static List<string> ParseTags(string tags) =>
            Regex.Matches(tags, @"(?<!\S)#([A-Za-zА-Яа-яІіЇїЄєҐґ0-9_-]+)")
                .Select(match => match.Groups[1].Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        public void ApplyTextFormat(int start, int length, Action<TextFormatSegment> apply)
        {
            if (_selectedNote == null || length <= 0) return;

            _selectedNote.FormatSegments.Add(CreateSegment(start, length, apply));
            OnPropertyChanged(nameof(MarkdownPreviewHtml));
        }

        public void ApplyLinkFormat(int start, int length, string link)
        {
            if (_selectedNote == null || length <= 0 || string.IsNullOrWhiteSpace(link)) return;

            _selectedNote.FormatSegments.Add(CreateSegment(start, length, segment => segment.Link = link));
            OnPropertyChanged(nameof(MarkdownPreviewHtml));
        }

        private static TextFormatSegment CreateSegment(int start, int length, Action<TextFormatSegment> apply)
        {
            var segment = new TextFormatSegment { Start = start, Length = length };
            apply(segment);
            return segment;
        }

        private void SaveSettings()
        {
            try { _userSettingsService.Save(_settings); }
            catch { }
        }

        private void SaveLastNote(Note note)
        {
            _settings.LastNoteId = note.Id;
            SaveSettings();
        }

        private static void ApplyTheme(string theme)
        {
            if (Application.Current == null) return;

            var dark = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase);
            SetBrush("BackgroundBrush", dark ? "#111827" : "#F5F7FA");
            SetBrush("SidebarBrush", dark ? "#1F2937" : "#FFFFFF");
            SetBrush("SurfaceBrush", dark ? "#1F2937" : "#FFFFFF");
            SetBrush("ToolbarBrush", dark ? "#172033" : "#FAFBFC");
            SetBrush("BorderBrush", dark ? "#374151" : "#E0E4EA");
            SetBrush("TextPrimaryBrush", dark ? "#F9FAFB" : "#1A1A2E");
            SetBrush("TextSecondaryBrush", dark ? "#CBD5E1" : "#6B7280");
            SetBrush("SelectedBrush", dark ? "#1E3A5F" : "#EBF4FE");
        }

        private static void SetBrush(string key, string color)
        {
            Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        }

        private string BuildMarkdownPreviewHtml()
        {
            var body = Markdown.ToHtml(BuildFormattedMarkdown(_noteContent ?? string.Empty), _markdownPipeline);
            var title = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(_noteTitle) ? LocalizationManager.Get("UntitledNote") : _noteTitle);
            var fontFamily = WebUtility.HtmlEncode(_noteFontFamily);
            var isDark = string.Equals(_currentTheme, "dark", StringComparison.OrdinalIgnoreCase);
            var colorScheme = isDark ? "dark" : "light";
            var bodyTextColor = isDark ? "#F9FAFB" : "#212121";
            var bodyBackground = isDark ? "#111827" : "#ffffff";
            var codeBackground = isDark ? "#1F2937" : "#f5f7fa";
            var codeBorder = isDark ? "#374151" : "#e0e4ea";
            var quoteBorder = isDark ? "#4B5563" : "#d9e2ec";
            var quoteColor = isDark ? "#CBD5E1" : "#4b5563";
            var tableBorder = isDark ? "#4B5563" : "#d8dee6";
            var linkColor = isDark ? "#93C5FD" : "#1565c0";

            return $$"""
<!doctype html>
<html>
<head>
<meta charset="utf-8">
<style>
:root { color-scheme: {{colorScheme}}; }
body {
    margin: 0;
    padding: 24px;
    color: {{bodyTextColor}};
    background: {{bodyBackground}};
    font-family: '{{fontFamily}}', 'Segoe UI', sans-serif;
    font-size: {{_noteFontSize.ToString(System.Globalization.CultureInfo.InvariantCulture)}}px;
    line-height: 1.6;
}
h1:first-child { margin-top: 0; }
pre, code { font-family: Consolas, 'Cascadia Mono', monospace; }
pre { background: {{codeBackground}}; border: 1px solid {{codeBorder}}; border-radius: 6px; padding: 12px; overflow-x: auto; }
code { background: {{codeBackground}}; border-radius: 4px; padding: 0.1em 0.3em; }
blockquote { margin-left: 0; padding-left: 16px; border-left: 4px solid {{quoteBorder}}; color: {{quoteColor}}; }
table { border-collapse: collapse; width: 100%; }
th, td { border: 1px solid {{tableBorder}}; padding: 6px 8px; }
a { color: {{linkColor}}; }
img { max-width: 100%; }
</style>
</head>
<body>
<h1>{{title}}</h1>
{{body}}
</body>
</html>
""";
        }

        private string BuildFormattedMarkdown(string content)
        {
            if (_selectedNote == null || _selectedNote.FormatSegments.Count == 0) return content;

            var builder = new StringBuilder(content);
            var segments = QuickSort(
                _selectedNote.FormatSegments.Where(segment => segment.Start >= 0 && segment.Length > 0 && segment.Start + segment.Length <= builder.Length),
                (left, right) => right.Start.CompareTo(left.Start));

            foreach (var segment in segments)
            {
                var selected = WebUtility.HtmlEncode(builder.ToString(segment.Start, segment.Length));
                var formatted = selected;

                if (!string.IsNullOrWhiteSpace(segment.TextColor))
                    formatted = $"<span style=\"color:{WebUtility.HtmlEncode(segment.TextColor)}\">{formatted}</span>";
                if (segment.IsUnderline)
                    formatted = $"<u>{formatted}</u>";
                if (segment.IsItalic)
                    formatted = $"<em>{formatted}</em>";
                if (segment.IsBold)
                    formatted = $"<strong>{formatted}</strong>";
                if (segment.IsHeading)
                    formatted = $"<span style=\"font-size:1.35em;font-weight:700\">{formatted}</span>";
                if (!string.IsNullOrWhiteSpace(segment.Link))
                    formatted = $"<a href=\"{WebUtility.HtmlEncode(segment.Link)}\">{formatted}</a>";

                builder.Remove(segment.Start, segment.Length);
                builder.Insert(segment.Start, formatted);
            }

            return builder.ToString();
        }
    }

    public record NoteLinkSuggestion(Guid NoteId, string Title)
    {
        public string Uri => $"note://{NoteId}";
    }

    public record SortOption(string Key, string Name)
    {
        public override string ToString() => Name;
    }

    public record ColorItem(string Hex, string Name)
    {
        public SolidColorBrush Brush
        {
            get
            {
                try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(Hex)); }
                catch { return new SolidColorBrush(Colors.Black); }
            }
        }
    }

    public class RelayCommand<T> : ICommand
    {
        private readonly Action<T?> _execute;
        private readonly Func<T?, bool>? _canExecute;
        public RelayCommand(Action<T?> execute, Func<T?, bool>? canExecute = null)
        { _execute = execute; _canExecute = canExecute; }
        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }
        public bool CanExecute(object? parameter) => _canExecute == null || _canExecute((T?)parameter);
        public void Execute(object? parameter) => _execute((T?)parameter);
    }
}






