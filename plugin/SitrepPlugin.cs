using BepInEx;
using HarmonyLib;
using Mirage;
using NuclearOption.Chat;
using NuclearOption.Networking;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Sitrep
{
    [BepInPlugin("dev.kilo.sitrep", "SITREP", "1.0.0")]
    public class SitrepPlugin : BaseUnityPlugin
    {
        private static readonly BlockingCollection<byte[]> _queue =
            new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>(), 256);
        private static volatile bool _running = true;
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

                new Thread(WriterLoop) { IsBackground = true }.Start();
            }
            catch (Exception ex)
            {
                _log.LogError(string.Format("Init error: {0}", ex.Message));
            }
        }

        private void PatchUserCodes(Harmony harmony)
        {
            var type = typeof(ChatManager);
            foreach (var m in AccessTools.GetDeclaredMethods(type))
            {
                try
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
                catch (Exception ex)
                {
                    _log.LogError(string.Format("Failed to patch {0}: {1}", m.Name, ex.Message));
                }
            }
        }

        // OnDestroy and OnApplicationQuit intentionally empty.
        // The WriterLoop thread and pipe handles are cleaned up by the OS on process exit.
        // Calling Dispose here would race with WaitForConnection, corrupting Win32 pipe state.

        private void WriterLoop()
        {
            var localAddr = IPAddress.Loopback;
            int port = 49152;

            while (_running)
            {
                try
                {
                    var listener = new TcpListener(localAddr, port);
                    listener.Start(1);

                    using (var client = listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        _log.LogInfo("Client connected");

                        while (_running)
                        {
                            byte[] data = _queue.Take();
                            stream.Write(data, 0, data.Length);
                            stream.Flush();
                        }
                    }

                    listener.Stop();
                }
                catch (Exception ex)
                {
                    _log.LogInfo(string.Format("TCP cycle ended: {0}", ex.Message));
                    Thread.Sleep(500);
                }
            }
        }

        internal static void SendToAll(string type, string player, string message, bool runTts)
        {
            string json = BuildJson(type, player, message, runTts);
            _queue.TryAdd(Encoding.UTF8.GetBytes(json + "\n"));
        }

        private static string BuildJson(string type, string player, string message, bool runTts)
        {
            return "{\"t\":\"" + Escape(type) + "\",\"p\":\"" + Escape(player) + "\",\"m\":\"" + Escape(message) + "\",\"r\":" + (runTts ? "true" : "false") + ",\"d\":null,\"v\":1}";
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"':  sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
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
