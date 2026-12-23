using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ringside;

/// <summary>
/// Optional link to Claude Code. Claude Code hands its status line command the account's
/// exact limits after each reply; pointing that command at Ringside's bridge lets Ringside
/// show exact reset times. Whatever status line the user had keeps working: the bridge runs
/// it and prints its output. Disconnecting puts the original back.
/// </summary>
public static class ClaudeCodeHook
{
    /// <summary>
    /// The bridge, set by the app at startup. On Windows it is the native ringside-statusline.exe
    /// next to Ringside.exe; on macOS and Linux it is Ringside itself run with --statusline.
    /// </summary>
    public static string? BridgeExe { get; set; }
    public static bool BridgeIsApp { get; set; }

    static string ConfigDir =>
        Paths.FixturesOnly ? Path.Combine(Paths.Data, "claude-code") :
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } dir
            ? dir
            : Path.Combine(Paths.Home, ".claude");

    static string SettingsPath => Path.Combine(ConfigDir, "settings.json");
    static string PreviousPath => Path.Combine(Paths.Data, "statusline-previous.json");

    public static bool ClaudeCodeFound => Directory.Exists(ConfigDir);
    public static bool BridgeAvailable => BridgeExe is not null && File.Exists(BridgeExe);

    /// <summary>The plugin folder shipped with the app; copied to <see cref="PluginDir"/> on connect.</summary>
    public static string? PluginSource { get; set; }
    public static bool PluginAvailable => PluginSource is not null && Directory.Exists(PluginSource);

    /// <summary>
    /// Where the installed plugin lives: Ringside's own data folder, a path that stays put across
    /// updates on every platform (an AppImage mounts somewhere new each run).
    /// </summary>
    static string PluginDir => Path.Combine(StoreData ?? Paths.Data, "claude-plugin");

    /// <summary>
    /// Set only for the Microsoft Store edition: where Windows really keeps the folder the app sees as
    /// <see cref="Paths.Data"/>. Windows shows that folder to Ringside alone, so Claude Code has to be
    /// given the real one. It goes away with the app, which leaves Claude Code nothing of ours to run.
    /// </summary>
    public static string? StoreData { get; set; }

    // Until 2.9.2 the Store edition named the folder only Ringside can see.
    static string HiddenPluginDir => Path.Combine(Paths.Data, "claude-plugin");
    const string PluginEnv = "CLAUDE_CODE_PLUGIN_DIRS";
    static char Separator => OperatingSystem.IsWindows() ? ';' : ':';

    /// <summary>Either half of the link is in place: the status line or the plugin.</summary>
    public static bool IsConnected
    {
        get
        {
            try
            {
                var root = Load();
                return IsMine(root?["statusLine"]) || HasPlugin(root);
            }
            catch (Exception) { return false; }
        }
    }

    static bool HasPlugin(JsonObject? root) =>
        root?["env"] is JsonObject env && env[PluginEnv] is JsonValue v && v.TryGetValue(out string? dirs) &&
        dirs.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(PluginDir, StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds a folder to a plugin-dirs list once; keeps everyone else's entries.</summary>
    internal static string AddDir(string? dirs, string dir, char separator)
    {
        var list = (dirs ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (!list.Contains(dir, StringComparer.OrdinalIgnoreCase)) list.Add(dir);
        return string.Join(separator, list);
    }

    /// <summary>Removes a folder from a plugin-dirs list; null when nothing is left.</summary>
    internal static string? RemoveDir(string? dirs, string dir, char separator)
    {
        var list = (dirs ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(d => !string.Equals(d, dir, StringComparison.OrdinalIgnoreCase)).ToList();
        return list.Count == 0 ? null : string.Join(separator, list);
    }

    internal static bool IsOurs(JsonNode? line)
    {
        if (line is not JsonObject o || o["command"]?.GetValueKind() != JsonValueKind.String) return false;
        string c = o["command"]!.GetValue<string>();
        return c.Contains("ringside-statusline", StringComparison.OrdinalIgnoreCase) ||
               (c.Contains("--statusline", StringComparison.Ordinal) && c.Contains("Ringside", StringComparison.OrdinalIgnoreCase));
    }

    static bool IsStoreLine(JsonNode? line) =>
        IsOurs(line) && line!["command"]!.GetValue<string>().Contains("ringside-statusline-store", StringComparison.OrdinalIgnoreCase);

    /// <summary>The line belongs to this edition. The Store and the direct edition never repair or remove each other's.</summary>
    static bool IsMine(JsonNode? line) => IsOurs(line) && IsStoreLine(line) == (StoreData is not null);

    // Claude Code runs status lines with bash on every platform, except on Windows without Git Bash, where
    // it uses PowerShell. Single quotes keep the path literal in both: no $, backtick or quote in a folder
    // name can turn into shell syntax.
    internal static string Command(string exe, bool isApp, bool powershell = false) =>
        (powershell ? "& " : "") + Quote(exe.Replace('\\', '/'), powershell) + (isApp ? " --statusline" : "");

    static string Quote(string text, bool powershell) => "'" + text.Replace("'", powershell ? "''" : "'\\''") + "'";

    const string BashElse = " else eval ", PowerShellInBashElse = " else powershell.exe -NoProfile -NonInteractive -Command ",
        PowerShellElse = " else { Invoke-Expression ";

    /// <summary>
    /// Uninstalling a Store app runs nothing, so the Store edition's command looks after itself:
    /// once Ringside is gone it runs the status line the user had before, or prints nothing.
    /// </summary>
    internal static string StoreCommand(string exe, JsonNode? previous, bool powershell = false)
    {
        string path = Quote(exe.Replace('\\', '/'), powershell);
        string fallback = "";
        if (previous is JsonObject o && !IsOurs(o) && o["command"] is JsonValue v &&
            v.TryGetValue(out string? theirs) && !string.IsNullOrWhiteSpace(theirs))
        {
            bool theirsIsPowerShell = o["shell"] is JsonValue s && s.TryGetValue(out string? shell) &&
                                      string.Equals(shell, "powershell", StringComparison.OrdinalIgnoreCase);
            string quoted = Quote(theirs, powershell);
            fallback = powershell ? PowerShellElse + quoted + " }"
                : (theirsIsPowerShell ? PowerShellInBashElse : BashElse) + quoted + ";";
        }
        return powershell ? $"if (Test-Path -LiteralPath {path}) {{ & {path} }}{fallback}" : $"if [ -e {path} ]; then {path};{fallback} fi";
    }

    /// <summary>
    /// The status line kept inside a <see cref="StoreCommand"/>. Windows deletes the Store edition's own
    /// record of it, so this is the only copy once that edition is uninstalled.
    /// </summary>
    internal static JsonNode? KeptInStoreLine(JsonNode? line)
    {
        if (!IsStoreLine(line)) return null;
        string command = line!["command"]!.GetValue<string>();
        foreach (var (start, end, powershell) in new[] { (BashElse, "; fi", false), (PowerShellInBashElse, "; fi", true), (PowerShellElse, " }", true) })
        {
            int at = command.IndexOf(start + "'", StringComparison.Ordinal);
            if (at < 0 || !command.EndsWith("'" + end, StringComparison.Ordinal)) continue;
            string quoted = command[(at + start.Length + 1)..^(end.Length + 1)];
            var kept = new JsonObject
            {
                ["type"] = "command",
                ["command"] = start == PowerShellElse ? quoted.Replace("''", "'") : quoted.Replace("'\\''", "'"),
            };
            if (powershell) kept["shell"] = "powershell";
            return kept;
        }
        return null;
    }

    static string WantedCommand()
    {
        bool powershell = OperatingSystem.IsWindows() && StatusLineBridge.GitBash() is null;
        return StoreData is null ? Command(BridgeExe!, BridgeIsApp, powershell) : StoreCommand(BridgeExe!, Previous(), powershell);
    }

    static JsonNode? Previous() => File.Exists(PreviousPath) ? JsonNode.Parse(File.ReadAllText(PreviousPath)) : null;

    /// <summary>
    /// Links Claude Code to Ringside in both ways it can: the plugin (live limits after every turn
    /// in the terminal, the Claude app's Code tab and VS Code) and the status line (the terminal).
    /// True when at least one is in place.
    /// </summary>
    public static bool Connect()
    {
        try
        {
            if (Paths.Sandboxed || !ClaudeCodeFound && !PluginAvailable && !BridgeAvailable) return false;
            Directory.CreateDirectory(ConfigDir);
            var root = Load() ?? new JsonObject();
            bool any = false;

            if (PluginAvailable)
            {
                CopyPlugin();
                if (StoreData is not null && IsMine(root["statusLine"])) RemovePlugin(root, HiddenPluginDir);
                AddPlugin(root);
                any = true;
            }

            if (BridgeAvailable)
            {
                var current = root["statusLine"];
                if (!IsOurs(current))
                {
                    Directory.CreateDirectory(Paths.Data);
                    File.WriteAllText(PreviousPath, current?.ToJsonString() ?? "null");
                }
                else if (StoreData is null && KeptInStoreLine(current) is { } kept)
                {
                    Directory.CreateDirectory(Paths.Data);
                    File.WriteAllText(PreviousPath, kept.ToJsonString());
                }
                var line = new JsonObject { ["type"] = "command", ["command"] = WantedCommand() };
                if (current is JsonObject old && old["padding"] is JsonNode padding) line["padding"] = padding.DeepClone();
                root["statusLine"] = line;
                any = true;
            }

            if (any) Save(root);
            return any;
        }
        catch (Exception e)
        {
            Log.Write("claude code connect failed: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// At every start: refreshes the installed plugin from this version of Ringside, and points
    /// an existing status line at the bridge's current path, e.g. after the app moved. Someone who
    /// linked Claude Code through the status line alone (every 1.x link) also gets the plugin,
    /// since the status line only runs in the terminal and goes quiet everywhere else.
    /// </summary>
    public static void Repair()
    {
        try
        {
            if (Paths.Sandboxed) return;
            var root = Load();
            if (root is null) return;
            if (PluginAvailable && (IsMine(root["statusLine"]) || HasPlugin(root))) CopyPlugin();
            if (Refresh(root)) Save(root);
        }
        catch (Exception e) { Log.Write("claude code repair failed: " + e.Message); }
    }

    /// <summary>The settings half of <see cref="Repair"/>. True when it changed something.</summary>
    internal static bool Refresh(JsonObject root)
    {
        bool linked = IsMine(root["statusLine"]);
        bool changed = linked && StoreData is not null && RemovePlugin(root, HiddenPluginDir);

        if (linked && PluginAvailable && !HasPlugin(root))
        {
            AddPlugin(root);
            changed = true;
        }

        if (linked && BridgeAvailable && root["statusLine"] is JsonObject line)
        {
            string want = WantedCommand();
            if (line["command"]!.GetValue<string>() != want)
            {
                line["command"] = want;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Takes both halves out again and puts back the status line the user had.</summary>
    public static void Disconnect()
    {
        try
        {
            if (Paths.Sandboxed) return;
            var root = Load();
            if (root is null) return;
            bool changed = false;

            bool mine = IsMine(root["statusLine"]);
            if (mine)
            {
                JsonNode? previous = Previous();
                if (previous is null) root.Remove("statusLine");
                else root["statusLine"] = previous;
                changed = true;
            }

            changed |= RemovePlugin(root, PluginDir);
            if (mine && StoreData is not null) changed |= RemovePlugin(root, HiddenPluginDir);

            if (changed) Save(root);
            if (File.Exists(PreviousPath)) File.Delete(PreviousPath);
        }
        catch (Exception e)
        {
            Log.Write("claude code disconnect failed: " + e.Message);
        }
    }

    static bool RemovePlugin(JsonObject root, string dir)
    {
        if (root["env"] is not JsonObject env || env[PluginEnv] is not JsonValue v || !v.TryGetValue(out string? dirs)) return false;
        string? rest = RemoveDir(dirs, dir, Separator);
        if (rest == dirs) return false;
        if (rest is null) env.Remove(PluginEnv);
        else env[PluginEnv] = rest;
        if (env.Count == 0) root.Remove("env");
        return true;
    }

    /// <summary>
    /// Names the plugin folder in Claude Code's settings env. A plugin-dirs value the user already
    /// has, in settings or in their own environment, is kept: the settings value replaces the
    /// environment one when Claude Code starts, so it has to carry both.
    /// </summary>
    static void AddPlugin(JsonObject root)
    {
        var env = root["env"] as JsonObject ?? new JsonObject();
        string? dirs = env[PluginEnv] is JsonValue v && v.TryGetValue(out string? d)
            ? d
            : Environment.GetEnvironmentVariable(PluginEnv);
        env[PluginEnv] = AddDir(dirs, PluginDir, Separator);
        root["env"] = env;
    }

    /// <summary>Copies the shipped plugin into Ringside's data folder, replacing an older copy.</summary>
    static void CopyPlugin()
    {
        if (!Paths.Sandboxed) ClearStoreCopies(Paths.ClaudeStoreRoaming());
        foreach (var file in Directory.EnumerateFiles(PluginSource!, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(PluginDir, Path.GetRelativePath(PluginSource!, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        if (StoreData is null) return;
        // The plugin has to save its readings in the folder this edition reads.
        var hook = Path.Combine(PluginDir, "hooks", "register.js");
        File.WriteAllText(hook, WithStoreFeed(File.ReadAllText(hook), Path.Combine(StoreData, "claude-statusline.json")));
    }

    internal static string WithStoreFeed(string script, string feed) =>
        script.Replace("const storeFeed = null", "const storeFeed = " + JsonValue.Create(feed)!.ToJsonString(), StringComparison.Ordinal);

    /// <summary>
    /// Removes the plugin copy that Ringside, once started from Claude Code inside the Claude app
    /// from the Store, left in that app's own AppData (see <see cref="Paths.ClaudeStoreRoaming"/>).
    /// Claude Code there loads that stale copy in place of this one, finds its module outside the
    /// folder it was told to load, and refuses the plugin, so the meter stops hearing from it.
    /// Runs just before the plugin is copied, so a Ringside started from there gets its copy back.
    /// </summary>
    internal static void ClearStoreCopies(IEnumerable<string> storeRoaming)
    {
        foreach (var roaming in storeRoaming)
        {
            var stale = Path.Combine(roaming, "Ringside", "claude-plugin");
            if (Directory.Exists(stale)) Directory.Delete(stale, recursive: true);
        }
    }

    static JsonObject? Load()
    {
        if (!File.Exists(SettingsPath)) return null;
        var text = File.ReadAllText(SettingsPath);
        if (string.IsNullOrWhiteSpace(text)) return new JsonObject();
        return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) as JsonObject;
    }

    static void Save(JsonObject root)
    {
        // Keep one copy of the file as it was before Ringside first touched it.
        if (File.Exists(SettingsPath))
        {
            var backup = SettingsPath + ".ringside-backup";
            if (!File.Exists(backup)) File.Copy(SettingsPath, backup);
        }
        var tmp = SettingsPath + ".ringside-tmp";
        // Plain quotes and non-ASCII text, so the file still reads like the user wrote it.
        File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        File.Move(tmp, SettingsPath, overwrite: true);
    }
}
