// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Community.PowerToys.Run.Plugin.KeySeek
{
    /// <summary>一条命令:原生快捷键或 UIA 菜单路径。</summary>
    public sealed class Command
    {
        public string Name { get; set; } = string.Empty;

        public string Keys { get; set; } = string.Empty;

        public string[] Keywords { get; set; } = Array.Empty<string>();

        public string Note { get; set; } = string.Empty;

        public string NoteEn { get; set; } = string.Empty;

        /// <summary>无原生快捷键的命令:通过 UIA 在功能区触发。Tab=所在标签页;Path=控件名逐段路径。</summary>
        public string Tab { get; set; } = string.Empty;

        public string TabEn { get; set; } = string.Empty;

        public string[] Path { get; set; } = Array.Empty<string>();

        public string[] PathEn { get; set; } = Array.Empty<string>();

        // 语言无关的 AutomationId:TabId 对应标签页;Ids 与 Path 一一对应,空串表示该段无 ID(回退按名匹配)。
        public string TabId { get; set; } = string.Empty;

        public string[] Ids { get; set; } = Array.Empty<string>();

        public bool IsUia => Keys.Length == 0 && Path.Length > 0;
    }
}
