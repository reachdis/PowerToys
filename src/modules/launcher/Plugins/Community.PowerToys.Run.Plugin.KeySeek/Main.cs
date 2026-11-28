// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Community.PowerToys.Run.Plugin.KeySeek.Properties;
using Wox.Plugin;

namespace Community.PowerToys.Run.Plugin.KeySeek
{
    /// <summary>
    /// PowerToys Run 插件:搜索"当前聚焦应用"的命令快捷键,点击后把键位模拟发送给该应用。
    /// 无前缀全局搜索 → 只返回当前前台应用的匹配项;
    /// "hk" 前缀 → 浏览当前应用全部快捷键(空查询)或搜索。
    /// </summary>
    public class Main : IPlugin, IContextMenu
    {
        private const string IconDark = "Images\\app.dark.png";
        private const int MaxResults = 9;

        private static readonly CompositeFormat HintAppNotCataloguedFormat = CompositeFormat.Parse(Resources.wox_plugin_keyseek_hint_app_not_catalogued);
        private static readonly CompositeFormat HintNoMatchFormat = CompositeFormat.Parse(Resources.wox_plugin_keyseek_hint_no_match);
        private static readonly CompositeFormat HintTotalFormat = CompositeFormat.Parse(Resources.wox_plugin_keyseek_hint_total);

        /// <summary>启动器用此静态属性校验插件身份,必须与 plugin.json 的 ID 一致。</summary>
        public static string PluginID => "6E1F2A34-9C0D-4B7A-8E52-3D91C2F4A7B8";

        private PluginInitContext _ctx;
        private Db _db;
        private static ForegroundTracker _tracker;

        public string Name => Resources.wox_plugin_keyseek_plugin_name;

        public string Description => Resources.wox_plugin_keyseek_plugin_description;

        /// <summary>插件安装目录(AppContext.BaseDirectory 指向 PowerToys 根目录,不能用)。</summary>
        internal static string PluginDir => Path.GetDirectoryName(typeof(Main).Assembly.Location);

        public string IconPath => Path.Combine(PluginDir, IconDark);

        public void Init(PluginInitContext context)
        {
            _ctx = context;
            try
            {
                _db = Db.LoadAll(Path.Combine(PluginDir, "data"));
            }
            catch (Exception ex)
            {
                _db = new Db();
                PluginLog.Write("Init: failed to load data " + ex);
            }

            _tracker ??= new ForegroundTracker();
            PluginLog.Write($"Init ok: datasets={_db.Count}, dir={PluginDir}, pid={Environment.ProcessId}");
        }

        public List<Result> Query(Query query)
        {
            var results = new List<Result>();
            try
            {
                bool keywordScope = !string.IsNullOrEmpty(query.ActionKeyword);
                string search = query.Search?.Trim() ?? string.Empty;

                var app = _tracker?.LastApp();
                if (app == null)
                {
                    if (keywordScope)
                    {
                        AddHint(results, Resources.wox_plugin_keyseek_hint_no_focused_app);
                    }

                    return results;
                }

                var ds = _db?.ForProcess(app.ProcessName);
                if (ds == null)
                {
                    if (keywordScope)
                    {
                        AddHint(results, string.Format(CultureInfo.CurrentCulture, HintAppNotCataloguedFormat, app.ProcessName, string.Join(", ", _db.AppNames())));
                    }

                    return results;
                }

                // 全局无前缀搜索设分数门槛(精确/拼音全拼才出现),hk 前缀模式放行模糊结果
                var matched = keywordScope
                    ? ds.Search(search, MaxResults)
                    : ds.Search(search, MaxResults, minScore: 8);
                if (matched.Count == 0)
                {
                    if (keywordScope)
                    {
                        AddHint(results, string.Format(CultureInfo.CurrentCulture, HintNoMatchFormat, search, ds.DisplayNameForUi));
                    }

                    return results;
                }

                foreach (var cmd in matched)
                {
                    results.Add(MakeResult(cmd, app, ds.DisplayName));
                }

                if (keywordScope && search.Length == 0)
                {
                    var total = ds.Commands.Count;
                    if (total > matched.Count)
                    {
                        AddHint(results, string.Format(CultureInfo.CurrentCulture, HintTotalFormat, total, ds.DisplayNameForUi));
                    }
                }
            }
            catch (Exception ex)
            {
                PluginLog.Write("Query exception: " + ex);
            }

            return results;
        }

        private static bool IsZhUi => CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.Ordinal);

        /// <summary>按 UI 语言取双语 name 的单语部分:"顶端对齐 (Top Align)" → zh:"顶端对齐" / en:"Top Align"。</summary>
        private static string LocalizedName(string name)
        {
            var m = Regex.Match(name ?? string.Empty, @"^(.*?)\s*\(([^)]+)\)\s*$");
            if (!m.Success)
            {
                return name ?? string.Empty;
            }

            return IsZhUi ? m.Groups[1].Value.TrimEnd() : m.Groups[2].Value;
        }

        /// <summary>按 UI 语言取执行说明(英文界面用 noteEn,缺译回退 note)。</summary>
        private static string LocalizedNote(Command cmd)
        {
            return IsZhUi || string.IsNullOrEmpty(cmd.NoteEn) ? cmd.Note : cmd.NoteEn;
        }

        /// <summary>按 UI 语言取"标签页 ▸ 路径"完整文本(复制菜单路径用)。</summary>
        private static string CopyPathText(Command cmd)
        {
            string tab = IsZhUi || string.IsNullOrEmpty(cmd.TabEn) ? cmd.Tab : cmd.TabEn;
            string path = !IsZhUi && cmd.PathEn != null && cmd.PathEn.Length == cmd.Path.Length
                ? string.Join(" ▸ ", cmd.PathEn)
                : string.Join(" ▸ ", cmd.Path);
            return tab + " ▸ " + path;
        }

        private Result MakeResult(Command cmd, ForegroundApp app, string appName)
        {
            string note = LocalizedNote(cmd);
            string subtitle;
            if (cmd.IsUia)
            {
                string pathText = !IsZhUi && cmd.PathEn != null && cmd.PathEn.Length == cmd.Path.Length
                    ? string.Join(" ▸ ", cmd.PathEn)
                    : string.Join(" ▸ ", cmd.Path);
                subtitle = pathText + (string.IsNullOrEmpty(note) ? string.Empty : $"    ·    {note}");
            }
            else
            {
                subtitle = $"{cmd.Keys}" + (string.IsNullOrEmpty(note) ? string.Empty : $"    ·    {note}");
            }

            return new Result
            {
                Title = LocalizedName(cmd.Name),
                SubTitle = subtitle,
                IcoPath = IconPath,
                Score = 10,
                ContextData = cmd,
                Action = _ =>
                {
                    try
                    {
                        if (cmd.IsUia)
                        {
                            PluginLog.Write($"Invoke (UIA): {string.Join("/", cmd.Path)} @ {app.ProcessName}");
                            bool ok = UiInvoker.Invoke(app.Hwnd, cmd.Tab, cmd.TabId, cmd.Path, cmd.Ids, out var uiaError);
                            if (!ok)
                            {
                                PluginLog.Write("UIA invoke failed: " + uiaError);
                                return false;
                            }
                        }
                        else
                        {
                            PluginLog.Write($"Execute: {cmd.Name} -> {cmd.Keys} @ {app.ProcessName}");
                            bool ok = KeySender.SendTo(app.Hwnd, cmd.Keys, out var error);
                            if (!ok)
                            {
                                PluginLog.Write("Execute failed: " + error);
                                return false;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        PluginLog.Write("Execute exception: " + ex);
                        return false;
                    }

                    return true;
                },
            };
        }

        private void AddHint(List<Result> results, string text)
        {
            results.Add(new Result
            {
                Title = text,
                SubTitle = "KeySeek",
                IcoPath = IconPath,
                Score = 1,
            });
        }

        public List<ContextMenuResult> LoadContextMenus(Result selectedResult)
        {
            var list = new List<ContextMenuResult>();
            if (selectedResult?.ContextData is Command cmd)
            {
                string copyText = cmd.Keys.Length > 0 ? cmd.Keys : (cmd.IsUia ? CopyPathText(cmd) : string.Empty);
                list.Add(new ContextMenuResult
                {
                    Title = cmd.Keys.Length > 0 ? Resources.wox_plugin_keyseek_context_copy_shortcut : Resources.wox_plugin_keyseek_context_copy_menu_path,
                    Glyph = "\uE8C8",
                    Action = _ =>
                    {
                        try
                        {
                            KeySender.CopyText(copyText);
                            return true;
                        }
                        catch (Exception ex)
                        {
                            PluginLog.Write("Copy failed: " + ex);
                            return false;
                        }
                    },
                });
            }

            return list;
        }
    }
}
