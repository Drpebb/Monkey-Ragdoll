// Every emote there is: the built-in ones (packed into the mod as "emotes.bin") and your own, one small file each.
//
// emotes.bin: "MREB", int32 how many, then that many records.   A file of yours (*.mre): "MRE1", then one record.
// A record, little endian: length byte + id (utf8), length byte + name (utf8), flags (1 loop, 2 by walking, 4 hand turns),
// float32 frames a second, int32 frames, int32 packed length, then the frames packed with deflate (Emote.Wide int16 each).

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace MonkeyRagdoll
{
    internal static class EmoteBook
    {
        public static readonly List<Emote> All = new List<Emote>();  // built-in first, then your own, newest last

        private const float Longest = 60f;                           // seconds
        private const int MostPacked = 8 << 20, MostName = 40;
        private static readonly Dictionary<string, string> _files = new Dictionary<string, string>();      // your own: id -> its file
        private static string _folder;
        private static Action<string> _say = s => { };

        public static void Load(string folder, Action<string> say)
        {
            All.Clear(); _files.Clear();
            _folder = folder; _say = say ?? (s => { });
            int built = 0;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("emotes.bin"))
                    if (s == null) _say("Emotes: none are built into this version.");
                    else using (MemoryStream all = new MemoryStream()) { s.CopyTo(all); built = LoadPack(all.ToArray()); }
            }
            catch (Exception ex) { _say("Emotes: the built-in ones could not be read (" + ex.Message + ")."); }
            try
            {
                if (Directory.Exists(folder))
                {
                    string[] files = Directory.GetFiles(folder, "*.mre");
                    Array.Sort(files, (a, b) => { int c = File.GetCreationTimeUtc(a).CompareTo(File.GetCreationTimeUtc(b)); return c != 0 ? c : string.CompareOrdinal(a, b); });
                    foreach (string f in files) LoadFile(f);
                }
            }
            catch (Exception ex) { _say("Emotes: your own could not be read (" + ex.Message + ")."); }
            _say("Emotes: " + built + " built in, " + (All.Count - built) + " of your own.");
        }

        // The built-in ones. A bad one is left out; when the end of a record cannot be found, the rest is left out too.
        internal static int LoadPack(byte[] pack)
        {
            int built = 0, n = 0, count = 0;
            try
            {
                using (BinaryReader r = new BinaryReader(new MemoryStream(pack)))
                {
                    if (!Starts(r, "MREB")) throw new InvalidDataException("not an emote pack");
                    count = r.ReadInt32();
                    if (count < 0 || count > 5000) throw new InvalidDataException("says it holds " + count + " emotes");
                    for (; n < count; n++)
                    {
                        Emote e = Read(r, out string bad);
                        if (bad != null) { _say("Emotes: built-in " + (n + 1) + (e != null && e.Name.Length > 0 ? " (" + e.Name + ")" : "") + " left out: " + bad + "."); continue; }
                        if (Find(e.Id) != null) { _say("Emotes: built-in " + (n + 1) + " left out: there are two called " + e.Id + "."); continue; }
                        All.Add(e); built++;
                    }
                }
            }
            catch (Exception ex) { _say("Emotes: the built-in ones stop at " + (n + 1) + " of " + count + " (" + ex.Message + ")."); }
            return built;
        }

        private static void LoadFile(string path)
        {
            string name = Path.GetFileName(path);
            try
            {
                if (new FileInfo(path).Length > MostPacked + 1024) { _say("Emotes: " + name + " left out: far too big."); return; }
                Emote e; string bad;
                using (BinaryReader r = new BinaryReader(new MemoryStream(File.ReadAllBytes(path))))
                {
                    if (!Starts(r, "MRE1")) { _say("Emotes: " + name + " left out: not an emote."); return; }
                    e = Read(r, out bad);
                }
                if (bad != null) { _say("Emotes: " + name + " left out: " + bad + "."); return; }
                e.Mine = true;
                if (Find(e.Id) != null) e.Id = FreshId();                // a copy of another file: its own id, so both can be used
                All.Add(e); _files[e.Id] = path;
            }
            catch (Exception ex) { _say("Emotes: " + name + " left out: " + ex.Message); }
        }

        public static Emote Find(string id)
        {
            if (id != null) for (int i = 0; i < All.Count; i++) if (All[i].Id == id) return All[i];
            return null;
        }

        /// <summary>Your own: writes its file and adds it to All (or replaces the one with the same Id).</summary>
        public static bool Save(Emote e)
        {
            if (e == null || string.IsNullOrEmpty(_folder)) return false;
            Emote old = Find(e.Id);
            if (old != null && !old.Mine) { _say("Emotes: not saved, " + e.Id + " is a built-in one."); return false; }
            e.Name = Short(e.Name);
            string bad = Wrong(e) ?? (e.Id.Length == 0 || Encoding.UTF8.GetByteCount(e.Id) > 100 ? "it has no usable id" : null);
            if (bad != null) { _say("Emotes: " + e.Name + " was not saved: " + bad + "."); return false; }
            if (!_files.TryGetValue(e.Id, out string path))
            {
                path = Path.Combine(_folder, FileName(e.Id) + ".mre");
                for (int n = 2; File.Exists(path); n++) path = Path.Combine(_folder, FileName(e.Id) + "-" + n + ".mre");      // somebody else's file: left alone
            }
            string fresh = path + ".new";
            try
            {
                Directory.CreateDirectory(_folder);
                // First the whole new file next to it, then the two change places: a crash in between never costs you the old one.
                using (FileStream f = new FileStream(fresh, FileMode.Create, FileAccess.Write))
                using (BinaryWriter w = new BinaryWriter(f)) { w.Write(Encoding.ASCII.GetBytes("MRE1")); Write(w, e); w.Flush(); f.Flush(true); }
                if (File.Exists(path)) File.Replace(fresh, path, null); else File.Move(fresh, path);
            }
            catch (Exception ex)
            {
                _say("Emotes: " + e.Name + " was not saved (" + ex.Message + ").");
                try { if (File.Exists(fresh)) File.Delete(fresh); } catch { }
                return false;
            }
            e.Mine = true;
            _files[e.Id] = path;
            int at = old != null ? All.IndexOf(old) : -1;
            if (at >= 0) All[at] = e; else All.Add(e);
            return true;
        }

        public static void Delete(string id)
        {
            Emote e = Find(id);
            if (e == null || !e.Mine) return;
            try { if (_files.TryGetValue(id, out string path) && File.Exists(path)) File.Delete(path); }
            catch (Exception ex) { _say("Emotes: " + e.Name + " could not be deleted (" + ex.Message + ")."); return; }
            _files.Remove(id);
            All.Remove(e);
        }

        public static void Rename(string id, string name)
        {
            Emote e = Find(id);
            name = Short(name);
            if (e == null || !e.Mine || name.Length == 0 || e.Name == name) return;
            string was = e.Name;
            e.Name = name;
            if (!Save(e)) e.Name = was;
        }

        public static string FreshId()
        {
            for (int n = 1; ; n++)
            {
                string id = "my-" + n;
                if (Find(id) == null && (string.IsNullOrEmpty(_folder) || !File.Exists(Path.Combine(_folder, id + ".mre")))) return id;
            }
        }

        // ------------------------------------------------------------------ one record

        private static bool Starts(BinaryReader r, string with)
        {
            byte[] b = r.ReadBytes(4);
            return b.Length == 4 && Encoding.ASCII.GetString(b) == with;
        }

        private static string Text(BinaryReader r)
        {
            int n = r.ReadByte();
            byte[] b = r.ReadBytes(n);
            if (b.Length != n) throw new EndOfStreamException("it is cut off");
            return Encoding.UTF8.GetString(b);
        }

        // Throws when the end of the record cannot be found; `bad` says what is wrong with one that can be stepped over.
        internal static Emote Read(BinaryReader r, out string bad)
        {
            Emote e = new Emote { Id = Text(r), Name = Short(Text(r)) };
            int flags = r.ReadByte();
            e.Loop = (flags & 1) != 0; e.ByWalking = (flags & 2) != 0; e.HandTurns = (flags & 4) != 0;
            e.Rate = r.ReadSingle();
            int frames = r.ReadInt32(), packed = r.ReadInt32();
            if (packed < 0 || packed > MostPacked) throw new InvalidDataException("its size makes no sense (" + packed + ")");
            byte[] squeezed = r.ReadBytes(packed);
            if (squeezed.Length != packed) throw new EndOfStreamException("it is cut off");
            bad = e.Id.Length == 0 ? "it has no id" : Lengths(frames, e.Rate, e.Loop);
            if (bad != null) return e;
            byte[] plain = new byte[frames * Emote.Wide * 2];
            try
            {
                using (DeflateStream d = new DeflateStream(new MemoryStream(squeezed), CompressionMode.Decompress))
                {
                    int got = 0, n;
                    while (got < plain.Length && (n = d.Read(plain, got, plain.Length - got)) > 0) got += n;
                    if (got < plain.Length || d.ReadByte() >= 0) { bad = "it does not hold the frames it says"; return e; }
                }
            }
            catch (Exception ex) { bad = "it cannot be unpacked (" + ex.Message + ")"; return e; }
            e.Data = new short[frames * Emote.Wide];
            for (int i = 0; i < e.Data.Length; i++) e.Data[i] = (short)(plain[i * 2] | plain[i * 2 + 1] << 8);
            bad = Wrong(e);
            return e;
        }

        private static void Write(BinaryWriter w, Emote e)
        {
            byte[] id = Encoding.UTF8.GetBytes(e.Id), name = Encoding.UTF8.GetBytes(e.Name), plain = new byte[e.Data.Length * 2], packed;
            for (int i = 0; i < e.Data.Length; i++) { plain[i * 2] = (byte)e.Data[i]; plain[i * 2 + 1] = (byte)(e.Data[i] >> 8); }
            using (MemoryStream m = new MemoryStream())
            {
                using (DeflateStream d = new DeflateStream(m, CompressionLevel.Optimal, true)) d.Write(plain, 0, plain.Length);
                packed = m.ToArray();
            }
            w.Write((byte)id.Length); w.Write(id);
            w.Write((byte)name.Length); w.Write(name);
            w.Write((byte)((e.Loop ? 1 : 0) | (e.ByWalking ? 2 : 0) | (e.HandTurns ? 4 : 0)));
            w.Write(e.Rate); w.Write(e.Frames); w.Write(packed.Length); w.Write(packed);
        }

        private static string Lengths(int frames, float rate, bool loop)
        {
            if (float.IsNaN(rate) || float.IsInfinity(rate) || rate < 1f || rate > 240f) return "its speed makes no sense";
            if (frames < 1) return "it has no frames";
            float seconds = (loop ? frames : (float)frames - 1f) / rate;
            return seconds > Longest ? "it is longer than " + Longest + " s (" + seconds.ToString("0") + " s)" : null;
        }

        // What keeps an emote from being played: lengths that make no sense, and poses no monkey can have.
        private static string Wrong(Emote e)
        {
            if (e.Data == null || e.Data.Length == 0 || e.Data.Length % Emote.Wide != 0) return "it has no frames";
            string bad = Lengths(e.Frames, e.Rate, e.Loop);
            if (bad != null) return bad;
            for (int f = 0, i = 0; f < e.Frames; f++, i += Emote.Wide)
            {
                for (int k = 0; k < 3; k++) if (Far(e.Data[i + k], 12000)) return "its body flies off (frame " + f + ")";
                for (int k = 11; k < 17; k++) if (Far(e.Data[i + k], 2500)) return "its hands come off (frame " + f + ")";
                if (Nothing(e.Data, i + 3) || Nothing(e.Data, i + 7) || (e.HandTurns && (Nothing(e.Data, i + 17) || Nothing(e.Data, i + 21)))) return "a turn is missing (frame " + f + ")";
            }
            return null;
        }

        private static bool Far(short v, int most) { return v > most || v < -most; }
        private static bool Nothing(short[] d, int i) { return d[i] == 0 && d[i + 1] == 0 && d[i + 2] == 0 && d[i + 3] == 0; }

        private static string Short(string name)
        {
            name = (name ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            return name.Length > MostName ? name.Substring(0, char.IsHighSurrogate(name[MostName - 1]) ? MostName - 1 : MostName).Trim() : name;
        }

        private static string FileName(string id)
        {
            StringBuilder s = new StringBuilder();
            foreach (char c in id) s.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            return s.ToString();
        }
    }
}
