// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace Community.PowerToys.Run.Plugin.KeySeek
{
    /// <summary>
    /// 通过 UI Automation 触发 Office 功能区/菜单命令:
    /// 切到指定标签页 → 按 Path 逐段找控件(精确→前缀→包含) → 中间段展开、末段触发。
    /// 控件树由应用自己暴露,名字即界面中文文字;找不到控件时记录原因、不误触。
    /// </summary>
    public static class UiInvoker
    {
        // 容器类型:路径中间段匹配到它们时只切换搜索范围,不触发
        private static readonly ControlType[] ContainerTypes =
        {
            ControlType.Window, ControlType.Pane, ControlType.Group, ControlType.ToolBar, ControlType.Custom,
        };

        // 值得触发的控件类型(排除纯容器与静态文本)
        private static readonly ControlType[] InvokableTypes =
        {
            ControlType.Button, ControlType.MenuItem, ControlType.SplitButton,
            ControlType.ListItem, ControlType.ComboBox, ControlType.CheckBox,
            ControlType.Hyperlink, ControlType.DataItem, ControlType.RadioButton,
            ControlType.TreeItem, ControlType.TabItem,
        };

        // 同名多匹配时的类型优先级:页面内容控件优先于标题栏菜单等系统杂项
        private static readonly ControlType[] TypePriority =
        {
            ControlType.ListItem, ControlType.TreeItem, ControlType.Button, ControlType.SplitButton,
            ControlType.Hyperlink, ControlType.ComboBox, ControlType.CheckBox, ControlType.DataItem,
            ControlType.RadioButton, ControlType.TabItem, ControlType.MenuItem,
        };

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        public static bool Invoke(IntPtr hwnd, string tab, string tabId, string[] path, string[] ids, out string error)
        {
            error = null;
            if (path == null || path.Length == 0)
            {
                error = "UIA path is not configured";
                return false;
            }

            // 激活尽力而为:UIA 的选择/触发模式不依赖前台窗口
            KeySender.ActivateWindow(hwnd);
            Thread.Sleep(150);
            _ = GetWindowThreadProcessId(hwnd, out uint pid);

            AutomationElement root;
            try
            {
                root = AutomationElement.FromHandle(hwnd);
            }
            catch (Exception ex)
            {
                error = "Failed to connect UIA: " + ex.Message;
                return false;
            }

            // 1. 定位并选中标签页
            AutomationElement scope = root;
            if (!string.IsNullOrEmpty(tab))
            {
                var target = FindTab(root, tab, tabId);
                if (target == null)
                {
                    error = $"Tab \"{tab}\" not found (the app may not have that tab)";
                    return false;
                }

                try
                {
                    var sel = target.GetCurrentPattern(SelectionItemPattern.Pattern) as SelectionItemPattern;
                    sel?.Select();
                }
                catch (Exception ex)
                {
                    error = "Failed to switch tab: " + ex.Message;
                    return false;
                }

                Thread.Sleep(250);

                // 选中标签页让该页内容进入控件树;内容是标签条的兄弟窗格,须从根部搜索
                scope = root;
            }

            // 2. 沿路径逐段走
            var popupScope = scope;
            for (int i = 0; i < path.Length; i++)
            {
                bool isLast = i == path.Length - 1;
                var el = FindSegment(popupScope, pid, path[i], ids != null && i < ids.Length ? ids[i] : null);
                if (el == null)
                {
                    error = $"Control \"{path[i]}\" not found{(i > 0 ? $" (after expanding \"{path[i - 1]}\")" : string.Empty)}";
                    return false;
                }

                if (isLast)
                {
                    return TryInvoke(el, out error);
                }

                if (IsContainer(el))
                {
                    // 容器段(如 Qt 的停靠窗口):只把搜索范围收窄到它内部
                    popupScope = el;
                    continue;
                }

                if (!TryExpand(el, out error))
                {
                    return false;
                }

                Thread.Sleep(200);

                // 展开后的菜单是新的弹出窗口,挂在窗口根部
                popupScope = root;
            }

            return true;
        }

        /// <summary>按名字查找窗口内任意可触发元素并触发(供开始屏幕等场景)。</summary>
        public static bool InvokeFirst(IntPtr hwnd, string name, out string error)
        {
            error = null;
            AutomationElement root;
            try
            {
                root = AutomationElement.FromHandle(hwnd);
            }
            catch (Exception ex)
            {
                error = "Failed to connect UIA: " + ex.Message;
                return false;
            }

            var el = FindByName(root, name);
            if (el == null)
            {
                error = $"Element \"{name}\" not found";
                return false;
            }

            return TryInvoke(el, out error);
        }

        /// <summary>按 AutomationId 精确查找(语言无关,Office 功能区控件均有稳定 ID)。</summary>
        private static AutomationElement FindById(AutomationElement scope, string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            try
            {
                var cond = new PropertyCondition(AutomationElement.AutomationIdProperty, id);
                return scope.FindFirst(TreeScope.Descendants, cond);
            }
            catch
            {
                return null;
            }
        }

        private static AutomationElement FindTab(AutomationElement root, string tab, string tabId)
        {
            // 优先按 AutomationId(语言无关,英文界面同样命中),失败回退按名匹配
            var byId = FindById(root, tabId);
            if (byId != null)
            {
                return byId;
            }

            // Office 的标签页可能暴露为 TabItem 或 ListItem(都在可选项里)
            foreach (var type in new[] { ControlType.TabItem, ControlType.ListItem })
            {
                var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, type);
                var tabs = root.FindAll(TreeScope.Descendants, cond);
                foreach (AutomationElement t in tabs)
                {
                    try
                    {
                        if (t.Current.Name != null && t.Current.Name.Contains(tab))
                        {
                            return t;
                        }
                    }
                    catch
                    {
                        // 元素失效时跳过
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 段查找:主范围快速重试 -> 同进程其他顶层窗口(Qt/OBS 的菜单弹出窗是独立顶层)
        /// -> 主范围滚动兜底(虚拟化列表只有进入视口的项才在控件树里)。总预算约 3 秒。
        /// </summary>
        private static AutomationElement FindSegment(AutomationElement primary, uint pid, string want, string id)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var el = FindById(primary, id) ?? FindByName(primary, want);
                if (el != null)
                {
                    return el;
                }

                Thread.Sleep(350);
            }

            foreach (var h in TopLevelWindowsOf(pid))
            {
                try
                {
                    var wroot = AutomationElement.FromHandle(h);
                    var el = FindById(wroot, id) ?? FindByName(wroot, want);
                    if (el != null)
                    {
                        return el;
                    }
                }
                catch
                {
                    // 窗口失效时跳过
                }
            }

            for (int round = 0; round < 2; round++)
            {
                if (TryScrollDown(primary))
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        var el = FindById(primary, id) ?? FindByName(primary, want);
                        if (el != null)
                        {
                            return el;
                        }

                        Thread.Sleep(250);
                    }
                }
            }

            return null;
        }

        private static List<IntPtr> TopLevelWindowsOf(uint pid)
        {
            var list = new List<IntPtr>();
            try
            {
                EnumWindows(
                    (h, l) =>
                    {
                        _ = GetWindowThreadProcessId(h, out uint p);
                        if (p == pid && IsWindowVisible(h) && !IsIconic(h))
                        {
                            list.Add(h);
                        }

                        return true;
                    },
                    IntPtr.Zero);
            }
            catch
            {
                // 枚举失败时返回空列表
            }

            return list;
        }

        /// <summary>在 scope 子树里找一个可滚动容器并向下滚动一格。</summary>
        private static bool TryScrollDown(AutomationElement scope)
        {
            var all = scope.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            foreach (AutomationElement el in all)
            {
                if (el.TryGetCurrentPattern(ScrollPattern.Pattern, out var pattern))
                {
                    var scroll = (ScrollPattern)pattern;
                    if (scroll.Current.VerticallyScrollable)
                    {
                        scroll.ScrollVertical(ScrollAmount.LargeIncrement);
                        scroll.ScrollVertical(ScrollAmount.LargeIncrement);
                        Thread.Sleep(400);
                        return true;
                    }
                }
            }

            return false;
        }

        private static AutomationElement FindByName(AutomationElement scope, string want)
        {
            // 三级匹配:精确 > 前缀 > 包含(容忍"替换字体..."这类省略号后缀)
            var exact = new List<AutomationElement>();
            var prefix = new List<AutomationElement>();
            var contains = new List<AutomationElement>();
            var all = scope.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            foreach (AutomationElement el in all)
            {
                string name;
                try
                {
                    name = el.Current.Name;
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (!IsInvokableType(el) && !IsContainer(el))
                {
                    continue;
                }

                // 只对叶子控件过滤离屏;容器(如 Qt 停靠窗)常被标记离屏但子树可搜
                if (!IsContainer(el) && el.Current.IsOffscreen)
                {
                    continue;
                }

                if (name.Equals(want, StringComparison.Ordinal))
                {
                    exact.Add(el);
                }
                else if (name.StartsWith(want, StringComparison.Ordinal))
                {
                    prefix.Add(el);
                }
                else if (name.Contains(want))
                {
                    contains.Add(el);
                }
            }

            return PickByType(exact) ?? PickByType(prefix) ?? PickByType(contains);
        }

        private static AutomationElement PickByType(List<AutomationElement> candidates)
        {
            foreach (var type in TypePriority)
            {
                foreach (var el in candidates)
                {
                    try
                    {
                        if (el.Current.ControlType == type)
                        {
                            return el;
                        }
                    }
                    catch
                    {
                        // 元素失效时跳过
                    }
                }
            }

            return candidates.FirstOrDefault();
        }

        private static bool IsContainer(AutomationElement el)
        {
            try
            {
                var ct = el.Current.ControlType;
                return ct != null && ContainerTypes.Contains(ct);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsInvokableType(AutomationElement el)
        {
            try
            {
                var ct = el.Current.ControlType;
                return ct != null && InvokableTypes.Contains(ct);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryInvoke(AutomationElement el, out string error)
        {
            error = null;
            try
            {
                return TryInvokeCore(el, out error);
            }
            catch (Exception ex)
            {
                error = "Invoke failed (element may be stale): " + ex.Message;
                return false;
            }
        }

        private static bool TryInvokeCore(AutomationElement el, out string error)
        {
            error = null;
            object pattern;
            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
            {
                ((InvokePattern)pattern).Invoke();
                return true;
            }

            if (el.TryGetCurrentPattern(TogglePattern.Pattern, out pattern))
            {
                ((TogglePattern)pattern).Toggle();
                return true;
            }

            if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
            {
                ((ExpandCollapsePattern)pattern).Expand(); // 展开即为所求(如打开下拉)
                return true;
            }

            if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern))
            {
                ((SelectionItemPattern)pattern).Select();
                return true;
            }

            error = $"Control \"{el.Current.Name}\" does not support automatic invocation";
            return false;
        }

        private static bool TryExpand(AutomationElement el, out string error)
        {
            error = null;
            try
            {
                return TryExpandCore(el, out error);
            }
            catch (Exception ex)
            {
                error = "Expand failed (element may be stale): " + ex.Message;
                return false;
            }
        }

        private static bool TryExpandCore(AutomationElement el, out string error)
        {
            error = null;
            object pattern;
            if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
            {
                ((ExpandCollapsePattern)pattern).Expand();
                return true;
            }

            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
            {
                ((InvokePattern)pattern).Invoke(); // 部分按钮用点击展开下拉
                return true;
            }

            error = $"Control \"{el.Current.Name}\" cannot be expanded";
            return false;
        }
    }
}
