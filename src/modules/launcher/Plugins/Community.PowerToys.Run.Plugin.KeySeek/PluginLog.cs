// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;

namespace Community.PowerToys.Run.Plugin.KeySeek
{
    /// <summary>极简日志,便于确认插件是否被启动器加载(不依赖任何日志框架)。</summary>
    public static class PluginLog
    {
        private static readonly string LogFilePath =
            Environment.GetEnvironmentVariable("KEYSEEK_LOG")
            ?? Path.Combine(Path.GetTempPath(), "keyseek-plugin.log");

        public static void Write(string line)
        {
            try
            {
                File.AppendAllText(LogFilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ", CultureInfo.InvariantCulture) + line + Environment.NewLine);
            }
            catch
            {
                // 日志写入失败时静默忽略
            }
        }
    }
}
