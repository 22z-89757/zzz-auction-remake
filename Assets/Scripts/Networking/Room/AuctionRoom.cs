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
        private NetworkList<bool> readyStates;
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
        /// <summary>统计除房主外已入座成员的准备人数与总人数，供按钮状态与测试复用。</summary>
        public static (int ready, int total) CountOtherMembersReady(IReadOnlyList<ulong> seatIds, IReadOnlyList<bool> states, ulong hostClientId)
        {
            if (seatIds == null) return (0, 0);
            int ready = 0, total = 0;
            for (int i = 0; i < seatIds.Count; i++)
            {
                ulong id = seatIds[i];
                if (id == Empty || id == hostClientId) continue;
                total++;
                if (states != null && i < states.Count && states[i]) ready++;
            }
            return (ready, total);
        }

        /// <summary>判断除房主外所有已入座成员是否均已准备（仅房主一人时视为满足）。</summary>
        public static bool AreAllOtherMembersReady(IReadOnlyList<ulong> seatIds, IReadOnlyList<bool> states, ulong hostClientId)
        {
            var (ready, total) = CountOtherMembersReady(seatIds, states, hostClientId);
            return ready == total;
        }

        /// <summary>当前房间内除房主外的成员数量。</summary>
        public int OtherMemberCount
        {
            get
            {
                if (!IsSpawned) return 0;
                int total = 0;
                for (int i = 0; i < seats.Count; i++)
                    if (seats[i] != Empty && seats[i] != Unity.Netcode.NetworkManager.ServerClientId) total++;
                return total;
            }
        }

        /// <summary>当前房间内除房主外已准备的成员数量。</summary>
        public int ReadyOtherCount
        {
            get
            {
                if (!IsSpawned) return 0;
                int ready = 0;
                for (int i = 0; i < seats.Count; i++)
                {
                    ulong id = seats[i];
                    if (id != Empty && id != Unity.Netcode.NetworkManager.ServerClientId && i < readyStates.Count && readyStates[i])
                        ready++;
                }
                return ready;
            }
        }

        /// <summary>除房主外所有已入座成员均已准备（仅房主一人时直接满足）。</summary>
        public bool AllOtherMembersReady => ReadyOtherCount == OtherMemberCount;

        /// <summary>返回指定席位当前是否处于已准备状态。</summary>
        public bool IsReadyAt(int seat) => IsSpawned && seat >= 0 && seat < readyStates.Count && readyStates[seat];

        /// <summary>返回本机客户端当前是否已准备。</summary>
        public bool IsLocalReady
        {
            get
            {
                if (!IsSpawned || manager == null) return false;
                int seat = seats.IndexOf(manager.LocalClientId);
                return IsReadyAt(seat);
            }
        }

        /// <summary>当前所选场次对应的入场费；未配置阶段参数时返回 0。</summary>
        public int CurrentEntryFee => lobby != null && lobby.PhaseSettings != null ? lobby.PhaseSettings.EntryFee(HallIndex) : 0;

        /// <summary>校验指定余额是否足以支付入场费，供本地准备/开局判定与单元测试共用。</summary>
        public static bool HasSufficientEntryFee(long balance, int entryFee) => balance >= Math.Max(0, entryFee);

        /// <summary>本机玩家当前存档余额是否足以支付当前场次入场费（纯本地校验，不走网络）。</summary>
        public bool HasEnoughEntryFee => HasSufficientEntryFee(saves?.Data?.coinBalance ?? 0, CurrentEntryFee);

        /// <summary>非房主客户端是否已完成本地资料同步且当前不在对局中。</summary>
        public bool IsLocalSynced
        {
            get
            {
                if (!IsSpawned || !IsClient || IsServer || InMatch || manager == null) return false;
                int seat = seats.IndexOf(manager.LocalClientId);
                return seat >= 0 && seat < names.Count && !names[seat].IsEmpty;
            }
        }

        /// <summary>非房主客户端在资料同步完成后且满足入场费（或已准备需取消）时可切换准备状态。</summary>
        public bool CanToggleReady => IsLocalSynced && (IsLocalReady || HasEnoughEntryFee);

        /// <summary>服务端是否已完成所有已连接成员的资料同步。</summary>
        public bool IsRoomSynced => IsSpawned && IsServer && !InMatch && Count > 0 &&
            Count == balances.Count && Count == admitted.Count && Count == manager.ConnectedClientsIds.Count;

        /// <summary>所有成员资料就绪、房主满足入场费且除房主外其他成员均已准备后，房主才能开局。</summary>
        public bool CanStart => IsRoomSynced && HasEnoughEntryFee && AllOtherMembersReady;

        /// <summary>为网络同步准备房间席位表。</summary>
        private void Awake()
        {
            seats = new NetworkList<ulong>();
            names = new NetworkList<FixedString64Bytes>();
            characterIds = new NetworkList<int>();
            readyStates = new NetworkList<bool>();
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
                readyStates.Clear();
                for (int i = 0; i < AuctionMatchContext.SeatCount; i++)
                {
                    seats.Add(Empty);
                    names.Add(default);
                    characterIds.Add(0);
                    readyStates.Add(false);
                }
                hall.Value = Math.Max(0, lobby.SelectedIndex);
                manager.OnClientConnectedCallback += Join;
                manager.OnClientDisconnectCallback += Leave;
                foreach (ulong id in manager.ConnectedClientsIds) Join(id);
            }
            else SubmitProfileRpc(saves.Data.coinBalance, saves.Data.nickname, characterSelection.SelectedId);
            characterIds.OnListChanged += OnCharacterChanged;
            names.OnListChanged += OnNameChanged;
            readyStates.OnListChanged += OnReadyChanged;
            seats.OnListChanged += OnSeatsChanged;
            hall.OnValueChanged += OnHallChanged;
            lobby.CanSelectHall = IsServer;
            OnHallChanged(-1, hall.Value);
            Refresh();
        }

        /// <summary>非房主客户端切换自身准备状态，状态变化由服务端同步给全员。</summary>
        public void ToggleReady()
        {
            if (!CanToggleReady) return;
            SetReadyRpc(!IsLocalReady);
        }

        /// <summary>服务端校验发件席位并更新该成员的准备状态，房主或对局中忽略请求。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SetReadyRpc(bool ready, RpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (InMatch || sender == Unity.Netcode.NetworkManager.ServerClientId || !balances.ContainsKey(sender)) return;
            int seat = seats.IndexOf(sender);
            if (seat >= 0 && seat < readyStates.Count)
                readyStates[seat] = ready;
        }

        /// <summary>任意席位准备状态变更时通知大厅按钮与房间成员列表刷新。</summary>
        private void OnReadyChanged(NetworkListEvent<bool> change)
        {
            Changed?.Invoke();
        }

        /// <summary>清空全员准备标记，用于返回大厅准备下一局。</summary>
        private void ResetReadyStates()
        {
            if (!IsServer || !IsSpawned) return;
            for (int i = 0; i < readyStates.Count; i++)
                if (readyStates[i]) readyStates[i] = false;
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
            readyStates[index] = false;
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
                readyStates[index] = false;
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

        /// <summary>房主切换场次后广播给全员并重置准备状态，避免低门槛场次的准备延续到高门槛场次。</summary>
        private void SelectHall(int index)
        {
            if (!IsSpawned || !IsServer || InMatch || hall.Value == index) return;
            hall.Value = index;
            ResetReadyStates();
        }

        /// <summary>客户端跟随房主的选择，并通知大厅刷新入场费相关的准备/开局按钮。</summary>
        private void OnHallChanged(int previous, int current)
        {
            if (!IsServer) lobby.SelectHall(current, true);
            Changed?.Invoke();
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

        /// <summary>服务端开始卸载棋盘就允许已回大厅的玩家换角并重置准备状态，仍等全部卸载后才允许开局。</summary>
        internal void AllowNextMatchSelection()
        {
            charactersLocked = false;
            ResetReadyStates();
        }

        /// <summary>停服时解除本局连接回调并恢复本地场次选择。</summary>
        public override void OnNetworkDespawn()
        {
            manager.OnClientConnectedCallback -= Join;
            manager.OnClientDisconnectCallback -= Leave;
            names.OnListChanged -= OnNameChanged;
            characterIds.OnListChanged -= OnCharacterChanged;
            readyStates.OnListChanged -= OnReadyChanged;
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
