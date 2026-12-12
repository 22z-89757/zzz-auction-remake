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
        private static AuctionBoardSceneFlow pendingSceneFlow;
        private static NetworkSession pendingSession;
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
            if (!EditorApplication.isPlaying || pendingSceneFlow != null) return false;
            var flow = UnityEngine.Object.FindFirstObjectByType<AuctionBoardSceneFlow>();
            return flow != null && !flow.IsTransitioning && TryGetServerBoard(out _, out _);
        }

        /// <summary>一键准备并开启 12×10 盲盒对局：若尚未建房则自动启动 Host，切到主棋盘界面并绑定全部已连接席位。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：一键开局（12×10）", false, 100)]
        public static void QuickStartMatch()
        {
            var directIp = UnityEngine.Object.FindFirstObjectByType<DirectIpConnectionEntry>();
            var sceneFlow = UnityEngine.Object.FindFirstObjectByType<AuctionBoardSceneFlow>();
            if (directIp == null || directIp.Session == null || sceneFlow == null)
            {
                Debug.LogError("[BoardUI 调试] 请从 MainLogicScene 启动，确保已挂载直连入口和棋盘场景控制器。");
                return;
            }

            if (pendingSceneFlow != null || sceneFlow.IsTransitioning) return;

            NetworkSession session = directIp.Session;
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

            if (TryGetServerBoard(out var sync, out var bootstrap))
            {
                StartRoundInternal(sync, bootstrap, 42);
                nextSeed = 43;
                return;
            }
            pendingSceneFlow = sceneFlow;
            pendingSession = session;
            hostWaitDeadline = EditorApplication.timeSinceStartup + 30.0;
            EditorApplication.update += PollHostReady;
        }

        /// <summary>控制「一键开局」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：一键开局（12×10）", true)]
        private static bool ValidateQuickStartMatch() => IsPlaying() && pendingSceneFlow == null;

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
            if (!TryGetServerBoard(out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap))
                return;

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
            if (!TryGetServerBoard(out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap))
                return;

            StartRoundInternal(sync, bootstrap, nextSeed++);
        }

        /// <summary>控制「重开新种子盲盒」菜单项的启用状态。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/PlayMode：重开新种子盲盒", true)]
        private static bool ValidateRestartWithNextSeed() => IsServerFlowReady();

        /// <summary>等待联机场景加载完成再绑定席位，避免客户端尚未生成同步对象时发送快照。</summary>
        private static void PollHostReady()
        {
            if (!EditorApplication.isPlaying || pendingSceneFlow == null || pendingSession == null ||
                pendingSession.State == NetworkSessionState.Offline || pendingSession.State == NetworkSessionState.Stopping)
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

            if (pendingSession.State != NetworkSessionState.Active || pendingSceneFlow.IsTransitioning)
                return;

            if (!TryGetServerBoard(out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap))
            {
                pendingSceneFlow.EnterBoardWithSeed(42);
                if (!pendingSceneFlow.IsTransitioning)
                {
                    StopWaitingForHost();
                    Debug.LogError("[BoardUI 调试] 无法加载棋盘场景或装配服务端。");
                }
                return;
            }

            StopWaitingForHost();
            nextGrantId = 1;
            nextSeed = 43;
        }

        /// <summary>停止轮询 Host 就绪状态。</summary>
        private static void StopWaitingForHost()
        {
            pendingSceneFlow = null;
            pendingSession = null;
            EditorApplication.update -= PollHostReady;
        }

        /// <summary>绑定全部已连接客户端并调用服务端流程生成新一局棋盘。</summary>
        private static void StartRoundInternal(BoardDisclosureSync sync, AuctionMatchBootstrap bootstrap, int seed)
        {
            int boundCount = NetworkManager.Singleton.ConnectedClientsIds.Count;
            AuctionBoard board = bootstrap.ServerFlow.StartRound(
                new BoardGenerationRequest(DefaultColumns, DefaultRows, DefaultTargetCells, seed));
            nextGrantId = 1;
            Debug.Log($"[BoardUI 调试] 已开局：12×10（目标 {DefaultTargetCells} 格，seed={seed}，共 {board.BoardItems.Count} 件藏品，已绑定 {boundCount} 个席位）。");
        }

        /// <summary>从线索目录中轮询选取匹配揭示效果的线索并下发，自动跳过当前盘面无有效目标的条目。</summary>
        private static void GrantClueByEffect(Effect wantedEffect, int audience, string label)
        {
            if (!TryGetServerBoard(out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap))
                return;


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

        /// <summary>通过当前单局装配根取得配套的服务端同步对象。</summary>
        private static bool TryGetServerBoard(out BoardDisclosureSync sync, out AuctionMatchBootstrap bootstrap)
        {
            bootstrap = UnityEngine.Object.FindFirstObjectByType<AuctionMatchBootstrap>();
            sync = bootstrap != null ? bootstrap.DisclosureSync : null;
            return sync != null && sync.IsServerReady && bootstrap.ServerFlow != null;
        }
    }
}
