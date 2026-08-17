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
using Sitrep.Integrations;
using Sitrep.Ui;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Sitrep
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class SitrepPlugin : BaseUnityPlugin
    {
        internal static new ManualLogSource Logger;
        internal static SitrepPlugin Instance { get; private set; }

        private Harmony _harmony;
        private AppConfig _config;
        private ITtsEngine _tts;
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
        private string _ttsError;

        private readonly System.Threading.CancellationTokenSource _lifetimeCts = new();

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
            EnsureOnnxRuntimeNative();
            _config = AppConfig.Load();

            try
            {
                _audio = new AudioPlayer();
            }
            catch (System.Exception ex)
            {
                Logger.LogError($"Audio init failed: {ex.Message}");
            }

            var modelValid = ModelResource.ValidateFile(_config.ModelPath, ModelResource.KokoroModel);
            var voicesValid = ModelResource.ValidateFile(_config.VoicesPath, ModelResource.KokoroVoices);
            if (!modelValid) QuarantineInvalidAsset(_config.ModelPath);
            if (!voicesValid) QuarantineInvalidAsset(_config.VoicesPath);
            if (modelValid && voicesValid)
            {
                StartCoroutine(LoadTtsAsync());
            }
            else
            {
                Logger.LogInfo("TTS model files missing or invalid, downloading...");
                StartCoroutine(DownloadAndInitTts());
            }

            _chat = new ChatOverlay();
            _chat.Create();
            if (!_config.ChatOverlayEnabled)
                _chat.SetVisible(false);
            _settings = new SettingsPanel(_config, TestVoice,
                visible => _chat?.SetVisible(visible), GetTtsStatus);
            _settings.Create();

            ModBarBridge.Register("no.sitrep", "SIT", "SITREP Comms Console",
                () => _settings != null && _settings.IsVisible, () => _settings?.Toggle());

            _queue = new MessageQueue(_tts, _audio, _config);
            _queue.OnMessageReceived += OnChatMessage;
            _queue.OnSpeaking += (text) => Logger.LogInfo($"Speaking: {text}");
            _queue.Start();

            _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
            _harmony.PatchAll();
            PatchUserCodes(_harmony);

            Logger.LogInfo("SITREP initialized");
        }

        private static TtsLoadResult CreateAndLoadTts(string modelPath, string voicesPath, string espeakRoot, CancellationToken cancellationToken)
            => TtsLoadCoordinator.CreateAndLoad(
                () => new TtsEngine(modelPath, voicesPath, espeakRoot),
                engine => ((TtsEngine)engine).Load(),
                cancellationToken);

        private System.Collections.IEnumerator LoadTtsAsync()
        {
            _ttsError = null;
            _settings?.RefreshEngineStatus();

            var task = Task.Run(() => CreateAndLoadTts(_config.ModelPath, _config.VoicesPath, ResolveEspeakRoot(), _lifetimeCts.Token));
            while (!task.IsCompleted) yield return null;

            if (task.IsFaulted)
            {
                var ex = task.Exception?.GetBaseException();
                if (!(ex is OperationCanceledException))
                {
                    _ttsError = ex?.Message ?? "TTS load failed";
                    Logger.LogError($"TTS load failed: {_ttsError}");
                }
                _settings?.RefreshEngineStatus();
                yield break;
            }

            var result = task.Result;
            if (result.IsReady)
            {
                _tts = result.Engine;
                _queue?.SetTtsEngine(result.Engine);
                Logger.LogInfo("TTS loaded");
            }
            else if (!result.IsCancelled)
            {
                _ttsError = result.Error;
                Logger.LogError($"TTS load failed: {_ttsError}");
            }
            _settings?.RefreshEngineStatus();
        }

        private static void QuarantineInvalidAsset(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                var quarantinePath = path + ".invalid-" + System.DateTime.Now.ToString("yyyyMMddHHmmss")
                    + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 6);
                File.Move(path, quarantinePath);
                Logger?.LogWarning($"Quarantined invalid asset: {quarantinePath}");
            }
            catch (System.Exception ex)
            {
                Logger?.LogWarning($"Failed to quarantine invalid asset {path}: {ex.Message}");
            }
        }

        private static string ResolveEspeakRoot()
        {
            var assemblyLocation = typeof(SitrepPlugin).Assembly.Location;
            var assemblyDirectory = string.IsNullOrEmpty(assemblyLocation)
                ? null
                : Path.GetDirectoryName(assemblyLocation);
            return assemblyDirectory != null
                ? Path.Combine(assemblyDirectory, "espeak")
                : Path.Combine(Paths.PluginPath, "espeak");
        }

        private static void EnsureOnnxRuntimeNative()
        {
            try
            {
                var assemblyDir = Path.GetDirectoryName(typeof(SitrepPlugin).Assembly.Location);
                var native = assemblyDir != null ? Path.Combine(assemblyDir, "onnxruntime.dll") : null;
                if (native == null || !File.Exists(native)) return;

                var appBase = System.AppDomain.CurrentDomain.BaseDirectory;
                if (string.IsNullOrEmpty(appBase)) return;

                var target = Path.Combine(appBase, "onnxruntime.dll");
                var copy = !File.Exists(target)
                    || new FileInfo(native).LastWriteTimeUtc > new FileInfo(target).LastWriteTimeUtc;
                if (copy)
                {
                    File.Copy(native, target, true);
                    Logger.LogInfo("Deployed onnxruntime.dll to game root for native resolution");
                }
            }
            catch (System.Exception ex)
            {
                Logger?.LogWarning($"EnsureOnnxRuntimeNative failed: {ex.Message}");
            }
        }

        private TtsStatusSnapshot GetTtsStatus()
        {
            if (!string.IsNullOrEmpty(_ttsError))
                return new TtsStatusSnapshot(TtsUiState.Error, _ttsError);
            if (_isDownloading)
                return new TtsStatusSnapshot(TtsUiState.Loading,
                    _downloadStatus ?? "Downloading TTS resources.");
            if (_tts != null && _tts.IsLoaded)
                return new TtsStatusSnapshot(TtsUiState.Ready,
                    "Kokoro model and voice embeddings loaded.");
            return new TtsStatusSnapshot(TtsUiState.Loading,
                _downloadStatus ?? "Initializing TTS engine.");
        }

        private System.Collections.IEnumerator DownloadAndInitTts()
        {
            _isDownloading = true;
            _downloadStatus = "Downloading TTS model (310 MB)...";
            _downloadProgress = 0f;
            Logger.LogInfo(_downloadStatus);
            _settings?.RefreshEngineStatus();

            long lastLog = -1;
            var modelTask = ModelDownloader.DownloadResourceAsync(
                ModelResource.KokoroModel, _config.ModelPath, _lifetimeCts.Token,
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
            if (modelTask.IsFaulted || modelTask.IsCanceled)
            {
                var ex = modelTask.IsFaulted ? modelTask.Exception?.GetBaseException() : null;
                if (modelTask.IsCanceled || ex is System.OperationCanceledException)
                {
                    _isDownloading = false;
                    yield break;
                }
                _downloadStatus = "Model download failed!";
                _ttsError = ex?.Message ?? _downloadStatus;
                Logger.LogError($"Model download failed: {_ttsError}");
                _isDownloading = false;
                _settings?.RefreshEngineStatus();
                yield break;
            }

            _downloadStatus = "Downloading voice embeddings (26 MB)...";
            _downloadProgress = 0f;
            Logger.LogInfo(_downloadStatus);
            _settings?.RefreshEngineStatus();

            lastLog = -1;
            var voicesTask = ModelDownloader.DownloadResourceAsync(
                ModelResource.KokoroVoices, _config.VoicesPath, _lifetimeCts.Token,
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
            if (voicesTask.IsFaulted || voicesTask.IsCanceled)
            {
                var ex = voicesTask.IsFaulted ? voicesTask.Exception?.GetBaseException() : null;
                if (voicesTask.IsCanceled || ex is System.OperationCanceledException)
                {
                    _isDownloading = false;
                    yield break;
                }
                _downloadStatus = "Voices download failed!";
                _ttsError = ex?.Message ?? _downloadStatus;
                Logger.LogError($"Voices download failed: {_ttsError}");
                _isDownloading = false;
                _settings?.RefreshEngineStatus();
                yield break;
            }

            _downloadStatus = "Model files downloaded. Loading TTS...";
            Logger.LogInfo(_downloadStatus);
            _isDownloading = false;
            StartCoroutine(LoadTtsAsync());
        }

        private void Update()
        {
            if (IsSettingsHotkeyPressed())
                _settings?.Toggle();

            if (_settings != null && _settings.IsVisible)
            {
                if (Cursor.lockState != CursorLockMode.None)
                    Cursor.lockState = CursorLockMode.None;
                if (!Cursor.visible)
                    Cursor.visible = true;
            }

            while (_pendingMessages.TryDequeue(out var msg))
                _chat.AppendMessage(msg.Player, msg.Message, "");
        }

        internal static bool IsMouseOverAnyUi()
        {
            var s = SettingsPanel.Active;
            if (s != null && s.IsVisible)
            {
                var mouse = Mouse.current;
                if (mouse != null)
                {
                    if (s.ContainsMouse(mouse.position.ReadValue()))
                        return true;
                }
                else
                {
                    try { if (s.ContainsMouse(Input.mousePosition)) return true; }
                    catch { }
                }
            }

            var chat = Instance?._chat;
            if (chat != null)
            {
                var mouse = Mouse.current;
                if (mouse != null)
                {
                    if (chat.ContainsMouse(mouse.position.ReadValue()))
                        return true;
                }
                else
                {
                    try { if (chat.ContainsMouse(Input.mousePosition)) return true; }
                    catch { }
                }
            }

            return false;
        }

        internal static bool IsMouseOverSettingsWindow()
        {
            var s = SettingsPanel.Active;
            if (s == null || !s.IsVisible)
                return false;

            var mouse = Mouse.current;
            if (mouse != null)
            {
                return s.ContainsMouse(mouse.position.ReadValue());
            }
            try
            {
                return s.ContainsMouse(Input.mousePosition);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsSettingsHotkeyPressed()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                return ctrl && (kb.f1Key.wasPressedThisFrame || kb.insertKey.wasPressedThisFrame);
            }

            bool legacyCtrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            return legacyCtrl && (Input.GetKeyDown(KeyCode.F1) || Input.GetKeyDown(KeyCode.Insert));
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
            ModBarBridge.Unregister("no.sitrep");
            if (!_started)
            {
                Logger?.LogInfo("SITREP destroyed before Start");
                return;
            }
            _config?.Save();
            _harmony?.UnpatchSelf();
            Instance = null;
            _lifetimeCts?.Cancel();
            _queue?.Dispose();
            _audio?.Dispose();
            _tts?.Dispose();
            _chat?.Destroy();
            _settings?.Destroy();
            _lifetimeCts?.Dispose();
            Logger.LogInfo("SITREP shut down");
        }

        private void OnChatMessage(ChatMessage msg)
        {
            _pendingMessages.Enqueue(msg);
        }

        private void TestVoice(string voiceId = null, bool? radioOverride = null)
        {
            _queue?.Enqueue(new ChatMessage
            {
                MsgType = "test",
                Player = "TEST",
                Message = "This is a test of the SITREP voice system.",
                RunTts = true,
                VoiceId = voiceId,
                RadioEffectOverride = radioOverride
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
                else if (m.Name.StartsWith("UserCode_RpcTargetServerMessage"))
                    harmony.Patch(m, postfix: new HarmonyMethod(typeof(Patches), "OnRpcTargetServer"));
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

        public static void OnRpcTargetServer(INetworkPlayer _, string message, bool runTtsIfEnabled)
        {
            SitrepPlugin.SendToAll("msg", "", message, runTtsIfEnabled);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Rewired.Player), "GetAxis", new System.Type[] { typeof(string) })]
        public static bool GetAxisBlockZoom(string actionName, ref float __result)
        {
            if ((actionName == "Zoom View" || actionName == "FOV") && SitrepPlugin.IsMouseOverAnyUi())
            {
                __result = 0f;
                return false;
            }
            return true;
        }

        public static void OnTargetReceive(INetworkPlayer _, string message, Player player, bool allChat)
        {
            if (player != null && player.IsLocalPlayer)
                return;
            string name = "";
            if (player != null)
            {
                try { name = player.GetDisplayName(NuclearOption.Networking.PlayerNameContext.ChatOrLeaderboard); } catch { }
                if (string.IsNullOrEmpty(name)) { try { name = player.SteamID.ToString(); } catch { } }
            }
            SitrepPlugin.SendToAll("target", name, message, true);
        }
    }
}
