using BepInEx;
using HarmonyLib;
using Mirage;
using NuclearOption.Chat;
using NuclearOption.Networking;
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace Sitrep
{
    [BepInPlugin("dev.kilo.sitrep", "SITREP", "1.0.0")]
    public class SitrepPlugin : BaseUnityPlugin
    {
        private static NamedPipeServerStream _pipe;
        private static readonly object _lock = new object();
        private static bool _running = true;
        private static bool _clientDisconnected = false;
        private static BepInEx.Logging.ManualLogSource _log;

        void Awake()
        {
            _log = Logger;
            _log.LogInfo("Starting...");

            try
            {
                var harmony = Harmony.CreateAndPatchAll(typeof(Patches));
                PatchUserCodes(harmony);
                _log.LogInfo("Harmony patches active");

                _pipe = new NamedPipeServerStream("Sitrep", PipeDirection.Out, 1, PipeTransmissionMode.Byte);
                new Thread(AcceptorLoop) { IsBackground = true }.Start();
            }
            catch (Exception ex)
            {
                _log.LogError(string.Format("Init error: {0}", ex.Message));
            }
        }

        private void PatchUserCodes(Harmony harmony)
        {
            try
            {
                var type = typeof(ChatManager);
                foreach (var m in AccessTools.GetDeclaredMethods(type))
                {
                    if (m.Name.StartsWith("UserCode_RpcServerMessage"))
                    {
                        harmony.Patch(m, postfix: new HarmonyMethod(typeof(Patches), "OnRpcServer"));
                        _log.LogInfo(string.Format("Patched {0}", m.Name));
                    }
                    else if (m.Name.StartsWith("UserCode_TargetReceiveMessage"))
                    {
                        harmony.Patch(m, postfix: new HarmonyMethod(typeof(Patches), "OnTargetReceive"));
                        _log.LogInfo(string.Format("Patched {0}", m.Name));
                    }
                }
            }
            catch (Exception ex)
            {
                _log.LogError(string.Format("PatchUserCodes: {0}", ex.Message));
            }
        }

        // OnDestroy and OnApplicationQuit intentionally empty.
        // The AcceptorLoop thread and pipe handle are cleaned up by the OS on process exit.
        // Calling Dispose here would race with WaitForConnection in the AcceptorLoop,
        // corrupting the Win32 pipe state (ERROR_BROKEN_PIPE on next client connect).

        private void AcceptorLoop()
        {
            while (_running)
            {
                try
                {
                    _pipe.WaitForConnection();
                    _log.LogInfo("Client connected");
                    _clientDisconnected = false;

                    while (_running && !_clientDisconnected)
                    {
                        Thread.Sleep(200);
                    }

                    if (_running && _clientDisconnected)
                    {
                        _log.LogInfo("Client disconnected, recycling pipe");
                        _pipe.Disconnect();
                    }
                }
                catch (Exception ex)
                {
                    _log.LogError(string.Format("Acceptor: {0}", ex.Message));
                    Thread.Sleep(1000);
                }
            }
        }

        internal static void SendToAll(string type, string player, string message, bool runTts)
        {
            string json = "{\"t\":\"" + Escape(type) + "\",\"p\":\"" + Escape(player) + "\",\"m\":\"" + Escape(message) + "\",\"r\":" + (runTts ? "true" : "false") + ",\"d\":null}";
            byte[] data = Encoding.UTF8.GetBytes(json + "\n");

            lock (_lock)
            {
                if (_pipe == null)
                    return;

                try
                {
                    _pipe.Write(data, 0, data.Length);
                    _pipe.Flush();
                }
                catch (IOException)
                {
                    _log.LogInfo("Write failed, client disconnected");
                    _clientDisconnected = true;
                }
            }
        }

        private static string Escape(string s)
        {
            return s.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\n", "\\n")
                    .Replace("\r", "\\r")
                    .Replace("\t", "\\t");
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
            if (player != null) {
                try { name = player.PlayerName; } catch { }
                if (string.IsNullOrEmpty(name)) { try { name = player.SteamID.ToString(); } catch { } }
            }
            SitrepPlugin.SendToAll("target", name, message, false);
        }
    }
}
