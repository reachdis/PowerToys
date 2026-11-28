// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Community.PowerToys.Run.Plugin.KeySeek
{
    /// <summary>
    /// 把 "Ctrl+Shift+S"、"G, X"、"Numpad0" 这类键位串解析成 VK 并用 SendInput 发给目标窗口。
    /// 逗号分隔表示先后发送的多个按键段落(如 Blender 的 G 再 X)。
    /// </summary>
    public static class KeySender
    {
        private const uint InputKeyboard = 1;

        private const uint KeyEventfExtendedKey = 0x0001;

        private const uint KeyEventfKeyUp = 0x0002;

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint n, INPUT[] inputs, int size);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool OpenClipboard(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll")]
        private static extern IntPtr SetClipboardData(uint format, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr h);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr h);

        /// <summary>把键位串发送到指定窗口;返回 false 时 error 给出原因。</summary>
        public static bool SendTo(IntPtr hwnd, string keys, out string error)
        {
            error = null;
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            {
                error = "Target window is no longer valid";
                return false;
            }

            if (!TryParseSequence(keys, out var chords, out error))
            {
                return false;
            }

            if (!FocusWindow(hwnd))
            {
                error = "Failed to bring the target window to the foreground";
                return false;
            }

            foreach (var chord in chords)
            {
                if (!SendChord(chord, out error))
                {
                    return false;
                }

                Thread.Sleep(70); // 连续段落(如 G, X)之间给应用一点处理时间
            }

            return true;
        }

        /// <summary>把窗口调到前台并等待获得焦点(供测试等场景使用)。</summary>
        public static bool ActivateWindow(IntPtr hwnd) => FocusWindow(hwnd);

        /// <summary>把目标窗口调到前台并等待其真正获得焦点。</summary>
        private static bool FocusWindow(IntPtr hwnd)
        {
            // 已经是前台(用户刚从该应用呼出搜索栏的常见情况)直接返回
            if (GetForegroundWindow() == hwnd)
            {
                return true;
            }

            SetForegroundWindow(hwnd);
            for (int i = 0; i < 6 && GetForegroundWindow() != hwnd; i++)
            {
                Thread.Sleep(50);
                SetForegroundWindow(hwnd);
            }

            if (GetForegroundWindow() == hwnd)
            {
                return true;
            }

            // 后台线程的 SetForegroundWindow 可能被系统拒绝,用 AttachThreadInput 兜底
            IntPtr fg = GetForegroundWindow();
            uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
            uint targetThread = GetWindowThreadProcessId(hwnd, out _);
            uint mine = GetCurrentThreadId();
            AttachThreadInput(mine, fgThread, true);
            AttachThreadInput(mine, targetThread, true);
            SetForegroundWindow(hwnd);
            AttachThreadInput(mine, fgThread, false);
            AttachThreadInput(mine, targetThread, false);

            for (int i = 0; i < 4 && GetForegroundWindow() != hwnd; i++)
            {
                Thread.Sleep(50);
            }

            return GetForegroundWindow() == hwnd;
        }

        private static bool TryParseSequence(string keys, out Chord[] chords, out string error)
        {
            chords = null;
            error = null;
            if (string.IsNullOrWhiteSpace(keys))
            {
                error = "Key sequence is empty";
                return false;
            }

            var list = new List<Chord>();
            foreach (var part in keys.Split(','))
            {
                var chord = part.Trim();
                if (chord.Length == 0)
                {
                    continue;
                }

                if (!TryParseChord(chord, out var c, out error))
                {
                    return false;
                }

                list.Add(c);
            }

            if (list.Count == 0)
            {
                error = "Key sequence is empty";
                return false;
            }

            chords = list.ToArray();
            return true;
        }

        private static bool TryParseChord(string chord, out Chord c, out string error)
        {
            c = new Chord();
            error = null;

            var tokens = chord.Split('+');
            var mods = new List<ushort>();
            for (int i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i].Trim();
                if (token.Length == 0)
                {
                    error = $"Invalid key format: {chord}";
                    return false;
                }

                bool isLast = i == tokens.Length - 1;
                ushort vk = MapToken(token, out bool isModifier, out bool extended);
                if (vk == 0)
                {
                    error = $"Unrecognized key: {token}";
                    return false;
                }

                if (!isLast && !isModifier)
                {
                    error = $"Non-modifier key {token} must be the last key in the chord: {chord}";
                    return false;
                }

                if (isLast && isModifier && mods.Count > 0)
                {
                    // "Ctrl+Shift" 这类以修饰键结尾:把最后一个修饰键当主键敲一下
                    c.Key = vk;
                }
                else if (isLast)
                {
                    c.Key = vk;
                    c.Extended = extended;
                }
                else
                {
                    mods.Add(vk);
                }
            }

            c.Mods = mods.ToArray();
            return true;
        }

        private static ushort MapToken(string token, out bool isModifier, out bool extended)
        {
            isModifier = false;
            extended = false;
            var t = token.Trim().ToLowerInvariant();

            switch (t)
            {
                case "ctrl": case "control": isModifier = true; return 0x11;
                case "alt": case "menu": isModifier = true; return 0x12;
                case "shift": isModifier = true; return 0x10;
                case "win": case "windows": case "meta": isModifier = true; return 0x5B;
                case "esc": case "escape": return 0x1B;
                case "enter": case "return": return 0x0D;
                case "tab": return 0x09;
                case "space": case "spacebar": return 0x20;
                case "backspace": case "back": return 0x08;
                case "delete": case "del": extended = true; return 0x2E;
                case "insert": case "ins": extended = true; return 0x2D;
                case "home": extended = true; return 0x24;
                case "end": extended = true; return 0x23;
                case "pageup": case "pgup": extended = true; return 0x21;
                case "pagedown": case "pgdn": extended = true; return 0x22;
                case "up": extended = true; return 0x26;
                case "down": extended = true; return 0x28;
                case "left": extended = true; return 0x25;
                case "right": extended = true; return 0x27;
                case ".": return 0xBE;
                case ",": return 0xBC;
                case "-": return 0xBD;
                case "=": return 0xBB;
                case "[": return 0xDB;
                case "]": return 0xDD;
                case "/": return 0xBF;
                case "\\": return 0xDC;
                case ";": return 0xBA;
                case "'": return 0xDE;
                case "`": return 0xC0;
            }

            if (t.Length == 1)
            {
                char ch = char.ToUpperInvariant(t[0]);
                if (ch >= 'A' && ch <= 'Z')
                {
                    return (ushort)ch;
                }

                if (ch >= '0' && ch <= '9')
                {
                    return (ushort)ch;
                }

                return 0;
            }

            if (t.Length >= 2 && (t[0] == 'f' || t[0] == 'F') && ushort.TryParse(t.AsSpan(1), out var fn) && fn >= 1 && fn <= 24)
            {
                return (ushort)(0x70 + fn - 1);
            }

            if (t.Length == 7 && t.StartsWith("numpad", StringComparison.Ordinal) && char.IsDigit(t[6]))
            {
                return (ushort)(0x60 + (t[6] - '0'));
            }

            return 0;
        }

        private static bool SendChord(Chord c, out string error)
        {
            error = null;
            var inputs = new List<INPUT>();

            foreach (var mod in c.Mods)
            {
                inputs.Add(Key(mod, down: true));
            }

            if (c.Key != 0)
            {
                inputs.Add(Key(c.Key, down: true, c.Extended));
                inputs.Add(Key(c.Key, down: false, c.Extended));
            }

            for (int i = c.Mods.Length - 1; i >= 0; i--)
            {
                inputs.Add(Key(c.Mods[i], down: false));
            }

            var arr = inputs.ToArray();
            uint sent = SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
            if (sent != arr.Length)
            {
                error = "SendInput was blocked by the system";
                return false;
            }

            return true;
        }

        private static INPUT Key(ushort vk, bool down, bool extended = false)
        {
            uint flags = 0;
            if (extended)
            {
                flags |= KeyEventfExtendedKey;
            }

            if (!down)
            {
                flags |= KeyEventfKeyUp;
            }

            return new INPUT
            {
                Type = InputKeyboard,
                U = new InputUnion
                {
                    Ki = new KeyboardInput
                    {
                        VirtualKey = vk,
                        ScanCode = 0,
                        Flags = flags,
                        Time = 0,
                        ExtraInfo = IntPtr.Zero,
                    },
                },
            };
        }

        /// <summary>把文本复制到剪贴板(Win32 实现,零依赖)。</summary>
        public static bool CopyText(string text)
        {
            if (!OpenClipboard(IntPtr.Zero))
            {
                return false;
            }

            try
            {
                EmptyClipboard();
                var chars = Encoding.Unicode.GetBytes(text + "\0");
                IntPtr h = GlobalAlloc(0x0002 /*GMEM_MOVEABLE*/, (UIntPtr)chars.Length);
                if (h == IntPtr.Zero)
                {
                    return false;
                }

                IntPtr p = GlobalLock(h);
                if (p == IntPtr.Zero)
                {
                    return false;
                }

                Marshal.Copy(chars, 0, p, chars.Length);
                GlobalUnlock(h);
                if (SetClipboardData(13 /*CF_UNICODETEXT*/, h) == IntPtr.Zero)
                {
                    return false;
                }

                return true;
            }
            finally
            {
                CloseClipboard();
            }
        }

        private sealed class Chord
        {
            public ushort[] Mods { get; set; } = Array.Empty<ushort>();

            public ushort Key { get; set; }

            public bool Extended { get; set; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            public ushort VirtualKey;
            public ushort ScanCode;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int Dx;
            public int Dy;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HardwareInput
        {
            public uint Message;
            public ushort WParamL;
            public ushort WParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public MouseInput Mi;

            [FieldOffset(0)]
            public KeyboardInput Ki;

            [FieldOffset(0)]
            public HardwareInput Hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint Type;
            public InputUnion U;
        }
    }
}
