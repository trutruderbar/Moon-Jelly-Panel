using System.Collections.Generic;
using System.Linq;

namespace JellyPanel
{
    /// <summary>Bound both artwork bytes and the metadata that points to them.</summary>
    sealed class ArtworkCache
    {
        sealed class Entry { public byte[] Bytes; public string Type; }
        readonly object gate = new object();
        readonly int imageLimit, trackLimit;
        readonly Dictionary<string, Entry> images = new Dictionary<string, Entry>();
        readonly Dictionary<string, string> tracks = new Dictionary<string, string>();
        readonly LinkedList<string> imageOrder = new LinkedList<string>(), trackOrder = new LinkedList<string>();
        public ArtworkCache(int imageLimit = 24, int trackLimit = 128) { this.imageLimit = imageLimit; this.trackLimit = trackLimit; }
        public int ImageCount { get { lock (gate) return images.Count; } }
        public int TrackCount { get { lock (gate) return tracks.Count; } }
        static void Touch(LinkedList<string> order, string key) { order.Remove(key); order.AddLast(key); }
        public string ForTrack(string track)
        {
            lock (gate)
            {
                string key;
                if (!tracks.TryGetValue(track, out key) || !images.ContainsKey(key)) return null;
                Touch(trackOrder, track); Touch(imageOrder, key);
                return key;
            }
        }
        public void Put(string track, string key, byte[] bytes, string type)
        {
            lock (gate)
            {
                images[key] = new Entry { Bytes = bytes, Type = type };
                tracks[track] = key;
                Touch(imageOrder, key); Touch(trackOrder, track);
                while (imageOrder.Count > imageLimit)
                {
                    var old = imageOrder.First.Value;
                    imageOrder.RemoveFirst(); images.Remove(old);
                    foreach (var name in tracks.Where(t => t.Value == old).Select(t => t.Key).ToArray()) { tracks.Remove(name); trackOrder.Remove(name); }
                }
                while (trackOrder.Count > trackLimit) { tracks.Remove(trackOrder.First.Value); trackOrder.RemoveFirst(); }
            }
        }
        public byte[] Get(string key, out string type)
        {
            lock (gate)
            {
                type = null;
                Entry entry;
                if (key == null || !images.TryGetValue(key, out entry)) return null;
                Touch(imageOrder, key);
                type = entry.Type;
                return entry.Bytes;
            }
        }
        public void Clear() { lock (gate) { images.Clear(); tracks.Clear(); imageOrder.Clear(); trackOrder.Clear(); } }
    }
}
