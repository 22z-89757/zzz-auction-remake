using System;
using System.Collections.Generic;
using AuctionRemake.Gameplay;
using AuctionRemake.Data;
using AuctionRemake.UI.Lobby;
using Unity.Netcode;
using Unity.Collections;
using UnityEngine;

namespace AuctionRemake.Networking
{
    /// <summary>由服务端维护四个固定席位及场次，房间跨局保留。</summary>
    public sealed class AuctionRoom : NetworkBehaviour
    {
        public const ulong Empty = ulong.MaxValue;
        private NetworkManager manager;
        private AuctionLobbyVisualController lobby;
        private CharacterSelectionUIManager characterSelection;
        // NGO 在审批回调之后才批量建立连接，同帧申请也要计入容量。
        private readonly HashSet<ulong> admitted = new();
        private readonly Dictionary<ulong, long> balances = new();
        private PlayerSaveService saves;
        private NetworkList<ulong> seats;
        private NetworkList<FixedString64Bytes> names;
        private NetworkList<int> characterIds;
        private bool charactersLocked;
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
        public int HallIndex => hall.Value;
        public int Count { get; private set; }
        public bool CanStart => IsSpawned && IsServer && !InMatch && Count > 0 &&
            Count == balances.Count && Count == admitted.Count && Count == manager.ConnectedClientsIds.Count;

        /// <summary>为网络同步准备房间席位表。</summary>
        private void Awake()
        {
            seats = new NetworkList<ulong>();
            names = new NetworkList<FixedString64Bytes>();
            characterIds = new NetworkList<int>();
        }

        /// <summary>由主场景装配根在启动网络前注入会话管理器和选场界面。</summary>
        internal void Initialize(NetworkManager networkManager, AuctionLobbyVisualController hallSelector,
            PlayerSaveService saveService, CharacterSelectionUIManager characters)
        {
            saves = saveService;
            manager = networkManager;
            lobby = hallSelector;
            characterSelection = characters;
            characterSelection.SelectionRequested += SelectCharacter;
            manager.ConnectionApprovalCallback = Approve;
            lobby.HallSelected += SelectHall;
        }

        /// <summary>只允许大厅空位接收新连接，已批准但仍在同步场景的连接也占用名额。</summary>
        private void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            if (request.ClientNetworkId == Unity.Netcode.NetworkManager.ServerClientId) admitted.Clear();
            bool full = admitted.Count >= AuctionMatchContext.SeatCount;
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
                balances.Clear();
                balances[Unity.Netcode.NetworkManager.ServerClientId] = saves.Data.coinBalance;
                seats.Clear();
                names.Clear();
                characterIds.Clear();
                for (int i = 0; i < AuctionMatchContext.SeatCount; i++)
                {
                    seats.Add(Empty);
                    names.Add(default);
                    characterIds.Add(0);
                }
                hall.Value = Math.Max(0, lobby.SelectedIndex);
                manager.OnClientConnectedCallback += Join;
                manager.OnClientDisconnectCallback += Leave;
                foreach (ulong id in manager.ConnectedClientsIds) Join(id);
            }
            else SubmitProfileRpc(saves.Data.coinBalance, saves.Data.nickname, characterSelection.SelectedId);
            characterIds.OnListChanged += OnCharacterChanged;
            names.OnListChanged += OnNameChanged;
            seats.OnListChanged += OnSeatsChanged;
            hall.OnValueChanged += OnHallChanged;
            lobby.CanSelectHall = IsServer;
            OnHallChanged(-1, hall.Value);
            Refresh();
        }

        /// <summary>首次提交余额、昵称和角色，角色就绪后才允许房主开局。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SubmitProfileRpc(long balance, string nickname, int characterId, RpcParams rpc = default)
        {
            ulong id = rpc.Receive.SenderClientId;
            if (InMatch || balance < 0 || !admitted.Contains(id) || balances.ContainsKey(id)) return;
            Join(id);
            int seat = seats.IndexOf(id);
            if (seat < 0) return;
            balances.Add(id, balance);
            characterIds[seat] = characterSelection.PortraitCount(characterId) > 0 ? characterId : characterSelection.SelectedId;
            // 最后写入昵称，成员列表与开局按钮刷新时资料已齐全。
            AssignName(seat, nickname);
        }

        /// <summary>读取服务端同步的角色编号，空席和尚未收到资料的席位返回零。</summary>
        public int CharacterIdAt(int seat) => IsSpawned && seat >= 0 && seat < characterIds.Count ? characterIds[seat] : 0;

        /// <summary>本地预览确认后只请求更换自己的角色，离线时保留给下次入房。</summary>
        private void SelectCharacter(int id)
        {
            if (!IsSpawned) characterSelection.ApplySelection(id);
            else if (IsClient) SelectCharacterRpc(id);
        }

        /// <summary>通过发件连接定位席位，开局锁定后拒绝更换角色。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SelectCharacterRpc(int id, RpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (charactersLocked || !balances.ContainsKey(sender) || characterSelection.PortraitCount(id) == 0) return;
            int seat = seats.IndexOf(sender);
            if (seat >= 0) characterIds[seat] = id;
        }

        /// <summary>只更新本席的选角入口，换角不触发联机面板刷新。</summary>
        private void OnCharacterChanged(NetworkListEvent<int> change)
        {
            if (change.Value != 0 && change.Index >= 0 && Member(change.Index) == manager.LocalClientId)
                characterSelection.ApplySelection(change.Value);
        }

        /// <summary>按固定席位取房间昵称，用于大厅和开局快照。</summary>
        public string NameAt(int seat) => seat >= 0 && seat < names.Count && !names[seat].IsEmpty
            ? names[seat].ToString() : "竞拍者";

        /// <summary>同名时由房主统一追加编号，避免不同客户端显示不一致。</summary>
        private void AssignName(int seat, string nickname)
        {
            if (seat < 0) return;
            string name = PlayerSaveData.CleanNickname(nickname);
            if (name.Length == 0) name = "竞拍者";
            var unique = new FixedString64Bytes(name);
            for (int i = 2; names.Contains(unique); i++)
                unique = new FixedString64Bytes($"{name}·{i}");
            names[seat] = unique;
        }

        /// <summary>昵称到达时通知房间列表和开局按钮刷新。</summary>
        private void OnNameChanged(NetworkListEvent<FixedString64Bytes> change)
        {
            Changed?.Invoke();
        }

        /// <summary>创建单局快照时读取连接余额。</summary>
        internal long GetBalance(ulong id) => balances[id];

        /// <summary>服务端结算后保留余额供下次开局。</summary>
        internal void SetBalance(ulong id, long balance)
        {
            if (IsServer && balances.ContainsKey(id)) balances[id] = balance;
        }

        /// <summary>返回指定席位的连接 ID，未连接时返回空席标记。</summary>
        public ulong Member(int index) => IsSpawned && index < seats.Count ? seats[index] : Empty;

        /// <summary>优先填补离开玩家的空位，不移动其他席位。</summary>
        private void Join(ulong id)
        {
            admitted.Add(id);
            if (seats.Contains(id)) return;
            int index = seats.IndexOf(Empty);
            if (index < 0) return;
            if (id == Unity.Netcode.NetworkManager.ServerClientId)
            {
                AssignName(index, saves.Data.nickname);
                characterIds[index] = characterSelection.SelectedId;
            }
            seats[index] = id;
        }

        /// <summary>离开时仅释放自己的席位。</summary>
        private void Leave(ulong id)
        {
            balances.Remove(id);
            admitted.Remove(id);
            int index = seats.IndexOf(id);
            if (index >= 0)
            {
                seats[index] = Empty;
                names[index] = default;
                characterIds[index] = 0;
            }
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
            charactersLocked = value;
            lobby.CanSelectHall = !value;
            Changed?.Invoke();
        }

        /// <summary>服务端开始卸载棋盘就允许已回大厅的玩家换角，仍等全部卸载后才允许开局。</summary>
        internal void AllowNextMatchSelection() => charactersLocked = false;

        /// <summary>停服时解除本局连接回调并恢复本地场次选择。</summary>
        public override void OnNetworkDespawn()
        {
            manager.OnClientConnectedCallback -= Join;
            manager.OnClientDisconnectCallback -= Leave;
            names.OnListChanged -= OnNameChanged;
            characterIds.OnListChanged -= OnCharacterChanged;
            seats.OnListChanged -= OnSeatsChanged;
            hall.OnValueChanged -= OnHallChanged;
            admitted.Clear();
            balances.Clear();
            Count = 0;
            InMatch = false;
            charactersLocked = false;
            Solo = false;
            lobby.CanSelectHall = true;
            Changed?.Invoke();
        }

        /// <summary>移除房间级连接检查及场次监听。</summary>
        public override void OnDestroy()
        {
            if (manager != null) manager.ConnectionApprovalCallback -= Approve;
            if (lobby != null) lobby.HallSelected -= SelectHall;
            if (characterSelection != null) characterSelection.SelectionRequested -= SelectCharacter;
            base.OnDestroy();
        }
    }
}
