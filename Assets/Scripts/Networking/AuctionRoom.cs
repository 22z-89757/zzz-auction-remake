using System;
using System.Collections.Generic;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI.Lobby;
using Unity.Netcode;
using UnityEngine;

namespace AuctionRemake.Networking
{
    /// <summary>由服务端维护四个固定席位及场次，房间跨局保留。</summary>
    public sealed class AuctionRoom : NetworkBehaviour
    {
        public const ulong Empty = ulong.MaxValue;
        [SerializeField] private NetworkManager manager;
        [SerializeField] private AuctionLobbyVisualController lobby;
        // NGO 在审批回调之后才批量建立连接，同帧申请也要计入容量。
        private readonly HashSet<ulong> admitted = new();
        private NetworkList<ulong> seats;
        private readonly NetworkVariable<int> hall = new();
        public event Action Changed;
        public bool Solo { get; private set; }

        /// <summary>单人模式沿用本地主机流程，拒绝其他连接。</summary>
        public bool StartSolo(DirectIpConnectionEntry entry)
        {
            if (entry.Session.State != NetworkSessionState.Offline) return false;
            Solo = true;
            if (entry.StartHost("127.0.0.1", 7777)) return true;
            Solo = false;
            return false;
        }

        public bool InMatch { get; private set; }
        public int Count { get; private set; }
        public bool CanStart => IsSpawned && IsServer && !InMatch && Count > 0 &&
            Count == admitted.Count && Count == manager.ConnectedClientsIds.Count;

        /// <summary>房间场景在启动网络前注册准入检查。</summary>
        private void Awake()
        {
            seats = new NetworkList<ulong>();
            manager.ConnectionApprovalCallback = Approve;
            lobby.HallSelected += SelectHall;
        }

        /// <summary>只允许大厅空位接收新连接，已批准但仍在同步场景的连接也占用名额。</summary>
        private void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            if (request.ClientNetworkId == Unity.Netcode.NetworkManager.ServerClientId) admitted.Clear();
            bool full = admitted.Count >= BoardDisclosure.SeatCount;
            bool privateRoom = Solo && request.ClientNetworkId != Unity.Netcode.NetworkManager.ServerClientId;
            response.Approved = !privateRoom && !InMatch && !full;
            response.CreatePlayerObject = false;
            if (response.Approved) admitted.Add(request.ClientNetworkId);
            else response.Reason = privateRoom ? "单人游戏无法加入。" : InMatch ? "对局进行中，请稍后加入。" : "房间已满。";
        }

        /// <summary>建立本次会话的席位表，客户端从同步快照还原成员及场次。</summary>
        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                seats.Clear();
                for (int i = 0; i < BoardDisclosure.SeatCount; i++) seats.Add(Empty);
                hall.Value = Math.Max(0, lobby.SelectedIndex);
                manager.OnClientConnectedCallback += Join;
                manager.OnClientDisconnectCallback += Leave;
                foreach (ulong id in manager.ConnectedClientsIds) Join(id);
            }
            seats.OnListChanged += OnSeatsChanged;
            hall.OnValueChanged += OnHallChanged;
            lobby.CanSelectHall = IsServer;
            OnHallChanged(-1, hall.Value);
            Refresh();
        }

        /// <summary>返回指定席位的连接 ID，未连接时返回空席标记。</summary>
        public ulong Member(int index) => IsSpawned && index < seats.Count ? seats[index] : Empty;

        /// <summary>优先填补离开玩家的空位，不移动其他席位。</summary>
        private void Join(ulong id)
        {
            admitted.Add(id);
            if (seats.Contains(id)) return;
            int index = seats.IndexOf(Empty);
            if (index >= 0) seats[index] = id;
        }

        /// <summary>离开时仅释放自己的席位。</summary>
        private void Leave(ulong id)
        {
            admitted.Remove(id);
            int index = seats.IndexOf(id);
            if (index >= 0) seats[index] = Empty;
            else Refresh();
        }

        /// <summary>把成员列表变更转发给本地界面。</summary>
        private void OnSeatsChanged(NetworkListEvent<ulong> change) => Refresh();

        /// <summary>按已分配席位统计人数。</summary>
        private void Refresh()
        {
            Count = 0;
            foreach (ulong id in seats)
                if (id != Empty) Count++;
            Changed?.Invoke();
        }

        /// <summary>房主选择场次后广播给全员。</summary>
        private void SelectHall(int index)
        {
            if (IsSpawned && IsServer && !InMatch) hall.Value = index;
        }

        /// <summary>客户端跟随房主的选择。</summary>
        private void OnHallChanged(int previous, int current)
        {
            if (!IsServer) lobby.SelectHall(current, true);
        }

        /// <summary>加载前锁定场次与准入，卸载后重新开放。</summary>
        public void SetInMatch(bool value)
        {
            if (!IsServer) return;
            InMatch = value;
            lobby.CanSelectHall = !value;
            Changed?.Invoke();
        }

        /// <summary>用房间席位建立本局定向同步映射。</summary>
        public void BindSeats(BoardDisclosureSync sync)
        {
            for (int i = 0; i < seats.Count; i++)
                if (seats[i] != Empty) sync.BindSeat(seats[i], i);
        }

        /// <summary>停服时解除本局连接回调并恢复本地场次选择。</summary>
        public override void OnNetworkDespawn()
        {
            manager.OnClientConnectedCallback -= Join;
            manager.OnClientDisconnectCallback -= Leave;
            seats.OnListChanged -= OnSeatsChanged;
            hall.OnValueChanged -= OnHallChanged;
            admitted.Clear();
            Count = 0;
            InMatch = false;
            Solo = false;
            lobby.CanSelectHall = true;
            Changed?.Invoke();
        }

        /// <summary>移除房间级连接检查及场次监听。</summary>
        public override void OnDestroy()
        {
            if (manager != null) manager.ConnectionApprovalCallback -= Approve;
            if (lobby != null) lobby.HallSelected -= SelectHall;
            base.OnDestroy();
        }
    }
}
