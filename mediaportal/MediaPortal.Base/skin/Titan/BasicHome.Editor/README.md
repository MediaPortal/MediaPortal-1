# Titan Basic Home Editor

`TitanEditor.exe` is a .NET Framework 4.7.2 WinForms (AnyCPU, 64-bit on Windows x64)
editor for the Titan Basic Home layout. It replaces the former native 32-bit tool;
the source is `TitanEditor.cs` (project file: `TitanEditor.csproj`).

## Features

- Edit all three Basic Home groups (P1, P2, P3), each with six slots (L1-1 to L2-3).
- Show or hide group 2 and group 3; the editor updates the layout defines in
  `BasicHome.xml` accordingly.
- Select a button type per slot from the assets present in `BasicHome.Buttons`
  (a type is offered when matching `BasicHome.Background` and `BasicHome.Fanart`
  include files exist).
- Toggle Latest media per slot when a matching `BasicHome.Latest` include exists.
- Optional texture-cache cleanup after applying; restart MediaPortal to load changes.

## Files

- `BasicHome.xml` (parent folder) is updated in place; the previous version is saved
  as `BasicHome.xml.bak` in this folder.
- `TitanEditor.ini` stores the editor configuration and is kept compatible with the
  old format.
- `BasicHome.Blank.xml` remains the blank reference layout.

## Command line

```
TitanEditor.exe --apply [--skin <skin folder>] [--ini <ini file>] [--no-backup]
```

Exit codes: `0` success, `2` missing files, `3` configuration/asset validation error.
Without arguments the graphical editor opens.
