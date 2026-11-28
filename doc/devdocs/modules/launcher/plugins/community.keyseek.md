# KeySeek Plugin

KeySeek searches the keyboard shortcuts and menu commands of the currently focused application and executes them with a click.

- Global query (no prefix) returns matching commands for the focused application only.
- The `hk` action keyword browses all catalogued shortcuts of the focused application; type to filter.
- Commands with a native keyboard shortcut are executed by sending the keystroke sequence to the focused window.
- Commands without a native shortcut (e.g. ribbon-only commands) are executed via UI Automation: select the ribbon tab, then walk the menu path and invoke the target control.

## Catalogued data

Commands are shipped as per-application JSON datasets under `data/` (application name, display name, process names and a list of commands with keywords, keystroke strings and UI Automation paths). The bundled datasets cover applications such as the Microsoft Office suite, Blender, Photoshop, After Effects, browsers, VS Code, OBS Studio and others, primarily with Simplified Chinese keywords. Pinyin match candidates are generated into `PinyinTable.cs` by the offline script in the standalone repository.

## Matching

The matcher is a layered fuzzy search: exact keyword match, full pinyin, prefix, substring, pinyin initials and edit-distance/subsequence fuzzy matching with distance-decayed scores. Global (no prefix) queries use a minimum score threshold to limit noise; `hk`-prefixed queries allow all fuzzy results.

## Main classes

### [`PluginMain`](/src/modules/launcher/Plugins/Community.PowerToys.Run.Plugin.KeySeek/PluginMain.cs)
- Implements `IPlugin` and `IContextMenu`; builds results, executes commands and offers a "copy shortcut/menu path" context menu.

### [`ForegroundTracker`](/src/modules/launcher/Plugins/Community.PowerToys.Run.Plugin.KeySeek/ForegroundTracker.cs)
- Tracks the last foreground application via `SetWinEventHook` (ignoring PowerLauncher itself, resolving UWP `ApplicationFrameHost` frames).

### [`KeySender`](/src/modules/launcher/Plugins/Community.PowerToys.Run.Plugin.KeySeek/KeySender.cs)
- Parses keystroke strings (e.g. `Ctrl+Shift+S`, `G, X`) into virtual keys and sends them with `SendInput` after bringing the target window to the foreground.

### [`UiInvoker`](/src/modules/launcher/Plugins/Community.PowerToys.Run.Plugin.KeySeek/UiInvoker.cs)
- Executes commands without native shortcuts via UI Automation (tab selection, container-aware path walking, retry budget).

### [`Db`](/src/modules/launcher/Plugins/Community.PowerToys.Run.Plugin.KeySeek/Db.cs)
- Loads the JSON datasets and runs the layered fuzzy matcher.
