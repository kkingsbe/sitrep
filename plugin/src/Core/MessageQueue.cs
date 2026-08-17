using System;
using System.Collections.Concurrent;
using System.Threading;
using Sitrep.Audio;
using Sitrep.Config;

namespace Sitrep.Core
{
    public class ChatMessage
    {
        public string MsgType { get; set; }
        public string Player { get; set; }
        public string Message { get; set; }
        public bool RunTts { get; set; }

        /// <summary>Optional explicit voice for preview messages. When non-empty,
        /// used instead of VoiceResolver.Resolve.</summary>
        public string VoiceId { get; set; }

        /// <summary>Optional per-message radio effect override. When set, takes
        /// precedence over the global RadioEffect config for this message.</summary>
        public bool? RadioEffectOverride { get; set; }
    }

    public class MessageQueue : IDisposable
    {
        private readonly ConcurrentQueue<SpeechJob> _queue = new();
        private ITtsEngine _tts;
        private readonly IAudioPlayer _audio;
        private readonly AppConfig _config;
        private readonly AutoResetEvent _signal = new(false);
        private readonly CancellationTokenSource _cts = new();
        private Thread _worker;
        private int _disposed;
        private bool _workerStopped;

        internal bool WorkerStopped => _workerStopped;

        internal ITtsEngine Engine => _tts;

        public event System.Action<ChatMessage> OnMessageReceived;
        public event System.Action<int> OnQueueDepthChanged;
        public event System.Action<string> OnSpeaking;
        public event System.Action<string> OnError;

        public int Depth => _queue.Count;

        public MessageQueue(ITtsEngine tts, IAudioPlayer audio, AppConfig config)
        {
            _tts = tts;
            _audio = audio;
            _config = config;
        }

        public void Enqueue(ChatMessage msg)
        {
            var job = _config.CreateSpeechJob(msg);
            _queue.Enqueue(job);
            RaiseSafely(() => OnMessageReceived?.Invoke(msg));
            RaiseSafely(() => OnQueueDepthChanged?.Invoke(_queue.Count));
            _signal.Set();
        }

        public void Start()
        {
            _worker = new Thread(ProcessLoop) { IsBackground = true };
            _worker.Start();
        }

        public void SetTtsEngine(ITtsEngine tts)
        {
            Interlocked.Exchange(ref _tts, tts);
            _signal.Set();
        }

        private void ProcessLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                while (_queue.TryDequeue(out var job))
                {
                    RaiseSafely(() => OnQueueDepthChanged?.Invoke(_queue.Count));

                    if (!job.Message.RunTts || job.IsBlacklisted)
                        continue;

                    var tts = _tts;
                    if (tts == null || !tts.IsLoaded) continue;

                    try
                    {
                        var samples = tts.Synthesize(job.Message.Message, job.Voice, job.Speed, _cts.Token);
                        if (job.RadioEffect)
                            _audio?.PlayWithRadio(samples, 24000, job.Volume, 200, job.SquelchVolume,
                                job.SignalQuality, job.Player, job.PlayerDsp, job.DspDepth, _cts.Token);
                        else
                            _audio?.PlaySamples(samples, 24000, job.Volume, _cts.Token);
                        RaiseSafely(() => OnSpeaking?.Invoke(job.Message.Message));
                    }
                    catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        RaiseSafely(() => OnError?.Invoke($"TTS failed for {job.Player}: {ex.Message}"));
                    }
                }

                _signal.WaitOne(200);
            }
        }

        private void RaiseSafely(Action action)
        {
            try { action(); } catch { }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            _cts.Cancel();
            _tts?.CancelActiveRun();
            _signal.Set();

            var stopped = _worker == null || _worker.Join(5000);
            _workerStopped = stopped;
            if (!stopped)
            {
                RaiseSafely(() => OnError?.Invoke("SITREP TTS worker did not stop within 5 seconds during shutdown"));
                try { Console.Error.WriteLine("[SITREP] TTS worker failed to stop within 5 seconds"); } catch { }
            }
            else
            {
                _signal.Dispose();
                _cts.Dispose();
            }
        }
    }
}
