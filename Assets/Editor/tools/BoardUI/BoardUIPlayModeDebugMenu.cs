using System;
using System.Collections.Generic;
using AuctionRemake.Data;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.Networking;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.EditorTools.BoardUI
{
    /// <summary>
    /// Play Mode 下的棋盘与披露链路调试菜单（纯编辑器工具，不修改正式场景与运行期业务代码）。
    /// 支持在运行期一键开局、按揭示类型下发真实线索、验证席位私密隔离、全盘揭示与重开新局。
    /// </summary>
    [InitializeOnLoad]
    public static class BoardUIPlayModeDebugMenu
    {
        private const string ClueCatalogAssetPath = "Assets/Data/SOdata/AuctionClueCatalog.asset";
        private const string DefaultListenAddress = "127.0.0.1";
        private const int DefaultPort = 7777;
        private const int DefaultColumns = 12;
        private const int DefaultRows = 10;
        private const int DefaultTargetCells = 101;

        private static int nextSeed = 42;
        private static int nextGrantId = 1;
        private static int clueCursor;
        private static bool waitingForHostReady;
        private static double hostWaitDeadline;

        /// <summary>注册 Play Mode 状态变化监听，确保退出运行态时重置全部调试状态。</summary>
        static BoardUIPlayModeDebugMenu()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        /// <summary>退出 Play Mode 时清理等待回调并重置种子与发放编号。</summary>
        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode || state == PlayModeStateChange.EnteredEditMode)
            {
                StopWaitingForHost();
                nextSeed = 42;
                nextGrantId = 1;
                clueCursor = 0;
            }
        }

        /// <summary>校验菜单项仅在 Play Mode 下可点击。</summary>
        private static bool IsPlaying() => EditorApplication.isPlaying;

        /// <summary>校验线索与揭示菜单项需在 Play Mode 且服务端流程已就绪时可用。</summary>
        private static bool IsServerFlowReady()
        {
            if (!EditorApplication.isPlaying) return false;
            var bootstrap = UnityEngine.Object.FindFirstObjectByType<AuctionMatchBootstrap>(FindObjectsInactive.Include);
            var sync = UnityEngine.Object.FindFirstObjectByType<BoardDisclosureSync>(FindObjectsInactive.Include);
            return bootstrap != null && bootstrap.ServerFlow != null && sync != null && sync.IsServerReady;
        }

        /// <summary>一键准备并开启 12×10 盲盒对局：若尚未建房则自动启动 Host，切到主棋盘界面并绑定全部已连接席位。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：一键开局（12×10）", false, 100)]
        public static void QuickStartMatch()
        {
            if (!TryFindSceneComponents(out DirectIpConnectionEntry directIp, out NetworkSession session,
                    out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap))
            {
                return;
            }

            SwitchToMainAuctionUI();

            if (sync.IsServerReady && bootstrap.ServerFlow != null)
            {
                StartRoundInternal(sync, bootstrap, 42);
                nextSeed = 43;
                return;
            }

            if (session.State == NetworkSessionState.Offline)
            {
                if (!directIp.StartHost(DefaultListenAddress, DefaultPort))
                {
                    Debug.LogError($"[BoardUI 调试] 自动启动 Host 失败：{session.LastError}");
                    return;
                }
            }
            else if (session.Role == NetworkSessionRole.Client)
            {
                Debug.LogWarning("[BoardUI 调试] 当前实例处于 Client 角色，无法在客户端发起开局，请在 Host 端执行。");
                return;
            }

            StartWaitingForHostThenBeginRound();
        }

        /// <summary>控制「一键开局」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：一键开局（12×10）", true)]
        private static bool ValidateQuickStartMatch() => IsPlaying();

        /// <summary>向全部席位下发 1 条仅揭示轮廓的真实公共线索。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 纯轮廓", false, 120)]
        public static void GrantPublicOutlineClue() => GrantClueByEffect(Effect.Outline, BoardDisclosure.Public, "纯轮廓");

        /// <summary>控制「纯轮廓线索」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 纯轮廓", true)]
        private static bool ValidateGrantPublicOutlineClue() => IsServerFlowReady();

        /// <summary>向全部席位下发 1 条揭示轮廓与品质的真实公共线索。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 轮廓+品质", false, 121)]
        public static void GrantPublicOutlineQualityClue() =>
            GrantClueByEffect(Effect.Outline | Effect.Quality, BoardDisclosure.Public, "轮廓+品质");

        /// <summary>控制「轮廓+品质线索」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 轮廓+品质", true)]
        private static bool ValidateGrantPublicOutlineQualityClue() => IsServerFlowReady();

        /// <summary>向全部席位下发 1 条揭示轮廓与品类的真实公共线索。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 轮廓+品类", false, 122)]
        public static void GrantPublicOutlineCategoryClue() =>
            GrantClueByEffect(Effect.Outline | Effect.Category, BoardDisclosure.Public, "轮廓+品类");

        /// <summary>控制「轮廓+品类线索」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 轮廓+品类", true)]
        private static bool ValidateGrantPublicOutlineCategoryClue() => IsServerFlowReady();

        /// <summary>向全部席位下发 1 条揭示轮廓、品质与品类的真实公共线索。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 轮廓+品质+品类", false, 123)]
        public static void GrantPublicOutlineQualityCategoryClue() =>
            GrantClueByEffect(Effect.Outline | Effect.Quality | Effect.Category, BoardDisclosure.Public, "轮廓+品质+品类");

        /// <summary>控制「轮廓+品质+品类线索」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 轮廓+品质+品类", true)]
        private static bool ValidateGrantPublicOutlineQualityCategoryClue() => IsServerFlowReady();

        /// <summary>向全部席位下发 1 条完整信息公共线索。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 完整信息", false, 124)]
        public static void GrantPublicFullInfoClue() =>
            GrantClueByEffect(Effect.FullInformation, BoardDisclosure.Public, "完整信息");

        /// <summary>控制「完整信息公共线索」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发公共线索 — 完整信息", true)]
        private static bool ValidateGrantPublicFullInfoClue() => IsServerFlowReady();

        /// <summary>仅向 0 号席位（Host 本地玩家）下发 1 条私密完整信息线索，便于双端验证私密隔离。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发私密线索（仅席位0）— 完整信息", false, 125)]
        public static void GrantPrivateFullInfoClueForSeat0() =>
            GrantClueByEffect(Effect.FullInformation, 0, "私密完整信息(席位0)");

        /// <summary>控制「私密完整信息线索」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：下发私密线索（仅席位0）— 完整信息", true)]
        private static bool ValidateGrantPrivateFullInfoClueForSeat0() => IsServerFlowReady();

        /// <summary>触发全盘揭示，向所有已绑定席位公开本局全部藏品。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：全盘揭示（RevealAll）", false, 140)]
        public static void RevealAll()
        {
            if (!TryFindSceneComponents(out _, out _, out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap))
                return;

            BindAllConnectedClients(sync);
            bootstrap.ServerFlow.RevealAll();
            Debug.Log($"[BoardUI 调试] 已执行 RevealAll（当前本地版本 v{sync.View?.Version ?? 0}）。");
        }

        /// <summary>控制「全盘揭示」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：全盘揭示（RevealAll）", true)]
        private static bool ValidateRevealAll() => IsServerFlowReady();

        /// <summary>不断开网络连接，使用递增的新种子立即重开一局 12×10 盲盒并清空棋盘。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：重开新种子盲盒", false, 141)]
        public static void RestartWithNextSeed()
        {
            if (!TryFindSceneComponents(out _, out _, out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap))
                return;

            SwitchToMainAuctionUI();
            StartRoundInternal(sync, bootstrap, nextSeed++);
        }

        /// <summary>控制「重开新种子盲盒」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：重开新种子盲盒", true)]
        private static bool ValidateRestartWithNextSeed() => IsServerFlowReady();

        /// <summary>开始在编辑器帧更新中等待 Host 启动完成，就绪后自动开局。</summary>
        private static void StartWaitingForHostThenBeginRound()
        {
            StopWaitingForHost();
            waitingForHostReady = true;
            hostWaitDeadline = EditorApplication.timeSinceStartup + 8.0;
            EditorApplication.update += PollHostReady;
            Debug.Log("[BoardUI 调试] 正在启动 Host，就绪后将自动开局...");
        }

        /// <summary>轮询 Host 与场景网络对象就绪状态，就绪后绑定席位并开启首局。</summary>
        private static void PollHostReady()
        {
            if (!waitingForHostReady || !EditorApplication.isPlaying)
            {
                StopWaitingForHost();
                return;
            }

            if (EditorApplication.timeSinceStartup > hostWaitDeadline)
            {
                StopWaitingForHost();
                Debug.LogError("[BoardUI 调试] 等待 Host 与 BoardDisclosureSync 就绪超时。");
                return;
            }

            var sync = UnityEngine.Object.FindFirstObjectByType<BoardDisclosureSync>(FindObjectsInactive.Include);
            var bootstrap = UnityEngine.Object.FindFirstObjectByType<AuctionMatchBootstrap>(FindObjectsInactive.Include);
            if (sync == null || bootstrap == null || !sync.IsServerReady || bootstrap.ServerFlow == null)
                return;

            StopWaitingForHost();
            StartRoundInternal(sync, bootstrap, 42);
            nextSeed = 43;
        }

        /// <summary>停止轮询 Host 就绪状态。</summary>
        private static void StopWaitingForHost()
        {
            if (!waitingForHostReady) return;
            waitingForHostReady = false;
            EditorApplication.update -= PollHostReady;
        }

        /// <summary>绑定全部已连接客户端并调用服务端流程生成新一局棋盘。</summary>
        private static void StartRoundInternal(BoardDisclosureSync sync, AuctionMatchBootstrap bootstrap, int seed)
        {
            int boundCount = BindAllConnectedClients(sync);
            AuctionBoard board = bootstrap.ServerFlow.StartRound(
                new BoardGenerationRequest(DefaultColumns, DefaultRows, DefaultTargetCells, seed));
            nextGrantId = 1;
            Debug.Log($"[BoardUI 调试] 已开局：12×10（目标 {DefaultTargetCells} 格，seed={seed}，共 {board.BoardItems.Count} 件藏品，已绑定 {boundCount} 个席位）。");
        }

        /// <summary>从线索目录中轮询选取匹配揭示效果的线索并下发，自动跳过当前盘面无有效目标的条目。</summary>
        private static void GrantClueByEffect(Effect wantedEffect, int audience, string label)
        {
            if (!TryFindSceneComponents(out _, out _, out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap))
                return;

            BindAllConnectedClients(sync);

            AuctionClueCatalog clueCatalog = AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>(ClueCatalogAssetPath);
            if (clueCatalog == null || clueCatalog.Entries.Count == 0)
            {
                Debug.LogError($"[BoardUI 调试] 未找到或空线索目录：{ClueCatalogAssetPath}");
                return;
            }

            var candidates = new List<AuctionClueCatalog.Entry>();
            for (int i = 0; i < clueCatalog.Entries.Count; i++)
            {
                AuctionClueCatalog.Entry entry = clueCatalog.Entries[i];
                if (entry != null && entry.HasValidRule && entry.RevealEffects == wantedEffect)
                    candidates.Add(entry);
            }

            if (candidates.Count == 0)
            {
                Debug.LogWarning($"[BoardUI 调试] 线索目录中没有匹配「{label}」({wantedEffect}) 的有效条目。");
                return;
            }

            // 从轮询游标起尝试所有匹配线索，确保连续点击时能依次覆盖不同规则并跳过本局无目标的规则。
            for (int offset = 0; offset < candidates.Count; offset++)
            {
                int index = (clueCursor + offset) % candidates.Count;
                AuctionClueCatalog.Entry clue = candidates[index];
                if (bootstrap.ServerFlow.GrantClue(nextGrantId, clue, audience, out ClueEntry granted))
                {
                    clueCursor = (index + 1) % candidates.Count;
                    int grantId = nextGrantId++;
                    string targetDesc = audience == BoardDisclosure.Public ? "公共(全席)" : $"私密(席位{audience})";
                    Debug.Log($"[BoardUI 调试] 已下发线索 #{grantId} [{label} / {targetDesc}]：命中 {granted.Result.ItemIds.Count} 件（规则：{clue.Text}）。");
                    return;
                }
            }

            Debug.LogWarning($"[BoardUI 调试] 当前盘面下未能为「{label}」结算到有效线索（请先执行「一键开局」或换一种线索）。");
        }

        /// <summary>将当前所有已连接的 NGO 客户端按顺序绑定到 0..3 号席位，兼容后加入的远程客户端。</summary>
        private static int BindAllConnectedClients(BoardDisclosureSync sync)
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !sync.IsServerReady) return 0;

            var clientIds = new List<ulong>(manager.ConnectedClientsIds);
            clientIds.Sort();

            int boundCount = 0;
            for (int i = 0; i < clientIds.Count && i < BoardDisclosure.SeatCount; i++)
            {
                ulong clientId = clientIds[i];
                // 优先按序号绑定空闲席位；已绑定过的连接会被 BindSeat 幂等跳过。
                for (int seat = 0; seat < BoardDisclosure.SeatCount; seat++)
                {
                    if (sync.BindSeat(clientId, seat))
                    {
                        boundCount++;
                        break;
                    }
                }
            }

            return boundCount;
        }

        /// <summary>查找 MainLogicScene 中的网络、同步与装配根组件。</summary>
        private static bool TryFindSceneComponents(
            out DirectIpConnectionEntry directIp,
            out NetworkSession session,
            out BoardDisclosureSync sync,
            out AuctionMatchBootstrap bootstrap)
        {
            directIp = UnityEngine.Object.FindFirstObjectByType<DirectIpConnectionEntry>(FindObjectsInactive.Include);
            session = directIp != null ? directIp.Session : UnityEngine.Object.FindFirstObjectByType<NetworkSession>(FindObjectsInactive.Include);
            sync = UnityEngine.Object.FindFirstObjectByType<BoardDisclosureSync>(FindObjectsInactive.Include);
            bootstrap = UnityEngine.Object.FindFirstObjectByType<AuctionMatchBootstrap>(FindObjectsInactive.Include);

            if (directIp == null || session == null || sync == null || bootstrap == null)
            {
                Debug.LogError("[BoardUI 调试] 当前场景缺少 DirectIpConnectionEntry / NetworkSession / BoardDisclosureSync / AuctionMatchBootstrap，请确认已打开 MainLogicScene。");
                return false;
            }

            return true;
        }

        /// <summary>隐藏大厅界面并显示主拍卖棋盘界面，便于直接观察棋盘动态变化。</summary>
        private static void SwitchToMainAuctionUI()
        {
            GameObject uiRoot = GameObject.Find("UI");
            if (uiRoot == null) return;

            Transform lobby = uiRoot.transform.Find("AuctionLobbyUI");
            Transform mainAuction = uiRoot.transform.Find("MainAuctionUI");
            if (lobby != null) lobby.gameObject.SetActive(false);
            if (mainAuction != null) mainAuction.gameObject.SetActive(true);
        }
    }
}
