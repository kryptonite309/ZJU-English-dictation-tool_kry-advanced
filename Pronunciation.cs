using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.Synthesis;
using System.Threading;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed class PronunciationSettings
    {
        public bool enabled { get; set; }
        public bool automatic { get; set; }
        public string voice { get; set; }
        public int rate { get; set; }
        public int volume { get; set; }
        public int replayKey { get; set; }

        public static PronunciationSettings Defaults()
        {
            return new PronunciationSettings
            {
                enabled = true, automatic = true, voice = string.Empty,
                rate = 0, volume = 100, replayKey = (int)(Keys.Control | Keys.R)
            };
        }
    }

    internal sealed class PronunciationStore
    {
        private readonly string path;
        public PronunciationSettings Settings { get; private set; }

        public PronunciationStore(string projectRoot)
        {
            path = Path.Combine(projectRoot, "pronunciation.json");
            Settings = File.Exists(path)
                ? new JavaScriptSerializer().Deserialize<PronunciationSettings>(
                    File.ReadAllText(path, Encoding.UTF8))
                : PronunciationSettings.Defaults();
            if (Settings == null) throw new InvalidDataException("朗读设置文件无效。请恢复备份或移走 pronunciation.json。");
            Validate(Settings);
        }

        public void Save(PronunciationSettings settings)
        {
            Validate(settings);
            string json = new JavaScriptSerializer().Serialize(settings);
            ProgressFiles.Save(Path.GetDirectoryName(path), this,
                delegate { ProgressFiles.Stage(path, json); },
                delegate { Settings = settings; });
        }

        private static void Validate(PronunciationSettings settings)
        {
            if (settings == null || settings.rate < -10 || settings.rate > 10
                || settings.volume < 0 || settings.volume > 100
                || settings.replayKey == 0)
                throw new InvalidDataException("朗读设置超出允许范围。");
            if (settings.voice == null) settings.voice = string.Empty;
        }
    }

    // Playback starts on the owning UI thread. Decoding, resampling and warm-up run off it.
    // Each request invalidates outstanding work, including a fallback waiting in the UI queue.
    internal sealed class WordPronouncer : IDisposable
    {
        private readonly PronunciationSettings settings;
        private readonly Control owner;
        private readonly Action<string> failure;
        private readonly Func<byte[], bool> play;
        private List<string> englishVoices;
        private SpeechSynthesizer synthesizer;
        private int generation;
        private bool disposed;
        private static int warmed;

        public WordPronouncer(PronunciationSettings pronunciationSettings, Control owner,
            Action<string> failure, Func<byte[], bool> waveOutput = null)
        {
            settings = pronunciationSettings;
            this.owner = owner;
            this.failure = failure;
            play = waveOutput ?? Play;
            if (settings.enabled && Interlocked.Exchange(ref warmed, 1) == 0)
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        int offset, length;
                        if (VoicePack.Find(VoicePack.PreviewWord, false, out offset, out length))
                            VoicePack.Samples(offset, length);
                    }
                    catch (Exception) { /* Speak will try the system voice if the resource is missing. */ }
                });
        }

        public static List<string> GetEnglishVoices()
        {
            try
            {
                using (SpeechSynthesizer available = new SpeechSynthesizer())
                    return available.GetInstalledVoices()
                        .Where(x => x.Enabled && x.VoiceInfo.Culture != null
                            && x.VoiceInfo.Culture.TwoLetterISOLanguageName == "en")
                        .Select(x => x.VoiceInfo.Name).Distinct().ToList();
            }
            catch { return new List<string>(); }
        }

        internal static bool HasVoices()
        {
            return VoicePack.Available || GetEnglishVoices().Count > 0;
        }

        public bool Speak(string word, out string error)
        {
            error = null;
            if (disposed) return false;
            Stop();
            if (!settings.enabled || string.IsNullOrWhiteSpace(word)) return false;
            string selected = settings.voice;
            bool british = selected == VoicePack.British;
            if (!string.IsNullOrWhiteSpace(selected) && selected != VoicePack.American && !british)
            {
                if (englishVoices == null) englishVoices = GetEnglishVoices();
                if (englishVoices.Contains(selected) && SpeakWindows(word, out error)) return true;
            }

            int token = generation, volume = settings.volume, rate = settings.rate;
            error = null;
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (Volatile.Read(ref generation) != token) return;
                byte[] wave = null;
                try
                {
                    int offset, length;
                    if (VoicePack.Find(word, british, out offset, out length))
                        wave = VoicePack.Wave(VoicePack.Samples(offset, length), rate, volume);
                }
                catch (Exception) { /* Fall through to Windows speech. */ }
                if (Volatile.Read(ref generation) != token) return;
                try
                {
                    owner.BeginInvoke((Action)delegate
                    {
                        if (disposed || generation != token || owner.IsDisposed) return;
                        if (wave != null && play(wave)) return;
                        string problem;
                        if (!SpeakWindows(word, out problem) && failure != null) failure(problem);
                    });
                }
                catch (InvalidOperationException) { /* The session window is closing. */ }
            });
            return true;
        }

        private bool SpeakWindows(string word, out string error)
        {
            error = null;
            if (englishVoices == null) englishVoices = GetEnglishVoices();
            if (englishVoices.Count == 0)
            {
                error = "当前词没有可用的发音。可在 Windows 中安装英语语音。";
                return false;
            }
            try
            {
                if (synthesizer == null)
                {
                    synthesizer = new SpeechSynthesizer();
                    synthesizer.SetOutputToDefaultAudioDevice();
                    synthesizer.SelectVoice(englishVoices.Contains(settings.voice) ? settings.voice : englishVoices[0]);
                }
                synthesizer.Rate = settings.rate;
                synthesizer.Volume = settings.volume;
                synthesizer.SpeakAsync(word.Split('/')[0].Trim());
                return true;
            }
            catch (Exception exception)
            {
                error = "无法播放英语朗读：" + exception.Message;
                if (synthesizer != null)
                {
                    try { synthesizer.Dispose(); } catch { }
                    synthesizer = null;
                }
                return false;
            }
        }

        // PlaySound keeps reading asynchronously. Keep exactly one buffer pinned until it is stopped.
        private static WordPronouncer playing;
        private static GCHandle buffer;
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool PlaySound(IntPtr data, IntPtr module, uint flags);
        private bool Play(byte[] wave)
        {
            const uint Async = 1, NoDefault = 2, Memory = 4;
            if (playing != null) playing.StopBuffer();
            buffer = GCHandle.Alloc(wave, GCHandleType.Pinned);
            try
            {
                if (!PlaySound(buffer.AddrOfPinnedObject(), IntPtr.Zero, Async | Memory | NoDefault)) return false;
                playing = this;
                return true;
            }
            finally { if (playing == null) buffer.Free(); }
        }

        private void StopBuffer()
        {
            if (playing != this) return;
            PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
            playing = null;
            buffer.Free();
        }

        public void Stop()
        {
            Interlocked.Increment(ref generation);
            StopBuffer();
            if (synthesizer == null) return;
            try { synthesizer.SpeakAsyncCancelAll(); } catch { }
        }

        public void Dispose()
        {
            disposed = true;
            Stop();
            if (synthesizer != null) synthesizer.Dispose();
            synthesizer = null;
        }
    }

}
