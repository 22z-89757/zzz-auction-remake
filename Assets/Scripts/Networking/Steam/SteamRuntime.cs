using System;
using UnityEngine;
#if !UNITY_ANDROID && !DISABLESTEAMWORKS
using Steamworks;
#endif

namespace AuctionRemake.Networking
{
    /// <summary>在主线程管理 Steam 客户端、回调泵和本地身份；Android 或禁用 Steam 时退化为空实现。</summary>
    internal sealed class SteamRuntime : IDisposable
    {
        internal const string MobileUnavailableMessage = "手机端不可用，请使用本地局域网联机。";

#if !UNITY_ANDROID && !DISABLESTEAMWORKS
        private bool initialized;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        /// <summary>读取 Windows 预加载结果，未启用插件时仍可走常规初始化。</summary>
        [System.Runtime.InteropServices.DllImport("SteamOverlayStartup")]
        private static extern int SteamStartupResult();
#endif

        /// <summary>记录独立程序的 Steam 启动条件，避免记录用户身份和房间号。</summary>
        private static string Unavailable(string message)
        {
            Debug.LogWarning($"[Steam] {message}");
            return message;
        }
        public bool Online => initialized && SteamUser.BLoggedOn();
        public ulong UserId => SteamUser.GetSteamID().m_SteamID;

        /// <summary>优先使用 Steam 启动环境，开发时回退到 Spacewar 测试应用。</summary>
        public string EnsureOnline()
        {
            try
            {
                if (!initialized)
                {
                    Debug.Log($"[Steam] Init. build={Application.buildGUID}, appIdFile={System.IO.File.Exists("steam_appid.txt")}, graphics={SystemInfo.graphicsDeviceType}");
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                    try { Debug.Log($"[Steam] Early init result={SteamStartupResult()}"); }
                    catch (DllNotFoundException) { Debug.LogWarning("[Steam] Early init unavailable."); }
                    catch (EntryPointNotFoundException) { Debug.LogWarning("[Steam] Early init version mismatch."); }
#endif
                    if (!SteamAPI.IsSteamRunning()) return Unavailable("未检测到 Steam，请先启动并登录客户端。");
                    string previous = Environment.GetEnvironmentVariable("SteamAppId");
                    try
                    {
                        if (string.IsNullOrEmpty(previous) && !System.IO.File.Exists("steam_appid.txt"))
                            Environment.SetEnvironmentVariable("SteamAppId", "480");
                        var result = SteamAPI.InitEx(out string detail);
                        initialized = result == ESteamAPIInitResult.k_ESteamAPIInitResult_OK;
                        if (!initialized)
                        {
                            Debug.LogWarning($"[Steam] InitEx: {result} ({(int)result}) {detail}");
                            return Unavailable($"Steam 初始化失败（{(int)result}），请检查 AppID 和 Steam 登录状态。");
                        }
                    }
                    finally
                    {
                        Environment.SetEnvironmentVariable("SteamAppId", previous);
                    }
                    Debug.Log($"[Steam] Ready. AppID={SteamUtils.GetAppID()}, online={Online}, overlay={SteamUtils.IsOverlayEnabled()}");
                    SteamNetworkingUtils.InitRelayNetworkAccess();
                }
                return Online ? null : Unavailable("Steam 处于离线状态，请登录后重试。");
            }
            catch (DllNotFoundException e)
            {
                Debug.LogWarning($"[Steam] {e.Message}");
                return Unavailable("缺少 Steam 运行库，请完整解压游戏并检查 steam_api64.dll。");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Steam] {e}");
                return "无法加载 Steam SDK，请检查安装和运行平台。";
            }
        }

        /// <summary>在 Unity 主线程派发 Steam 事件。</summary>
        public void Tick()
        {
            if (initialized) SteamAPI.RunCallbacks();
        }

        /// <summary>所有大厅和传输资源释放后关闭 SDK。</summary>
        public void Dispose()
        {
            if (initialized) SteamAPI.Shutdown();
            initialized = false;
        }
#else
        /// <summary>禁用 Steam 的平台上始终离线。</summary>
        public bool Online => false;

        /// <summary>禁用 Steam 的平台上无本地 Steam 身份。</summary>
        public ulong UserId => 0;

        /// <summary>禁用 Steam 的平台上直接返回不可用提示，不调用任何 Steamworks 接口。</summary>
        public string EnsureOnline() => MobileUnavailableMessage;

        /// <summary>禁用 Steam 的平台上无需派发回调。</summary>
        public void Tick() { }

        /// <summary>禁用 Steam 的平台上无需释放 SDK。</summary>
        public void Dispose() { }
#endif
    }
}
