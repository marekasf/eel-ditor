using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.Core.Files;
using EelDitor.Core.Search;
using EelDitor.Core.Text;

namespace EelDitor.App.Views;

public partial class MainWindow
{
    private FindWindow? _findWindow;
    private FindBar? _findBar;
    private ResultsPanel? _results;
    private SearchHighlighter? _searchHighlighter;
    private TextView? _searchHighlightedView;
    private TextDocument? _searchScopeDocument;
    private SearchOptions? _lastSearch;
    private CancellationTokenSource? _fileSearchCts;
    /// <summary>The remembered "Selection" scope: one range, or one per line of a block (Alt) selection.</summary>
    private List<(TextAnchor Start, TextAnchor End)>? _scope;
    private int _incrementalFrom;
    private TextEditor SearchEditor => _diffView?.ActiveEditor ?? Editor;
    private bool CanReplaceInSearchEditor => _diffView is { } diff
        ? !diff.WordMode && !diff.ActiveEditor.IsReadOnly
        : CanEditMain;

    private FindWindow FindDialog
    {
        get
        {
            if (_findWindow is not null) return _findWindow;
            _findWindow = new FindWindow(_settings);
            _findWindow.ActionRequested += a => _ = OnFindAction(a);
            return _findWindow;
        }
    }

    private FindBar Bar
    {
        get
        {
            if (_findBar is not null) return _findBar;
            var bar = _findBar = new FindBar { IsVisible = false, ZIndex = 1 };
            bar.OptionsChanged += () => UpdateFindBar(incremental: true);
            // Choosing "Selection" by hand takes the editor's selection as the scope (an empty one keeps the remembered scope).
            bar.ScopeChanged += () =>
            {
                if (bar.Scope == SearchScope.Selection && SearchEditor.SelectionLength > 0) SetSearchScopeFromSelection();
            };
            bar.NextRequested += forward => FindFromBar(forward);
            bar.ReplaceRequested += ReplaceFromBar;
            bar.ReplaceAllRequested += ReplaceAllFromBar;
            bar.FindAllRequested += FindAllFromBar;
            bar.InFilesRequested += () => ShowFilesDialog(FilesScope.Folder, bar.FindText);
            bar.CloseRequested += CloseFindBar;
            EditorHost.Children.Add(bar);
            return bar;
        }
    }

    internal FindBar? FindBarControl => _findBar;

    internal ResultsPanel? ResultsControl => _results;

    private ResultsPanel Results
    {
        get
        {
            if (_results is not null) return _results;
            _results = new ResultsPanel();
            _results.HitActivated += hit => _ = GoToHitAsync(hit);
            _results.CloseRequested += () => SetResultsVisible(false);
            ResultsHost.Child = _results;
            return _results;
        }
    }

    private void SetResultsVisible(bool visible)
    {
        _ = Results;
        ResultsHost.IsVisible = visible;
        ResultsSplitter.IsVisible = visible;
        EditorGrid.RowDefinitions[Grid.GetRow(ResultsHost)].Height =
            visible ? new Avalonia.Controls.GridLength(220) : new Avalonia.Controls.GridLength(0);
        RefreshCommandStates();
    }

    private void ToggleResults() => SetResultsVisible(!ResultsHost.IsVisible);

    /// <summary>Shows the search results table (the bottom panel may currently hold the git history).</summary>
    private void ShowSearchResults()
    {
        ResultsHost.Child = Results;
        SetResultsVisible(true);
    }

    // ---------------------------------------------------------------- quick find bar (Ctrl+F / Ctrl+H)

    private void ShowFindBar(bool replace)
    {
        var bar = Bar;
        bar.AllowReplace = CanReplaceInSearchEditor;
        string selected = SearchEditor.SelectedText;
        bool multiLine = selected.Contains('\n') || selected.Contains('\r');
        if (selected.Length > 0 && multiLine)
        {
            // A multi-line selection becomes the search scope, like in Visual Studio.
            SetSearchScopeFromSelection();
            bar.Scope = SearchScope.Selection;
        }
        else if (bar.Scope == SearchScope.Selection) bar.Scope = SearchScope.Document;
        _incrementalFrom = SearchEditor.SelectionStart;
        bar.ReplaceVisible = replace && bar.AllowReplace;
        bar.IsVisible = true;
        if (selected.Length > 0 && !multiLine) bar.FindText = selected;
        bar.FocusFind(replace && bar.FindText.Length > 0);
        UpdateFindBar(incremental: false);
    }

    /// <summary>
    /// The editor's selection becomes the scope. A block (Alt) selection gives one range per line: its
    /// SelectionStart/SelectionLength span everything from the top-left to the bottom-right corner, the text left and
    /// right of the block included, and Replace All changed that text too.
    /// </summary>
    private void SetSearchScopeFromSelection()
    {
        var doc = SearchEditor.Document;
        _searchScopeDocument = doc;
        _scope = [.. SearchEditor.TextArea.Selection.Segments
            .Select(s => (Anchor(s.StartOffset, AnchorMovementType.BeforeInsertion), Anchor(s.EndOffset, AnchorMovementType.AfterInsertion)))];

        TextAnchor Anchor(int offset, AnchorMovementType movement)
        {
            var a = doc.CreateAnchor(Math.Clamp(offset, 0, doc.TextLength));
            a.MovementType = movement;
            a.SurviveDeletion = true;
            return a;
        }
    }

    private void CloseFindBar()
    {
        if (_findBar is null) return;
        _findBar.IsVisible = false;
        _scope = null;
        _searchScopeDocument = null;
        if (_searchHighlighter is not null) _searchHighlighter.Regex = null;
        _searchHighlightedView?.InvalidateLayer(KnownLayer.Selection);
        SearchEditor.TextArea.Focus();
    }

    /// <summary>
    /// The text ranges searched by the bar, in text order: the remembered selection (one range per line of a block
    /// selection; none when it is lost), or the whole document.
    /// </summary>
    private List<(int Start, int End)> BarRanges()
    {
        if (_findBar?.Scope != SearchScope.Selection) return [(0, SearchEditor.Document.TextLength)];
        if (!ReferenceEquals(_searchScopeDocument, SearchEditor.Document) || _scope is null) return [];
        return [.. _scope.Where(r => !r.Start.IsDeleted && !r.End.IsDeleted)
            .Select(r => (r.Start.Offset, Math.Max(r.Start.Offset, r.End.Offset)))
            .Where(r => r.Item2 > r.Item1).OrderBy(r => r.Item1)];
    }

    /// <summary>Re-highlights, recounts and (while typing) jumps to the first match after where the search started.</summary>
    private void UpdateFindBar(bool incremental)
    {
        if (_findBar is not { IsVisible: true } bar) return;
        var options = bar.Options;
        if (options.Pattern.Length == 0)
        {
            bar.SetStatus("");
            Highlight(options);
            return;
        }
        Regex regex;
        try { regex = options.ToRegex(); }
        catch (ArgumentException)
        {
            Highlight(options);
            bar.SetStatus(Loc.T("Find.InvalidRegexShort"), error: true);
            return;
        }
        _lastSearch = options;
        Highlight(options);
        if (incremental && bar.IsFocusWithin)
        {
            var ranges = BarRanges();
            int from = _incrementalFrom;
            string text = SearchEditor.Document.Text;
            var m = SafeMatch(regex, text, [.. ranges.Where(r => r.End > from).Select(r => (Math.Max(r.Start, from), r.End))])
                ?? SafeMatch(regex, text, ranges);
            if (m is not null) SelectMatch(m.Index, m.Length);
        }
        UpdateCount(regex);
    }

    private static Match? SafeMatch(Regex regex, string text, List<(int Start, int End)> ranges)
    {
        try
        {
            return TextSearch.MatchesIn(regex, text, ranges).FirstOrDefault(m => m.Length > 0);
        }
        catch (RegexMatchTimeoutException) { return null; }
    }

    private void UpdateCount(Regex regex)
    {
        if (_findBar is null) return;
        var ranges = BarRanges();
        string text = SearchEditor.Document.Text;
        int total = 0, current = 0;
        try
        {
            foreach (var m in TextSearch.MatchesIn(regex, text, ranges))
            {
                if (m.Length == 0) continue;
                total++;
                if (m.Index == SearchEditor.SelectionStart && m.Length == SearchEditor.SelectionLength) current = total;
                if (total >= TextSearch.MaxHitsPerFile) break;
            }
        }
        catch (RegexMatchTimeoutException) { _findBar.SetStatus(Loc.T("Find.Timeout"), error: true); return; }
        string totalText = total >= TextSearch.MaxHitsPerFile ? total + "+" : total.ToString();
        _findBar.SetStatus(total == 0 ? Loc.T("Find.NoResults") : current > 0 ? Loc.T("Find.Position", current, totalText) : totalText, error: total == 0);
    }

    private void SelectMatch(int index, int length)
    {
        SearchEditor.Select(index, length);
        var loc = SearchEditor.Document.GetLocation(index);
        SearchEditor.ScrollTo(loc.Line, loc.Column);
    }

    private void FindFromBar(bool forward)
    {
        if (_findBar is null || _findBar.FindText.Length == 0) return;
        Find(_findBar.Options, forward);
        _incrementalFrom = SearchEditor.SelectionStart;
        UpdateFindBar(incremental: false);
    }

    private void ReplaceFromBar()
    {
        if (!CanReplaceInSearchEditor || _findBar is null || _findBar.FindText.Length == 0) return;
        if (!_findBar.ReplaceVisible) { _findBar.ReplaceVisible = true; _findBar.FocusFind(replace: true); return; }
        ReplaceOne(_findBar.Options, _findBar.ReplaceText, forward: true);
        UpdateFindBar(incremental: false);
    }

    private void ReplaceAllFromBar()
    {
        if (!CanReplaceInSearchEditor || _findBar is null || _findBar.FindText.Length == 0) return;
        var options = _findBar.Options;
        try { options.ToRegex(); } catch (ArgumentException) { return; }
        try
        {
            int count = _findBar.Scope switch
            {
                SearchScope.OpenDocuments => _files.Documents.Sum(d => ReplaceAllIn(d, options, _findBar.ReplaceText)),
                SearchScope.Selection => ReplaceInRange(options, _findBar.ReplaceText),
                _ when _diffView is not null => ReplaceInRange(options, _findBar.ReplaceText),
                _ => ReplaceAllIn(_active, options, _findBar.ReplaceText),
            };
            SetStatusMessage(Loc.T("Find.Replaced", count));
            UpdateFindBar(incremental: false);
        }
        catch (RegexMatchTimeoutException) { _findBar.SetStatus(Loc.T("Find.Timeout"), error: true); }
    }

    private int ReplaceInRange(SearchOptions options, string replacement)
    {
        var doc = SearchEditor.Document;
        string all = doc.Text;
        // From the last range back, so that the offsets of the ones before stay right; one undo step.
        var changes = BarRanges().Select(r => (r.Start, r.End, Result: TextSearch.ReplaceIn(all, options, replacement, r.Start, r.End)))
            .Where(c => c.Result.Count > 0).Reverse().ToList();
        if (changes.Count == 0) return 0;
        doc.BeginUpdate();
        try
        {
            foreach (var (s, e, (text, _)) in changes) doc.Replace(s, e - s, text);
        }
        finally { doc.EndUpdate(); }
        return changes.Sum(c => c.Result.Count);
    }

    private void FindAllFromBar()
    {
        if (_findBar is null || _findBar.FindText.Length == 0) return;
        var options = _findBar.Options;
        try { options.ToRegex(); } catch (ArgumentException) { return; }
        try
        {
            if (_findBar.Scope == SearchScope.OpenDocuments) ShowHitsForDocuments(_files.Documents.ToList(), options);
            else FindAllInView(options, _findBar.Scope == SearchScope.Selection ? BarRanges() : null);
        }
        catch (RegexMatchTimeoutException) { _findBar.SetStatus(Loc.T("Find.Timeout"), error: true); }
    }

    /// <summary>"Find all" in what is shown: the comparison's editor while comparing, else the active document.</summary>
    private void FindAllInView(SearchOptions options, IReadOnlyList<(int Start, int End)>? range)
    {
        if (_diffView is { } diff)
        {
            var target = new DiffSearchTarget(new WeakReference<TextEditor>(SearchEditor), diff.ActiveEditorTitle);
            var hits = TextSearch.FindAll(SearchEditor.Document.Text, options, key: target, ranges: range);
            FindWindow.Push(_settings.FindHistory, options.Pattern);
            ShowSearchResults();
            var set = Results.Begin(Loc.T("Results.Header", options.Pattern, target.Title));
            Results.AddHits(set, hits);
            Results.Finish(set, Loc.T("Results.Summary", hits.Count, hits.Count > 0 ? 1 : 0));
            Highlight(options);
        }
        else if (_active is not null)
            ShowHitsForDocuments([_active], options, range);
    }

    /// <summary>"Replace all" in what is shown: the comparison's editor while comparing (if it can be edited), else the active document.</summary>
    private int ReplaceAllInView(SearchOptions options, string replacement)
    {
        if (_diffView is null) return ReplaceAllIn(_active, options, replacement);
        if (!CanReplaceInSearchEditor) return 0;
        var doc = SearchEditor.Document;
        var (text, count) = TextSearch.ReplaceAll(doc.Text, options, replacement);
        if (count > 0) doc.Replace(0, doc.TextLength, text);
        return count;
    }

    // ---------------------------------------------------------------- find and replace in files (Ctrl+Shift+F / H)

    private void ShowFilesDialog(FilesScope? scope = null, string? text = null, string? directory = null)
    {
        var dlg = FindDialog;
        string selected = SearchEditor.SelectedText;
        if (text is { Length: > 0 }) dlg.FindText = text;
        else if (selected.Length > 0 && !selected.Contains('\n') && !selected.Contains('\r')) dlg.FindText = selected;
        if (scope is { } sc) dlg.Scope = sc;
        if (directory is not null) dlg.Directory = directory;
        else if (string.IsNullOrWhiteSpace(dlg.Directory) && _active?.DirectoryPath is { Length: > 0 } dir) dlg.Directory = dir;
        if (!dlg.IsVisible) dlg.Show(this);
        dlg.Activate();
        Dispatcher.UIThread.Post(dlg.FocusFind, DispatcherPriority.Input);
    }

    private async Task OnFindAction(FindAction action)
    {
        var dlg = FindDialog;
        var options = dlg.Options;
        if (action == FindAction.Cancel) { _fileSearchCts?.Cancel(); return; }
        try { options.ToRegex(); }
        catch (ArgumentException ex)
        {
            dlg.ShowMessage(Loc.T("Find.InvalidRegex", ex.Message));
            return;
        }
        _lastSearch = options;
        dlg.ShowMessage("");
        try { await RunFindActionAsync(action, dlg, options); }
        catch (RegexMatchTimeoutException) { dlg.ShowMessage(Loc.T("Find.Timeout")); }
    }

    private async Task RunFindActionAsync(FindAction action, FindWindow dlg, SearchOptions options)
    {
        switch (action, dlg.Scope)
        {
            case (FindAction.FindAll, FilesScope.CurrentDocument):
                FindAllInView(options, null);
                break;
            case (FindAction.FindAll, FilesScope.OpenDocuments):
                ShowHitsForDocuments(_files.Documents.ToList(), options);
                break;
            case (FindAction.FindAll, FilesScope.Folder):
                await FindInFilesAsync(options, dlg.FileOptions);
                break;
            case (FindAction.ReplaceAll, FilesScope.CurrentDocument):
                dlg.ShowMessage(Loc.T("Find.Replaced", ReplaceAllInView(options, dlg.ReplaceText)));
                break;
            case (FindAction.ReplaceAll, FilesScope.OpenDocuments):
                dlg.ShowMessage(Loc.T("Find.Replaced", _files.Documents.Sum(d => ReplaceAllIn(d, options, dlg.ReplaceText))));
                break;
            case (FindAction.ReplaceAll, FilesScope.Folder):
                await ReplaceInFilesAsync(options, dlg.FileOptions, dlg.ReplaceText);
                break;
        }
    }

    // ---------------------------------------------------------------- single document

    private bool Find(SearchOptions options, bool forward)
    {
        var doc = SearchEditor.Document;
        string text = doc.Text;
        // Inside the remembered selection only, if there is one.
        var ranges = _findBar is { IsVisible: true } ? BarRanges() : null;
        if (ranges is [] && _findBar?.Scope == SearchScope.Selection) return false;
        int start = forward ? SearchEditor.SelectionStart + SearchEditor.SelectionLength : SearchEditor.SelectionStart;
        Match? m;
        try
        {
            m = TextSearch.FindNext(text, options, start, forward, ranges);
        }
        catch (RegexMatchTimeoutException) { SetStatusMessage(Loc.T("Find.Timeout")); return false; }
        catch (ArgumentException) { return false; }
        Highlight(options);
        if (m is null) return false;
        SelectMatch(m.Index, m.Length);
        return true;
    }

    private void FindNext(bool forward)
    {
        if (ActiveHex is not null) { HexFindNext(forward); return; }
        if (_lastSearch is null) { ShowFindBar(replace: false); return; }
        if (!Find(_lastSearch, forward)) SetStatusMessage(Loc.T("Find.NotFound", _lastSearch.Pattern));
        if (_findBar is { IsVisible: true }) UpdateFindBar(incremental: false);
    }

    /// <summary>Ctrl+F3: search for the selection (or the word at the caret).</summary>
    private void FindSelected(bool forward)
    {
        string text = SearchEditor.SelectedText;
        if (text.Length == 0)
        {
            var doc = SearchEditor.Document;
            int c = SearchEditor.CaretOffset, s = c, e = c;
            while (s > 0 && IsWordChar(doc.GetCharAt(s - 1))) s--;
            while (e < doc.TextLength && IsWordChar(doc.GetCharAt(e))) e++;
            if (e <= s) return;
            text = doc.GetText(s, e - s);
            SearchEditor.Select(s, e - s);
        }
        _lastSearch = new SearchOptions(text, MatchCase: true);
        FindNext(forward);
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private void ReplaceOne(SearchOptions options, string replacement, bool forward)
    {
        var editor = SearchEditor;
        var doc = editor.Document;
        int offset = editor.SelectionStart, length = editor.SelectionLength;
        if (length > 0 && BarRanges().Any(r => offset >= r.Start && offset + length <= r.End))
        {
            // Replace the current selection if it is a match.
            try
            {
                var regex = options.ToRegex();
                var m = regex.Match(doc.Text, offset);
                if (m.Success && m.Index == offset && m.Length == length)
                {
                    string r = m.Result(options.PrepareReplacement(replacement));
                    doc.Replace(offset, length, r);
                    editor.Select(offset + r.Length, 0);
                }
            }
            catch (ArgumentException) { return; }
            catch (RegexMatchTimeoutException) { SetStatusMessage(Loc.T("Find.Timeout")); return; }
        }
        if (!Find(options, forward)) SetStatusMessage(Loc.T("Find.NotFound", options.Pattern));
    }

    private int ReplaceAllIn(EditorDocument? target, SearchOptions options, string replacement)
    {
        if (target is null) return 0;
        var doc = target.Document;
        var (text, n) = TextSearch.ReplaceAll(doc.Text, options, replacement);
        if (n > 0)
        {
            int caret = ReferenceEquals(target, _active) ? Editor.CaretOffset : target.CaretOffset;
            // One undo step; a full replace keeps memory low and is fast even for large files.
            doc.Replace(0, doc.TextLength, text);
            if (ReferenceEquals(target, _active)) Editor.CaretOffset = Math.Min(caret, doc.TextLength);
        }
        return n;
    }

    // ---------------------------------------------------------------- find all / in files

    private void ShowHitsForDocuments(IReadOnlyList<EditorDocument> docs, SearchOptions options, IReadOnlyList<(int Start, int End)>? range = null)
    {
        FindWindow.Push(_settings.FindHistory, options.Pattern);
        ShowSearchResults();
        var set = Results.Begin(Loc.T("Results.Header", options.Pattern, docs.Count == 1 ? docs[0].FileName : Loc.T("Results.OpenDocs")));
        foreach (var d in docs)
        {
            var hits = TextSearch.FindAll(d.Document.Text, options, d.FilePath, d, ranges: range);
            if (hits.Count > 0)
                Results.AddHits(set, d.FilePath is null ? hits.Select(h => h with { FilePath = null, DocumentKey = d }).ToList() : hits);
        }
        Results.Finish(set, Loc.T("Results.Summary", set.HitCount, set.Rows.Count(r => r.FileHeader is not null)));
        Highlight(options);
    }

    /// <summary>The open files' texts by path: they are searched in their current (possibly unsaved) state.</summary>
    private Dictionary<string, string> OpenTexts() => _files.Documents.Where(d => d.FilePath is not null)
        .ToDictionary(d => d.FilePath!, d => d.Document.Text, FolderFiles.PathComparer);

    private async Task FindInFilesAsync(SearchOptions options, FileSearchOptions fileOptions)
    {
        if (!Directory.Exists(fileOptions.Directory))
        {
            FindDialog.ShowMessage(Loc.T("Find.NoDirectory", fileOptions.Directory));
            return;
        }
        _fileSearchCts?.Cancel();
        var cts = _fileSearchCts = new CancellationTokenSource();
        ShowSearchResults();
        var set = Results.Begin(Loc.T("Results.Header", options.Pattern, fileOptions.Directory));
        FindDialog.ShowMessage(Loc.T("Find.Searching"));

        // Buffer hits from worker threads and push them to the UI in batches.
        var pending = new List<SearchHit>();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Flush());
        void Flush()
        {
            List<SearchHit> batch;
            lock (pending) { batch = [.. pending]; pending.Clear(); }
            if (batch.Count > 0) Results.AddHits(set, batch);
        }
        timer.Start();

        var openTexts = OpenTexts();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // The dialog speaks of the latest search: one replaced by a newer search ends without a word.
        void ShowOutcome(string message)
        {
            if (ReferenceEquals(cts, _fileSearchCts)) FindDialog.ShowMessage(message);
        }
        try
        {
            var (files, hits) = await Task.Run(() => FileSearch.SearchAsync(fileOptions, options,
                p => openTexts.GetValueOrDefault(p),
                found => { lock (pending) pending.AddRange(found); },
                cts.Token));
            Flush();
            string summary = Loc.T("Find.InFilesDone", hits, set.Rows.Count(r => r.FileHeader is not null), files, sw.Elapsed.TotalSeconds.ToString("N1"));
            Results.Finish(set, summary);
            ShowOutcome(summary);
        }
        catch (OperationCanceledException)
        {
            Flush();
            ShowOutcome(Loc.T("Find.Cancelled"));
        }
        finally
        {
            timer.Stop();
        }
    }

    private async Task ReplaceInFilesAsync(SearchOptions options, FileSearchOptions fileOptions, string replacement)
    {
        if (!Directory.Exists(fileOptions.Directory)) return;
        FindDialog.ShowMessage(Loc.T("Find.Searching"));
        var openTexts = OpenTexts();
        var perFile = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        await Task.Run(() => FileSearch.SearchAsync(fileOptions, options, p => openTexts.GetValueOrDefault(p),
            found => perFile.AddOrUpdate(found[0].FilePath!, found.Count, (_, c) => c + found.Count), CancellationToken.None));
        if (perFile.IsEmpty) { FindDialog.ShowMessage(Loc.T("Find.NotFound", options.Pattern)); return; }

        int confirm = await Dialogs.Ask(FindDialog, AppInfo.Name,
            Loc.T("Find.ConfirmReplaceInFiles", perFile.Values.Sum(), perFile.Count),
            Loc.T("Find.ReplaceInFiles"), Loc.T("Button.Cancel"));
        if (confirm != 0) return;

        var (replaced, failed) = await ReplaceInEachFileAsync(perFile.Keys.Order().ToList(), options, replacement);
        FindDialog.ShowMessage(Loc.T("Find.ReplacedInFiles", replaced, perFile.Count, failed));
    }

    /// <summary>
    /// Replaces in each file: open ones in their buffer (undoable), the others on disk. A file that fails, a regex
    /// timeout included, is counted and the rest go on: a timeout used to leave the loop, and the message then said
    /// neither which files had already been changed on disk nor which were left.
    /// </summary>
    internal async Task<(int Replaced, int Failed)> ReplaceInEachFileAsync(IReadOnlyList<string> paths, SearchOptions options, string replacement)
    {
        int replaced = 0, failed = 0;
        foreach (var path in paths)
        {
            try
            {
                if (_files.FindByPath(path) is { } open)
                {
                    replaced += ReplaceAllIn(open, options, replacement);
                    continue;
                }
                var bytes = await File.ReadAllBytesAsync(path);
                var loaded = TextFile.Decode(bytes);
                if (loaded.IsLossy || loaded.LooksBinary) { failed++; continue; }
                var (text, count) = TextSearch.ReplaceAll(loaded.Text, options, replacement);
                if (count == 0) continue;
                await TextFile.SaveAsync(path, text, loaded.Encoding);
                replaced += count;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnencodableCharactersException or RegexMatchTimeoutException) { failed++; }
        }
        return (replaced, failed);
    }

    private sealed record DiffSearchTarget(WeakReference<TextEditor> Editor, string Title)
    {
        public override string ToString() => Title;
    }

    internal async Task GoToHitAsync(SearchHit hit)
    {
        if (hit.DocumentKey is DiffSearchTarget diffTarget)
        {
            if (_diffView is { } diff && diffTarget.Editor.TryGetTarget(out var editor)
                && editor.IsVisible && (editor == diff.LeftEditor || editor == diff.RightEditor || editor == diff.WordsEditor))
                SelectHit(editor, hit);
            return;
        }
        // A result of a document closed since: its file is opened again.
        var doc = hit.DocumentKey is EditorDocument d ? await StillOpenAsync(d)
            : hit.FilePath is not null ? await OpenFileAsync(hit.FilePath) : null;
        if (doc is null) return;
        Activate(doc);
        // The result is shown in the editor: a comparison still over it (of the same document, of another file) ends.
        CloseDiff();
        SelectHit(Editor, hit);
    }

    private static void SelectHit(TextEditor editor, SearchHit hit)
    {
        var d = editor.Document;
        // Offsets may be stale if the document changed since the search; fall back to line/column.
        int offset;
        if (hit.Line <= d.LineCount)
        {
            var line = d.GetLineByNumber(hit.Line);
            offset = Math.Min(line.Offset + hit.Column - 1, line.EndOffset);
        }
        else offset = Math.Min(hit.Offset, d.TextLength);
        editor.Select(offset, Math.Min(hit.Length, d.TextLength - offset));
        var location = d.GetLocation(offset);
        editor.ScrollTo(location.Line, location.Column);
        editor.TextArea.Focus();
    }

    private void GoToResult(int direction)
    {
        if (_results?.Current is null) return;
        if (!ReferenceEquals(ResultsHost.Child, _results) || !ResultsHost.IsVisible) ShowSearchResults();
        _results.Step(direction);
    }

    // ---------------------------------------------------------------- highlighting

    private void Highlight(SearchOptions options)
    {
        _searchHighlighter ??= new SearchHighlighter(Palette.SearchHighlight,
            (textView, line, ranges) => _markdown is { } md && md.Editor.TextArea.TextView == textView
                ? md.GridSelection.SourceRects(textView, line, ranges) : null);
        var view = SearchEditor.TextArea.TextView;
        if (!ReferenceEquals(view, _searchHighlightedView))
        {
            DetachSearchHighlighter();
            _searchHighlightedView = view;
            view.BackgroundRenderers.Add(_searchHighlighter);
        }
        try { _searchHighlighter.Regex = options.Pattern.Length == 0 ? null : options.ToRegex(); }
        catch (ArgumentException) { _searchHighlighter.Regex = null; }
        view.InvalidateLayer(KnownLayer.Selection);
    }

    private void DetachSearchHighlighter()
    {
        if (_searchHighlightedView is not { } view || _searchHighlighter is null) return;
        view.BackgroundRenderers.Remove(_searchHighlighter);
        view.InvalidateLayer(KnownLayer.Selection);
        _searchHighlightedView = null;
    }

    private void OnActiveDocumentChangedForSearch()
    {
        _scope = null;
        _searchScopeDocument = null;
        DetachSearchHighlighter();
        _incrementalFrom = SearchEditor.SelectionStart;
        if (_findBar is { } bar) bar.AllowReplace = CanReplaceInSearchEditor;
        if (_findBar?.Scope == SearchScope.Selection) _findBar.Scope = SearchScope.Document;
        else UpdateFindBar(incremental: false);
        SearchEditor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    /// <summary>Marks all matches in the visible lines only, so it costs nothing for big files.</summary>
    private sealed class SearchHighlighter(IBrush brush, Func<TextView, int, IReadOnlyList<(int Start, int End)>, List<Avalonia.Rect>?> gridRects)
        : IBackgroundRenderer
    {
        private IBrush _brush = brush;

        public Regex? Regex { get; set; }

        public KnownLayer Layer => KnownLayer.Selection;

        public void SetBrush(IBrush brush) => _brush = brush;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (Regex is null || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
            var doc = textView.Document;
            int start = textView.VisualLines[0].FirstDocumentLine.Offset;
            int end = textView.VisualLines[^1].LastDocumentLine.EndOffset;
            string text = doc.GetText(start, end - start);
            var builder = new BackgroundGeometryBuilder { CornerRadius = 2 };
            int n = 0;
            // The matches of one line go together: a table row drawn as a grid is one element, and the matches are
            // placed in its cells all at once.
            DocumentLine? line = null;
            var onLine = new List<(int Start, int End)>();
            void Flush()
            {
                if (line is null || onLine.Count == 0) return;
                if (gridRects(textView, line.LineNumber, onLine) is { } rects)
                    foreach (var rect in rects) drawingContext.FillRectangle(_brush, rect);
                else
                    foreach (var (s, e) in onLine)
                    {
                        builder.AddSegment(textView, new TextSegment { StartOffset = line.Offset + s, Length = e - s });
                        builder.CloseFigure();
                    }
                onLine.Clear();
            }
            try
            {
                foreach (Match m in Regex.Matches(text))
                {
                    if (m.Length == 0) continue;
                    int offset = start + m.Index;
                    if (line is null || offset >= line.EndOffset + line.DelimiterLength) { Flush(); line = doc.GetLineByOffset(offset); }
                    onLine.Add((offset - line.Offset, offset - line.Offset + m.Length));
                    if (++n > 2000) break;
                }
            }
            catch (RegexMatchTimeoutException) { return; }
            Flush();
            if (builder.CreateGeometry() is { } g) drawingContext.DrawGeometry(_brush, null, g);
        }
    }
}
