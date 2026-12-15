using System;
#if !UNITY_ANDROID && !DISABLESTEAMWORKS
using System.Collections.Generic;
using AuctionRemake.Gameplay;
using Steamworks;
#endif

namespace AuctionRemake.Networking
{
    /// <summary>管理 Steam 大厅请求和成员身份，不持有 NGO 会话；Android 或禁用 Steam 时退化为空实现。</summary>
    internal sealed class SteamLobbyService : IDisposable
    {
#if !UNITY_ANDROID && !DISABLESTEAMWORKS
        private const string Protocol = "zzz-auction-remake/1";
        private readonly HashSet<IDisposable> requests = new();
        private readonly Callback<GameLobbyJoinRequested_t> invitations;
        private int generation;
        private CSteamID lobby;
        private ulong joiningId;
        private bool previousJoinSucceeded;
        public ulong LobbyId => lobby.m_SteamID;
        public ulong HostId { get; private set; }
        public bool OwnerPresent => LobbyId != 0 && SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID == HostId;

        /// <summary>接收玩家在 Steam 中确认的好友邀请。</summary>
        public SteamLobbyService(Action<ulong> join)
        {
            invitations = Callback<GameLobbyJoinRequested_t>.Create(e => join(e.m_steamIDLobby.m_SteamID));
        }

        /// <summary>异步创建私有大厅，主机监听就绪后再开放房间号加入。</summary>
        public void Create(ulong userId, Action<string> done)
        {
            int ticket = ++generation;
            var call = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePrivate, AuctionMatchContext.SeatCount);
            if (call == SteamAPICall_t.Invalid) { done("无法提交建房请求。"); return; }
            var result = CallResult<LobbyCreated_t>.Create();
            requests.Add(result);
            result.Set(call, (data, failed) =>
            {
                requests.Remove(result);
                result.Dispose();
                bool success = !failed && data.m_eResult == EResult.k_EResultOK;
                if (!Accept(ticket, success ? data.m_ulSteamIDLobby : 0)) return;
                if (!success) { done($"Steam 建房失败（{data.m_eResult}）。"); return; }
                HostId = userId;
                bool prepared = SteamMatchmaking.SetLobbyJoinable(lobby, false) &&
                    SteamMatchmaking.SetLobbyData(lobby, "auction_protocol", Protocol) &&
                    SteamMatchmaking.SetLobbyData(lobby, "auction_host", userId.ToString());
                done(prepared ? null : "无法设置房间信息。");
            });
        }

        /// <summary>异步加入并验证协议、原始房主与当前所有者，拒绝房主已迁移的大厅。</summary>
        public void Join(ulong id, Action<string> done)
        {
            var target = new CSteamID(id);
            if (!target.IsValid() || !target.IsLobby()) { done("请输入有效的 Steam 房间号。"); return; }
            int ticket = ++generation;
            joiningId = id;
            var call = SteamMatchmaking.JoinLobby(target);
            if (call == SteamAPICall_t.Invalid) { done("无法提交加入请求。"); return; }
            var result = CallResult<LobbyEnter_t>.Create();
            requests.Add(result);
            result.Set(call, (data, failed) =>
            {
                requests.Remove(result);
                result.Dispose();
                var response = (EChatRoomEnterResponse)data.m_EChatRoomEnterResponse;
                bool success = !failed && response == EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess;
                if (!Accept(ticket, success ? data.m_ulSteamIDLobby : 0)) return;
                if (!success)
                {
                    done(response == EChatRoomEnterResponse.k_EChatRoomEnterResponseFull ?
                        "房间已满。" : "房间不存在或暂时无法加入。");
                    return;
                }
                HostId = SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID;
                if (LobbyId != id || SteamMatchmaking.GetLobbyData(lobby, "auction_protocol") != Protocol ||
                    SteamMatchmaking.GetLobbyData(lobby, "auction_host") != HostId.ToString() ||
                    HostId == SteamUser.GetSteamID().m_SteamID)
                {
                    done("房间版本不匹配或原房主已离开。");
                    return;
                }
                done(null);
            });
        }

        /// <summary>取消无法阻止 Steam 完成请求，过期成功结果必须主动退房。</summary>
        private bool Accept(int ticket, ulong id)
        {
            if (ticket == generation)
            {
                if (previousJoinSucceeded && id != joiningId) SteamMatchmaking.LeaveLobby(new CSteamID(joiningId));
                previousJoinSucceeded = false;
                joiningId = 0;
                lobby = new CSteamID(id);
                return true;
            }
            // 取消后立即重试同一房间时，旧请求成功也不能踢掉新请求。
            if (id != 0 && id == joiningId) previousJoinSucceeded = true;
            else if (id != 0 && id != LobbyId) SteamMatchmaking.LeaveLobby(new CSteamID(id));
            return false;
        }

        /// <summary>开放房间号加入，使用不展示好友动态的大厅类型。</summary>
        public bool Publish() => SteamMatchmaking.SetLobbyType(lobby, ELobbyType.k_ELobbyTypeInvisible)
            && SetJoinable(true);

        /// <summary>跟随对局阶段锁定或重新开放大厅。</summary>
        public bool SetJoinable(bool value) => SteamMatchmaking.SetLobbyJoinable(lobby, value);

        /// <summary>通过 Steam 返回的成员列表验证来访身份。</summary>
        public bool Contains(ulong id)
        {
            if (LobbyId == 0) return false;
            int count = SteamMatchmaking.GetNumLobbyMembers(lobby);
            for (int i = 0; i < count; ++i)
                if (SteamMatchmaking.GetLobbyMemberByIndex(lobby, i).m_SteamID == id) return true;
            return false;
        }

        /// <summary>打开当前大厅的好友邀请浮层。</summary>
        public void Invite() => SteamFriends.ActivateGameOverlayInviteDialog(lobby);

        /// <summary>使所有未完成操作过期并清空本地大厅记录。</summary>
        public void Leave()
        {
            ++generation;
            if (previousJoinSucceeded) SteamMatchmaking.LeaveLobby(new CSteamID(joiningId));
            previousJoinSucceeded = false;
            joiningId = 0;
            if (LobbyId != 0) SteamMatchmaking.LeaveLobby(lobby);
            lobby = default;
            HostId = 0;
        }

        /// <summary>关闭大厅并解除 Steam 回调注册。</summary>
        public void Dispose()
        {
            Leave();
            invitations.Dispose();
            foreach (var request in requests) request.Dispose();
            requests.Clear();
        }
#else
        public ulong LobbyId => 0;
        public ulong HostId => 0;
        public bool OwnerPresent => false;

        /// <summary>禁用 Steam 的平台上保留空构造，不注册任何回调。</summary>
        public SteamLobbyService(Action<ulong> join) { }

        /// <summary>禁用 Steam 的平台上直接拒绝创建大厅。</summary>
        public void Create(ulong userId, Action<string> done) => done?.Invoke(SteamRuntime.MobileUnavailableMessage);

        /// <summary>禁用 Steam 的平台上直接拒绝加入大厅。</summary>
        public void Join(ulong id, Action<string> done) => done?.Invoke(SteamRuntime.MobileUnavailableMessage);

        /// <summary>禁用 Steam 的平台上无法开放大厅。</summary>
        public bool Publish() => false;

        /// <summary>禁用 Steam 的平台上无法修改可加入状态。</summary>
        public bool SetJoinable(bool value) => false;

        /// <summary>禁用 Steam 的平台上不包含任何成员。</summary>
        public bool Contains(ulong id) => false;

        /// <summary>禁用 Steam 的平台上不唤起邀请浮层。</summary>
        public void Invite() { }

        /// <summary>禁用 Steam 的平台上无大厅状态需要清理。</summary>
        public void Leave() { }

        /// <summary>禁用 Steam 的平台上无资源需要释放。</summary>
        public void Dispose() { }
#endif
    }
}
