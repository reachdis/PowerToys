// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Community.PowerToys.Run.Plugin.KeySeek
{
    /// <summary>加载并检索各应用的快捷键数据集。</summary>
    public sealed class Db
    {
        private readonly List<AppDataset> _datasets = new List<AppDataset>();

        public static Db LoadAll(string dataDir)
        {
            var db = new Db();
            if (!Directory.Exists(dataDir))
            {
                PluginLog.Write($"Db: data directory not found {dataDir}");
                return db;
            }

            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            };

            foreach (var file in Directory.GetFiles(dataDir, "*.json"))
            {
                try
                {
                    var ds = JsonSerializer.Deserialize<AppDataset>(File.ReadAllText(file), options);
                    if (ds?.Commands == null || ds.Commands.Count == 0)
                    {
                        continue;
                    }

                    ds.Processes = ds.Processes.Select(p => p.ToLowerInvariant()).ToArray();
                    db._datasets.Add(ds);
                }
                catch (Exception ex)
                {
                    PluginLog.Write($"Db: failed to parse {file}: {ex.Message}");
                }
            }

            PluginLog.Write($"Db: loaded {db._datasets.Count} datasets, {db._datasets.Sum(d => d.Commands.Count)} commands in total");
            return db;
        }

        public int Count => _datasets.Count;

        public IEnumerable<string> AppNames() => _datasets.Select(d => d.DisplayNameForUi);

        public IEnumerable<AppDataset> Datasets() => _datasets;

        /// <summary>按进程名(如 powerpnt.exe)取数据集。</summary>
        public AppDataset ForProcess(string processName)
        {
            if (string.IsNullOrEmpty(processName))
            {
                return null;
            }

            processName = processName.ToLowerInvariant();
            return _datasets.FirstOrDefault(d => d.Processes.Contains(processName));
        }
    }
}
