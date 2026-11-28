// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Community.PowerToys.Run.Plugin.KeySeek
{
    /// <summary>最近一次(非启动器)前台应用快照。</summary>
    public sealed class ForegroundApp
    {
        public IntPtr Hwnd { get; set; }

        public string ProcessName { get; set; }

        public string Title { get; set; }

        public override string ToString() => $"{ProcessName} ({Title})";
    }
}
