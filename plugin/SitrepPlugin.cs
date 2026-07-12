using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Mirage;
using NuclearOption.Chat;
using NuclearOption.Networking;
using Sitrep.Config;
using Sitrep.Core;
using Sitrep.Download;
using Sitrep.Tts;
using Sitrep.Audio;
using Sitrep.Ui;
using System.IO;
using UnityEngine;

namespace Sitrep
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class SitrepPlugin : BaseUnityPlugin
    {
        internal static new ManualLogSource Logger;
        internal static SitrepPlugin Instance { get; private set; }

        private Harmony _harmony;
        private AppConfig _config;
        private TtsEngine _tts;
        private AudioPlayer _audio;
        private MessageQueue _queue;
        private ChatOverlay _chat;
        private SettingsPanel _settings;

        private readonly System.Collections.Concurrent.ConcurrentQueue<ChatMessage> _pendingMessages =
            new System.Collections.Concurrent.ConcurrentQueue<ChatMessage>();

        private bool _started;
        private bool _isDownloading;
        private string _downloadStatus;
        private float _downloadProgress;

        private void Awake()
        {
            if (Instance != null)
            {
                Logger?.LogWarning("SITREP duplicate instance detected, destroying");
                Destroy(gameObject);
                return;
            }
            Instance = this;
            Logger = base.Logger;
            GameObject.DontDestroyOnLoad(gameObject);
            Logger.LogInfo("SITREP Awake");
        }

        private void Start()
        {
            _started = true;
            _config = AppConfig.Load();

            try
            {
                _audio = new AudioPlayer();
            }
            catch (System.Exception ex)
            {
                Logger.LogError($"Audio init failed: {ex.Message}");
            }

            if (File.Exists(_config.ModelPath) && File.Exists(_config.VoicesPath))
            {
                LoadTts();
            }
            else
            {
                Logger.LogInfo("TTS model files not found, downloading...");
                StartCoroutine(DownloadAndInitTts());
            }

            _chat = new ChatOverlay();
            _chat.Create();
            if (!_config.ChatOverlayEnabled)
                _chat.SetVisible(false);
            _settings = new SettingsPanel(_config, TestVoice, visible => _chat?.SetVisible(visible));
            _settings.Create();

            _queue = new MessageQueue(_tts, _audio, _config);
            _queue.OnMessageReceived += OnChatMessage;
            _queue.OnSpeaking += (text) => Logger.LogInfo($"Speaking: {text}");
            _queue.Start();

            _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
            _harmony.PatchAll();
            PatchUserCodes(_harmony);

            Logger.LogInfo("SITREP initialized");
        }

        private void LoadTts()
        {
            try
            {
                _tts = new TtsEngine(_config.ModelPath, _config.VoicesPath);
                _tts.Load();
                Logger.LogInfo("TTS loaded");
            }
            catch (System.Exception ex)
            {
                Logger.LogError($"TTS load failed: {ex.Message}");
            }
        }

        private System.Collections.IEnumerator DownloadAndInitTts()
        {
            _isDownloading = true;
            _downloadStatus = "Downloading TTS model (310 MB)...";
            _downloadProgress = 0f;
            Logger.LogInfo(_downloadStatus);

            long lastLog = -1;
            var modelTask = ModelDownloader.DownloadFileAsync(
                ModelDownloader.ModelUrl, _config.ModelPath,
                (read, total) =>
                {
                    var pct = total > 0 ? (float)read / total : 0f;
                    _downloadProgress = pct;
                    var readMb = read / (1024 * 1024);
                    var totalMb = total > 0 ? total / (1024 * 1024) : 0;
                    _downloadStatus = total > 0
                        ? $"Downloading TTS model: {readMb}/{totalMb} MB ({pct * 100:F0}%)"
                        : $"Downloading TTS model: {readMb} MB";
                    var pctInt = (int)(pct * 100);
                    if (pctInt / 10 != lastLog / 10)
                    {
                        lastLog = pctInt;
                        Logger.LogInfo(_downloadStatus);
                    }
                });

            while (!modelTask.IsCompleted) yield return null;
            if (modelTask.IsFaulted)
            {
                _downloadStatus = "Model download failed!";
                Logger.LogError($"Model download failed: {modelTask.Exception?.InnerException?.Message}");
                _isDownloading = false;
                yield break;
            }

            _downloadStatus = "Downloading voice embeddings (26 MB)...";
            _downloadProgress = 0f;
            Logger.LogInfo(_downloadStatus);

            lastLog = -1;
            var voicesTask = ModelDownloader.DownloadFileAsync(
                ModelDownloader.VoicesUrl, _config.VoicesPath,
                (read, total) =>
                {
                    var pct = total > 0 ? (float)read / total : 0f;
                    _downloadProgress = pct;
                    var readMb = read / (1024 * 1024);
                    var totalMb = total > 0 ? total / (1024 * 1024) : 0;
                    _downloadStatus = total > 0
                        ? $"Downloading voices: {readMb}/{totalMb} MB ({pct * 100:F0}%)"
                        : $"Downloading voices: {readMb} MB";
                    var pctInt = (int)(pct * 100);
                    if (pctInt / 10 != lastLog / 10)
                    {
                        lastLog = pctInt;
                        Logger.LogInfo(_downloadStatus);
                    }
                });

            while (!voicesTask.IsCompleted) yield return null;
            if (voicesTask.IsFaulted)
            {
                _downloadStatus = "Voices download failed!";
                Logger.LogError($"Voices download failed: {voicesTask.Exception?.InnerException?.Message}");
                _isDownloading = false;
                yield break;
            }

            _downloadStatus = "Model files downloaded. Loading TTS...";
            Logger.LogInfo(_downloadStatus);
            _isDownloading = false;
            LoadTts();
        }

        private void Update()
        {
            if (Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.F1))
                _settings?.Toggle();

            if (Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.Insert))
                _settings?.Toggle();

            while (_pendingMessages.TryDequeue(out var msg))
                _chat.AppendMessage(msg.Player, msg.Message, "");
        }

        private void OnGUI()
        {
            if (_isDownloading)
            {
                var w = Screen.width;
                var h = Screen.height;
                var boxW = 420f;
                var boxH = 65f;
                var boxRect = new Rect(w / 2 - boxW / 2, h / 2 - boxH / 2, boxW, boxH);

                GUI.Box(boxRect, "");
                GUI.Label(new Rect(boxRect.x + 10, boxRect.y + 5, boxW - 20, 20), _downloadStatus);
                GUI.Box(new Rect(boxRect.x + 10, boxRect.y + 30, (boxW - 20) * _downloadProgress, 18), "");
            }
        }

        private void OnDestroy()
        {
            if (!_started)
            {
                Logger?.LogInfo("SITREP destroyed before Start");
                return;
            }
            _config?.Save();
            _harmony?.UnpatchSelf();
            _queue?.Dispose();
            _chat?.Destroy();
            _settings?.Destroy();
            _audio?.Dispose();
            _tts?.Dispose();
            Logger?.LogInfo("SITREP shut down");
        }

        private void OnChatMessage(ChatMessage msg)
        {
            _pendingMessages.Enqueue(msg);
        }

        private void TestVoice()
        {
            _queue?.Enqueue(new ChatMessage
            {
                MsgType = "test",
                Player = "TEST",
                Message = "This is a test of the SITREP voice system.",
                RunTts = true
            });
        }

        public static void SendToAll(string type, string player, string message, bool runTts)
        {
            Instance?._queue?.Enqueue(new ChatMessage
            {
                MsgType = type,
                Player = player,
                Message = message,
                RunTts = runTts
            });
        }

        private void PatchUserCodes(Harmony harmony)
        {
            var type = typeof(ChatManager);
            foreach (var m in AccessTools.GetDeclaredMethods(type))
            {
                if (m.Name.StartsWith("UserCode_RpcServerMessage"))
                    harmony.Patch(m, postfix: new HarmonyMethod(typeof(Patches), "OnRpcServer"));
                else if (m.Name.StartsWith("UserCode_TargetReceiveMessage"))
                    harmony.Patch(m, postfix: new HarmonyMethod(typeof(Patches), "OnTargetReceive"));
            }
        }
    }

    public static class Patches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ChatManager), "SendChatMessage")]
        public static void OnSendChat(string message, bool allChat)
        {
            SitrepPlugin.SendToAll("local", "", message, false);
        }

        public static void OnRpcServer(string message, bool runTtsIfEnabled)
        {
            SitrepPlugin.SendToAll("msg", "", message, runTtsIfEnabled);
        }

        public static void OnTargetReceive(INetworkPlayer _, string message, Player player, bool allChat)
        {
            string name = "";
            if (player != null)
            {
                try { name = player.PlayerName; } catch { }
                if (string.IsNullOrEmpty(name)) { try { name = player.SteamID.ToString(); } catch { } }
            }
            SitrepPlugin.SendToAll("target", name, message, false);
        }
    }
}
