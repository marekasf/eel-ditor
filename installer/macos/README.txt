Eel-ditor for macOS (arm64: Apple silicon; x64: Intel)

Install: unpack the archive (double click) and move Eel-ditor.app to Applications.

The program is not signed with an Apple Developer ID, so macOS blocks it the first time. Either open it once, then
allow it in System Settings > Privacy & Security ("Open Anyway"), or run in Terminal:
    xattr -dr com.apple.quarantine /Applications/Eel-ditor.app

The program is self-contained: no .NET runtime is needed. Settings are in ~/Library/Application Support/Eel-ditor.
Git features use the git command; PDF export uses Chrome, Edge or Chromium (if installed).

Known limits: shortcuts use Ctrl (as on Windows), not Cmd; open files from the program (Ctrl+O, drag and drop) or
with: open -a Eel-ditor --args /path/to/file   (double click in Finder is not connected yet).
