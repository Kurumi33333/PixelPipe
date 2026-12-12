using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>One JSON save slot in persistentDataPath. Written atomically (tmp then replace); a missing or broken file simply means a new game.</summary>
    public class SaveService
    {
        readonly GameState state; readonly string path;
        public SaveService(GameState state) { this.state = state; path = Path.Combine(Application.persistentDataPath, "save.json"); }

        public bool Exists => File.Exists(path);
        public string Path_ => path;

        public bool Load()
        {
            try { if (!File.Exists(path)) return false; state.FromJson(File.ReadAllText(path)); return true; }
            catch (System.Exception e) { Debug.LogWarning("[Save] load failed: " + e.Message); return false; }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)); var tmp = path + ".tmp";
                File.WriteAllText(tmp, state.ToJson()); if (File.Exists(path)) File.Delete(path); File.Move(tmp, path);
            }
            catch (System.Exception e) { Debug.LogWarning("[Save] save failed: " + e.Message); }
        }

        static readonly object writeLock = new object();

        /// <summary>Serialises on the caller's thread (cheap) and writes the file on a worker: the synchronous write stalled the frame
        /// by 100+ ms every time a kill fired a story flag (disk + antivirus). Use <see cref="Save"/> where the write must finish (quit).</summary>
        public void SaveAsync()
        {
            string json; try { json = state.ToJson(); } catch (System.Exception e) { Debug.LogWarning("[Save] serialise failed: " + e.Message); return; }
            System.Threading.Tasks.Task.Run(() =>
            {
                lock (writeLock)
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path)); var tmp = path + ".tmp";
                        File.WriteAllText(tmp, json); if (File.Exists(path)) File.Delete(path); File.Move(tmp, path);
                    }
                    catch (System.Exception e) { Debug.LogWarning("[Save] save failed: " + e.Message); }
                }
            });
        }

        public void Delete() { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    }
}
