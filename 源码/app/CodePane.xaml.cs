using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using System.IO;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using ICSharpCode.AvalonEdit.Rendering;

namespace Echo;

public partial class CodePane : UserControl
{
    sealed record Candidate(string Key, string Label);
    private Candidate[] hints = [new("volume","音量"), new("pitch","音调"), new("type","事件类型"), new("vsnd_files_track_01","音频文件"), new("mixgroup","混音组"), new("base","基础事件"), new("distance_volume_mapping_curve","距离衰减曲线")];
    private int start, end;
    public string Text { get => Editor.Text; set { Hide(); Editor.Text = value ?? ""; } }
    public event EventHandler? Changed;
    public event EventHandler? TextChanged;
    public bool IsReadOnly { get => Editor.IsReadOnly; set => Editor.IsReadOnly = value; }
    public bool IsCompletionOpen => MenuBox.Visibility == Visibility.Visible;
    public int CaretOffset { get => Editor.CaretOffset; set => Editor.CaretOffset = Math.Clamp(value, 0, Editor.Document.TextLength); }
    public CodePane()
    {
        InitializeComponent();
        using var reader = XmlReader.Create(new StringReader(Syntax));
        Editor.SyntaxHighlighting = HighlightingLoader.Load(reader, HighlightingManager.Instance);
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.IndentationSize = 4;
        Editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromRgb(30,35,37));
        Editor.TextArea.TextView.CurrentLineBorder = null;
        Editor.TextArea.Caret.CaretBrush = Brushes.White;
        Editor.TextArea.SelectionBrush = new SolidColorBrush(Color.FromArgb(140,36,119,103));
        Editor.TextArea.SelectionBorder = null;
        Editor.TextChanged += (_, _) => { Hide(); Changed?.Invoke(this, EventArgs.Empty); TextChanged?.Invoke(this, EventArgs.Empty); };
        Editor.TextArea.TextEntered += (_, e) => { if(e.Text.Length > 0 && IsWord(e.Text[^1])) Complete(); };
        Editor.PreviewKeyDown += KeyPressed;
        Editor.PreviewMouseDown += (_, _) => Hide();
        Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => Hide();
        Editor.LostKeyboardFocus += (_, _) => Hide();
        Host.SizeChanged += (_, _) => Hide();
        Unloaded += (_, _) => Hide();
    }
    public void SetHints(IEnumerable<(string Key,string Label)> items)
    {
        Hide();
        hints = items.Where(i => i.Key.Length > 0 && i.Key.All(IsWord)).DistinctBy(i => i.Key, StringComparer.OrdinalIgnoreCase).Select(i => new Candidate(i.Key, i.Label)).ToArray();
    }
    public void SetHints(IEnumerable<KeyValuePair<string,string>> items) => SetHints(items.Select(i => (i.Key,i.Value)));
    public void SetCompletions(IEnumerable<(string Key,string Label)> items) => SetHints(items);
    public void SetSuggestions(IEnumerable<(string Key,string Label)> items) => SetHints(items);
    public void SetText(string text) => Text = text;
    public void FocusEditor() => Editor.TextArea.Focus();
    public void GoTo(int line, int column=1)
    {
        Hide();
        var target = Editor.Document.GetLineByNumber(Math.Clamp(line,1,Editor.LineCount));
        CaretOffset = target.Offset + Math.Clamp(column - 1, 0, target.Length);
        Editor.ScrollToLine(target.LineNumber);
        Editor.TextArea.Caret.BringCaretToView();
    }
    public void JumpTo(int line) => GoTo(line);
    public void Hide() => MenuBox.Visibility = Visibility.Collapsed;
    static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
    public void Complete(bool force=false)
    {
        Hide();
        if (IsReadOnly || Editor.SelectionLength>0 || hints.Length == 0) return;
        var doc = Editor.Document;
        var line = doc.GetLineByOffset(CaretOffset);
        var text = doc.GetText(line);
        int caret = CaretOffset - line.Offset, first = caret, last = caret;
        while(first>0 && IsWord(text[first-1])) --first;
        while(last<text.Length && IsWord(text[last])) ++last;
        string query = text[first..caret];
        if(!force && query.Length == 0) return;
        var leading = text[..first].TrimEnd();
        bool quoted = leading.EndsWith('"');
        if (quoted) leading = leading[..^1].TrimEnd();
        if(leading.Length > 0 && !leading.EndsWith('{') && !leading.EndsWith(',')) return;
        var scanner = Editor.TextArea.TextView.Services.GetService(typeof(IHighlighter)) as IHighlighter;
        if (scanner != null && scanner.GetColorStack(line.LineNumber-1).Any()) return;
        var matches = hints.Where(h => h.Key.Contains(query,StringComparison.OrdinalIgnoreCase) || h.Label.Contains(query,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(h=>h.Key.StartsWith(query,StringComparison.OrdinalIgnoreCase)).ThenBy(h=>h.Key.Length).ToArray();
        if(matches.Length == 0 || (matches.Length == 1 && !force && matches[0].Key == query)) return;
        start = line.Offset + first;
        end = line.Offset + last;
        OptionsList.ItemsSource = matches;
        OptionsList.SelectedIndex = 0;
        OptionsList.ScrollIntoView(matches[0]);
        var view = Editor.TextArea.TextView;
        if (Host.ActualWidth > 0 && view.IsArrangeValid)
        {
            var point = view.GetVisualPosition(Editor.TextArea.Caret.Position, VisualYPosition.LineBottom) - view.ScrollOffset;
            point = view.TranslatePoint(point, Host);
            double above = point.Y - view.DefaultLineHeight - 3, below = Host.ActualHeight - point.Y - 3;
            double height = Math.Min(216, 12 + matches.Length * 29);
            bool up = below < height && above > below;
            MenuBox.Width = Math.Clamp(Host.ActualWidth - 10,1,395);
            MenuBox.MaxHeight = Math.Clamp(up ? above : below,1,height);
            Canvas.SetLeft(MenuBox,Math.Clamp(point.X - 15,0,Host.ActualWidth - MenuBox.Width));
            Canvas.SetTop(MenuBox,up ? above - MenuBox.MaxHeight : point.Y + 3);
        }
        MenuBox.Visibility = Visibility.Visible;
    }
    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if(e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control) { Complete(true); e.Handled = true; return; }
        if(!IsCompletionOpen) return;
        switch(e.Key)
        {
            case Key.Up: case Key.Down:
                int n = OptionsList.Items.Count;
                OptionsList.SelectedIndex = (OptionsList.SelectedIndex + n + (e.Key == Key.Up ? -1 : 1)) % n;
                OptionsList.ScrollIntoView(OptionsList.SelectedItem);
                break;
            case Key.Enter: case Key.Tab: Commit(); break;
            case Key.Escape: Hide(); break;
            default: Hide(); return;
        }
        e.Handled = true;
    }
    private void PickOption(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(OptionsList, e.OriginalSource as DependencyObject) is not ListBoxItem row) return;
        OptionsList.SelectedItem = row.Content;
        Commit();
        e.Handled = true;
    }
    internal void Commit()
    {
        if(!IsCompletionOpen || IsReadOnly || OptionsList.SelectedItem is not Candidate item) return;
        Hide();
        var doc = Editor.Document;
        bool quoted = start > 0 && doc.GetCharAt(start-1) == '"';
        string close = quoted && (end == doc.TextLength || doc.GetCharAt(end) != '"') ? "\"" : "";
        string replacement = item.Key + close;
        doc.Replace(start, end-start, replacement);
        CaretOffset = start + replacement.Length;
    }
    private const string Syntax = """
    <SyntaxDefinition name="KV3" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
        <Color name="Comment" foreground="#879892" />
        <Color name="String" foreground="#EFC18F" />
        <Color name="Key" foreground="#83DFC1" />
        <Color name="Boolean" foreground="#C4A7FF" />
        <Color name="Number" foreground="#91CCFE" />
        <Color name="Delimiter" foreground="#B5BCC2" />
        <RuleSet>
            <Span color="Comment" begin="&lt;!--" end="--&gt;" multiline="true" />
            <Span color="Comment" begin="/\*" end="\*/" multiline="true" />
            <Span color="Comment" begin="//" />
            <Rule color="Key">"(?:[^"\\]|\\.)*"(?=\s*=)</Rule>
            <Span color="String" begin="&quot;&quot;&quot;" end="&quot;&quot;&quot;" multiline="true" />
            <Span color="String" begin="&quot;" end="&quot;"><RuleSet><Rule>\\.</Rule></RuleSet></Span>
            <Rule color="Key">[\w.]+(?=\s*=)</Rule>
            <Keywords color="Boolean"><Word>true</Word><Word>false</Word><Word>null</Word><Word>resource</Word></Keywords>
            <Rule color="Number">(?&lt;![\w.])[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?</Rule>
            <Rule color="Delimiter">[\[\]{},:=]</Rule>
        </RuleSet>
    </SyntaxDefinition>
    """;
}
