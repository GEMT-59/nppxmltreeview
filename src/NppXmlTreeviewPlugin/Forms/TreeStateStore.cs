using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Serilog;

namespace NppXmlTreeviewPlugin.Forms
{
    /// <summary>
    ///     The tree states of the files already displayed, kept from one Notepad++ session to the next.
    ///     Only documents that exist on disk are written, the most recently displayed ones first to stay.
    ///     A failure to read or write the file is logged and never stops the plugin.
    /// </summary>
    class TreeStateStore
    {
        private const int MaxFiles = 50;
        private const int FormatVersion = 1;

        private readonly string _storePath;
        private readonly ILogger _logger;

        // Most recently displayed last.
        private readonly List<KeyValuePair<string, TreeState>> _states = new List<KeyValuePair<string, TreeState>>();

        private TreeStateStore(string storePath, ILogger logger)
        {
            _storePath = storePath;
            _logger = logger;
        }

        public static TreeStateStore Load(string storePath, ILogger logger)
        {
            var store = new TreeStateStore(storePath, logger);
            try
            {
                if (!File.Exists(storePath))
                {
                    return store;
                }

                using (var reader = new BinaryReader(File.OpenRead(storePath), Encoding.UTF8))
                {
                    if (reader.ReadInt32() != FormatVersion)
                    {
                        return store;
                    }

                    for (var count = reader.ReadInt32(); count > 0; count--)
                    {
                        var file = reader.ReadString();
                        store._states.Add(new KeyValuePair<string, TreeState>(file, TreeState.Read(reader)));
                    }
                }
            }
            catch (Exception exception)
            {
                logger.Warning(exception, exception.Message);
                store._states.Clear();
            }
            return store;
        }

        public bool TryGet(string file, out TreeState state)
        {
            var index = IndexOf(file);
            state = index < 0 ? null : _states[index].Value;
            return index >= 0;
        }

        public void Set(string file, TreeState state)
        {
            var index = IndexOf(file);
            if (index >= 0)
            {
                _states.RemoveAt(index);
            }
            _states.Add(new KeyValuePair<string, TreeState>(file, state));
        }

        public void Clear()
        {
            _states.Clear();
        }

        public void Save()
        {
            try
            {
                // A document never saved only has a tab name, which another document will reuse.
                var kept = _states.Where(x => Path.IsPathRooted(x.Key) && File.Exists(x.Key)).ToList();
                if (kept.Count > MaxFiles)
                {
                    kept.RemoveRange(0, kept.Count - MaxFiles);
                }

                // Written aside first, so that an interrupted write does not destroy the previous file.
                var temporaryPath = _storePath + ".tmp";
                using (var writer = new BinaryWriter(File.Create(temporaryPath), Encoding.UTF8))
                {
                    writer.Write(FormatVersion);
                    writer.Write(kept.Count);
                    foreach (var pair in kept)
                    {
                        writer.Write(pair.Key);
                        pair.Value.Write(writer);
                    }
                }

                if (File.Exists(_storePath))
                {
                    File.Replace(temporaryPath, _storePath, null);
                }
                else
                {
                    File.Move(temporaryPath, _storePath);
                }
            }
            catch (Exception exception)
            {
                _logger.Warning(exception, exception.Message);
            }
        }

        private int IndexOf(string file)
        {
            return _states.FindIndex(x => string.Equals(x.Key, file, StringComparison.OrdinalIgnoreCase));
        }
    }
}
