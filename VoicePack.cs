using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace EnglishDictationTool
{
    // The same contiguous Ogg/Opus clips and index are shipped on both platforms.
    // No user-supplied streams or decoder plug-ins are accepted.
    internal static class VoicePack
    {
        internal const string American = "美音 · Heart";
        internal const string British = "英音 · Emma";
        internal const string PreviewWord = "consequently";
        internal const int Frequency = 48000;
        private static readonly Lazy<Dictionary<string, int[]>> index =
            new Lazy<Dictionary<string, int[]>>(ReadIndex);
        private static readonly Lazy<Type> decoder = new Lazy<Type>(LoadDecoder);
        private static readonly object cacheLock = new object();
        private static readonly Dictionary<int, short[]> recent = new Dictionary<int, short[]>();
        private static readonly Queue<int> order = new Queue<int>();
        private delegate int DecodeFrame(byte[] data, int offset, int length, short[] pcm,
            int pcmOffset, int frameSize, bool fec);

        private static Stream Open(string name)
        {
            Stream stream = typeof(VoicePack).Assembly.GetManifestResourceStream("Kry." + name);
            if (stream == null) throw new InvalidDataException("缺少内置语音资源 " + name);
            return stream;
        }

        internal static string Text(string name)
        {
            using (var reader = new StreamReader(Open(name), Encoding.UTF8)) return reader.ReadToEnd();
        }

        private static Type LoadDecoder()
        {
            using (var input = new BinaryReader(Open("Concentus.dll")))
            {
                // Load the pinned managed library from this executable only, never from the working directory.
                var assembly = Assembly.Load(input.ReadBytes(checked((int)input.BaseStream.Length)));
                return assembly.GetType("Concentus.Structs.OpusDecoder", true);
            }
        }

        private static Dictionary<string, int[]> ReadIndex()
        {
            var result = new JavaScriptSerializer().Deserialize<Dictionary<string, int[]>>(Text("voice-index.json"));
            using (Stream audio = Open("voices.kry"))
            {
                long end = 0;
                foreach (var item in result.Values)
                {
                    if (item == null || item.Length != 4) throw new InvalidDataException();
                    for (int i = 0; i <= 2; i += 2)
                    {
                        if (item[i] != end || item[i+1] < 64 || item[i+1] > 65536)
                            throw new InvalidDataException("内置语音索引无效。");
                        end += item[i+1];
                    }
                }
                if (end != audio.Length || result.Count == 0) throw new InvalidDataException("内置语音包不完整。");
            }
            return result;
        }

        internal static bool Available
        {
            get
            {
                try { return index.Value.Count > 0 && decoder.Value != null; }
                catch (Exception) { return false; }
            }
        }

        internal static int Count { get { return index.Value.Count; } }

        internal static bool Find(string word, bool british, out int offset, out int length)
        {
            offset = length = 0;
            string key = Regex.Replace(DataLoader.Sanitize(word), @"\s+", " ").ToLowerInvariant();
            int[] entry;
            if (!index.Value.TryGetValue(key, out entry)) return false;
            int column = british ? 2 : 0;
            offset = entry[column];
            length = entry[column+1];
            return true;
        }

        // Only one small slice is read per word. Keep original PCM for quick replay at any volume or speed.
        internal static short[] Samples(int offset, int length)
        {
            short[] samples;
            lock (cacheLock) if (recent.TryGetValue(offset, out samples)) return samples;
            using (var reader = new BinaryReader(Open("voices.kry")))
            {
                reader.BaseStream.Position = offset;
                samples = Decode(reader.ReadBytes(length));
            }
            lock (cacheLock)
            {
                if (!recent.ContainsKey(offset))
                {
                    if (order.Count >= 6) recent.Remove(order.Dequeue());
                    order.Enqueue(offset);
                    recent.Add(offset, samples);
                }
            }
            return samples;
        }

        // The pack encoder uses single-channel 20 ms Opus packets, none spanning two lacing segments.
        // Decode at the Opus clock rate. At 24 kHz Concentus 1.1.7 loses the low band on hybrid frames.
        // RFC 7845 pre-skip and the final granule position are both in 48 kHz samples.
        internal static short[] Decode(byte[] data)
        {
            const int frame = Frequency / 50;
            int page = 0, cursor = 0, skip = 0, count = 0;
            long end = -1;
            var instance = Activator.CreateInstance(decoder.Value, Frequency, 1);
            var decode = (DecodeFrame)Delegate.CreateDelegate(typeof(DecodeFrame), instance, "Decode");
            var pcm = new short[Math.Min(8 * Frequency, Math.Max(Frequency, data.Length * 14))];
            while (cursor < data.Length)
            {
                if (data.Length - cursor < 27 || BitConverter.ToUInt32(data,cursor) != 0x5367674f
                    || data[cursor+4] != 0 || BitConverter.ToInt32(data,cursor+18) != page || end >= 0)
                    throw new InvalidDataException("语音分页无效。");
                int flags = data[cursor+5], segments = data[cursor+26];
                int start = cursor + 27, body = start + segments;
                if (segments == 0 || body > data.Length || (flags & 1) != 0)
                    throw new InvalidDataException("语音分段无效。");
                if ((flags & 4) != 0) end = BitConverter.ToInt64(data,cursor+6);
                for (int s = 0; s < segments; s++)
                {
                    int size = data[start+s];
                    if (size == 0 || size == 255 || size > data.Length - body)
                        throw new InvalidDataException("语音片段不完整。");
                    if (page < 2)
                    {
                        if (segments != 1 || size < 8 ||
                            Encoding.ASCII.GetString(data,body,8) != (page == 0 ? "OpusHead" : "OpusTags"))
                            throw new InvalidDataException("语音标记无效。");
                        if (page == 0)
                        {
                            if (size != 19 || data[body+8] != 1 || data[body+9] != 1 || data[body+18] != 0)
                                throw new InvalidDataException("语音格式不受支持。");
                            skip = BitConverter.ToUInt16(data,body+10);
                        }
                    }
                    else
                    {
                        if (count + frame > 8 * Frequency) throw new InvalidDataException("语音过长。");
                        if (count + frame > pcm.Length) Array.Resize(ref pcm, Math.Min(8 * Frequency, pcm.Length * 2));
                        if (decode(data,body,size,pcm,count,frame,false) != frame)
                            throw new InvalidDataException("语音解码失败。");
                        count += frame;
                    }
                    body += size;
                }
                cursor = body;
                page++;
            }
            if (end <= skip || end > count) throw new InvalidDataException("语音时长无效。");
            short[] output = new short[(int)(end - skip)];
            Array.Copy(pcm, skip, output, 0, output.Length);
            return output;
        }

        internal static byte[] Wave(short[] samples, int rate, int volume)
        {
            if (rate != 0) samples = ChangeTempo(samples, rate);
            using (var stream = new MemoryStream(44 + samples.Length * 2))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(0x46464952); writer.Write(36 + samples.Length * 2); writer.Write(0x45564157);
                writer.Write(0x20746D66); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
                writer.Write(Frequency); writer.Write(Frequency * 2); writer.Write((short)2); writer.Write((short)16);
                writer.Write(0x61746164); writer.Write(samples.Length * 2);
                foreach (short sample in samples) writer.Write((short)(sample * volume / 100));
                return stream.GetBuffer();
            }
        }

        // Overlap similar parts of the waveform, keeping the sample rate and speech pitch fixed.
        private static short[] ChangeTempo(short[] source, int rate)
        {
            const int hop = Frequency / 50, search = Frequency / 120;
            double speed = Math.Pow(1.5, rate / 10.0);
            if (source.Length < hop * 4) return source;
            int length = (int)Math.Round(source.Length / speed);
            var output = new short[length];
            Array.Copy(source, output, hop * 2);
            for (int dest = hop; dest + hop < length; dest += hop)
            {
                int take = Math.Min(hop * 2, length - dest);
                int expected = (int)Math.Round(dest * speed);
                int max = source.Length - take;
                int best = Math.Min(expected, max);
                if (take < hop * 2 || dest + take == length) best = max;
                else
                {
                    long bestError = long.MaxValue;
                    for (int at = Math.Max(0,expected-search); at <= Math.Min(max,expected+search); at += 2)
                    {
                        long error = Math.Abs(at - expected);
                        for (int j = 0; j < hop; j += 4)
                        {
                            int diff = output[dest+j] - source[at+j];
                            error += (long)diff * diff;
                            if (error >= bestError) break;
                        }
                        if (error < bestError) { bestError = error; best = at; }
                    }
                }
                for (int j = 0; j < hop; j++)
                    output[dest+j] = (short)((output[dest+j] * (hop-j) + source[best+j] * j) / hop);
                Array.Copy(source, best + hop, output, dest + hop, take - hop);
            }
            return output;
        }
    }
}
