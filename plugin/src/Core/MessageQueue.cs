using System;
using System.Collections.Concurrent;
using System.Threading;
using Sitrep.Audio;
using Sitrep.Config;
using Sitrep.Tts;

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
        private readonly ConcurrentQueue<ChatMessage> _queue = new();
        private TtsEngine _tts;
        private readonly AudioPlayer _audio;
        private readonly AppConfig _config;
        private readonly AutoResetEvent _signal = new(false);
        private readonly CancellationTokenSource _cts = new();
        private Thread _worker;

        public event System.Action<ChatMessage> OnMessageReceived;
        public event System.Action<int> OnQueueDepthChanged;
        public event System.Action<string> OnSpeaking;
        public event System.Action<string> OnError;

        public int Depth => _queue.Count;

        public MessageQueue(TtsEngine tts, AudioPlayer audio, AppConfig config)
        {
            _tts = tts;
            _audio = audio;
            _config = config;
        }

        public void Enqueue(ChatMessage msg)
        {
            _queue.Enqueue(msg);
            OnMessageReceived?.Invoke(msg);
            OnQueueDepthChanged?.Invoke(_queue.Count);
            _signal.Set();
        }

        public void Start()
        {
            _worker = new Thread(ProcessLoop) { IsBackground = true };
            _worker.Start();
        }

        public void SetTtsEngine(TtsEngine tts)
        {
            Interlocked.Exchange(ref _tts, tts);
            _signal.Set();
        }

        private void ProcessLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                while (_queue.TryDequeue(out var msg))
                {
                    OnQueueDepthChanged?.Invoke(_queue.Count);

                    var player = string.IsNullOrEmpty(msg.Player) ? "System" : msg.Player;

                    if (_config.BlacklistedPlayers.Contains(player)) continue;

                    var tts = _tts;
                    if (tts == null || !tts.IsLoaded) continue;

                    var voice = !string.IsNullOrEmpty(msg.VoiceId)
                        ? msg.VoiceId
                        : VoiceResolver.Resolve(_config, player);
                    var dsp = VoiceResolver.ResolveDsp(_config, player);

                    var samples = tts.Synthesize(msg.Message, voice, _config.Speed, System.Threading.CancellationToken.None);

                    if (_audio != null)
                    {
                        bool radio = msg.RadioEffectOverride ?? _config.RadioEffect;
                        if (radio)
                        {
                            _audio.PlayWithRadio(samples, 24000, _config.Volume, 200,
                                _config.SignalQuality, player, dsp, _config.DspDepth,
                                System.Threading.CancellationToken.None);
                        }
                        else
                        {
                            _audio.PlaySamples(samples, 24000, _config.Volume, System.Threading.CancellationToken.None);
                        }
                    }

                    OnSpeaking?.Invoke(msg.Message);
                }

                _signal.WaitOne(200);
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _worker?.Join(1000);
            _signal.Dispose();
            _cts.Dispose();
        }
    }
}
