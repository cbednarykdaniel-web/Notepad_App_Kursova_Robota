using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Notepad.Localization;
using Notepad.ViewModels;

namespace Notepad.Views
{
    public partial class MainWindow : Window
    {
        // Helpers to resolve named elements from XAML at runtime (avoids compile-time dependency on generated fields)
        private ListBox? NotesListControl => (ListBox?)FindName("NotesList");
        private ListBox? NoteLinkSuggestionListControl => (ListBox?)FindName("NoteLinkSuggestionList");
        private TextBox? NoteEditorControl => (TextBox?)FindName("NoteEditor");
        private MainViewModel ViewModel => (MainViewModel)DataContext;
        private bool _previewEventsHooked;
        private System.Windows.Threading.DispatcherTimer? _autoSaveTimer;
        private readonly System.Windows.Threading.DispatcherTimer _previewTimer = new()
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };

        public MainWindow()
        {
            InitializeComponent();
            DataContext = new MainViewModel();
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;
            ViewModel.ExportPdfRequested += ViewModel_ExportPdfRequested;
            Loaded += MainWindow_Loaded;
            SetupKeyboardShortcuts();
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await MarkdownPreview.EnsureCoreWebView2Async();
            HookPreviewEvents();
            NavigatePreview();
        }

        private void HookPreviewEvents()
        {
            if (_previewEventsHooked || MarkdownPreview.CoreWebView2 == null) return;
            MarkdownPreview.CoreWebView2.NavigationStarting += MarkdownPreview_NavigationStarting;
            _previewEventsHooked = true;
        }

        private void MarkdownPreview_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Uri) || e.Uri == "about:blank") return;

            if (ViewModel.SelectNoteByInternalUri(e.Uri))
            {
                e.Cancel = true;
                return;
            }

            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Scheme != "about" && uri.Scheme != "data")
            {
                e.Cancel = true;
                try
                {
                    Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, LocalizationManager.Get("OpenFile"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.MarkdownPreviewHtml))
                NavigatePreview();
        }

        private void NavigatePreview()
        {
            if (MarkdownPreview.CoreWebView2 == null) return;
            MarkdownPreview.NavigateToString(ViewModel.MarkdownPreviewHtml);
        }

        private async void ViewModel_ExportPdfRequested(object? sender, EventArgs e)
        {
            if (!ViewModel.HasSelectedNote) return;

            var dialog = new SaveFileDialog
            {
                Filter = "PDF files (*.pdf)|*.pdf",
                FileName = string.IsNullOrWhiteSpace(ViewModel.NoteTitle) ? "note.pdf" : $"{ViewModel.NoteTitle}.pdf",
                Title = LocalizationManager.Get("ExportPdf")
            };

            if (dialog.ShowDialog(this) != true) return;

            try
            {
                await MarkdownPreview.EnsureCoreWebView2Async();
                HookPreviewEvents();
                MarkdownPreview.NavigateToString(ViewModel.MarkdownPreviewHtml);
                await System.Threading.Tasks.Task.Delay(250);
                await MarkdownPreview.CoreWebView2.PrintToPdfAsync(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    string.Format(LocalizationManager.Get("ExportPdfFailed"), ex.Message),
                    LocalizationManager.Get("ExportPdf"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void SetupKeyboardShortcuts()
        {
            InputBindings.Add(new KeyBinding(ViewModel.SaveNoteCommand, new KeyGesture(Key.S, ModifierKeys.Control)));
            InputBindings.Add(new KeyBinding(ViewModel.NewNoteCommand, new KeyGesture(Key.N, ModifierKeys.Control)));
            InputBindings.Add(new KeyBinding(ViewModel.OpenFileCommand, new KeyGesture(Key.O, ModifierKeys.Control)));
            InputBindings.Add(new KeyBinding(ViewModel.ExportPdfCommand, new KeyGesture(Key.P, ModifierKeys.Control)));
            InputBindings.Add(new KeyBinding(ViewModel.UndoNoteCommand, new KeyGesture(Key.Z, ModifierKeys.Control)));
            InputBindings.Add(new KeyBinding(ViewModel.DeleteNoteCommand, new KeyGesture(Key.Delete, ModifierKeys.Control)));
            InputBindings.Add(new KeyBinding(new RelayKeyCommand(() => WrapSelection("**", "**", "bold")), new KeyGesture(Key.B, ModifierKeys.Control)));
            InputBindings.Add(new KeyBinding(new RelayKeyCommand(() => WrapSelection("*", "*", "italic")), new KeyGesture(Key.I, ModifierKeys.Control)));
            InputBindings.Add(new KeyBinding(new RelayKeyCommand(() => WrapSelection("<u>", "</u>", "underline")), new KeyGesture(Key.U, ModifierKeys.Control)));
        }

        private void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var notes = NotesListControl;
            if (ViewModel.HasSelectedNote && notes != null && notes.IsKeyboardFocusWithin)
                NoteEditor?.Focus();
        }

        private void NoteField_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            ViewModel.EnsureSelectedNote();
        }

        private void NoteField_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            ViewModel.EnsureSelectedNote();
        }

        private void EditableTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Handle common text box keyboard shortcuts (Ctrl+C/X/V/A)
            HandleTextBoxClipboardShortcuts(sender, e);
        }

        private void NoteField_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender == NoteEditor)
                UpdateLinkSuggestionsFromCaret();

            if (!ViewModel.HasSelectedNote) return;

            _autoSaveTimer?.Stop();
            _autoSaveTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            _autoSaveTimer.Tick += (s, args) =>
            {
                _autoSaveTimer.Stop();
                if (ViewModel.HasSelectedNote && ViewModel.SaveNoteCommand.CanExecute(null))
                    ViewModel.SaveNoteCommand.Execute(null);
            };
            _autoSaveTimer.Start();
        }

        private void NoteEditor_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!ViewModel.ShowNoteLinkSuggestions) return;

            if (e.Key == Key.Escape)
            {
                ViewModel.HideNoteLinkSuggestions();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Down)
            {
                var list = NoteLinkSuggestionListControl;
                list?.Focus();
                if (list != null && list.Items.Count > 0)
                    list.SelectedIndex = Math.Max(0, list.SelectedIndex);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Tab || e.Key == Key.Enter)
            {
                InsertSelectedNoteLink();
                e.Handled = true;
            }
        }


        private static void HandleTextBoxClipboardShortcuts(object sender, KeyEventArgs e)
        {
            if (sender is not TextBox textBox || Keyboard.Modifiers != ModifierKeys.Control) return;

            switch (e.Key)
            {
                case Key.C:
                    textBox.Copy();
                    e.Handled = true;
                    break;
                case Key.X:
                    textBox.Cut();
                    e.Handled = true;
                    break;
                case Key.V:
                    textBox.Paste();
                    e.Handled = true;
                    break;
                case Key.A:
                    textBox.SelectAll();
                    e.Handled = true;
                    break;
            }
        }
        private void NoteLinkSuggestionList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter || e.Key == Key.Tab)
            {
                InsertSelectedNoteLink();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                ViewModel.HideNoteLinkSuggestions();
                NoteEditor?.Focus();
                e.Handled = true;
            }
        }

        private void NoteLinkSuggestionList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            InsertSelectedNoteLink();
        }

        private void ColorButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string color })
                WrapSelection($"<span style=\"color:{color}\">", "</span>", "colored text");
        }

        private void MarkdownButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string action }) return;

            switch (action)
            {
                case "bold":
                    WrapSelection("**", "**", "bold");
                    break;
                case "italic":
                    WrapSelection("*", "*", "italic");
                    break;
                case "underline":
                    WrapSelection("<u>", "</u>", "underline");
                    break;
                case "strike":
                    WrapSelection("~~", "~~", "strikethrough");
                    break;
                case "h1":
                    ApplyLinePrefix("# ", true);
                    break;
                case "h2":
                    ApplyLinePrefix("## ", true);
                    break;
                case "h3":
                    ApplyLinePrefix("### ", true);
                    break;
                case "h4":
                    ApplyLinePrefix("#### ", true);
                    break;
                case "quote":
                    ApplyLinePrefix("> ", false);
                    break;
                case "ul":
                    ApplyLinePrefix("- ", false);
                    break;
                case "ol":
                    ApplyLinePrefix("1. ", false);
                    break;
                case "task":
                    ApplyLinePrefix("- [ ] ", false);
                    break;
                case "code":
                    WrapSelection("`", "`", "code");
                    break;
                case "codeblock":
                    WrapSelection("```\n", "\n```", "code");
                    break;
                case "link":
                    WrapSelection("[", "](https://)", "link");
                    break;
                case "image":
                    InsertAtCaret("![alt text](https://)");
                    break;
                case "rule":
                    InsertAtCaret("\n---\n");
                    break;
                case "table":
                    InsertAtCaret("\n| Column 1 | Column 2 |\n| --- | --- |\n| Text | Text |\n");
                    break;
            }
        }

        private void WrapSelection(string prefix, string suffix, string placeholder)
        {
            var editor = NoteEditorControl;
            if (editor == null) return;

            var start = editor.SelectionStart;
            var selected = editor.SelectionLength > 0 ? editor.SelectedText : placeholder;
            var replacement = prefix + selected + suffix;
            editor.Text = editor.Text.Remove(start, editor.SelectionLength).Insert(start, replacement);
            editor.SelectionStart = start + prefix.Length;
            editor.SelectionLength = selected.Length;
            editor.Focus();
        }

        private void InsertAtCaret(string text)
        {
            var editor = NoteEditorControl;
            if (editor == null) return;

            var start = editor.SelectionStart;
            editor.Text = editor.Text.Remove(start, editor.SelectionLength).Insert(start, text);
            editor.CaretIndex = start + text.Length;
            editor.Focus();
        }

        private void ApplyLinePrefix(string prefix, bool removeExistingHeading)
        {
            var editor = NoteEditorControl;
            if (editor == null) return;

            var text = editor.Text;
            var start = editor.SelectionStart;
            var end = start + editor.SelectionLength;
            var lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1));
            lineStart = lineStart < 0 ? 0 : lineStart + 1;

            var lineEnd = end >= text.Length ? text.Length : text.IndexOf('\n', end);
            if (lineEnd < 0) lineEnd = text.Length;

            var block = text.Substring(lineStart, lineEnd - lineStart);
            var lines = block.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd('\r');
                if (removeExistingHeading)
                    line = System.Text.RegularExpressions.Regex.Replace(line, @"^\s{0,3}#{1,6}\s+", string.Empty);
                lines[i] = prefix + line;
            }

            var replacement = string.Join("\n", lines);
            editor.Text = text.Remove(lineStart, lineEnd - lineStart).Insert(lineStart, replacement);
            editor.SelectionStart = lineStart;
            editor.SelectionLength = replacement.Length;
            editor.Focus();
        }

        private void UpdateLinkSuggestionsFromCaret()
        {
            if (TryGetLinkQuery(out var query, out _, out _, out _))
                ViewModel.UpdateNoteLinkSuggestions(query);
            else
                ViewModel.HideNoteLinkSuggestions();
        }

        private bool TryGetLinkQuery(out string query, out int destinationStart, out int destinationEnd, out bool isWiki)
        {
            query = string.Empty;
            destinationStart = -1;
            destinationEnd = -1;
            isWiki = false;

            var text = NoteEditor.Text;
            var caret = NoteEditor.CaretIndex;
            if (caret <= 0 || caret > text.Length) return false;

            // First: detect wiki-style links like [[query
            var openWiki = text.LastIndexOf("[[", caret - 1, StringComparison.Ordinal);
            if (openWiki >= 0)
            {
                // If there's a closing ]] after the openWiki but before caret, we're not in an open wiki link
                var closeWiki = text.IndexOf("]]", openWiki + 2, StringComparison.Ordinal);
                if (closeWiki < 0 || closeWiki >= caret)
                {
                    isWiki = true;
                    destinationStart = openWiki;
                    destinationEnd = caret;
                    var innerStart = openWiki + 2;
                    if (innerStart <= destinationEnd && innerStart <= text.Length)
                        query = text.Substring(innerStart, destinationEnd - innerStart);
                    else
                        query = string.Empty;

                    if (string.IsNullOrWhiteSpace(query)) return true;
                    if (query.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        query.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        query.StartsWith("note://", StringComparison.OrdinalIgnoreCase))
                        return false;
                    return true;
                }
            }

            // Fallback: existing markdown-style detection [text](query
            var openParen = text.LastIndexOf('(', caret - 1);
            if (openParen < 0) return false;

            var lastCloseParen = text.LastIndexOf(')', Math.Max(0, caret - 1));
            if (lastCloseParen > openParen) return false;

            var closeParen = text.IndexOf(')', openParen + 1);
            if (closeParen >= 0 && closeParen < caret) return false;

            var closeBracket = text.LastIndexOf(']', openParen);
            var openBracket = closeBracket >= 0 ? text.LastIndexOf('[', closeBracket) : -1;
            if (openBracket < 0 || closeBracket != openParen - 1) return false;

            destinationStart = openParen + 1;
            destinationEnd = caret;
            query = text.Substring(destinationStart, destinationEnd - destinationStart);

            if (query.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                query.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                query.StartsWith("note://", StringComparison.OrdinalIgnoreCase))
                return false;

            return !query.Contains(')');
        }

        private void InsertSelectedNoteLink()
        {
            var list = NoteLinkSuggestionListControl;
            if (list == null) return;
            var suggestion = list.SelectedItem as NoteLinkSuggestion;
            if (suggestion == null && list.Items.Count > 0)
                suggestion = list.Items[0] as NoteLinkSuggestion;
            if (suggestion == null) return;

            if (!TryGetLinkQuery(out _, out var start, out var end, out var isWiki)) return;

            var editor = NoteEditorControl;
            if (editor == null) return;

            var text = editor.Text;
            string insert;
            if (isWiki)
            {
                // Replace the opening [[ and the typed query with a markdown link that points to the internal note URI
                insert = $"[{suggestion.Title}]({suggestion.Uri})";
            }
            else
            {
                var suffix = end < text.Length && text[end] == ')' ? string.Empty : ")";
                insert = suggestion.Uri + suffix;
            }

            editor.Text = text.Remove(start, end - start).Insert(start, insert);
            editor.CaretIndex = start + insert.Length;
            editor.Focus();
            ViewModel.HideNoteLinkSuggestions();
        }
    }

    internal class RelayKeyCommand : ICommand
    {
        private readonly Action _action;
        public RelayKeyCommand(Action action) => _action = action;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => _action();
    }
}



