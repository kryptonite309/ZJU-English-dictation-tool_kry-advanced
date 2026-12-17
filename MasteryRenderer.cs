using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace EnglishDictationTool
{
    // One producer and a single replaceable request. The UI never waits for the
    // GPU, for a refresh, or for yesterday's frames to drain. All graphics and
    // timing resources live on the worker, including their destruction.
    internal sealed class MasteryRenderer : IDisposable
    {
        private readonly object gate = new object();
        private readonly AutoResetEvent changed = new AutoResetEvent(false);
        private readonly IntPtr window;
        private readonly Action<MasteryBurst, bool> completed;
        private MasteryBurst request;
        private Size viewport;
        private string candidate;
        private bool closed, ready;

        // Optional in-process measurement. No recording, timer or logging in normal use.
        internal static Action<CompositionSurface, int, long, long> FrameProbe = null;

        internal MasteryRenderer(IntPtr handle, Action<MasteryBurst, bool> onCompleted)
        {
            window = handle;
            completed = onCompleted;
            new Thread(Loop) { IsBackground = true, Name = "Mastery animation" }.Start();
        }

        internal void Resize(Size size)
        {
            lock (gate)
            {
                if (closed || viewport == size) return;
                viewport = size;
                changed.Set();
            }
        }

        internal void Prepare(string word)
        {
            lock (gate)
            {
                if (closed || candidate == word) return;
                candidate = word;
                if (request == null) changed.Set();
            }
        }

        internal bool Play(MasteryBurst effect)
        {
            lock (gate)
            {
                if (closed || !ready || viewport.IsEmpty || effect.Still) return false;
                request = effect;
                changed.Set();
                return true;
            }
        }

        internal void Cancel(MasteryBurst effect)
        {
            lock (gate)
            {
                if (closed || request != effect) return;
                request = null;
                changed.Set();
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (closed) return;
                closed = true;
                request = null;
                changed.Set();
            }
        }

        private void Loop()
        {
            try
            {
                while (true)
                {
                    lock (gate) if (closed) return;
                    changed.WaitOne();
                    lock (gate)
                    {
                        if (closed) return;
                        if (viewport.IsEmpty) continue;
                    }
                    using (var surface = new CompositionSurface(window)) Run(surface);
                }
            }
            catch (Exception error)
            {
                // Includes unavailable APIs, device loss and a disconnected
                // monitor. Never propagate an animation failure into a save.
                Trace.WriteLine("Mastery rendering: " + error.GetType().Name + " " + error.HResult);
                MasteryBurst interrupted;
                lock (gate)
                {
                    interrupted = request;
                    request = null;
                    closed = true;
                }
                if (interrupted != null) completed(interrupted, false);
            }
            finally { changed.Dispose(); }
        }

        private static void WaitForFrame(CompositionSurface surface)
        {
            if (!surface.Ready.WaitOne(500)) throw new TimeoutException("Display not responding");
        }

        private void Run(CompositionSurface surface)
        {
            MasteryBurst playing = null, scene = null;
            DirectInk ink = null;
            var clock = new Stopwatch();
            bool warmed = false;
            int origin = 0;
            try
            {
                while (true)
                {
                    Size size;
                    MasteryBurst next;
                    string word;
                    lock (gate)
                    {
                        if (closed || viewport.IsEmpty) { ready = false; return; }
                        size = viewport;
                        next = request;
                        word = candidate;
                    }

                    if (size != surface.Size)
                    {
                        // Coalesce a drag-resize rather than allocate a pair of
                        // full-resolution buffers for each intermediate size.
                        if (next == null && changed.WaitOne(40)) continue;
                        if (ink != null) { ink.Dispose(); ink = null; }
                        surface.Allocate(size);
                        ink = new DirectInk(surface);
                        WaitForFrame(surface);
                        if (!warmed)
                        {
                            // Compile both drawing paths behind a clear, before
                            // the layer becomes visible or the first key arrives.
                            using (var sample = new MasteryBurst("go", false)) ink.Draw(sample, size, 565);
                            using (var join = new MasteryBurst("go", false, 0)) ink.Draw(join, size, 80);
                            ink.ForgetWord();
                            warmed = true;
                        }
                        ink.Draw(null, size, 0);
                        surface.Present();
                        surface.Attach();
                        lock (gate) ready = true;
                        continue;
                    }

                    if (next == null && playing == null)
                    {
                        // Cache just the intact outline of the current question.
                        // It is never drawn or presented until the user asks.
                        if (scene != null && scene.Word != word)
                        {
                            scene.Dispose(); scene = null;
                            ink.ForgetWord();
                        }
                        if (scene == null && !string.IsNullOrEmpty(word))
                        {
                            scene = new MasteryBurst(word, false);
                            ink.Prepare(scene);
                        }
                        // Nothing animates at rest. Return large buffers when idle.
                        if (!changed.WaitOne(30000))
                        {
                            ink.Dispose(); ink = null;
                            surface.FreeBuffers();
                            changed.WaitOne();
                        }
                        continue;
                    }

                    WaitForFrame(surface);
                    lock (gate)
                    {
                        if (closed || viewport.IsEmpty) { ready = false; return; }
                        next = request;
                    }
                    if (next != playing)
                    {
                        if (scene != null && (playing != null || next == null || next.Restoring || next.Word != scene.Word))
                        {
                            scene.Dispose(); scene = null;
                            ink.ForgetWord();
                        }
                        playing = next;
                        if (next != null)
                        {
                            // DrawToBitmap and the fallback own the UI instance.
                            // Only immutable word/timing parameters cross threads.
                            if (scene == null) scene = new MasteryBurst(next.Word, false, next.RestoreAt);
                            origin = next.Displayed;
                            clock.Restart();
                        }
                    }

                    float elapsed = origin + (float)clock.Elapsed.TotalMilliseconds;
                    if (playing == null || elapsed >= scene.Duration)
                    {
                        ink.Draw(null, size, 0);
                        surface.Present();
                        if (playing != null)
                        {
                            lock (gate) if (request == playing) request = null;
                            completed(playing, true);
                            playing = null;
                            scene.Dispose(); scene = null;
                            ink.ForgetWord();
                        }
                        continue;
                    }

                    long start = Stopwatch.GetTimestamp();
                    ink.Draw(scene, size, elapsed);
                    surface.Present();
                    playing.Displayed = (int)elapsed;
                    var probe = FrameProbe;
                    if (probe != null) probe(surface, (int)elapsed, start, Stopwatch.GetTimestamp());
                }
            }
            finally
            {
                if (ink != null) ink.Dispose();
                if (scene != null) scene.Dispose();
            }
        }
    }
}