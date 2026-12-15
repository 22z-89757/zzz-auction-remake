using System;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.Networking;
using AuctionRemake.UI;
using AuctionRemake.UI.Lobby;
using UnityEngine;

namespace AuctionRemake.Gameplay
{
    /// <summary>主场景装配根，在界面启用前接通会话、房间和场景流程，为每局提供独立快照。</summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class AuctionGameBootstrap : MonoBehaviour
    {
        [SerializeField] private DirectIpConnectionEntry connection;
        [SerializeField] private SteamConnectionEntry steamConnection;
        [SerializeField] private DirectIpConnectionPanel connectionPanel;
        [SerializeField] private AuctionRoom room;
        [SerializeField] private AuctionLobbyVisualController lobby;
        [SerializeField] private AuctionBoardSceneFlow sceneFlow;
        [SerializeField] private GameUIManager gameUI;
        [SerializeField] private AuctionBoardSettings boardSettings;

        /// <summary>主场景加载时统一注入依赖，确保审批和界面事件使用同一会话。</summary>
        private void Awake()
        {
            NetworkSession session = connection.Session;
            var saves = new PlayerSaveService(PlayerSaveService.GetDirectory(), lobby.PhaseSettings.PlayerProfile.InitialBalance);
            room.Initialize(session.Manager, lobby, saves, gameUI.Characters);
            connectionPanel.Initialize(connection, steamConnection, room, saves);
            gameUI.Initialize(session, room, sceneFlow, saves, lobby);
            gameUI.BindButtonClickSounds(connectionPanel.gameObject);
            sceneFlow.Initialize(session, room, CreateMatchContext, gameUI, saves);

            // StartUI 根节点常驻以监听房间变化，界面管理器只切换其下的 Layout。
            connectionPanel.gameObject.SetActive(true);
        }

        /// <summary>场次已锁定且全员加载完成后，读取服务端仍在线的席位和本局生成参数。</summary>
        private AuctionMatchContext CreateMatchContext(int seed)
        {
            if (boardSettings == null)
                throw new InvalidOperationException("主装配根缺少共用棋盘配置 AuctionBoardSettings。");

            var request = new BoardGenerationRequest(
                boardSettings.Columns, boardSettings.Rows, boardSettings.MinTargetCells, boardSettings.MaxTargetCells, seed);
            var seats = new ulong?[AuctionMatchContext.SeatCount];
            var names = new string[seats.Length];
            var balances = new long[seats.Length];
            var characterIds = new int[seats.Length];
            for (int i = 0; i < seats.Length; i++)
            {
                ulong id = room.Member(i);
                if (id == AuctionRoom.Empty) continue;
                seats[i] = id;
                names[i] = room.NameAt(i);
                characterIds[i] = room.CharacterIdAt(i);
                balances[i] = room.GetBalance(id);
            }
            var characters = SeatCharacter.Draw(characterIds, gameUI.Characters.PortraitCount, new System.Random(seed));
            return new AuctionMatchContext(room.HallIndex, request, seats, balances, names, characters);
        }
    }
}
